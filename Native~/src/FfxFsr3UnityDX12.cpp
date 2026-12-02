// ============================================================================
// AMD FidelityFX FSR 3.1.3 (Upscaling + Frame Generation) Native DX12 Plugin
// Built for Unity 6 (6000.3.18f1) — IUnityGraphicsD3D12v8 + AMD ffx_api v1.1.4
// License: MIT
// ============================================================================

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d12.h>
#include <dxgi1_6.h>
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <mutex>

// Unity 6000.3.18f1 Native Plugin API
#include "IUnityInterface.h"
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D12.h"

// Official AMD FidelityFX SDK v1.1.4 C API
#include "ffx_api/ffx_api.h"
#include "ffx_api/ffx_api_types.h"
#include "ffx_api/ffx_upscale.h"
#include "ffx_api/ffx_framegeneration.h"
#include "ffx_api/dx12/ffx_api_dx12.h"

// Event IDs invoked from C# via CommandBuffer.IssuePluginEventAndData
static constexpr int kEventUpscaleDispatch   = 1001;
static constexpr int kEventFgPrepareDispatch = 1002;
static constexpr int kEventFgConfigure       = 1003;
static constexpr int kEventShutdown          = 1004;

// Status codes exposed to Unity C# Inspector
enum FfxUnityStatus : int32_t
{
    kStatusUninitialized       = 0,
    kStatusReadyUpscaleOnly    = 1, // DX12 + amd_fidelityfx_dx12.dll active (Editor: no SwapChain for FG)
    kStatusReadyUpscaleAndFG   = 2, // DX12 + Upscaler + Frame Generation SwapChain active (Standalone Build)
    kStatusNotD3D12            = -1,
    kStatusAmdDllMissing       = -2,
    kStatusContextCreateFailed = -3,
    kStatusUnsupportedGpu      = -4, // GPU lacks D3D12 SM 6.2 / WaveOps (auto-falls back to Compute Shader)
};

// Struct passed from C# for Upscale dispatch (matches StructLayout.Sequential)
struct FfxUnityUpscaleParams
{
    void*    colorResource;
    void*    colorOpaqueResource;
    void*    depthResource;
    void*    motionVectorsResource;
    void*    reactiveResource;
    void*    outputResource;
    uint32_t renderWidth;
    uint32_t renderHeight;
    uint32_t displayWidth;
    uint32_t displayHeight;
    float    jitterX;
    float    jitterY;
    float    mvScaleX;
    float    mvScaleY;
    float    frameTimeDeltaMs;
    float    cameraNear;
    float    cameraFar;
    float    cameraFovVerticalRad;
    float    sharpness;
    float    reactiveScale;
    float    reactiveCutoff;
    float    reactiveBinaryValue;
    int32_t  enableSharpening;
    int32_t  enableAutoReactive;
    int32_t  resetHistory;
    int32_t  reversedZ;
    int32_t  hdrInput;
    int32_t  drawDebugView;
};

// Struct passed from C# for Frame Generation Prepare + Configure
struct FfxUnityFrameGenParams
{
    void*    depthResource;
    void*    motionVectorsResource;
    void*    hudlessResource;
    uint64_t frameId;
    uint32_t renderWidth;
    uint32_t renderHeight;
    uint32_t displayWidth;
    uint32_t displayHeight;
    float    jitterX;
    float    jitterY;
    float    mvScaleX;
    float    mvScaleY;
    float    frameTimeDeltaMs;
    float    cameraNear;
    float    cameraFar;
    float    cameraFovVerticalRad;
    float    cameraPos[3];
    float    cameraUp[3];
    float    cameraRight[3];
    float    cameraForward[3];
    int32_t  enabled;
    int32_t  allowAsync;
    int32_t  reset;
    int32_t  reversedZ;
    int32_t  drawDebugTearLines;
    int32_t  drawDebugPacingLines;
};

namespace
{
    IUnityInterfaces*      g_UnityInterfaces = nullptr;
    IUnityGraphics*        g_UnityGraphics   = nullptr;
    IUnityGraphicsD3D12v8* g_D3D12v8         = nullptr;
    IUnityGraphicsD3D12v7* g_D3D12v7         = nullptr;

    inline bool HasD3D12() { return g_D3D12v8 != nullptr || g_D3D12v7 != nullptr; }
    inline ID3D12Device* D3D12GetDevice() { return g_D3D12v8 ? g_D3D12v8->GetDevice() : (g_D3D12v7 ? g_D3D12v7->GetDevice() : nullptr); }
    inline ID3D12Fence* D3D12GetFrameFence() { return g_D3D12v8 ? g_D3D12v8->GetFrameFence() : (g_D3D12v7 ? g_D3D12v7->GetFrameFence() : nullptr); }
    inline UINT64 D3D12GetNextFenceValue() { return g_D3D12v8 ? g_D3D12v8->GetNextFrameFenceValue() : (g_D3D12v7 ? g_D3D12v7->GetNextFrameFenceValue() : 0); }
    inline bool D3D12GetRecordingState(UnityGraphicsD3D12RecordingState* s) { return g_D3D12v8 ? g_D3D12v8->CommandRecordingState(s) : (g_D3D12v7 ? g_D3D12v7->CommandRecordingState(s) : false); }
    inline void D3D12ConfigureEvent(int id, const UnityD3D12PluginEventConfig* cfg) { if (g_D3D12v8) g_D3D12v8->ConfigureEvent(id, cfg); else if (g_D3D12v7) g_D3D12v7->ConfigureEvent(id, cfg); }
    inline void D3D12RequestState(ID3D12Resource* r, D3D12_RESOURCE_STATES st) { if (g_D3D12v8 && r) g_D3D12v8->RequestResourceState(r, st); }
    inline void D3D12NotifyState(ID3D12Resource* r, D3D12_RESOURCE_STATES st, bool uav) { if (g_D3D12v8 && r) g_D3D12v8->NotifyResourceState(r, st, uav); }

    HMODULE                g_AmdModule       = nullptr;
    PfnFfxCreateContext    g_ffxCreateContext  = nullptr;
    PfnFfxDestroyContext   g_ffxDestroyContext = nullptr;
    PfnFfxConfigure        g_ffxConfigure      = nullptr;
    PfnFfxQuery            g_ffxQuery          = nullptr;
    PfnFfxDispatch         g_ffxDispatch       = nullptr;

    ffxContext             g_UpscaleCtx      = nullptr;
    uint32_t               g_UpscaleMaxW     = 0;
    uint32_t               g_UpscaleMaxH     = 0;
    uint32_t               g_UpscaleFlags    = 0;

    ffxContext             g_FgSwapChainCtx  = nullptr;
    ffxContext             g_FgCtx           = nullptr;
    IDXGISwapChain4*       g_WrappedSwapChain = nullptr;
    uint32_t               g_FgDisplayW      = 0;
    uint32_t               g_FgDisplayH      = 0;
    uint32_t               g_FgFlags         = 0;
    std::atomic<bool>      g_FgResetPending{false};

    std::atomic<int32_t>   g_Status{kStatusUninitialized};
    std::atomic<int32_t>   g_LastFfxError{FFX_API_RETURN_OK};
    std::atomic<uint64_t>  g_DispatchCount{0};
    std::atomic<uint64_t>  g_FgGenCount{0};
    std::atomic<int32_t>   g_SdkGeneration{0}; // 2 = FSR SDK 2.x (Redstone loader), 1 = FSR SDK 1.x
    char                   g_UpscaleVersionName[64] = {};
    char                   g_FgVersionName[64] = {};
    std::mutex             g_Mutex;
    std::mutex             g_FgCallbackMutex; // Protects g_FgCtx between Present thread callback & render/shutdown thread
    std::mutex             g_DllLoadMutex;    // Protects AMD DLL loading across main thread queries & render thread
    std::mutex             g_VersionMutex;    // Protects version strings so main-thread queries never stall on GPU work

    void FgDiagLog(const char* msg)
    {
        OutputDebugStringA(msg);
        if (GetEnvironmentVariableA("FFX_FG_DEBUG_LOG", nullptr, 0) > 0)
        {
            wchar_t tempDir[MAX_PATH] = {};
            DWORD len = GetTempPathW(MAX_PATH, tempDir);
            if (len > 0 && len < MAX_PATH - 24)
            {
                wcscat_s(tempDir, L"ffx_fg_proxy.log");
                FILE* f = _wfopen(tempDir, L"a");
                if (f) { fprintf(f, "%s\n", msg); fclose(f); }
            }
        }
    }

    // Verify GPU supports D3D12 Shader Model 6.2 + WaveOps (required by AMD FSR 3.1.3 across AMD/NVIDIA/Intel)
    bool IsGpuSupportedForFsr3(ID3D12Device* device)
    {
        if (!device) return false;
        D3D12_FEATURE_DATA_SHADER_MODEL sm{ D3D_SHADER_MODEL_6_2 };
        bool hasSm62 = SUCCEEDED(device->CheckFeatureSupport(D3D12_FEATURE_SHADER_MODEL, &sm, sizeof(sm))) &&
                       sm.HighestShaderModel >= D3D_SHADER_MODEL_6_2;

        D3D12_FEATURE_DATA_D3D12_OPTIONS1 opts1{};
        bool hasWaveOps = SUCCEEDED(device->CheckFeatureSupport(D3D12_FEATURE_D3D12_OPTIONS1, &opts1, sizeof(opts1))) &&
                          opts1.WaveOps == TRUE;

        return hasSm62 && hasWaveOps;
    }

    void WaitForGpuIdle()
    {
        if (!HasD3D12()) return;
        ID3D12Fence* fence = D3D12GetFrameFence();
        if (!fence) return;
        UINT64 target = D3D12GetNextFenceValue();
        if (target > 0 && fence->GetCompletedValue() < target - 1)
        {
            HANDLE ev = CreateEventW(nullptr, FALSE, FALSE, nullptr);
            if (ev)
            {
                fence->SetEventOnCompletion(target - 1, ev);
                WaitForSingleObject(ev, 1000);
                CloseHandle(ev);
            }
        }
    }

    bool LoadAmdFidelityFXDll()
    {
        std::lock_guard<std::mutex> lock(g_DllLoadMutex);
        if (g_AmdModule != nullptr && g_ffxCreateContext != nullptr)
            return true;

        // Prefer AMD FSR SDK v2.4.0 ("Redstone": amd_fidelityfx_loader_dx12.dll -> ML FSR 4.1.1 / FG 4.0.2 & Analytical 3.1.5 / 3.1.6)
        // and fall back automatically to bundled v1.1.4 (amd_fidelityfx_dx12.dll).
        // Strictly load from plugin dir or exe dir (prevents CWE-427 DLL hijacking).
        auto tryLoadFromDir = [](const wchar_t* dirWithSlash) -> HMODULE
        {
            // Only load v2.4.0 loader if its companion upscaler DLL is present in the same folder
            wchar_t upscalerCheck[MAX_PATH] = {};
            if (swprintf_s(upscalerCheck, L"%samd_fidelityfx_upscaler_dx12.dll", dirWithSlash) > 0 &&
                GetFileAttributesW(upscalerCheck) != INVALID_FILE_ATTRIBUTES)
            {
                wchar_t loaderFull[MAX_PATH] = {};
                if (swprintf_s(loaderFull, L"%samd_fidelityfx_loader_dx12.dll", dirWithSlash) > 0)
                {
                    HMODULE mod = LoadLibraryExW(loaderFull, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
                    if (mod) { g_SdkGeneration = 2; return mod; }
                }
            }
            wchar_t v1Full[MAX_PATH] = {};
            if (swprintf_s(v1Full, L"%samd_fidelityfx_dx12.dll", dirWithSlash) > 0)
            {
                HMODULE mod = LoadLibraryExW(v1Full, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
                if (mod) { g_SdkGeneration = 1; return mod; }
            }
            return nullptr;
        };

        // Inside Unity Editor only, check <Project>/Assets/Plugins/x86_64/ first so 1-click SDK v2.4.0 installs
        // override read-only UPM PackageCache v1.1.4 DLLs (never uses CWD in Standalone builds — preserves CWE-427 safety).
        wchar_t exePathCheck[MAX_PATH] = {};
        DWORD exeLenCheck = GetModuleFileNameW(nullptr, exePathCheck, MAX_PATH);
        if (exeLenCheck > 0 && exeLenCheck < MAX_PATH && wcsstr(exePathCheck, L"Unity.exe") != nullptr)
        {
            wchar_t projDir[MAX_PATH] = {};
            DWORD cwdLen = GetCurrentDirectoryW(MAX_PATH, projDir);
            if (cwdLen > 0 && cwdLen < MAX_PATH - 32)
            {
                wchar_t assetsDir[MAX_PATH] = {};
                if (swprintf_s(assetsDir, L"%s\\Assets\\Plugins\\x86_64\\", projDir) > 0)
                {
                    g_AmdModule = tryLoadFromDir(assetsDir);
                }
            }
        }

        HMODULE selfMod = nullptr;
        if (!g_AmdModule && GetModuleHandleExW(
                GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                reinterpret_cast<LPCWSTR>(&LoadAmdFidelityFXDll),
                &selfMod))
        {
            wchar_t path[MAX_PATH] = {};
            DWORD len = GetModuleFileNameW(selfMod, path, MAX_PATH);
            if (len > 0 && len < MAX_PATH)
            {
                wchar_t* slash = wcsrchr(path, L'\\');
                if (slash)
                {
                    *(slash + 1) = L'\0';
                    g_AmdModule = tryLoadFromDir(path);
                }
            }
        }

        if (!g_AmdModule)
        {
            wchar_t exePath[MAX_PATH] = {};
            DWORD len = GetModuleFileNameW(nullptr, exePath, MAX_PATH);
            if (len > 0 && len < MAX_PATH)
            {
                wchar_t* slash = wcsrchr(exePath, L'\\');
                if (slash)
                {
                    *(slash + 1) = L'\0';
                    g_AmdModule = tryLoadFromDir(exePath);
                }
            }
        }

        if (!g_AmdModule)
        {
            g_Status = kStatusAmdDllMissing;
            return false;
        }

        g_ffxCreateContext  = reinterpret_cast<PfnFfxCreateContext>(GetProcAddress(g_AmdModule, "ffxCreateContext"));
        g_ffxDestroyContext = reinterpret_cast<PfnFfxDestroyContext>(GetProcAddress(g_AmdModule, "ffxDestroyContext"));
        g_ffxConfigure      = reinterpret_cast<PfnFfxConfigure>(GetProcAddress(g_AmdModule, "ffxConfigure"));
        g_ffxQuery          = reinterpret_cast<PfnFfxQuery>(GetProcAddress(g_AmdModule, "ffxQuery"));
        g_ffxDispatch       = reinterpret_cast<PfnFfxDispatch>(GetProcAddress(g_AmdModule, "ffxDispatch"));

        if (!g_ffxCreateContext || !g_ffxDestroyContext || !g_ffxConfigure || !g_ffxQuery || !g_ffxDispatch)
        {
            g_Status = kStatusAmdDllMissing;
            return false;
        }
        return true;
    }

    void DestroyUpscaleContext()
    {
        if (g_UpscaleCtx && g_ffxDestroyContext)
        {
            // Never destroy DX12 resources while previous frames are still executing on the GPU
            WaitForGpuIdle();
            g_ffxDestroyContext(&g_UpscaleCtx, nullptr);
            g_UpscaleCtx = nullptr;
            g_UpscaleMaxW = 0;
            g_UpscaleMaxH = 0;
        }
    }

    void DestroyFrameGenContexts()
    {
        // Lock FG callback mutex so AMD's Present thread cannot use g_FgCtx during teardown
        std::lock_guard<std::mutex> fgLock(g_FgCallbackMutex);
        if ((g_FgCtx || g_FgSwapChainCtx) && g_ffxDestroyContext)
        {
            // Disable FG on swapchain before tearing down context
            if (g_FgCtx && g_WrappedSwapChain && g_ffxConfigure)
            {
                ffxConfigureDescFrameGeneration disableCfg{};
                disableCfg.header.type = FFX_API_CONFIGURE_DESC_TYPE_FRAMEGENERATION;
                disableCfg.swapChain = g_WrappedSwapChain;
                disableCfg.frameGenerationEnabled = false;
                disableCfg.frameGenerationCallback = nullptr;
                g_ffxConfigure(&g_FgCtx, &disableCfg.header);
            }
            WaitForGpuIdle();
        }
        if (g_FgCtx && g_ffxDestroyContext)
        {
            g_ffxDestroyContext(&g_FgCtx, nullptr);
            g_FgCtx = nullptr;
        }
        if (g_FgSwapChainCtx && g_ffxDestroyContext)
        {
            g_ffxDestroyContext(&g_FgSwapChainCtx, nullptr);
            g_FgSwapChainCtx = nullptr;
        }
        g_WrappedSwapChain = nullptr;
        g_FgDisplayW = 0;
        g_FgDisplayH = 0;
        g_FgFlags = 0;
    }

    bool EnsureUpscaleContext(ID3D12Device* device, const FfxUnityUpscaleParams& p)
    {
        uint32_t flags = FFX_UPSCALE_ENABLE_AUTO_EXPOSURE;
        if (p.hdrInput)  flags |= FFX_UPSCALE_ENABLE_HIGH_DYNAMIC_RANGE;
        if (p.reversedZ) flags |= FFX_UPSCALE_ENABLE_DEPTH_INVERTED;

        // Reuse existing context whenever current display size fits inside maxUpscaleSize (avoids resize stalls/hangs!)
        if (g_UpscaleCtx &&
            p.displayWidth <= g_UpscaleMaxW &&
            p.displayHeight <= g_UpscaleMaxH &&
            flags == g_UpscaleFlags)
        {
            return true;
        }

        DestroyUpscaleContext();

        uint32_t allocW = p.displayWidth > g_UpscaleMaxW ? p.displayWidth : g_UpscaleMaxW;
        uint32_t allocH = p.displayHeight > g_UpscaleMaxH ? p.displayHeight : g_UpscaleMaxH;
        if (allocW < 1920) allocW = 1920;
        if (allocH < 1080) allocH = 1080;

        ffxCreateBackendDX12Desc backendDesc{};
        backendDesc.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_BACKEND_DX12;
        backendDesc.header.pNext = nullptr;
        backendDesc.device = device;

        ffxCreateContextDescUpscale createDesc{};
        createDesc.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE;
        createDesc.header.pNext = &backendDesc.header;
        createDesc.flags = flags;
        createDesc.maxRenderSize.width   = allocW;
        createDesc.maxRenderSize.height  = allocH;
        createDesc.maxUpscaleSize.width  = allocW;
        createDesc.maxUpscaleSize.height = allocH;
        createDesc.fpMessage = nullptr;

        g_LastFfxError = g_ffxCreateContext(&g_UpscaleCtx, &createDesc.header, nullptr);
        if (g_LastFfxError != FFX_API_RETURN_OK)
        {
            g_UpscaleCtx = nullptr;
            g_Status = kStatusContextCreateFailed;
            return false;
        }

        g_UpscaleMaxW  = allocW;
        g_UpscaleMaxH  = allocH;
        g_UpscaleFlags = flags;
        if (g_ffxQuery)
        {
            ffxQueryGetProviderVersion verQ{};
            verQ.header.type = FFX_API_QUERY_DESC_TYPE_GET_PROVIDER_VERSION;
            if (g_ffxQuery(&g_UpscaleCtx, &verQ.header) == FFX_API_RETURN_OK && verQ.versionName)
            {
                std::lock_guard<std::mutex> vLock(g_VersionMutex);
                snprintf(g_UpscaleVersionName, sizeof(g_UpscaleVersionName), "%s", verQ.versionName);
            }
        }
        if (g_Status < kStatusReadyUpscaleOnly)
            g_Status = kStatusReadyUpscaleOnly;
        return true;
    }

    // AMD official Frame Generation dispatch callback (invoked by AMD's swapchain during Present)
    ffxReturnCode_t FfxFrameGenCallback(ffxDispatchDescFrameGeneration* params, void* /*pUserCtx*/)
    {
        std::lock_guard<std::mutex> fgLock(g_FgCallbackMutex);
        if (!g_FgCtx || !g_ffxDispatch || !params)
            return FFX_API_RETURN_ERROR_PARAMETER;

        if (g_FgResetPending.exchange(false))
        {
            params->reset = true;
        }
        ffxReturnCode_t rc = g_ffxDispatch(&g_FgCtx, &params->header);
        if (rc == FFX_API_RETURN_OK)
        {
            uint64_t count = ++g_FgGenCount;
            if (count == 1 || count == 60 || count == 180)
            {
                char buf[160];
                snprintf(buf, sizeof(buf), "[FfxFsr3UnityDX12] REAL AMD FRAME GENERATION ACTIVE! Generated frames: %llu (numGeneratedFrames=%u)", (unsigned long long)count, params->numGeneratedFrames);
                FgDiagLog(buf);
            }
        }
        return rc;
    }

    void HandleUpscaleDispatch(const FfxUnityUpscaleParams* p)
    {
        if (!p || !HasD3D12() || !LoadAmdFidelityFXDll())
            return;

        // Validate dimensions to prevent zero-size or OOM GPU allocations from malformed params
        if (p->renderWidth == 0 || p->renderHeight == 0 ||
            p->displayWidth == 0 || p->displayHeight == 0 ||
            p->renderWidth > p->displayWidth || p->renderHeight > p->displayHeight ||
            p->displayWidth > 16384 || p->displayHeight > 16384)
            return;

        ID3D12Device* device = D3D12GetDevice();
        if (!device) return;

        UnityGraphicsD3D12RecordingState recState{};
        if (!D3D12GetRecordingState(&recState) || !recState.commandList)
            return;

        auto* colorRes  = static_cast<ID3D12Resource*>(p->colorResource);
        auto* opaqueRes = static_cast<ID3D12Resource*>(p->colorOpaqueResource);
        auto* depthRes  = static_cast<ID3D12Resource*>(p->depthResource);
        auto* mvRes     = static_cast<ID3D12Resource*>(p->motionVectorsResource);
        auto* reactRes  = static_cast<ID3D12Resource*>(p->reactiveResource);
        auto* outputRes = static_cast<ID3D12Resource*>(p->outputResource);

        if (!colorRes || !depthRes || !mvRes || !outputRes)
            return;

        // AMD FSR 3.1.3 DX12 requires non-MSAA textures (prevents black screen / driver crash if MSAA is enabled)
        if (colorRes->GetDesc().SampleDesc.Count > 1 || outputRes->GetDesc().SampleDesc.Count > 1)
            return;

        std::lock_guard<std::mutex> lock(g_Mutex);
        if (!EnsureUpscaleContext(device, *p))
            return;

        // Ask Unity's D3D12 backend to insert barriers into expected states (on D3D12v8+)
        D3D12RequestState(colorRes,  D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        D3D12RequestState(depthRes,  D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        D3D12RequestState(mvRes,     D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        D3D12RequestState(outputRes, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);

        // Optional Official AMD Auto Reactive Mask pass (reduces ghosting on particles/glass/water)
        bool generatedReactive = false;
        if (p->enableAutoReactive && opaqueRes && reactRes)
        {
            D3D12RequestState(opaqueRes, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
            D3D12RequestState(reactRes,  D3D12_RESOURCE_STATE_UNORDERED_ACCESS);

            ffxDispatchDescUpscaleGenerateReactiveMask reactDesc{};
            reactDesc.header.type        = FFX_API_DISPATCH_DESC_TYPE_UPSCALE_GENERATEREACTIVEMASK;
            reactDesc.header.pNext       = nullptr;
            reactDesc.commandList        = recState.commandList;
            reactDesc.colorOpaqueOnly    = ffxApiGetResourceDX12(opaqueRes, FFX_API_RESOURCE_STATE_COMPUTE_READ);
            reactDesc.colorPreUpscale    = ffxApiGetResourceDX12(colorRes,  FFX_API_RESOURCE_STATE_COMPUTE_READ);
            reactDesc.outReactive        = ffxApiGetResourceDX12(reactRes,  FFX_API_RESOURCE_STATE_UNORDERED_ACCESS);
            reactDesc.renderSize.width   = p->renderWidth;
            reactDesc.renderSize.height  = p->renderHeight;
            reactDesc.scale              = p->reactiveScale;
            reactDesc.cutoffThreshold    = p->reactiveCutoff;
            reactDesc.binaryValue        = p->reactiveBinaryValue;
            reactDesc.flags              = FFX_UPSCALE_AUTOREACTIVEFLAGS_APPLY_TONEMAP |
                                           FFX_UPSCALE_AUTOREACTIVEFLAGS_APPLY_THRESHOLD |
                                           FFX_UPSCALE_AUTOREACTIVEFLAGS_USE_COMPONENTS_MAX;

            if (g_ffxDispatch(&g_UpscaleCtx, &reactDesc.header) == FFX_API_RETURN_OK)
                generatedReactive = true;
        }
        else if (reactRes)
        {
            D3D12RequestState(reactRes, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        }

        ffxDispatchDescUpscale dispatch{};
        dispatch.header.type  = FFX_API_DISPATCH_DESC_TYPE_UPSCALE;
        dispatch.header.pNext = nullptr;
        dispatch.commandList  = recState.commandList;

        dispatch.color         = ffxApiGetResourceDX12(colorRes,  FFX_API_RESOURCE_STATE_COMPUTE_READ);
        dispatch.depth         = ffxApiGetResourceDX12(depthRes,  FFX_API_RESOURCE_STATE_COMPUTE_READ);
        dispatch.motionVectors = ffxApiGetResourceDX12(mvRes,     FFX_API_RESOURCE_STATE_COMPUTE_READ);
        dispatch.output        = ffxApiGetResourceDX12(outputRes, FFX_API_RESOURCE_STATE_UNORDERED_ACCESS);
        if (reactRes)
            dispatch.reactive  = ffxApiGetResourceDX12(reactRes,  generatedReactive ? FFX_API_RESOURCE_STATE_UNORDERED_ACCESS : FFX_API_RESOURCE_STATE_COMPUTE_READ);

        dispatch.jitterOffset.x        = p->jitterX;
        dispatch.jitterOffset.y        = p->jitterY;
        dispatch.motionVectorScale.x   = p->mvScaleX;
        dispatch.motionVectorScale.y   = p->mvScaleY;
        dispatch.renderSize.width      = p->renderWidth;
        dispatch.renderSize.height     = p->renderHeight;
        dispatch.upscaleSize.width     = p->displayWidth;
        dispatch.upscaleSize.height    = p->displayHeight;
        dispatch.enableSharpening      = p->enableSharpening != 0;
        dispatch.sharpness             = p->sharpness;
        dispatch.frameTimeDelta        = p->frameTimeDeltaMs > 0.01f ? p->frameTimeDeltaMs : 16.67f;
        dispatch.preExposure           = 1.0f;
        dispatch.reset                 = p->resetHistory != 0;
        dispatch.cameraNear            = p->cameraNear;
        dispatch.cameraFar             = p->cameraFar;
        dispatch.cameraFovAngleVertical = p->cameraFovVerticalRad;
        dispatch.viewSpaceToMetersFactor = 1.0f;
        dispatch.flags                 = p->drawDebugView ? FFX_UPSCALE_FLAG_DRAW_DEBUG_VIEW : 0;

        g_LastFfxError = g_ffxDispatch(&g_UpscaleCtx, &dispatch.header);
        if (g_LastFfxError == FFX_API_RETURN_OK)
            g_DispatchCount++;

        // Notify Unity of post-dispatch resource states (on D3D12v8+)
        D3D12NotifyState(colorRes,  D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, false);
        if (opaqueRes && p->enableAutoReactive)
            D3D12NotifyState(opaqueRes, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, false);
        D3D12NotifyState(depthRes,  D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, false);
        D3D12NotifyState(mvRes,     D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, false);
        if (reactRes)
            D3D12NotifyState(reactRes, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, false);
        D3D12NotifyState(outputRes, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, true);
    }

    void HandleFgConfigure(const FfxUnityFrameGenParams* p)
    {
        if (!p || !HasD3D12() || !LoadAmdFidelityFXDll())
            return;

        // Look up AMD's FfxFrameInterpolationSwapChain created at boot by our dxgi.dll proxy
        using PfnProxyGetSwapChain = int32_t(WINAPI*)(IDXGISwapChain4**, DXGI_FORMAT*, uint32_t*, uint32_t*);
        static PfnProxyGetSwapChain s_GetProxySc = nullptr;
        static bool s_CheckedProxy = false;
        if (!s_CheckedProxy)
        {
            s_CheckedProxy = true;
            HMODULE dxgiMod = GetModuleHandleW(L"dxgi.dll");
            if (dxgiMod)
                s_GetProxySc = reinterpret_cast<PfnProxyGetSwapChain>(GetProcAddress(dxgiMod, "FfxProxy_GetSwapChain"));
        }

        if (!s_GetProxySc)
        {
            if (g_Status != kStatusContextCreateFailed)
                g_Status = kStatusReadyUpscaleOnly;
            return;
        }

        IDXGISwapChain4* proxySc = nullptr;
        DXGI_FORMAT scFmt = DXGI_FORMAT_R8G8B8A8_UNORM;
        uint32_t scW = 0, scH = 0;
        if (!s_GetProxySc(&proxySc, &scFmt, &scW, &scH) || !proxySc)
            return;

        uint32_t dispW = scW > 0 ? scW : p->displayWidth;
        uint32_t dispH = scH > 0 ? scH : p->displayHeight;

        std::lock_guard<std::mutex> lock(g_Mutex);
        ID3D12Device* device = D3D12GetDevice();
        if (!device) return;

        uint32_t fgFlags = (p->reversedZ ? FFX_FRAMEGENERATION_ENABLE_DEPTH_INVERTED : 0) |
                           (p->allowAsync ? FFX_FRAMEGENERATION_ENABLE_ASYNC_WORKLOAD_SUPPORT : 0);

        if (!g_FgCtx || g_FgDisplayW != dispW || g_FgDisplayH != dispH || g_FgFlags != fgFlags)
        {
            {
                std::lock_guard<std::mutex> fgLock(g_FgCallbackMutex);
                if (g_FgCtx && g_ffxDestroyContext)
                {
                    if (g_WrappedSwapChain && g_ffxConfigure)
                    {
                        ffxConfigureDescFrameGeneration disableCfg{};
                        disableCfg.header.type = FFX_API_CONFIGURE_DESC_TYPE_FRAMEGENERATION;
                        disableCfg.swapChain = g_WrappedSwapChain;
                        disableCfg.frameGenerationEnabled = false;
                        disableCfg.frameGenerationCallback = nullptr;
                        g_ffxConfigure(&g_FgCtx, &disableCfg.header);
                    }
                    WaitForGpuIdle();
                    g_ffxDestroyContext(&g_FgCtx, nullptr);
                    g_FgCtx = nullptr;
                }
            }

            ffxCreateBackendDX12Desc backendDesc{};
            backendDesc.header.type  = FFX_API_CREATE_CONTEXT_DESC_TYPE_BACKEND_DX12;
            backendDesc.header.pNext = nullptr;
            backendDesc.device       = device;

            ffxCreateContextDescFrameGeneration fgCreate{};
            fgCreate.header.type         = FFX_API_CREATE_CONTEXT_DESC_TYPE_FRAMEGENERATION;
            fgCreate.header.pNext        = &backendDesc.header;
            fgCreate.flags               = fgFlags;
            fgCreate.displaySize.width   = dispW;
            fgCreate.displaySize.height  = dispH;
            fgCreate.maxRenderSize.width = dispW;
            fgCreate.maxRenderSize.height= dispH;
            fgCreate.backBufferFormat    = ffxApiGetSurfaceFormatDX12(scFmt);

            {
                std::lock_guard<std::mutex> fgLock(g_FgCallbackMutex);
                g_LastFfxError = g_ffxCreateContext(&g_FgCtx, &fgCreate.header, nullptr);
            }
            if (g_LastFfxError != FFX_API_RETURN_OK)
            {
                char buf[128];
                snprintf(buf, sizeof(buf), "[FfxFsr3UnityDX12] ffxCreateContext(FG) failed: %d", (int)g_LastFfxError);
                FgDiagLog(buf);
                g_FgCtx = nullptr;
                return;
            }

            g_WrappedSwapChain = proxySc;
            g_FgDisplayW = dispW;
            g_FgDisplayH = dispH;
            g_FgFlags = fgFlags;
            if (g_ffxQuery)
            {
                ffxQueryGetProviderVersion verQ{};
                verQ.header.type = FFX_API_QUERY_DESC_TYPE_GET_PROVIDER_VERSION;
                if (g_ffxQuery(&g_FgCtx, &verQ.header) == FFX_API_RETURN_OK && verQ.versionName)
                {
                    std::lock_guard<std::mutex> vLock(g_VersionMutex);
                    snprintf(g_FgVersionName, sizeof(g_FgVersionName), "%s", verQ.versionName);
                }
            }
            g_Status = kStatusReadyUpscaleAndFG;

            char buf[160];
            snprintf(buf, sizeof(buf), "[FfxFsr3UnityDX12] Created AMD FG Context (%ux%u, fmt=%d) bound to boot-time proxy swapchain!", dispW, dispH, (int)scFmt);
            FgDiagLog(buf);
        }

        if (p->reset) g_FgResetPending = true;

        ffxConfigureDescFrameGeneration cfg{};
        cfg.header.type             = FFX_API_CONFIGURE_DESC_TYPE_FRAMEGENERATION;
        cfg.header.pNext            = nullptr;
        cfg.swapChain               = g_WrappedSwapChain;
        cfg.presentCallback         = nullptr;
        cfg.frameGenerationCallback = FfxFrameGenCallback;
        cfg.frameGenerationEnabled  = p->enabled != 0;
        cfg.allowAsyncWorkloads     = p->allowAsync != 0;
        cfg.onlyPresentGenerated    = false;
        cfg.generationRect.left     = 0;
        cfg.generationRect.top      = 0;
        cfg.generationRect.width    = static_cast<int32_t>(dispW);
        cfg.generationRect.height   = static_cast<int32_t>(dispH);
        cfg.frameID                 = p->frameId;
        cfg.flags                   = (p->drawDebugTearLines ? FFX_FRAMEGENERATION_FLAG_DRAW_DEBUG_TEAR_LINES : 0) |
                                      (p->drawDebugPacingLines ? FFX_FRAMEGENERATION_FLAG_DRAW_DEBUG_PACING_LINES : 0);

        // Optional HUD-less UI Composition: pass pre-UI upscaled color buffer so AMD FG extracts & preserves crisp UI.
        // Guard: only bind HUDLessColor when its dimensions and DXGI format match the swapchain (prevents
        // HDR-vs-SDR mismatch from confusing AMD's UI extractor or triggering D3D12 validation errors).
        auto* hudlessRes = static_cast<ID3D12Resource*>(p->hudlessResource);
        bool boundHudless = false;
        if (hudlessRes)
        {
            D3D12_RESOURCE_DESC hd = hudlessRes->GetDesc();
            if (hd.Width == dispW && hd.Height == dispH && hd.SampleDesc.Count == 1 && hd.Format == scFmt)
            {
                D3D12RequestState(hudlessRes, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
                cfg.HUDLessColor = ffxApiGetResourceDX12(hudlessRes, FFX_API_RESOURCE_STATE_COMPUTE_READ);
                boundHudless = true;
            }
        }

        g_LastFfxError = g_ffxConfigure(&g_FgCtx, &cfg.header);
        if (boundHudless)
            D3D12NotifyState(hudlessRes, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, false);
    }

    void HandleFgPrepareDispatch(const FfxUnityFrameGenParams* p)
    {
        if (!p || !g_FgCtx || !HasD3D12() || !g_ffxDispatch || !p->enabled)
            return;

        UnityGraphicsD3D12RecordingState recState{};
        if (!D3D12GetRecordingState(&recState) || !recState.commandList)
            return;

        std::lock_guard<std::mutex> lock(g_Mutex);
        auto* depthRes = static_cast<ID3D12Resource*>(p->depthResource);
        auto* mvRes    = static_cast<ID3D12Resource*>(p->motionVectorsResource);
        if (!depthRes || !mvRes) return;

        D3D12RequestState(depthRes, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        D3D12RequestState(mvRes,    D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);

        ffxDispatchDescFrameGenerationPrepareCameraInfo camInfo{};
        camInfo.header.type  = FFX_API_DISPATCH_DESC_TYPE_FRAMEGENERATION_PREPARE_CAMERAINFO;
        camInfo.header.pNext = nullptr;
        std::memcpy(camInfo.cameraPosition, p->cameraPos,     sizeof(float) * 3);
        std::memcpy(camInfo.cameraUp,       p->cameraUp,      sizeof(float) * 3);
        std::memcpy(camInfo.cameraRight,    p->cameraRight,   sizeof(float) * 3);
        std::memcpy(camInfo.cameraForward,  p->cameraForward, sizeof(float) * 3);

        ffxDispatchDescFrameGenerationPrepare prep{};
        prep.header.type            = FFX_API_DISPATCH_DESC_TYPE_FRAMEGENERATION_PREPARE;
        prep.header.pNext           = &camInfo.header;
        prep.frameID                = p->frameId;
        prep.flags                  = 0;
        prep.commandList            = recState.commandList;
        prep.renderSize.width       = p->renderWidth;
        prep.renderSize.height      = p->renderHeight;
        prep.jitterOffset.x         = p->jitterX;
        prep.jitterOffset.y         = p->jitterY;
        prep.motionVectorScale.x    = p->mvScaleX;
        prep.motionVectorScale.y    = p->mvScaleY;
        prep.frameTimeDelta         = p->frameTimeDeltaMs > 0.01f ? p->frameTimeDeltaMs : 16.67f;
        prep.cameraNear             = p->cameraNear;
        prep.cameraFar              = p->cameraFar;
        prep.cameraFovAngleVertical = p->cameraFovVerticalRad;
        prep.viewSpaceToMetersFactor = 1.0f;
        prep.depth                  = ffxApiGetResourceDX12(depthRes, FFX_API_RESOURCE_STATE_COMPUTE_READ);
        prep.motionVectors          = ffxApiGetResourceDX12(mvRes,    FFX_API_RESOURCE_STATE_COMPUTE_READ);

        g_LastFfxError = g_ffxDispatch(&g_FgCtx, &prep.header);

        D3D12NotifyState(depthRes, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, false);
        D3D12NotifyState(mvRes,    D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, false);
    }

    void UNITY_INTERFACE_API OnRenderEventAndData(int eventId, void* data)
    {
        switch (eventId)
        {
        case kEventUpscaleDispatch:
            HandleUpscaleDispatch(static_cast<const FfxUnityUpscaleParams*>(data));
            break;
        case kEventFgPrepareDispatch:
            HandleFgPrepareDispatch(static_cast<const FfxUnityFrameGenParams*>(data));
            break;
        case kEventFgConfigure:
            HandleFgConfigure(static_cast<const FfxUnityFrameGenParams*>(data));
            break;
        case kEventShutdown:
        {
            std::lock_guard<std::mutex> lock(g_Mutex);
            DestroyFrameGenContexts();
            DestroyUpscaleContext();
            break;
        }
        default:
            break;
        }
    }

    void UNITY_INTERFACE_API OnGraphicsDeviceEvent(UnityGfxDeviceEventType eventType)
    {
        if (eventType == kUnityGfxDeviceEventInitialize)
        {
            if (g_UnityGraphics && g_UnityGraphics->GetRenderer() == kUnityGfxRendererD3D12)
            {
                // Support Unity 6.1-6.3+ (IUnityGraphicsD3D12v8) AND Unity 6.0 LTS (IUnityGraphicsD3D12v7)
                g_D3D12v8 = g_UnityInterfaces->Get<IUnityGraphicsD3D12v8>();
                if (!g_D3D12v8)
                    g_D3D12v7 = g_UnityInterfaces->Get<IUnityGraphicsD3D12v7>();

                if (HasD3D12())
                {
                    // Configure render-thread events (CommandRecordingState access, zero per-frame GPU flushes!)
                    UnityD3D12PluginEventConfig renderCfg{};
                    renderCfg.graphicsQueueAccess = kUnityD3D12GraphicsQueueAccess_DontCare;
                    renderCfg.flags = kUnityD3D12EventConfigFlag_ModifiesCommandBuffersState;
                    renderCfg.ensureActiveRenderTextureIsBound = false;
                    D3D12ConfigureEvent(kEventUpscaleDispatch,   &renderCfg);
                    D3D12ConfigureEvent(kEventFgPrepareDispatch, &renderCfg);
                    D3D12ConfigureEvent(kEventFgConfigure,       &renderCfg);

                    // Only shutdown flushes the queue
                    UnityD3D12PluginEventConfig queueCfg{};
                    queueCfg.graphicsQueueAccess = kUnityD3D12GraphicsQueueAccess_Allow;
                    queueCfg.flags = kUnityD3D12EventConfigFlag_FlushCommandBuffers | kUnityD3D12EventConfigFlag_SyncWorkerThreads;
                    queueCfg.ensureActiveRenderTextureIsBound = false;
                    D3D12ConfigureEvent(kEventShutdown, &queueCfg);

                    if (!IsGpuSupportedForFsr3(D3D12GetDevice()))
                    {
                        g_Status = kStatusUnsupportedGpu;
                        FgDiagLog("[FfxFsr3UnityDX12] GPU does not support D3D12 SM 6.2 + WaveOps; falling back to Compute Shader.");
                    }
                    else if (LoadAmdFidelityFXDll())
                    {
                        g_Status = kStatusReadyUpscaleOnly;
                    }
                }
            }
            else
            {
                g_Status = kStatusNotD3D12;
            }
        }
        else if (eventType == kUnityGfxDeviceEventShutdown)
        {
            std::lock_guard<std::mutex> lock(g_Mutex);
            DestroyFrameGenContexts();
            DestroyUpscaleContext();
            g_D3D12v8 = nullptr;
            g_D3D12v7 = nullptr;
        }
    }
} // anonymous namespace

extern "C"
{
    void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unityInterfaces)
    {
        g_UnityInterfaces = unityInterfaces;
        g_UnityGraphics   = g_UnityInterfaces->Get<IUnityGraphics>();
        if (g_UnityGraphics)
        {
            g_UnityGraphics->RegisterDeviceEventCallback(OnGraphicsDeviceEvent);
            OnGraphicsDeviceEvent(kUnityGfxDeviceEventInitialize);
        }
    }

    void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
    {
        if (g_UnityGraphics)
            g_UnityGraphics->UnregisterDeviceEventCallback(OnGraphicsDeviceEvent);
        std::lock_guard<std::mutex> lock(g_Mutex);
        DestroyFrameGenContexts();
        DestroyUpscaleContext();
    }

    UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_GetRenderEventAndDataFunc()
    {
        return OnRenderEventAndData;
    }

    int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_GetStatus()
    {
        return g_Status;
    }

    int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_GetLastError()
    {
        return static_cast<int32_t>(g_LastFfxError);
    }

    uint64_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_GetDispatchCount()
    {
        return g_DispatchCount;
    }

    int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_IsNativeReady()
    {
        return (g_Status == kStatusReadyUpscaleOnly || g_Status == kStatusReadyUpscaleAndFG) ? 1 : 0;
    }

    int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_IsFrameGenActive()
    {
        return (g_Status == kStatusReadyUpscaleAndFG && g_FgCtx != nullptr) ? 1 : 0;
    }

    int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_GetSdkGeneration()
    {
        return g_SdkGeneration;
    }

    int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_GetUpscalerVersion(char* outBuf, int32_t bufLen)
    {
        if (!outBuf || bufLen <= 0) return 0;
        std::lock_guard<std::mutex> lock(g_VersionMutex);
        return snprintf(outBuf, static_cast<size_t>(bufLen), "%s", g_UpscaleVersionName[0] ? g_UpscaleVersionName : (g_SdkGeneration == 2 ? "SDK 2.x" : "3.1.3"));
    }

    int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_GetFrameGenVersion(char* outBuf, int32_t bufLen)
    {
        if (!outBuf || bufLen <= 0) return 0;
        std::lock_guard<std::mutex> lock(g_VersionMutex);
        return snprintf(outBuf, static_cast<size_t>(bufLen), "%s", g_FgVersionName[0] ? g_FgVersionName : (g_SdkGeneration == 2 ? "SDK 2.x" : "3.1.3"));
    }

    float UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_QueryUpscaleRatio(uint32_t qualityMode)
    {
        if (!LoadAmdFidelityFXDll() || !g_ffxQuery) return 1.5f;
        float ratio = 1.5f;
        ffxQueryDescUpscaleGetUpscaleRatioFromQualityMode q{};
        q.header.type = FFX_API_QUERY_DESC_TYPE_UPSCALE_GETUPSCALERATIOFROMQUALITYMODE;
        q.qualityMode = qualityMode;
        q.pOutUpscaleRatio = &ratio;
        g_ffxQuery(nullptr, &q.header);
        return ratio;
    }

    int32_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_QueryJitterPhaseCount(uint32_t renderW, uint32_t displayW)
    {
        if (!LoadAmdFidelityFXDll() || !g_ffxQuery) return 8;
        int32_t phases = 8;
        ffxQueryDescUpscaleGetJitterPhaseCount q{};
        q.header.type  = FFX_API_QUERY_DESC_TYPE_UPSCALE_GETJITTERPHASECOUNT;
        q.renderWidth  = renderW;
        q.displayWidth = displayW;
        q.pOutPhaseCount = &phases;
        g_ffxQuery(nullptr, &q.header);
        return phases;
    }

    void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnity_QueryJitterOffset(int32_t index, int32_t phaseCount, float* outX, float* outY)
    {
        if (!LoadAmdFidelityFXDll() || !g_ffxQuery)
        {
            if (outX) *outX = 0.0f;
            if (outY) *outY = 0.0f;
            return;
        }
        ffxQueryDescUpscaleGetJitterOffset q{};
        q.header.type = FFX_API_QUERY_DESC_TYPE_UPSCALE_GETJITTEROFFSET;
        q.index       = index;
        q.phaseCount  = phaseCount;
        q.pOutX       = outX;
        q.pOutY       = outY;
        g_ffxQuery(nullptr, &q.header);
    }
}

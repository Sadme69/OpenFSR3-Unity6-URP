// ============================================================================
// AMD FidelityFX FSR 3.1.3 Boot-Time DXGI SwapChain Interposer for Unity DX12
// Intercepts IDXGIFactory2::CreateSwapChainForHwnd at game startup and creates
// AMD's official FfxFrameInterpolationSwapChain from Frame 0.
// Place alongside <Game>.exe + amd_fidelityfx_dx12.dll.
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
#include <mutex>

#include "ffx_api/ffx_api.h"
#include "ffx_api/ffx_api_types.h"
#include "ffx_api/ffx_framegeneration.h"
#include "ffx_api/dx12/ffx_api_dx12.h"

namespace
{
    HMODULE g_RealDxgi = nullptr;
    HMODULE g_AmdDll   = nullptr;

    using PfnCreateDXGIFactory  = HRESULT(WINAPI*)(REFIID, void**);
    using PfnCreateDXGIFactory1 = HRESULT(WINAPI*)(REFIID, void**);
    using PfnCreateDXGIFactory2 = HRESULT(WINAPI*)(UINT, REFIID, void**);
    using PfnDXGIDeclareAdapterRemovalSupport = HRESULT(WINAPI*)();
    using PfnDXGIGetDebugInterface1 = HRESULT(WINAPI*)(UINT, REFIID, void**);

    PfnCreateDXGIFactory  g_RealCreateDXGIFactory  = nullptr;
    PfnCreateDXGIFactory1 g_RealCreateDXGIFactory1 = nullptr;
    PfnCreateDXGIFactory2 g_RealCreateDXGIFactory2 = nullptr;
    PfnDXGIDeclareAdapterRemovalSupport g_RealDeclareAdapterRemoval = nullptr;
    PfnDXGIGetDebugInterface1 g_RealGetDebugInterface1 = nullptr;

    PfnFfxCreateContext  g_ffxCreateContext  = nullptr;
    PfnFfxDestroyContext g_ffxDestroyContext = nullptr;

    ffxContext       g_FgSwapChainCtx = nullptr;
    IDXGISwapChain4* g_FgSwapChain    = nullptr;
    DXGI_FORMAT      g_FgFormat       = DXGI_FORMAT_R8G8B8A8_UNORM;
    uint32_t         g_FgWidth        = 0;
    uint32_t         g_FgHeight       = 0;
    std::mutex       g_ProxyMutex;

    void ProxyLog(const char* msg)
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

    bool EnsureRealDxgi()
    {
        std::lock_guard<std::mutex> lock(g_ProxyMutex);
        if (g_RealDxgi) return true;
        wchar_t sysPath[MAX_PATH] = {};
        UINT sysLen = GetSystemDirectoryW(sysPath, MAX_PATH);
        if (sysLen == 0 || sysLen >= MAX_PATH - 12) return false;
        wcscat_s(sysPath, L"\\dxgi.dll");
        // Strictly load system dxgi.dll from System32 (prevents DLL search-order hijacking)
        g_RealDxgi = LoadLibraryExW(sysPath, nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!g_RealDxgi) return false;

        g_RealCreateDXGIFactory  = reinterpret_cast<PfnCreateDXGIFactory>(GetProcAddress(g_RealDxgi, "CreateDXGIFactory"));
        g_RealCreateDXGIFactory1 = reinterpret_cast<PfnCreateDXGIFactory1>(GetProcAddress(g_RealDxgi, "CreateDXGIFactory1"));
        g_RealCreateDXGIFactory2 = reinterpret_cast<PfnCreateDXGIFactory2>(GetProcAddress(g_RealDxgi, "CreateDXGIFactory2"));
        g_RealDeclareAdapterRemoval = reinterpret_cast<PfnDXGIDeclareAdapterRemovalSupport>(GetProcAddress(g_RealDxgi, "DXGIDeclareAdapterRemovalSupport"));
        g_RealGetDebugInterface1 = reinterpret_cast<PfnDXGIGetDebugInterface1>(GetProcAddress(g_RealDxgi, "DXGIGetDebugInterface1"));
        return true;
    }

    bool EnsureAmdDll()
    {
        std::lock_guard<std::mutex> lock(g_ProxyMutex);
        if (g_AmdDll && g_ffxCreateContext) return true;

        // Resolve absolute path relative to the game executable directory (never CWD or PATH — prevents CWE-427 DLL hijacking)
        // Prefer AMD FSR SDK v2.4.0 ("Redstone": amd_fidelityfx_loader_dx12.dll -> ML FG 4.0.2 / Swapchain 4.0.0 & Analytical FG 3.1.6 / Swapchain 3.1.7)
        // and fall back automatically to bundled v1.1.4 (amd_fidelityfx_dx12.dll).
        wchar_t exeDir[MAX_PATH] = {};
        DWORD exeLen = GetModuleFileNameW(nullptr, exeDir, MAX_PATH);
        if (exeLen == 0 || exeLen >= MAX_PATH) return false;
        wchar_t* slash = wcsrchr(exeDir, L'\\');
        if (!slash) return false;
        *(slash + 1) = L'\0';

        auto tryLoadFromDir = [](const wchar_t* dirWithSlash) -> HMODULE
        {
            // Only load v2.4.0 loader if its companion framegeneration DLL is present in the same folder
            wchar_t fgCheck[MAX_PATH] = {};
            if (swprintf_s(fgCheck, L"%samd_fidelityfx_framegeneration_dx12.dll", dirWithSlash) > 0 &&
                GetFileAttributesW(fgCheck) != INVALID_FILE_ATTRIBUTES)
            {
                wchar_t loaderFull[MAX_PATH] = {};
                if (swprintf_s(loaderFull, L"%samd_fidelityfx_loader_dx12.dll", dirWithSlash) > 0)
                {
                    HMODULE mod = LoadLibraryExW(loaderFull, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
                    if (mod) return mod;
                }
            }
            wchar_t v1Full[MAX_PATH] = {};
            if (swprintf_s(v1Full, L"%samd_fidelityfx_dx12.dll", dirWithSlash) > 0)
            {
                return LoadLibraryExW(v1Full, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
            }
            return nullptr;
        };

        g_AmdDll = tryLoadFromDir(exeDir);

        if (!g_AmdDll)
        {
            // Also try <ExeDir>\*_Data\Plugins\x86_64\ for both v2.4.0 loader and v1.1.4
            wchar_t pattern[MAX_PATH] = {};
            if (swprintf_s(pattern, L"%s*_Data", exeDir) > 0)
            {
                WIN32_FIND_DATAW fd{};
                HANDLE h = FindFirstFileW(pattern, &fd);
                if (h != INVALID_HANDLE_VALUE)
                {
                    if ((fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
                    {
                        wchar_t subDir[MAX_PATH] = {};
                        if (swprintf_s(subDir, L"%s%s\\Plugins\\x86_64\\", exeDir, fd.cFileName) > 0)
                        {
                            g_AmdDll = tryLoadFromDir(subDir);
                        }
                    }
                    FindClose(h);
                }
            }
        }
        if (!g_AmdDll) return false;
        g_ffxCreateContext  = reinterpret_cast<PfnFfxCreateContext>(GetProcAddress(g_AmdDll, "ffxCreateContext"));
        g_ffxDestroyContext = reinterpret_cast<PfnFfxDestroyContext>(GetProcAddress(g_AmdDll, "ffxDestroyContext"));
        return g_ffxCreateContext != nullptr;
    }

    // Verify GPU supports D3D12 Shader Model 6.2 + WaveOps (required by AMD FSR 3.1.3 Frame Generation)
    bool IsQueueGpuSupported(ID3D12CommandQueue* queue)
    {
        if (!queue) return false;
        ID3D12Device* dev = nullptr;
        if (FAILED(queue->GetDevice(__uuidof(ID3D12Device), reinterpret_cast<void**>(&dev))) || !dev)
            return false;

        D3D12_FEATURE_DATA_SHADER_MODEL sm{ D3D_SHADER_MODEL_6_2 };
        bool hasSm62 = SUCCEEDED(dev->CheckFeatureSupport(D3D12_FEATURE_SHADER_MODEL, &sm, sizeof(sm))) &&
                       sm.HighestShaderModel >= D3D_SHADER_MODEL_6_2;

        D3D12_FEATURE_DATA_D3D12_OPTIONS1 opts1{};
        bool hasWaveOps = SUCCEEDED(dev->CheckFeatureSupport(D3D12_FEATURE_D3D12_OPTIONS1, &opts1, sizeof(opts1))) &&
                          opts1.WaveOps == TRUE;

        dev->Release();
        return hasSm62 && hasWaveOps;
    }

    // Minimal COM wrapper around IDXGIFactory7 that intercepts CreateSwapChainForHwnd
    class FfxProxyFactory final : public IDXGIFactory7
    {
        IDXGIFactory* m_Real = nullptr;
        std::atomic<ULONG> m_Ref{1};

        IDXGIFactory1* F1() const { IDXGIFactory1* p = nullptr; m_Real->QueryInterface(__uuidof(IDXGIFactory1), reinterpret_cast<void**>(&p)); return p; }
        IDXGIFactory2* F2() const { IDXGIFactory2* p = nullptr; m_Real->QueryInterface(__uuidof(IDXGIFactory2), reinterpret_cast<void**>(&p)); return p; }
        IDXGIFactory3* F3() const { IDXGIFactory3* p = nullptr; m_Real->QueryInterface(__uuidof(IDXGIFactory3), reinterpret_cast<void**>(&p)); return p; }
        IDXGIFactory4* F4() const { IDXGIFactory4* p = nullptr; m_Real->QueryInterface(__uuidof(IDXGIFactory4), reinterpret_cast<void**>(&p)); return p; }
        IDXGIFactory5* F5() const { IDXGIFactory5* p = nullptr; m_Real->QueryInterface(__uuidof(IDXGIFactory5), reinterpret_cast<void**>(&p)); return p; }
        IDXGIFactory6* F6() const { IDXGIFactory6* p = nullptr; m_Real->QueryInterface(__uuidof(IDXGIFactory6), reinterpret_cast<void**>(&p)); return p; }
        IDXGIFactory7* F7() const { IDXGIFactory7* p = nullptr; m_Real->QueryInterface(__uuidof(IDXGIFactory7), reinterpret_cast<void**>(&p)); return p; }

    public:
        explicit FfxProxyFactory(IDXGIFactory* real) : m_Real(real) {}
        ~FfxProxyFactory() { if (m_Real) m_Real->Release(); }

        HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override
        {
            if (!ppv) return E_POINTER;
            if (riid == __uuidof(IUnknown) || riid == __uuidof(IDXGIObject) ||
                riid == __uuidof(IDXGIFactory) || riid == __uuidof(IDXGIFactory1) ||
                riid == __uuidof(IDXGIFactory2) || riid == __uuidof(IDXGIFactory3) ||
                riid == __uuidof(IDXGIFactory4) || riid == __uuidof(IDXGIFactory5) ||
                riid == __uuidof(IDXGIFactory6) || riid == __uuidof(IDXGIFactory7))
            {
                // Verify underlying factory actually supports requested IID
                void* tmp = nullptr;
                HRESULT hr = m_Real->QueryInterface(riid, &tmp);
                if (FAILED(hr)) return hr;
                static_cast<IUnknown*>(tmp)->Release();
                AddRef();
                *ppv = this;
                return S_OK;
            }
            return m_Real->QueryInterface(riid, ppv);
        }

        ULONG STDMETHODCALLTYPE AddRef() override { return ++m_Ref; }
        ULONG STDMETHODCALLTYPE Release() override
        {
            ULONG r = --m_Ref;
            if (r == 0) delete this;
            return r;
        }

        // IDXGIObject
        HRESULT STDMETHODCALLTYPE SetPrivateData(REFGUID Name, UINT DataSize, const void* pData) override { return m_Real->SetPrivateData(Name, DataSize, pData); }
        HRESULT STDMETHODCALLTYPE SetPrivateDataInterface(REFGUID Name, const IUnknown* pUnknown) override { return m_Real->SetPrivateDataInterface(Name, pUnknown); }
        HRESULT STDMETHODCALLTYPE GetPrivateData(REFGUID Name, UINT* pDataSize, void* pData) override { return m_Real->GetPrivateData(Name, pDataSize, pData); }
        HRESULT STDMETHODCALLTYPE GetParent(REFIID riid, void** ppParent) override { return m_Real->GetParent(riid, ppParent); }

        // IDXGIFactory
        HRESULT STDMETHODCALLTYPE EnumAdapters(UINT Adapter, IDXGIAdapter** ppAdapter) override { return m_Real->EnumAdapters(Adapter, ppAdapter); }
        HRESULT STDMETHODCALLTYPE MakeWindowAssociation(HWND WindowHandle, UINT Flags) override { return m_Real->MakeWindowAssociation(WindowHandle, Flags); }
        HRESULT STDMETHODCALLTYPE GetWindowAssociation(HWND* pWindowHandle) override { return m_Real->GetWindowAssociation(pWindowHandle); }
        HRESULT STDMETHODCALLTYPE CreateSwapChain(IUnknown* pDevice, DXGI_SWAP_CHAIN_DESC* pDesc, IDXGISwapChain** ppSwapChain) override { return m_Real->CreateSwapChain(pDevice, pDesc, ppSwapChain); }
        HRESULT STDMETHODCALLTYPE CreateSoftwareAdapter(HMODULE Module, IDXGIAdapter** ppAdapter) override { return m_Real->CreateSoftwareAdapter(Module, ppAdapter); }

        // IDXGIFactory1
        HRESULT STDMETHODCALLTYPE EnumAdapters1(UINT Adapter, IDXGIAdapter1** ppAdapter) override { auto* f = F1(); if (!f) return E_NOINTERFACE; auto hr = f->EnumAdapters1(Adapter, ppAdapter); f->Release(); return hr; }
        BOOL    STDMETHODCALLTYPE IsCurrent() override { auto* f = F1(); if (!f) return FALSE; auto r = f->IsCurrent(); f->Release(); return r; }

        // IDXGIFactory2 — INTERCEPT CreateSwapChainForHwnd!
        BOOL    STDMETHODCALLTYPE IsWindowedStereoEnabled() override { auto* f = F2(); if (!f) return FALSE; auto r = f->IsWindowedStereoEnabled(); f->Release(); return r; }

        HRESULT STDMETHODCALLTYPE CreateSwapChainForHwnd(
            IUnknown* pDevice,
            HWND hWnd,
            const DXGI_SWAP_CHAIN_DESC1* pDesc,
            const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* pFullscreenDesc,
            IDXGIOutput* pRestrictToOutput,
            IDXGISwapChain1** ppSwapChain) override
        {
            ID3D12CommandQueue* queue = nullptr;
            // Only wrap primary flip-model DX12 game swapchains on SM 6.2+ GPUs (skip helper/video swapchains & legacy GPUs)
            bool isFlipModel = pDesc && (pDesc->SwapEffect == DXGI_SWAP_EFFECT_FLIP_DISCARD ||
                                         pDesc->SwapEffect == DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL);
            bool isGameSwapChain = isFlipModel && pDesc->BufferCount >= 2 &&
                                   (pDesc->Width == 0 || pDesc->Width >= 128) &&
                                   (pDesc->Height == 0 || pDesc->Height >= 128);
            if (pDevice && isGameSwapChain && ppSwapChain && !g_FgSwapChain &&
                SUCCEEDED(pDevice->QueryInterface(__uuidof(ID3D12CommandQueue), reinterpret_cast<void**>(&queue))) &&
                queue && IsQueueGpuSupported(queue) && EnsureAmdDll())
            {
                DXGI_SWAP_CHAIN_DESC1 descCopy = *pDesc;
                DXGI_SWAP_CHAIN_FULLSCREEN_DESC fsCopy{};
                DXGI_SWAP_CHAIN_FULLSCREEN_DESC* fsPtr = nullptr;
                if (pFullscreenDesc) { fsCopy = *pFullscreenDesc; fsPtr = &fsCopy; }

                IDXGISwapChain4* ffxSc = nullptr;
                ffxCreateContextDescFrameGenerationSwapChainForHwndDX12 ffxDesc{};
                ffxDesc.header.type    = FFX_API_CREATE_CONTEXT_DESC_TYPE_FRAMEGENERATIONSWAPCHAIN_FOR_HWND_DX12;
                ffxDesc.header.pNext   = nullptr;
                ffxDesc.swapchain      = &ffxSc;
                ffxDesc.hwnd           = hWnd;
                ffxDesc.desc           = &descCopy;
                ffxDesc.fullscreenDesc = fsPtr;
                ffxDesc.dxgiFactory    = m_Real;
                ffxDesc.gameQueue      = queue;

                ffxReturnCode_t rc = g_ffxCreateContext(&g_FgSwapChainCtx, &ffxDesc.header, nullptr);
                queue->Release();

                if (rc == FFX_API_RETURN_OK && ffxSc != nullptr)
                {
                    g_FgSwapChain = ffxSc;
                    g_FgFormat    = descCopy.Format;
                    g_FgWidth     = descCopy.Width;
                    g_FgHeight    = descCopy.Height;
                    *ppSwapChain  = ffxSc;
                    char buf[256];
                    snprintf(buf, sizeof(buf), "[FfxDxgiProxy] SUCCESS: Created AMD FfxFrameInterpolationSwapChain (%ux%u, fmt=%d) from Frame 0!", g_FgWidth, g_FgHeight, (int)g_FgFormat);
                    ProxyLog(buf);
                    return S_OK;
                }
                else
                {
                    char buf[128];
                    snprintf(buf, sizeof(buf), "[FfxDxgiProxy] ffxCreateContext(FGSwapChain) returned %d; falling back to native swapchain.", (int)rc);
                    ProxyLog(buf);
                }
            }
            else if (queue)
            {
                queue->Release();
            }

            auto* f = F2();
            if (!f) return E_NOINTERFACE;
            HRESULT hr = f->CreateSwapChainForHwnd(pDevice, hWnd, pDesc, pFullscreenDesc, pRestrictToOutput, ppSwapChain);
            f->Release();
            return hr;
        }

        HRESULT STDMETHODCALLTYPE CreateSwapChainForCoreWindow(IUnknown* pDevice, IUnknown* pWindow, const DXGI_SWAP_CHAIN_DESC1* pDesc, IDXGIOutput* pRestrictToOutput, IDXGISwapChain1** ppSwapChain) override { auto* f = F2(); if (!f) return E_NOINTERFACE; auto hr = f->CreateSwapChainForCoreWindow(pDevice, pWindow, pDesc, pRestrictToOutput, ppSwapChain); f->Release(); return hr; }
        HRESULT STDMETHODCALLTYPE GetSharedResourceAdapterLuid(HANDLE hResource, LUID* pLuid) override { auto* f = F2(); if (!f) return E_NOINTERFACE; auto hr = f->GetSharedResourceAdapterLuid(hResource, pLuid); f->Release(); return hr; }
        HRESULT STDMETHODCALLTYPE RegisterStereoStatusWindow(HWND WindowHandle, UINT wMsg, DWORD* pdwCookie) override { auto* f = F2(); if (!f) return E_NOINTERFACE; auto hr = f->RegisterStereoStatusWindow(WindowHandle, wMsg, pdwCookie); f->Release(); return hr; }
        HRESULT STDMETHODCALLTYPE RegisterStereoStatusEvent(HANDLE hEvent, DWORD* pdwCookie) override { auto* f = F2(); if (!f) return E_NOINTERFACE; auto hr = f->RegisterStereoStatusEvent(hEvent, pdwCookie); f->Release(); return hr; }
        void    STDMETHODCALLTYPE UnregisterStereoStatus(DWORD dwCookie) override { auto* f = F2(); if (f) { f->UnregisterStereoStatus(dwCookie); f->Release(); } }
        HRESULT STDMETHODCALLTYPE RegisterOcclusionStatusWindow(HWND WindowHandle, UINT wMsg, DWORD* pdwCookie) override { auto* f = F2(); if (!f) return E_NOINTERFACE; auto hr = f->RegisterOcclusionStatusWindow(WindowHandle, wMsg, pdwCookie); f->Release(); return hr; }
        HRESULT STDMETHODCALLTYPE RegisterOcclusionStatusEvent(HANDLE hEvent, DWORD* pdwCookie) override { auto* f = F2(); if (!f) return E_NOINTERFACE; auto hr = f->RegisterOcclusionStatusEvent(hEvent, pdwCookie); f->Release(); return hr; }
        void    STDMETHODCALLTYPE UnregisterOcclusionStatus(DWORD dwCookie) override { auto* f = F2(); if (f) { f->UnregisterOcclusionStatus(dwCookie); f->Release(); } }
        HRESULT STDMETHODCALLTYPE CreateSwapChainForComposition(IUnknown* pDevice, const DXGI_SWAP_CHAIN_DESC1* pDesc, IDXGIOutput* pRestrictToOutput, IDXGISwapChain1** ppSwapChain) override { auto* f = F2(); if (!f) return E_NOINTERFACE; auto hr = f->CreateSwapChainForComposition(pDevice, pDesc, pRestrictToOutput, ppSwapChain); f->Release(); return hr; }

        // IDXGIFactory3
        UINT    STDMETHODCALLTYPE GetCreationFlags() override { auto* f = F3(); if (!f) return 0; auto r = f->GetCreationFlags(); f->Release(); return r; }

        // IDXGIFactory4
        HRESULT STDMETHODCALLTYPE EnumAdapterByLuid(LUID AdapterLuid, REFIID riid, void** ppvAdapter) override { auto* f = F4(); if (!f) return E_NOINTERFACE; auto hr = f->EnumAdapterByLuid(AdapterLuid, riid, ppvAdapter); f->Release(); return hr; }
        HRESULT STDMETHODCALLTYPE EnumWarpAdapter(REFIID riid, void** ppvAdapter) override { auto* f = F4(); if (!f) return E_NOINTERFACE; auto hr = f->EnumWarpAdapter(riid, ppvAdapter); f->Release(); return hr; }

        // IDXGIFactory5
        HRESULT STDMETHODCALLTYPE CheckFeatureSupport(DXGI_FEATURE Feature, void* pFeatureSupportData, UINT FeatureSupportDataSize) override { auto* f = F5(); if (!f) return E_NOINTERFACE; auto hr = f->CheckFeatureSupport(Feature, pFeatureSupportData, FeatureSupportDataSize); f->Release(); return hr; }

        // IDXGIFactory6
        HRESULT STDMETHODCALLTYPE EnumAdapterByGpuPreference(UINT Adapter, DXGI_GPU_PREFERENCE GpuPreference, REFIID riid, void** ppvAdapter) override { auto* f = F6(); if (!f) return E_NOINTERFACE; auto hr = f->EnumAdapterByGpuPreference(Adapter, GpuPreference, riid, ppvAdapter); f->Release(); return hr; }

        // IDXGIFactory7
        HRESULT STDMETHODCALLTYPE RegisterAdaptersChangedEvent(HANDLE hEvent, DWORD* pdwCookie) override { auto* f = F7(); if (!f) return E_NOINTERFACE; auto hr = f->RegisterAdaptersChangedEvent(hEvent, pdwCookie); f->Release(); return hr; }
        HRESULT STDMETHODCALLTYPE UnregisterAdaptersChangedEvent(DWORD dwCookie) override { auto* f = F7(); if (!f) return E_NOINTERFACE; auto hr = f->UnregisterAdaptersChangedEvent(dwCookie); f->Release(); return hr; }
    };

    HRESULT WrapFactory(HRESULT hr, REFIID riid, void** ppFactory)
    {
        if (FAILED(hr) || !ppFactory || !*ppFactory) return hr;
        auto* raw = static_cast<IDXGIFactory*>(*ppFactory);
        auto* proxy = new FfxProxyFactory(raw);
        *ppFactory = proxy;
        return S_OK;
    }
}

extern "C"
{
    HRESULT WINAPI CreateDXGIFactory(REFIID riid, void** ppFactory)
    {
        if (!EnsureRealDxgi() || !g_RealCreateDXGIFactory) return E_FAIL;
        return WrapFactory(g_RealCreateDXGIFactory(riid, ppFactory), riid, ppFactory);
    }

    HRESULT WINAPI CreateDXGIFactory1(REFIID riid, void** ppFactory)
    {
        if (!EnsureRealDxgi() || !g_RealCreateDXGIFactory1) return E_FAIL;
        return WrapFactory(g_RealCreateDXGIFactory1(riid, ppFactory), riid, ppFactory);
    }

    HRESULT WINAPI CreateDXGIFactory2(UINT Flags, REFIID riid, void** ppFactory)
    {
        if (!EnsureRealDxgi() || !g_RealCreateDXGIFactory2) return E_FAIL;
        return WrapFactory(g_RealCreateDXGIFactory2(Flags, riid, ppFactory), riid, ppFactory);
    }

    HRESULT WINAPI DXGIDeclareAdapterRemovalSupport()
    {
        if (!EnsureRealDxgi() || !g_RealDeclareAdapterRemoval) return E_FAIL;
        return g_RealDeclareAdapterRemoval();
    }

    HRESULT WINAPI DXGIGetDebugInterface1(UINT Flags, REFIID riid, void** pDebug)
    {
        if (!EnsureRealDxgi() || !g_RealGetDebugInterface1) return E_FAIL;
        return g_RealGetDebugInterface1(Flags, riid, pDebug);
    }

    int32_t WINAPI FfxProxy_IsActive()
    {
        return g_FgSwapChain != nullptr ? 1 : 0;
    }

    int32_t WINAPI FfxProxy_GetSwapChain(IDXGISwapChain4** outSc, DXGI_FORMAT* outFmt, uint32_t* outW, uint32_t* outH)
    {
        std::lock_guard<std::mutex> lock(g_ProxyMutex);
        if (!g_FgSwapChain) return 0;

        // Query LIVE swapchain dimensions & format so window resizes / Alt+Tab never use stale boot-time sizes!
        DXGI_SWAP_CHAIN_DESC1 liveDesc{};
        if (SUCCEEDED(g_FgSwapChain->GetDesc1(&liveDesc)))
        {
            g_FgFormat = liveDesc.Format;
            g_FgWidth  = liveDesc.Width;
            g_FgHeight = liveDesc.Height;
        }

        if (outSc)  *outSc  = g_FgSwapChain;
        if (outFmt) *outFmt = g_FgFormat;
        if (outW)   *outW   = g_FgWidth;
        if (outH)   *outH   = g_FgHeight;
        return 1;
    }
}

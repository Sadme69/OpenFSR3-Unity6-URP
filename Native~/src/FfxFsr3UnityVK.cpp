// ============================================================================
// AMD FidelityFX FSR 3.1.3 (Upscaling) Native Vulkan Plugin for Unity 6
// Built for Unity 6 — IUnityGraphicsVulkan + AMD ffx_api v1.1.4 (amd_fidelityfx_vk)
// Supports Windows x64 Vulkan and Linux/Steam Deck Vulkan (via dlopen).
// License: MIT
// ============================================================================

#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#else
#include <dlfcn.h>
#endif

#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <mutex>

#include <vulkan/vulkan.h>

#include "IUnityInterface.h"
#include "IUnityGraphics.h"
#include "IUnityGraphicsVulkan.h"

#include "ffx_api/ffx_api.h"
#include "ffx_api/ffx_api_types.h"
#include "ffx_api/ffx_upscale.h"
#include "ffx_api/vk/ffx_api_vk.h"

static constexpr int kEventUpscaleDispatch = 1001;
static constexpr int kEventShutdown        = 1004;

enum FfxUnityVkStatus : int32_t
{
    kVkStatusUninitialized       = 0,
    kVkStatusReadyUpscaleOnly    = 1,
    kVkStatusNotVulkan           = -1,
    kVkStatusAmdDllMissing       = -2,
    kVkStatusContextCreateFailed = -3,
};

// Matches C# FfxUnityUpscaleParams (StructLayout.Sequential)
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

namespace
{
    IUnityInterfaces*     g_UnityInterfaces = nullptr;
    IUnityGraphics*       g_UnityGraphics   = nullptr;
    IUnityGraphicsVulkan* g_Vulkan          = nullptr;

#ifdef _WIN32
    HMODULE g_AmdVkModule = nullptr;
#else
    void*   g_AmdVkModule = nullptr;
#endif

    PfnFfxCreateContext   g_ffxCreateContext  = nullptr;
    PfnFfxDestroyContext  g_ffxDestroyContext = nullptr;
    PfnFfxConfigure       g_ffxConfigure      = nullptr;
    PfnFfxQuery           g_ffxQuery          = nullptr;
    PfnFfxDispatch        g_ffxDispatch       = nullptr;

    ffxContext            g_UpscaleCtx        = nullptr;
    uint32_t              g_UpscaleMaxW       = 0;
    uint32_t              g_UpscaleMaxH       = 0;
    uint32_t              g_UpscaleFlags      = 0;

    std::atomic<int32_t>  g_Status{kVkStatusUninitialized};
    std::atomic<int32_t>  g_LastFfxError{FFX_API_RETURN_OK};
    std::atomic<uint64_t> g_DispatchCount{0};
    std::atomic<int32_t>  g_SdkGeneration{0};
    char                  g_UpscaleVersionName[64] = {};
    std::mutex            g_Mutex;
    std::mutex            g_DllLoadMutex;
    std::mutex            g_VersionMutex;

    bool LoadAmdVulkanDll()
    {
        std::lock_guard<std::mutex> lock(g_DllLoadMutex);
        if (g_AmdVkModule && g_ffxCreateContext)
            return true;

#ifdef _WIN32
        auto tryLoadFromDir = [](const wchar_t* dirWithSlash) -> HMODULE
        {
            wchar_t upscalerCheck[MAX_PATH] = {};
            if (swprintf_s(upscalerCheck, L"%samd_fidelityfx_upscaler_vk.dll", dirWithSlash) > 0 &&
                GetFileAttributesW(upscalerCheck) != INVALID_FILE_ATTRIBUTES)
            {
                wchar_t loaderFull[MAX_PATH] = {};
                if (swprintf_s(loaderFull, L"%samd_fidelityfx_loader_vk.dll", dirWithSlash) > 0)
                {
                    HMODULE mod = LoadLibraryExW(loaderFull, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
                    if (mod) { g_SdkGeneration = 2; return mod; }
                }
            }
            wchar_t v1Full[MAX_PATH] = {};
            if (swprintf_s(v1Full, L"%samd_fidelityfx_vk.dll", dirWithSlash) > 0)
            {
                HMODULE mod = LoadLibraryExW(v1Full, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
                if (mod) { g_SdkGeneration = 1; return mod; }
            }
            return nullptr;
        };

        // Inside Unity Editor only, check <Project>/Assets/Plugins/x86_64/ first for 1-click SDK v2.4.0 installs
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
                    g_AmdVkModule = tryLoadFromDir(assetsDir);
                }
            }
        }

        HMODULE selfMod = nullptr;
        if (!g_AmdVkModule && GetModuleHandleExW(
                GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                reinterpret_cast<LPCWSTR>(&LoadAmdVulkanDll),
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
                    g_AmdVkModule = tryLoadFromDir(path);
                }
            }
        }
        if (!g_AmdVkModule)
        {
            wchar_t exePath[MAX_PATH] = {};
            DWORD len = GetModuleFileNameW(nullptr, exePath, MAX_PATH);
            if (len > 0 && len < MAX_PATH)
            {
                wchar_t* slash = wcsrchr(exePath, L'\\');
                if (slash)
                {
                    *(slash + 1) = L'\0';
                    g_AmdVkModule = tryLoadFromDir(exePath);
                }
            }
        }
        if (!g_AmdVkModule) { g_Status = kVkStatusAmdDllMissing; return false; }

        g_ffxCreateContext  = reinterpret_cast<PfnFfxCreateContext>(GetProcAddress(g_AmdVkModule, "ffxCreateContext"));
        g_ffxDestroyContext = reinterpret_cast<PfnFfxDestroyContext>(GetProcAddress(g_AmdVkModule, "ffxDestroyContext"));
        g_ffxConfigure      = reinterpret_cast<PfnFfxConfigure>(GetProcAddress(g_AmdVkModule, "ffxConfigure"));
        g_ffxQuery          = reinterpret_cast<PfnFfxQuery>(GetProcAddress(g_AmdVkModule, "ffxQuery"));
        g_ffxDispatch       = reinterpret_cast<PfnFfxDispatch>(GetProcAddress(g_AmdVkModule, "ffxDispatch"));
#else
        // Resolve absolute path relative to this plugin's .so directory first (prevents CWE-427 LD_LIBRARY_PATH hijacking)
        Dl_info dlInfo{};
        if (dladdr(reinterpret_cast<void*>(&LoadAmdVulkanDll), &dlInfo) != 0 && dlInfo.dli_fname)
        {
            char soPath[1024] = {};
            std::strncpy(soPath, dlInfo.dli_fname, sizeof(soPath) - 1);
            char* slash = std::strrchr(soPath, '/');
            if (slash && static_cast<size_t>((slash + 1) - soPath) + 26 < sizeof(soPath))
            {
                std::strcpy(slash + 1, "libamd_fidelityfx_vk.so");
                g_AmdVkModule = dlopen(soPath, RTLD_NOW | RTLD_LOCAL);
            }
        }
        if (!g_AmdVkModule)
            g_AmdVkModule = dlopen("libamd_fidelityfx_vk.so", RTLD_NOW | RTLD_LOCAL);
        if (!g_AmdVkModule) { g_Status = kVkStatusAmdDllMissing; return false; }

        g_ffxCreateContext  = reinterpret_cast<PfnFfxCreateContext>(dlsym(g_AmdVkModule, "ffxCreateContext"));
        g_ffxDestroyContext = reinterpret_cast<PfnFfxDestroyContext>(dlsym(g_AmdVkModule, "ffxDestroyContext"));
        g_ffxConfigure      = reinterpret_cast<PfnFfxConfigure>(dlsym(g_AmdVkModule, "ffxConfigure"));
        g_ffxQuery          = reinterpret_cast<PfnFfxQuery>(dlsym(g_AmdVkModule, "ffxQuery"));
        g_ffxDispatch       = reinterpret_cast<PfnFfxDispatch>(dlsym(g_AmdVkModule, "ffxDispatch"));
#endif

        if (!g_ffxCreateContext || !g_ffxDestroyContext || !g_ffxConfigure || !g_ffxQuery || !g_ffxDispatch)
        {
            g_Status = kVkStatusAmdDllMissing;
            return false;
        }
        return true;
    }

    void WaitForVulkanIdle()
    {
        if (!g_Vulkan) return;
        UnityVulkanInstance vk = g_Vulkan->Instance();
        if (!vk.instance || !vk.device || !vk.getInstanceProcAddr) return;
        auto pfnWaitIdle = reinterpret_cast<PFN_vkDeviceWaitIdle>(vk.getInstanceProcAddr(vk.instance, "vkDeviceWaitIdle"));
        if (pfnWaitIdle) pfnWaitIdle(vk.device);
    }

    void DestroyUpscaleContext()
    {
        if (g_UpscaleCtx && g_ffxDestroyContext)
        {
            WaitForVulkanIdle();
            g_ffxDestroyContext(&g_UpscaleCtx, nullptr);
            g_UpscaleCtx = nullptr;
            g_UpscaleMaxW = 0;
            g_UpscaleMaxH = 0;
        }
    }

    bool EnsureUpscaleContext(const UnityVulkanInstance& vk, const FfxUnityUpscaleParams& p)
    {
        uint32_t flags = FFX_UPSCALE_ENABLE_AUTO_EXPOSURE;
        if (p.hdrInput)  flags |= FFX_UPSCALE_ENABLE_HIGH_DYNAMIC_RANGE;
        if (p.reversedZ) flags |= FFX_UPSCALE_ENABLE_DEPTH_INVERTED;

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

        auto pfnGetDevProc = reinterpret_cast<PFN_vkGetDeviceProcAddr>(vk.getInstanceProcAddr(vk.instance, "vkGetDeviceProcAddr"));
        if (!pfnGetDevProc) return false;

        ffxCreateBackendVKDesc backendDesc{};
        backendDesc.header.type      = FFX_API_CREATE_CONTEXT_DESC_TYPE_BACKEND_VK;
        backendDesc.header.pNext     = nullptr;
        backendDesc.vkDevice         = vk.device;
        backendDesc.vkPhysicalDevice = vk.physicalDevice;
        backendDesc.vkDeviceProcAddr = pfnGetDevProc;

        ffxCreateContextDescUpscale createDesc{};
        createDesc.header.type           = FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE;
        createDesc.header.pNext          = &backendDesc.header;
        createDesc.flags                 = flags;
        createDesc.maxRenderSize.width   = allocW;
        createDesc.maxRenderSize.height  = allocH;
        createDesc.maxUpscaleSize.width  = allocW;
        createDesc.maxUpscaleSize.height = allocH;
        createDesc.fpMessage             = nullptr;

        g_LastFfxError = g_ffxCreateContext(&g_UpscaleCtx, &createDesc.header, nullptr);
        if (g_LastFfxError != FFX_API_RETURN_OK)
        {
            g_UpscaleCtx = nullptr;
            g_Status = kVkStatusContextCreateFailed;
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
        g_Status       = kVkStatusReadyUpscaleOnly;
        return true;
    }

    FfxApiResource WrapUnityVulkanImage(const UnityVulkanImage& img, uint32_t ffxState, uint32_t extraUsage = 0)
    {
        VkImageCreateInfo ci{};
        ci.sType       = VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO;
        ci.imageType   = img.type;
        ci.format      = img.format;
        ci.extent      = img.extent;
        ci.mipLevels   = img.mipCount > 0 ? static_cast<uint32_t>(img.mipCount) : 1u;
        ci.arrayLayers = img.layers > 0 ? static_cast<uint32_t>(img.layers) : 1u;
        ci.samples     = img.samples;
        ci.tiling      = img.tiling;
        ci.usage       = img.usage;

        FfxApiResourceDescription desc = ffxApiGetImageResourceDescriptionVK(img.image, ci, extraUsage);
        return ffxApiGetResourceVK(reinterpret_cast<void*>(img.image), desc, ffxState);
    }

    void HandleUpscaleDispatch(const FfxUnityUpscaleParams* p)
    {
        if (!p || !g_Vulkan || !LoadAmdVulkanDll())
            return;

        if (p->renderWidth == 0 || p->renderHeight == 0 ||
            p->displayWidth == 0 || p->displayHeight == 0 ||
            p->renderWidth > p->displayWidth || p->renderHeight > p->displayHeight ||
            p->displayWidth > 16384 || p->displayHeight > 16384)
            return;

        if (!p->colorResource || !p->depthResource || !p->motionVectorsResource || !p->outputResource)
            return;

        std::lock_guard<std::mutex> lock(g_Mutex);
        UnityVulkanInstance vk = g_Vulkan->Instance();
        if (!vk.device || !vk.physicalDevice || !vk.getInstanceProcAddr)
            return;

        if (!EnsureUpscaleContext(vk, *p))
            return;

        g_Vulkan->EnsureOutsideRenderPass();

        UnityVulkanImage colorImg{}, opaqueImg{}, depthImg{}, mvImg{}, reactImg{}, outImg{};
        VkImageSubresource colorSub{ VK_IMAGE_ASPECT_COLOR_BIT, 0, 0 };
        VkImageSubresource depthSub{ VK_IMAGE_ASPECT_DEPTH_BIT, 0, 0 };

        if (!g_Vulkan->AccessTexture(p->colorResource, &colorSub, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_READ_BIT, kUnityVulkanResourceAccess_PipelineBarrier, &colorImg) ||
            !g_Vulkan->AccessTexture(p->depthResource, &depthSub, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_READ_BIT, kUnityVulkanResourceAccess_PipelineBarrier, &depthImg) ||
            !g_Vulkan->AccessTexture(p->motionVectorsResource, &colorSub, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_READ_BIT, kUnityVulkanResourceAccess_PipelineBarrier, &mvImg) ||
            !g_Vulkan->AccessTexture(p->outputResource, &colorSub, VK_IMAGE_LAYOUT_GENERAL,
                VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_WRITE_BIT | VK_ACCESS_SHADER_READ_BIT, kUnityVulkanResourceAccess_PipelineBarrier, &outImg))
        {
            return;
        }

        if (colorImg.samples != VK_SAMPLE_COUNT_1_BIT || outImg.samples != VK_SAMPLE_COUNT_1_BIT)
            return;

        bool hasOpaque = false;
        bool hasReact  = false;
        if (p->enableAutoReactive && p->colorOpaqueResource && p->reactiveResource)
        {
            hasOpaque = g_Vulkan->AccessTexture(p->colorOpaqueResource, &colorSub, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_READ_BIT, kUnityVulkanResourceAccess_PipelineBarrier, &opaqueImg);
            hasReact = g_Vulkan->AccessTexture(p->reactiveResource, &colorSub, VK_IMAGE_LAYOUT_GENERAL,
                VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_WRITE_BIT | VK_ACCESS_SHADER_READ_BIT, kUnityVulkanResourceAccess_PipelineBarrier, &reactImg);
        }

        // Fetch recording state AFTER AccessTexture calls (AccessTexture can invalidate prior recording state)
        UnityVulkanRecordingState recState{};
        if (!g_Vulkan->CommandRecordingState(&recState, kUnityVulkanGraphicsQueueAccess_DontCare) || !recState.commandBuffer)
            return;

        bool generatedReactive = false;
        if (hasOpaque && hasReact)
        {
            ffxDispatchDescUpscaleGenerateReactiveMask reactDesc{};
            reactDesc.header.type       = FFX_API_DISPATCH_DESC_TYPE_UPSCALE_GENERATEREACTIVEMASK;
            reactDesc.header.pNext      = nullptr;
            reactDesc.commandList       = recState.commandBuffer;
            reactDesc.colorOpaqueOnly   = WrapUnityVulkanImage(opaqueImg, FFX_API_RESOURCE_STATE_COMPUTE_READ);
            reactDesc.colorPreUpscale   = WrapUnityVulkanImage(colorImg,  FFX_API_RESOURCE_STATE_COMPUTE_READ);
            reactDesc.outReactive       = WrapUnityVulkanImage(reactImg,  FFX_API_RESOURCE_STATE_UNORDERED_ACCESS, FFX_API_RESOURCE_USAGE_UAV);
            reactDesc.renderSize.width  = p->renderWidth;
            reactDesc.renderSize.height = p->renderHeight;
            reactDesc.scale             = p->reactiveScale;
            reactDesc.cutoffThreshold   = p->reactiveCutoff;
            reactDesc.binaryValue       = p->reactiveBinaryValue;
            reactDesc.flags             = FFX_UPSCALE_AUTOREACTIVEFLAGS_APPLY_TONEMAP |
                                          FFX_UPSCALE_AUTOREACTIVEFLAGS_APPLY_THRESHOLD |
                                          FFX_UPSCALE_AUTOREACTIVEFLAGS_USE_COMPONENTS_MAX;

            if (g_ffxDispatch(&g_UpscaleCtx, &reactDesc.header) == FFX_API_RETURN_OK)
                generatedReactive = true;
        }

        ffxDispatchDescUpscale dispatch{};
        dispatch.header.type  = FFX_API_DISPATCH_DESC_TYPE_UPSCALE;
        dispatch.header.pNext = nullptr;
        dispatch.commandList  = recState.commandBuffer;

        dispatch.color         = WrapUnityVulkanImage(colorImg, FFX_API_RESOURCE_STATE_COMPUTE_READ);
        dispatch.depth         = WrapUnityVulkanImage(depthImg, FFX_API_RESOURCE_STATE_COMPUTE_READ);
        dispatch.motionVectors = WrapUnityVulkanImage(mvImg,    FFX_API_RESOURCE_STATE_COMPUTE_READ);
        dispatch.output        = WrapUnityVulkanImage(outImg,   FFX_API_RESOURCE_STATE_UNORDERED_ACCESS, FFX_API_RESOURCE_USAGE_UAV);
        if (generatedReactive)
            dispatch.reactive  = WrapUnityVulkanImage(reactImg, FFX_API_RESOURCE_STATE_UNORDERED_ACCESS, FFX_API_RESOURCE_USAGE_UAV);

        dispatch.jitterOffset.x          = p->jitterX;
        dispatch.jitterOffset.y          = p->jitterY;
        dispatch.motionVectorScale.x     = p->mvScaleX;
        dispatch.motionVectorScale.y     = p->mvScaleY;
        dispatch.renderSize.width        = p->renderWidth;
        dispatch.renderSize.height       = p->renderHeight;
        dispatch.upscaleSize.width       = p->displayWidth;
        dispatch.upscaleSize.height      = p->displayHeight;
        dispatch.enableSharpening        = p->enableSharpening != 0;
        dispatch.sharpness               = p->sharpness;
        dispatch.frameTimeDelta          = p->frameTimeDeltaMs > 0.01f ? p->frameTimeDeltaMs : 16.67f;
        dispatch.preExposure             = 1.0f;
        dispatch.reset                   = p->resetHistory != 0;
        dispatch.cameraNear              = p->cameraNear;
        dispatch.cameraFar               = p->cameraFar;
        dispatch.cameraFovAngleVertical  = p->cameraFovVerticalRad;
        dispatch.viewSpaceToMetersFactor = 1.0f;
        dispatch.flags                   = p->drawDebugView ? FFX_UPSCALE_FLAG_DRAW_DEBUG_VIEW : 0;

        g_LastFfxError = g_ffxDispatch(&g_UpscaleCtx, &dispatch.header);
        if (g_LastFfxError == FFX_API_RETURN_OK)
            g_DispatchCount++;
    }

    void UNITY_INTERFACE_API OnRenderEventAndData(int eventId, void* data)
    {
        if (eventId == kEventUpscaleDispatch)
        {
            HandleUpscaleDispatch(static_cast<const FfxUnityUpscaleParams*>(data));
        }
        else if (eventId == kEventShutdown)
        {
            std::lock_guard<std::mutex> lock(g_Mutex);
            DestroyUpscaleContext();
        }
    }

    void UNITY_INTERFACE_API OnGraphicsDeviceEvent(UnityGfxDeviceEventType eventType)
    {
        if (eventType == kUnityGfxDeviceEventInitialize)
        {
            if (g_UnityGraphics && g_UnityGraphics->GetRenderer() == kUnityGfxRendererVulkan)
            {
                g_Vulkan = g_UnityInterfaces->Get<IUnityGraphicsVulkan>();
                if (g_Vulkan)
                {
                    UnityVulkanPluginEventConfig cfg{};
                    cfg.renderPassPrecondition = kUnityVulkanRenderPass_EnsureOutside;
                    cfg.graphicsQueueAccess    = kUnityVulkanGraphicsQueueAccess_DontCare;
                    cfg.flags                  = 0;
                    g_Vulkan->ConfigureEvent(kEventUpscaleDispatch, &cfg);

                    UnityVulkanInstance vk = g_Vulkan->Instance();
                    bool vkSupported = false;
                    if (vk.instance && vk.physicalDevice && vk.getInstanceProcAddr)
                    {
                        auto pfnGetProps = reinterpret_cast<PFN_vkGetPhysicalDeviceProperties>(
                            vk.getInstanceProcAddr(vk.instance, "vkGetPhysicalDeviceProperties"));
                        if (pfnGetProps)
                        {
                            VkPhysicalDeviceProperties props{};
                            pfnGetProps(vk.physicalDevice, &props);
                            vkSupported = props.apiVersion >= VK_API_VERSION_1_1;
                        }
                    }

                    if (!vkSupported)
                    {
                        g_Status = kVkStatusContextCreateFailed;
                    }
                    else if (LoadAmdVulkanDll())
                    {
                        g_Status = kVkStatusReadyUpscaleOnly;
                    }
                }
            }
            else
            {
                g_Status = kVkStatusNotVulkan;
            }
        }
        else if (eventType == kUnityGfxDeviceEventShutdown)
        {
            std::lock_guard<std::mutex> lock(g_Mutex);
            DestroyUpscaleContext();
            g_Vulkan = nullptr;
        }
    }
}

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
        DestroyUpscaleContext();
    }

    UnityRenderingEventAndData UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnityVK_GetRenderEventAndDataFunc() { return OnRenderEventAndData; }
    int32_t  UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnityVK_GetStatus()        { return g_Status; }
    int32_t  UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnityVK_GetLastError()     { return static_cast<int32_t>(g_LastFfxError); }
    uint64_t UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnityVK_GetDispatchCount() { return g_DispatchCount; }
    int32_t  UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnityVK_IsNativeReady()    { return g_Status == kVkStatusReadyUpscaleOnly ? 1 : 0; }
    int32_t  UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnityVK_GetSdkGeneration() { return g_SdkGeneration; }
    int32_t  UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API FfxUnityVK_GetUpscalerVersion(char* outBuf, int32_t bufLen)
    {
        if (!outBuf || bufLen <= 0) return 0;
        std::lock_guard<std::mutex> lock(g_VersionMutex);
        return snprintf(outBuf, static_cast<size_t>(bufLen), "%s", g_UpscaleVersionName[0] ? g_UpscaleVersionName : (g_SdkGeneration == 2 ? "SDK 2.x" : "3.1.3"));
    }
}

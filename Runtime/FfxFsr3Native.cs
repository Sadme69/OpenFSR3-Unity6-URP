using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AMD.FidelityFX.FSR3
{
    public enum FfxUnityNativeStatus : int
    {
        Uninitialized       = 0,
        ReadyUpscaleOnly    = 1, // DX12 + amd_fidelityfx_dx12.dll active (Editor has no SwapChain for FG)
        ReadyUpscaleAndFG   = 2, // DX12 + Upscaler + Frame Generation SwapChain active (Standalone Build)
        NotD3D12            = -1,
        AmdDllMissing       = -2,
        ContextCreateFailed = -3,
        UnsupportedGpu      = -4 // GPU lacks D3D12 SM 6.2 / WaveOps (auto-falls back to Compute Shader)
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FfxUnityUpscaleParams
    {
        public IntPtr colorResource;
        public IntPtr colorOpaqueResource;
        public IntPtr depthResource;
        public IntPtr motionVectorsResource;
        public IntPtr reactiveResource;
        public IntPtr outputResource;
        public uint renderWidth;
        public uint renderHeight;
        public uint displayWidth;
        public uint displayHeight;
        public float jitterX;
        public float jitterY;
        public float mvScaleX;
        public float mvScaleY;
        public float frameTimeDeltaMs;
        public float cameraNear;
        public float cameraFar;
        public float cameraFovVerticalRad;
        public float sharpness;
        public float reactiveScale;
        public float reactiveCutoff;
        public float reactiveBinaryValue;
        public int enableSharpening;
        public int enableAutoReactive;
        public int resetHistory;
        public int reversedZ;
        public int hdrInput;
        public int drawDebugView;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FfxUnityFrameGenParams
    {
        public IntPtr depthResource;
        public IntPtr motionVectorsResource;
        public IntPtr hudlessResource;
        public ulong frameId;
        public uint renderWidth;
        public uint renderHeight;
        public uint displayWidth;
        public uint displayHeight;
        public float jitterX;
        public float jitterY;
        public float mvScaleX;
        public float mvScaleY;
        public float frameTimeDeltaMs;
        public float cameraNear;
        public float cameraFar;
        public float cameraFovVerticalRad;
        public float camPosX, camPosY, camPosZ;
        public float camUpX, camUpY, camUpZ;
        public float camRightX, camRightY, camRightZ;
        public float camForwardX, camForwardY, camForwardZ;
        public int enabled;
        public int allowAsync;
        public int reset;
        public int reversedZ;
        public int drawDebugTearLines;
        public int drawDebugPacingLines;
    }

    /// <summary>
    /// P/Invoke bindings to FfxFsr3UnityDX12.dll, which calls AMD's official signed
    /// amd_fidelityfx_dx12.dll (FSR 3.1.3 Upscaling + Frame Generation) via IUnityGraphicsD3D12v8.
    /// </summary>
    public static class FfxFsr3Native
    {
        public const int EventUpscaleDispatch   = 1001;
        public const int EventFgPrepareDispatch = 1002;
        public const int EventFgConfigure       = 1003;
        public const int EventShutdown          = 1004;

        private const string NativeDll = "FfxFsr3UnityDX12";
        private const string NativeVkDll = "FfxFsr3UnityVK";

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern IntPtr FfxUnity_GetRenderEventAndDataFunc();

        [DllImport(NativeVkDll, CallingConvention = CallingConvention.StdCall)]
        public static extern IntPtr FfxUnityVK_GetRenderEventAndDataFunc();

        [DllImport(NativeVkDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnityVK_GetStatus();

        [DllImport(NativeVkDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnityVK_IsNativeReady();

        [DllImport(NativeVkDll, CallingConvention = CallingConvention.StdCall)]
        public static extern ulong FfxUnityVK_GetDispatchCount();

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnity_GetStatus();

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnity_GetLastError();

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern ulong FfxUnity_GetDispatchCount();

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnity_IsNativeReady();

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnity_IsFrameGenActive();

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnity_GetSdkGeneration();

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnity_GetUpscalerVersion(StringBuilder outBuf, int bufLen);

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnity_GetFrameGenVersion(StringBuilder outBuf, int bufLen);

        [DllImport(NativeVkDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnityVK_GetSdkGeneration();

        [DllImport(NativeVkDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnityVK_GetUpscalerVersion(StringBuilder outBuf, int bufLen);

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern float FfxUnity_QueryUpscaleRatio(uint qualityMode);

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern int FfxUnity_QueryJitterPhaseCount(uint renderW, uint displayW);

        [DllImport(NativeDll, CallingConvention = CallingConvention.StdCall)]
        public static extern void FfxUnity_QueryJitterOffset(int index, int phaseCount, out float outX, out float outY);

        public static bool TryIsNativeReady(out FfxUnityNativeStatus status)
        {
            try
            {
                if (UnityEngine.SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Vulkan)
                {
                    status = (FfxUnityNativeStatus)FfxUnityVK_GetStatus();
                    return FfxUnityVK_IsNativeReady() != 0;
                }
                status = (FfxUnityNativeStatus)FfxUnity_GetStatus();
                return FfxUnity_IsNativeReady() != 0;
            }
            catch
            {
                status = FfxUnityNativeStatus.AmdDllMissing;
                return false;
            }
        }

        public static IntPtr GetActiveRenderEventAndDataFunc()
        {
            if (UnityEngine.SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Vulkan)
                return FfxUnityVK_GetRenderEventAndDataFunc();
            return FfxUnity_GetRenderEventAndDataFunc();
        }

        public static bool IsSupportedNativeGraphicsApi()
        {
            var api = UnityEngine.SystemInfo.graphicsDeviceType;
            return api == UnityEngine.Rendering.GraphicsDeviceType.Direct3D12 ||
                   api == UnityEngine.Rendering.GraphicsDeviceType.Vulkan;
        }

        public static int GetActiveSdkGeneration()
        {
            try
            {
                if (UnityEngine.SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Vulkan)
                    return FfxUnityVK_GetSdkGeneration();
                return FfxUnity_GetSdkGeneration();
            }
            catch { return 0; }
        }

        private static readonly StringBuilder s_VersionBuf = new StringBuilder(64);
        private static string s_CachedUpscalerVersion;
        private static string s_CachedFgVersion;

        public static string GetActiveUpscalerVersion()
        {
            if (!string.IsNullOrEmpty(s_CachedUpscalerVersion) && s_CachedUpscalerVersion != "SDK 2.x")
                return s_CachedUpscalerVersion;
            try
            {
                s_VersionBuf.Clear();
                if (UnityEngine.SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Vulkan)
                    FfxUnityVK_GetUpscalerVersion(s_VersionBuf, s_VersionBuf.Capacity);
                else
                    FfxUnity_GetUpscalerVersion(s_VersionBuf, s_VersionBuf.Capacity);
                if (s_VersionBuf.Length > 0)
                {
                    s_CachedUpscalerVersion = s_VersionBuf.ToString();
                    return s_CachedUpscalerVersion;
                }
                return "Compute";
            }
            catch { return "Compute"; }
        }

        public static string GetActiveFrameGenVersion()
        {
            if (!string.IsNullOrEmpty(s_CachedFgVersion) && s_CachedFgVersion != "SDK 2.x")
                return s_CachedFgVersion;
            try
            {
                if (UnityEngine.SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D12)
                    return "Inactive";
                s_VersionBuf.Clear();
                FfxUnity_GetFrameGenVersion(s_VersionBuf, s_VersionBuf.Capacity);
                if (s_VersionBuf.Length > 0)
                {
                    s_CachedFgVersion = s_VersionBuf.ToString();
                    return s_CachedFgVersion;
                }
                return "Inactive";
            }
            catch { return "Inactive"; }
        }
    }
}

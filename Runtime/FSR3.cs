using UnityEngine;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Pipeline-agnostic interface implemented by Built-in (FSR3BuiltInCamera),
    /// URP (FSR3RendererFeature), and HDRP (FSR3HDRPCustomPass) backends.
    /// </summary>
    public interface IFSR3Backend
    {
        FSR3Settings Settings { get; }
        string PipelineName { get; }
        float LiveFps { get; }
        float LiveFrameTimeMs { get; }
        Vector2Int LastRenderSize { get; }
        Vector2Int LastDisplaySize { get; }
        void ResetTemporalHistory();
    }

    /// <summary>
    /// Simple 1-line runtime API for controlling OpenFSR3 from in-game Graphics Settings menus.
    /// Works across ALL Unity 6 Render Pipelines: Built-in, URP (RenderGraph), and HDRP.
    /// Example: FSR3.SetQualityMode(FSR3QualityMode.Balanced);
    /// </summary>
    public static class FSR3
    {
        public static IFSR3Backend ActiveBackend { get; private set; }

        public static void RegisterBackend(IFSR3Backend backend)
        {
            if (backend != null)
                ActiveBackend = backend;
        }

        public static void UnregisterBackend(IFSR3Backend backend)
        {
            if (ActiveBackend == backend)
                ActiveBackend = null;
        }

        public static bool IsAvailable => ActiveBackend != null;
        public static string ActivePipelineName => ActiveBackend != null ? ActiveBackend.PipelineName : "None";
        public static bool IsNativeDX12Active =>
            SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D12 &&
            FfxFsr3Native.TryIsNativeReady(out _);

        public static bool IsNativeVulkanActive =>
            SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Vulkan &&
            FfxFsr3Native.TryIsNativeReady(out _);

        /// <summary>True when AMD FSR SDK 2.x ("Redstone": ML FSR 4.1.1 / FG 4.0.2 & Analytical 3.1.5 / 3.1.6) is loaded.</summary>
        public static bool IsAmdSdk2Active => FfxFsr3Native.GetActiveSdkGeneration() >= 2;
        public static string ActiveUpscalerVersion => FfxFsr3Native.GetActiveUpscalerVersion();
        public static string ActiveFrameGenVersion => FfxFsr3Native.GetActiveFrameGenVersion();
        public static bool IsFrameGenActive
        {
            get
            {
                try { return FfxFsr3Native.FfxUnity_IsFrameGenActive() != 0; }
                catch { return false; }
            }
        }

        public static float LiveFps => ActiveBackend != null ? ActiveBackend.LiveFps : 0f;
        public static float LiveFrameTimeMs => ActiveBackend != null ? ActiveBackend.LiveFrameTimeMs : 0f;
        public static Vector2Int LastRenderSize => ActiveBackend != null ? ActiveBackend.LastRenderSize : Vector2Int.zero;
        public static Vector2Int LastDisplaySize => ActiveBackend != null ? ActiveBackend.LastDisplaySize : Vector2Int.zero;

        public static FSR3QualityMode GetQualityMode()
        {
            return ActiveBackend?.Settings != null ? ActiveBackend.Settings.qualityMode : FSR3QualityMode.Quality;
        }

        public static void SetQualityMode(FSR3QualityMode mode, float customUpscaleRatio = 1.5f)
        {
            var backend = ActiveBackend;
            if (backend?.Settings == null) return;

            backend.Settings.qualityMode = mode;
            backend.Settings.customUpscaleRatio = Mathf.Clamp(customUpscaleRatio, 1.0f, 3.0f);
            backend.ResetTemporalHistory();
        }

        public static void SetSharpness(float sharpness01)
        {
            var backend = ActiveBackend;
            if (backend?.Settings == null) return;
            backend.Settings.sharpness = Mathf.Clamp01(sharpness01);
        }

        public static void SetRCAS(bool enabled)
        {
            var backend = ActiveBackend;
            if (backend?.Settings == null) return;
            backend.Settings.enableRCAS = enabled;
        }

        public static void SetFrameGeneration(bool enabled)
        {
            var backend = ActiveBackend;
            if (backend?.Settings == null) return;
            backend.Settings.enableFrameGeneration = enabled;
        }

        public static void SetHudlessUiComposition(bool enabled)
        {
            var backend = ActiveBackend;
            if (backend?.Settings == null) return;
            backend.Settings.enableHudlessUiComposition = enabled;
        }

        public static void SetAutoReactiveMask(bool enabled, float scale = 0.5f)
        {
            var backend = ActiveBackend;
            if (backend?.Settings == null) return;
            backend.Settings.enableAutoReactiveMask = enabled;
            backend.Settings.reactiveScale = Mathf.Clamp(scale, 0.0f, 2.0f);
        }

        public static void ResetHistory()
        {
            ActiveBackend?.ResetTemporalHistory();
        }
    }
}

using UnityEngine;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Simple 1-line runtime API for controlling OpenFSR3 from in-game Graphics Settings menus.
    /// Example: FSR3.SetQualityMode(FSR3QualityMode.Balanced);
    /// </summary>
    public static class FSR3
    {
        public static FSR3RendererFeature ActiveFeature => FSR3RendererFeature.ActiveInstance;

        public static bool IsAvailable => ActiveFeature != null;
        public static bool IsNativeDX12Active => FfxFsr3Native.TryIsNativeReady(out _);
        public static bool IsFrameGenActive
        {
            get
            {
                try { return FfxFsr3Native.FfxUnity_IsFrameGenActive() != 0; }
                catch { return false; }
            }
        }

        public static float LiveFps => ActiveFeature != null ? ActiveFeature.LiveFps : 0f;
        public static float LiveFrameTimeMs => ActiveFeature != null ? ActiveFeature.LiveFrameTimeMs : 0f;
        public static Vector2Int LastRenderSize => ActiveFeature != null ? ActiveFeature.LastRenderSize : Vector2Int.zero;
        public static Vector2Int LastDisplaySize => ActiveFeature != null ? ActiveFeature.LastDisplaySize : Vector2Int.zero;

        public static FSR3QualityMode GetQualityMode()
        {
            return ActiveFeature != null ? ActiveFeature.settings.qualityMode : FSR3QualityMode.Quality;
        }

        public static void SetQualityMode(FSR3QualityMode mode, float customUpscaleRatio = 1.5f)
        {
            var feature = ActiveFeature;
            if (feature == null) return;

            feature.settings.qualityMode = mode;
            feature.settings.customUpscaleRatio = Mathf.Clamp(customUpscaleRatio, 1.0f, 3.0f);
            feature.ResetTemporalHistory();
        }

        public static void SetSharpness(float sharpness01)
        {
            var feature = ActiveFeature;
            if (feature == null) return;
            feature.settings.sharpness = Mathf.Clamp01(sharpness01);
        }

        public static void SetRCAS(bool enabled)
        {
            var feature = ActiveFeature;
            if (feature == null) return;
            feature.settings.enableRCAS = enabled;
        }

        public static void SetFrameGeneration(bool enabled)
        {
            var feature = ActiveFeature;
            if (feature == null) return;
            feature.settings.enableFrameGeneration = enabled;
        }

        public static void SetAutoReactiveMask(bool enabled, float scale = 0.5f)
        {
            var feature = ActiveFeature;
            if (feature == null) return;
            feature.settings.enableAutoReactiveMask = enabled;
            feature.settings.reactiveScale = Mathf.Clamp(scale, 0.0f, 2.0f);
        }

        public static void ResetHistory()
        {
            ActiveFeature?.ResetTemporalHistory();
        }
    }
}

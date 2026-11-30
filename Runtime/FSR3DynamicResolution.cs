using UnityEngine;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Automatic Dynamic Resolution Scaling (DRS) controller for OpenFSR3.
    /// Smoothly adjusts FSR 3 Custom upscale ratio (e.g., 1.0x - 2.0x) to maintain a
    /// target framerate without resetting temporal history or causing resolution thrashing.
    /// Works across Built-in, URP, and HDRP.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Rendering/AMD FidelityFX FSR 3 — Auto Target-FPS Dynamic Resolution")]
    public sealed class FSR3DynamicResolution : MonoBehaviour
    {
        [Header("Target Performance")]
        [Tooltip("Target framerate to maintain (e.g., 60, 90, 120).")]
        [Range(30, 240)]
        public int targetFps = 60;

        [Tooltip("Deadband percentage around target frame time to prevent oscillation (default 8%).")]
        [Range(0.02f, 0.25f)]
        public float deadbandFraction = 0.08f;

        [Header("Scale Bounds")]
        [Tooltip("Minimum upscale ratio (1.0 = NativeAA, 1.5 = Quality).")]
        [Range(1.0f, 2.5f)]
        public float minUpscaleRatio = 1.0f;

        [Tooltip("Maximum upscale ratio (2.0 = Performance, 3.0 = Ultra Performance).")]
        [Range(1.0f, 3.0f)]
        public float maxUpscaleRatio = 2.0f;

        [Header("Smoothing")]
        [Tooltip("How fast ratio increases (lower render res) when FPS drops below target.")]
        [Range(0.1f, 3.0f)]
        public float scaleDownSpeed = 0.85f;

        [Tooltip("How fast ratio decreases (higher render res) when GPU has headroom.")]
        [Range(0.05f, 1.5f)]
        public float scaleUpSpeed = 0.25f;

        [Tooltip("Minimum ratio change required before updating URP/Built-in/HDRP render resolution (prevents RT thrashing).")]
        [Range(0.01f, 0.2f)]
        public float minStepDelta = 0.05f;

        private float m_SmoothedFrameMs;
        private float m_CurrentRatio = 1.5f;
        private float m_LastAppliedRatio = -1f;
        private FSR3QualityMode m_SavedQualityMode;
        private float m_SavedCustomRatio;
        private bool m_HasSavedState;

        public float CurrentUpscaleRatio => m_CurrentRatio;
        public float SmoothedFrameTimeMs => m_SmoothedFrameMs;

        private void OnEnable()
        {
            var settings = FSR3.ActiveBackend?.Settings;
            if (settings != null)
            {
                m_SavedQualityMode = settings.qualityMode;
                m_SavedCustomRatio = settings.customUpscaleRatio;
                m_HasSavedState = true;
                m_CurrentRatio = Mathf.Clamp(
                    FSR3Math.GetUpscaleRatio(settings.qualityMode, settings.customUpscaleRatio),
                    minUpscaleRatio,
                    Mathf.Max(minUpscaleRatio, maxUpscaleRatio));
            }
            m_SmoothedFrameMs = 1000.0f / Mathf.Max(30, targetFps);
            m_LastAppliedRatio = -1f;
        }

        private void OnDisable()
        {
            if (m_HasSavedState && FSR3.ActiveBackend?.Settings != null)
            {
                FSR3.ActiveBackend.Settings.qualityMode = m_SavedQualityMode;
                FSR3.ActiveBackend.Settings.customUpscaleRatio = m_SavedCustomRatio;
                m_HasSavedState = false;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying)
                return;

            var settings = FSR3.ActiveBackend?.Settings;
            if (settings == null)
                return;

            float dtMs = Mathf.Clamp(Time.unscaledDeltaTime * 1000.0f, 0.5f, 250.0f);
            m_SmoothedFrameMs = Mathf.Lerp(m_SmoothedFrameMs, dtMs, 0.12f);

            float targetMs = 1000.0f / Mathf.Max(30, targetFps);
            float upperBoundMs = targetMs * (1.0f + deadbandFraction);
            float lowerBoundMs = targetMs * (1.0f - deadbandFraction);

            float minR = Mathf.Clamp(minUpscaleRatio, 1.0f, 3.0f);
            float maxR = Mathf.Clamp(Mathf.Max(minR, maxUpscaleRatio), 1.0f, 3.0f);

            if (m_SmoothedFrameMs > upperBoundMs)
            {
                // Too slow: increase upscale ratio (lower internal render resolution)
                float overload = Mathf.Clamp01((m_SmoothedFrameMs - upperBoundMs) / targetMs);
                m_CurrentRatio += (0.25f + overload) * scaleDownSpeed * Time.unscaledDeltaTime;
            }
            else if (m_SmoothedFrameMs < lowerBoundMs)
            {
                // Headroom available: decrease upscale ratio (higher internal render resolution)
                float headroom = Mathf.Clamp01((lowerBoundMs - m_SmoothedFrameMs) / targetMs);
                m_CurrentRatio -= (0.2f + headroom) * scaleUpSpeed * Time.unscaledDeltaTime;
            }

            m_CurrentRatio = Mathf.Clamp(m_CurrentRatio, minR, maxR);

            // Quantize updates by minStepDelta to avoid reallocating RenderTextures every frame
            if (m_LastAppliedRatio < 0f || Mathf.Abs(m_CurrentRatio - m_LastAppliedRatio) >= minStepDelta)
            {
                float quantized = Mathf.Round(m_CurrentRatio / minStepDelta) * minStepDelta;
                quantized = Mathf.Clamp(quantized, minR, maxR);

                settings.qualityMode = FSR3QualityMode.Custom;
                settings.customUpscaleRatio = quantized;
                m_LastAppliedRatio = quantized;
            }
        }
    }
}

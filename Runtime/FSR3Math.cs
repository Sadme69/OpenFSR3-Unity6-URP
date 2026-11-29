using UnityEngine;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Exact C# port of AMD FidelityFX SDK v1.1.4 (FSR 3.1.3) host helper functions
    /// from sdk/src/components/fsr3upscaler/ffx_fsr3upscaler.cpp.
    /// </summary>
    public static class FSR3Math
    {
        public static float GetUpscaleRatio(FSR3QualityMode mode, float customRatio = 1.5f)
        {
            switch (mode)
            {
                case FSR3QualityMode.NativeAA:         return 1.0f;
                case FSR3QualityMode.Quality:          return 1.5f;
                case FSR3QualityMode.Balanced:         return 1.7f;
                case FSR3QualityMode.Performance:      return 2.0f;
                case FSR3QualityMode.UltraPerformance: return 3.0f;
                case FSR3QualityMode.Custom:           return Mathf.Clamp(customRatio, 1.0f, 3.0f);
                default:                               return 1.5f;
            }
        }

        public static float GetUrpRenderScale(FSR3QualityMode mode, float customRatio = 1.5f)
        {
            return 1.0f / GetUpscaleRatio(mode, customRatio);
        }

        public static Vector2Int GetRenderResolution(int displayWidth, int displayHeight, FSR3QualityMode mode, float customRatio = 1.5f)
        {
            float ratio = GetUpscaleRatio(mode, customRatio);
            int rw = Mathf.Max(1, Mathf.RoundToInt(displayWidth / ratio));
            int rh = Mathf.Max(1, Mathf.RoundToInt(displayHeight / ratio));
            return new Vector2Int(rw, rh);
        }

        /// <summary>
        /// AMD ffxFsr3UpscalerGetJitterPhaseCount: ceil(8 * (displayWidth / renderWidth)^2).
        /// </summary>
        public static int GetJitterPhaseCount(int renderWidth, int displayWidth)
        {
            const float basePhaseCount = 8.0f;
            float ratio = (float)displayWidth / Mathf.Max(1, renderWidth);
            return Mathf.Max(8, Mathf.CeilToInt(basePhaseCount * ratio * ratio));
        }

        /// <summary>
        /// AMD ffxFsr3UpscalerGetJitterOffset: Halton(2, 3) sequence in [-0.5, 0.5] pixel range.
        /// </summary>
        public static Vector2 GetJitterOffset(int index, int phaseCount)
        {
            int wrapped = (index % Mathf.Max(1, phaseCount)) + 1;
            float x = Halton(wrapped, 2) - 0.5f;
            float y = Halton(wrapped, 3) - 0.5f;
            return new Vector2(x, y);
        }

        /// <summary>
        /// Recommended texture mip-bias from AMD FSR 3 specification: -log2(displayWidth / renderWidth) - 1.0.
        /// </summary>
        public static float GetRecommendedMipBias(int renderWidth, int displayWidth)
        {
            float ratio = (float)displayWidth / Mathf.Max(1, renderWidth);
            return -Mathf.Log(ratio, 2.0f) - 1.0f;
        }

        /// <summary>
        /// Converts user-friendly [0..1] sharpness slider into AMD RCAS stops [2.0..0.0].
        /// </summary>
        public static float SharpnessToRcasStops(float normalizedSharpness)
        {
            return (1.0f - Mathf.Clamp01(normalizedSharpness)) * 2.0f;
        }

        private static float Halton(int index, int baseValue)
        {
            float f = 1.0f;
            float r = 0.0f;
            int current = index;
            while (current > 0)
            {
                f /= baseValue;
                r += f * (current % baseValue);
                current /= baseValue;
            }
            return r;
        }
    }
}

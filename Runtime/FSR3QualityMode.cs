using System;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Official AMD FidelityFX Super Resolution 3 quality modes and upscale ratios.
    /// </summary>
    public enum FSR3QualityMode
    {
        /// <summary>1.0x native resolution temporal anti-aliasing.</summary>
        NativeAA = 0,

        /// <summary>1.5x per-dimension upscale (67% render scale).</summary>
        Quality = 1,

        /// <summary>1.7x per-dimension upscale (59% render scale).</summary>
        Balanced = 2,

        /// <summary>2.0x per-dimension upscale (50% render scale).</summary>
        Performance = 3,

        /// <summary>3.0x per-dimension upscale (33% render scale).</summary>
        UltraPerformance = 4,

        /// <summary>User-defined custom upscale ratio (1.0x - 3.0x).</summary>
        Custom = 5
    }

    /// <summary>
    /// Diagnostic visualization modes for verifying FSR 3 inputs in Unity 6 URP.
    /// </summary>
    public enum FSR3DebugView
    {
        None = 0,
        MotionVectors = 1,
        ReactiveMask = 2,
        DilatedDepth = 3
    }

    /// <summary>
    /// Configuration settings for the AMD FidelityFX FSR 3 URP Renderer Feature.
    /// </summary>
    [Serializable]
    public class FSR3Settings
    {
        [UnityEngine.Header("Backend")]
        [UnityEngine.Tooltip("Use AMD's official signed amd_fidelityfx_dx12.dll (FSR 3.1.3 Upscaling + Frame Generation) on DirectX 12. Automatically falls back to Compute Shaders on DX11/Vulkan/Metal.")]
        public bool useOfficialAmdNativeDX12 = true;

        [UnityEngine.Header("FSR 3.1.3 Super Resolution")]
        public FSR3QualityMode qualityMode = FSR3QualityMode.Quality;
        public float customUpscaleRatio = 1.5f;

        public bool enableRCAS = true;
        [UnityEngine.Range(0.0f, 1.0f)]
        public float sharpness = 0.8f;

        [UnityEngine.Header("FSR 3.1.3 Frame Generation (Requires Boot-Time DXGI Proxy)")]
        [UnityEngine.Tooltip("Keep OFF unless using a boot-time DXGI SwapChain interposer. Wrapping Unity's live DX12 swapchain mid-flight causes D3D12Core backbuffer crashes.")]
        public bool enableFrameGeneration = false;
        [UnityEngine.Tooltip("Run Frame Generation on async compute queue. Keep OFF for maximum stability across NVIDIA/Intel/AMD GPUs; enable for extra throughput on modern RDNA/Ada GPUs.")]
        public bool allowAsyncFrameGen = false;
        [UnityEngine.Tooltip("Pass the clean pre-UI upscaled color buffer as AMD HUDLessColor so Screen-Space Overlay UI / crosshairs stay crisp without Optical Flow wobble.")]
        public bool enableHudlessUiComposition = false;
        public bool drawFgDebugTearLines = false;
        public bool drawFgDebugPacingLines = false;

        [UnityEngine.Header("Auto Reactive Mask (Particles / Glass / Water)")]
        [UnityEngine.Tooltip("Uses AMD's official GenerateReactiveMask pass (opaque vs transparent delta) to reduce ghosting on particles, water, and glass. Disabled by default to avoid extra CopyColor overhead.")]
        public bool enableAutoReactiveMask = false;
        [UnityEngine.Range(0.0f, 2.0f)]
        public float reactiveScale = 0.5f;
        [UnityEngine.Range(0.0f, 1.0f)]
        public float reactiveCutoffThreshold = 0.2f;
        [UnityEngine.Range(0.0f, 1.0f)]
        public float reactiveBinaryValue = 0.9f;

        [UnityEngine.Header("Advanced")]
        public float maxTemporalAccumulation = 0.92f;
        public bool autoConfigureRenderScale = true;
        public bool applyToSceneView = false;

        public FSR3DebugView debugView = FSR3DebugView.None;
    }
}

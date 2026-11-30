using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Unity 6 (6000.3.18f1) URP 17.3.0 RenderGraph pass.
    /// On Direct3D 12, dispatches AMD's OFFICIAL signed amd_fidelityfx_dx12.dll
    /// (true FSR 3.1.3 Upscaling + Optical Flow + Frame Generation) via FfxFsr3UnityDX12.dll.
    /// On DX11/Vulkan/Metal, falls back to the cross-API ComputeShader pipeline.
    /// </summary>
    public sealed class FSR3RenderPass : ScriptableRenderPass, IDisposable
    {
        private readonly FSR3Settings m_Settings;
        private readonly ComputeShader m_PrepareShader;
        private readonly ComputeShader m_AccumulateShader;
        private readonly ComputeShader m_RcasShader;

        private readonly int m_PrepareKernel;
        private readonly int m_AccumulateKernel;
        private readonly int m_RcasKernel;

        // Live runtime telemetry for Inspector readout
        public Vector2Int LastRenderSize { get; private set; }
        public Vector2Int LastDisplaySize { get; private set; }
        public float SmoothedFrameTimeMs { get; private set; }
        public float SmoothedFps => SmoothedFrameTimeMs > 0.01f ? 1000.0f / SmoothedFrameTimeMs : 0f;

        // 4-slot unmanaged ring buffers so in-flight GPU frames never race on parameter memory
        private const int ParamRingSize = 4;
        private readonly IntPtr[] m_UpscaleParamsRing = new IntPtr[ParamRingSize];
        private readonly IntPtr[] m_FrameGenParamsRing = new IntPtr[ParamRingSize];
        private int m_RingIndex = 0;
        private ulong m_FgFrameId = 0;

        private sealed class CameraHistory : IDisposable
        {
            public RTHandle colorHistory;
            public RTHandle depthHistory;
            public int width;
            public int height;
            public bool initialized;
            public int lastUsedFrame;

            public void EnsureAllocated(int w, int h, GraphicsFormat colorFormat)
            {
                if (colorHistory != null && width == w && height == h)
                    return;

                Dispose();
                width = w;
                height = h;
                initialized = false;

                colorHistory = RTHandles.Alloc(
                    w, h,
                    colorFormat: colorFormat,
                    enableRandomWrite: true,
                    useMipMap: false,
                    name: "_FSR3_HistoryColor");

                depthHistory = RTHandles.Alloc(
                    w, h,
                    colorFormat: GraphicsFormat.R32_SFloat,
                    enableRandomWrite: true,
                    useMipMap: false,
                    name: "_FSR3_HistoryDepth");
            }

            public void Dispose()
            {
                colorHistory?.Release();
                depthHistory?.Release();
                colorHistory = null;
                depthHistory = null;
                initialized = false;
            }
        }

        private readonly Dictionary<int, CameraHistory> m_CameraHistories = new Dictionary<int, CameraHistory>();
        private readonly List<int> m_StaleCameraIds = new List<int>();
        private bool m_LastAutoReactiveInput;
        private bool m_Disposed;

        // RenderGraph PassData containers
        private class PreparePassData
        {
            public ComputeShader shader;
            public int kernel;
            public TextureHandle inputColor;
            public TextureHandle inputOpaqueColor;
            public TextureHandle inputDepth;
            public TextureHandle inputMotion;
            public TextureHandle dilatedMotion;
            public TextureHandle dilatedDepth;
            public TextureHandle reactiveMask;
            public Vector2Int renderSize;
            public float reactiveScale;
            public float reactiveCutoff;
            public float reactiveBinaryValue;
            public int useAutoReactive;
            public int reversedZ;
        }

        private class AccumulatePassData
        {
            public ComputeShader shader;
            public int kernel;
            public TextureHandle inputColor;
            public TextureHandle dilatedMotion;
            public TextureHandle dilatedDepth;
            public TextureHandle reactiveMask;
            public TextureHandle historyColor;
            public TextureHandle historyDepth;
            public TextureHandle outputColor;
            public TextureHandle outputDepth;
            public Vector2Int renderSize;
            public Vector2Int displaySize;
            public Vector2 jitterOffset;
            public float resetHistory;
            public float maxAccumulation;
            public int debugView;
        }

        private class RcasPassData
        {
            public ComputeShader shader;
            public int kernel;
            public TextureHandle inputColor;
            public TextureHandle outputColor;
            public Vector2Int displaySize;
            public float rcasStops;
        }

        private class CopyHistoryPassData
        {
            public TextureHandle srcColor;
            public TextureHandle dstColor;
            public TextureHandle srcDepth;
            public TextureHandle dstDepth;
        }

        private class NativeAmdFsr3PassData
        {
            public TextureHandle color;
            public TextureHandle opaqueColor;
            public TextureHandle depth;
            public TextureHandle motionVectors;
            public TextureHandle reactiveMask;
            public TextureHandle output;
            public bool useAutoReactive;
            public IntPtr callbackPtr;
            public IntPtr upscaleParamsPtr;
            public IntPtr frameGenParamsPtr;
            public FfxUnityUpscaleParams upscaleParams;
            public FfxUnityFrameGenParams frameGenParams;
            public bool dispatchFrameGen;
        }

        // Shader property IDs
        private static readonly int s_InputColorId          = Shader.PropertyToID("_InputColor");
        private static readonly int s_InputOpaqueColorId    = Shader.PropertyToID("_InputOpaqueColor");
        private static readonly int s_InputDepthId          = Shader.PropertyToID("_InputDepth");
        private static readonly int s_InputMotionVectorsId  = Shader.PropertyToID("_InputMotionVectors");
        private static readonly int s_DilatedMotionId       = Shader.PropertyToID("_DilatedMotionVectors");
        private static readonly int s_DilatedDepthId        = Shader.PropertyToID("_DilatedDepth");
        private static readonly int s_ReactiveMaskId        = Shader.PropertyToID("_ReactiveMask");
        private static readonly int s_HistoryColorId        = Shader.PropertyToID("_HistoryColor");
        private static readonly int s_HistoryDepthId        = Shader.PropertyToID("_HistoryDepth");
        private static readonly int s_OutputColorId         = Shader.PropertyToID("_OutputColor");
        private static readonly int s_OutputDepthId         = Shader.PropertyToID("_OutputDepth");
        private static readonly int s_RenderSizeId          = Shader.PropertyToID("_RenderSize");
        private static readonly int s_DisplaySizeId         = Shader.PropertyToID("_DisplaySize");
        private static readonly int s_ReactiveScaleId       = Shader.PropertyToID("_ReactiveScale");
        private static readonly int s_ReactiveCutoffId      = Shader.PropertyToID("_ReactiveCutoff");
        private static readonly int s_ReactiveBinaryValueId = Shader.PropertyToID("_ReactiveBinaryValue");
        private static readonly int s_UseAutoReactiveId     = Shader.PropertyToID("_UseAutoReactive");
        private static readonly int s_ReversedZId           = Shader.PropertyToID("_ReversedZ");
        private static readonly int s_JitterOffsetId        = Shader.PropertyToID("_JitterOffset");
        private static readonly int s_ResetHistoryId        = Shader.PropertyToID("_ResetHistory");
        private static readonly int s_MaxAccumulationId     = Shader.PropertyToID("_MaxAccumulation");
        private static readonly int s_DebugViewId           = Shader.PropertyToID("_DebugView");
        private static readonly int s_SharpnessId           = Shader.PropertyToID("_Sharpness");

        public FSR3RenderPass(
            FSR3Settings settings,
            ComputeShader prepareShader,
            ComputeShader accumulateShader,
            ComputeShader rcasShader)
        {
            m_Settings = settings;
            m_PrepareShader = prepareShader;
            m_AccumulateShader = accumulateShader;
            m_RcasShader = rcasShader;

            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            profilingSampler = new ProfilingSampler("AMD FidelityFX FSR 3");

            // Only request Opaque Color copy when Auto Reactive Mask is explicitly enabled
            m_LastAutoReactiveInput = settings != null && settings.enableAutoReactiveMask;
            ConfigureInput(m_LastAutoReactiveInput
                ? (ScriptableRenderPassInput.Color | ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Motion)
                : (ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Motion));

            m_PrepareKernel = prepareShader != null ? prepareShader.FindKernel("CSPrepareInputs") : -1;
            m_AccumulateKernel = accumulateShader != null ? accumulateShader.FindKernel("CSTemporalAccumulate") : -1;
            m_RcasKernel = rcasShader != null ? rcasShader.FindKernel("CSRCAS") : -1;

            int upSize = Marshal.SizeOf<FfxUnityUpscaleParams>();
            int fgSize = Marshal.SizeOf<FfxUnityFrameGenParams>();
            for (int i = 0; i < ParamRingSize; i++)
            {
                m_UpscaleParamsRing[i] = Marshal.AllocHGlobal(upSize);
                m_FrameGenParamsRing[i] = Marshal.AllocHGlobal(fgSize);
            }
        }

        public bool IsValid =>
            !m_Disposed && (
                (m_Settings.useOfficialAmdNativeDX12 && FfxFsr3Native.TryIsNativeReady(out _)) ||
                (m_PrepareKernel >= 0 && m_AccumulateKernel >= 0 && m_RcasKernel >= 0)
            );

        public void SyncPassInput()
        {
            bool wantOpaque = m_Settings != null && m_Settings.enableAutoReactiveMask;
            if (wantOpaque != m_LastAutoReactiveInput)
            {
                m_LastAutoReactiveInput = wantOpaque;
                ConfigureInput(wantOpaque
                    ? (ScriptableRenderPassInput.Color | ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Motion)
                    : (ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Motion));
            }
        }

        private void PruneStaleCameraHistories(int currentFrame)
        {
            if (m_CameraHistories.Count == 0 || (currentFrame & 63) != 0)
                return;

            m_StaleCameraIds.Clear();
            foreach (var kv in m_CameraHistories)
            {
                if (currentFrame - kv.Value.lastUsedFrame > 120)
                    m_StaleCameraIds.Add(kv.Key);
            }
            for (int i = 0; i < m_StaleCameraIds.Count; i++)
            {
                int id = m_StaleCameraIds[i];
                m_CameraHistories[id].Dispose();
                m_CameraHistories.Remove(id);
            }
        }

        public void ResetAllHistories()
        {
            foreach (var h in m_CameraHistories.Values)
            {
                h.initialized = false;
            }
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!IsValid)
                return;

            UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();

            if (cameraData.isPreviewCamera)
                return;
            if (cameraData.isSceneViewCamera && !m_Settings.applyToSceneView)
                return;

            if (!resourceData.activeColorTexture.IsValid() ||
                !resourceData.cameraDepthTexture.IsValid() ||
                !resourceData.motionVectorColor.IsValid())
            {
                return;
            }

            TextureDesc srcDesc = renderGraph.GetTextureDesc(resourceData.activeColorTexture);
            int renderW = srcDesc.width;
            int renderH = srcDesc.height;
            int displayW = Mathf.Max(renderW, cameraData.camera.pixelWidth);
            int displayH = Mathf.Max(renderH, cameraData.camera.pixelHeight);

            LastRenderSize = new Vector2Int(renderW, renderH);
            LastDisplaySize = new Vector2Int(displayW, displayH);
            float dtNowMs = Mathf.Clamp(Time.unscaledDeltaTime * 1000.0f, 0.1f, 250.0f);
            SmoothedFrameTimeMs = SmoothedFrameTimeMs <= 0.01f ? dtNowMs : Mathf.Lerp(SmoothedFrameTimeMs, dtNowMs, 0.08f);

            GraphicsFormat colorFormat = srcDesc.colorFormat != GraphicsFormat.None
                ? srcDesc.colorFormat
                : GraphicsFormat.R16G16B16A16_SFloat;

            // D3D12/DX11/Vulkan forbid UAV (LoadStore / enableRandomWrite) on _SRGB formats and some
            // GPUs forbid UAV on B10G11R11_UFloatPack32 (32-bit HDR). Fall back to linear R16G16B16A16_SFloat
            // whenever the source format is sRGB or lacks LoadStore UAV support on the active GPU.
            GraphicsFormat uavColorFormat =
                (!GraphicsFormatUtility.IsSRGBFormat(colorFormat) &&
                 SystemInfo.IsFormatSupported(colorFormat, GraphicsFormatUsage.LoadStore))
                ? colorFormat
                : GraphicsFormat.R16G16B16A16_SFloat;

            // Read jitter & reset state from FSR3CameraJitter if attached
            Vector2 jitterOffset = Vector2.zero;
            bool resetHistory = false;
            if (cameraData.camera.TryGetComponent<FSR3CameraJitter>(out var jitterComp))
            {
                jitterOffset = jitterComp.CurrentJitterPixels;
                if (jitterComp.ConsumeHistoryReset())
                    resetHistory = true;
            }

            // =================================================================
            // OFFICIAL AMD NATIVE DX12 PATH (amd_fidelityfx_dx12.dll: FSR 3.1.3 + FG)
            // Requires non-MSAA color target (AMD FSR 3.1.3 DX12 does not accept MSAA inputs)
            // =================================================================
            if (m_Settings.useOfficialAmdNativeDX12 &&
                srcDesc.msaaSamples == MSAASamples.None &&
                FfxFsr3Native.IsSupportedNativeGraphicsApi() &&
                FfxFsr3Native.TryIsNativeReady(out _))
            {
                TextureDesc nativeOutDesc = new TextureDesc(displayW, displayH)
                {
                    colorFormat = uavColorFormat,
                    enableRandomWrite = true,
                    name = "_FSR3_NativeOutputColor"
                };
                TextureHandle nativeOutput = renderGraph.CreateTexture(nativeOutDesc);

                bool useAutoReactive = m_Settings.enableAutoReactiveMask && resourceData.cameraOpaqueTexture.IsValid();
                TextureHandle nativeReactive = TextureHandle.nullHandle;
                if (useAutoReactive)
                {
                    TextureDesc reactDesc = new TextureDesc(renderW, renderH)
                    {
                        colorFormat = GraphicsFormat.R8_UNorm,
                        enableRandomWrite = true,
                        name = "_FSR3_NativeReactiveMask"
                    };
                    nativeReactive = renderGraph.CreateTexture(reactDesc);
                }

                Camera cam = cameraData.camera;
                Transform tr = cam.transform;
                float dtMs = Mathf.Clamp(Time.unscaledDeltaTime * 1000.0f, 0.1f, 250.0f);
                float fovRad = cam.fieldOfView * Mathf.Deg2Rad;
                bool reversedZ = SystemInfo.usesReversedZBuffer;
                // Unity URP motion vectors are in UV space [0..1] (curr - prev); AMD expects pixel-space (prev - curr)
                float mvScaleX = -renderW;
                float mvScaleY = -renderH;

                m_FgFrameId++;
                int slot = m_RingIndex;
                m_RingIndex = (m_RingIndex + 1) % ParamRingSize;

                using (var builder = renderGraph.AddUnsafePass<NativeAmdFsr3PassData>("AMD Official FSR 3.1.3 DX12 (+FG)", out var passData))
                {
                    passData.color = resourceData.activeColorTexture;
                    passData.opaqueColor = useAutoReactive ? resourceData.cameraOpaqueTexture : TextureHandle.nullHandle;
                    passData.depth = resourceData.cameraDepthTexture;
                    passData.motionVectors = resourceData.motionVectorColor;
                    passData.reactiveMask = nativeReactive;
                    passData.output = nativeOutput;
                    passData.useAutoReactive = useAutoReactive;
                    passData.callbackPtr = FfxFsr3Native.GetActiveRenderEventAndDataFunc();
                    passData.upscaleParamsPtr = m_UpscaleParamsRing[slot];
                    passData.frameGenParamsPtr = m_FrameGenParamsRing[slot];
                    // Frame Generation is DX12 Standalone only (never in Editor or Vulkan)
                    passData.dispatchFrameGen = !Application.isEditor &&
                                                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12 &&
                                                m_Settings.enableFrameGeneration &&
                                                cameraData.isGameCamera;

                    passData.upscaleParams = new FfxUnityUpscaleParams
                    {
                        renderWidth = (uint)renderW,
                        renderHeight = (uint)renderH,
                        displayWidth = (uint)displayW,
                        displayHeight = (uint)displayH,
                        jitterX = jitterOffset.x,
                        jitterY = jitterOffset.y,
                        mvScaleX = mvScaleX,
                        mvScaleY = mvScaleY,
                        frameTimeDeltaMs = dtMs,
                        cameraNear = reversedZ ? cam.farClipPlane : cam.nearClipPlane,
                        cameraFar = reversedZ ? cam.nearClipPlane : cam.farClipPlane,
                        cameraFovVerticalRad = fovRad,
                        sharpness = Mathf.Clamp01(m_Settings.sharpness),
                        reactiveScale = m_Settings.reactiveScale,
                        reactiveCutoff = m_Settings.reactiveCutoffThreshold,
                        reactiveBinaryValue = m_Settings.reactiveBinaryValue,
                        enableSharpening = m_Settings.enableRCAS ? 1 : 0,
                        enableAutoReactive = useAutoReactive ? 1 : 0,
                        resetHistory = resetHistory ? 1 : 0,
                        reversedZ = reversedZ ? 1 : 0,
                        hdrInput = cameraData.isHdrEnabled ? 1 : 0,
                        drawDebugView = m_Settings.debugView != FSR3DebugView.None ? 1 : 0
                    };

                    passData.frameGenParams = new FfxUnityFrameGenParams
                    {
                        frameId = m_FgFrameId,
                        hudlessResource = m_Settings.enableHudlessUiComposition ? new IntPtr(1) : IntPtr.Zero,
                        renderWidth = (uint)renderW,
                        renderHeight = (uint)renderH,
                        displayWidth = (uint)displayW,
                        displayHeight = (uint)displayH,
                        jitterX = jitterOffset.x,
                        jitterY = jitterOffset.y,
                        mvScaleX = mvScaleX,
                        mvScaleY = mvScaleY,
                        frameTimeDeltaMs = dtMs,
                        cameraNear = reversedZ ? cam.farClipPlane : cam.nearClipPlane,
                        cameraFar = reversedZ ? cam.nearClipPlane : cam.farClipPlane,
                        cameraFovVerticalRad = fovRad,
                        camPosX = tr.position.x, camPosY = tr.position.y, camPosZ = tr.position.z,
                        camUpX = tr.up.x, camUpY = tr.up.y, camUpZ = tr.up.z,
                        camRightX = tr.right.x, camRightY = tr.right.y, camRightZ = tr.right.z,
                        camForwardX = tr.forward.x, camForwardY = tr.forward.y, camForwardZ = tr.forward.z,
                        enabled = m_Settings.enableFrameGeneration ? 1 : 0,
                        allowAsync = m_Settings.allowAsyncFrameGen ? 1 : 0,
                        reset = resetHistory ? 1 : 0,
                        reversedZ = reversedZ ? 1 : 0,
                        drawDebugTearLines = m_Settings.drawFgDebugTearLines ? 1 : 0,
                        drawDebugPacingLines = m_Settings.drawFgDebugPacingLines ? 1 : 0
                    };

                    builder.UseTexture(passData.color, AccessFlags.Read);
                    if (useAutoReactive)
                    {
                        builder.UseTexture(passData.opaqueColor, AccessFlags.Read);
                        builder.UseTexture(passData.reactiveMask, AccessFlags.ReadWrite);
                    }
                    builder.UseTexture(passData.depth, AccessFlags.Read);
                    builder.UseTexture(passData.motionVectors, AccessFlags.Read);
                    builder.UseTexture(passData.output, AccessFlags.Write);

                    builder.SetRenderFunc((NativeAmdFsr3PassData data, UnsafeGraphContext ctx) =>
                    {
                        RTHandle colorRt = data.color;
                        RTHandle depthRt = data.depth;
                        RTHandle mvRt = data.motionVectors;
                        RTHandle outRt = data.output;

                        if (colorRt?.rt == null || depthRt?.rt == null || mvRt?.rt == null || outRt?.rt == null)
                            return;

                        var up = data.upscaleParams;
                        up.colorResource = colorRt.rt.GetNativeTexturePtr();
                        up.colorOpaqueResource = IntPtr.Zero;
                        up.depthResource = depthRt.rt.GetNativeTexturePtr();
                        up.motionVectorsResource = mvRt.rt.GetNativeTexturePtr();
                        up.reactiveResource = IntPtr.Zero;
                        up.outputResource = outRt.rt.GetNativeTexturePtr();

                        if (data.useAutoReactive)
                        {
                            RTHandle opaqueRt = data.opaqueColor;
                            RTHandle reactRt = data.reactiveMask;
                            if (opaqueRt?.rt != null && reactRt?.rt != null)
                            {
                                up.colorOpaqueResource = opaqueRt.rt.GetNativeTexturePtr();
                                up.reactiveResource = reactRt.rt.GetNativeTexturePtr();
                            }
                            else
                            {
                                up.enableAutoReactive = 0;
                            }
                        }

                        Marshal.StructureToPtr(up, data.upscaleParamsPtr, false);

                        var nativeCmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                        nativeCmd.IssuePluginEventAndData(data.callbackPtr, FfxFsr3Native.EventUpscaleDispatch, data.upscaleParamsPtr);

                        if (data.dispatchFrameGen)
                        {
                            var fg = data.frameGenParams;
                            fg.depthResource = up.depthResource;
                            fg.motionVectorsResource = up.motionVectorsResource;
                            fg.hudlessResource = fg.hudlessResource != IntPtr.Zero ? up.outputResource : IntPtr.Zero;
                            Marshal.StructureToPtr(fg, data.frameGenParamsPtr, false);

                            nativeCmd.IssuePluginEventAndData(data.callbackPtr, FfxFsr3Native.EventFgConfigure, data.frameGenParamsPtr);
                            nativeCmd.IssuePluginEventAndData(data.callbackPtr, FfxFsr3Native.EventFgPrepareDispatch, data.frameGenParamsPtr);
                        }
                    });
                }

                resourceData.cameraColor = nativeOutput;
                return;
            }

            // Fetch or allocate persistent per-camera history buffers (Compute Fallback only)
            int nowFrame = Time.frameCount;
            PruneStaleCameraHistories(nowFrame);
            int camId = cameraData.camera.GetInstanceID();
            if (!m_CameraHistories.TryGetValue(camId, out CameraHistory history))
            {
                history = new CameraHistory();
                m_CameraHistories[camId] = history;
            }
            history.lastUsedFrame = nowFrame;
            history.EnsureAllocated(displayW, displayH, uavColorFormat);
            if (!history.initialized)
                resetHistory = true;

            // Create transient RenderGraph textures for intermediate passes
            TextureDesc dilatedMvDesc = new TextureDesc(renderW, renderH)
            {
                colorFormat = GraphicsFormat.R16G16_SFloat,
                enableRandomWrite = true,
                name = "_FSR3_DilatedMotionVectors"
            };
            TextureHandle dilatedMotion = renderGraph.CreateTexture(dilatedMvDesc);

            TextureDesc dilatedDepthDesc = new TextureDesc(renderW, renderH)
            {
                colorFormat = GraphicsFormat.R32_SFloat,
                enableRandomWrite = true,
                name = "_FSR3_DilatedDepth"
            };
            TextureHandle dilatedDepth = renderGraph.CreateTexture(dilatedDepthDesc);

            TextureDesc reactiveDesc = new TextureDesc(renderW, renderH)
            {
                colorFormat = GraphicsFormat.R8_UNorm,
                enableRandomWrite = true,
                name = "_FSR3_ReactiveMask"
            };
            TextureHandle reactiveMask = renderGraph.CreateTexture(reactiveDesc);

            TextureDesc upscaledColorDesc = new TextureDesc(displayW, displayH)
            {
                colorFormat = uavColorFormat,
                enableRandomWrite = true,
                name = "_FSR3_UpscaledColor"
            };
            TextureHandle upscaledColor = renderGraph.CreateTexture(upscaledColorDesc);

            TextureDesc upscaledDepthDesc = new TextureDesc(displayW, displayH)
            {
                colorFormat = GraphicsFormat.R32_SFloat,
                enableRandomWrite = true,
                name = "_FSR3_UpscaledDepth"
            };
            TextureHandle upscaledDepth = renderGraph.CreateTexture(upscaledDepthDesc);

            // Import persistent cross-frame history RTHandles into RenderGraph
            TextureHandle historyColorHandle = renderGraph.ImportTexture(history.colorHistory);
            TextureHandle historyDepthHandle = renderGraph.ImportTexture(history.depthHistory);

            // -----------------------------------------------------------------
            // PASS 1: Prepare Inputs (3x3 Nearest-Depth Motion Dilation + Reactive)
            // -----------------------------------------------------------------
            using (var builder = renderGraph.AddComputePass<PreparePassData>("FSR3 Prepare Inputs", out var passData))
            {
                bool useFallbackAutoReactive = m_Settings.enableAutoReactiveMask && resourceData.cameraOpaqueTexture.IsValid();
                passData.shader = m_PrepareShader;
                passData.kernel = m_PrepareKernel;
                passData.inputColor = resourceData.activeColorTexture;
                passData.inputOpaqueColor = useFallbackAutoReactive ? resourceData.cameraOpaqueTexture : resourceData.activeColorTexture;
                passData.inputDepth = resourceData.cameraDepthTexture;
                passData.inputMotion = resourceData.motionVectorColor;
                passData.dilatedMotion = dilatedMotion;
                passData.dilatedDepth = dilatedDepth;
                passData.reactiveMask = reactiveMask;
                passData.renderSize = new Vector2Int(renderW, renderH);
                passData.reactiveScale = m_Settings.reactiveScale;
                passData.reactiveCutoff = m_Settings.reactiveCutoffThreshold;
                passData.reactiveBinaryValue = m_Settings.reactiveBinaryValue;
                passData.useAutoReactive = useFallbackAutoReactive ? 1 : 0;
                passData.reversedZ = SystemInfo.usesReversedZBuffer ? 1 : 0;

                builder.UseTexture(passData.inputColor, AccessFlags.Read);
                if (useFallbackAutoReactive)
                    builder.UseTexture(passData.inputOpaqueColor, AccessFlags.Read);
                builder.UseTexture(passData.inputDepth, AccessFlags.Read);
                builder.UseTexture(passData.inputMotion, AccessFlags.Read);
                builder.UseTexture(passData.dilatedMotion, AccessFlags.Write);
                builder.UseTexture(passData.dilatedDepth, AccessFlags.Write);
                builder.UseTexture(passData.reactiveMask, AccessFlags.Write);

                builder.SetRenderFunc((PreparePassData data, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    cmd.SetComputeIntParams(data.shader, s_RenderSizeId, data.renderSize.x, data.renderSize.y);
                    cmd.SetComputeFloatParam(data.shader, s_ReactiveScaleId, data.reactiveScale);
                    cmd.SetComputeFloatParam(data.shader, s_ReactiveCutoffId, data.reactiveCutoff);
                    cmd.SetComputeFloatParam(data.shader, s_ReactiveBinaryValueId, data.reactiveBinaryValue);
                    cmd.SetComputeIntParam(data.shader, s_UseAutoReactiveId, data.useAutoReactive);
                    cmd.SetComputeIntParam(data.shader, s_ReversedZId, data.reversedZ);

                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_InputColorId, data.inputColor);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_InputOpaqueColorId, data.inputOpaqueColor);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_InputDepthId, data.inputDepth);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_InputMotionVectorsId, data.inputMotion);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_DilatedMotionId, data.dilatedMotion);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_DilatedDepthId, data.dilatedDepth);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_ReactiveMaskId, data.reactiveMask);

                    int gx = (data.renderSize.x + 7) / 8;
                    int gy = (data.renderSize.y + 7) / 8;
                    cmd.DispatchCompute(data.shader, data.kernel, gx, gy, 1);
                });
            }

            // -----------------------------------------------------------------
            // PASS 2: Temporal Upsampling & Lanczos2 Accumulation
            // -----------------------------------------------------------------
            using (var builder = renderGraph.AddComputePass<AccumulatePassData>("FSR3 Temporal Accumulate", out var passData))
            {
                passData.shader = m_AccumulateShader;
                passData.kernel = m_AccumulateKernel;
                passData.inputColor = resourceData.activeColorTexture;
                passData.dilatedMotion = dilatedMotion;
                passData.dilatedDepth = dilatedDepth;
                passData.reactiveMask = reactiveMask;
                passData.historyColor = historyColorHandle;
                passData.historyDepth = historyDepthHandle;
                passData.outputColor = upscaledColor;
                passData.outputDepth = upscaledDepth;
                passData.renderSize = new Vector2Int(renderW, renderH);
                passData.displaySize = new Vector2Int(displayW, displayH);
                passData.jitterOffset = jitterOffset;
                passData.resetHistory = resetHistory ? 1.0f : 0.0f;
                passData.maxAccumulation = Mathf.Clamp(m_Settings.maxTemporalAccumulation, 0.5f, 0.97f);
                passData.debugView = (int)m_Settings.debugView;

                builder.UseTexture(passData.inputColor, AccessFlags.Read);
                builder.UseTexture(passData.dilatedMotion, AccessFlags.Read);
                builder.UseTexture(passData.dilatedDepth, AccessFlags.Read);
                builder.UseTexture(passData.reactiveMask, AccessFlags.Read);
                builder.UseTexture(passData.historyColor, AccessFlags.Read);
                builder.UseTexture(passData.historyDepth, AccessFlags.Read);
                builder.UseTexture(passData.outputColor, AccessFlags.Write);
                builder.UseTexture(passData.outputDepth, AccessFlags.Write);

                builder.SetRenderFunc((AccumulatePassData data, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    cmd.SetComputeIntParams(data.shader, s_RenderSizeId, data.renderSize.x, data.renderSize.y);
                    cmd.SetComputeIntParams(data.shader, s_DisplaySizeId, data.displaySize.x, data.displaySize.y);
                    cmd.SetComputeVectorParam(data.shader, s_JitterOffsetId, new Vector4(data.jitterOffset.x, data.jitterOffset.y, 0f, 0f));
                    cmd.SetComputeFloatParam(data.shader, s_ResetHistoryId, data.resetHistory);
                    cmd.SetComputeFloatParam(data.shader, s_MaxAccumulationId, data.maxAccumulation);
                    cmd.SetComputeIntParam(data.shader, s_DebugViewId, data.debugView);

                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_InputColorId, data.inputColor);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_DilatedMotionId, data.dilatedMotion);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_DilatedDepthId, data.dilatedDepth);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_ReactiveMaskId, data.reactiveMask);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_HistoryColorId, data.historyColor);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_HistoryDepthId, data.historyDepth);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_OutputColorId, data.outputColor);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, s_OutputDepthId, data.outputDepth);

                    int gx = (data.displaySize.x + 7) / 8;
                    int gy = (data.displaySize.y + 7) / 8;
                    cmd.DispatchCompute(data.shader, data.kernel, gx, gy, 1);
                });
            }

            // -----------------------------------------------------------------
            // PASS 3: Persist Unsharpened Upscaled Result into History Buffers
            // -----------------------------------------------------------------
            using (var builder = renderGraph.AddUnsafePass<CopyHistoryPassData>("FSR3 Persist History", out var passData))
            {
                passData.srcColor = upscaledColor;
                passData.dstColor = historyColorHandle;
                passData.srcDepth = upscaledDepth;
                passData.dstDepth = historyDepthHandle;

                builder.UseTexture(passData.srcColor, AccessFlags.Read);
                builder.UseTexture(passData.dstColor, AccessFlags.Write);
                builder.UseTexture(passData.srcDepth, AccessFlags.Read);
                builder.UseTexture(passData.dstDepth, AccessFlags.Write);

                builder.SetRenderFunc((CopyHistoryPassData data, UnsafeGraphContext ctx) =>
                {
                    var cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                    cmd.CopyTexture(data.srcColor, data.dstColor);
                    cmd.CopyTexture(data.srcDepth, data.dstDepth);
                });
            }

            history.initialized = true;

            // -----------------------------------------------------------------
            // PASS 4 (Optional): AMD Robust Contrast Adaptive Sharpening (RCAS)
            // -----------------------------------------------------------------
            TextureHandle finalOutput = upscaledColor;
            if (m_Settings.enableRCAS && m_Settings.debugView == FSR3DebugView.None)
            {
                TextureDesc rcasDesc = new TextureDesc(displayW, displayH)
                {
                    colorFormat = uavColorFormat,
                    enableRandomWrite = true,
                    name = "_FSR3_RCASColor"
                };
                TextureHandle rcasColor = renderGraph.CreateTexture(rcasDesc);

                using (var builder = renderGraph.AddComputePass<RcasPassData>("FSR3 RCAS Sharpening", out var passData))
                {
                    passData.shader = m_RcasShader;
                    passData.kernel = m_RcasKernel;
                    passData.inputColor = upscaledColor;
                    passData.outputColor = rcasColor;
                    passData.displaySize = new Vector2Int(displayW, displayH);
                    passData.rcasStops = FSR3Math.SharpnessToRcasStops(m_Settings.sharpness);

                    builder.UseTexture(passData.inputColor, AccessFlags.Read);
                    builder.UseTexture(passData.outputColor, AccessFlags.Write);

                    builder.SetRenderFunc((RcasPassData data, ComputeGraphContext ctx) =>
                    {
                        var cmd = ctx.cmd;
                        cmd.SetComputeIntParams(data.shader, s_DisplaySizeId, data.displaySize.x, data.displaySize.y);
                        cmd.SetComputeFloatParam(data.shader, s_SharpnessId, data.rcasStops);
                        cmd.SetComputeTextureParam(data.shader, data.kernel, s_InputColorId, data.inputColor);
                        cmd.SetComputeTextureParam(data.shader, data.kernel, s_OutputColorId, data.outputColor);

                        int gx = (data.displaySize.x + 7) / 8;
                        int gy = (data.displaySize.y + 7) / 8;
                        cmd.DispatchCompute(data.shader, data.kernel, gx, gy, 1);
                    });
                }

                finalOutput = rcasColor;
            }

            // Hand off upscaled frame to URP post-processing & final blit
            resourceData.cameraColor = finalOutput;
        }

        ~FSR3RenderPass()
        {
            ReleaseUnmanaged();
        }

        private void ReleaseUnmanaged()
        {
            for (int i = 0; i < ParamRingSize; i++)
            {
                if (m_UpscaleParamsRing[i] != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(m_UpscaleParamsRing[i]);
                    m_UpscaleParamsRing[i] = IntPtr.Zero;
                }
                if (m_FrameGenParamsRing[i] != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(m_FrameGenParamsRing[i]);
                    m_FrameGenParamsRing[i] = IntPtr.Zero;
                }
            }
        }

        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;

            foreach (var h in m_CameraHistories.Values)
            {
                h.Dispose();
            }
            m_CameraHistories.Clear();
            ReleaseUnmanaged();
            GC.SuppressFinalize(this);
        }
    }
}

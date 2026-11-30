using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// High Definition Render Pipeline (HDRP 17+) CustomPass for AMD FidelityFX FSR 3.1.3 in Unity 6.
    /// Add to a Global CustomPassVolume with Injection Point = BeforePostProcess.
    /// Brings official AMD FSR 3.1.3 Upscaling + Standalone Frame Generation (DX12) and
    /// cross-API Compute Shader fallback (DX11/Vulkan/Metal) into Unity 6 HDRP.
    /// </summary>
    [Serializable]
    public class FSR3HDRPCustomPass : CustomPass, IFSR3Backend
    {
        public FSR3Settings settings = new FSR3Settings();

        [Header("Compute Shaders (Required for DX11/Vulkan/Metal Fallback)")]
        public ComputeShader prepareInputsShader;
        public ComputeShader temporalAccumulateShader;
        public ComputeShader rcasShader;

        private RTHandle m_InputColor2D;
        private RTHandle m_InputDepth2D;
        private RTHandle m_InputMotion2D;
        private RTHandle m_UpscaledOutput;
        private RTHandle m_UpscaledDepth;
        private RTHandle m_HistoryColor;
        private RTHandle m_HistoryDepth;
        private RTHandle m_DilatedMotion;
        private RTHandle m_DilatedDepth;
        private RTHandle m_ReactiveMask;
        private RTHandle m_RcasOutput;
        private bool m_HistoryInitialized;
        private int m_AllocRenderW, m_AllocRenderH, m_AllocDisplayW, m_AllocDisplayH;

        private int m_PrepareKernel = -1;
        private int m_AccumulateKernel = -1;
        private int m_RcasKernel = -1;

        // 4-slot unmanaged ring buffers for Native AMD DX12
        private const int ParamRingSize = 4;
        private readonly IntPtr[] m_UpscaleParamsRing = new IntPtr[ParamRingSize];
        private readonly IntPtr[] m_FrameGenParamsRing = new IntPtr[ParamRingSize];
        private int m_RingIndex;
        private ulong m_FgFrameId;
        private bool m_RingAllocated;

        // Live telemetry
        public FSR3Settings Settings => settings;
        public string PipelineName => "HDRP (CustomPass)";
        public Vector2Int LastRenderSize { get; private set; }
        public Vector2Int LastDisplaySize { get; private set; }
        public float LiveFrameTimeMs { get; private set; }
        public float LiveFps => LiveFrameTimeMs > 0.01f ? 1000.0f / LiveFrameTimeMs : 0f;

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

        public void ResetTemporalHistory()
        {
            m_HistoryInitialized = false;
        }

        protected override void Setup(ScriptableRenderContext renderContext, CommandBuffer cmd)
        {
            name = "AMD FidelityFX FSR 3.1.3 (HDRP)";
            m_PrepareKernel    = prepareInputsShader != null ? prepareInputsShader.FindKernel("CSPrepareInputs") : -1;
            m_AccumulateKernel = temporalAccumulateShader != null ? temporalAccumulateShader.FindKernel("CSTemporalAccumulate") : -1;
            m_RcasKernel       = rcasShader != null ? rcasShader.FindKernel("CSRCAS") : -1;
            EnsureRingBuffers();
            m_HistoryInitialized = false;
            FSR3.RegisterBackend(this);
        }

        protected override void Execute(CustomPassContext ctx)
        {
            if (ctx.hdCamera == null || ctx.hdCamera.camera == null)
                return;

            Camera cam = ctx.hdCamera.camera;
            if (cam.cameraType == CameraType.Preview)
                return;
            if (cam.cameraType == CameraType.SceneView && !settings.applyToSceneView)
                return;

            if (ctx.cameraColorBuffer == null || ctx.cameraDepthBuffer == null || ctx.cameraMotionVectorsBuffer == null)
                return;

            int renderW = Mathf.Max(1, ctx.hdCamera.actualWidth);
            int renderH = Mathf.Max(1, ctx.hdCamera.actualHeight);
            int displayW = Mathf.Max(renderW, cam.pixelWidth);
            int displayH = Mathf.Max(renderH, cam.pixelHeight);

            LastRenderSize = new Vector2Int(renderW, renderH);
            LastDisplaySize = new Vector2Int(displayW, displayH);
            float dtMs = Mathf.Clamp(Time.unscaledDeltaTime * 1000.0f, 0.1f, 250.0f);
            LiveFrameTimeMs = LiveFrameTimeMs <= 0.01f ? dtMs : Mathf.Lerp(LiveFrameTimeMs, dtMs, 0.08f);

            GraphicsFormat srcColorFmt = (ctx.cameraColorBuffer.rt != null && ctx.cameraColorBuffer.rt.graphicsFormat != GraphicsFormat.None)
                ? ctx.cameraColorBuffer.rt.graphicsFormat
                : GraphicsFormat.R16G16B16A16_SFloat;
            GraphicsFormat srcMvFmt = (ctx.cameraMotionVectorsBuffer.rt != null && ctx.cameraMotionVectorsBuffer.rt.graphicsFormat != GraphicsFormat.None)
                ? ctx.cameraMotionVectorsBuffer.rt.graphicsFormat
                : GraphicsFormat.R16G16_SFloat;

            EnsureBuffers(renderW, renderH, displayW, displayH, srcColorFmt, srcMvFmt);

            // Copy exact (renderW x renderH) sub-rect from slice 0 into format-matched flat Tex2D buffers
            // (avoids Tex2DArray vs Tex2D dimension mismatches and RTHandle over-allocation scaling bugs).
            if (ctx.cameraColorBuffer.rt != null && ctx.cameraMotionVectorsBuffer.rt != null)
            {
                int cw = Mathf.Min(renderW, ctx.cameraColorBuffer.rt.width);
                int ch = Mathf.Min(renderH, ctx.cameraColorBuffer.rt.height);
                ctx.cmd.CopyTexture(ctx.cameraColorBuffer, 0, 0, 0, 0, cw, ch, m_InputColor2D, 0, 0, 0, 0);
                int mw = Mathf.Min(renderW, ctx.cameraMotionVectorsBuffer.rt.width);
                int mh = Mathf.Min(renderH, ctx.cameraMotionVectorsBuffer.rt.height);
                ctx.cmd.CopyTexture(ctx.cameraMotionVectorsBuffer, 0, 0, 0, 0, mw, mh, m_InputMotion2D, 0, 0, 0, 0);
            }

            Vector2 jitterOffset = Vector2.zero;
            bool resetHistory = !m_HistoryInitialized;
            if (cam.TryGetComponent<FSR3CameraJitter>(out var jitterComp))
            {
                jitterOffset = jitterComp.CurrentJitterPixels;
                if (jitterComp.ConsumeHistoryReset())
                    resetHistory = true;
            }

            // =================================================================
            // PATH 1: OFFICIAL AMD NATIVE DX12 (FSR 3.1.3 Upscaling + FG)
            // =================================================================
            if (settings.useOfficialAmdNativeDX12 &&
                FfxFsr3Native.IsSupportedNativeGraphicsApi() &&
                FfxFsr3Native.TryIsNativeReady(out _) &&
                ctx.cameraColorBuffer.rt != null &&
                ctx.cameraColorBuffer.rt.antiAliasing <= 1 &&
                m_InputColor2D.rt != null &&
                m_InputDepth2D.rt != null &&
                m_InputMotion2D.rt != null &&
                m_UpscaledOutput.rt != null)
            {
                EnsureRingBuffers();
                int slot = m_RingIndex;
                m_RingIndex = (m_RingIndex + 1) % ParamRingSize;
                m_FgFrameId++;

                IntPtr colorPtr = m_InputColor2D.rt.GetNativeTexturePtr();
                IntPtr depthPtr = ctx.cameraDepthBuffer.rt != null ? ctx.cameraDepthBuffer.rt.GetNativeTexturePtr() : IntPtr.Zero;
                IntPtr mvPtr    = m_InputMotion2D.rt.GetNativeTexturePtr();
                IntPtr outPtr   = m_UpscaledOutput.rt.GetNativeTexturePtr();

                if (colorPtr != IntPtr.Zero && depthPtr != IntPtr.Zero && mvPtr != IntPtr.Zero && outPtr != IntPtr.Zero)
                {
                    var up = new FfxUnityUpscaleParams
                    {
                        colorResource = colorPtr,
                        colorOpaqueResource = IntPtr.Zero,
                        depthResource = depthPtr,
                        motionVectorsResource = mvPtr,
                        reactiveResource = IntPtr.Zero,
                        outputResource = outPtr,
                        renderWidth = (uint)renderW,
                        renderHeight = (uint)renderH,
                        displayWidth = (uint)displayW,
                        displayHeight = (uint)displayH,
                        jitterX = jitterOffset.x,
                        jitterY = jitterOffset.y,
                        mvScaleX = -renderW,
                        mvScaleY = -renderH,
                        frameTimeDeltaMs = dtMs,
                        cameraNear = cam.nearClipPlane,
                        cameraFar = cam.farClipPlane,
                        cameraFovVerticalRad = cam.fieldOfView * Mathf.Deg2Rad,
                        sharpness = settings.sharpness,
                        reactiveScale = settings.reactiveScale,
                        reactiveCutoff = settings.reactiveCutoffThreshold,
                        reactiveBinaryValue = settings.reactiveBinaryValue,
                        enableSharpening = settings.enableRCAS ? 1 : 0,
                        enableAutoReactive = 0,
                        resetHistory = resetHistory ? 1 : 0,
                        reversedZ = SystemInfo.usesReversedZBuffer ? 1 : 0,
                        hdrInput = 1,
                        drawDebugView = settings.debugView != FSR3DebugView.None ? 1 : 0
                    };
                    Marshal.StructureToPtr(up, m_UpscaleParamsRing[slot], false);

                    IntPtr cb = FfxFsr3Native.GetActiveRenderEventAndDataFunc();
                    ctx.cmd.IssuePluginEventAndData(cb, FfxFsr3Native.EventUpscaleDispatch, m_UpscaleParamsRing[slot]);

                    if (!Application.isEditor &&
                        SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12 &&
                        settings.enableFrameGeneration &&
                        cam.cameraType == CameraType.Game)
                    {
                        Transform tr = cam.transform;
                        var fg = new FfxUnityFrameGenParams
                        {
                            depthResource = depthPtr,
                            motionVectorsResource = mvPtr,
                            hudlessResource = settings.enableHudlessUiComposition ? outPtr : IntPtr.Zero,
                            frameId = m_FgFrameId,
                            renderWidth = (uint)renderW,
                            renderHeight = (uint)renderH,
                            displayWidth = (uint)displayW,
                            displayHeight = (uint)displayH,
                            jitterX = jitterOffset.x,
                            jitterY = jitterOffset.y,
                            mvScaleX = -renderW,
                            mvScaleY = -renderH,
                            frameTimeDeltaMs = dtMs,
                            cameraNear = cam.nearClipPlane,
                            cameraFar = cam.farClipPlane,
                            cameraFovVerticalRad = cam.fieldOfView * Mathf.Deg2Rad,
                            camPosX = tr.position.x, camPosY = tr.position.y, camPosZ = tr.position.z,
                            camUpX = tr.up.x, camUpY = tr.up.y, camUpZ = tr.up.z,
                            camRightX = tr.right.x, camRightY = tr.right.y, camRightZ = tr.right.z,
                            camForwardX = tr.forward.x, camForwardY = tr.forward.y, camForwardZ = tr.forward.z,
                            enabled = 1,
                            allowAsync = settings.allowAsyncFrameGen ? 1 : 0,
                            reset = resetHistory ? 1 : 0,
                            reversedZ = SystemInfo.usesReversedZBuffer ? 1 : 0,
                            drawDebugTearLines = settings.drawFgDebugTearLines ? 1 : 0,
                            drawDebugPacingLines = settings.drawFgDebugPacingLines ? 1 : 0
                        };
                        Marshal.StructureToPtr(fg, m_FrameGenParamsRing[slot], false);
                        ctx.cmd.IssuePluginEventAndData(cb, FfxFsr3Native.EventFgConfigure, m_FrameGenParamsRing[slot]);
                        ctx.cmd.IssuePluginEventAndData(cb, FfxFsr3Native.EventFgPrepareDispatch, m_FrameGenParamsRing[slot]);
                    }

                    HDUtils.BlitCameraTexture(ctx.cmd, m_UpscaledOutput, ctx.cameraColorBuffer);
                    m_HistoryInitialized = true;
                    return;
                }
            }

            // =================================================================
            // PATH 2: CROSS-API COMPUTE FALLBACK (DX11 / Vulkan / Metal / Legacy)
            // =================================================================
            if (m_PrepareKernel < 0 || m_AccumulateKernel < 0)
                return;

            var cmd = ctx.cmd;

            cmd.SetComputeIntParams(prepareInputsShader, s_RenderSizeId, renderW, renderH);
            cmd.SetComputeFloatParam(prepareInputsShader, s_ReactiveScaleId, settings.reactiveScale);
            cmd.SetComputeFloatParam(prepareInputsShader, s_ReactiveCutoffId, settings.reactiveCutoffThreshold);
            cmd.SetComputeFloatParam(prepareInputsShader, s_ReactiveBinaryValueId, settings.reactiveBinaryValue);
            cmd.SetComputeIntParam(prepareInputsShader, s_UseAutoReactiveId, 0);
            cmd.SetComputeIntParam(prepareInputsShader, s_ReversedZId, SystemInfo.usesReversedZBuffer ? 1 : 0);
            cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_InputColorId, m_InputColor2D);
            cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_InputOpaqueColorId, m_InputColor2D);
            cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_InputDepthId, ctx.cameraDepthBuffer);
            cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_InputMotionVectorsId, m_InputMotion2D);
            cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_DilatedMotionId, m_DilatedMotion);
            cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_DilatedDepthId, m_DilatedDepth);
            cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_ReactiveMaskId, m_ReactiveMask);
            cmd.DispatchCompute(prepareInputsShader, m_PrepareKernel, (renderW + 7) / 8, (renderH + 7) / 8, 1);

            cmd.SetComputeIntParams(temporalAccumulateShader, s_RenderSizeId, renderW, renderH);
            cmd.SetComputeIntParams(temporalAccumulateShader, s_DisplaySizeId, displayW, displayH);
            cmd.SetComputeVectorParam(temporalAccumulateShader, s_JitterOffsetId, jitterOffset);
            cmd.SetComputeFloatParam(temporalAccumulateShader, s_ResetHistoryId, resetHistory ? 1.0f : 0.0f);
            cmd.SetComputeFloatParam(temporalAccumulateShader, s_MaxAccumulationId, settings.maxTemporalAccumulation);
            cmd.SetComputeIntParam(temporalAccumulateShader, s_DebugViewId, (int)settings.debugView);
            cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_InputColorId, m_InputColor2D);
            cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_DilatedMotionId, m_DilatedMotion);
            cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_DilatedDepthId, m_DilatedDepth);
            cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_ReactiveMaskId, m_ReactiveMask);
            cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_HistoryColorId, m_HistoryColor);
            cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_HistoryDepthId, m_HistoryDepth);
            cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_OutputColorId, m_UpscaledOutput);
            cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_OutputDepthId, m_UpscaledDepth);
            cmd.DispatchCompute(temporalAccumulateShader, m_AccumulateKernel, (displayW + 7) / 8, (displayH + 7) / 8, 1);

            cmd.CopyTexture(m_UpscaledOutput, m_HistoryColor);
            cmd.CopyTexture(m_UpscaledDepth, m_HistoryDepth);

            RTHandle finalOut = m_UpscaledOutput;
            if (settings.enableRCAS && m_RcasKernel >= 0 && settings.debugView == FSR3DebugView.None)
            {
                cmd.SetComputeIntParams(rcasShader, s_DisplaySizeId, displayW, displayH);
                cmd.SetComputeFloatParam(rcasShader, s_SharpnessId, FSR3Math.SharpnessToRcasStops(settings.sharpness));
                cmd.SetComputeTextureParam(rcasShader, m_RcasKernel, s_InputColorId, m_UpscaledOutput);
                cmd.SetComputeTextureParam(rcasShader, m_RcasKernel, s_OutputColorId, m_RcasOutput);
                cmd.DispatchCompute(rcasShader, m_RcasKernel, (displayW + 7) / 8, (displayH + 7) / 8, 1);
                finalOut = m_RcasOutput;
            }

            HDUtils.BlitCameraTexture(cmd, finalOut, ctx.cameraColorBuffer);
            m_HistoryInitialized = true;
        }

        protected override void Cleanup()
        {
            FSR3.UnregisterBackend(this);
            ReleaseBuffers();
            FreeRingBuffers();
        }

        ~FSR3HDRPCustomPass()
        {
            FreeRingBuffers();
        }

        private void EnsureRingBuffers()
        {
            if (m_RingAllocated) return;
            int upSize = Marshal.SizeOf<FfxUnityUpscaleParams>();
            int fgSize = Marshal.SizeOf<FfxUnityFrameGenParams>();
            for (int i = 0; i < ParamRingSize; i++)
            {
                m_UpscaleParamsRing[i] = Marshal.AllocHGlobal(upSize);
                m_FrameGenParamsRing[i] = Marshal.AllocHGlobal(fgSize);
            }
            m_RingAllocated = true;
        }

        private void FreeRingBuffers()
        {
            if (!m_RingAllocated) return;
            m_RingAllocated = false;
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

        private GraphicsFormat m_AllocColorFmt;
        private GraphicsFormat m_AllocMvFmt;

        private void EnsureBuffers(int renderW, int renderH, int displayW, int displayH, GraphicsFormat srcColorFmt, GraphicsFormat srcMvFmt)
        {
            if (m_UpscaledOutput != null &&
                m_AllocRenderW == renderW && m_AllocRenderH == renderH &&
                m_AllocDisplayW == displayW && m_AllocDisplayH == displayH &&
                m_AllocColorFmt == srcColorFmt && m_AllocMvFmt == srcMvFmt)
                return;

            ReleaseBuffers();
            m_AllocRenderW = renderW;
            m_AllocRenderH = renderH;
            m_AllocDisplayW = displayW;
            m_AllocDisplayH = displayH;
            m_AllocColorFmt = srcColorFmt;
            m_AllocMvFmt = srcMvFmt;
            m_HistoryInitialized = false;

            GraphicsFormat uavColorFmt = GraphicsFormat.R16G16B16A16_SFloat;
            m_InputColor2D   = RTHandles.Alloc(renderW, renderH, colorFormat: srcColorFmt, enableRandomWrite: false, name: "_FSR3_HDRP_InputColor2D");
            m_InputDepth2D   = RTHandles.Alloc(renderW, renderH, colorFormat: GraphicsFormat.R32_SFloat, enableRandomWrite: false, name: "_FSR3_HDRP_InputDepth2D");
            m_InputMotion2D  = RTHandles.Alloc(renderW, renderH, colorFormat: srcMvFmt, enableRandomWrite: false, name: "_FSR3_HDRP_InputMotion2D");
            m_DilatedMotion  = RTHandles.Alloc(renderW, renderH, colorFormat: GraphicsFormat.R16G16_SFloat, enableRandomWrite: true, name: "_FSR3_HDRP_DilatedMV");
            m_DilatedDepth   = RTHandles.Alloc(renderW, renderH, colorFormat: GraphicsFormat.R32_SFloat, enableRandomWrite: true, name: "_FSR3_HDRP_DilatedDepth");
            m_ReactiveMask   = RTHandles.Alloc(renderW, renderH, colorFormat: GraphicsFormat.R8_UNorm, enableRandomWrite: true, name: "_FSR3_HDRP_Reactive");
            m_UpscaledOutput = RTHandles.Alloc(displayW, displayH, colorFormat: uavColorFmt, enableRandomWrite: true, name: "_FSR3_HDRP_Upscaled");
            m_UpscaledDepth  = RTHandles.Alloc(displayW, displayH, colorFormat: GraphicsFormat.R32_SFloat, enableRandomWrite: true, name: "_FSR3_HDRP_UpscaledDepth");
            m_HistoryColor   = RTHandles.Alloc(displayW, displayH, colorFormat: uavColorFmt, enableRandomWrite: true, name: "_FSR3_HDRP_HistoryColor");
            m_HistoryDepth   = RTHandles.Alloc(displayW, displayH, colorFormat: GraphicsFormat.R32_SFloat, enableRandomWrite: true, name: "_FSR3_HDRP_HistoryDepth");
            m_RcasOutput     = RTHandles.Alloc(displayW, displayH, colorFormat: uavColorFmt, enableRandomWrite: true, name: "_FSR3_HDRP_RCAS");
        }

        private void ReleaseBuffers()
        {
            m_InputColor2D?.Release();   m_InputColor2D = null;
            m_InputDepth2D?.Release();   m_InputDepth2D = null;
            m_InputMotion2D?.Release();  m_InputMotion2D = null;
            m_DilatedMotion?.Release();  m_DilatedMotion = null;
            m_DilatedDepth?.Release();   m_DilatedDepth = null;
            m_ReactiveMask?.Release();   m_ReactiveMask = null;
            m_UpscaledOutput?.Release(); m_UpscaledOutput = null;
            m_UpscaledDepth?.Release();  m_UpscaledDepth = null;
            m_HistoryColor?.Release();   m_HistoryColor = null;
            m_HistoryDepth?.Release();   m_HistoryDepth = null;
            m_RcasOutput?.Release();     m_RcasOutput = null;
            m_HistoryInitialized = false;
        }
    }
}

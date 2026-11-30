using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Built-in Render Pipeline (BiRP) component for AMD FidelityFX FSR 3.1.3 in Unity 6.
    /// Attach to your Main Camera when using the Built-in Render Pipeline (no URP/HDRP required).
    /// Supports official AMD DX12 Native SDK (FSR 3.1.3 Upscaling + Standalone Frame Generation)
    /// AND automatic cross-API Compute Shader fallback on DX11, Vulkan, Metal, and legacy GPUs.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    [AddComponentMenu("Rendering/AMD FidelityFX FSR 3 (Built-in Camera)")]
    public sealed class FSR3BuiltInCamera : MonoBehaviour, IFSR3Backend
    {
        public FSR3Settings settings = new FSR3Settings();

        [Header("Compute Shaders (Required for DX11/Vulkan/Metal Fallback)")]
        public ComputeShader prepareInputsShader;
        public ComputeShader temporalAccumulateShader;
        public ComputeShader rcasShader;

        private Camera m_Camera;
        private FSR3CameraJitter m_Jitter;
        private RenderTexture m_OriginalTarget;
        private bool m_RedirectedTarget;

        // Render-resolution & display-resolution buffers
        private RenderTexture m_LowResColor;
        private RenderTexture m_DepthCopy;
        private RenderTexture m_MotionCopy;
        private RenderTexture m_UpscaledOutput;
        private RenderTexture m_UpscaledDepth;
        private RenderTexture m_HistoryColor;
        private RenderTexture m_HistoryDepth;
        private RenderTexture m_DilatedMotion;
        private RenderTexture m_DilatedDepth;
        private RenderTexture m_ReactiveMask;
        private RenderTexture m_RcasOutput;
        private bool m_HistoryInitialized;
        private int m_AllocRenderW, m_AllocRenderH, m_AllocDisplayW, m_AllocDisplayH;

        private CommandBuffer m_Cmd;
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
        public string PipelineName => "Built-in Render Pipeline";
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

        private void OnEnable()
        {
            m_Camera = GetComponent<Camera>();
            m_Camera.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            m_Camera.allowMSAA = false;

            m_Jitter = GetComponent<FSR3CameraJitter>();
            if (m_Jitter == null)
                m_Jitter = gameObject.AddComponent<FSR3CameraJitter>();

            m_Cmd = new CommandBuffer { name = "AMD FidelityFX FSR 3 (Built-in)" };
            CacheKernels();
            EnsureRingBuffers();
            m_HistoryInitialized = false;
            FSR3.RegisterBackend(this);
        }

        private void OnDisable()
        {
            FSR3.UnregisterBackend(this);
            RestoreTargetTexture();
            ReleaseRenderTextures();
            m_Cmd?.Release();
            m_Cmd = null;
        }

        private void OnDestroy()
        {
            FreeRingBuffers();
        }

        ~FSR3BuiltInCamera()
        {
            FreeRingBuffers();
        }

        public void ResetTemporalHistory()
        {
            m_HistoryInitialized = false;
            if (m_Jitter != null)
                m_Jitter.ResetHistory();
        }

        private void CacheKernels()
        {
            m_PrepareKernel    = prepareInputsShader != null ? prepareInputsShader.FindKernel("CSPrepareInputs") : -1;
            m_AccumulateKernel = temporalAccumulateShader != null ? temporalAccumulateShader.FindKernel("CSTemporalAccumulate") : -1;
            m_RcasKernel       = rcasShader != null ? rcasShader.FindKernel("CSRCAS") : -1;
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

        private void RestoreTargetTexture()
        {
            if (m_RedirectedTarget && m_Camera != null)
            {
                m_Camera.targetTexture = m_OriginalTarget;
                m_RedirectedTarget = false;
            }
        }

        private void OnPreCull()
        {
            if (GraphicsSettings.currentRenderPipeline != null || m_Camera == null || m_Camera.cameraType != CameraType.Game)
                return;

            m_Camera.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            m_OriginalTarget = m_Camera.targetTexture;

            int displayW = m_OriginalTarget != null ? m_OriginalTarget.width : Mathf.Max(1, Screen.width);
            int displayH = m_OriginalTarget != null ? m_OriginalTarget.height : Mathf.Max(1, Screen.height);
            float scale = FSR3Math.GetUrpRenderScale(settings.qualityMode, settings.customUpscaleRatio);
            int renderW = Mathf.Clamp(Mathf.RoundToInt(displayW * scale), 64, displayW);
            int renderH = Mathf.Clamp(Mathf.RoundToInt(displayH * scale), 64, displayH);

            EnsureRenderTextures(renderW, renderH, displayW, displayH);

            // Drive jitter with exact pre-redirect dimensions (prevents double-downscaled jitter)
            if (m_Jitter != null)
                m_Jitter.ApplyJitterWithExplicitSize(m_Camera, renderW, renderH, displayW, displayH);

            m_Camera.targetTexture = m_LowResColor;
            m_RedirectedTarget = true;
        }

        private void OnPostRender()
        {
            // Safety net: ensure camera targetTexture is restored even if OnRenderImage is skipped
            RestoreTargetTexture();
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            // Restore original camera target before blitting to screen/destination
            RenderTexture finalDest = m_RedirectedTarget ? m_OriginalTarget : destination;
            RestoreTargetTexture();

            if (GraphicsSettings.currentRenderPipeline != null || source == null || m_Cmd == null)
            {
                Graphics.Blit(source, finalDest);
                return;
            }

            int renderW = source.width;
            int renderH = source.height;
            int displayW = finalDest != null ? finalDest.width : Mathf.Max(renderW, Screen.width);
            int displayH = finalDest != null ? finalDest.height : Mathf.Max(renderH, Screen.height);

            LastRenderSize = new Vector2Int(renderW, renderH);
            LastDisplaySize = new Vector2Int(displayW, displayH);
            float dtMs = Mathf.Clamp(Time.unscaledDeltaTime * 1000.0f, 0.1f, 250.0f);
            LiveFrameTimeMs = LiveFrameTimeMs <= 0.01f ? dtMs : Mathf.Lerp(LiveFrameTimeMs, dtMs, 0.08f);

            EnsureRenderTextures(renderW, renderH, displayW, displayH);

            Vector2 jitterOffset = m_Jitter != null ? m_Jitter.CurrentJitterPixels : Vector2.zero;
            bool resetHistory = !m_HistoryInitialized || (m_Jitter != null && m_Jitter.ConsumeHistoryReset());

            Texture depthTex = Shader.GetGlobalTexture("_CameraDepthTexture");
            Texture mvTex = Shader.GetGlobalTexture("_CameraMotionVectorsTexture");
            if (depthTex == null || mvTex == null)
            {
                Graphics.Blit(source, finalDest);
                return;
            }

            // Copy global depth & motion vectors into explicit RTs so GetNativeTexturePtr() & compute reads are always valid
            Graphics.Blit(depthTex, m_DepthCopy);
            Graphics.Blit(mvTex, m_MotionCopy);

            // =================================================================
            // PATH 1: OFFICIAL AMD NATIVE DX12 (FSR 3.1.3 Upscaling + FG)
            // =================================================================
            if (settings.useOfficialAmdNativeDX12 &&
                FfxFsr3Native.IsSupportedNativeGraphicsApi() &&
                FfxFsr3Native.TryIsNativeReady(out _))
            {
                EnsureRingBuffers();
                int slot = m_RingIndex;
                m_RingIndex = (m_RingIndex + 1) % ParamRingSize;
                m_FgFrameId++;

                IntPtr colorPtr = source.GetNativeTexturePtr();
                IntPtr depthPtr = m_DepthCopy.GetNativeTexturePtr();
                IntPtr mvPtr = m_MotionCopy.GetNativeTexturePtr();
                IntPtr outPtr = m_UpscaledOutput.GetNativeTexturePtr();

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
                        cameraNear = m_Camera.nearClipPlane,
                        cameraFar = m_Camera.farClipPlane,
                        cameraFovVerticalRad = m_Camera.fieldOfView * Mathf.Deg2Rad,
                        sharpness = settings.sharpness,
                        reactiveScale = settings.reactiveScale,
                        reactiveCutoff = settings.reactiveCutoffThreshold,
                        reactiveBinaryValue = settings.reactiveBinaryValue,
                        enableSharpening = settings.enableRCAS ? 1 : 0,
                        enableAutoReactive = 0,
                        resetHistory = resetHistory ? 1 : 0,
                        reversedZ = SystemInfo.usesReversedZBuffer ? 1 : 0,
                        hdrInput = m_Camera.allowHDR ? 1 : 0,
                        drawDebugView = settings.debugView != FSR3DebugView.None ? 1 : 0
                    };
                    Marshal.StructureToPtr(up, m_UpscaleParamsRing[slot], false);

                    m_Cmd.Clear();
                    IntPtr cb = FfxFsr3Native.GetActiveRenderEventAndDataFunc();
                    m_Cmd.IssuePluginEventAndData(cb, FfxFsr3Native.EventUpscaleDispatch, m_UpscaleParamsRing[slot]);

                    if (!Application.isEditor &&
                        SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12 &&
                        settings.enableFrameGeneration)
                    {
                        Transform tr = m_Camera.transform;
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
                            cameraNear = m_Camera.nearClipPlane,
                            cameraFar = m_Camera.farClipPlane,
                            cameraFovVerticalRad = m_Camera.fieldOfView * Mathf.Deg2Rad,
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
                        m_Cmd.IssuePluginEventAndData(cb, FfxFsr3Native.EventFgConfigure, m_FrameGenParamsRing[slot]);
                        m_Cmd.IssuePluginEventAndData(cb, FfxFsr3Native.EventFgPrepareDispatch, m_FrameGenParamsRing[slot]);
                    }

                    Graphics.ExecuteCommandBuffer(m_Cmd);
                    m_HistoryInitialized = true;
                    Graphics.Blit(m_UpscaledOutput, finalDest);
                    return;
                }
            }

            // =================================================================
            // PATH 2: CROSS-API COMPUTE FALLBACK (DX11 / Vulkan / Metal / Legacy)
            // =================================================================
            if (m_PrepareKernel < 0 || m_AccumulateKernel < 0)
                CacheKernels();

            if (m_PrepareKernel < 0 || m_AccumulateKernel < 0)
            {
                Graphics.Blit(source, finalDest);
                return;
            }

            m_Cmd.Clear();

            // Pass 1: Prepare Inputs
            m_Cmd.SetComputeIntParams(prepareInputsShader, s_RenderSizeId, renderW, renderH);
            m_Cmd.SetComputeFloatParam(prepareInputsShader, s_ReactiveScaleId, settings.reactiveScale);
            m_Cmd.SetComputeFloatParam(prepareInputsShader, s_ReactiveCutoffId, settings.reactiveCutoffThreshold);
            m_Cmd.SetComputeFloatParam(prepareInputsShader, s_ReactiveBinaryValueId, settings.reactiveBinaryValue);
            m_Cmd.SetComputeIntParam(prepareInputsShader, s_UseAutoReactiveId, 0);
            m_Cmd.SetComputeIntParam(prepareInputsShader, s_ReversedZId, SystemInfo.usesReversedZBuffer ? 1 : 0);
            m_Cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_InputColorId, source);
            m_Cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_InputOpaqueColorId, source);
            m_Cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_InputDepthId, m_DepthCopy);
            m_Cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_InputMotionVectorsId, m_MotionCopy);
            m_Cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_DilatedMotionId, m_DilatedMotion);
            m_Cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_DilatedDepthId, m_DilatedDepth);
            m_Cmd.SetComputeTextureParam(prepareInputsShader, m_PrepareKernel, s_ReactiveMaskId, m_ReactiveMask);
            m_Cmd.DispatchCompute(prepareInputsShader, m_PrepareKernel, (renderW + 7) / 8, (renderH + 7) / 8, 1);

            // Pass 2: Temporal Accumulate
            m_Cmd.SetComputeIntParams(temporalAccumulateShader, s_RenderSizeId, renderW, renderH);
            m_Cmd.SetComputeIntParams(temporalAccumulateShader, s_DisplaySizeId, displayW, displayH);
            m_Cmd.SetComputeVectorParam(temporalAccumulateShader, s_JitterOffsetId, jitterOffset);
            m_Cmd.SetComputeFloatParam(temporalAccumulateShader, s_ResetHistoryId, resetHistory ? 1.0f : 0.0f);
            m_Cmd.SetComputeFloatParam(temporalAccumulateShader, s_MaxAccumulationId, settings.maxTemporalAccumulation);
            m_Cmd.SetComputeIntParam(temporalAccumulateShader, s_DebugViewId, (int)settings.debugView);
            m_Cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_InputColorId, source);
            m_Cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_DilatedMotionId, m_DilatedMotion);
            m_Cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_DilatedDepthId, m_DilatedDepth);
            m_Cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_ReactiveMaskId, m_ReactiveMask);
            m_Cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_HistoryColorId, m_HistoryColor);
            m_Cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_HistoryDepthId, m_HistoryDepth);
            m_Cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_OutputColorId, m_UpscaledOutput);
            m_Cmd.SetComputeTextureParam(temporalAccumulateShader, m_AccumulateKernel, s_OutputDepthId, m_UpscaledDepth);
            m_Cmd.DispatchCompute(temporalAccumulateShader, m_AccumulateKernel, (displayW + 7) / 8, (displayH + 7) / 8, 1);

            m_Cmd.CopyTexture(m_UpscaledOutput, m_HistoryColor);
            m_Cmd.CopyTexture(m_UpscaledDepth, m_HistoryDepth);

            RenderTexture finalRT = m_UpscaledOutput;
            if (settings.enableRCAS && m_RcasKernel >= 0 && settings.debugView == FSR3DebugView.None)
            {
                m_Cmd.SetComputeIntParams(rcasShader, s_DisplaySizeId, displayW, displayH);
                m_Cmd.SetComputeFloatParam(rcasShader, s_SharpnessId, FSR3Math.SharpnessToRcasStops(settings.sharpness));
                m_Cmd.SetComputeTextureParam(rcasShader, m_RcasKernel, s_InputColorId, m_UpscaledOutput);
                m_Cmd.SetComputeTextureParam(rcasShader, m_RcasKernel, s_OutputColorId, m_RcasOutput);
                m_Cmd.DispatchCompute(rcasShader, m_RcasKernel, (displayW + 7) / 8, (displayH + 7) / 8, 1);
                finalRT = m_RcasOutput;
            }

            Graphics.ExecuteCommandBuffer(m_Cmd);
            m_HistoryInitialized = true;
            Graphics.Blit(finalRT, finalDest);
        }

        private void EnsureRenderTextures(int renderW, int renderH, int displayW, int displayH)
        {
            if (m_LowResColor != null &&
                m_AllocRenderW == renderW && m_AllocRenderH == renderH &&
                m_AllocDisplayW == displayW && m_AllocDisplayH == displayH)
                return;

            ReleaseRenderTextures();
            m_AllocRenderW = renderW;
            m_AllocRenderH = renderH;
            m_AllocDisplayW = displayW;
            m_AllocDisplayH = displayH;
            m_HistoryInitialized = false;

            GraphicsFormat colorFmt = GraphicsFormat.R16G16B16A16_SFloat;
            m_LowResColor    = CreateRT(renderW, renderH, colorFmt, 24, false, "_FSR3_BiRP_LowResColor");
            m_DepthCopy      = CreateRT(renderW, renderH, GraphicsFormat.R32_SFloat, 0, false, "_FSR3_BiRP_Depth");
            m_MotionCopy     = CreateRT(renderW, renderH, GraphicsFormat.R16G16_SFloat, 0, false, "_FSR3_BiRP_Motion");
            m_DilatedMotion  = CreateRT(renderW, renderH, GraphicsFormat.R16G16_SFloat, 0, true, "_FSR3_BiRP_DilatedMV");
            m_DilatedDepth   = CreateRT(renderW, renderH, GraphicsFormat.R32_SFloat, 0, true, "_FSR3_BiRP_DilatedDepth");
            m_ReactiveMask   = CreateRT(renderW, renderH, GraphicsFormat.R8_UNorm, 0, true, "_FSR3_BiRP_Reactive");
            m_UpscaledOutput = CreateRT(displayW, displayH, colorFmt, 0, true, "_FSR3_BiRP_Upscaled");
            m_UpscaledDepth  = CreateRT(displayW, displayH, GraphicsFormat.R32_SFloat, 0, true, "_FSR3_BiRP_UpscaledDepth");
            m_HistoryColor   = CreateRT(displayW, displayH, colorFmt, 0, true, "_FSR3_BiRP_HistoryColor");
            m_HistoryDepth   = CreateRT(displayW, displayH, GraphicsFormat.R32_SFloat, 0, true, "_FSR3_BiRP_HistoryDepth");
            m_RcasOutput     = CreateRT(displayW, displayH, colorFmt, 0, true, "_FSR3_BiRP_RCAS");
        }

        private static RenderTexture CreateRT(int w, int h, GraphicsFormat fmt, int depthBits, bool uav, string name)
        {
            var rt = new RenderTexture(w, h, depthBits, fmt)
            {
                enableRandomWrite = uav,
                useMipMap = false,
                autoGenerateMips = false,
                antiAliasing = 1,
                name = name
            };
            rt.Create();
            return rt;
        }

        private void ReleaseRenderTextures()
        {
            ReleaseRT(ref m_LowResColor);
            ReleaseRT(ref m_DepthCopy);
            ReleaseRT(ref m_MotionCopy);
            ReleaseRT(ref m_DilatedMotion);
            ReleaseRT(ref m_DilatedDepth);
            ReleaseRT(ref m_ReactiveMask);
            ReleaseRT(ref m_UpscaledOutput);
            ReleaseRT(ref m_UpscaledDepth);
            ReleaseRT(ref m_HistoryColor);
            ReleaseRT(ref m_HistoryDepth);
            ReleaseRT(ref m_RcasOutput);
            m_HistoryInitialized = false;
        }

        private static void ReleaseRT(ref RenderTexture rt)
        {
            if (rt != null)
            {
                rt.Release();
                DestroyImmediate(rt);
                rt = null;
            }
        }
    }
}

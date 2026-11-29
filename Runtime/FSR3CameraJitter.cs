using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Applies official AMD FSR 3 Halton(2,3) subpixel camera projection jitter and
    /// manages URP render scale + history reset for Unity 6 (6000.3.18f1).
    /// Attach to your Main Camera alongside the FSR3RendererFeature on your URP Renderer.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public class FSR3CameraJitter : MonoBehaviour
    {
        [Tooltip("Override quality mode at runtime (synced with FSR3RendererFeature).")]
        public FSR3QualityMode qualityMode = FSR3QualityMode.Quality;

        [Range(1.0f, 3.0f)]
        public float customUpscaleRatio = 1.5f;

        [Tooltip("Only enable if you are NOT using FSR3RendererFeature's Auto Configure Render Scale (prevents renderScale fighting).")]
        public bool syncUrpRenderScale = false;

        private Camera m_Camera;
        private int m_FrameIndex;
        private Vector2 m_CurrentJitterPixels;
        private bool m_PendingHistoryReset = true;
        private Vector3 m_LastCameraPosition;
        private Quaternion m_LastCameraRotation;

        private static readonly int s_MipBiasId = Shader.PropertyToID("_FSR3_MipBias");

        public Vector2 CurrentJitterPixels => m_CurrentJitterPixels;
        public int FrameIndex => m_FrameIndex;

        public bool ConsumeHistoryReset()
        {
            bool reset = m_PendingHistoryReset;
            m_PendingHistoryReset = false;
            return reset;
        }

        /// <summary>
        /// Call this on camera teleports or scene cuts to prevent temporal ghosting.
        /// </summary>
        public void ResetHistory()
        {
            m_PendingHistoryReset = true;
            m_FrameIndex = 0;
        }

        public void SetQualityMode(FSR3QualityMode newMode, float customRatio = 1.5f)
        {
            if (qualityMode != newMode || !Mathf.Approximately(customUpscaleRatio, customRatio))
            {
                qualityMode = newMode;
                customUpscaleRatio = Mathf.Clamp(customRatio, 1.0f, 3.0f);
                ResetHistory();
            }
        }

        private void OnEnable()
        {
            m_Camera = GetComponent<Camera>();
            m_PendingHistoryReset = true;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            if (m_Camera != null)
            {
                m_Camera.ResetProjectionMatrix();
            }
            Shader.SetGlobalFloat(s_MipBiasId, 0.0f);
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (cam != m_Camera || cam.cameraType != CameraType.Game)
                return;

            // Detect large camera teleport (> 15m in one frame) and auto-reset temporal history
            if ((cam.transform.position - m_LastCameraPosition).sqrMagnitude > 225.0f ||
                Quaternion.Angle(cam.transform.rotation, m_LastCameraRotation) > 65.0f)
            {
                m_PendingHistoryReset = true;
            }
            m_LastCameraPosition = cam.transform.position;
            m_LastCameraRotation = cam.transform.rotation;

            float renderScale = FSR3Math.GetUrpRenderScale(qualityMode, customUpscaleRatio);
            if (syncUrpRenderScale && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urpAsset)
            {
                if (!Mathf.Approximately(urpAsset.renderScale, renderScale))
                {
                    urpAsset.renderScale = renderScale;
                }
            }

            int displayW = Mathf.Max(1, cam.pixelWidth);
            int displayH = Mathf.Max(1, cam.pixelHeight);
            int renderW = Mathf.Max(1, Mathf.RoundToInt(displayW * renderScale));
            int renderH = Mathf.Max(1, Mathf.RoundToInt(displayH * renderScale));

            int phaseCount = FSR3Math.GetJitterPhaseCount(renderW, displayW);
            m_CurrentJitterPixels = FSR3Math.GetJitterOffset(m_FrameIndex, phaseCount);
            m_FrameIndex++;

            // Apply subpixel jitter to camera projection matrix
            cam.ResetProjectionMatrix();
            Matrix4x4 proj = cam.projectionMatrix;
            proj.m02 += (2.0f * m_CurrentJitterPixels.x) / renderW;
            proj.m12 += (2.0f * m_CurrentJitterPixels.y) / renderH;
            cam.projectionMatrix = proj;

            // Expose AMD recommended texture mip bias globally for custom shaders
            Shader.SetGlobalFloat(s_MipBiasId, FSR3Math.GetRecommendedMipBias(renderW, displayW));
        }

        private void OnEndCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (cam == m_Camera && cam.cameraType == CameraType.Game)
            {
                cam.ResetProjectionMatrix();
            }
        }
    }
}

using UnityEngine;
using UnityEngine.Rendering;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Applies official AMD FSR 3 Halton(2,3) subpixel camera projection jitter and
    /// automatic teleport/cut history reset across ALL Unity 6 Render Pipelines
    /// (Built-in, URP, and HDRP).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public class FSR3CameraJitter : MonoBehaviour
    {
        [Tooltip("Quality mode used to compute jitter phase count (synced automatically with active FSR3 backend).")]
        public FSR3QualityMode qualityMode = FSR3QualityMode.Quality;

        [Range(1.0f, 3.0f)]
        public float customUpscaleRatio = 1.5f;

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
            // SRP (URP & HDRP) callbacks
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            // Built-in Render Pipeline callbacks
            Camera.onPreCull += OnBuiltInPreCull;
            Camera.onPostRender += OnBuiltInPostRender;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            Camera.onPreCull -= OnBuiltInPreCull;
            Camera.onPostRender -= OnBuiltInPostRender;
            if (m_Camera != null)
            {
                m_Camera.ResetProjectionMatrix();
            }
            Shader.SetGlobalFloat(s_MipBiasId, 0.0f);
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            ApplyJitterForCamera(cam);
        }

        private void OnEndCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            RestoreCamera(cam);
        }

        private void OnBuiltInPreCull(Camera cam)
        {
            // When FSR3BuiltInCamera is attached, it drives ApplyJitterWithExplicitSize()
            // with exact pre-redirect display & render dimensions (avoids double-downscaling).
            if (GraphicsSettings.currentRenderPipeline == null &&
                cam == m_Camera &&
                cam.GetComponent<FSR3BuiltInCamera>() == null)
            {
                ApplyJitterForCamera(cam);
            }
        }

        private void OnBuiltInPostRender(Camera cam)
        {
            if (GraphicsSettings.currentRenderPipeline == null)
                RestoreCamera(cam);
        }

        internal void ApplyJitterForCamera(Camera cam)
        {
            if (cam != m_Camera || cam.cameraType != CameraType.Game)
                return;

            var activeSettings = FSR3.ActiveBackend?.Settings;
            if (activeSettings != null)
            {
                qualityMode = activeSettings.qualityMode;
                customUpscaleRatio = activeSettings.customUpscaleRatio;
            }

            float renderScale = FSR3Math.GetUrpRenderScale(qualityMode, customUpscaleRatio);
            int displayW = Mathf.Max(1, cam.pixelWidth);
            int displayH = Mathf.Max(1, cam.pixelHeight);
            int renderW = Mathf.Max(1, Mathf.RoundToInt(displayW * renderScale));
            int renderH = Mathf.Max(1, Mathf.RoundToInt(displayH * renderScale));

            ApplyJitterWithExplicitSize(cam, renderW, renderH, displayW, displayH);
        }

        internal void ApplyJitterWithExplicitSize(Camera cam, int renderW, int renderH, int displayW, int displayH)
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

            renderW = Mathf.Max(1, renderW);
            renderH = Mathf.Max(1, renderH);
            displayW = Mathf.Max(renderW, displayW);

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

        internal void RestoreCamera(Camera cam)
        {
            if (cam == m_Camera && cam.cameraType == CameraType.Game)
            {
                cam.ResetProjectionMatrix();
            }
        }
    }
}

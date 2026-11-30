using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// URP ScriptableRendererFeature for AMD FidelityFX FSR 3 in Unity 6 (6000.3.18f1).
    /// Add this feature to your Universal Renderer Data asset (e.g. PC_Renderer).
    /// </summary>
    public class FSR3RendererFeature : ScriptableRendererFeature, IFSR3Backend
    {
        /// <summary>Most recently created active FSR3RendererFeature instance.</summary>
        public static FSR3RendererFeature ActiveInstance { get; private set; }

        public FSR3Settings settings = new FSR3Settings();

        [Header("Compute Shaders (Auto-assigned in Editor)")]
        public ComputeShader prepareInputsShader;
        public ComputeShader temporalAccumulateShader;
        public ComputeShader rcasShader;

        private FSR3RenderPass m_RenderPass;

        public FSR3Settings Settings => settings;
        public string PipelineName => "URP (RenderGraph)";
        public Vector2Int LastRenderSize => m_RenderPass != null ? m_RenderPass.LastRenderSize : Vector2Int.zero;
        public Vector2Int LastDisplaySize => m_RenderPass != null ? m_RenderPass.LastDisplaySize : Vector2Int.zero;
        public float LiveFps => m_RenderPass != null ? m_RenderPass.SmoothedFps : 0f;
        public float LiveFrameTimeMs => m_RenderPass != null ? m_RenderPass.SmoothedFrameTimeMs : 0f;

        public override void Create()
        {
            ActiveInstance = this;
            FSR3.RegisterBackend(this);
            m_RenderPass?.Dispose();
            m_RenderPass = new FSR3RenderPass(
                settings,
                prepareInputsShader,
                temporalAccumulateShader,
                rcasShader);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (m_RenderPass == null || !m_RenderPass.IsValid)
                return;

            m_RenderPass.SyncPassInput();

            if (settings.autoConfigureRenderScale &&
                renderingData.cameraData.cameraType == CameraType.Game &&
                GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urpAsset)
            {
                float targetScale = FSR3Math.GetUrpRenderScale(settings.qualityMode, settings.customUpscaleRatio);
                if (!Mathf.Approximately(urpAsset.renderScale, targetScale))
                {
                    urpAsset.renderScale = targetScale;
                }
            }

            renderer.EnqueuePass(m_RenderPass);
        }

        public void ResetTemporalHistory()
        {
            m_RenderPass?.ResetAllHistories();
        }

        protected override void Dispose(bool disposing)
        {
            if (ActiveInstance == this)
                ActiveInstance = null;
            FSR3.UnregisterBackend(this);
            m_RenderPass?.Dispose();
            m_RenderPass = null;
        }
    }
}

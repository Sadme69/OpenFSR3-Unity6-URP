using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AMD.FidelityFX.FSR3
{
    /// <summary>
    /// Automatically adjusts Texture2D.mipMapBias (-log2(upscaleRatio)) for all scene textures
    /// so Unity's standard Built-in, URP/Lit, and HDRP/Lit materials stay razor-sharp at
    /// FSR 3 Quality, Balanced, Performance, and Ultra Performance modes.
    /// Safely restores every texture's original mipMapBias on disable/destroy/quit.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Rendering/AMD FidelityFX FSR 3 — Auto Texture Mip-Bias")]
    public sealed class FSR3MipBiasController : MonoBehaviour
    {
        [Tooltip("Additional negative bias offset on top of AMD's -log2(ratio) formula (0 = exact AMD recommendation, -0.5 = extra crisp).")]
        [Range(-1.0f, 0.5f)]
        public float extraBiasOffset = 0.0f;

        [Tooltip("Maximum negative mip-bias clamp to prevent excessive texture shimmering.")]
        [Range(-3.0f, -0.5f)]
        public float minMipBiasClamp = -2.0f;

        [Tooltip("Seconds between scanning for newly loaded/streamed textures (0 = scan only on Enable and Scene Load).")]
        [Range(0.0f, 15.0f)]
        public float rescanIntervalSeconds = 3.0f;

        [Tooltip("Apply mip-bias in Edit Mode as well (restored automatically on disable).")]
        public bool applyInEditMode = false;

        private struct TrackedTexture
        {
            public Texture2D texture;
            public float originalBias;
        }

        private readonly Dictionary<int, TrackedTexture> m_Tracked = new Dictionary<int, TrackedTexture>(256);
        private readonly List<int> m_DeadIds = new List<int>(32);
        private float m_LastAppliedBias = float.NaN;
        private float m_NextScanTime;

        public float CurrentAppliedBias => float.IsNaN(m_LastAppliedBias) ? 0f : m_LastAppliedBias;
        public int TrackedTextureCount => m_Tracked.Count;

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            Application.quitting += RestoreAllTextures;
            m_LastAppliedBias = float.NaN;
            m_NextScanTime = 0f;

            if (Application.isPlaying || applyInEditMode)
            {
                ScanAndApply(force: true);
            }
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Application.quitting -= RestoreAllTextures;
            RestoreAllTextures();
        }

        private void OnDestroy()
        {
            RestoreAllTextures();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Application.isPlaying || applyInEditMode)
            {
                ScanAndApply(force: true);
            }
        }

        private void Update()
        {
            if (!Application.isPlaying && !applyInEditMode)
                return;

            float targetBias = ComputeTargetMipBias();
            bool biasChanged = float.IsNaN(m_LastAppliedBias) || Mathf.Abs(targetBias - m_LastAppliedBias) > 0.04f;
            bool shouldRescan = rescanIntervalSeconds > 0.01f && Time.unscaledTime >= m_NextScanTime;

            if (shouldRescan)
            {
                ScanAndApply(force: biasChanged);
            }
            else if (biasChanged)
            {
                ApplyBiasToTracked(targetBias);
            }
        }

        /// <summary>
        /// Immediately scans loaded Texture2D assets and applies the current FSR 3 mip-bias.
        /// Call after loading Addressables/AssetBundles if rescanIntervalSeconds is 0.
        /// </summary>
        public void ForceRefresh()
        {
            ScanAndApply(force: true);
        }

        private float ComputeTargetMipBias()
        {
            float ratio = 1.0f;
            var backend = FSR3.ActiveBackend;
            if (backend?.Settings != null)
            {
                ratio = FSR3Math.GetUpscaleRatio(backend.Settings.qualityMode, backend.Settings.customUpscaleRatio);
            }

            if (ratio <= 1.001f)
                return 0.0f;

            // Standard mip-bias shift for upscaling: -log2(displayWidth / renderWidth) + optional offset
            float bias = -Mathf.Log(ratio, 2.0f) + extraBiasOffset;
            return Mathf.Clamp(bias, minMipBiasClamp, 0.0f);
        }

        private void ScanAndApply(bool force)
        {
            if (rescanIntervalSeconds > 0.01f)
                m_NextScanTime = Time.unscaledTime + rescanIntervalSeconds;

            float targetBias = ComputeTargetMipBias();

            Texture2D[] allTextures = Resources.FindObjectsOfTypeAll<Texture2D>();
            for (int i = 0; i < allTextures.Length; i++)
            {
                Texture2D tex = allTextures[i];
                if (tex == null || tex.mipmapCount <= 1)
                    continue;

                // Skip internal engine/editor/font textures, point-filtered pixel art/LUTs, and small icons
                if ((tex.hideFlags & HideFlags.HideAndDontSave) != 0)
                    continue;
                if (tex.filterMode == FilterMode.Point || tex.width < 64 || tex.height < 64)
                    continue;

                int id = tex.GetInstanceID();
                if (!m_Tracked.ContainsKey(id))
                {
                    m_Tracked[id] = new TrackedTexture
                    {
                        texture = tex,
                        originalBias = tex.mipMapBias
                    };
                    tex.mipMapBias = Mathf.Clamp(tex.mipMapBias + targetBias, minMipBiasClamp, 0.0f);
                }
            }

            if (force || float.IsNaN(m_LastAppliedBias) || Mathf.Abs(targetBias - m_LastAppliedBias) > 0.01f)
            {
                ApplyBiasToTracked(targetBias);
            }
        }

        private void ApplyBiasToTracked(float targetBias)
        {
            m_DeadIds.Clear();
            foreach (var kv in m_Tracked)
            {
                if (kv.Value.texture == null)
                {
                    m_DeadIds.Add(kv.Key);
                    continue;
                }
                kv.Value.texture.mipMapBias = Mathf.Clamp(kv.Value.originalBias + targetBias, minMipBiasClamp, 0.0f);
            }

            for (int i = 0; i < m_DeadIds.Count; i++)
                m_Tracked.Remove(m_DeadIds[i]);

            m_LastAppliedBias = targetBias;
        }

        public void RestoreAllTextures()
        {
            foreach (var kv in m_Tracked)
            {
                if (kv.Value.texture != null)
                {
                    kv.Value.texture.mipMapBias = kv.Value.originalBias;
                }
            }
            m_Tracked.Clear();
            m_DeadIds.Clear();
            m_LastAppliedBias = float.NaN;
        }
    }
}

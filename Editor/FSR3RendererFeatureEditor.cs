using UnityEditor;
using UnityEngine;

namespace AMD.FidelityFX.FSR3.Editor
{
    [CustomEditor(typeof(FSR3RendererFeature))]
    public class FSR3RendererFeatureEditor : UnityEditor.Editor
    {
        private const string PackageShaderRoot = "Packages/com.openfsr3.unity6.urp/Shaders/";
        private double m_LastRepaintTime;

        private void OnEnable()
        {
            AutoAssignShaders((FSR3RendererFeature)target);
        }

        public override void OnInspectorGUI()
        {
            var feature = (FSR3RendererFeature)target;

            EditorGUILayout.HelpBox(
                "AMD FidelityFX FSR 3.1.3 (Official Signed amd_fidelityfx_dx12.dll + Frame Generation) — Unity 6000.3.18f1 URP RenderGraph",
                MessageType.Info);

            // Live Native AMD SDK + Frame Generation Status
            bool nativeReady = FfxFsr3Native.TryIsNativeReady(out FfxUnityNativeStatus nativeStatus);
            string backendText = nativeStatus switch
            {
                FfxUnityNativeStatus.ReadyUpscaleAndFG => "OFFICIAL AMD DX12 SDK — FSR 3.1.3 Upscaling + Frame Generation ACTIVE",
                FfxUnityNativeStatus.ReadyUpscaleOnly  => "OFFICIAL AMD DX12 SDK — FSR 3.1.3 Upscaling ACTIVE (FG activates in DX12 Standalone Build)",
                FfxUnityNativeStatus.NotD3D12          => "Non-DX12 Graphics API — Using Cross-API Compute Fallback (Switch to Direct3D12 for official AMD DLL + FG)",
                _                                      => $"Native DLL Status: {nativeStatus} (Using Compute Fallback)"
            };
            EditorGUILayout.HelpBox(backendText, nativeReady ? MessageType.None : MessageType.Warning);

            DrawDefaultInspector();

            EditorGUILayout.Space(8);

            // Live Resolution & Mip-Bias Preview (for 1920x1080 reference)
            float ratio = FSR3Math.GetUpscaleRatio(feature.settings.qualityMode, feature.settings.customUpscaleRatio);
            Vector2Int res1080 = FSR3Math.GetRenderResolution(1920, 1080, feature.settings.qualityMode, feature.settings.customUpscaleRatio);
            int phases = FSR3Math.GetJitterPhaseCount(res1080.x, 1920);
            float mipBias = FSR3Math.GetRecommendedMipBias(res1080.x, 1920);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("FSR 3 Live Telemetry", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Upscale Ratio", $"{ratio:F2}x ({100f / ratio:F0}% render scale)");
                if (feature.LastRenderSize.x > 0)
                {
                    float pixelSavings = (1.0f - ((float)(feature.LastRenderSize.x * feature.LastRenderSize.y) / Mathf.Max(1, feature.LastDisplaySize.x * feature.LastDisplaySize.y))) * 100f;
                    EditorGUILayout.LabelField("Actual Live Resolution", $"{feature.LastRenderSize.x} x {feature.LastRenderSize.y} -> {feature.LastDisplaySize.x} x {feature.LastDisplaySize.y} ({pixelSavings:F0}% fewer pixels)");
                    EditorGUILayout.LabelField("Live Frame Rate", $"{feature.LiveFps:F1} FPS ({feature.LiveFrameTimeMs:F2} ms)");
                }
                else
                {
                    EditorGUILayout.LabelField("1080p Reference", $"{res1080.x} x {res1080.y} -> 1920 x 1080");
                }
                EditorGUILayout.LabelField("Halton Jitter Phases", $"{phases} frames");
                EditorGUILayout.LabelField("Recommended Mip Bias", $"{mipBias:F2}");
                if (nativeReady)
                {
                    EditorGUILayout.LabelField("AMD GPU Dispatches", $"{FfxFsr3Native.FfxUnity_GetDispatchCount()} (Last Err: {FfxFsr3Native.FfxUnity_GetLastError()})");
                }
            }

            // Throttle Inspector repaint to 2 Hz in Play Mode so Editor UI never steals FPS
            if (Application.isPlaying && (EditorApplication.timeSinceStartup - m_LastRepaintTime) > 0.5)
            {
                m_LastRepaintTime = EditorApplication.timeSinceStartup;
                Repaint();
            }

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Auto-Assign Shaders"))
                {
                    AutoAssignShaders(feature);
                }
                if (GUILayout.Button("Reset Temporal History"))
                {
                    feature.ResetTemporalHistory();
                }
            }
        }

        private static void AutoAssignShaders(FSR3RendererFeature feature)
        {
            if (feature == null) return;
            bool changed = false;

            if (feature.prepareInputsShader == null)
            {
                feature.prepareInputsShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(PackageShaderRoot + "FSR3_PrepareInputs.compute");
                changed |= feature.prepareInputsShader != null;
            }
            if (feature.temporalAccumulateShader == null)
            {
                feature.temporalAccumulateShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(PackageShaderRoot + "FSR3_TemporalAccumulate.compute");
                changed |= feature.temporalAccumulateShader != null;
            }
            if (feature.rcasShader == null)
            {
                feature.rcasShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(PackageShaderRoot + "FSR3_RCAS.compute");
                changed |= feature.rcasShader != null;
            }

            if (changed)
            {
                EditorUtility.SetDirty(feature);
            }
        }
    }
}

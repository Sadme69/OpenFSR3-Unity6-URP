using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AMD.FidelityFX.FSR3.Editor
{
    public static class FSR3SetupMenu
    {
        [MenuItem("Tools/AMD FidelityFX FSR 3/Setup Main Camera (Auto-Detect Pipeline)")]
        public static void SetupMainCamera()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                EditorUtility.DisplayDialog(
                    "AMD FidelityFX FSR 3",
                    "No Camera tagged 'MainCamera' was found in the active scene. Select your Camera and add FSR3CameraJitter (URP/HDRP) or FSR3BuiltInCamera (Built-in) manually.",
                    "OK");
                return;
            }

            if (cam.GetComponent<FSR3CameraJitter>() == null)
            {
                Undo.AddComponent<FSR3CameraJitter>(cam.gameObject);
            }

            var rp = GraphicsSettings.currentRenderPipeline;
            if (rp == null)
            {
                // Built-in Render Pipeline: attach FSR3BuiltInCamera and auto-assign compute shaders
                var builtIn = cam.GetComponent<FSR3BuiltInCamera>();
                if (builtIn == null)
                    builtIn = Undo.AddComponent<FSR3BuiltInCamera>(cam.gameObject);

                AutoAssignShader(ref builtIn.prepareInputsShader, "FSR3_PrepareInputs");
                AutoAssignShader(ref builtIn.temporalAccumulateShader, "FSR3_TemporalAccumulate");
                AutoAssignShader(ref builtIn.rcasShader, "FSR3_RCAS");
                EditorUtility.SetDirty(builtIn);

                Debug.Log("[AMD FSR 3] Configured Built-in Render Pipeline on Main Camera (FSR3BuiltInCamera + FSR3CameraJitter + Compute Shaders).");
            }
            else if (rp.GetType().Name.Contains("HDRenderPipeline"))
            {
                Debug.Log("[AMD FSR 3] Configured FSR3CameraJitter for HDRP. Next: add a Global CustomPassVolume (Injection Point: BeforePostProcess) with 'FSR3HDRPCustomPass'.");
            }
            else
            {
                Debug.Log("[AMD FSR 3] Configured FSR3CameraJitter for URP. Next: add 'FSR3RendererFeature' to your URP Renderer Asset.");
            }

            EditorUtility.SetDirty(cam.gameObject);
            Selection.activeGameObject = cam.gameObject;
        }

        private static void AutoAssignShader(ref ComputeShader field, string shaderName)
        {
            if (field != null) return;
            string[] guids = AssetDatabase.FindAssets($"{shaderName} t:ComputeShader");
            if (guids.Length > 0)
            {
                field = AssetDatabase.LoadAssetAtPath<ComputeShader>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }
        }
    }
}

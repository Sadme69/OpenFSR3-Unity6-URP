using UnityEditor;
using UnityEngine;

namespace AMD.FidelityFX.FSR3.Editor
{
    public static class FSR3SetupMenu
    {
        [MenuItem("Tools/AMD FidelityFX FSR 3/Setup Main Camera (Add Jitter Component)")]
        public static void SetupMainCamera()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                EditorUtility.DisplayDialog(
                    "AMD FidelityFX FSR 3",
                    "No Camera tagged 'MainCamera' was found in the active scene. Select a Camera and add the 'FSR3CameraJitter' component manually.",
                    "OK");
                return;
            }

            if (cam.GetComponent<FSR3CameraJitter>() == null)
            {
                Undo.AddComponent<FSR3CameraJitter>(cam.gameObject);
                EditorUtility.SetDirty(cam.gameObject);
            }

            Selection.activeGameObject = cam.gameObject;
            Debug.Log("[AMD FSR 3] FSR3CameraJitter configured on Main Camera. Make sure 'FSR3RendererFeature' is added to your URP Renderer Asset.");
        }
    }
}

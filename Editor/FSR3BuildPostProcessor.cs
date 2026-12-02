using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AMD.FidelityFX.FSR3.Editor
{
    /// <summary>
    /// Automatically deploys the boot-time dxgi.dll SwapChain interposer and
    /// amd_fidelityfx_dx12.dll next to the built Windows x64 .exe when Frame Generation
    /// is enabled in any Built-in, URP, or HDRP asset/scene in the project.
    /// Toggle via Tools -> AMD FidelityFX FSR 3 -> Auto-Deploy FrameGen Proxy on Build.
    /// </summary>
    public class FSR3BuildPostProcessor : IPostprocessBuildWithReport
    {
        private const string PrefKey = "OpenFSR3_AutoDeployFgProxy";
        private const string MenuPath = "Tools/AMD FidelityFX FSR 3/Auto-Deploy FrameGen Proxy on Build";

        public int callbackOrder => 100;

        public static bool AutoDeployEnabled
        {
            get => EditorPrefs.GetBool(PrefKey, true);
            set => EditorPrefs.SetBool(PrefKey, value);
        }

        [MenuItem(MenuPath)]
        private static void ToggleAutoDeploy()
        {
            AutoDeployEnabled = !AutoDeployEnabled;
            Debug.Log($"[FSR3] Auto-Deploy FrameGen DXGI Proxy on Windows x64 Build: {(AutoDeployEnabled ? "ENABLED" : "DISABLED")}");
        }

        [MenuItem(MenuPath, true)]
        private static bool ToggleAutoDeployValidate()
        {
            Menu.SetChecked(MenuPath, AutoDeployEnabled);
            return true;
        }

        private static bool IsFrameGenerationEnabledInProject()
        {
            // 1. Check URP ScriptableRendererData assets via IFSR3Backend (no hard URP assembly dependency)
            string[] assetGuids = AssetDatabase.FindAssets("t:ScriptableObject");
            foreach (string guid in assetGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !path.EndsWith(".asset"))
                    continue;

                UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(path);
                foreach (UnityEngine.Object obj in subAssets)
                {
                    if (obj is IFSR3Backend backend &&
                        backend.Settings != null &&
                        backend.Settings.enableFrameGeneration)
                    {
                        return true;
                    }
                }
            }

            // 2. Check Built-in FSR3BuiltInCamera components in loaded scenes or prefabs
            foreach (var cam in Resources.FindObjectsOfTypeAll<FSR3BuiltInCamera>())
            {
                if (cam != null && cam.enabled && cam.settings != null && cam.settings.enableFrameGeneration)
                    return true;
            }

            // 3. Stream scene YAML line-by-line (avoids OOM on large 500MB+ .unity scene files)
            foreach (var scene in EditorBuildSettings.scenes)
            {
                if (!scene.enabled || string.IsNullOrEmpty(scene.path) || !File.Exists(scene.path))
                    continue;
                try
                {
                    foreach (string line in File.ReadLines(scene.path))
                    {
                        if (line.Contains("enableFrameGeneration: 1"))
                            return true;
                    }
                }
                catch { }
            }

            return false;
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (!AutoDeployEnabled)
                return;

            if (report.summary.platform != BuildTarget.StandaloneWindows64)
                return;

            // Anti-Cheat safety: never deploy boot-time dxgi.dll unless Frame Generation is enabled
            if (!IsFrameGenerationEnabledInProject())
            {
                Debug.Log("[FSR3] Frame Generation is disabled in all project pipelines/scenes — skipping dxgi.dll proxy deployment (100% anti-cheat safe Upscaling-only build).");
                return;
            }

            string exeDir = Path.GetDirectoryName(report.summary.outputPath);
            if (string.IsNullOrEmpty(exeDir) || !Directory.Exists(exeDir))
                return;

            string[] guids = AssetDatabase.FindAssets("FSR3BuildPostProcessor t:MonoScript");
            if (guids.Length == 0)
                return;

            string scriptFullPath = Path.GetFullPath(AssetDatabase.GUIDToAssetPath(guids[0]));
            string packageRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(scriptFullPath), ".."));

            string srcDxgi = Path.Combine(packageRoot, "Native~", "bin", "dxgi.dll");
            string pluginsDir = Path.Combine(packageRoot, "Plugins", "x86_64");

            if (File.Exists(srcDxgi))
            {
                File.Copy(srcDxgi, Path.Combine(exeDir, "dxgi.dll"), true);
                Debug.Log($"[FSR3] Deployed boot-time Frame Generation proxy: {Path.Combine(exeDir, "dxgi.dll")} (Note: for multiplayer titles using EAC/BattlEye, disable Frame Generation or allowlist/sign dxgi.dll with your anti-cheat vendor.)");
            }
            else
            {
                Debug.LogWarning($"[FSR3] dxgi.dll not found at {srcDxgi}; Frame Generation will not activate in this build.");
            }

            // Deploy AMD FSR SDK v2.4.0 ("Redstone") modular DX12 DLLs if installed (check Assets/Plugins/x86_64 first, then package Plugins/x86_64)
            string assetsPluginsDir = Path.Combine(Application.dataPath, "Plugins", "x86_64");
            string[] sdk2Dlls =
            {
                "amd_fidelityfx_loader_dx12.dll",
                "amd_fidelityfx_upscaler_dx12.dll",
                "amd_fidelityfx_framegeneration_dx12.dll"
            };
            bool deployedSdk2 = false;
            string sdk2Dir = File.Exists(Path.Combine(assetsPluginsDir, sdk2Dlls[0]))
                ? assetsPluginsDir
                : (File.Exists(Path.Combine(pluginsDir, sdk2Dlls[0])) ? pluginsDir : null);

            if (sdk2Dir != null)
            {
                foreach (string dll in sdk2Dlls)
                {
                    string src = Path.Combine(sdk2Dir, dll);
                    if (File.Exists(src))
                        File.Copy(src, Path.Combine(exeDir, dll), true);
                }
                deployedSdk2 = true;
                Debug.Log("[FSR3] Deployed AMD FSR SDK v2.4.0 ('Redstone') DX12 binaries alongside .exe.");
            }

            string srcAmdV1 = Path.Combine(pluginsDir, "amd_fidelityfx_dx12.dll");
            if (!deployedSdk2 && File.Exists(srcAmdV1))
            {
                File.Copy(srcAmdV1, Path.Combine(exeDir, "amd_fidelityfx_dx12.dll"), true);
            }
        }
    }
}

using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AMD.FidelityFX.FSR3.Editor
{
    /// <summary>
    /// Automatically deploys the boot-time dxgi.dll SwapChain interposer and
    /// amd_fidelityfx_dx12.dll next to the built Windows x64 .exe so AMD FSR 3.1.3
    /// Frame Generation works out of the box in Standalone DX12 builds.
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

        public void OnPostprocessBuild(BuildReport report)
        {
            if (!AutoDeployEnabled)
                return;

            if (report.summary.platform != BuildTarget.StandaloneWindows64)
                return;

            string exeDir = Path.GetDirectoryName(report.summary.outputPath);
            if (string.IsNullOrEmpty(exeDir) || !Directory.Exists(exeDir))
                return;

            // Resolve package root dynamically from this script's asset path
            string[] guids = AssetDatabase.FindAssets("FSR3BuildPostProcessor t:MonoScript");
            if (guids.Length == 0)
                return;

            string scriptFullPath = Path.GetFullPath(AssetDatabase.GUIDToAssetPath(guids[0]));
            string packageRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(scriptFullPath), ".."));

            string srcDxgi = Path.Combine(packageRoot, "Native~", "bin", "dxgi.dll");
            string srcAmd  = Path.Combine(packageRoot, "Plugins", "x86_64", "amd_fidelityfx_dx12.dll");

            if (File.Exists(srcDxgi))
            {
                File.Copy(srcDxgi, Path.Combine(exeDir, "dxgi.dll"), true);
                Debug.Log($"[FSR3] Deployed boot-time Frame Generation proxy: {Path.Combine(exeDir, "dxgi.dll")}");
            }
            else
            {
                Debug.LogWarning($"[FSR3] dxgi.dll not found at {srcDxgi}; Frame Generation will not activate in this build.");
            }

            if (File.Exists(srcAmd))
            {
                File.Copy(srcAmd, Path.Combine(exeDir, "amd_fidelityfx_dx12.dll"), true);
            }
        }
    }
}

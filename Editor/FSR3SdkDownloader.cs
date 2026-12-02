using System;
using System.IO;
using System.Net.Http;
using UnityEditor;
using UnityEngine;

namespace AMD.FidelityFX.FSR3.Editor
{
    /// <summary>
    /// One-click Unity Editor installer for AMD's official MIT-licensed digitally signed
    /// FSR SDK v2.4.0 ("Redstone") binaries (ML FSR 4.1.1 / FG 4.0.2 + Analytical 3.1.5 / 3.1.6).
    /// Installs into Assets/Plugins/x86_64/ so it works even when OpenFSR3 is installed via
    /// read-only UPM Git URL or OpenUPM PackageCache.
    /// </summary>
    public static class FSR3SdkDownloader
    {
        private const string BaseUrl = "https://raw.githubusercontent.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/v2.4.0/Kits/FidelityFX/signedbin/";

        private static readonly string[] Dx12Files =
        {
            "amd_fidelityfx_loader_dx12.dll",
            "amd_fidelityfx_upscaler_dx12.dll",
            "amd_fidelityfx_framegeneration_dx12.dll"
        };

        private static readonly string[] VulkanFiles =
        {
            "amd_fidelityfx_loader_vk.dll",
            "amd_fidelityfx_upscaler_vk.dll",
            "amd_fidelityfx_framegeneration_vk.dll"
        };

        [MenuItem("Tools/AMD FidelityFX FSR 3/Install AMD FSR SDK v2.4.0 (DX12 — ~87 MB)")]
        public static void InstallSdk24Dx12()
        {
            DownloadFiles(Dx12Files, "AMD FSR SDK v2.4.0 ('Redstone' DX12: FSR 4.1.1 ML / 3.1.5 + FG 4.0.2 ML / 3.1.6)");
        }

        [MenuItem("Tools/AMD FidelityFX FSR 3/Install AMD FSR SDK v2.4.0 (DX12 + Vulkan — ~160 MB)")]
        public static void InstallSdk24All()
        {
            var all = new string[Dx12Files.Length + VulkanFiles.Length];
            Dx12Files.CopyTo(all, 0);
            VulkanFiles.CopyTo(all, Dx12Files.Length);
            DownloadFiles(all, "AMD FSR SDK v2.4.0 ('Redstone' DX12 + Vulkan)");
        }

        private static void DownloadFiles(string[] files, string label)
        {
            if (!EditorUtility.DisplayDialog(
                "Install AMD FSR SDK v2.4.0 ('Redstone')",
                $"This will download AMD's official MIT-licensed, digitally signed {label} DLLs from GitHub (GPUOpen-LibrariesAndSDKs/FidelityFX-SDK v2.4.0) into Assets/Plugins/x86_64/.\n\nProceed?",
                "Download & Install", "Cancel"))
            {
                return;
            }

            string targetDir = Path.Combine(Application.dataPath, "Plugins", "x86_64");
            Directory.CreateDirectory(targetDir);

            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
                {
                    for (int i = 0; i < files.Length; i++)
                    {
                        string file = files[i];
                        string url = BaseUrl + file;
                        string dest = Path.Combine(targetDir, file);
                        float progress = (float)i / files.Length;

                        if (EditorUtility.DisplayCancelableProgressBar(
                            "Downloading AMD FSR SDK v2.4.0",
                            $"Downloading {file} ({i + 1}/{files.Length})...",
                            progress))
                        {
                            Debug.LogWarning("[FSR3] AMD FSR SDK v2.4.0 download cancelled by user.");
                            break;
                        }

                        byte[] data = http.GetByteArrayAsync(url).GetAwaiter().GetResult();
                        File.WriteAllBytes(dest, data);
                    }
                }

                EditorUtility.ClearProgressBar();
                AssetDatabase.Refresh();

                // Configure Win64-only PluginImporter settings on every downloaded DLL
                foreach (string file in files)
                {
                    string assetPath = $"Assets/Plugins/x86_64/{file}";
                    var importer = AssetImporter.GetAtPath(assetPath) as PluginImporter;
                    if (importer != null)
                    {
                        importer.SetCompatibleWithAnyPlatform(false);
                        importer.SetCompatibleWithEditor(true);
                        importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, true);
                        importer.SetEditorData("OS", "Windows");
                        importer.SetEditorData("CPU", "x86_64");
                        importer.SaveAndReimport();
                    }
                }

                Debug.Log($"[FSR3] Installed {label} into Assets/Plugins/x86_64/. Restart Unity Editor to activate AMD FSR SDK v2.4.0!");
                EditorUtility.DisplayDialog(
                    "AMD FSR SDK v2.4.0 Installed",
                    "AMD FSR SDK v2.4.0 ('Redstone') binaries were installed into Assets/Plugins/x86_64/.\n\nRestart Unity Editor so the native plugin loads the new v2.4.0 loader automatically.",
                    "OK");
            }
            catch (Exception ex)
            {
                EditorUtility.ClearProgressBar();
                Debug.LogError($"[FSR3] Failed to download AMD FSR SDK v2.4.0 binaries: {ex.Message}");
                EditorUtility.DisplayDialog("Download Failed", ex.Message, "OK");
            }
        }
    }
}

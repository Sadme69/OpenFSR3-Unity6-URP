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
    /// Streams downloads to .tmp files, verifies HTTP status, exact official byte length, and
    /// Windows PE ('MZ') header before atomic move into Assets/Plugins/x86_64/.
    /// </summary>
    public static class FSR3SdkDownloader
    {
        private const string BaseUrl = "https://raw.githubusercontent.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/v2.4.0/Kits/FidelityFX/signedbin/";

        private readonly struct BinarySpec
        {
            public readonly string FileName;
            public readonly long ExpectedBytes;
            public BinarySpec(string name, long bytes) { FileName = name; ExpectedBytes = bytes; }
        }

        // Exact official file sizes from GPUOpen-LibrariesAndSDKs/FidelityFX-SDK tag v2.4.0
        private static readonly BinarySpec[] Dx12Files =
        {
            new BinarySpec("amd_fidelityfx_loader_dx12.dll",          39184),
            new BinarySpec("amd_fidelityfx_upscaler_dx12.dll",        57664272),
            new BinarySpec("amd_fidelityfx_framegeneration_dx12.dll", 29679376)
        };

        private static readonly BinarySpec[] VulkanFiles =
        {
            new BinarySpec("amd_fidelityfx_loader_vk.dll",            39184),
            new BinarySpec("amd_fidelityfx_upscaler_vk.dll",          36135696),
            new BinarySpec("amd_fidelityfx_framegeneration_vk.dll",   36806928)
        };

        [MenuItem("Tools/AMD FidelityFX FSR 3/Install AMD FSR SDK v2.4.0 (DX12 — ~87 MB)")]
        public static void InstallSdk24Dx12()
        {
            DownloadFiles(Dx12Files, "AMD FSR SDK v2.4.0 ('Redstone' DX12: FSR 4.1.1 ML / 3.1.5 + FG 4.0.2 ML / 3.1.6)");
        }

        [MenuItem("Tools/AMD FidelityFX FSR 3/Install AMD FSR SDK v2.4.0 (DX12 + Vulkan — ~160 MB)")]
        public static void InstallSdk24All()
        {
            var all = new BinarySpec[Dx12Files.Length + VulkanFiles.Length];
            Dx12Files.CopyTo(all, 0);
            VulkanFiles.CopyTo(all, Dx12Files.Length);
            DownloadFiles(all, "AMD FSR SDK v2.4.0 ('Redstone' DX12 + Vulkan)");
        }

        private static void DownloadFiles(BinarySpec[] files, string label)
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

            bool cancelled = false;
            int completed = 0;

            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
                {
                    for (int i = 0; i < files.Length; i++)
                    {
                        BinarySpec spec = files[i];
                        string url = BaseUrl + spec.FileName;
                        string dest = Path.Combine(targetDir, spec.FileName);
                        string tmp = dest + ".tmp";
                        float progress = (float)i / files.Length;

                        if (EditorUtility.DisplayCancelableProgressBar(
                            "Downloading AMD FSR SDK v2.4.0",
                            $"Downloading {spec.FileName} ({i + 1}/{files.Length})...",
                            progress))
                        {
                            cancelled = true;
                            Debug.LogWarning("[FSR3] AMD FSR SDK v2.4.0 download cancelled by user.");
                            break;
                        }

                        if (File.Exists(tmp))
                            File.Delete(tmp);

                        using (HttpResponseMessage resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                        {
                            resp.EnsureSuccessStatusCode();
                            using (Stream netStream = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
                            {
                                netStream.CopyTo(fs);
                            }
                        }

                        // Verify exact official file size and Windows PE ('MZ') header before atomic replace
                        var fi = new FileInfo(tmp);
                        if (fi.Length != spec.ExpectedBytes)
                        {
                            File.Delete(tmp);
                            throw new IOException($"Integrity check failed for {spec.FileName}: expected {spec.ExpectedBytes} bytes, got {fi.Length} bytes.");
                        }

                        byte[] header = new byte[2];
                        using (var checkFs = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            if (checkFs.Read(header, 0, 2) != 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
                            {
                                File.Delete(tmp);
                                throw new IOException($"Integrity check failed for {spec.FileName}: invalid PE header.");
                            }
                        }

                        if (File.Exists(dest))
                            File.Delete(dest);
                        File.Move(tmp, dest);
                        completed++;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[FSR3] Failed to download AMD FSR SDK v2.4.0 binaries: {ex.Message}");
                EditorUtility.DisplayDialog("Download Failed", ex.Message, "OK");
                return;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            if (completed == 0)
                return;

            AssetDatabase.Refresh();

            // Configure Win64-only PluginImporter settings on every downloaded DLL
            for (int i = 0; i < completed; i++)
            {
                string assetPath = $"Assets/Plugins/x86_64/{files[i].FileName}";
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

            if (!cancelled)
            {
                Debug.Log($"[FSR3] Verified & installed {label} into Assets/Plugins/x86_64/. Restart Unity Editor to activate AMD FSR SDK v2.4.0!");
                EditorUtility.DisplayDialog(
                    "AMD FSR SDK v2.4.0 Installed",
                    "AMD FSR SDK v2.4.0 ('Redstone') binaries were verified and installed into Assets/Plugins/x86_64/.\n\nRestart Unity Editor so the native plugin loads the new v2.4.0 loader automatically.",
                    "OK");
            }
        }
    }
}

using UnityEngine;
using AMD.FidelityFX.FSR3;

namespace AMD.FidelityFX.FSR3.Samples
{
    /// <summary>
    /// Plug-and-play In-Game FSR 3.1.3 Graphics Settings Menu & Live Benchmark HUD.
    /// Zero external UI/TMP/InputSystem dependencies — drop onto any GameObject in
    /// Built-in, URP, or HDRP projects and press F10 (configurable) to toggle.
    /// </summary>
    [AddComponentMenu("Rendering/AMD FidelityFX FSR 3 — In-Game Settings HUD (Sample)")]
    public sealed class FSR3SettingsMenuHUD : MonoBehaviour
    {
        [Tooltip("Key to toggle the FSR 3 settings panel open/closed.")]
        public KeyCode toggleKey = KeyCode.F10;

        [Tooltip("Show the compact FPS / Resolution benchmark bar even when the menu is collapsed.")]
        public bool showCompactBenchmarkBar = true;

        [Tooltip("Start with the full settings panel expanded.")]
        public bool startExpanded = true;

        private bool m_Expanded;
        private Rect m_WindowRect = new Rect(16f, 16f, 340f, 360f);
        private float m_Sharpness = 0.8f;
        private bool m_RcasEnabled = true;
        private bool m_FrameGenEnabled = false;
        private bool m_AutoReactiveEnabled = false;
        private float m_ReactiveScale = 0.5f;

        private static readonly FSR3QualityMode[] s_Modes =
        {
            FSR3QualityMode.NativeAA,
            FSR3QualityMode.Quality,
            FSR3QualityMode.Balanced,
            FSR3QualityMode.Performance,
            FSR3QualityMode.UltraPerformance
        };

        private static readonly string[] s_ModeLabels =
        {
            "NativeAA",
            "Quality",
            "Balanced",
            "Perf",
            "UltraPerf"
        };

        private void Start()
        {
            m_Expanded = startExpanded;
            SyncFromBackend();
        }

        private void Update()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            if (toggleKey != KeyCode.None && Input.GetKeyDown(toggleKey))
            {
                m_Expanded = !m_Expanded;
                if (m_Expanded)
                    SyncFromBackend();
            }
#endif
        }

        private void SyncFromBackend()
        {
            var settings = FSR3.ActiveBackend?.Settings;
            if (settings == null) return;
            m_Sharpness = settings.sharpness;
            m_RcasEnabled = settings.enableRCAS;
            m_FrameGenEnabled = settings.enableFrameGeneration;
            m_AutoReactiveEnabled = settings.enableAutoReactiveMask;
            m_ReactiveScale = settings.reactiveScale;
        }

        private void OnGUI()
        {
            if (!m_Expanded)
            {
                if (showCompactBenchmarkBar)
                    DrawCompactBar();
                return;
            }

            m_WindowRect = GUILayout.Window(943107, m_WindowRect, DrawSettingsWindow, $"OpenFSR3 Settings ({toggleKey})");
        }

        private void DrawCompactBar()
        {
            Vector2Int r = FSR3.LastRenderSize;
            Vector2Int d = FSR3.LastDisplaySize;
            string backend = FSR3.IsNativeDX12Active ? "AMD DX12" : (FSR3.IsNativeVulkanActive ? "AMD Vulkan" : "Compute");
            string fg = FSR3.IsFrameGenActive ? " + FG" : "";
            string text = $"FSR3 [{backend}{fg}]  {FSR3.LiveFps:F0} FPS ({FSR3.LiveFrameTimeMs:F1}ms)  {r.x}x{r.y} -> {d.x}x{d.y}";

            if (GUI.Button(new Rect(16f, 16f, 440f, 28f), text))
            {
                m_Expanded = true;
                SyncFromBackend();
            }
        }

        private void DrawSettingsWindow(int id)
        {
            if (!FSR3.IsAvailable)
            {
                GUILayout.Label("No active OpenFSR3 backend found.");
                GUILayout.Label("Use Tools -> AMD FidelityFX FSR 3 -> Setup Main Camera.");
                GUI.DragWindow();
                return;
            }

            Vector2Int r = FSR3.LastRenderSize;
            Vector2Int d = FSR3.LastDisplaySize;
            float savedPct = (d.x > 0 && d.y > 0)
                ? (1.0f - (float)(r.x * r.y) / (d.x * d.y)) * 100.0f
                : 0f;

            string backendLabel = FSR3.IsNativeDX12Active
                ? $"Official AMD DX12 (FSR {FSR3.ActiveUpscalerVersion})"
                : (FSR3.IsNativeVulkanActive ? $"Official AMD Vulkan (FSR {FSR3.ActiveUpscalerVersion})" : "Cross-API Compute Fallback");
            string fgLabel = FSR3.IsFrameGenActive ? $"ACTIVE ({FSR3.ActiveFrameGenVersion})" : "Inactive";
            GUILayout.BeginVertical("box");
            GUILayout.Label($"Pipeline: {FSR3.ActivePipelineName}");
            GUILayout.Label($"Backend:  {backendLabel}");
            GUILayout.Label($"Perf:     {FSR3.LiveFps:F1} FPS ({FSR3.LiveFrameTimeMs:F2} ms)");
            GUILayout.Label($"Scale:    {r.x}x{r.y} -> {d.x}x{d.y} ({savedPct:F0}% pixels saved)");
            GUILayout.Label($"FrameGen: {fgLabel}");
            GUILayout.EndVertical();

            GUILayout.Space(6f);
            GUILayout.Label("Quality Mode:");
            FSR3QualityMode currentMode = FSR3.GetQualityMode();
            int currentIdx = System.Array.IndexOf(s_Modes, currentMode);
            int nextIdx = GUILayout.SelectionGrid(Mathf.Max(0, currentIdx), s_ModeLabels, 3);
            if (nextIdx >= 0 && nextIdx < s_Modes.Length && s_Modes[nextIdx] != currentMode)
            {
                FSR3.SetQualityMode(s_Modes[nextIdx]);
            }

            GUILayout.Space(6f);
            bool newRcas = GUILayout.Toggle(m_RcasEnabled, " Enable AMD RCAS Sharpening");
            if (newRcas != m_RcasEnabled)
            {
                m_RcasEnabled = newRcas;
                FSR3.SetRCAS(m_RcasEnabled);
            }

            GUILayout.Label($"Sharpness: {m_Sharpness:F2}");
            float newSharp = GUILayout.HorizontalSlider(m_Sharpness, 0.0f, 1.0f);
            if (!Mathf.Approximately(newSharp, m_Sharpness))
            {
                m_Sharpness = newSharp;
                FSR3.SetSharpness(m_Sharpness);
            }

            GUILayout.Space(4f);
            bool newFg = GUILayout.Toggle(m_FrameGenEnabled, " Enable Frame Generation (DX12 Build)");
            if (newFg != m_FrameGenEnabled)
            {
                m_FrameGenEnabled = newFg;
                FSR3.SetFrameGeneration(m_FrameGenEnabled);
            }

            bool newReact = GUILayout.Toggle(m_AutoReactiveEnabled, " Enable Auto Reactive Mask");
            if (newReact != m_AutoReactiveEnabled)
            {
                m_AutoReactiveEnabled = newReact;
                FSR3.SetAutoReactiveMask(m_AutoReactiveEnabled, m_ReactiveScale);
            }

            if (m_AutoReactiveEnabled)
            {
                GUILayout.Label($"Reactive Scale: {m_ReactiveScale:F2}");
                float newScale = GUILayout.HorizontalSlider(m_ReactiveScale, 0.0f, 2.0f);
                if (!Mathf.Approximately(newScale, m_ReactiveScale))
                {
                    m_ReactiveScale = newScale;
                    FSR3.SetAutoReactiveMask(true, m_ReactiveScale);
                }
            }

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset History"))
                FSR3.ResetHistory();
            if (GUILayout.Button("Collapse"))
                m_Expanded = false;
            GUILayout.EndHorizontal();

            GUI.DragWindow();
        }
    }
}

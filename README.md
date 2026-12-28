# OpenFSR3/4 for Unity 6 — Built-in, URP & HDRP (AMD FSR SDK v2.4.0 "Redstone" + v1.1.4)

An open-source (**MIT**) Unity Package Manager (UPM) add-on bringing **AMD FSR™ SDK v2.4.0 ("Redstone")** (**ML FSR 4.1.1 Upscaling + ML Frame Generation 4.0.2 / Swapchain 4.0.0** on RDNA 4 / RX 9000+, plus **Analytical FSR 3.1.5 Upscaling + Frame Generation 3.1.6 / Swapchain 3.1.7** on all other GPUs) and bundled **v1.1.4** natively into **ALL Unity 6 Render Pipelines**:
- **Universal Render Pipeline (URP 17+ RenderGraph)** via `FSR3RendererFeature`
- **Built-in Render Pipeline (BiRP)** via `FSR3BuiltInCamera` (zero SRP dependencies!)
- **High Definition Render Pipeline (HDRP 17+ CustomPass)** via `FSR3HDRPCustomPass`

> **Interactive Visual Showcase & How-To-Use Website:** Open `docs/index.html` locally (or enable **Settings → Pages → Deploy from branch `main` / `/docs`**) for an interactive split-screen Upscaling/RCAS/Mip-Bias/Reactive comparison, live Frame Generation + HUD-less UI & Target-FPS DRS simulators, and visual setup guides for Built-in, URP, and HDRP.

> **One-Click AMD FSR SDK v2.4.0 ("Redstone") Upgrade:** OpenFSR3 ships slim (~5 MB) with AMD's signed `v1.1.4` DLLs out of the box, and includes **Tools → AMD FidelityFX FSR 3 → Install AMD FSR SDK v2.4.0** to download AMD's official MIT-licensed signed `v2.4.0` binaries (`amd_fidelityfx_loader_*.dll`, ML FSR 4.1.1 + FG 4.0.2 / Analytical 3.1.5 + FG 3.1.6) directly into `Assets/Plugins/x86_64/`.

> **Independent Community Project:** Powered by AMD's open-source MIT-licensed [AMD FSR™ SDK](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK). Not affiliated with or endorsed by AMD or Unity Technologies.

---

## Features
- **All Unity 6 Render Pipelines in One Package:** Conditional sub-assemblies (`versionDefines` / `defineConstraints`) automatically compile only the pipeline(s) installed in your project — zero missing-assembly errors in Built-in, URP, or HDRP.
- **True Official AMD FSR 3.1.3 Upscaling (Direct3D 12 & Vulkan):** Calls AMD's digitally signed `amd_fidelityfx_dx12.dll` (DX12) and `amd_fidelityfx_vk.dll` (Vulkan) directly via Unity's native `IUnityGraphicsD3D12` and `IUnityGraphicsVulkan` plugin APIs (`FfxFsr3UnityDX12.dll` / `FfxFsr3UnityVK.dll`).
- **True AMD FSR 3.1.3 Frame Generation + HUD-less UI Composition (Windows DX12 Standalone Builds):** Includes an open-source boot-time `dxgi.dll` SwapChain interposer (`Native~/src/FfxDxgiProxy.cpp`), an anti-cheat-safe Build Post-Processor (`FSR3BuildPostProcessor.cs`), and optional AMD `HUDLessColor` UI extraction (`enableHudlessUiComposition`) so Screen-Space Overlay HUDs stay crisp without Optical Flow wobble.
- **Auto Texture Mip-Bias (`FSR3MipBiasController`):** Automatically applies `-log2(ratio)` `Texture2D.mipMapBias` to scene textures (and restores original values on exit) so Unity's standard Built-in/URP/HDRP Lit materials stay razor-sharp.
- **Auto Target-FPS Dynamic Resolution (`FSR3DynamicResolution`):** Smoothly scales `customUpscaleRatio` (`1.0×`–`2.0×`) to hold a locked target FPS (e.g., 60 / 90 / 120 FPS) without temporal history resets.
- **Ready-to-Import UPM Sample (`Samples~/InGameSettingsUI`):** Plug-and-play In-Game FSR 3 Settings Menu & Live Benchmark HUD (press `F10` or click the benchmark bar).
- **Cross-API Compute Shader Fallback (DX11 / Vulkan / Metal / Legacy GPUs):** Automatically falls back to a temporal Lanczos2 + Auto Reactive Mask + HDR-safe AMD RCAS Compute Shader pipeline.
- **Unified 1-Line Runtime C# API (`FSR3.*`):** Identical runtime API across Built-in, URP, and HDRP.
- **Official AMD Quality Presets:** `NativeAA` (1.0×), `Quality` (1.5×), `Balanced` (1.7×), `Performance` (2.0×), `UltraPerformance` (3.0×), and `Custom` (1.0×–3.0×).

---

## Requirements
- **Unity 6** (`6000.0+`, tested on `6000.3.18f1`) — **Built-in**, **URP 17+**, or **HDRP 17+**.
- **Windows x64 + Direct3D 12** for the official AMD native SDK (`amd_fidelityfx_dx12.dll`) and Frame Generation; **Direct3D 11 / Vulkan / Metal** supported via the built-in Compute Shader pipeline.

---

## Installation

### Option A: Install via Git URL (Unity Package Manager)
1. Open **Window → Package Manager**.
2. Click **+** (top-left) → **Add package from git URL...**
3. Enter your repository URL: `https://github.com/Sadme69/OpenFSR3-Unity6-URP.git`

### Option B: Install from Disk
1. Clone or download this repository.
2. Open **Window → Package Manager → + → Add package from disk...** and select `package.json`.

---

## Quick Setup (All 3 Unity 6 Render Pipelines)

1. **Switch Graphics API to Direct3D 12** *(for official AMD Native SDK + Frame Gen; DX11/Vulkan/Metal automatically use Compute Fallback)*:
   - Go to **Edit → Project Settings → Player → Windows → Other Settings**, uncheck *Auto Graphics API for Windows*, and place **Direct3D12** at the top.
2. **Choose your Pipeline:**
   - **URP 17+ (RenderGraph):**
     - Select your URP Renderer Asset (e.g., `PC_Renderer.asset`) → **Add Renderer Feature → FSR3 Renderer Feature**.
     - Disable Camera Anti-aliasing (FSR 3 replaces TAA) and URP MSAA.
     - Click **Tools → AMD FidelityFX FSR 3 → Setup Main Camera (Auto-Detect Pipeline)**.
   - **Built-in Render Pipeline (BiRP):**
     - Click **Tools → AMD FidelityFX FSR 3 → Setup Main Camera (Auto-Detect Pipeline)** — automatically attaches `FSR3BuiltInCamera` + `FSR3CameraJitter` and links all 3 Compute Shaders.
   - **HDRP 17+ (CustomPass):**
     - Click **Tools → AMD FidelityFX FSR 3 → Setup Main Camera (Auto-Detect Pipeline)** to attach `FSR3CameraJitter`.
     - Create a **Custom Pass Volume** (`Is Global = true`, `Injection Point = BeforePostProcess`) and add **`FSR3HDRPCustomPass`**.

---

## Enabling Frame Generation (Standalone Windows DX12 Builds)
- On `FSR3RendererFeature`, check **Enable Frame Generation**.
- Ensure **Tools → AMD FidelityFX FSR 3 → Auto-Deploy FrameGen Proxy on Build** is checked (enabled by default).
- Build a **Windows x64 DX12 Standalone** `.exe`. The Build Post-Processor automatically places `dxgi.dll` and `amd_fidelityfx_dx12.dll` next to your `.exe` **only when Frame Generation is enabled** on an active `FSR3RendererFeature`.
- *(Optional)* Set environment variable `FFX_FG_DEBUG_LOG=1` before launching your `.exe` to write diagnostic Frame Generation logs to `%TEMP%\ffx_fg_proxy.log`.

> **Note:** Frame Generation stays safely inactive inside the Unity Editor (Unity returns `nullptr` for `GetSwapChain()` in Editor) and activates automatically in Windows DX12 Standalone builds.

> **Multiplayer & Anti-Cheat Notice (EAC / BattlEye / Vanguard):**
> - **FSR 3.1.3 Upscaling is 100% anti-cheat safe** — it uses only Unity's official `IUnityGraphicsD3D12` native plugin API and AMD's digitally signed `amd_fidelityfx_dx12.dll` (no `dxgi.dll` is deployed when Frame Generation is disabled).
> - **Frame Generation** uses a local boot-time `dxgi.dll` SwapChain proxy because Unity does not expose a public swapchain factory hook. Kernel anti-cheats will flag or block an unsigned local `dxgi.dll`. For multiplayer titles with anti-cheat, either leave **Enable Frame Generation** unchecked (Upscaling-only), or Authenticode-sign and allowlist `dxgi.dll` with your anti-cheat vendor.

---

## Cross-Vendor GPU Compatibility (AMD, NVIDIA, Intel)

AMD FidelityFX FSR 3.1.3 DX12 runs on **all GPU vendors** supporting Direct3D 12 with **Shader Model 6.2 + Wave Operations**. Older GPUs automatically fall back to the built-in Compute Shader upscaler on Frame 0 with zero crashes.

| Vendor | GPU Series | FSR 3.1.3 Native DX12 Upscaling | FSR 3.1.3 Frame Generation | Notes |
|---|---|---|---|---|
| **AMD** | RX 5000 / 6000 / 7000 / 9000 (RDNA 1–4) & Ryzen RDNA iGPUs | Full Support (FP16) | Full Support | Async FG optional for extra throughput |
| **AMD** | RX 400 / 500 / Vega (GCN 4–5) | Full Support (FP32/FP16) | Supported (Sync) | Keep `allowAsyncFrameGen = false` (default) |
| **NVIDIA** | RTX 20 / 30 / 40 / 50 (Turing–Blackwell) | Full Support (FP16) | Full Support | Works natively on all RTX GPUs |
| **NVIDIA** | GTX 900 / 10-Series (Maxwell / Pascal) | Full Support (FP32) | GTX 10+ (Sync) | Keep `allowAsyncFrameGen = false` (default) |
| **NVIDIA** | GTX 700 (Kepler, SM 6.0) | Auto Compute Fallback | Not Supported | Detected at init (`UnsupportedGpu`) |
| **Intel** | Arc A / B-Series & Core Ultra | Full Support (FP16) | Full Support | Works natively on Arc DX12 drivers |
| **Intel** | Iris Xe / UHD (Gen 11–12) | Full Support | Supported (Sync) | Keep `allowAsyncFrameGen = false` (default) |
| **Intel** | Legacy HD 4000–630 | Auto Compute Fallback | Not Supported | Detected at init (`UnsupportedGpu`) |

---

## Direct3D 11 (and Vulkan / Metal) Support & Features

When Unity runs on **Direct3D 11** (or Vulkan / Metal, or a legacy DX12 GPU without Shader Model 6.2), OpenFSR3 automatically switches to its built-in **HLSL Compute Shader pipeline** with zero configuration required.

| Feature | Direct3D 12 (Native AMD SDK) | Direct3D 11 / Vulkan / Metal (Compute Pipeline) |
|---|---|---|
| **Temporal Super Resolution Upscaling** | Official AMD `amd_fidelityfx_dx12.dll` (FSR 3.1.3) | Built-in SM 5.0 Compute Shader (Lanczos2 + YCoCg clipping) |
| **All Quality Presets & Custom Scale (1.0×–3.0×)** | Supported | Supported |
| **Halton Sub-Pixel Camera Jitter** | Supported | Supported |
| **3×3 Nearest-Depth Motion Vector Dilation** | Supported | Supported |
| **Auto Reactive Mask (Particles / Water / Glass)** | Official AMD `GenerateReactiveMask` pass | Built-in opaque vs. pre-upscale diff in `FSR3_PrepareInputs.compute` |
| **AMD RCAS Contrast Adaptive Sharpening** | Supported | Supported |
| **Runtime C# API (`FSR3.*`)** | Supported | Supported |
| **Anti-Cheat Safe (EAC / BattlEye)** | 100% safe for Upscaling *(see FG notice above)* | 100% safe (pure URP Compute Shaders, zero native hooks) |
| **AMD FSR 3.1.3 Frame Generation** | Supported (Standalone Windows DX12) | Not supported *(AMD SDK requires DX12 `ID3D12CommandQueue`)* |

---

## Runtime C# API (In-Game Settings Menu)
```csharp
using AMD.FidelityFX.FSR3;

// Switch FSR 3.1.3 Quality Mode at runtime
FSR3.SetQualityMode(FSR3QualityMode.Balanced);

// Adjust AMD RCAS sharpening (0.0 - 1.0)
FSR3.SetSharpness(0.8f);

// Toggle Frame Generation (Standalone DX12 builds)
FSR3.SetFrameGeneration(true);

// Toggle AMD Auto Reactive Mask (reduces ghosting on particles/water/glass)
FSR3.SetAutoReactiveMask(true, scale: 0.5f);

// Reset temporal history on camera teleports or scene cuts
FSR3.ResetHistory();
```

---

## Building the Native DLLs from Source
Full C++ source code is in `Native~/src/`:
- `FfxFsr3UnityDX12.cpp` — Unity `IUnityGraphicsD3D12v8` ↔ AMD `ffx_api` bridge.
- `FfxDxgiProxy.cpp` — Boot-time `IDXGIFactory2::CreateSwapChainForHwnd` interposer.

To rebuild using [Zig](https://ziglang.org/):
```powershell
.\Native~\build-native.ps1 -UnityEditorPath "C:\Program Files\Unity\Hub\Editor\6000.3.18f1"
```

---

## License & Credits
- Licensed under the **MIT License** — see [`LICENSE`](LICENSE).
- Third-party notices and AMD FidelityFX™ SDK MIT license — see [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) and [`ThirdParty/FidelityFX-SDK/LICENSE_AMD.txt`](ThirdParty/FidelityFX-SDK/LICENSE_AMD.txt).

## Development Transparency (AI Assistance)
This integration (Unity 6 URP RenderGraph C# runtime/editor scripts, HLSL compute fallback, and C++ DX12/DXGI native bridge) was developed with AI assistance and tested/verified on **Unity `6000.3.18f1`** (**URP `17.3.0`**) with AMD's official signed FidelityFX™ SDK v1.1.4 (`amd_fidelityfx_dx12.dll`). All source code is open for inspection, review, and community contributions.

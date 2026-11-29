# OpenFSR3 for Unity 6 URP (FSR 3.1.3 Upscaling + Frame Generation)

An open-source (**MIT**) Unity Package Manager (UPM) add-on bringing **AMD FidelityFX™ Super Resolution 3.1.3** (**Super Resolution Upscaling** + **Optical Flow Frame Generation**) natively into **Unity 6 Universal Render Pipeline (URP 17+) RenderGraph**.

> **Independent Community Project:** Powered by AMD's open-source MIT-licensed [FidelityFX SDK v1.1.4](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK). Not affiliated with or endorsed by AMD or Unity Technologies.

---

## Features
- **True Official AMD FSR 3.1.3 Upscaling (Direct3D 12):** Calls AMD's digitally signed `amd_fidelityfx_dx12.dll` directly on Unity's active `ID3D12GraphicsCommandList*` via `IUnityGraphicsD3D12v8` (`FfxFsr3UnityDX12.dll`).
- **True AMD FSR 3.1.3 Frame Generation (Windows DX12 Standalone Builds):** Includes an open-source boot-time `dxgi.dll` SwapChain interposer (`Native~/src/FfxDxgiProxy.cpp`) that creates AMD's `FfxFrameInterpolationSwapChain` on Frame 0 and an automatic Unity Build Post-Processor (`FSR3BuildPostProcessor.cs`) that deploys it next to your `.exe`.
- **Native Unity 6 URP RenderGraph (`RecordRenderGraph`):** Zero deprecated `Execute()` APIs, 4-slot lock-free parameter ring buffer, and zero per-frame GPU flushes.
- **Cross-API Compute Shader Fallback:** Automatically falls back to a temporal Lanczos2 + AMD RCAS Compute Shader pipeline on Direct3D 11, Vulkan, and Metal.
- **Official AMD Quality Presets:** `NativeAA` (1.0×), `Quality` (1.5×), `Balanced` (1.7×), `Performance` (2.0×), `UltraPerformance` (3.0×), and `Custom` (1.0×–3.0×).
- **Live Telemetry & Diagnostics:** Built-in Inspector telemetry showing actual render → display resolution, pixel savings, live FPS, AMD GPU dispatch count, and AMD's built-in FSR 3 debug overlay.

---

## Requirements
- **Unity 6** (`6000.0+`, tested on `6000.3.18f1`) with **URP 17+** (RenderGraph enabled).
- **Windows x64 + Direct3D 12** for the official AMD native SDK (`amd_fidelityfx_dx12.dll`) and Frame Generation.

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

## Quick Setup (3 Steps)

1. **Switch Graphics API to Direct3D 12:**
   - Go to **Edit → Project Settings → Player → Windows → Other Settings**.
   - Uncheck *Auto Graphics API for Windows* and place **Direct3D12** at the top of the list.
2. **Add the Renderer Feature:**
   - Select your URP Renderer Asset (e.g., `PC_Renderer.asset`) → **Add Renderer Feature → FSR3 Renderer Feature**.
   - Recommended Camera/URP settings:
     - Main Camera → **Anti-aliasing: None** (FSR 3 replaces TAA) and uncheck **Allow Dynamic Resolution**.
     - URP Asset → **Anti Aliasing (MSAA): Disabled**, **Upscaling Filter: Auto / Linear**.
3. **Add Camera Jitter:**
   - Click **Tools → AMD FidelityFX FSR 3 → Setup Main Camera**.

---

## Enabling Frame Generation (Standalone Windows DX12 Builds)
- On `FSR3RendererFeature`, check **Enable Frame Generation**.
- Ensure **Tools → AMD FidelityFX FSR 3 → Auto-Deploy FrameGen Proxy on Build** is checked (enabled by default).
- Build a **Windows x64 DX12 Standalone** `.exe`. The Build Post-Processor automatically places `dxgi.dll` and `amd_fidelityfx_dx12.dll` next to your `.exe`.
- *(Optional)* Set environment variable `FFX_FG_DEBUG_LOG=1` before launching your `.exe` to write diagnostic Frame Generation logs to `ffx_fg_proxy.log`.

> **Note:** Frame Generation stays safely inactive inside the Unity Editor (Unity returns `nullptr` for `GetSwapChain()` in Editor) and activates automatically in Windows DX12 Standalone builds.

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

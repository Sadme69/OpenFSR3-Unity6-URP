# Third-Party Notices & Trademarks

## 1. AMD FidelityFX™ SDK v1.1.4 (MIT License)
This repository redistributes AMD's official prebuilt signed `amd_fidelityfx_dx12.dll` and C API headers (`Native~/include/ffx_api/`) from the open-source [GPUOpen-LibrariesAndSDKs/FidelityFX-SDK](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK) (tag `v1.1.4`), licensed under the MIT License.

The full AMD MIT License text is included in [`ThirdParty/FidelityFX-SDK/LICENSE_AMD.txt`](ThirdParty/FidelityFX-SDK/LICENSE_AMD.txt).

## 2. Unity Native Plugin API Headers
Unity's `IUnity*.h` headers are **not** redistributed in this repository. When compiling `Native~/src/FfxFsr3UnityDX12.cpp` from source, `Native~/build-native.ps1` references the `Editor/Data/PluginAPI` directory from your local Unity installation.

## 3. Trademark Notice
AMD, the AMD Arrow logo, FidelityFX, and combinations thereof are trademarks of Advanced Micro Devices, Inc. Unity® is a registered trademark of Unity Technologies. This project is an independent open-source community integration and is not affiliated with, endorsed by, or sponsored by AMD or Unity Technologies.

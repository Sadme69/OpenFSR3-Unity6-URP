<#
.SYNOPSIS
    Builds FfxFsr3UnityDX12.dll and the optional boot-time dxgi.dll Frame Generation proxy
    from source using Zig (x86_64-windows-gnu).

.EXAMPLE
    .\build-native.ps1 -UnityEditorPath "C:\Program Files\Unity\Hub\Editor\6000.3.18f1"
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$UnityEditorPath,

    [string]$ZigExe = "zig",

    [string]$CacheDir = "",

    [string]$VulkanIncludeDir = ""
)

$ErrorActionPreference = "Stop"

$nativeDir = $PSScriptRoot
$pkgRoot   = Split-Path $nativeDir -Parent
$unityApi  = Join-Path $UnityEditorPath "Editor\Data\PluginAPI"

if (-not (Test-Path (Join-Path $unityApi "IUnityGraphicsD3D12.h"))) {
    throw "Could not find IUnityGraphicsD3D12.h at '$unityApi'. Pass -UnityEditorPath pointing to your Unity 6 Editor root."
}

if ($CacheDir) {
    $env:ZIG_GLOBAL_CACHE_DIR = Join-Path $CacheDir "zig-cache"
    $env:ZIG_LOCAL_CACHE_DIR  = Join-Path $CacheDir "zig-local-cache"
}

New-Item -ItemType Directory -Force -Path "$pkgRoot\Plugins\x86_64", "$nativeDir\bin" | Out-Null

Write-Host "[1/2] Compiling FfxFsr3UnityDX12.dll..." -ForegroundColor Cyan
& $ZigExe c++ `
    -target x86_64-windows-gnu `
    -shared -O2 -s -std=c++17 `
    -I"$unityApi" `
    -I"$nativeDir\include" `
    "$nativeDir\src\FfxFsr3UnityDX12.cpp" `
    -ld3d12 -ldxgi -lole32 -luuid `
    -o "$pkgRoot\Plugins\x86_64\FfxFsr3UnityDX12.dll"
if ($LASTEXITCODE -ne 0) { throw "FfxFsr3UnityDX12.dll build failed" }

Write-Host "[2/3] Compiling boot-time dxgi.dll SwapChain proxy..." -ForegroundColor Cyan
& $ZigExe c++ `
    -target x86_64-windows-gnu `
    -shared -O2 -s -std=c++17 `
    -I"$nativeDir\include" `
    "$nativeDir\src\FfxDxgiProxy.cpp" `
    "$nativeDir\src\FfxDxgiProxy.def" `
    -ld3d12 -lole32 -luuid `
    -o "$nativeDir\bin\dxgi.dll"
if ($LASTEXITCODE -ne 0) { throw "dxgi.dll build failed" }

if ($VulkanIncludeDir -and (Test-Path (Join-Path $VulkanIncludeDir "vulkan\vulkan.h"))) {
    Write-Host "[3/3] Compiling FfxFsr3UnityVK.dll (Official AMD Vulkan FSR 3.1.3)..." -ForegroundColor Cyan
    & $ZigExe c++ `
        -target x86_64-windows-gnu `
        -shared -O2 -s -std=c++17 `
        -I"$unityApi" `
        -I"$nativeDir\include" `
        -I"$VulkanIncludeDir" `
        "$nativeDir\src\FfxFsr3UnityVK.cpp" `
        -o "$pkgRoot\Plugins\x86_64\FfxFsr3UnityVK.dll"
    if ($LASTEXITCODE -ne 0) { throw "FfxFsr3UnityVK.dll build failed" }
} else {
    Write-Host "[3/3] Skipping FfxFsr3UnityVK.dll (pass -VulkanIncludeDir to build Vulkan plugin)." -ForegroundColor Yellow
}

Remove-Item "$pkgRoot\Plugins\x86_64\*.pdb","$pkgRoot\Plugins\x86_64\*.lib","$nativeDir\bin\*.pdb","$nativeDir\bin\*.lib" -ErrorAction SilentlyContinue
Write-Host "Build succeeded!" -ForegroundColor Green

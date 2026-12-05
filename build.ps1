# Build Stutter Pro 2.0
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1
# NOTE: comments in this file are ASCII-only on purpose: Windows PowerShell 5.1
# reads .ps1 as ANSI when there is no BOM, and UTF-8 CJK comments can corrupt tokens.

param([string]$OutputDirectory)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src  = Join-Path $root "src"
$dist = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $root "dist" }

New-Item -ItemType Directory -Force -Path $dist | Out-Null

$refs = @("/r:System.Windows.Forms.dll", "/r:System.Drawing.dll", "/r:System.Security.dll", "/r:System.IO.Compression.dll")
$common = @("/nologo", "/codepage:65001", "/unsafe", "/warnaserror")

# App sources: recursive over src (vendored third-party code lives in src\thirdparty,
# see THIRD_PARTY_NOTICES.md). The maintained verification cases have a separate Main.
$appSources = @(Get-ChildItem -Path $src -Filter *.cs -Recurse |
                Where-Object { $_.Name -notlike "EngineTest*.cs" } |
                Sort-Object FullName |
                ForEach-Object { $_.FullName })

Write-Host ("[1/2] building app ... (" + $appSources.Count + " files)")
& $csc @common /target:winexe /out:"$dist\Stutter Pro 2.0.exe" @refs @appSources
if ($LASTEXITCODE -ne 0) { throw "app build failed" }

Write-Host "[2/2] building engine tests ..."
$testSources = @(Get-ChildItem -LiteralPath (Join-Path $root "verification/cases") -Filter "EngineTest*.cs" |
                 Sort-Object Name |
                 ForEach-Object { $_.FullName })
& $csc @common /target:exe /main:StutterPro.EngineTest /out:"$dist\EngineTest.exe" @refs @appSources @testSources
if ($LASTEXITCODE -ne 0) { throw "test build failed" }

Write-Host ""
Write-Host "app : $dist\Stutter Pro 2.0.exe"
Write-Host "test: $dist\EngineTest.exe"

# ---- License distribution (MIT / Ms-PL: copyright + license text accompany copies) ----
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $dist 'LICENSE') -Force
# Copy the third-party notices, the NLayer MIT LICENSE and the NVorbis Ms-PL COPYING
# into dist, so the delivered folder carries the required attribution.
$notices = $root + "\THIRD_PARTY_NOTICES.md"
if (Test-Path -LiteralPath $notices) {
    Copy-Item -LiteralPath $notices -Destination ($dist + "\THIRD_PARTY_NOTICES.md") -Force
    Write-Host "dist: THIRD_PARTY_NOTICES.md"
}
$licenseDir = $dist + "\licenses"
New-Item -ItemType Directory -Force -Path $licenseDir | Out-Null
$nlayerLicense = $src + "\thirdparty\NLayer-51ca3ec\LICENSE"
if (Test-Path -LiteralPath $nlayerLicense) {
    Copy-Item -LiteralPath $nlayerLicense -Destination ($licenseDir + "\NLayer-LICENSE") -Force
    Write-Host "dist: licenses\NLayer-LICENSE"
}
$nvorbisCopying = $src + "\thirdparty\NVorbis-v0.8.4\COPYING"
if (Test-Path -LiteralPath $nvorbisCopying) {
    Copy-Item -LiteralPath $nvorbisCopying -Destination ($licenseDir + "\NVorbis-COPYING") -Force
    Write-Host "dist: licenses\NVorbis-COPYING"
}


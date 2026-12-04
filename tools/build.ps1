[CmdletBinding()]
param(
    [string]$GameDir = $env:NUCLEAR_OPTION_DIR,
    [string]$Configuration = "Release",
    [string]$Output = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\NOVISR\NOVISR.csproj"
$dist = if ($Output) { [System.IO.Path]::GetFullPath($Output) } else { Join-Path $root "dist" }
$stage = Join-Path $root "out\build"
$bundle = Join-Path $root "unity\Build\novisr.shaders"

if (-not $GameDir) {
    $GameDir = "E:\SteamLibrary\steamapps\common\Nuclear Option"
}
$GameDir = [System.IO.Path]::GetFullPath($GameDir)

if (-not (Test-Path (Join-Path $GameDir "NuclearOption_Data\Managed\Assembly-CSharp.dll"))) {
    throw "Assembly-CSharp.dll not found under '$GameDir'. Pass -GameDir or set NUCLEAR_OPTION_DIR."
}
if (-not (Test-Path (Join-Path $GameDir "BepInEx\core\BepInEx.dll"))) {
    throw "BepInEx 5 core not found under '$GameDir'. Install BepInEx 5.4.23+ first."
}

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null
New-Item -ItemType Directory -Force -Path $dist | Out-Null

Write-Host "Building plugin (Release) -> $stage"
dotnet build $project -c $Configuration -p:GameDir="$GameDir" -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw "Plugin build failed." }

# Copy only the plugin outputs. The shader bundle is a committed release asset:
# never delete it just because Unity was not run in this checkout.
foreach ($name in @("NOVISR.dll", "NOVISR.pdb", "NOVISR.deps.json")) {
    $source = Join-Path $stage $name
    if (Test-Path $source) { Copy-Item $source (Join-Path $dist $name) -Force }
}

if (Test-Path $bundle) {
    $newestShader = Get-ChildItem (Join-Path $root "unity\Assets\NOVISR") -File |
        Where-Object { $_.Extension -in ".shader", ".cginc" } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($newestShader -and (Get-Item $bundle).LastWriteTime -lt $newestShader.LastWriteTime) {
        Write-Warning "unity/Build/novisr.shaders is older than $($newestShader.Name). Run tools/build-shaders.ps1."
    }

    Copy-Item $bundle (Join-Path $dist "novisr.shaders") -Force
    Write-Host "Shader bundle copied from unity/Build."
} elseif (Test-Path (Join-Path $dist "novisr.shaders")) {
    Write-Warning "unity/Build/novisr.shaders not found; keeping the existing dist/novisr.shaders."
} else {
    Write-Warning "No shader bundle found. Run tools/build-shaders.ps1 first."
}

Write-Host ""
Write-Host "dist contents:"
Get-ChildItem $dist | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize

$dll = Join-Path $dist "NOVISR.dll"
if (Test-Path $dll) {
    Write-Host ("NOVISR.dll SHA256: " + (Get-FileHash $dll -Algorithm SHA256).Hash)
}
$shaderBundle = Join-Path $dist "novisr.shaders"
if (Test-Path $shaderBundle) {
    Write-Host ("novisr.shaders SHA256: " + (Get-FileHash $shaderBundle -Algorithm SHA256).Hash)
}

# Release manifest: one hash per file, SHA256SUMS-compatible.
$sumFile = Join-Path $dist "SHA256SUMS"
Get-ChildItem $dist -File |
    Where-Object { $_.Name -ne "SHA256SUMS" } |
    Sort-Object Name |
    ForEach-Object { "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash, $_.Name } |
    Set-Content -Encoding ASCII $sumFile
Write-Host "Wrote dist\SHA256SUMS."

Write-Host ""
Write-Host "This script does NOT deploy to the game. Copy dist\ into BepInEx\plugins\NOVISR\ yourself."

[CmdletBinding()]
param(
    [string]$UnityExe = "",
    [switch]$SkipCopy
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "unity"
$log = Join-Path $project "build-shaders.log"
$bundle = Join-Path $project "Build\novisr.shaders"

if (-not $UnityExe) {
    $candidates = @(
        "E:\Unity\Editor\Unity.exe",
        "C:\Program Files\Unity\Hub\Editor\2022.3.62f2c1\Editor\Unity.exe",
        "C:\Program Files\Unity\Hub\Editor\2022.3.62f2\Editor\Unity.exe"
    )
    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) { $UnityExe = $candidate; break }
    }
}

if (-not $UnityExe -or -not (Test-Path $UnityExe)) {
    throw "Unity 2022.3.62f2c1 not found. Pass -UnityExe '...\Unity.exe'."
}

$versionFile = Join-Path $project "ProjectSettings\ProjectVersion.txt"
if (Test-Path $versionFile) {
    $version = (Get-Content $versionFile | Select-Object -First 1) -replace "m_EditorVersion: ", ""
    Write-Host "Unity project version: $version"
}

Write-Host "Building shader AssetBundle with $UnityExe"
& $UnityExe -batchmode -nographics -quit -projectPath $project `
    -executeMethod NOVISR.Editor.BuildShaderBundle.Build `
    -logFile $log
$exitCode = $LASTEXITCODE

if (-not (Test-Path $bundle)) {
    Write-Host "Unity exited with $exitCode. Last log lines:"
    if (Test-Path $log) { Get-Content $log -Tail 40 }
    throw "Shader bundle build failed."
}

Write-Host "Shader bundle:"
Get-Item $bundle | Select-Object FullName, Length, LastWriteTime | Format-List

if (-not $SkipCopy) {
    $dist = Join-Path $root "dist"
    New-Item -ItemType Directory -Force -Path $dist | Out-Null
    Copy-Item $bundle (Join-Path $dist "novisr.shaders") -Force
    Write-Host "Copied to dist\novisr.shaders"
}

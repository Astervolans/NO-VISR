[CmdletBinding()]
param(
    [string]$UnityExe = "C:\Program Files\Unity\Hub\Editor\2022.3.62f2\Editor\Unity.exe"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "unity"
$log = Join-Path $project "build-shaders.log"

if (-not (Test-Path $UnityExe)) {
    throw "Unity 2022.3.62f2 not found at '$UnityExe'. Pass -UnityExe."
}

New-Item -ItemType Directory -Force -Path $project | Out-Null

$unityArgs = @(
    "-batchmode",
    "-nographics",
    "-quit",
    "-projectPath", $project,
    "-executeMethod", "NOBNV.Editor.BuildShaderBundle.Build",
    "-logFile", $log
)

$process = Start-Process -FilePath $UnityExe -ArgumentList $unityArgs -Wait -PassThru -NoNewWindow
$bundle = Join-Path $project "Build\nobnv.shaders"
if (-not (Test-Path $bundle)) {
    Write-Host "Unity exited with $($process.ExitCode). See $log"
    throw "Shader bundle build failed."
}

$dist = Join-Path $root "dist"
New-Item -ItemType Directory -Force -Path $dist | Out-Null
Copy-Item $bundle (Join-Path $dist "nobnv.shaders") -Force
Write-Host "Shader bundle: $bundle"
Get-Item $bundle | Select-Object FullName, Length, LastWriteTime | Format-List
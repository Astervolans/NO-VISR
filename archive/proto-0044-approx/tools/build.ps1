[CmdletBinding()]
param(
    [string]$GameDir = $env:NUCLEAR_OPTION_DIR,
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\NOBNV\NOBNV.csproj"
$dist = Join-Path $root "dist"

if (-not $GameDir) {
    throw "Set -GameDir or NUCLEAR_OPTION_DIR to the Nuclear Option folder (the one containing NuclearOption.exe)."
}
if (-not (Test-Path (Join-Path $GameDir "NuclearOption_Data\Managed\Assembly-CSharp.dll"))) {
    throw "Assembly-CSharp.dll not found under '$GameDir'."
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null
Get-ChildItem $dist -File -ErrorAction SilentlyContinue | Remove-Item -Force

dotnet build $project -c $Configuration -p:GameDir="$GameDir" -o $dist
if ($LASTEXITCODE -ne 0) { throw "Plugin build failed." }

$bundle = Join-Path $root "unity\Build\nobnv.shaders"
if (Test-Path $bundle) {
    Copy-Item $bundle (Join-Path $dist "nobnv.shaders") -Force
    Write-Host "Shader bundle copied to dist."
} else {
    Write-Warning "Shader bundle not found. Run tools/build-shaders.ps1 with Unity 2022.3.62f2 first."
}

Get-ChildItem $dist | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
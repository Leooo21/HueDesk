param(
    [ValidateSet("x64", "x86", "arm64")]
    [string]$Runtime = "x64",
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"

$rid = "win-$Runtime"
$configuration = "Release"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "DesktopManager.csproj"
$outDir = Join-Path $root "dist\$rid"

if (Test-Path $outDir)
{
    Remove-Item -Path $outDir -Recurse -Force
}

$selfContainedValue = if ($SelfContained) { "true" } else { "false" }

Write-Host "Publishing HueDesk for $rid (self-contained=$selfContainedValue)..."

dotnet publish $project `
    -c $configuration `
    -r $rid `
    -o $outDir `
    /p:PublishSingleFile=true `
    /p:PublishTrimmed=false `
    /p:DebugType=none `
    --self-contained $selfContainedValue

Write-Host "Publish output: $outDir"
Write-Host "Executable: $(Join-Path $outDir 'HueDesk.exe')"

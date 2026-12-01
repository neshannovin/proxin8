<#
.SYNOPSIS
    Downloads the pinned Playwright Chromium browser binaries into resources\browsers for offline packaging.
#>
param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$BrowsersDir = Join-Path $RepoRoot "resources\browsers"
New-Item -ItemType Directory -Force -Path $BrowsersDir | Out-Null

Write-Host "Building FlowProxy.Engine to locate Playwright CLI..."
dotnet build (Join-Path $RepoRoot "src\FlowProxy.Engine\FlowProxy.Engine.csproj") -c $Configuration

$PlaywrightScript = Join-Path $RepoRoot "src\FlowProxy.Engine\bin\$Configuration\net8.0\playwright.ps1"
if (-not (Test-Path $PlaywrightScript)) {
    throw "playwright.ps1 not found at $PlaywrightScript"
}

$env:PLAYWRIGHT_BROWSERS_PATH = $BrowsersDir
Write-Host "Installing pinned Chromium into $BrowsersDir..."
& pwsh $PlaywrightScript install chromium
if ($LASTEXITCODE -ne 0) {
    throw "Playwright browser installation failed with exit code $LASTEXITCODE"
}

Write-Host "Chromium binaries ready at $BrowsersDir"

<#
.SYNOPSIS
    Formats, tests, publishes self-contained win-x64 FlowProxy Studio (Portable + Installer).
#>
param(
    [string]$Configuration = "Release",
    [switch]$SkipFormat,
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$PublishDir = Join-Path $RepoRoot "dist\publish"
$AppProj = Join-Path $RepoRoot "src\FlowProxy.App\FlowProxy.App.csproj"
$CliProj = Join-Path $RepoRoot "src\FlowProxy.Cli\FlowProxy.Cli.csproj"
$TestsProj = Join-Path $RepoRoot "tests\FlowProxy.Tests\FlowProxy.Tests.csproj"

if (-not $SkipFormat) {
    Write-Host "1. Verifying code formatting..."
    dotnet format (Join-Path $RepoRoot "FlowProxy.sln") --verify-no-changes
    if ($LASTEXITCODE -ne 0) { throw "dotnet format check failed." }
}

if (-not $SkipTests) {
    Write-Host "2. Running xUnit test suite..."
    dotnet test $TestsProj -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

Write-Host "3. Publishing FlowProxy.App (self-contained portable directory, win-x64)..."
if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
dotnet publish $AppProj `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:PublishReadyToRun=false `
    -p:PublishTrimmed=false `
    -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "Publish App failed." }

Write-Host "4. Publishing FlowProxy.Cli..."
dotnet publish $CliProj `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o (Join-Path $PublishDir "cli")
if ($LASTEXITCODE -ne 0) { throw "Publish Cli failed." }

Write-Host "5. Copying resources and bundled browsers..."
$ResourcesDst = Join-Path $PublishDir "resources"
New-Item -ItemType Directory -Force -Path $ResourcesDst | Out-Null
Copy-Item (Join-Path $RepoRoot "resources\*.json") $ResourcesDst -Force
Copy-Item (Join-Path $RepoRoot "resources\*.txt") $ResourcesDst -Force

$BrowsersSrc = Join-Path $RepoRoot "resources\browsers"
if (Test-Path $BrowsersSrc) {
    Copy-Item $BrowsersSrc (Join-Path $PublishDir "browsers") -Recurse -Force
} else {
    Write-Warning "resources\browsers not found. Run build\fetch-browsers.ps1 first for offline installer."
}

if (-not $SkipInstaller) {
    $IsccCmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    $IsccPath = if ($IsccCmd) { $IsccCmd.Source } else { "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
    if (Test-Path $IsccPath) {
        Write-Host "6. Building Inno Setup installer..."
        & $IsccPath (Join-Path $RepoRoot "installer\FlowProxy.iss")
        if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }
    } else {
        throw "Inno Setup 6 (ISCC.exe) not found at $IsccPath."
    }
}

Write-Host "Build and publish completed: $PublishDir"

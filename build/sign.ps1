<#
.SYNOPSIS
    Signs FlowProxy binaries and the Inno Setup installer using signtool.exe.
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$TargetPath,
    [Parameter(Mandatory = $true)]
    [string]$CertificatePfxPath,
    [string]$CertificatePassword = "",
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path $TargetPath)) {
    throw "Target file not found: $TargetPath"
}

$ArgsList = @("sign", "/fd", "SHA256", "/f", $CertificatePfxPath, "/tr", $TimestampUrl, "/td", "SHA256")
if (-not [string]::IsNullOrEmpty($CertificatePassword)) {
    $ArgsList += @("/p", $CertificatePassword)
}
$ArgsList += $TargetPath

& signtool.exe @ArgsList
if ($LASTEXITCODE -ne 0) {
    throw "signtool.exe failed with exit code $LASTEXITCODE"
}

Write-Host "Successfully signed $TargetPath"

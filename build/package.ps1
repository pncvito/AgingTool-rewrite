# Placeholder. Inno packaging is task T30 (ARCH §7.2).
# The compiler shipped with this repo is build/installer/inno. This script does not read D:\AgingToolPrototype.
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$inno = Join-Path $PSScriptRoot "installer\inno\ISCC.exe"
Write-Host "package.ps1 is a T0 placeholder. Installer packaging is implemented in T30."
Write-Host "Configuration=$Configuration"
Write-Host "Inno compiler (not invoked): $inno"
exit 0

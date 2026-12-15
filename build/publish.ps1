# Placeholder. Self-contained publish is task T30 (ARCH §7.2).
# Output will be <repo>/publish. This script does not read D:\AgingToolPrototype.
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [switch]$SelfContained
)

Write-Host "publish.ps1 is a T0 placeholder. Self-contained publish is implemented in T30."
Write-Host "Configuration=$Configuration SelfContained=$($SelfContained.IsPresent)"
Write-Host "Intended output: $(Join-Path (Split-Path -Parent $PSScriptRoot) 'publish')"
exit 0

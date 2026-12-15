# Restore, build, and test the solution. Repository-relative; does not use D:\AgingToolPrototype.
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot "AgingTool.slnx"

dotnet test $solution -c $Configuration
exit $LASTEXITCODE

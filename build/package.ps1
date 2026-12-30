# package.ps1 — Release 测试、自包含 win-x64 发布，并编译离线 x64 安装包
# 产出 publish\installer\AgingTool_Setup_x64.exe
# Inno Setup 命令行编译器位于 build\installer\inno，无需另装。
# Windows PowerShell 5.1 即可运行。本文件含中文，必须保存为 UTF-8 带 BOM。
# 版本只读取 Directory.Build.props。只使用仓库内路径。不要使用 -p:Platform=x64。
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SkipTests
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

. (Join-Path $PSScriptRoot "packaging-common.ps1")

$root = Get-RepoRoot
$dotnet = Resolve-DotNet
$Version = Get-ProductVersion
$publishScript = Join-Path $PSScriptRoot "publish.ps1"
$issPath = Join-Path $PSScriptRoot "installer\AgingTool.iss"
$iscc = Join-Path $PSScriptRoot "installer\inno\ISCC.exe"
$OutputDir = Join-Path $root "publish\installer"
$stageDir = Join-Path $root ("publish\.installer-stage-" + [Guid]::NewGuid().ToString("N"))
$solution = Join-Path $root "AgingTool.slnx"

if (-not (Test-Path -LiteralPath $iscc)) {
    throw "未找到仓库内置的 Inno Setup 编译器：$iscc"
}
if (-not (Test-Path -LiteralPath $issPath)) {
    throw "未找到安装脚本：$issPath"
}

Assert-InstallerScript

Write-Host "=== AgingTool 离线安装包构建流程 ===" -ForegroundColor Cyan
Write-Host "版本号: $Version （Directory.Build.props）"
Write-Host "目标平台: $Runtime ($Configuration)"
Write-Host "编译器: $iscc"
Write-Host "安装包输出目录: $OutputDir"
Write-Host ""

try {
    if (-not $SkipTests) {
        Write-Host "[1/3] 运行 $Configuration 测试..." -ForegroundColor Yellow
        Invoke-Native -FilePath $dotnet -ArgumentList @(
            "test", $solution,
            "--configuration", $Configuration,
            "--nologo"
        ) -FailureMessage "Release 测试未全部通过"
    } else {
        Write-Host "[1/3] 已跳过测试（-SkipTests）" -ForegroundColor Yellow
    }

    Write-Host "[2/3] 自包含发布到临时目录..." -ForegroundColor Yellow
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $publishScript `
        -Configuration $Configuration -Runtime $Runtime -SelfContained -OutputDir $stageDir
    if ($LASTEXITCODE -ne 0) { throw "发布阶段失败，退出码: $LASTEXITCODE" }

    Assert-PublishLayout -PublishDir $stageDir -RequireSelfContained
    Assert-PublishedVersion -PublishDir $stageDir -Version $Version

    Write-Host "[3/3] 编译安装包..." -ForegroundColor Yellow
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
    Invoke-Native -FilePath $iscc -ArgumentList @(
        "/DMyAppVersion=$Version",
        "/DSourceDir=$stageDir",
        "/DOutputDir=$OutputDir",
        $issPath
    ) -FailureMessage "ISCC 编译安装包失败"

    $setupExe = Join-Path $OutputDir "AgingTool_Setup_x64.exe"
    $info = Get-Item -LiteralPath $setupExe -ErrorAction Stop
    if ($info.Length -le 0) { throw "安装包产物为空：$setupExe" }

    $setupVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($setupExe)
    $setupProduct = $setupVersion.ProductVersion
    $setupFile = $setupVersion.FileVersion
    $versionOk = $false
    foreach ($candidate in @($setupProduct, $setupFile)) {
        if (-not [string]::IsNullOrWhiteSpace($candidate) -and $candidate.StartsWith($Version, [StringComparison]::Ordinal)) {
            $versionOk = $true
            break
        }
    }
    if (-not $versionOk) {
        throw "安装包版本 ProductVersion=$setupProduct FileVersion=$setupFile 与 Directory.Build.props 的 $Version 不一致"
    }

    $sizeMb = [Math]::Round($info.Length / 1MB, 2)
    Write-Host ""
    Write-Host "=== 安装包构建成功 ===" -ForegroundColor Green
    Write-Host "安装程序: $setupExe ($sizeMb MB)"
    Write-Host "版本: $Version"
}
finally {
    if (Test-Path -LiteralPath $stageDir) {
        Remove-DirectoryWithRetry -Path $stageDir
    }
    if (Test-Path -LiteralPath $stageDir) {
        Write-Warning "临时目录未能删除（可能仍被占用），可稍后手动删除：$stageDir"
    }
}

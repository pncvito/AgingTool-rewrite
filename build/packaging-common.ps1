# Shared helpers for publish.ps1 and package.ps1.
# Windows PowerShell 5.1 compatible. UTF-8 with BOM.
# Uses repository-relative paths only.

Set-StrictMode -Version Latest

function Get-RepoRoot {
    return (Split-Path -Parent $PSScriptRoot)
}

function Get-ProductVersion {
    $propsPath = Join-Path (Get-RepoRoot) "Directory.Build.props"
    if (-not (Test-Path -LiteralPath $propsPath)) {
        throw "未找到 Directory.Build.props：$propsPath"
    }
    [xml]$props = Get-Content -LiteralPath $propsPath -Raw -Encoding UTF8
    $versionNode = $props.SelectSingleNode("/Project/PropertyGroup/Version")
    if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
        throw "Directory.Build.props 中没有 <Version>，无法确定产品版本"
    }
    return $versionNode.InnerText.Trim()
}

function Resolve-DotNet {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $programFilesDotNet = $null
    if (${env:ProgramFiles}) {
        $programFilesDotNet = Join-Path ${env:ProgramFiles} "dotnet\dotnet.exe"
    }
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"),
        $programFilesDotNet
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) {
            return $candidate
        }
    }
    throw "未找到 dotnet。请安装 .NET SDK 10（见 global.json）并将其加入 PATH。"
}

function Invoke-Native {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$ArgumentList,
        [Parameter(Mandatory = $true)][string]$FailureMessage
    )
    & $FilePath @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw "$FailureMessage，退出码: $LASTEXITCODE"
    }
}

function Get-RequiredPublishFiles {
    return @(
        "AgingTool.App.exe",
        "AgingTool.App.dll",
        "AgingTool.Shared.Contracts.dll",
        "AgingTool.Shared.Kernel.dll",
        "AgingTool.Shared.Infrastructure.dll",
        "AgingTool.Modules.Motion.dll",
        "AgingTool.Modules.Recipe.dll",
        "AgingTool.Modules.Aging.dll",
        "AgingTool.Modules.Debug.dll",
        "AgingTool.Modules.History.dll",
        "AgingTool.Modules.Report.dll",
        "AgingTool.Modules.Auth.dll",
        "AgingTool.Modules.Alarm.dll",
        "AgingTool.Modules.Audit.dll",
        "Prism.dll",
        "Prism.Wpf.dll",
        "Prism.DryIoc.Wpf.dll",
        "DryIoc.dll",
        "Microsoft.Xaml.Behaviors.dll",
        "LTSMC.dll",
        "LTDMC.dll",
        "Burnin\Report\BurnInReportTemplate.xlsx",
        "coreclr.dll",
        "hostfxr.dll"
    )
}

function Assert-PublishLayout {
    param(
        [Parameter(Mandatory = $true)][string]$PublishDir,
        [switch]$RequireSelfContained,
        [switch]$AllowLocalData
    )

    if (-not (Test-Path -LiteralPath $PublishDir)) {
        throw "发布目录不存在：$PublishDir"
    }

    foreach ($required in (Get-RequiredPublishFiles)) {
        if (-not $RequireSelfContained -and ($required -eq "coreclr.dll" -or $required -eq "hostfxr.dll")) {
            continue
        }
        $path = Join-Path $PublishDir $required
        if (-not (Test-Path -LiteralPath $path)) {
            throw "发布产物缺少必要文件：$required"
        }
        $item = Get-Item -LiteralPath $path
        if ($item.PSIsContainer -or $item.Length -le 0) {
            throw "发布产物无效或为空：$required"
        }
    }

    $forbidden = @(
        Get-ChildItem -LiteralPath $PublishDir -Recurse -File -ErrorAction SilentlyContinue |
            Where-Object {
                $_.Name -like "AgingTool.Tests.*" -or
                $_.Name -like "AgingTool.Verification.*" -or
                $_.Name -like "*PrismSmoke*"
            }
    )
    if ($forbidden.Count -gt 0) {
        $names = ($forbidden | ForEach-Object { $_.Name }) -join ", "
        throw "发布产物包含测试或验证程序集：$names"
    }

    if (-not $AllowLocalData) {
        $dataDir = Join-Path $PublishDir "Data"
        if (Test-Path -LiteralPath $dataDir) {
            $dataFiles = @(Get-ChildItem -LiteralPath $dataDir -Recurse -File -ErrorAction SilentlyContinue)
            if ($dataFiles.Count -gt 0) {
                throw "发布产物包含本地 Data 数据，不能打进安装包：$dataDir"
            }
        }

        $burnIn = Join-Path $PublishDir "Burnin\Config\BurnIn.json"
        if (Test-Path -LiteralPath $burnIn) {
            throw "发布产物包含本地 BurnIn.json，不能打进安装包：$burnIn"
        }

        $reports = Join-Path $PublishDir "Burnin\Report"
        if (Test-Path -LiteralPath $reports) {
            $generated = @(Get-ChildItem -LiteralPath $reports -File -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -like "BurnInReport_*.xlsx" -or $_.Name -like "OperationLog_*.csv" })
            if ($generated.Count -gt 0) {
                throw "发布产物包含本地报表或导出文件，不能打进安装包"
            }
        }
    }
}

function Assert-PublishedVersion {
    param(
        [Parameter(Mandatory = $true)][string]$PublishDir,
        [Parameter(Mandatory = $true)][string]$Version
    )

    $exePath = Join-Path $PublishDir "AgingTool.App.exe"
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exePath)
    $productVersion = $info.ProductVersion
    $fileVersion = $info.FileVersion
    $matched = $false
    foreach ($candidate in @($productVersion, $fileVersion)) {
        if (-not [string]::IsNullOrWhiteSpace($candidate) -and $candidate.StartsWith($Version, [StringComparison]::Ordinal)) {
            $matched = $true
            break
        }
    }
    if (-not $matched) {
        throw "程序版本 ProductVersion=$productVersion FileVersion=$fileVersion 与 Directory.Build.props 的 $Version 不一致"
    }
}

function Assert-InstallerScript {
    $issPath = Join-Path $PSScriptRoot "installer\AgingTool.iss"
    $islPath = Join-Path $PSScriptRoot "installer\ChineseSimplified.isl"
    $iconPath = Join-Path (Get-RepoRoot) "src\AgingTool.App\Assets\AgingTool.ico"
    if (-not (Test-Path -LiteralPath $issPath)) { throw "未找到安装脚本：$issPath" }
    if (-not (Test-Path -LiteralPath $islPath)) { throw "未找到简体中文语言文件：$islPath" }
    if (-not (Test-Path -LiteralPath $iconPath)) { throw "未找到应用图标：$iconPath" }

    $iss = Get-Content -LiteralPath $issPath -Raw -Encoding UTF8
    $requiredSnippets = @(
        "AppId={{8E9F4A12-3B7D-4C2A-9F11-6A38E2C7B045}",
        "PrivilegesRequired=lowest",
        "AppMutex=Global\AgingTool.App",
        'MessagesFile: "ChineseSimplified.isl"',
        "AgingTool.App.exe",
        "D:\AgingTool",
        "{localappdata}\AgingTool",
        "BurnInReportTemplate.xlsx",
        "SetupIconFile=..\..\src\AgingTool.App\Assets\AgingTool.ico"
    )
    foreach ($snippet in $requiredSnippets) {
        if ($iss.IndexOf($snippet, [StringComparison]::Ordinal) -lt 0) {
            throw "AgingTool.iss 缺少约定内容：$snippet"
        }
    }
    if ($iss.IndexOf("AgingToolPrototype", [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "AgingTool.iss 不得引用仓库外的原型目录"
    }
}

function Remove-DirectoryWithRetry {
    param([Parameter(Mandatory = $true)][string]$Path)
    for ($i = 0; $i -lt 10 -and (Test-Path -LiteralPath $Path); $i++) {
        if ($i -gt 0) { Start-Sleep -Milliseconds 500 }
        Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction SilentlyContinue
    }
}

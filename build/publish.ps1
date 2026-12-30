# publish.ps1 — 自包含 win-x64 发布到 publish\
# 本文件含中文，必须保存为 UTF-8 带 BOM，以便 Windows PowerShell 5.1 正确解析。
# 只使用仓库内路径。不要使用 -p:Platform=x64。
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SelfContained,
    [string]$OutputDir = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

. (Join-Path $PSScriptRoot "packaging-common.ps1")

$root = Get-RepoRoot
$appProject = Join-Path $root "src\AgingTool.App\AgingTool.App.csproj"
$dotnet = Resolve-DotNet
$version = Get-ProductVersion

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $root "publish"
}

Write-Host "=== AgingTool 发布流程 ===" -ForegroundColor Cyan
Write-Host "目标项目: $appProject"
Write-Host "配置模式: $Configuration"
Write-Host "目标平台: $Runtime"
Write-Host "输出目录: $OutputDir"
Write-Host "自包含运行时: $([bool]$SelfContained)"
Write-Host "产品版本: $version"
Write-Host ""

$OutputDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
$parent = [IO.Path]::GetDirectoryName($OutputDir)
if (!$parent -or $root -eq $OutputDir -or $root.StartsWith($OutputDir + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "输出目录不能是磁盘根目录、项目目录或其上级目录：$OutputDir"
}
$leaf = [IO.Path]::GetFileName($OutputDir)
$id = [Guid]::NewGuid().ToString("N")
$stage = Join-Path $parent ".$leaf.staging-$id"
$previous = Join-Path $parent "$leaf.previous-$id"

$selfContainedValue = "false"
if ($SelfContained) { $selfContainedValue = "true" }

# 多文件自包含发布：安装包和验收都要求 Prism / 模块 / 雷赛 DLL 以独立文件出现。
# 不使用 PublishSingleFile，也不传递 -p:Platform=x64。
$publishArgs = @(
    "publish", $appProject,
    "--configuration", $Configuration,
    "--runtime", $Runtime,
    "--self-contained", $selfContainedValue,
    "--output", $stage,
    "--nologo"
)

[IO.Directory]::CreateDirectory($parent) | Out-Null
$lockPath = Join-Path $parent ".$leaf.publish.lock"
$publishLock = [IO.FileStream]::new($lockPath, [IO.FileMode]::CreateNew,
    [IO.FileAccess]::Write, [IO.FileShare]::None, 1, [IO.FileOptions]::DeleteOnClose)
try {
    New-Item -ItemType Directory -Path $stage | Out-Null
    Invoke-Native -FilePath $dotnet -ArgumentList $publishArgs -FailureMessage "发布失败"

    Assert-PublishLayout -PublishDir $stage -RequireSelfContained:$SelfContained
    Assert-PublishedVersion -PublishDir $stage -Version $version

    if ([IO.Directory]::Exists($OutputDir) -and -not (Get-ChildItem -Force -LiteralPath $OutputDir | Select-Object -First 1)) {
        Remove-Item -LiteralPath $OutputDir -Force
    }

    if ([IO.Directory]::Exists($OutputDir)) {
        $old = Get-Item -Force -LiteralPath $OutputDir
        if ($old.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "输出目录为链接：$OutputDir" }
        $existingItems = @(Get-ChildItem -Force -LiteralPath $OutputDir)
        $hasExe = [IO.File]::Exists((Join-Path $OutputDir "AgingTool.App.exe"))
        $hasInstallerOnly = ($existingItems.Count -eq 1 -and $existingItems[0].PSIsContainer -and $existingItems[0].Name -eq "installer")
        if ($existingItems.Count -gt 0 -and -not $hasExe -and -not $hasInstallerOnly) {
            throw "输出目录已有其他文件，请指定独立的打包目录：$OutputDir"
        }
        [IO.Directory]::Move($OutputDir, $previous)
        try {
            foreach ($dir in @("Data", "Burnin")) {
                $source = Join-Path $previous $dir
                if ([IO.Directory]::Exists($source)) {
                    Copy-Item -LiteralPath $source -Destination $stage -Recurse -Force
                }
            }
            $installerDir = Join-Path $previous "installer"
            if ([IO.Directory]::Exists($installerDir)) {
                Copy-Item -LiteralPath $installerDir -Destination $stage -Recurse -Force
            }
            $templateSource = Join-Path $root "src\Modules\Report\Templates\BurnInReportTemplate.xlsx"
            $templateDest = Join-Path $stage "Burnin\Report\BurnInReportTemplate.xlsx"
            if (Test-Path -LiteralPath $templateSource) {
                [IO.Directory]::CreateDirectory((Join-Path $stage "Burnin\Report")) | Out-Null
                Copy-Item -LiteralPath $templateSource -Destination $templateDest -Force
            }
            [IO.Directory]::Move($stage, $OutputDir)
        } catch {
            if ([IO.Directory]::Exists($OutputDir)) {
                Remove-DirectoryWithRetry -Path $OutputDir
            }
            [IO.Directory]::Move($previous, $OutputDir)
            throw
        }
        Write-Host "上一版包保存在 $previous"
    } else {
        [IO.Directory]::Move($stage, $OutputDir)
    }
} finally {
    $publishLock.Dispose()
    if ([IO.Directory]::Exists($stage)) {
        $temporary = Get-Item -Force -LiteralPath $stage
        if ($temporary.Parent.FullName -eq $parent -and $temporary.Name -eq ".$leaf.staging-$id" -and
            !($temporary.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $temporary.FullName -Force -Recurse
        }
    }
}

Write-Host ""
Write-Host "=== 发布成功！产物已输出至: $OutputDir ===" -ForegroundColor Green

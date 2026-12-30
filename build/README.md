# 构建与安装包

本目录脚本只使用仓库内路径。产品版本只来自根目录 `Directory.Build.props` 的 `<Version>`（当前 3.1.0），程序和安装包共用这一处。

## 环境

- Windows x64
- .NET SDK 10（见 `global.json`）
- Windows 自带的 PowerShell 5.1 即可，不必安装 PowerShell 7 或 Inno Setup
- Inno Setup 6 命令行编译器在 `build/installer/inno/`，许可证见该目录 `license.txt`

含中文的 `.ps1` 保存为 UTF-8 带 BOM，否则中文 Windows 上的 PowerShell 5.1 可能按系统代码页解析失败。

## 常用命令

在仓库根目录执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\publish.ps1 -Configuration Release -SelfContained
powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1
```

也可以双击 `build\生成安装包.bat`。`package.ps1` 会依次执行 Release 测试、自包含 `win-x64` 发布，并调用内置 `ISCC.exe`，生成 `publish\installer\AgingTool_Setup_x64.exe`。

不要使用 `-p:Platform=x64`。发布和打包命令已经指定 `-c Release` 与 `-r win-x64`。

## 发布内容

自包含发布是多文件布局，产物中必须包含：

- `AgingTool.App.exe`（与原软件相同的主程序名，便于覆盖升级）
- Prism 程序集（`Prism.dll`、`Prism.Wpf.dll`、`Prism.DryIoc.Wpf.dll` 等）
- 全部 `AgingTool.Modules.*.dll` 与 Shared 程序集
- 雷赛 `LTSMC.dll`、`LTDMC.dll`（来自仓库 `lib/`）
- 报表模板 `Burnin\Report\BurnInReportTemplate.xlsx`

缺少上述任一文件时，发布或打包失败。测试程序集、验证程序集和本地 `Data\` / `BurnIn.json` 不会打进安装包。`publish/` 是构建输出，不要提交。

## 安装与升级

- 安装包：`AgingTool_Setup_x64.exe`
- AppId：`{{8E9F4A12-3B7D-4C2A-9F11-6A38E2C7B045}}`
- 默认目录：有 D 盘时为 `D:\AgingTool`，否则为 `{localappdata}\AgingTool`
- `PrivilegesRequired=lowest`，简体中文向导，使用应用图标
- 互斥：`Global\AgingTool.App`（程序运行中时安装程序会提示关闭）
- 程序从安装目录读取 `Data\`、`Burnin\Config\BurnIn.json` 和 `Burnin\Report\BurnInReportTemplate.xlsx`
- 覆盖升级保留 `Data\` 与 `Burnin\`（含 `BurnIn.json`、历史和已生成报表），并更新 `BurnInReportTemplate.xlsx`

静默安装示例：

```powershell
publish\installer\AgingTool_Setup_x64.exe /VERYSILENT /NORESTART /SUPPRESSMSGBOXES
```

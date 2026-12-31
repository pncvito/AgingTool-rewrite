# AgingTool

AgingTool 重写（.NET 10、WPF、Prism.DryIoc 8.1.97）。本仓库是工业老化/运控软件的完整重写，行为对齐原程序，除非规格另有说明。产品版本为 3.1.0。

- 行为：`docs/SPEC.md`
- 结构：`docs/ARCH.md`
- 任务：`docs/TASKS.md`
- 权限与导航验收：`docs/T29-ACCEPTANCE.md`
- 兼容性验收：`docs/T31-COMPATIBILITY.md`
- T0 验证记录：`docs/T0-VERIFICATION.md`

## 构建

需要 .NET SDK 10.0.100 或更高（见 `global.json`，`rollForward: major`）。产品目标是 Windows x64。

```powershell
dotnet build AgingTool.slnx -c Debug
dotnet test tests/Unit/AgingTool.Tests.Unit.csproj -c Debug
dotnet test tests/Wpf/AgingTool.Tests.Wpf.csproj -c Debug
dotnet test tests/Integration/AgingTool.Tests.Integration.csproj -c Debug
powershell -NoProfile -ExecutionPolicy Bypass -File build/build.ps1 -Configuration Release
```

不要使用 `-p:Platform=x64`。

## 发布与安装包

自包含发布与安装包见 `build/README.md`。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build/package.ps1
```

`build/package.ps1` 产出 `publish\installer\AgingTool_Setup_x64.exe`，版本 3.1.0。

`src/AgingTool.App` 是 WPF 外壳。非 WPF 的类库目标框架是 `net10.0`。雷赛 DLL 在 `lib/`。Prism 8.1.97 的最小启动验证在 `verification/PrismSmoke`，需要在 Windows 上运行。

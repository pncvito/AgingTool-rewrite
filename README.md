# AgingTool

AgingTool 重写（.NET 10、WPF、Prism.DryIoc 8.1.97）。本仓库目前是 T0 解决方案骨架，没有业务实现。

- 行为：`docs/SPEC.md`
- 结构：`docs/ARCH.md`
- 任务：`docs/TASKS.md`
- T0 验证记录：`docs/T0-VERIFICATION.md`

## 构建

需要 .NET SDK 10.0.100 或更高（见 `global.json`，`rollForward: major`）。产品目标是 Windows x64。

```powershell
dotnet build AgingTool.slnx
powershell -NoProfile -ExecutionPolicy Bypass -File build/build.ps1 -Configuration Release
```

自包含发布与安装包见 `build/README.md`。不要使用 `-p:Platform=x64`。

`src/AgingTool.App` 是 WPF 外壳。非 WPF 的类库目标框架是 `net10.0`。雷赛 DLL 在 `lib/`。Prism 8.1.97 的最小启动验证在 `verification/PrismSmoke`，需要在 Windows 上运行。

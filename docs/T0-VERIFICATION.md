# T0 验证记录（Prism 8.1.97 + .NET 10）

记录日期：2026-12-15。环境：Ubuntu 24.04 x64，不是 Windows。SDK：`dotnet --version` = **10.0.405**（满足 `global.json` 的 10.0.100，`rollForward: major`）。

最小验证工程不在产品工程里：

- `verification/PrismSmoke.Module`：`net10.0` 类库，直接引用 Prism.Core 8.1.97，实现一个 `Prism.Modularity.IModule`。
- `verification/PrismSmoke`：`net10.0-windows` WPF，直接引用 Prism.DryIoc 8.1.97。`App` 继承 `Prism.DryIoc.PrismApplication`，用 `IModuleCatalog.AddModule<SmokeModule>()` 加载上面的模块，再对 `Prism.Regions` 里的 `ContentRegion` 调用 `RequestNavigate`。

在 Windows 上复现运行：

```powershell
dotnet run --project verification/PrismSmoke -p:Platform=x64 -- prism-smoke-result.txt
```

成功时进程退出码为 0，结果文件第一行是 `PASS module=True navigation=True region=ContentRegion view=SmokeView`。

## dotnet build

命令：`dotnet build AgingTool.slnx`

```
  Determining projects to restore...
  All projects are up-to-date for restore.
  AgingTool.Shared.Contracts -> /workspace/src/Shared/Contracts/bin/x64/Debug/net10.0/AgingTool.Shared.Contracts.dll
  AgingTool.Verification.PrismSmoke.Module -> /workspace/verification/PrismSmoke.Module/bin/x64/Debug/net10.0/AgingTool.Verification.PrismSmoke.Module.dll
  AgingTool.Shared.Infrastructure -> /workspace/src/Shared/Infrastructure/bin/x64/Debug/net10.0/AgingTool.Shared.Infrastructure.dll
  AgingTool.Shared.Kernel -> /workspace/src/Shared/Kernel/bin/x64/Debug/net10.0/AgingTool.Shared.Kernel.dll
  AgingTool.Modules.Aging -> /workspace/src/Modules/Aging/bin/x64/Debug/net10.0/AgingTool.Modules.Aging.dll
  AgingTool.Modules.Recipe -> /workspace/src/Modules/Recipe/bin/x64/Debug/net10.0/AgingTool.Modules.Recipe.dll
  AgingTool.Modules.Report -> /workspace/src/Modules/Report/bin/x64/Debug/net10.0/AgingTool.Modules.Report.dll
  AgingTool.Modules.History -> /workspace/src/Modules/History/bin/x64/Debug/net10.0/AgingTool.Modules.History.dll
  AgingTool.Modules.Motion -> /workspace/src/Modules/Motion/bin/x64/Debug/net10.0/AgingTool.Modules.Motion.dll
  AgingTool.Modules.Auth -> /workspace/src/Modules/Auth/bin/x64/Debug/net10.0/AgingTool.Modules.Auth.dll
  AgingTool.Modules.Audit -> /workspace/src/Modules/Audit/bin/x64/Debug/net10.0/AgingTool.Modules.Audit.dll
  AgingTool.Modules.Alarm -> /workspace/src/Modules/Alarm/bin/x64/Debug/net10.0/AgingTool.Modules.Alarm.dll
  AgingTool.Modules.Debug -> /workspace/src/Modules/Debug/bin/x64/Debug/net10.0/AgingTool.Modules.Debug.dll
  AgingTool.Tests.Integration -> /workspace/tests/Integration/bin/x64/Debug/net10.0/AgingTool.Tests.Integration.dll
  AgingTool.Verification.PrismSmoke -> /workspace/verification/PrismSmoke/bin/x64/Debug/net10.0-windows/AgingTool.Verification.PrismSmoke.dll
  AgingTool.Tests.Unit -> /workspace/tests/Unit/bin/x64/Debug/net10.0/AgingTool.Tests.Unit.dll
  AgingTool.App -> /workspace/src/AgingTool.App/bin/x64/Debug/net10.0-windows/AgingTool.App.dll
  AgingTool.Tests.Wpf -> /workspace/tests/Wpf/bin/x64/Debug/net10.0-windows/AgingTool.Tests.Wpf.dll

Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:01.70
```

退出码 0。编译通过的部分：

- `src/AgingTool.App` 与 `tests/Wpf`、`verification/PrismSmoke` 都是 `net10.0-windows` WPF，直接引用 Prism.DryIoc 8.1.97。
- `verification/PrismSmoke` 的代码能编译：`PrismApplication`、一个 `IModule`、一次 `Prism.Regions` 导航。
- `verification/PrismSmoke.Module`、`Shared.Kernel` 和全部 `Modules.*` 都是 `net10.0`，直接引用 Prism.Core 8.1.97。

## 运行（PrismApplication / 模块 / Region 导航）

命令：

```
dotnet run --project verification/PrismSmoke/AgingTool.Verification.PrismSmoke.csproj -p:Platform=x64 --no-restore -- /tmp/prism-smoke-result.txt
```

实际输出：

```
You must install or update .NET to run this application.

App: /workspace/verification/PrismSmoke/bin/x64/Debug/net10.0-windows/AgingTool.Verification.PrismSmoke
Architecture: x64
Framework: 'Microsoft.WindowsDesktop.App', version '10.0.0' (x64)
.NET location: /home/ubuntu/.dotnet

No frameworks were found.

Learn more:
https://aka.ms/dotnet/app-launch-failed

To install missing framework, download:
https://aka.ms/dotnet-core-applaunch?framework=Microsoft.WindowsDesktop.App&framework_version=10.0.0&arch=x64&rid=linux-x64&os=ubuntu.24.04
```

退出码 **150**。直接执行该 apphost，输出相同，退出码也是 150。

这台机器只有 `Microsoft.NETCore.App` 和 `Microsoft.AspNetCore.App`，没有 `Microsoft.WindowsDesktop.App`。该运行时没有 Linux 版本，本环境也没有 Wine 或 Windows 机器。因此 **没有启动 `PrismApplication`，没有加载模块，也没有执行 Region 导航。** 编译通过不能当成运行通过。

## System.Configuration.ConfigurationManager

还原和 `dotnet build` 都没有报告缺少 `System.Configuration.ConfigurationManager`。没有额外引用这个包。

`verification/PrismSmoke` 的 `obj/project.assets.json` 里，这个名字只出现在框架自带包的 `packagesToPrune` 列表中（`System.Configuration.ConfigurationManager`: `(,9.0.32767]`），不是已还原的 NuGet 包。`deps.json` 的依赖里也没有它。编译 WPF 时使用的 `Microsoft.WindowsDesktop.App.Ref` 10.0.16 引用程序集包含 `System.Configuration.ConfigurationManager.dll`。

运行没有真正进入 Prism，所以 **不能确认** 运行到配置文件模块目录之外的路径时会不会在 Windows 上抛出找不到该程序集。按 ARCH §1.2.1 第 6 条，只有在出现这个错误时才显式引用 10.0.x。这次没有出现，所以没有加。

## dotnet list package --include-transitive

命令：`dotnet list AgingTool.slnx package --include-transitive`

直接引用里没有 CommunityToolkit.Mvvm，也没有 Microsoft.Extensions.Hosting。Prism 相关解析版本：

| 工程 | 直接引用 | 传递依赖 |
|------|----------|----------|
| AgingTool.App、AgingTool.Tests.Wpf、AgingTool.Verification.PrismSmoke | Prism.DryIoc 8.1.97 | DryIoc.dll 4.7.7、Microsoft.Xaml.Behaviors.Wpf 1.1.31、Prism.Core 8.1.97、Prism.Wpf 8.1.97 |
| Shared.Kernel、九个 Modules.*、PrismSmoke.Module | Prism.Core 8.1.97 | 无 |
| Tests.Unit、Tests.Integration | 无 | Prism.Core 8.1.97（来自被引用的模块） |
| Shared.Contracts、Shared.Infrastructure | 无 | 无 |

与 ARCH §1.2.1 的预期一致：Prism.Wpf 8.1.97、DryIoc.dll 4.7.7、Microsoft.Xaml.Behaviors.Wpf 1.1.31。

## dotnet test

命令：`dotnet test AgingTool.slnx`

```
  Determining projects to restore...
  All projects are up-to-date for restore.
```

退出码 0。Unit / Integration / Wpf 目前是空类库，没有 Microsoft.NET.Test.Sdk，所以没有执行任何测试。测试适配器留给 T3。

## 供应商文件

45 个文件与输入归档逐字节一致（SHA-256）：`lib/` 2 个 DLL，`src/AgingTool.App/Assets/` 2 个图标，`build/installer/inno/` 41 个 Inno 文件。`docs/SPEC.md`、`docs/ARCH.md`、`docs/TASKS.md` 与修订 3 原文一致。构建脚本只使用仓库内路径，不读取 `D:\AgingToolPrototype`。

## 另一次 Windows 运行（报告结果）

本节是追加记录。上面各节是 Ubuntu 24.04 上的原始记录，保持原样。

这些 Windows 结果来自另一次、在 Windows 机器上对提交 `768aa2fbd19ed271e59f033aa134516ef07f5b84` 的临时检出。那次检出没有修改仓库，也没有推送。命令不是在写本文档的 Linux 环境里执行的。

那台 Windows 机器没有安装 .NET 10 SDK。`global.json` 允许 `rollForward: major`，因此那次构建使用 SDK **11.0.101**。输出的目标框架仍是 `net10.0` / `net10.0-windows`。

报告的结果：

- `dotnet build AgingTool.slnx` 成功，0 个警告，0 个错误。
- `dotnet run --project verification/PrismSmoke -p:Platform=x64 --no-build -- prism-smoke-result.txt` 退出码为 0。控制台输出和结果文件第一行都是 `PASS module=True navigation=True region=ContentRegion view=SmokeView`。
- 这次运行没有报告缺少 `System.Configuration.ConfigurationManager`。
- 依赖版本与上文已经记录的版本一致（Prism.DryIoc / Prism.Wpf / Prism.Core 8.1.97，DryIoc.dll 4.7.7，Microsoft.Xaml.Behaviors.Wpf 1.1.31）。

# AgingTool 重写技术方案（ARCH）

> **文档用途**：指导新仓库从零实现 AgingTool 的技术选型、模块划分、数据契约、接口、安全、测试与发布。  
> **依据**：`/workspace/agingtool-rewrite/docs/SPEC.md`（2026-12-14 定稿，§9 已确认，含第 13 条 Prism 决定）；行为参考 `/workspace/agingtool-reference/`（本地 main `d8a5cf7`）。  
> **约束**：不复用旧仓库源码；对外行为与文件契约与 SPEC 对齐；优先简单、可维护。  
> **本文档版本**：2026-12-14（修订 3：按 Vito 对 D9 的决定改用 MIT 许可的 Prism 8.1.97，D10 确认用 DryIoc；修订 2 为 Prism 决定及 D1–D3 结论）  
> **与 SPEC §9 关系**：以 Vito 已确认的结论为准（见下文「已确认决定」）。SPEC §6「架构与技术栈」中提到的现网技术栈（CommunityToolkit.Mvvm、Microsoft.Extensions.Hosting / DI）描述的是**参考软件**的现状；重写按 SPEC §9 第 13 条改用 Prism，SPEC 同时写明不规定实现细节，因此不算行为冲突。

---

## 0. 已确认决定（来自 SPEC §9 / Vito）

| # | 决定 | 影响 |
|---|------|------|
| 1 | 保留引擎暂停 API；界面不加暂停按钮 | 状态机含 `Paused`；物理启动按钮仅 Resume |
| 2 | UI = WPF + MahApps.Metro（Light.Blue，强调色 #0B63CE） | App 工程用 WPF；IconPacks.Material 停在 4.x |
| 3 | 锁定 .NET 10（`net10.0-windows` / x64） | `global.json` SDK ≥ 10.0.100，`rollForward: major` |
| 4 | 产品版本沿用 3.x；安装包 AppId `{{8E9F4A12-3B7D-4C2A-9F11-6A38E2C7B045}}` | 覆盖升级；`Directory.Build.props` 单一版本源 |
| 5 | 雷赛 DLL、`AgingTool.ico`、Inno 从原项目 `D:\AgingToolPrototype` 取得 | 来源 |
| 6 | DryRun / 仅文件字段：只允许手改 JSON，无高级设置页 | Recipe UI 合并保存时原样保留这些字段 |
| 7 | 物理启动按钮：仅 Paused 时继续，不能从 Idle 启动 | SafetyMonitor 行为 |
| 8 | 多机台：手改 `Data\hardware.json` 后重启；界面不做切换 | Motion 启动解析一次 |
| 9 | 真机验收项留到测试阶段再定 | 见「测试策略」与末尾待定问题 |
| 10 | 操作员可开始/停止老化 | Permission.StartAging 全登录用户 |
| 11 | 不做远程监控 / 多语言 / 数据库 / 生产仿真 | Out of Scope 与 SPEC §3.2 一致 |
| 12 | 行为基准：参考树 main `d8a5cf7` | 验收以 SPEC FR/AC 为准 |
| 13 | **MVVM、依赖注入与模块化改用 Prism**（SPEC §9 第 13 条，Vito 已确认，2026-12-14） | 替换原方案中的 CommunityToolkit.Mvvm 与 Microsoft.Extensions.Hosting / DI；见 §1.2、§1.3、§2 |
| 14 | **仓库 `pncvito/AgingTool-rewrite`**（GitHub @pncvito 下的公开仓库，所有者于 2026-12-15 将仓库改为公开；原 D1，Vito 已确认） | T0 在此仓库中初始化 |
| 15 | **首发版本号 3.1.0**（原 D2，Vito 已确认） | `Directory.Build.props` `<Version>3.1.0</Version>`；AppId 不变，仍可覆盖升级 |
| 16 | **雷赛 DLL、图标和 Inno 编译器纳入新仓库**（原 D3，Vito 已确认） | 仓库内 `lib/`（`LTSMC.dll`、`LTDMC.dll`）、App 图标资源、`build/installer/inno/`；构建不再依赖 `D:\AgingToolPrototype`。当前已暂存于 `/workspace/agingtool-rewrite/vendor/`，待提交进仓库 |
| 17 | **Prism 版本：改用 MIT 许可的 Prism 8.1.97，不用 Prism 9**（原 D9，Vito 已确认，2026-12-14；SPEC §9 第 13 条已同步写明） | 包为 Prism.DryIoc 8.1.97；见 §1.2、§1.2.1、§1.2.2 |
| 18 | **DI 容器用 DryIoc**（原 D10，Vito 已确认按建议执行） | Prism 8 有 DryIoc 版本（Prism.DryIoc 8.1.97），前提成立；见 §1.3.1 |

---

## 1. 技术选型及理由

### 1.1 平台与语言

| 选型 | 版本（对齐参考现网） | 理由 |
|------|----------------------|------|
| .NET | 10（LTS），TFM `net10.0-windows`，x64 | SPEC §8.2 / §9；工业机台 Windows；自包含发布可不预装运行时 |
| C# | `LangVersion` latest，`Nullable` enable | 与现网一致；严格空引用降低现场故障 |
| 警告策略 | `TreatWarningsAsErrors=true` | SPEC §8.3；零警告门禁 |

### 1.2 UI 与 MVVM

| 选型 | 版本 | 理由 |
|------|------|------|
| WPF | 随 .NET 10 | 已锁定；适合工业桌面、本地硬件长连接 |
| MahApps.Metro | **2.4.11** | 现网版本；浅色 `Light.Blue` |
| MahApps.Metro.IconPacks.Material | **4.11.0**（有意不升 5.x/6.x） | 5.x 起图标控件与 XAML 破坏性变化；SPEC/参考明确停在 4.x |
| **Prism.DryIoc** | **8.1.97**（MIT） | Vito 已确认改用 Prism 做 MVVM、依赖注入和模块化，并确认改用 Prism 8.1.97、不用 Prism 9（§0 #17）；该包带入 Prism.Wpf 8.1.97 与 DryIoc.dll 4.7.7。**不再使用 CommunityToolkit.Mvvm** |
| Prism.Core（传递） | 8.1.97 | 由 Prism.Wpf 带入；`Modules.*` 与 `Shared.Kernel` 只直接引用它，使用 `BindableBase`（如需要）、`IEventAggregator`、`Prism.Modularity.IModule`、`IContainerRegistry` |

Prism MVVM 用法约定：
- ViewModel 继承 `Prism.Mvvm.BindableBase`（`SetProperty` / `RaisePropertyChanged`），命令用 `Prism.Commands.DelegateCommand` / `DelegateCommand<T>`（**没有源生成器**，属性与命令手写，写法统一）。**Prism 8 没有 Prism 9 的 `AsyncDelegateCommand`**（已对照包内文档确认），异步操作写成返回 `Task` 的方法，由 `DelegateCommand` 调用。Prism 8 的 `DelegateCommand` 只接受 `Action` / `Action<T>`，传入异步 lambda 时相当于 `async void`，其中抛出的异常无法由调用方捕获，因此异步方法内部必须自行用 `try/catch` 捕获异常并提示；执行期间用标志位禁止重复执行（执行开始时禁用命令，`finally` 中恢复）。
- View 与 ViewModel 的关联用 `Prism.Mvvm.ViewModelLocator` 的默认约定（View 上 `prism:ViewModelLocator.AutoWireViewModel="True"`），或由容器解析后显式赋值；页面呈现保持 SPEC §5.2 所说的 ViewModel 驱动方式。
- 确认框、提示框继续用 App 层的 Dialogs 服务（默认按钮「否」，SPEC FR-39），**不改用 Prism 的 `IDialogService`**（Prism 8 中位于 `Prism.Services.Dialogs` 命名空间），避免改变默认按钮与 MahApps 外观；这是架构建议，行为以 SPEC 为准。

配色约定：Styles 覆盖强调色为 **#0B63CE**；白色导航栏、蓝色标题栏；页面只引用画刷键，不写裸颜色值（对齐 AGENTS.md / SPEC FR-38）。

#### 1.2.1 Prism 8.1.97 版本、依赖、许可证与 .NET 10 / WPF 兼容性核实（核实日期：2026-12-14）

核实方法：从 NuGet 实际下载各包（`.nupkg`），查看包内 nuspec、LICENSE 和 `lib/` 目录；类型与命名空间对照包内 XML 文档。**没有做编译验证**（本次只改文档，未建工程，本机没有安装 .NET SDK）。

| 包 | 版本 | 与本项目的关系 | 包内目标框架（lib 目录） | 许可证 | 来源 |
|----|------|----------------|--------------------------|--------|------|
| **Prism.DryIoc** | **8.1.97** | App 直接引用 | net461、net47、netcoreapp3.1、net5.0-windows7.0 | MIT | https://www.nuget.org/packages/Prism.DryIoc/8.1.97 ；nuspec：https://api.nuget.org/v3-flatcontainer/prism.dryioc/8.1.97/prism.dryioc.nuspec |
| Prism.Wpf | 8.1.97 | 由 Prism.DryIoc 带入 | net461、net47、netcoreapp3.1、net5.0-windows7.0；依赖 Prism.Core 8.1.97、Microsoft.Xaml.Behaviors.Wpf 1.1.31 | MIT | https://api.nuget.org/v3-flatcontainer/prism.wpf/8.1.97/prism.wpf.nuspec |
| Prism.Core | 8.1.97 | 由 Prism.Wpf 带入；`Modules.*`、`Shared.Kernel` 直接引用 | net461、net47、net5.0、netstandard2.0；nuspec 只在 net461 组声明依赖 System.ValueTuple 4.5.0 | MIT | https://api.nuget.org/v3-flatcontainer/prism.core/8.1.97/prism.core.nuspec |
| DryIoc.dll | 4.7.7 | 由 Prism.DryIoc 带入 | net35、net40、net45、netstandard1.0、netstandard1.3、netstandard2.0 等 | MIT | https://api.nuget.org/v3-flatcontainer/dryioc.dll/4.7.7/dryioc.dll.4.7.7.nuspec |
| Microsoft.Xaml.Behaviors.Wpf | 1.1.31 | 由 Prism.Wpf 带入 | net45、netcoreapp3.1、net5.0-windows7.0 | MIT | https://api.nuget.org/v3-flatcontainer/microsoft.xaml.behaviors.wpf/1.1.31/microsoft.xaml.behaviors.wpf.1.1.31.nuspec |
| Prism.Unity（不采用） | 8.1.97 | 仅用于确认 Prism 8 的容器选择 | 依赖 Prism.Wpf 8.1.97、Unity.Container 5.11.11 | MIT | https://api.nuget.org/v3-flatcontainer/prism.unity/8.1.97/prism.unity.nuspec |

核实结论：
1. **Prism 8 有 DryIoc 容器包**：包名就是 **Prism.DryIoc**，8.1.97 已在 NuGet 列出（2021-05-24 发布，UTC）。Prism 8 没有 Prism 9 那样单独的 `Prism.Container.*` 适配包，容器适配代码在 `Prism.DryIoc.Wpf.dll` 内（含 `Prism.DryIoc.DryIocContainerExtension`）。
2. **许可证是 MIT**：Prism.DryIoc、Prism.Wpf、Prism.Core、Prism.Unity 8.1.97 包内 LICENSE 开头均为 “The MIT License (MIT)”“Copyright (c) .NET Foundation”；nuspec 中 `requireLicenseAcceptance=false`。DryIoc.dll 4.7.7 与 Microsoft.Xaml.Behaviors.Wpf 1.1.31 的 nuspec 声明 `license type="expression">MIT`。
3. **8.1.97 是 8.x 的最后一个稳定版**（NuGet 注册信息：https://api.nuget.org/v3/registration5-gz-semver2/prism.dryioc/index.json ）。
4. **目标框架**：WPF 相关包最高为 `net5.0-windows7.0`（另有 netcoreapp3.1）；Prism.Core 最高为 net5.0 / netstandard2.0。**没有针对 .NET 10 的目标框架，官方也没有针对 Prism 8 的 .NET 10 支持声明。**
5. **兼容性判断**：.NET 应用可以引用为更早 .NET 版本或 .NET Standard 编译的库，`net10.0-windows` 工程引用 `net5.0-windows7.0`、`netcoreapp3.1`、`netstandard2.0` 的程序集属于这种情况，因此预计可以编译和运行；但**尚未编译验证**。
6. **传递依赖注意**：Prism.Wpf 8.1.97 的 `net5.0-windows7.0` 程序集引用了 `System.Configuration.ConfigurationManager`（用于配置文件模块目录），但 nuspec **没有**声明这个依赖。本方案不用配置文件模块目录；若 T0 验证时出现缺少该程序集的编译或运行错误，再显式引用 `System.Configuration.ConfigurationManager`（10.0.x，含 net10.0 目标框架：https://api.nuget.org/v3-flatcontainer/system.configuration.configurationmanager/10.0.0/system.configuration.configurationmanager.10.0.0.nuspec ）。
7. **Prism 8 不引用 Microsoft.Extensions.***：检查 Prism.Core、Prism.Wpf、Prism.DryIoc 8.1.97 的程序集，均未发现对 Microsoft.Extensions 的引用。因此修订 2 中「Microsoft.Extensions.DependencyInjection 作为 Prism 传递依赖存在」的说法对 Prism 8 不成立。
8. **处理建议**：在 T0 做针对 **Prism 8.1.97 + .NET 10** 的最小验证（见 TASKS T0）。验证不通过时停下并报告，不擅自改回 Prism 9、降级 .NET 或换库。

#### 1.2.2 Prism 8 与 Prism 9 的 API 差别（对照包内 XML 文档，2026-12-14）

| 方案中用到的机制 | Prism 9.0.537 | Prism 8.1.97 | 本方案处理 |
|------------------|---------------|--------------|------------|
| 应用基类 | `Prism.DryIoc.PrismApplication` | 同名，存在 | 不变 |
| 模块接口 | `Prism.Modularity.IModule`（`RegisterTypes(IContainerRegistry)`、`OnInitialized(IContainerProvider)`） | 同名、同签名 | 不变 |
| 模块目录 | `ModuleCatalog` / `IModuleCatalog.AddModule<T>()`；`DirectoryModuleCatalog`、`ConfigurationModuleCatalog` | 同样存在 | 不变：代码目录显式登记 |
| 容器接口 | `Prism.Ioc.IContainerRegistry` / `IContainerProvider` | 同样存在（Prism 8 另有 `ContainerLocator`，本方案不用） | 不变 |
| 事件聚合器 | `Prism.Events.IEventAggregator`、`PubSubEvent<T>`、`ThreadOption.PublisherThread` / `UIThread`；`Subscribe` 有 `keepSubscriberReferenceAlive` 参数 | 同样存在，签名一致 | 不变 |
| Region 与导航 | 命名空间 **`Prism.Navigation.Regions`**（部分导航类型在 `Prism.Navigation`） | 命名空间 **`Prism.Regions`**（`IRegionManager`、`RegionManager.RegionName` 附加属性、`INavigationAware`） | 改为 `Prism.Regions`；`RequestNavigate`、`OnNavigatedTo` / `OnNavigatedFrom` 用法相同 |
| ViewModelLocator | `Prism.Mvvm.ViewModelLocator.AutoWireViewModel` | 同名，存在 | 不变 |
| BindableBase | `Prism.Mvvm.BindableBase` | 同名，存在 | 不变 |
| 命令 | `DelegateCommand`，另有 `AsyncDelegateCommand`；`DelegateCommand` 另有 `Catch` 方法 | 只有 `DelegateCommand` / `DelegateCommand<T>`，**没有 `AsyncDelegateCommand`，也没有 `Catch`** | 异步命令改用 `DelegateCommand` 包装返回 `Task` 的方法，异常在方法内部捕获（§1.2） |
| 对话框 | `Prism.Dialogs.IDialogService` | `Prism.Services.Dialogs.IDialogService` | 本方案不用 Prism 对话框，无影响 |
| 后台服务 | 无托管机制 | 无托管机制 | 不变：Kernel `IBackgroundService` + 编排器 |

### 1.3 依赖注入、模块化、日志、报表、测试

| 选型 | 版本 | 理由 |
|------|------|------|
| **Prism 容器（DryIoc）** | Prism.DryIoc 8.1.97 → DryIoc.dll 4.7.7（Vito 已确认用 DryIoc，§0 #18） | 替代 Microsoft.Extensions.DependencyInjection；模块注册用 `IContainerRegistry`，解析用 `IContainerProvider` |
| Microsoft.Extensions.Hosting | **不再使用** | 应用生命周期改由 Prism 的 `PrismApplication` 管理（见 §2.6） |
| Microsoft.Extensions.DependencyInjection | **不使用** | 依赖注入由 Prism 容器（DryIoc）承担。Prism 8.1.97 的程序集不引用 Microsoft.Extensions.*（§1.2.1 第 7 条）；若其他库间接带入，也只是传递依赖，业务代码不直接使用 |
| Serilog + Serilog.Sinks.File | **4.4.2 / 8.0.0** | `Data/Logs/` 按天 + 50MB 滚动，最多 30 文件；Information 级。直接用 `LoggerConfiguration` 配置静态 `Log.Logger`，**不再使用 Serilog.Extensions.Hosting** |
| ClosedXML | **0.105.1** | Excel 报表；大精度页配合流式追加（见 Report 模块） |
| System.IO.Packaging | **10.0.x** 显式引用 | 规避 ClosedXML 传递依赖旧版 CVE |
| xUnit v2 + NSubstitute | **2.9.3 / 5.3.0** | 有意不升 xUnit v3 / NSubstitute 6.x（与现网一致，降低迁移噪音） |
| Microsoft.NET.Test.Sdk / VS runner / coverlet | 现网 18.13.0 / 3.1.5 / 6.0.4 | 对齐即可 |

#### 1.3.1 DI 容器：DryIoc（已确认）

Vito 已确认按建议使用 DryIoc，前提是 Prism 8 有 DryIoc 版本。**Prism 8 有**：Prism.DryIoc 8.1.97（§1.2.1 第 1 条），前提成立。

| 比较项 | Prism.DryIoc 8.1.97（DryIoc） | Prism.Unity 8.1.97（Unity，不采用） |
|--------|-------------------------------|--------------------------------------|
| 带入的容器库 | DryIoc.dll 4.7.7 | Unity.Container 5.11.11 |
| 容器库的目标框架 | netstandard2.0 等 | 最高 netcoreapp3.0 / netstandard2.0 |
| 对业务代码的影响 | 无：业务代码只依赖 Prism 的 `IContainerRegistry` / `IContainerProvider` | 同左 |

理由：两者对业务代码的接口相同；DryIoc 容器库有 netstandard2.0 程序集；Prism 的容器差异被 `IContainerRegistry` 隔离，DryIoc 类型不会泄漏到模块代码中。在 .NET 10 上的实际运行要靠 T0 的最小验证确认。

### 1.4 运动控制

- 真机：雷赛 **BAC632E / SMC300** → `LTSMC.dll`；**EMC5000E** → `LTDMC.dll`。  
- 生产代码**无仿真适配器**；仿真仅测试工程替身（SPEC §3.2）。  
- 所有驱动调用**串行化**（单队列/锁），避免板卡竞态（SPEC §8.4）。  
- P/Invoke 声明须与现场插件语义一致；DLL 二进制从原项目 `D:\AgingToolPrototype` 取得并**纳入新仓库 `lib/`**（已确认决定 #16）。

### 1.5 不选的方案（刻意排除）

| 排除 | 理由 |
|------|------|
| Avalonia / WinUI / 重写为 Web | §9 锁定 WPF |
| CommunityToolkit.Mvvm | Vito 已确认改用 Prism（§0 #13） |
| Microsoft.Extensions.Hosting / 直接使用 Microsoft.Extensions.DependencyInjection 作为组合方案 | 同上（§1.3） |
| Prism.Unity | 已确认用 DryIoc（§0 #18，§1.3.1） |
| Prism 9 | Vito 已确认改用 MIT 许可的 Prism 8.1.97（§0 #17） |
| EF / SQLite / 其它 DB | 数据契约为本地 JSON；升级兼容现场文件 |
| 生产内嵌 Web API / 远程监控 | 现网已删除；Out of Scope |
| 多配方库 / 旧 `Data/Recipes` | 只跑 `Burnin\Config\BurnIn.json` |

### 1.6 依赖版本钉扎策略

- 在解决方案级 `Directory.Packages.props`（Central Package Management）或各 csproj 中**钉死**上表版本，禁止浮动 `*`。钉扎清单包含 Prism.DryIoc 8.1.97、Prism.Core 8.1.97（供 `Modules.*` / `Shared.Kernel` 直接引用），不包含 CommunityToolkit.Mvvm 与 Microsoft.Extensions.Hosting。  
- 升级第三方包须单独任务 + 全量测试；IconPacks 升主版本视为破坏性变更。  
- Prism 8.1.97 为 MIT 许可，nuspec 不要求接受许可条款，还原时无需额外处理。

---

## 2. 系统架构与模块划分

### 2.1 总体形态

**模块化单体（Modular Monolith）**：单一进程、单一安装包；模块间**只依赖 Shared.Contracts（及必要的 Kernel 抽象）和 Prism.Core**，实现互不引用。组合根在 `AgingTool.App`，由 Prism 的 `PrismApplication`（DryIoc）承担。

```
┌─────────────────────────────────────────────────────────────┐
│ AgingTool.App（PrismApplication / 组合根 / Region 导航 /     │
│  主题 / 登录壳 / 单实例）                                      │
│  ViewModels ←→ Views；仅依赖 Contracts + Prism + 本层服务    │
└────────────┬────────────────────────────────────────────────┘
             │ Prism 容器（IContainerRegistry）/ IEventAggregator / IBackgroundService
┌────────────▼────────────────────────────────────────────────┐
│ Modules（业务与设备；每个工程一个 Prism IModule）              │
│  Auth │ Aging │ Safety* │ Debug │ Recipe │ Motion            │
│  Alarm │ History │ Report │ Audit                             │
│  *SafetyMonitor / TowerLight 可落在 Aging 模块内（同现网）    │
└────────────┬────────────────────────────────────────────────┘
             │
┌────────────▼────────────────────────────────────────────────┐
│ Shared                                                        │
│  Contracts（DTO/接口/枚举/跨模块事件的载荷类型）                 │
│  Kernel（IBackgroundService 及启停编排；不再含 IModule/IEventBus）│
│  Infrastructure（AppPaths、AtomicFile、JSON 选项、CsvField）   │
└─────────────────────────────────────────────────────────────┘
```

### 2.2 仓库拓扑（仓库 `pncvito/AgingTool-rewrite`，工程已创建）

与参考基本同构，降低对照 SPEC/验收成本；命名空间仍用 `AgingTool.*`，**代码从零编写**。差别：不再有自研的模块接口和事件总线，改用 Prism。

```
AgingTool-rewrite/
├── AgingTool.slnx
├── Directory.Build.props      # Version 3.1.0、net10.0-windows、x64、Nullable、TreatWarningsAsErrors
├── Directory.Packages.props   # 可选：中央包管理（D5）
├── global.json                # SDK 10.0.100, rollForward major
├── lib/                       # LTSMC.dll / LTDMC.dll（已确认纳入仓库）
├── build/                     # build.ps1 / publish.ps1 / package.ps1 / installer/（含 inno/）
├── src/
│   ├── Shared/{Contracts,Kernel,Infrastructure}/
│   ├── Modules/{Motion,Recipe,Aging,Debug,History,Report,Auth,Alarm,Audit}/
│   └── AgingTool.App/         # 含 Assets/AgingTool.ico
└── tests/{Unit,Integration,Wpf}/
```

非 WPF 的模块工程可用 `net10.0`（同现网 Report），它们只引用 Prism.Core 8.1.97（net5.0 / netstandard2.0 程序集）；App / Wpf 测试用 `net10.0-windows`，引用 Prism.DryIoc 8.1.97。

### 2.3 模块职责

| 模块 | 职责 | 主要对外契约 |
|------|------|----------------|
| **Motion** | 读 ConfigHardware；连接/复位板卡；轴/气缸/DI/DO；回零三类轴；心跳；驱动串行；软行程存储；不可用时 `UnavailableMotionAdapter` | `IMotionAdapter`、`IAxisTravelStore` |
| **Recipe** | `BurnIn.json` 读写、结构校验、合并保存（保留仅文件字段） | `IBurnInConfigStore`、`IBurnInConfigValidator`、`BurnInConfig` 模型 |
| **Aging** | 状态机、预检、循环/时长、步骤串并行、失败熔断、抽检、收尾、DryRun、Abort；`SafetyMonitor`（20ms）；`TowerLightService` | `IAgingEngine`；发布 `AgingRunUpdatedEvent` / `AgingSessionFinishedEvent` |
| **Debug** | 手动调试与寻限位；与老化/安全互锁；开门限速 | `IDebugService` |
| **Auth** | PBKDF2、HMAC 账号、失败锁定、权限、免密维护登录 | `IAuthService` |
| **Alarm** | 活动告警、消音、清除；供灯/蜂鸣器策略消费 | `IAlarmService` |
| **History** | 30s 快照、日文件、精度明细、365 天清理、中断补记 | `IHistoryService`；订阅运行事件 |
| **Report** | Excel 日报表、线体工站 settings、CSV 导出协作 | `IBurnInReportService`；`AgingReportGeneratedEvent` |
| **Audit** | JSONL + 哈希链、异步队列、查询/导出/完整性 | `IOperationLog` |
| **App** | 单实例、Prism 启动顺序、登录窗、主窗 Region 导航、IdleLock、关机拦截、Dialogs（默认否）、Toast、板卡/告警侧栏 | 无跨模块实现依赖 |

### 2.4 用 Prism 实现模块化

| Prism 机制 | 在本项目中的用法 |
|------------|------------------|
| `PrismApplication`（`Prism.DryIoc.PrismApplication`） | `App` 继承它，取代 `StartupUri`。重写 `RegisterTypes`（注册 App 层服务：Dialogs、Toast、IdleLock、Serilog 日志器等）、`ConfigureModuleCatalog`（登记各模块）、`CreateShell`、`OnInitialized`、`OnExit` |
| `Prism.Modularity.IModule` | 每个 `Modules.*` 工程提供一个 `IModule` 实现：`RegisterTypes(IContainerRegistry)` 注册本模块的服务（接口 → 实现，单例为主），`OnInitialized(IContainerProvider)` 做模块内初始化（订阅事件、登记后台服务）。**取代原方案 Kernel 中的自研 `IModule`** |
| 模块目录 | 用代码目录 `ModuleCatalog.AddModule<T>()` 在 `ConfigureModuleCatalog` 中显式登记 9 个模块，顺序固定、可审查。**不用** `DirectoryModuleCatalog`（按目录扫描加载 DLL）和配置文件目录，避免部署目录里多出或缺少 DLL 时行为不确定 |
| `IContainerRegistry` / `IContainerProvider` | 依赖注入的唯一入口；模块之间只通过 Contracts 中的接口解析对方服务 |
| Region（`Prism.Regions.RegionManager`、`prism:RegionManager.RegionName`） | 主窗口定义区域：`ContentRegion`（当前导航页）、`BoardPanelRegion`（板卡连接侧栏）、`AlarmPanelRegion`（告警侧栏）。各页面 View 由 App 注册到 `ContentRegion` |
| 导航 | 左侧导航切换 `ContentRegion` 中的页面（`IRegionManager.RequestNavigate`）。页面进入/离开时的刷新启停（运行监控坐标、手动调试 0.2s 轮询，SPEC AC-12.2、AC-23.2）通过 `INavigationAware.OnNavigatedTo` / `OnNavigatedFrom`（或 Region 激活状态）驱动，保证「离开页面停止刷新、回到页面立即刷新」 |
| `ViewModelLocator` | View 自动关联 ViewModel（见 §1.2） |
| 事件聚合器 `IEventAggregator` / `PubSubEvent<T>` | 取代原方案的 `IEventBus`（见 §2.5） |

对应关系：

| 现有划分 | Prism 中的角色 |
|----------|----------------|
| `Shared.Contracts` | 不变：跨模块接口、DTO、枚举、事件载荷类型（如 `AgingRunUpdatedEvent`、`AgingSessionFinishedEvent`、`AgingReportGeneratedEvent`）。载荷是普通 record，由 `PubSubEvent<T>` 承载；Contracts 本身不引用 Prism |
| `Shared.Kernel` | 删除自研 `IModule` 与 `IEventBus`；保留后台服务抽象 `IBackgroundService` 与启停编排（Prism 没有对应机制） |
| `Shared.Infrastructure` | 不变：路径、原子写、CSV 等，与 DI 框架无关 |
| `Modules.*` | 每个工程一个 Prism `IModule`；可引用 Prism.Core |
| `AgingTool.App` | `PrismApplication` 子类 + Shell（主窗口）+ Region + 页面 View/ViewModel |

### 2.5 原机制的替代

| 原方案（参考软件 / 上一版 ARCH） | 替代 | 说明 |
|----------------------------------|------|------|
| `IModule`（Kernel） | `Prism.Modularity.IModule` | 注册与初始化分两步：`RegisterTypes` → `OnInitialized` |
| `IEventBus`（Kernel，进程内同步事件总线） | Prism `IEventAggregator` + `PubSubEvent<T>` | 发布方调用 `GetEvent<PubSubEvent<T>>().Publish(payload)`；订阅方指定线程：后台订阅用 `ThreadOption.PublisherThread`（保持原同步语义），界面订阅用 `ThreadOption.UIThread`。**注意**：事件聚合器默认弱引用订阅者，订阅对象需保持存活，或订阅时保留引用（`keepSubscriberReferenceAlive`），否则可能被回收后静默收不到事件；HistoryRecorder 等长期订阅者必须保证这一点，并有测试覆盖 |
| `IHostedService` / Generic Host 托管的后台任务 | Kernel 中的 `IBackgroundService`（`StartAsync` / `StopAsync`）+ 一个启停编排器 | 各模块在 `OnInitialized` 中把后台服务登记到编排器；App 在启动阶段按固定顺序调用 `StartAsync`，退出时逆序 `StopAsync`。详见下表 |
| Generic Host（`Microsoft.Extensions.Hosting`） | `PrismApplication` 生命周期 | 见 §2.6 |
| Microsoft.Extensions.DependencyInjection | Prism 容器（DryIoc）经 `IContainerRegistry` | Prism 8.1.97 不引用 Microsoft.Extensions.*（§1.2.1 第 7 条） |
| CommunityToolkit.Mvvm（`ObservableObject`、`RelayCommand`、源生成） | `BindableBase`、`DelegateCommand` / `DelegateCommand<T>` | 无源生成；Prism 8 没有 `AsyncDelegateCommand`（§1.2） |

后台任务的替代：

| 后台任务 | 原实现方式 | 替代方式 | 启动时机 |
|----------|------------|----------|----------|
| SafetyMonitor 安全扫描（20ms） | HostedService / 模块内循环 | 实现 `IBackgroundService`，内部自建循环任务；扫描逻辑不变 | 板卡连接后开始扫描（SPEC §7.1） |
| HistoryRecorder | `IHostedService`，订阅运行事件 | 实现 `IBackgroundService`：`StartAsync` 先做中断补记和精度明细清理，再订阅 `PubSubEvent<AgingRunUpdatedEvent>` / `PubSubEvent<AgingSessionFinishedEvent>`；`StopAsync` 等待待写记录写完 | 登录前的启动阶段 |
| Audit 写队列 | 异步队列写入 | 实现 `IBackgroundService`：启动写队列消费者；`StopAsync` 调用 `FlushAsync` 写完 | 启动阶段尽早，保证登录相关操作可记录 |
| 通讯心跳 | 安全扫描循环中约每秒检查（SPEC §7.1） | 保持在 SafetyMonitor 的扫描循环内，不单独作为后台服务 | 随安全扫描 |
| 启动后台连板卡（AutoOpen） | App 启动流程 | App 启动阶段以不阻塞界面的方式发起连接 | 启动阶段 |

### 2.6 启动与退出顺序

对齐 SPEC §8.5 的顺序（单实例 → 注册模块 → 宿主 → 登录 → 主窗），由 Prism 生命周期承载：

1. **单实例互斥** `Global\AgingTool.App`：在 `OnStartup` 最前面检查，第二实例提示后退出（AC-14.1）。  
2. 配置 Serilog（直接配置 `Log.Logger`）。  
3. Prism 初始化：`RegisterTypes` → `ConfigureModuleCatalog` → 按目录加载各模块并调用 `RegisterTypes` → `OnInitialized`（各模块登记后台服务、建立订阅）。  
4. 启动后台服务（编排器按固定顺序）：Audit 写队列 → HistoryRecorder（先补记再订阅）→ 其他。  
5. 后台连接板卡（`AutoOpen` 为 false 时除外）。  
6. **登录窗口**（`CreateShell` 返回登录窗口，或先显示登录窗口）；登录成功后显示主窗口（FR-01）。  
7. 退出（`OnExit`）：逆序停止后台服务（HistoryRecorder 写完、Audit `FlushAsync`），关闭三色灯与蜂鸣器（AC-31.2），释放互斥，关闭 Serilog。

模块初始化顺序如有依赖，用 Prism 的 `ModuleDependency` 或目录登记顺序固定；建议以登记顺序为准，简单直观。

### 2.7 前端 / 后端划分（供 TASKS 使用）

| 称呼 | 范围 |
|------|------|
| **前端** | `AgingTool.App`：XAML、ViewModel、Prism Region 导航、Dialogs、IdleLock、主题、壳层互锁提示 |
| **后端** | `Shared.*` + `Modules.*`：业务、文件契约、设备、安全扫描、引擎、报表/审计、各模块的 Prism `IModule` 注册 |

同一功能常拆成「后端契约+实现」与「前端页面」两个可独立验收的任务。

---

## 3. 数据模型与兼容策略

### 3.1 路径契约（相对程序目录）

与 SPEC §6.1 / `AppPaths` 一致，**路径字符串与文件名必须兼容现场**：

| 路径 | 兼容要求 |
|------|----------|
| `Data/Auth/accounts.json` + `accounts.key` | 可读旧账号；旧无盐 SHA256 登录成功后透明升级为 PBKDF2；HMAC 校验 |
| `Data/settings.json` | `{ "LineStation": "..." }` |
| `Data/hardware.json` | 可选 `ConfigDirectory`；**无效时不回退缺省真机目录**（`Error` → Unavailable） |
| `Data/AxisTravel.json` | 允许 `//` 注释；每轴须同时有 Min/Max |
| `Data/History/yyyy-MM-dd.json` | 日历史永久保留；损坏 → `.corrupt` |
| `Data/History/Accuracy/{RunId}.json` | 启动删 mtime > 365 天 |
| `Data/Audit/yyyy-MM-dd.jsonl` | 只追加；旧无链行 / 断电半行不记为「篡改」 |
| `Burnin/Config/BurnIn.json` | 与 OptoMotion「通用老化」互拷；字段见 SPEC §6.3 |
| `Burnin/Report/BurnInReportTemplate.xlsx` | 安装包更新模板；生成 `BurnInReport_yyyyMMdd.xlsx` |
| 硬件目录缺省 `D:\MotionConfig\ConfigHardware` | 文件集与 OptoMotionLib ConfigHardware 一致；不读 Point/ |

废弃且**不读**：根目录旧 `Burnin.json`、`Data/Recipes/`、`Data/Auth/settings.json`。

### 3.2 核心领域模型（逻辑）

- **BurnInConfig / BurnInTask / 轴·气缸·DI·DO**：字段名、默认值、枚举数值与 SPEC §6.3 及参考 `BurnInConfig.cs` 一致（`RunMode` Cycle=0/Duration=1；`AxisLoadStatus` 等）。  
- **AgingEngineState**：`Idle | Prechecking | Running | Paused | Stopping | Stopped | Faulted`。  
- **AgingRunData / AgingSessionRecord / AgingRunStats / AccuracyRecord / RunEvent**：历史与报表共用；`FinalState`：Completed / Stopped / Failed / Interrupted。  
- **UserRole / Permission / Account**：与 SPEC §2 表一致。  
- **AlarmCode / AlarmSeverity**：与参考契约对齐，避免报表/日志语义漂移。  
- **Motion\*** 信息 DTO：轴、速度档、IO、气缸、轴组、MachineInfo。

实现时可重新组织类型文件，但**JSON 属性名与枚举数值**必须保持可互换。跨模块事件的载荷类型放在 Contracts 中，不依赖 Prism 类型。

### 3.3 写入与损坏策略

- 一律 **AtomicFile**：临时文件 → `Flush(true)` → `Move` 覆盖；冲突重试（现网 10×100ms 量级）。  
- JSON：`WriteIndented=true`，属性名大小写不敏感反序列化。  
- 无法解析：备份 `.corrupt` 后按各 Store 语义新建或拒绝使用（BurnIn/历史等）。  
- CSV：UTF-8 BOM + 公式注入转义（`=+-@` / Tab / CR 开头加 `'`）。

### 3.4 兼容验证策略

- 用参考树 `tests/Unit/Fixtures/ConfigHardware_EpIQC_1045/` 作为硬件样例夹具（可复制到新测试工程，属测试数据非业务源码复用）。  
- 准备「现场 Data 快照」金样（账号含旧 SHA256、含链/无链 Audit、跨天历史、AxisTravel 含注释）做读写兼容测试。  
- BurnIn.json：与机台运控互拷场景列入集成/手工验收。

---

## 4. 模块之间的接口

### 4.1 原则

- 模块实现 **只依赖 Contracts + Kernel + Infrastructure**，以及 Prism.Core（`IModule`、`IContainerRegistry`、`IEventAggregator`）。  
- App ViewModel 只拿接口，不 `new` 模块内部类型；依赖由 Prism 容器注入。  
- 跨模块通知优先 **事件**（经 `IEventAggregator` 发布：状态/进度/会话结束/报表生成/告警）；命令式调用走接口方法。

### 4.2 关键接口能力（语义对齐参考契约；实现重写）

**IAgingEngine**  
`State` / `ActiveRunId`；`StartAsync`（读磁盘 BurnIn → 预检 → Running）；`PauseAsync` / `ResumeAsync`（保留，UI 不暴露 Pause）；`StopAsync`（减速停 + 收尾）；`AbortAsync`（安全中止，不收尾）；事件：StateChanged / ProgressUpdated / RunLog。

**IMotionAdapter**  
连接、复位、心跳；轴使能/回零/相对绝对/按速度档；气缸；DI/DO；急停全轴；配置只读投影；`SafetyConfigWarning`；`LastError` / 分轴分气缸错误。

**IDebugService**  
在适配器之上叠加：老化中/急停/回路互锁、开门限速、软行程确认查询、寻限位 `FindAxisTravelAsync`、Jog 停不下升级急停。

**IBurnInConfigStore / IBurnInConfigValidator**  
加载/原子保存；结构校验；保存合并仅文件字段。

**IAuthService**  
登录/免密/登出/权限；账号 CRUD；`AccountFileNotice`；`UsesDefaultPassword`。

**IAlarmService**  
Raise/Clear/ClearAll/Mute；`IsActive` / 最高严重度；事件。

**IHistoryService**  
RecordSession upsert；Query（不含明细）；GetAccuracy；保留清理由 Recorder/Retention 协作。

**IBurnInReportService**  
`LineStation` + Save；`GenerateAsync(day)`（占用抛 IOException，不另存时间戳副本）。

**IOperationLog**  
`Record` 非阻塞；Query；ExportCsv；Verify 哈希链；Flush。

**IAxisTravelStore**  
Load / SaveAsync 单轴。

**IBackgroundService（Kernel，替代 HostedService）**  
`StartAsync` / `StopAsync`；由启停编排器统一调用（§2.5）。只用于进程内后台任务的生命周期，不改变各服务的业务接口。

### 4.3 预检顺序（验收依据）

以 SPEC FR-16 / `RunPrecheckAsync` 顺序为准（非 DryRun）：  
连接 → 安全输入完整 → 信号可读无 Blocking → 屏蔽输出 → 硬件引用 → 软行程 → 全轴静止 → 用到的轴已回零 → 清报警使能 → 气缸复位（5s）。  
DryRun：跳过使能、气缸复位、运动与输出；仍要求已连接并做安全/引用只读检查。

### 4.4 安全信号与灯（接口级）

- 扫描周期 **20ms**；急停立即；其它去抖连续 3 次（≈60ms）；约每秒通讯检查。  
- DiFuncType：Start=1（仅 Paused→Resume）、Stop=2、EStop=3、Reset=4、Door=5、Grating=6；安全回路靠名称 `SafetyCircuitStatus`。  
- 三色灯：Critical → 红+蜂鸣；Running → 绿；否则黄；进程退出关闭输出。

---

## 5. 安全相关设计

### 5.1 设备与联锁

- 无软件急停按钮；急停依赖物理回路（须经安全继电器——交付说明写入手册，非软件可测项）。  
- 停不下 → 升级全轴急停；Jog 松开重试 2 次再升级。  
- 回零/寻限位全程检查停止与急停；失败不写已回零。  
- 屏蔽输出名 `SafetyDoorShielding` / `GratingShielding`：打开板卡按 MachineSetting 写入；检测启用时禁止手动打开屏蔽，预检发现屏蔽则拒绝开始。  
- 安全输入缺失：预检拒绝（DryRun 除外）；标题栏提示。

### 5.2 账号与审计

- PBKDF2-SHA256（默认 100000 迭代，盐 16B，哈希 32B）；HMAC-SHA256 账号签名；失败 5 次锁 1 分钟；防枚举假哈希。  
- 维护快捷键 **始终启用**，每次记审计。  
- 工程师/管理员空闲 15 分钟回登录（老化继续）；对话框打开不锁；操作员不锁。  
- 操作日志哈希链；`Record` 不进入急停热路径阻塞。

### 5.3 防误操作

- 确认框默认「否」。  
- 老化中配置页只读且 Save 拒绝；未保存开始须确认且不把脏数据写入磁盘。  
- 单实例 `Global\AgingTool.App`；老化中退出/关机拦截（可强制关机）。

### 5.4 部署建议（非功能，写入发布说明）

OS 层限制对 `Data\` 的写权限加固属建议项，不作为软件功能验收（SPEC §7.5）。

---

## 6. 测试策略

### 6.1 分层

| 层 | 内容 | 门禁 |
|----|------|------|
| **Unit** | Auth、AgingEngine 状态/预检分支、SafetyMonitor 逻辑（假时间/假 DI）、Recipe 校验与合并保存、History 补记与保留、Audit 链、Report 单元格/流式、CsvField、AtomicFile、Debug 互锁（替身 Motion）；后台服务启停顺序 | `dotnet test` 全绿；警告即错误 |
| **Integration** | 替身 Motion：BurnIn → Engine →（`IEventAggregator`）→ History → Report 一条龙；各模块 Prism `IModule` 注册后关键服务可解析 | ≥1 条主路径 |
| **Wpf** | ViewModel（`BindableBase` / `DelegateCommand`）权限与导航、Region 导航后页面刷新启停、Dialog 默认否、IdleLock 条件、开始前脏配置确认等（尽量不启真 UI 消息泵或可控宿主） | 与现网同级覆盖目标 |
| **真机** | 急停/回路/门/光栅/屏蔽/掉线/回零/寻限位等 | **测试阶段定清单**（§9）；不阻塞编码启动 |

### 6.2 替身与夹具

- `FakeMotionAdapter` / 可脚本化安全输入：仅 tests 程序集。  
- 事件聚合器在测试中可直接使用真实的 `EventAggregator`（无需容器）。  
- 硬件夹具：EpIQC_1045 样例。  
- 禁止生产代码编译符号切换「仿真模式」。

### 6.3 回归重点（易回归清单）

- 无效 `hardware.json` 不连缺省目录。  
- Pause 仅 API/物理启动；UI 无暂停。  
- 急停 Abort 不收尾回起点；普通 Stop 收尾。  
- 跨天运行计入**结束日**报表。  
- 账号旧哈希升级与签名失败。  
- 报表文件占用时提示重试、不另存副本。  
- 事件聚合器弱引用导致订阅丢失（长时间运行后历史/报表不再落盘）。  
- 离开/回到页面时的刷新启停在 Region 导航下行为不变。

---

## 7. 构建与发布

### 7.1 本地构建

- `dotnet test AgingTool.slnx` 或 `pwsh -File build/build.ps1 -Configuration Release`（还原→编译→测试）。  
- 输出目录约定：主程序 `src/AgingTool.App/bin/x64/Debug/net10.0-windows`（Debug 构建；Release 为对应的 `Release` 目录）。

### 7.2 发布

- `publish.ps1 -Configuration Release -SelfContained` → `publish/`。  
- `package.ps1` / `生成安装包.bat`：使用仓库内 `build/installer/inno/` 的 Inno Setup 6，产出 `publish\installer\AgingTool_Setup_x64.exe`。  
- 安装：默认 `D:\AgingTool`（无 D 盘则 `{localappdata}\AgingTool`）；`PrivilegesRequired=lowest`；简体中文；`AppMutex=Global\AgingTool.App`。  
- 升级：**保留** `Data\` 与 `Burnin\`（iss Excludes 配置/历史报表）；**更新** `BurnInReportTemplate.xlsx`。  
- AppId：`{{8E9F4A12-3B7D-4C2A-9F11-6A38E2C7B045}}`。  
- 版本：`Directory.Build.props` 的 `<Version>3.1.0</Version>`（首发，已确认）为唯一来源；iss 中 `MyAppVersion` 缺省字面量不可作为产品版本依据。

### 7.3 二进制依赖纳入

- 雷赛 `LTSMC.dll` / `LTDMC.dll`、`AgingTool.ico`、Inno 编译器**纳入新仓库**（已确认决定 #16），来源为原项目 `D:\AgingToolPrototype`；构建脚本只引用仓库内路径。当前这些文件已暂存在 `/workspace/agingtool-rewrite/vendor/`，由 T0 提交到仓库对应位置。  
- 仓库内位置与许可见 `build/README`（实现阶段任务）。

---

## 8. 关键风险与取舍

| 风险 | 影响 | 取舍 / 缓解 |
|------|------|-------------|
| 从零重写导致行为漂移 | 现场升级失败或安全语义变化 | 以 SPEC AC 为验收；大模块对照参考测试用例意图（不抄代码）；金样文件兼容测 |
| 运动控制时序/PInvoke 细节 | 真机偶发失败 | Motion 任务优先 + 真机清单；驱动调用串行；错误按轴记录 |
| 暂停 API 无 UI 入口 | 物理启动按钮看似「无效」 | 文档与培训说明：仅暂停后有效；保留 API 便于测试 |
| IconPacks 停旧版 | 长期维护债 | 接受；升级单开任务 |
| **Prism 8.1.97 目标框架较旧（最高 net5.0-windows7.0），未声明支持 .NET 10** | 编译或运行时可能出现兼容问题 | T0 做针对 Prism 8.1.97 + .NET 10 的最小编译与启动验证；不通过则停下报告（§1.2.1） |
| **Prism 8.1.97 发布于 2021 年，之后不再更新 8.x** | 后续发现的问题不会有官方修复；相比 Prism 9 缺少 `AsyncDelegateCommand` 等新 API | 接受（换取 MIT 许可，Vito 已确认）；缺少的 API 用 `DelegateCommand` 包装（§1.2） |
| Prism.Wpf 8 引用 `System.Configuration.ConfigurationManager` 但未声明依赖 | 可能出现缺少程序集的错误 | T0 验证时检查；需要时显式引用 10.0.x（§1.2.1 第 6 条） |
| Prism 事件聚合器默认弱引用订阅 | 长期订阅者被回收后历史/审计漏记 | 长期订阅保留引用；集成测试覆盖 |
| Prism 没有后台服务托管 | 启动/退出顺序出错导致漏写历史或审计 | Kernel 提供 `IBackgroundService` 与编排器，固定顺序并有测试 |
| 自包含安装包体积大 | 分发成本 | 换现场免装运行时；接受 |
| 报表 10 万行内存 | 工控机卡顿 | 保留「ClosedXML 表头+首行 + 流式追加」策略 |
| 安全扫描 20ms 与 UI 争用 | 抖动 | 扫描在后台；UI 200ms/500ms 刷新；审计异步 |
| 参考 INDEX 文件数 179 vs 实为 180 | 文档噪音 | 以实树为准（SPEC §10） |

**架构取舍小结**：保持与现网同构的模块边界与文件契约，换「新代码」不换「对外形状」，换取可升级与可验收；MVVM、依赖注入和模块化按 Vito 决定改用 Prism，其余不引入 DB/远程/新 UI 框架，避免范围膨胀。Prism 中没有对应物的后台服务托管，用一个很小的 Kernel 抽象补上，不为此重新引入 Generic Host。

---

## 9. 需要 Vito 决定的问题

### 9.0 已从待定移到已确认

| 原 ID | 结论 |
|-------|------|
| D1 | 仓库 `pncvito/AgingTool-rewrite`（§0 #14） |
| D2 | 首发版本号 3.1.0（§0 #15） |
| D3 | 雷赛 DLL、图标和 Inno 编译器纳入新仓库（§0 #16） |
| — | MVVM、依赖注入与模块化改用 Prism（§0 #13） |
| D9 | **改用 MIT 许可的 Prism 8.1.97，不用 Prism 9**（Vito 已确认，2026-12-14；§0 #17） |
| D10 | **DI 容器用 DryIoc**（Vito 已确认按建议执行；Prism 8 有 DryIoc 版本 Prism.DryIoc 8.1.97，前提成立；§0 #18） |

### 9.1 阻塞开发

目前没有阻塞开发的待定问题。

### 9.2 不阻塞编码（可并行推进默认）

| ID | 问题 | 建议默认 |
|----|------|----------|
| **D4** | 真机安全验收责任人与最小清单（急停、回路、门、光栅、屏蔽、掉线） | 测试阶段由 QA 出表，Vito 签字 |
| **D5** | Central Package Management（`Directory.Packages.props`）是否采用 | 建议采用，便于钉版本（含 Prism 版本） |
| **D6** | 解决方案文件用 `.slnx` 还是 `.sln` | 与参考一样 `.slnx` 即可 |
| **D7** | 是否需要在重写中把 `SafetyMonitor` / `TowerLight` 拆成独立模块工程 | **不拆**，仍放 Aging 模块，减少工程数 |
| **D8** | 中文手册是否与代码同步重写进新仓库 `docs/` | 首发前至少移植操作/部署要点；可后置 |

---

## 10. SPEC 与参考资料备忘

- SPEC **§9 已写回** Vito 确认结论（2026-12-14），并新增第 13 条「改用 Prism 来做 MVVM、依赖注入和模块化」。其后第 13 条补充了「版本与许可证：Prism 8.1.97（MIT），不用 Prism 9」（本次核对时看到，SPEC 未由本文档修改）。  
- SPEC §6「架构与技术栈」列出参考软件使用 CommunityToolkit.Mvvm 8.4.2 和 Microsoft.Extensions.Hosting / DI 10.0；这是对参考软件的描述，重写按 §9 第 13 条执行。  
- SPEC §10 已记录的不一致（hardware.json Error 语义、暂停 API vs 无 UI、维护快捷键最终始终启用、iss 版本宏、预检步骤表述等）——实现与验收以 SPEC 正文 FR/AC 为准。  
- 参考 `INDEX.md`「179 文件」与实树 180：以实树为准，不影响架构。

---

*本文档由架构师根据 SPEC 与只读参考树编写；未修改参考目录与 SPEC.md。下一步：按 TASKS.md 在 `pncvito/AgingTool-rewrite` 中开发并分派。*

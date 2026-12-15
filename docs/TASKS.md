# AgingTool 重写任务拆分（TASKS）

> **依据**：`SPEC.md`（FR/AC）、`ARCH.md`。  
> **前端 / 后端划分**：本桌面应用中，**前端** = WPF 界面层（`AgingTool.App` 的 Views / ViewModels / 壳服务）；**后端** = 业务与设备通信层（`Shared.*` + `Modules.*`）。  
> **约束**：任务可独立开发与验收；不直接复用参考仓库业务源码；本阶段不创建工程，T0 为在仓库 `pncvito/AgingTool-rewrite` 中初始化骨架的启动任务。  
> **追溯**：每条任务标注主要 SPEC 条目。  
> **版本**：2026-12-14（修订 3：按 Vito 对 D9 的决定改用 MIT 许可的 Prism 8.1.97，D10 确认用 DryIoc；详见 `ARCH.md` §0 #13–#18、§1.2、§1.2.1、§1.2.2、§1.3、§2.4–§2.6）  
> **Prism 相关约定**：MVVM、依赖注入与模块化用 **Prism.DryIoc 8.1.97**（MIT；带入 Prism.Wpf 8.1.97、Prism.Core 8.1.97、DryIoc.dll 4.7.7、Microsoft.Xaml.Behaviors.Wpf 1.1.31；Vito 已确认改用 Prism 8.1.97、不用 Prism 9，容器已确认用 DryIoc，见 ARCH §0 #17–#18、§1.3.1）。不再使用 CommunityToolkit.Mvvm 与 Microsoft.Extensions.Hosting / DependencyInjection；Prism 8.1.97 的程序集不引用 Microsoft.Extensions.*（ARCH §1.2.1 第 7 条）。Region 与导航类型的命名空间在 Prism 8 中是 `Prism.Regions`；Prism 8 没有 `AsyncDelegateCommand`，异步命令用 `DelegateCommand` 包装返回 `Task` 的方法并在方法内部捕获异常（ARCH §1.2、§1.2.2）。模块接口用 `Prism.Modularity.IModule`，事件用 `IEventAggregator`，后台任务用 Kernel 的 `IBackgroundService`。  
> **前置条件**：D9（Prism 版本与许可证）已由 Vito 确认：改用 MIT 许可的 Prism 8.1.97，不用 Prism 9；D10 已确认用 DryIoc。引入 Prism 包不再有待确认的前置条件。

---

## 并行与阶段总览

| 阶段 | 并行组 | 可同时进行的任务 | 说明 |
|------|--------|------------------|------|
| **P0 地基** | G0 | T0 | 在 `pncvito/AgingTool-rewrite` 初始化解决方案骨架，并做 Prism 8.1.97 + .NET 10 最小验证；其后才能编译级任务 |
| **P1 契约与基础设施** | G1a / G1b | G1a: T1–T2；G1b: T3–T5 | 契约与 Kernel/Infra 可与「测试骨架」并行；T4（Prism 模块目录与组合根）依赖 T1、T2；T5 依赖 T2 |
| **P2 无硬件核心后端** | G2a–G2d | G2a Auth；G2b Recipe；G2c Alarm+Audit；G2d History+Report（Report 依赖 History 契约） | 均可用替身，不依赖真机 |
| **P3 运动与安全** | G3 | T14–T16 | Motion 适配器 → Safety/灯 → Debug；强依赖后端 Motion |
| **P4 老化引擎** | G4 | T17 | 依赖 Recipe + Motion 契约 + Alarm |
| **P5 前端壳与页面** | G5a–G5c | G5a 壳/登录/主题；G5b 各业务页（在对应后端就绪后）；G5c 互锁与系统行为 | 页面可在后端接口稳定后并行 |
| **P6 发布与验收** | G6 | T30–T32 | 安装包、兼容金样、真机清单 |

**建议关键路径**：T0 → T1/T2 → T14 → T16/T17 → T18/T20 → T30。

**任务统计**（修订 3 未增减任务）：共 **34** 条（T0–T32，含 T16b）。其中偏 **后端 19**（T1–T17、T16b、T31）、偏 **前端 12**（T18–T29）、**双端/发布 3**（T0 建库、T30 安装包、T32 真机验收）。

---

## P0 — 地基

### T0 — 初始化仓库与解决方案骨架（含 Prism 最小验证）
- **负责**：后端（兼仓库初始化）
- **依赖**：无。仓库 `pncvito/AgingTool-rewrite`、首发版本 3.1.0、DLL/图标/Inno 纳入仓库均已由 Vito 确认（ARCH §0 #14–#16）；Prism 版本已确认为 8.1.97（MIT，ARCH §0 #17），容器已确认为 DryIoc（ARCH §0 #18）
- **并行组**：G0
- **输入**：ARCH §2.2 拓扑、§1.2–§1.3 选型与版本、§1.2.1 验证建议；SPEC §8.2–8.3、§9.3–5、§9.13；`/workspace/agingtool-rewrite/vendor/` 中暂存的 DLL、图标、Inno
- **输出**：在 `pncvito/AgingTool-rewrite` 中可编译的 `AgingTool.slnx`、`Directory.Build.props`（net10.0-windows/x64/Nullable/TreatWarningsAsErrors/Version **3.1.0**）、`global.json`、各 csproj 引用关系；版本钉扎（`Directory.Packages.props` 或各 csproj）包含 **Prism.DryIoc 8.1.97**（App）与 **Prism.Core 8.1.97**（`Modules.*`、`Shared.Kernel`），**不包含** CommunityToolkit.Mvvm、Microsoft.Extensions.Hosting；`lib/`（`LTSMC.dll`、`LTDMC.dll`）、App 图标、`build/installer/inno/` 已提交；`build/` 脚本占位；Prism 8.1.97 + .NET 10 最小验证记录
- **完成标准**：`dotnet build` 零警告通过；`net10.0-windows` WPF 工程引用 Prism.DryIoc 8.1.97 能编译，并能启动 `PrismApplication`、加载一个 Prism `IModule`、完成一次 Region 导航（Region 类型使用 `Prism.Regions` 命名空间）；同时用 `net10.0` 类库工程引用 Prism.Core 8.1.97 编译通过（验证不通过则停下报告，不擅自改回 Prism 9、降级 .NET 或换库）；记录还原或编译时是否出现缺少 `System.Configuration.ConfigurationManager` 的错误，出现时按 ARCH §1.2.1 第 6 条显式引用 10.0.x 并记录；`dotnet list package --include-transitive` 结果中 Prism 版本为 8.1.97，并记录实际带入的依赖（预期 Prism.Wpf 8.1.97、DryIoc.dll 4.7.7、Microsoft.Xaml.Behaviors.Wpf 1.1.31），且没有直接引用 CommunityToolkit.Mvvm / Microsoft.Extensions.Hosting；仓库内 DLL、图标、Inno 齐全，构建不依赖 `D:\AgingToolPrototype`
- **SPEC**：§8.2，§8.3，§9.3–5，§9.13

---

## P1 — 契约与基础设施

### T1 — Shared.Contracts 领域模型与接口
- **负责**：后端
- **依赖**：T0
- **并行组**：G1a
- **输入**：ARCH §4；参考契约语义（重写，不粘贴）；SPEC §2、§6.3、§4 各 FR 涉及类型
- **输出**：`IAgingEngine`、`IMotionAdapter`、`IAuthService`、`IDebugService`、`IAlarmService`、`IHistoryService`、`IBurnInReportService`、`IOperationLog`、`IBurnInConfigStore`/`Validator`、`IAxisTravelStore` 及 DTO/枚举；跨模块事件载荷类型（`AgingRunUpdatedEvent`、`AgingSessionFinishedEvent`、`AgingReportGeneratedEvent` 等，供 `IEventAggregator` 的 `PubSubEvent<T>` 承载）
- **完成标准**：接口编译通过；Contracts 不引用 Prism；枚举数值与 JSON 字段名与 SPEC 表一致（Code Review 对照表）
- **SPEC**：§2，§6.3，§4 多节

### T2 — Kernel（IBackgroundService 与启停编排）+ Infrastructure
- **负责**：后端
- **依赖**：T0
- **并行组**：G1a
- **输入**：ARCH §2.4–§2.6（Prism 替代关系、后台任务、启动/退出顺序）；SPEC §6.1、§6.4
- **输出**：`IBackgroundService`（`StartAsync` / `StopAsync`）与按固定顺序启动、逆序停止的编排器（替代 HostedService）；后台服务登记表；`AppPaths`、`AtomicFile`、`CsvField`、JSON 序列化选项、`HardwareConfigLocation` 解析语义（无效不回退缺省真机）。**不再实现**自研 `IModule` 与 `IEventBus`（分别由 `Prism.Modularity.IModule` 与 `IEventAggregator` 取代）；跨模块事件载荷类型放在 Contracts（T1）
- **完成标准**：编排器单元测试覆盖启动顺序、逆序停止、某个服务启动失败时的处理；AtomicFile / CsvField / HardwareConfigLocation 单元测试通过；路径常量与 SPEC §6.1 一致；Kernel 中没有自研 `IModule` / `IEventBus`
- **SPEC**：§6.1，§6.4，§8.1，§8.5，§9.13，§10#2

### T3 — 测试工程骨架与 FakeMotionAdapter
- **负责**：后端
- **依赖**：T0，T1
- **并行组**：G1b
- **输入**：ARCH §6；SPEC §3.2（仿真仅测试）
- **输出**：Unit / Integration / Wpf 测试工程；`FakeMotionAdapter`；ConfigHardware 夹具（可自参考 fixtures 复制测试数据）；事件相关测试可直接使用真实的 Prism `EventAggregator`
- **完成标准**：示例测试可跑；生产工程无引用 Fake；测试工程不引用 CommunityToolkit.Mvvm
- **SPEC**：§3.2，§8.3

### T4 — Prism 模块目录、各模块 IModule 与组合根（无 UI）
- **负责**：后端
- **依赖**：T1，T2
- **并行组**：G1b
- **输入**：ARCH §2.1、§2.4–§2.6；SPEC §8.5、§9.13
- **输出**：每个 `Modules.*` 工程一个 `Prism.Modularity.IModule` 最小实现（`RegisterTypes` 注册本模块服务，`OnInitialized` 登记后台服务）；App 中继承 `Prism.DryIoc.PrismApplication` 的组合根骨架，在 `ConfigureModuleCatalog` 中用代码目录显式登记 9 个模块；Serilog 直接配置（不用 Serilog.Extensions.Hosting）；启动/退出时调用后台服务编排器
- **完成标准**：集成测试用 DryIoc 容器加载全部模块后能解析全部关键服务类型；模块登记顺序固定；不使用 `DirectoryModuleCatalog`；工程中没有 Generic Host / `IServiceCollection` 的直接使用
- **SPEC**：§8.5，§9.13

### T5 — 日志（Serilog）配置
- **负责**：后端
- **依赖**：T2
- **并行组**：G1b
- **输入**：SPEC §6.1 Logs；ARCH §1.3
- **输出**：按天 + 50MB 滚动、保留 30、Information 级；Microsoft/System → Warning；用 `LoggerConfiguration` 直接配置，不经 Hosting 集成
- **完成标准**：启动后 `Data/Logs` 产生文件；配置单测或烟雾测
- **SPEC**：§6.1，§8.4

---

## P2 — 无硬件核心后端

### T6 — AuthService（密码、签名、锁定、权限、账号管理）
- **负责**：后端
- **依赖**：T1，T2，T3
- **并行组**：G2a
- **输入**：SPEC FR-01–FR-08，§6.1 Auth
- **输出**：`IAuthService` 实现；默认 admin；PBKDF2；HMAC；失败锁定；免密登录 API；AccountFileNotice
- **完成标准**：AC-01.2，AC-02.*，AC-03.*，AC-04.*，AC-05.1，AC-06.*（API 级），AC-08.* 单元测试全绿；旧 SHA256 升级测例
- **SPEC**：§4.1 FR-01–08

### T7 — Recipe：BurnIn 存储、校验、合并保存
- **负责**：后端
- **依赖**：T1，T2，T3
- **并行组**：G2b
- **输入**：SPEC FR-19–20，§6.3
- **输出**：Store + Validator；仅文件字段保留；损坏 `.corrupt` 策略
- **完成标准**：AC-19.1（API）、AC-20.1；与样例 BurnIn.json 往返一致
- **SPEC**：§4.4 FR-19–20，§6.3

### T8 — AlarmService
- **负责**：后端
- **依赖**：T1，T3
- **并行组**：G2c
- **输入**：SPEC FR-30–31（服务侧）
- **输出**：Raise/Clear/Mute/去重语义；事件
- **完成标准**：同代码去重、消音与新告警取消消音等单测
- **SPEC**：§4.7

### T9 — OperationLog（JSONL + 哈希链）
- **负责**：后端
- **依赖**：T1，T2，T3
- **并行组**：G2c
- **输入**：SPEC FR-36–37
- **输出**：异步队列写入（写队列作为 `IBackgroundService` 启停，停止时 `FlushAsync`）；Query；Verify；ExportCsv
- **完成标准**：AC-37.1，AC-36.1（API）；旧行/半行策略测例；Flush 测例
- **SPEC**：§4.9

### T10 — HistoryService + Retention + 中断补记
- **负责**：后端
- **依赖**：T1，T2，T3
- **并行组**：G2d
- **输入**：SPEC FR-32–33，§6.1
- **输出**：日文件 upsert；Accuracy 分离；365 天清理；启动补记 Interrupted（30 天回看）
- **完成标准**：AC-32.*，AC-33.1
- **SPEC**：§4.8 FR-32–33

### T11 — BurnInReportService + 线体工站
- **负责**：后端
- **依赖**：T10，T2，T3；报表模板文件 `BurnInReportTemplate.xlsx`（取自原项目，随 Report 工程输出到 `Burnin\Report\`；该文件不在 D3 已确认的入库清单中，入库方式待 T11 实施时确认）
- **并行组**：G2d（在 T10 接口稳定后可并行实现生成器）
- **输入**：SPEC FR-13（存储）、FR-34–35；ARCH §1.3
- **输出**：按模板生成日报表；流式精度页；占用抛错不另存副本；`settings.json`
- **完成标准**：AC-34.*，AC-35.1（CsvField 已在 T2 则可复用）；跨天计入结束日测例
- **SPEC**：§4.2 FR-13，§4.8 FR-34–35

### T12 — HistoryRecorder 后台服务（事件订阅）
- **负责**：后端
- **依赖**：T4，T10，T11，T1（事件类型）
- **并行组**：G2d
- **输入**：ARCH §2.5–§2.6；SPEC FR-32–34
- **输出**：实现 `IBackgroundService`；通过 `IEventAggregator` 订阅 `PubSubEvent<AgingRunUpdatedEvent>` / `PubSubEvent<AgingSessionFinishedEvent>`（后台订阅用 `ThreadOption.PublisherThread`，长期订阅保留引用）；结束触发生成报表；启动补记后再订阅；停止时等待写完
- **完成标准**：集成测试：假引擎事件 → 历史落盘 → 报表文件；触发 GC 后订阅仍有效（弱引用订阅不丢失）
- **SPEC**：§4.8

### T13 — 审计与告警对 Auth/引擎的订阅粘合（后端）
- **负责**：后端
- **依赖**：T6，T8，T9，T4
- **并行组**：G2a/G2c 收尾
- **输入**：SPEC FR-36；§4.1 日志要求
- **输出**：登录/签名告警等写入 OperationLog；关键 AccountFileNotice 记录
- **完成标准**：登录失败、免密登录有审计记录的测例
- **SPEC**：FR-06.2，FR-36

---

## P3 — 运动控制与安全

### T14 — Hardware 配置读取 + LeadshineMotionAdapter + Unavailable
- **负责**：后端
- **依赖**：T1，T2，T3；`lib` 中 DLL（或条件编译/动态加载策略在无 DLL 时 Unavailable）
- **并行组**：G3
- **输入**：SPEC FR-26–29，§6.2；ARCH §1.4
- **输出**：读 MC/Axis/Speed/DI/DO/Cylinder/AxisGroup/Machine*；BAC/SMC/EMC 适配；串行化调用；Connect/Reset/Heartbeat；三类回零；气缸 5s；屏蔽输出写入
- **完成标准**：夹具下解析测例；无配置 → Unavailable；无效 hardware.json 不连缺省（AC 语义）；驱动调用队列测例（替身）
- **SPEC**：§4.6，§6.2，§10#2

### T15 — SafetyMonitor + TowerLightService
- **负责**：后端
- **依赖**：T14（接口），T8，T17 可稍后接 Abort（先依赖 IAgingEngine 接口）
- **并行组**：G3
- **输入**：SPEC §7，FR-30–31；§9 暂停/启动按钮结论
- **输出**：20ms 扫描；急停/回路/门/光栅/停/启/复位；掉线与读失败（通讯心跳在扫描循环内约每秒检查）；灯与蜂鸣规则；进程退出关输出。安全扫描实现 `IBackgroundService`，板卡连接后开始扫描
- **完成标准**：去抖与各 DiFuncType 行为单测（假时钟/假 DI）；Start 仅 Paused Resume；AC-31.*
- **SPEC**：§7，§4.7，§3.3，§9.1/7

### T16 — DebugService（互锁、限速、寻限位、软行程检查）
- **负责**：后端
- **依赖**：T14，T15（或安全状态端口），T7（可选），`IAxisTravelStore`
- **并行组**：G3
- **输入**：SPEC FR-21–25
- **输出**：`IDebugService` 全方法；寻限位写 Travel；Jog 停不下升级
- **完成标准**：AC-21.*，AC-23–25 相关单元测试；未回零寻限位拒绝
- **SPEC**：§4.4 FR-21–22，§4.5

### T16b — AxisTravelStore
- **负责**：后端
- **依赖**：T2，T3
- **并行组**：G3（可与 T14 并行）
- **输入**：SPEC FR-22，§6.1
- **输出**：读写 `AxisTravel.json`（注释、校验 Min/Max）
- **完成标准**：损坏文件抛错测例；注释保留或按现网语义
- **SPEC**：FR-22  
- **注**：若实现并入 T14，可取消本号并在看板合并；拆分更利于并行。

---

## P4 — 老化引擎

### T17 — AgingEngine 状态机 / 预检 / 循环 / 收尾 / DryRun
- **负责**：后端
- **依赖**：T7，T14，T8，T16b，T1，T3；（Abort 与 T15 联调）
- **并行组**：G4
- **输入**：SPEC FR-15–18，FR-16 顺序
- **输出**：完整引擎；进度/日志事件；Run 数据发布；Pause/Resume API 保留
- **完成标准**：AC-15.*，AC-16.*，AC-17.*，AC-18.* 单测；连续失败熔断；抽检超差不停机；安全中止不回起点
- **SPEC**：§4.3

---

## P5 — 前端

### T18 — App 壳：Prism 应用、单实例、主题、Region 导航、侧栏、Dialogs/Toast
- **负责**：前端
- **依赖**：T0，T4；MahApps 包、Prism.DryIoc 8.1.97
- **并行组**：G5a
- **输入**：SPEC FR-38–39，§5.2；ARCH §1.2
- **输出**：`PrismApplication`（DryIoc）启动流程与单实例互斥；主窗口 Region（`ContentRegion`、`BoardPanelRegion`、`AlarmPanelRegion`，Region 类型位于 `Prism.Regions` 命名空间）与 `RequestNavigate` 导航；`ViewModelLocator` 关联；ViewModel 基于 `BindableBase`、命令用 `DelegateCommand` / `DelegateCommand<T>`（Prism 8 没有 `AsyncDelegateCommand`，异步命令按 ARCH §1.2 处理）；Light.Blue + #0B63CE Styles；导航项与权限灰显；板卡/告警侧栏骨架；确认框默认否（App 层 Dialogs，不用 Prism `IDialogService`）；Toast
- **完成标准**：AC-38.*，AC-39.1，AC-14.1；无权限项不可用；App 工程没有引用 CommunityToolkit.Mvvm
- **SPEC**：§4.10，§5，FR-14

### T19 — 登录窗 + IdleLock + 切换用户
- **负责**：前端
- **依赖**：T6，T18，T13（审计）
- **并行组**：G5a
- **输入**：SPEC FR-01，FR-05–07，§5.1
- **输出**：LoginWindow；维护快捷键；初始密码提示；空闲 15 分钟；对话框打开不锁
- **完成标准**：AC-01.1，AC-05.1，AC-06.1（UI），AC-07.*（可测部分）
- **SPEC**：§4.1，§5.1

### T20 — 运行监控页
- **负责**：前端
- **依赖**：T17，T18，T11（线体），T14（坐标/回零）
- **并行组**：G5b
- **输入**：SPEC FR-09–14，§5.3
- **输出**：开始/停止/回零引导；看板；日志 1000 行；坐标按页刷新（由 Region 导航的 `INavigationAware` 进入/离开驱动）；线体只读规则；无暂停按钮；界面订阅引擎事件用 `ThreadOption.UIThread`
- **完成标准**：AC-09–13，AC-10.2，AC-12.*；脏配置开始确认（联 T21）
- **SPEC**：§4.2

### T21 — 老化配置页
- **负责**：前端
- **依赖**：T7，T16，T18，T17（只读锁）
- **并行组**：G5b
- **输入**：SPEC FR-19–22，§5.5
- **输出**：步骤编辑/折叠/校验展示；寻限位；老化中只读；加载放弃确认；保存合并
- **完成标准**：AC-19.*，AC-21 UI 提示；与 T20 脏标志协作
- **SPEC**：§4.4，§5.5

### T22 — 手动调试页
- **负责**：前端
- **依赖**：T16，T18
- **并行组**：G5b
- **输入**：SPEC FR-23–25，§5.4
- **输出**：四区同屏；0.2s 刷新（由 `INavigationAware` 进入/离开驱动启停）；互锁提示；软行程确认默认否
- **完成标准**：AC-23.*，操作员不可用；离页停轮询
- **SPEC**：§4.5，§5.4

### T23 — 历史记录页
- **负责**：前端
- **依赖**：T10，T11，T18
- **并行组**：G5b
- **输入**：SPEC FR-35，§5.6
- **输出**：筛选 30 天/操作员；200 条；生成报表；导出 CSV
- **完成标准**：AC-35.*
- **SPEC**：§4.8，§5.6

### T24 — 操作日志页
- **负责**：前端
- **依赖**：T9，T18
- **并行组**：G5b
- **输入**：SPEC FR-37，§5.7
- **输出**：筛选；1000 条；完整性提示；导出
- **完成标准**：AC-37.2
- **SPEC**：§4.9，§5.7

### T25 — 账号管理页
- **负责**：前端
- **依赖**：T6，T18
- **并行组**：G5b
- **输入**：SPEC FR-08，§5.8
- **输出**：改己密；管理员增删重置
- **完成标准**：AC-08.1 UI
- **SPEC**：§4.1 FR-08，§5.8

### T26 — 板卡连接侧栏与标题栏状态
- **负责**：前端
- **依赖**：T14，T18
- **并行组**：G5c
- **输入**：SPEC §5.2；FR-26–27
- **输出**：已连接/中/复位/未连接/安全输入缺失；重连；复位（老化中禁止）
- **完成标准**：与后端状态一致的 UI 测例或手工脚本
- **SPEC**：§4.6，§5.2

### T27 — 告警侧栏与消音/清除
- **负责**：前端
- **依赖**：T8，T18，T15（灯可后台）
- **并行组**：G5c
- **输入**：SPEC FR-30–31，§5.2
- **输出**：列表；消音；清除全部
- **完成标准**：与 AlarmService 联调通过
- **SPEC**：§4.7

### T28 — 退出 / 切换用户 / 关机保护
- **负责**：前端
- **依赖**：T17，T18，T19
- **并行组**：G5c
- **输入**：SPEC FR-14
- **输出**：确认停老化收尾；SessionEnding 拦截文案
- **完成标准**：AC-14.2，AC-14.3
- **SPEC**：FR-14

### T29 — 前端权限与导航总装
- **负责**：前端
- **依赖**：T18–T25
- **并行组**：G5c
- **输入**：SPEC §2，FR-38
- **输出**：角色切换后导航刷新；中文角色名
- **完成标准**：操作员/工程师/管理员手工验收表勾选
- **SPEC**：§2，FR-38

---

## P6 — 发布与验收

### T30 — 自包含发布与 Inno 安装包
- **负责**：双端/发布（后端脚本为主）
- **依赖**：主功能可运行；图标/Inno/DLL 已纳入仓库（ARCH §0 #16，T0 提交）
- **并行组**：G6
- **输入**：SPEC §8.3；iss AppId；升级保留 Data/Burnin；首发版本 3.1.0（ARCH §0 #15）
- **输出**：`publish.ps1`、`package.ps1`、`AgingTool_Setup_x64.exe`；简体中文向导
- **完成标准**：干净机安装可启动；安装包与程序版本为 3.1.0；覆盖升级保留 Data 与 BurnIn.json；模板更新；互斥有效；发布产物包含 Prism 程序集与雷赛 DLL
- **SPEC**：§8.3，§9.4–5

### T31 — 现场数据兼容金样测试
- **负责**：后端
- **依赖**：T6，T7，T9，T10，T11，T14
- **并行组**：G6
- **输入**：SPEC §8.1；金样 Data/Burnin/ConfigHardware
- **输出**：自动化兼容测试套件 + 报告
- **完成标准**：旧账号/审计/历史/BurnIn/AxisTravel/硬件目录全部通过读写断言
- **SPEC**：§8.1

### T32 — 真机验收清单与执行（测试阶段）
- **负责**：后端支持 + QA（Vito 定责 D4）
- **依赖**：T15，T16，T17，T30
- **并行组**：G6（可后置）
- **输入**：SPEC §7.6；手册验证表
- **输出**：签字清单（急停、回路、门、光栅、屏蔽、掉线、回零、寻限位等）
- **完成标准**：清单项通过或明确风险接受；**不阻塞**编码合入主分支的日常开发
- **SPEC**：§7.6，§9.9

---

## 任务依赖简图（文字）

```
T0 → T1/T2 → T3/T4/T5（T4 依赖 T1、T2）
T1/T2/T3 → T6 T7 T8 T9 T10 → T11 → T12；T6+T8+T9 → T13
T1/T2/T3 → T16b；T1/T2/T3 → T14 → T15 → T16
T7+T14+T8+T16b → T17
T0+T4 → T18 → T19
T17+T18 → T20；T7+T16+T18 → T21；T16+T18 → T22
T10+T11+T18 → T23；T9+T18 → T24；T6+T18 → T25
T14+T18 → T26；T8+T18 → T27；T17+T18+T19 → T28；T18–T25 → T29
… → T30；… → T31；T15+T16+T17+T30 → T32
```

---

## 分派建议（给主 bot）

| 角色 | 优先任务包 |
|------|------------|
| 后端 A（平台） | T0–T5，T9，T30 |
| 后端 B（业务数据） | T6–T8，T10–T13，T31 |
| 后端 C（设备） | T14–T17，T16b |
| 前端 | T18–T29 |
| QA | T31 协助金样；T32 清单 |

---

*任务完成后须在 PR/验收单中勾选对应 AC 编号。变更 SPEC 时同步改本表依赖与完成标准。*

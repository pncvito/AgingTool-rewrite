# AgingTool 重写需求规格说明（SPEC）

> **文档用途**：指导在新仓库从零重写 AgingTool（独立机台老化测试上位机）。  
> **依据原则**：以参考软件实际行为为准；每条需求注明依据文件；资料未明确的内容列入「待确认」，不编造。  
> **参考来源**：`/workspace/agingtool-reference/`（对应 Vito 本机 D:\\AgingToolPrototype，git main `d8a5cf7`，2026-12-14）。  
> **本文档版本**：2026-12-14（定稿）  
> **范围约束**：本文档只描述行为与验收；不规定新仓库的目录结构或技术选型实现细节（非功能要求中与兼容性、构建发布相关的约束除外）。

---

## 1. 背景与目标

### 1.1 背景

AgingTool 是面向工业自动化机台的**独立机台老化测试上位机**：按老化配置自动循环执行多轴往复、气缸与 DI/DO 动作；运行前做安全预检；运行中实时监控进度与告警；结束后保存历史并生成 Excel 报表。现有实现为 .NET 10 WPF 模块化单体，数据全部本地 JSON，只连接真实雷赛运动控制卡（无生产仿真模式）。

老化流程、配置格式与界面行为对齐现场机台运控软件 OptoMotionLib「通用老化」及 OptoMotionFramework（HwManager / SystemManager），`BurnIn.json` 可与机台运控互相拷贝。

依据：`README.md`；`Update.md`「项目功能概述」；`INDEX.md` §1；`docs/01-架构与操作部署手册.md` 第一节。

### 1.2 重写目标

1. 在**新仓库从零实现**与现网行为等价（或经 Vito 确认后有意调整）的 AgingTool。
2. **兼容**现有硬件配置目录（ConfigHardware）、`BurnIn.json`、报表模板与生成文件命名、`Data/` 下账号/历史/审计/软行程等路径与格式，使现场可升级替换而无需手工迁移机台配置。
3. 保持工业 7×24 高负荷场景下的安全联锁、数据可靠性（原子写、中断补记、审计哈希链）与可安装部署方式。
4. 不以「复用旧仓库代码」为手段；以本文档与参考实现行为为验收基准。

### 1.3 非目标（见 §3.2）

本阶段不扩展新业务能力（远程监控、数据库、仿真生产模式、软件急停按钮等已被现网明确移除或排除的能力）。

---

## 2. 用户角色

| 角色 | 枚举值 | 权限摘要 | 依据 |
|------|--------|----------|------|
| 操作员 | `UserRole.Operator = 0` | 查看状态、开始/停止老化、查历史与操作日志、改自己的密码、编辑线体/工站（非老化中） | `IAuthService.cs`；`AuthService.PermissionTable` |
| 工程师 | `UserRole.Engineer = 1` | 操作员全部权限 + 手动调试 + 编辑老化配置（含自动寻限位） | 同上 |
| 管理员 | `UserRole.Admin = 2` | 工程师全部权限 + 账号管理（添加/删除/重置他人密码） | 同上 |

权限枚举（`Permission`）：

| 权限 | 谁拥有 | 用途 |
|------|--------|------|
| `ViewStatus` | 所有登录用户 | 运行监控、历史、账号管理页入口（改自己密码） |
| `StartAging` | 所有登录用户 | 开始老化、老化轴回零 |
| `ManualDebug` | 工程师及以上 | 手动调试页；自动寻限位也要求此权限 |
| `EditRecipe` | 工程师及以上 | 老化配置页编辑 |
| `ViewAuditLog` | 所有登录用户 | 操作日志页 |
| `ManageAccounts` | 仅管理员 | 添加/删除账号、重置他人密码 |

空闲锁定：工程师/管理员本机键盘鼠标空闲 **15 分钟**自动回到登录窗（操作员不锁定；有确认框打开时不锁定）。依据：`IdleLock.cs`；`Update.md` 2026-12-14 09:50 / 14:35。

---

## 3. 功能范围

### 3.1 这次重写要做（In Scope）

1. **登录与权限**：三级角色、PBKDF2 密码、账号 HMAC 签名、失败锁定、空闲锁定、维护快捷键、账号管理。
2. **运行监控**：开始/停止当前 `BurnIn.json`、进度看板、机台信息与线体工站、运行日志、轴坐标、老化轴回零引导、退出/关机保护、单实例。
3. **老化引擎**：状态机、预检、循环/时长模式、步骤串并行、失败熔断、定位抽检、收尾、DryRun、安全中止。
4. **老化配置编辑**：与机台运控同格式的 `BurnIn.json`；步骤/轴/气缸/DO/DI；即时校验；自动寻限位与软行程。
5. **手动调试**：轴组操作、Jog/相对/绝对、气缸、DI/DO；与老化/安全互锁。
6. **运动控制**：雷赛 BAC632E / SMC300（LTSMC）、EMC5000E（LTDMC）；硬件配置读取；回零三类轴；通讯心跳；驱动调用串行化。
7. **告警与三色灯**：告警面板消音/清除；红/绿/黄灯与蜂鸣器规则。
8. **历史与报表**：30 秒快照、按日历史、精度明细 365 天、Excel 日报表、CSV 导出、中断补记。
9. **操作日志**：JSONL + 哈希链、查询与 CSV 导出、完整性提示。
10. **构建发布**：警告即错误的构建与测试；自包含发布；Inno 安装包（保留 Data/Burnin 升级）。

### 3.2 这次重写不做（Out of Scope）

| 不做 | 说明 | 依据 |
|------|------|------|
| 生产环境仿真模式 | 程序只连真机；仿真仅允许存在于测试替身 | `AGENTS.md`；`MotionModule.cs` |
| 软件急停按钮 | 急停靠机台物理急停（须经安全继电器） | `docs` 三.2；`Update.md` |
| 内嵌远程监控 Web API | 已从现网删除 | `Update.md` 2026-12-11 14:40 |
| 多配方选择 | 只运行当前 `BurnIn.json`，不再选配方；旧 `Data/Recipes/`、旧根目录 `Burnin.json` 不用 | `docs` 三.1；`AppPaths.cs` |
| 数据库 | 数据全部本地 JSON/JSONL/Excel | `README.md` |
| 读取 Point/ 与 PointRecipeNameSetting.json | 硬件配置中存在也不读 | `INDEX.md` §4；`docs` |
| 改动参考目录代码或在本阶段写重写代码 | 本任务仅产出 SPEC | 任务约束 |

### 3.3 有意保留但界面不可达的能力（已确认）

引擎存在 `PauseAsync` / `ResumeAsync` 与 `Paused` 状态；物理启动按钮（DiFuncType=1）仅在 **Paused** 时调用 `ResumeAsync`；**界面没有暂停按钮**，生产代码中除测试外未发现 `PauseAsync` 调用方。已确认结论（§9 第 1、7 条）：保持现状，保留引擎的暂停能力，界面不加暂停按钮；物理启动按钮只能在暂停时继续，不能从空闲启动。

依据：`AgingEngine.cs`；`SafetyMonitor.cs` L183–184；`RunMonitorViewModel.cs` 注释「同参考只有开始 / 停止，没有暂停 / 继续」。

---

## 4. 功能需求与验收标准

编号约定：`FR-xx` 功能需求，`AC-xx` 可测试验收标准。每条注明主要依据。

### 4.1 登录与权限（Auth）

**FR-01 启动登录**  
启动后先显示登录窗口（用户名、密码），登录成功后再显示主窗口。  
依据：`App.xaml.cs`；`LoginWindow.xaml`；`docs` 三.0。

- **AC-01.1** 未登录不能进入主窗口功能页。
- **AC-01.2** 首次运行仅生成账号 `admin` / 初始密码 `admin`（`AuthService.BuiltInAdmin` / `DefaultAdminPassword`）。

**FR-02 密码存储**  
密码使用 PBKDF2-SHA256 加盐哈希，格式 `PBKDF2$迭代次数$盐$哈希`，默认迭代 100000，盐 16 字节，哈希 32 字节；密码长度不限，仅要求非空。兼容旧版无盐 SHA256，登录成功后透明升级。  
依据：`AuthService.HashPassword` / `VerifyPassword`。

- **AC-02.1** 新保存的密码哈希以 `PBKDF2$` 开头且能用正确密码校验、错误密码失败。
- **AC-02.2** 空密码创建/改密被拒绝。

**FR-03 账号防篡改**  
每条账号带 HMAC-SHA256 签名，密钥 `Data/Auth/accounts.key`（32 字节随机，十六进制）；签名不符的账号不能登录/改密/重置。账号文件丢失后可恢复默认 admin，并记操作日志告警。  
依据：`AuthService`；`AppPaths.AccountsKey`；`Update.md` 2026-12-11 10:40。

- **AC-03.1** 手工修改 `accounts.json` 中角色或密码哈希后，该账号登录失败并有「签名」相关提示/日志。
- **AC-03.2** 删除账号文件后重启可登录默认 admin，且审计中有账号文件校验记录。

**FR-04 登录失败锁定**  
同一账号名（不区分大小写）连续输错 5 次，锁定 1 分钟；维护快捷键不受影响；失败计数重启进程清零。账号不存在时也做假哈希校验（防账号枚举时序）。  
依据：`AuthService.MaxFailedLogins` / `LoginLockout`。

- **AC-04.1** 连续 5 次错误密码后，第 6 次在 1 分钟内即使密码正确也失败并提示锁定。
- **AC-04.2** 锁定到期后可用正确密码登录。

**FR-05 初始密码提醒**  
用初始密码登录 admin 时，`LoginResult.UsesDefaultPassword=true`，界面提示尽快修改。  
依据：`AuthService.LoginAsync`；`App.xaml.cs`。

- **AC-05.1** admin+admin 登录后出现改密提醒；修改密码后再登录不再提醒。

**FR-06 维护快捷键**  
登录窗口 Ctrl+Shift+Alt+F8 免密登录 admin，**始终启用**；每次使用记操作日志。原 `Data\Auth\settings.json` 开关失效。  
依据：`IAuthService.LoginWithoutPasswordAsync` 注释；`Update.md` 2026-12-11 12:17。

- **AC-06.1** 快捷键可直接进入主窗口为 admin。
- **AC-06.2** 操作日志出现快捷键免密登录记录。

**FR-07 空闲锁定**  
工程师/管理员系统空闲 ≥15 分钟回到登录窗（与切换用户相同，老化继续）；操作员不锁；`Dialogs.IsOpen` 或其它可见对话框打开时不锁；检查间隔 30 秒。  
依据：`IdleLock.cs`；`App.StartIdleLock`；`Update.md` 2026-12-14 14:35。

- **AC-07.1** 工程师空闲 15 分钟后回到登录，老化状态仍为运行（若原先在跑）。
- **AC-07.2** 确认框打开超过 15 分钟不锁定；关闭后再计 15 分钟。
- **AC-07.3** 操作员空闲不锁定。

**FR-08 账号管理**  
所有用户可改自己密码（需旧密码）。管理员可：添加账号（去首尾空格后非空、≤32 字符、不区分大小写不重名、密码非空）、删除账号（不能删当前登录与内置 admin，至少保留一名管理员）、重置他人密码。  
依据：`IAuthService`；`AccountViewModel`；`docs` 三.0。

- **AC-08.1** 非管理员看不到或无法执行添加/删除/重置他人。
- **AC-08.2** 删除当前用户或 admin 失败；重名（大小写不同）失败。
- **AC-08.3** 重置他人密码后可用新密码登录。

---

### 4.2 运行监控（RunMonitor）

**FR-09 运行当前配置**  
开始老化读取并运行 `Burnin\Config\BurnIn.json`，界面不提供配方选择。  
依据：`docs` 三.1；`AppPaths.BurnInConfigFile`。

- **AC-09.1** 开始后引擎使用磁盘上已保存的 BurnIn.json 内容；配置页未保存修改不自动写入本次运行（见 FR-19）。

**FR-10 开始 / 停止**  
仅「开始老化」「停止老化」。停止取消流程并使进行中的运动减速停止；全轴急停仅用于安全路径。停止对所有登录用户开放；开始需要 `StartAging`。界面无暂停按钮。  
依据：`RunMonitorViewModel`；`docs` 三.1。

- **AC-10.1** 空闲可开始；运行/预检中可停止并最终进入 Stopped（或安全中止 Faulted）。
- **AC-10.2** UI 无「暂停」控件。

**FR-11 老化轴回零**  
提供「老化轴回零」：按 `HomeOrder`（1~4）分批回零，用于老化轴。开始时若有轴未回零，弹窗引导回零，完成后自动继续启动。试运行或安全输入配置不完整时不弹引导，由预检报原因。老化已开始或安全输入不完整时，回零与寻限位被拒绝。回零中每 50ms 检查急停/回路/门/光栅；被停止或急停则回零失败、不写坐标、不标已回零。  
依据：`docs` 三.1；`AGENTS.md`；`Update.md` 2026-12-14 10:05。

- **AC-11.1** 未回零轴存在时开始会引导回零；回零成功后自动进入预检/运行。
- **AC-11.2** 回零中按停止 → 回零失败且 `IsHomed` 仍为 false。
- **AC-11.3** 安全输入缺失时回零按钮拒绝并提示。

**FR-12 看板内容**  
显示：循环数与进度条（运行绿/故障红/其余蓝）；已用与预计剩余时间（循环模式按平均单轮，时长模式按计划；>24h 显示总小时）；统计（轴循环/气缸/DO/DI/报警/定位超差等）；机台编号/型号/控制卡/\$type、线体工站；运行日志最近 1000 行（毫秒时间）；老化轴实时坐标。离开运行监控页时老化中不再为看板读坐标；回到页面立即刷新。  
依据：`docs` 三.1；`Update.md` 2026-12-14 18:05。

- **AC-12.1** 运行中进度与统计随轮次更新；日志不超过界面 1000 行保留策略。
- **AC-12.2** 切到其它页后坐标停止刷新；切回后恢复。

**FR-13 线体 / 工站**  
手填，存 `Data/settings.json` 的 `LineStation`；老化预检/运行/暂停/停止中不可改；连续修改按顺序串行写入，失败回滚界面到上次成功值。  
依据：`BurnInReportService.ReportSettings`；`RunMonitorViewModel.SaveLineStationAsync`；`Update.md` 2026-12-14 18:05。

- **AC-13.1** 修改后文件内容与界面一致；运行中控件只读。
- **AC-13.2** 快速连改不会出现文件与界面长期不一致。

**FR-14 退出与关机保护**  
老化中关闭主窗或切换用户需确认；确认后停止老化并做收尾。老化/复位板卡/一键回零/寻限位进行中拦截 Windows 关机/注销（可「仍要关机」）。单实例互斥名 `Global\AgingTool.App`。  
依据：`App.xaml.cs`；`docs` 三.1；`AgingTool.iss` `AppMutex`。

- **AC-14.1** 第二实例启动提示已在运行并退出。
- **AC-14.2** 老化中点关闭出现确认；取消则继续运行。
- **AC-14.3** 老化中触发注销被拦截并显示原因文案（与现网一致语义）。

---

### 4.3 老化引擎（Aging）

**FR-15 状态机**  
状态：`Idle → Prechecking → Running ⇄ Paused → Stopping → Stopped / Faulted`。切换经原子 `TryTransition`；只能从 Idle/Stopped/Faulted 启动；`StopAsync` 可中断预检（期间保持 Stopping）。  
依据：`AgingEngine.cs`；`AGENTS.md`。

- **AC-15.1** 重复 Start 在非允许状态被拒绝。
- **AC-15.2** 预检中 Stop 最终为 Stopped，且不会进入 Running。

**FR-16 预检顺序**（非 DryRun 完整路径；与代码一致）  
1. 连接板卡（未连接则 Connect；DryRun 要求已连接否则失败）  
2. 安全输入配置完整（非 DryRun）  
3. 安全信号可读且无 BlockingReason  
4. 屏蔽输出检查（非 DryRun）  
5. 硬件引用核对（轴组/轴/速度档 MoveVel>0、气缸、DI/DO、同一步骤轴/气缸 DO 冲突等）  
6. 软行程  
7. 所有轴静止  
8. 老化用到的轴已回零  
9. （非 DryRun）清报警并使能  
10. （非 DryRun）用到的气缸复位缩回（超时 5 秒）  

依据：`AgingEngine.RunPrecheckAsync`（约 L530–620）。

- **AC-16.1** 任一步失败 → Faulted（或已被停止则按取消），有明确中文原因，不进入 Running。
- **AC-16.2** DryRun 跳过使能、气缸复位、运动与输出，但仍要已连接板卡并做安全/引用类只读检查（与代码分支一致）。
- **AC-16.3** 单元测试可覆盖：未回零、轴在动、安全输入缺失、软行程越界、硬件名不存在等。

**FR-17 循环执行**  
每轮：各启用步骤依次执行；步骤开始先移安全轴到安全位；然后轴往复、气缸、DO、DI 并行；任一项失败取消同步骤其余动作。运行模式：循环次数或计划时长（暂停不计时）。单次运动超时 120 秒。连续失败达 `MaxConsecutiveFailures`（缺省 1；≤0 不限）→ Faulted。定位抽检：容差>0 时按间隔抽检，超差只记录不停机。  
依据：`AgingEngine`；`BurnInConfig`；`docs` 三.3。

- **AC-17.1** 两步骤串行；同步骤多轴并行完成后再进下一步。
- **AC-17.2** MaxConsecutiveFailures=1 时首次动作失败结束为故障。
- **AC-17.3** 抽检超差增加统计/事件但状态仍可 Running。

**FR-18 结束收尾**  
正常完成、用户停止或一般故障：关闭配置中的 DO，收尾轴回起点（单轴超时 120s）。安全中止，或减速停被拒/无法确认停稳：不自动回起点，结束本次运行。  
依据：`docs` 三.3；`Update.md` 2026-12-14 10:05。

- **AC-18.1** 用户停止后 DO 关闭且收尾轴回到起点（无安全中止时）。
- **AC-18.2** 急停中止后不执行回起点收尾。

---

### 4.4 老化配置（Recipe / BurnInConfig）

**FR-19 配置文件与编辑**  
路径：`Burnin\Config\BurnIn.json`，字段与机台运控一致（见 §6）。可添加/命名/启用禁用/删除/折叠步骤；步骤内可加轴（含安全轴）、气缸、DO、DI；同一步骤气缸与其 DO 互斥。即时校验；保存前校验失败不保存。加载放弃未保存修改（确认框默认「否」）。老化进行中整页只读。有未保存修改时开始老化先确认；继续则本次仍用磁盘配置。  
依据：`BurnInConfig.cs`；`BurnInConfigViewModel`；`docs` 三.3；`Update.md` 2026-12-14 14:35。

- **AC-19.1** 校验失败点保存 → 文件不变且错误步骤展开可见。
- **AC-19.2** 老化 Running 时所有编辑控件禁用，保存 API 拒绝。
- **AC-19.3** 未保存时开始 → 确认「否」不开始；「是」开始且磁盘文件未被未保存内容覆盖。

**FR-20 仅文件维护字段**  
界面不显示，保存时原样保留：`MutexGroups` / 轴 `MutexGroup`、`EndStep`、`MaxConsecutiveFailures`、`StopOnDiAssertFail`、`StopOnAxisAlarm`、`DryRun`。  
依据：`BurnInConfig.cs` 注释；`docs` 三.3。

- **AC-20.1** 手工在 JSON 写入上述字段后，经 UI 改 RepeatTimes 并保存，上述字段仍存在且值不变（合并保存语义）。

**FR-21 自动寻限位**  
工程师+；参数：寻限位安全距离缺省 2、最大寻找行程缺省 1000；全部轴或单行；安全轴不寻；需已回零、板卡已连、安全信号正常、轴静止。过程与失败条件见 `docs` 三.3（限位触发、退回安全距离、行程过小等）。结果写入页面待保存，并写入 `Data\AxisTravel.json`。与开始老化/回零/复位互斥；期间配置页可停；手动调试仅允许停止。  
依据：`docs` 三.3；`DebugService`；`Update.md`。

- **AC-21.1** 寻限位成功后对应行起点/终点更新且提示未保存；AxisTravel.json 出现该轴 Min/Max。
- **AC-21.2** 未回零时拒绝并提示先回零。
- **AC-21.3** 寻限位中手动 Jog 被拒绝。

**FR-22 软行程预检**  
`AxisTravel.json` 有记录的轴：往复起终点、安全位、收尾起点越界则预检失败；文件损坏或无读权限不能开始；每轴必须同时有 Min 与 Max，禁止空名/重复名；允许 `//` 注释。没寻过的轴不查。手动相对/绝对越界弹窗确认（默认否）；点动不查。  
依据：`JsonAxisTravelStore`；`AgingEngine.FindTravelError`；`Update.md` 2026-12-14 10:05 / 09:50。

- **AC-22.1** 起点大于 Max 时开始预检失败并指明轴与范围。
- **AC-22.2** 损坏的 AxisTravel.json → 不能开始并提示读取失败。

---

### 4.5 手动调试（Debug）

**FR-23 四区同屏**  
轴组操作与轴状态；手动调试+控制手柄（Jog/相对/绝对+速度类型）；气缸；DI 状态与 DO 开关。工具栏：停止所有电机、清除所有轴组故障、刷新。页面可见时约 0.2s 刷新，离开停止。  
依据：`docs` 三.2；`ManualDebugView.xaml`。

- **AC-23.1** 工程师可进入；操作员无手动调试导航或进入后无操作权限。
- **AC-23.2** 切离页面后不再轮询；切回恢复。

**FR-24 轴操作**  
回零；设零点（仅绝对值编码器轴，确认后可选写回 Axis.Json，写前备份到硬件配置目录 Backup，保留首次原始+最近 10 份）；清除；使能（同时清报警）。Jog：按下运动松开停，切页也停；停不下重试 2 次再全轴急停。相对/绝对只下发不等到位。方向键下发期间重复按下忽略。  
依据：`docs` 三.2；`Update.md` 2026-12-11 15:50。

- **AC-24.1** 非绝对值轴无「设零点」或执行失败提示。
- **AC-24.2** 保存 Axis.Json 前 Backup 目录出现备份文件。

**FR-25 调试互锁**  
老化进行中、急停、安全回路断开：禁止手动运动与输出（停止与状态读取允许）。回零/寻限位进行中：只允许停止。门开或光栅遮挡：Jog/相对/绝对限速为最大速度 10%（`DoorOpenSpeedRatio=0.1`）；回零/寻限位等拒绝。启用门/光栅检测时，对应屏蔽输出只能关不能开。板卡未连接时操作失败，不自动开卡。  
依据：`DebugService`；`docs` 二.4–二.5；`Update.md` 2026-12-14 09:50。

- **AC-25.1** Running 时 Jog 失败并有互锁提示，Stop 仍可用。
- **AC-25.2** 开门且门检测启用时，下发速度不超过 MaxVel×0.1。
- **AC-25.3** 试图打开屏蔽输出被拒绝（检测启用时）。

**FR-26 气缸与 DO**  
气缸伸出/缩回/动作，传感器到位超时 5 秒；原位与到位不是恰好一个有信号时报警指示。DO On/Off 直接输出。  
依据：`DebugService.CylinderTimeoutSeconds`；`docs` 三.2。

- **AC-26.1** 模拟/测试替身下超时 5 秒返回失败。

---

### 4.6 运动控制与板卡（Motion）

**FR-27 自动连接**  
启动后后台连接板卡（`MC.json` 中 `AutoOpen` 为 false 除外）。标题栏显示状态；可「重新连接」「复位板卡」。复位期间视为未连接。  
依据：`HardwareConnectionService`；`docs` 二；`AGENTS.md`。

- **AC-27.1** AutoOpen true 且配置有效时启动后状态变为已连接或显示失败原因。
- **AC-27.2** hardware.json 无效时不使用缺省目录真连，显示未配置/无效原因（`MotionModule` 使用 `UnavailableMotionAdapter`）。

**FR-28 板卡与驱动**  
支持 BAC632E/SMC300（LTSMC.dll）、EMC5000E（LTDMC.dll）；EMC 需 `脉冲当量配置.ini`。通讯心跳连续 3 次失败判定掉线，关闭板卡并清除回零标志。所有驱动调用串行。到位/回零状态连续读失败 5 次停轴判失败。  
依据：`LeadshineMotionAdapter` `LinkFailLimit=3` `StatusReadFailureLimit=5`。

- **AC-28.1** 心跳失败满 3 次 → IsConnected false，安全监控侧中止老化并严重告警（联调/测试替身可模拟）。

**FR-29 回零类型**  
绝对值编码器轴、EtherCAT 伺服轴、脉冲轴各有对应回零流程；回零超时 120 秒。  
依据：`docs` 二；`LeadshineMotionAdapter.HomeTimeout`。

- **AC-29.1** 三类轴在测试替身或文档化的假卡上能走完成功/失败路径（具体硬件联调见真机验证）。

---

### 4.7 告警与三色灯（Alarm / TowerLight）

**FR-30 告警面板**  
可「消音」（只停蜂鸣器）与「清除全部告警」。安全信号保持期间告警保持；清除后信号仍在会重报。  
依据：`docs` 二.4；`TowerLightService` 注释；`Update.md` 2026-12-14 18:05。

- **AC-30.1** 消音后蜂鸣器停、红灯在告警未清前可保持。
- **AC-30.2** 清除后急停仍按下 → 急停告警再次出现。

**FR-31 三色灯**  
严重告警或故障停机且有未清除错误 → 红灯+蜂鸣；老化运行中 → 绿灯；其余 → 黄灯；退出全部熄灭。状态不变时约每 5 秒重写输出。DO 名：`TriColorGreenLight` / `TriColorYellowLight` / `TriColorRedLight` / `Buzzer`。  
依据：`TowerLightService.cs`。

- **AC-31.1** Running 且无严重告警 → 绿灯写 true（有该 DO 时）。
- **AC-31.2** 进程退出后灯与蜂鸣器关闭。

---

### 4.8 历史与报表（History / Report）

**FR-32 历史持久化**  
运行中每 30 秒快照；结束写最终记录；按日 `Data/History/yyyy-MM-dd.json`；精度明细 `Data/History/Accuracy/{RunId}.json`，启动时删修改时间超过 365 天的明细；日文件永久保留。损坏备份为 `.corrupt`。  
依据：`AppPaths`；`HistoryRetention.AccuracyRetention`；`docs` 三.4。

- **AC-32.1** 运行 >30 秒可在日文件见到未结束快照（EndTime 空）。
- **AC-32.2** 超过 365 天的明细文件启动后被删除。

**FR-33 中断补记**  
异常退出/断电后，下次启动将未结束运行补记为「中断」（失败，原因含程序异常退出或断电）；仅最近 30 天内开始的运行补记；并重生成该结束日报表。  
依据：`HistoryRecorder.InterruptedLookback`；`docs` 三.4；`Update.md` 2026-12-11 14:40。

- **AC-33.1** 模拟快照未结束 + 重启补记后状态为中断且报表含该条。

**FR-34 Excel 报表**  
结束时按模板 `Burnin\Report\BurnInReportTemplate.xlsx` 生成 `BurnInReport_yyyyMMdd.xlsx`（按结束日汇总当天全部结束的运行；跨天计入结束日；原子替换；占用则提示重试不另存时间戳副本）。含报表信息、联动老化运行记录、定位精度记录（当天最近 10 万行）。监控页与历史页可手动生成当天报表。  
依据：`docs` 三.4；`BurnInReportService`。

- **AC-34.1** 结束后指定路径生成 xlsx，同日再次生成覆盖。
- **AC-34.2** 模板缺失时有明确失败提示（不静默）。

**FR-35 历史查询与 CSV**  
默认最近 30 天；可按操作员过滤；界面最新 200 条；导出 CSV：UTF-8 BOM，`CsvField.Escape` 防公式注入（`=+-@` 与 Tab/CR 开头加单引号）。  
依据：`HistoryViewModel.DefaultDays`；`CsvField.cs`；`docs` 三.4。

- **AC-35.1** 导出文件以 BOM 开头；单元格以 `=` 开头的文本变为 `'=` 形式。
- **AC-35.2** 界面列表不超过 200 条，导出为筛选全量。

---

### 4.9 操作日志（Audit）

**FR-36 记录范围**  
记录人工操作与被互锁拒绝的操作；登录成功/失败/快捷键；老化状态关键节点；告警；板卡连接/复位；配置保存/加载；报表/CSV；线体工站；关机拦截；寻限位等（详见 `AGENTS.md` 操作日志段）。未登录用户记「系统」。  
依据：`OperationLogService`；`docs`「操作日志」。

- **AC-36.1** 登录失败、被拒的 Jog、保存配置等均可查到对应类别记录。

**FR-37 存储与完整性**  
`Data\Audit\yyyy-MM-dd.jsonl`，只追加，永久保留；`Prev`/`Chain` 哈希链；查询时校验范围并在提示行显示篡改/缺失；旧格式与断电半行不计异常。`Record` 异步队列写入，不阻塞急停路径。  
依据：`AGENTS.md`；`docs` 操作日志。

- **AC-37.1** 手工改某一行内容后查询提示被修改。
- **AC-37.2** 界面最多显示最新 1000 条；导出为筛选全量到 `Burnin\Report\OperationLog_*.csv`。

---

### 4.10 应用壳与导航

**FR-38 主窗口导航**  
左侧：运行监控、手动调试、老化配置、历史记录、操作日志；底部选项：账号管理。无权限的导航项不可用（按 Permission）。标题栏：板卡状态、当前用户中文角色、切换用户；板卡连接侧栏；告警侧栏。配色：MahApps 浅色 Light.Blue，强调色 #0B63CE（已确认结论，§9 第 2 条：继续用 WPF + MahApps.Metro，Light.Blue，强调色 #0B63CE）。  
依据：`MainWindowViewModel.BuildNavItems`；`AGENTS.md` UI。

- **AC-38.1** 操作员看不到或无法进入手动调试/老化配置编辑。
- **AC-38.2** 标题栏角色显示为「管理员/工程师/操作员」中文，非枚举名。

**FR-39 确认框默认否**  
所有是/否确认缺省按钮为「否」（含软行程确认、设原点、放弃未保存修改、退出确认等）。  
依据：`Dialogs.cs`；`Update.md` 2026-12-14 14:35。

- **AC-39.1** 弹出确认时直接回车不执行危险操作。

---

## 5. 界面页面

### 5.1 登录窗口（`LoginWindow.xaml`）

| 项 | 内容 |
|----|------|
| 内容 | 软件标识/名称、用户名、密码、登录按钮 |
| 操作 | 密码登录；Ctrl+Shift+Alt+F8 免密 admin |
| 状态 | 错误提示；锁定倒计时提示；登录成功关闭并进入主窗 |

### 5.2 主窗口（`MainWindow.xaml`）

| 区域 | 内容与操作 |
|------|------------|
| 标题栏 | 板卡状态（可含「安全输入缺失」）、用户名（角色中文）、切换用户 |
| 板卡侧栏 | 配置目录/机台/板卡/轴数/安全选项；重新连接；复位板卡 |
| 告警侧栏 | 活动告警列表；消音；清除全部告警 |
| 导航 | 见 FR-38 |
| 内容区 | 当前页 ViewModel-First 展示 |

### 5.3 运行监控

- 按钮：老化轴回零、开始老化、停止老化  
- 看板：循环/进度/时间/统计/机台信息/线体工站（可编辑性随状态）/运行日志/轴坐标  
- 状态文案：预检中、运行中、已暂停、停止中、已停止、故障等（与 `AgingEngineState` 对应）

### 5.4 手动调试

- 上：轴组选择 + 停止所有电机 / 清除故障 / 刷新  
- 左：轴状态表（位置、编码器、正/负限位、原点、报警、运行、已回零；回零/设零/清除/使能）  
- 右：速度类型、速度值、Jog/相对/绝对、控制手柄（仅显示轴组已配置方向）  
- 下：气缸卡片、DI 列表、DO 开关  
- 互锁时操作失败有提示；页面 0.2s 刷新

### 5.5 老化配置

- 运行设置：模式、循环次数或时长、定位容差、抽检间隔、寻限位安全距离/最大行程、全部轴寻限位/停止寻限位  
- 步骤卡片：名称、启用、折叠、增删轴/气缸/信号行；轴行含寻限位  
- 保存/加载；未保存提示；校验错误展示；老化中只读横幅

### 5.6 历史记录

- 筛选：起止日期（默认 30 天）、操作员、查询/全部  
- 表格最新 200 条；运行中/完成/停止/故障/中断等结果标签  
- 生成当天报表、导出 CSV

### 5.7 操作日志

- 筛选：日期（默认今天）、用户、类别、关键字  
- 最新在前，失败标红，最多 1000 条；完整性提示；导出 CSV

### 5.8 账号管理

- 所有人：修改自己密码  
- 管理员：账号列表；添加（用户名/密码/角色）；选中后重置密码、删除  

依据：`docs` 第三节；各 `Views/*.xaml`；`Update.md` 2026-12-11 UI 改版条目。

---

## 6. 配置文件和数据约定

路径均相对**程序目录**（安装后即 `{app}`；开发时主程序输出 `src\Bin`），除非写明绝对缺省。

### 6.1 路径一览（`AppPaths.cs`）

| 路径 | 用途 |
|------|------|
| `Data/` | 根数据目录 |
| `Data/Auth/accounts.json` | 账号列表 |
| `Data/Auth/accounts.key` | HMAC 密钥 |
| `Data/settings.json` | `{ "LineStation": "..." }` |
| `Data/hardware.json` | 可选 `{ "ConfigDirectory": "..." }` |
| `Data/AxisTravel.json` | 软行程 |
| `Data/History/yyyy-MM-dd.json` | 日历史 |
| `Data/History/Accuracy/{RunId}.json` | 精度明细 |
| `Data/Audit/yyyy-MM-dd.jsonl` | 操作日志 |
| `Data/Logs/` | Serilog：按天，单文件 >50MB 滚动，最多 30 个 |
| `Burnin/Config/BurnIn.json` | 老化配置 |
| `Burnin/Report/BurnInReportTemplate.xlsx` | 报表模板 |
| `Burnin/Report/BurnInReport_yyyyMMdd.xlsx` | 日报表 |
| `Burnin/Report/OperationLog_*.csv` | 审计导出 |

硬件配置目录：缺省 `D:\MotionConfig\ConfigHardware`；可由 `Data\hardware.json` 的 `ConfigDirectory` 指定（相对路径相对程序目录）。**文件存在但无效时**：`HardwareConfigLocation.Error` 非空，`MotionModule` 注入 `UnavailableMotionAdapter`，**不采用缺省目录真实配置**（尽管 `Directory` 字段字面量仍可能是缺省路径字符串——以 Error 为准）。  
依据：`HardwareConfigLocation.cs`；`MotionModule.cs`。

### 6.2 硬件配置文件

| 文件 | 必需 | 说明 |
|------|------|------|
| `MC.json` | 是 | `$type` 板卡类型、IP、卡号、Equiv 脉冲当量、`AutoOpen` 等 |
| `Axis.Json` | 是 | 轴通道、类型、回零、到位校验 |
| `Speed.json` | 是 | 速度档（含 MoveVel 等） |
| `DI.json` / `DO.json` | 可选 | `DiFuncType`：0 None，1 Start，2 Stop，3 EStop，4 Reset，5 Door，6 Grating，7 Custom；安全回路靠名称 `SafetyCircuitStatus` |
| `Cylinder.Json` | 可选 | 双电控气缸 |
| `AxisGroup.Json` | 可选 | 轴组；老化按「组名+组内索引 0~5」引用 |
| `MachineSetting.Json` / `MachineType.json` | 可选 | MachineId/Name、`IsDoorEnable`/`IsGratingEnable` |
| `脉冲当量配置.ini` | EMC 必需 | 见 `EmcConfigFileName` |
| `Point/`、`PointRecipeNameSetting.json` | 不读 | — |

约定：IO 低电平有效再叠加 `ValueNegation`；调试页轴号/IO 号=物理通道。  
样例：`tests/Unit/Fixtures/ConfigHardware_EpIQC_1045/`（机台 1045-001，EPIQC，McBAC632E，门/光栅检测关闭）。

屏蔽输出名：`SafetyDoorShielding` / `GratingShielding`（代码常量 `ShieldOutputs`）。打开板卡时按 MachineSetting 写入。

### 6.3 BurnIn.json 字段（`BurnInConfig.cs`）

| 字段 | 默认 | 说明 |
|------|------|------|
| `RepeatTimes` | 1 | 循环次数 |
| `Tasks` | [] | 步骤列表 |
| `MutexGroups` | [] | 仅文件 |
| `EndStep` | null | null=所有启用往复轴；[]=不收尾 |
| `RunMode` | Cycle=0 | Duration=1 |
| `DurationHours` | 0 | 时长模式小时 |
| `DryRun` | false | 仅文件 |
| `MaxConsecutiveFailures` | 1 | ≤0 不限 |
| `StopOnDiAssertFail` | true | 仅文件 |
| `StopOnAxisAlarm` | true | 仅文件 |
| `AccuracyTolerance` | 0 | ≤0 不抽检 |
| `AccuracySampleInterval` | 10 | 每 N 轮 |

`BurnInTask`：`TaskName`、`Enabled`、`Axes`、`Cylinders`、`DiSignals`、`DoSignals`、`SafeAxes`。  
轴：`AxisGroup`、`AxisIndex`、`AxisName`、`StartPos`/`EndPos`/`SafePos`、`SpeedName` 默认 `WorkSpeed`、`MutexGroup`、`Enabled`、`Remark`、`LoadStatus`。  
气缸/DO：`DelayMs` 默认 500。  
DI：`SampleSeconds` 默认 4（≤0 时引擎按 4 秒）、`MinToggleCount`、`ExpectedLevel`（-1/0/1）。

### 6.4 写入约定

- 原子写：临时文件 → `Flush(true)` → `Move` 覆盖；替换失败重试 10×100ms（`AtomicFile`）。  
- JSON：`WriteIndented=true`，属性名大小写不敏感；AxisTravel 允许注释。  
- 损坏策略：无法解析时备份 `.corrupt` 后新建/拒绝使用（BurnIn/历史等，见各 Store）。  
- CSV：UTF-8 BOM + `CsvField.Escape`。

### 6.5 废弃路径

- 根目录旧 `Burnin.json`、`Data/Recipes/` 不再使用。  
- `Data\Auth\settings.json` 维护开关不再读取。

---

## 7. 安全行为要求

仅列现网已有行为；不新增未实现的「安全理想」。

### 7.1 安全信号扫描（`SafetyMonitor`）

- 板卡连接后每 **20ms** 扫描；急停立即生效；其它信号去抖连续 3 次（约 60ms）。  
- 约每秒检查通讯（50 次扫描）。  
- 急停 / 安全回路断开：中止老化 → 急停全轴 → 关气缸；告警。无 `SafetyCircuitStatus` 输入则不检测回路（2026-12-14 18:30）。  
- 安全门(5)/光栅(6)：老化中中止为故障；非老化中减速停所有轴并告警。  
- 停止按钮(2)：停止老化。  
- 启动按钮(1)：**仅 Paused 时 Resume**；不能从 Idle 直接启动。  
- 复位按钮(4)：清除告警。  
- 安全输入连续 5 次读取失败：中止老化并严重告警；连续 5 次成功才清该告警。  
- 刚进入 Running 时若去抖后信号已触发，同样中止。

### 7.2 安全输入配置

- 至少配置急停(DiFuncType=3)或安全回路输入之一；启用门/光栅检测时必须有对应 DI。  
- 缺失时预检拒绝（DryRun 除外）；标题栏「安全输入缺失」。

### 7.3 屏蔽输出与开门限速

- 见 §6.2 与 FR-25/FR-16。  
- 开门/光栅遮挡：手动速度 ×10%；回零/寻限位拒绝。

### 7.4 运动安全升级

- 轴停不下或无法确认停稳 → 急停全轴。  
- 点动松开停不下 → 重试 2 次 → 急停。  
- 回零全程检查停止/急停。  
- 无软件急停按钮。

### 7.5 权限与数据完整性

- 账号签名、审计哈希链、操作员 Windows 账号仍可写 Data（文档建议 OS 层加固，非软件功能）。  
依据：`docs` 部署建议。

### 7.6 真机验证

`docs` 二.5 要求上线前真机验证拔线、急停回路、屏蔽、开门停轴等——重写交付同样需要；不在本文把未在软件内自动化的项写成已实现功能。

---

## 8. 非功能要求

### 8.1 兼容性

- **必须**能读取现场现有 ConfigHardware 目录与 `BurnIn.json`（与 OptoMotion 通用老化互拷）。  
- **必须**使用同名报表模板路径与 `BurnInReport_yyyyMMdd.xlsx` 生成规则。  
- **必须**兼容 `Data/` 账号（含旧 SHA256 哈希升级）、历史日文件、Audit JSONL（含无链旧行）、AxisTravel。  
- 安装升级保留 `Data\` 与 `Burnin\`（iss 已排除覆盖配置与历史报表，并更新模板）。

### 8.2 运行环境

- Windows x64；目标框架与现网一致为 **.NET 10**（`net10.0-windows`）（已确认结论，§9 第 3 条：锁定 .NET 10）。  
- 安装包自带运行时；现场可不预装 .NET。  
- SDK：`global.json` 最低 10.0.100，`rollForward: major`。  
- 版本号单一来源：现网 `Directory.Build.props` `<Version>3.0.0</Version>`（已确认结论，§9 第 4 条：首发版本号沿用 3.x；安装包 AppId 沿用 `{{8E9F4A12-3B7D-4C2A-9F11-6A38E2C7B045}}`，以便覆盖升级）。

### 8.3 构建与发布

- 警告即错误；可 `dotnet test` 全绿。  
- `build/build.ps1`、`publish.ps1`、`package.ps1` / `生成安装包.bat` 同类能力：Release 测试、自包含发布、Inno 出 `AgingTool_Setup_x64.exe`。  
- 默认安装 `D:\AgingTool`（无 D 盘则 `{localappdata}\AgingTool`）；`PrivilegesRequired=lowest`；互斥 `Global\AgingTool.App`；简体中文向导。  
- 雷赛 `LTSMC.dll` / `LTDMC.dll` 随程序分发（参考目录未复制 DLL，重写工程需纳入；已确认结论，§9 第 5 条：雷赛 DLL、`AgingTool.ico` 和 Inno 编译器从原项目 `D:\AgingToolPrototype` 取得）。

### 8.4 性能与可靠性（现网已体现的指标）

- 安全扫描 20ms 级；调试 UI 刷新 ~200ms；坐标刷新 ~500ms（在监控页）。  
- 历史快照 30s；报表 10 万行精度流式写入。  
- 日志 50MB×30 文件上限。  
- 7×24 运行；原子写防断电空文件。  
- 驱动调用单线程/串行，避免板卡竞态。

### 8.5 架构约束（现网）

模块化单体；模块只依赖 Contracts；无生产 DB；组合根启动：单实例 → 注册模块 → 宿主 → 登录 → 主窗。重写可调整内部结构，但**对外行为与文件契约**须满足本文。

### 8.6 国际化

现网 UI 与安装向导为简体中文；日志与提示为中文。

---

## 9. 已确认结论

以下为原「待 Vito 确认的问题」的确认结论（2026-12-14，经 vito 转达）。

1. **暂停能力**：保持现状。保留引擎的暂停能力，界面不加暂停按钮。  
2. **UI 技术栈**：继续用 WPF + MahApps.Metro（Light.Blue，强调色 #0B63CE）。  
3. **运行时版本**：锁定 .NET 10。  
4. **产品版本号**：首发版本号沿用 3.x；安装包 AppId 沿用 `{{8E9F4A12-3B7D-4C2A-9F11-6A38E2C7B045}}`，以便覆盖升级。  
5. **雷赛 DLL 与图标**：雷赛 DLL、`AgingTool.ico` 和 Inno 编译器从原项目 `D:\AgingToolPrototype` 取得。  
6. **DryRun / 仅文件字段**：继续只允许手改文件，不做高级设置页。  
7. **物理启动按钮**：保持现状，只能在暂停时继续，不能从空闲启动。  
8. **多机台 / hardware.json**：继续手改 `Data\hardware.json` 后重启，界面里不做切换。  
9. **真机验收责任**：哪些安全验收必须在真机上确认，留到测试阶段再定。  
10. **操作员权限边界**：保持现状，操作员可以开始和停止老化。  
11. **远程/多语言/数据库**：继续排除。  
12. **参考基准**：以本地 main 的提交 `d8a5cf7` 为准。  
13. **MVVM、依赖注入与模块化**（2026-12-14 新决定）：AgingTool 重写改用 Prism 来做 MVVM、依赖注入和模块化。版本与许可证：Prism 8.1.97（MIT），不用 Prism 9。  

---

## 10. 文档与代码不一致及备注

| # | 现象 | 处理（本 SPEC） |
|---|------|-----------------|
| 1 | `INDEX.md` 写「共 179 个文件」，当前 `find` 为 **180** | 以 180 为准；可能 INDEX 未计入自身或后续多 1 文件 |
| 2 | `HardwareConfigLocation.Resolve` 在 Error 时 `Directory` 仍为 `DefaultDirectory` 字符串，但 `MotionModule` 因 Error 使用 `UnavailableMotionAdapter` | 行为以「无效不连缺省目录真机」为准；实现时勿只看 Directory 字段 |
| 3 | `SafetyMonitor` 注释「启动按钮在暂停时继续」，UI/文档强调无暂停、启动不从空闲开老化 | 二者同时成立；Pause 仅测试/API 可达。已确认结论（§9 第 1、7 条）：保持现状，保留引擎的暂停能力，界面不加暂停按钮；物理启动按钮只能在暂停时继续，不能从空闲启动 |
| 4 | `Update.md` 2026-12-11 10:40 曾写维护快捷键默认关闭；2026-12-11 12:17 起改为始终启用 | **以最新：始终启用** |
| 5 | 预检步骤在 INDEX/手册表述为 10 步，代码将「连接 / 安全配置与信号与屏蔽 / 引用与软行程 / 静止 / 回零 / 使能 / 气缸」合并书写 | **以 `RunPrecheckAsync` 代码顺序为验收依据**（§4 FR-16） |
| 6 | iss 内 `#define MyAppVersion "1.0.0"` 仅为预处理缺省；打包脚本传入 Directory.Build.props 的 3.0.0 | 以 package.ps1 + props 为准 |
| 7 | CLAUDE.md 与 AGENTS.md 基本相同 | 引用时以 AGENTS.md / 代码为准 |

---

## 11. 依据索引（主要）

- `INDEX.md`（本目录总索引）  
- `README.md`、`AGENTS.md`、`docs/01-架构与操作部署手册.md`  
- `Update.md`、`SrcUpdate.md`（行为以时间线最新为准）  
- `src/Shared/Infrastructure/AppPaths.cs`、`AtomicFile.cs`、`HardwareConfigLocation.cs`、`CsvField.cs`  
- `src/Shared/Contracts/Recipe/BurnInConfig.cs`、`Contracts/Auth/IAuthService.cs`  
- `src/Modules/Aging/AgingEngine.cs`、`SafetyMonitor.cs`、`TowerLightService.cs`  
- `src/Modules/Auth/AuthService.cs`、`Motion/Leadshine/LeadshineMotionAdapter.cs`、`Motion/MotionModule.cs`  
- `src/Modules/Debug/DebugService.cs`、`History/*`、`Report/BurnInReportService.cs`、`Audit/OperationLogService.cs`  
- `src/AgingTool.App/MainWindowViewModel.cs`、`Services/IdleLock.cs`、`App.xaml.cs`  
- `Directory.Build.props`、`global.json`、`build/package.ps1`、`build/installer/AgingTool.iss`  
- `tests/Unit/Fixtures/ConfigHardware_EpIQC_1045/`

---

*本文档由产品经理根据参考树只读分析生成；未修改 `/workspace/agingtool-reference/`。下一步由主 bot 交架构师与测试 QA。*

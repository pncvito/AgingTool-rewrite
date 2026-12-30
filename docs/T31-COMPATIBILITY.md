# T31 现场数据兼容金样测试

本文记录 T31 金样的产生方式、覆盖范围，以及未能纳入自动化的部分。对应 SPEC §8.1、ARCH §3.4。

## 金样如何产生

金样目录为 `tests/Unit/Fixtures/T31/`。哈希、HMAC 签名、审计哈希链和 JSON 形状均由**原程序代码实际写出**，不是手写近似文件。

1. 将任务附带的原程序模块源码、契约、基础设施解压到仓库外的临时目录（未提交原程序源码）。
2. 在该临时目录建立只用于生成金样的控制台工程，引用原 `Auth` / `Audit` / `History` / `Recipe` / `Report` / `Motion` / `Infrastructure`。
3. 使用合成账号与一次性测试密钥跑原程序：
   - `AuthService` 为 `t31-admin`、`t31-legacy`、`t31-engineer` 签名并写出 `accounts.json` / `accounts.key`。`t31-legacy` 保留无盐 SHA256 哈希。
   - `OperationLogService` 写出带 `Prev`/`Chain` 的 JSONL；无链旧行按原 `OperationRecord` 字段序列化后拼入。
   - `HistoryService` 写出日文件、精度明细；中断快照的 `EndTime`/`FinalState` 为空。内嵌明细的旧日文件按原历史 JSON 选项序列化。
   - `JsonBurnInConfigStore`、`JsonAxisTravelStore`、`JsonStore<ReportSettings>` 写出对应文件。
   - `AppPaths` 的相对路径由原程序运行时导出为 `original-apppaths.json`。
   - 现场格式 `ConfigHardware` 取自原程序测试夹具 `ConfigHardware_EpIQC_1045`（测试数据，不是业务源码）。原 `HardwareConfig.Load` 已成功读取，摘要写入 `original-hardware-summary.json`。
4. `BurnIn.json`、`AxisTravel.json`、`hardware.json` 在原程序写出后再补上 `//` 注释；`BurnIn.json` 另补未知字段 `StationNote`、`SchemaRevision`。原程序存储随后再次读取，确认注释可跳过。
5. 历史日期固定在 2024-05-30 至 2024-06-03。中断补记测试使用固定时钟 `2024-06-03`，避免 30 天回看和 365 天精度保留随日历失效。

合成口令与测试密钥只用于本仓库测试，不是现场凭据，也不含个人数据：

| 账号 | 口令 | 哈希形态 |
|------|------|----------|
| `t31-admin` | `T31-Admin-Pass` | PBKDF2 |
| `t31-legacy` | `T31-Legacy-Pass` | 无盐 SHA256（登录后应升级） |
| `t31-engineer` | `T31-Eng-Pass` | PBKDF2 |

测试密钥（32 字节十六进制）：`A1B2C3D4E5F60718293A4B5C6D7E8F90112233445566778899AABBCCDDEEFF00`

## 覆盖范围

自动化套件：`tests/Unit/T31CompatibilityTests.cs`。

| 项目 | 断言 |
|------|------|
| 路径 | 相对路径、日文件名、报表模板路径、`BurnInReport_yyyyMMdd.xlsx` 与原 `AppPaths` 导出一致 |
| 账号 | 读取原签名账号；错误口令不升级；旧 SHA256 登录成功后升为 PBKDF2；篡改角色后拒绝登录 |
| 审计 | 读取无链旧行、带链行、同一文件中的混合行；重写再追加后哈希链仍有效 |
| 历史 | 读取日文件、分离的精度明细、旧版内嵌明细、未结束快照；固定时钟下补记为 Interrupted |
| BurnIn.json | 读取注释与仅文件字段；合并保存后保留 DryRun / 互斥组 / 停机策略 / 未知字段 |
| AxisTravel.json | 读取 `//` 注释；按轴更新后其他轴仍在 |
| hardware.json 与 ConfigHardware | 相对 `ConfigDirectory` 解析到程序目录下现场格式目录；读出板卡、15 轴、机台号；无效 hardware.json 不回退缺省真机目录 |
| 报表 | 读取 `Data/settings.json` 的 `LineStation`；模板与仓库模板字节一致；按结束日生成 `BurnInReport_yyyyMMdd.xlsx` |

## 反向读取（原程序读重写产物）

在仓库外用重写代码读取金样并写回：升级旧哈希、追加审计行、把快照写成 Interrupted、合并保存 BurnIn、更新 AxisTravel、改写 settings。随后用原程序读取这些文件，结果如下。

| 检查 | 结果 |
|------|------|
| 原 `AuthService` 列出账号，并用原口令登录三个合成账号（含已升级的旧哈希账号） | 通过 |
| 原 `OperationLogService` 查到重写追加的行，且 `VerifyAsync` 判定链完整 | 通过 |
| 原 `HistoryService` 读到完成记录、Interrupted 快照和精度明细 | 通过 |
| 原 `JsonBurnInConfigStore` 读到合并保存后的 RepeatTimes=9，且 DryRun、互斥组仍在 | 通过 |
| 原 `JsonAxisTravelStore` 读到更新后的 HolderY 与未改动的 HolderX | 通过 |
| 原报表设置 JSON 读到新的 `LineStation` | 通过 |
| 原 `HardwareConfigLocation` / `HardwareConfig.Load` 解析相对目录与现场 ConfigHardware | 通过 |

观察到的格式差异（双向仍可读，不构成现场升级阻断）：

- 原账号文件字段名是 `Username`，重写保存为 `UserName`。双方反序列化均大小写不敏感。
- 重写历史与审计时间带 UTC 偏移（如 `+00:00`）；原 `DateTime` 反序列化可以读入。
- 原历史 JSON 把中文写成 `\uXXXX`；重写保持同样的默认转义。BurnIn / AxisTravel 双方都按 UTF-8 原样写出中文。

本次金样测试**没有发现需要修改的生产代码不兼容**。

## 未能覆盖

- 没有现场机台的真实 `Data/` 快照；金样是原程序对合成数据的真实输出。
- 未在 Windows 真机上跑原程序界面或安装升级；本任务只做文件读写兼容。
- 未连接雷赛板卡，也未加载 `LTSMC.dll` / `LTDMC.dll`。硬件兼容只覆盖配置目录解析。
- 未把原程序生成的 Excel 与重写报表做逐单元格比对；覆盖了模板路径、文件命名和“能按金样历史生成结束日报表”。
- 原程序审计 `Record` 使用 `DateTime.Now`，带链金样行的时间是生成当天；文件名已固定为 2024-06-02 / 2024-06-03，避免测试依赖生成日期。
- 反向读取在仓库外临时工程中执行，未把原程序源码或反向检查工程提交进本仓库。
- `Data/Logs`、Inno 升级保留、废弃路径（根目录 `Burnin.json`、`Data/Recipes/`、`Data/Auth/settings.json`）不在 T31 完成标准内。

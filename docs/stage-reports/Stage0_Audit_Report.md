# Stage 0 报告：现有项目与 Platform 协议审计

日期：2026-10-13 ｜ 执行：自动施工 ｜ 状态：通过

## 0.1 审计范围与方法

按开发单 Stage 0 要求审计：①当前工作区与既有工程；②WEN Audio Platform 1.0 协议现状；
③与 Cleaner / Audio Bus 的边界。方法：目录盘点 + 阅读 Platform 官方契约源码与规范文档
（Contracts/SDK 源码、`docs/Spec/*`、`docs/ADR/*`、`handoff/Step5_Library_Integration_Spec.md`）。

## 0.2 审计发现

### 既有工程

| 位置 | 工程 | 状态 |
|------|------|------|
| 本工作区 | （空） | Library 从零起步，无历史债务 |
| `../2026-10-12-21-01-52/WEN-Audio-Platform` | WEN Audio Platform 1.0 | 已完成并冻结（契约 1.0） |
| `../SoundCleaner` | WEN Sound Cleaner（.NET 10 WPF） | 独立运行，尚未接入 Platform 任务面 |
| `../Audio bus` | （空目录） | Audio Bus 未开始；V1 不交互 |
| `../2026-10-07-22-45-20` | Audio Bus M0-M5 设计文档 | 仅设计稿，无代码 |

### Platform 1.0 协议要点（已核对源码，非二手转述）

1. **官方 SDK**：`WEN.Audio.SDK`（net10.0）+ `WEN.Audio.Contracts`，JSON-RPC 2.0 over 命名管道
   `WEN.Audio.Platform.v1`（ADR-004）。
2. **接入规范**：`handoff/Step5_Library_Integration_Spec.md` 明确 Library 定位：
   用户标签/收藏/描述/音效包的**业务权威**；Platform 持有身份/事件/任务。
3. **身份模型**：Asset ID = UUIDv7（`asset:<uuid>`）；Content ID = `sha256:<64hex>`；
   Asset Version / Location / Source-Parent Asset ID / Operation ID / Task ID / Correlation ID 均为契约类型。
4. **状态机**：TaskStatus 十态（含 WaitingForUser / Interrupted / Recoverable）；AssetState 含
   OfflineVolume / PendingVerification / Conflict——磁盘离线不得判 Deleted，与开发单一致。
5. **事件消费规则 R1-R7**（sequence 排序、游标跳过、幂等键、AssetMoved 核对、
   AssetHashUpdated 才更新指纹、PendingVerification 提示、LoopGuard 不响应）——已纳入架构 §7。
6. **UI 状态规范**：ConnectionState 四态必须展示，禁止静默失败。
7. **SDK 语言策略**（ADR-008）：.NET SDK 首发，协议即 JSON Schema；**Library 预期为 .NET**。

### 关键结论

- Library **应当 .NET 10 + WPF**：与官方 SDK、Cleaner 技术栈同构，直接复用 SDK 类型，
  协议零转译损耗。
- Platform SDK 需**内嵌**进 Library 仓库（`src/vendor/`，附 NOTICE 注明来源版本），
  保证「独立启动、独立构建」同时「使用正式 SDK」。禁止改动 vendored 源码。
- Cleaner 尚未接 Platform：OrganizeLibrary 任务参数 schema 由 Library 侧定义并文档化
  （`docs/CLEANER_WORKFLOW.md`），联调留待三产品联合测试清单（V1 不要求真实联调）。

## 0.3 技术栈决策

| 决策点 | 选择 | 理由 |
|--------|------|------|
| 运行时/UI | .NET 10 + WPF + MVVM | ADR-008、Cleaner 同构、虚拟化支持大列表 |
| 数据库 | SQLite + WAL + FTS5（Microsoft.Data.Sqlite 9.0.10，e_sqlite3 含 FTS5） | 零配置、可索引、10万-30万规模可控 |
| 音频解码 | NAudio 2.2.1 | WAV/MP3、采样级 seek、成熟 |
| Platform | 官方 SDK 内嵌副本 | 开发单第十一节 |
| 构建 | framework-dependent `dotnet publish`；NuGet 缓存重定向 E:（开发机 C: 仅剩 2.7GB） | 环境约束 |

## 0.4 风险登记

| 风险 | 缓解 |
|------|------|
| 开发机 C: 空间不足（2.7GB） | `nuget.config` 将包缓存指向 E:；发布用 framework-dependent |
| 30万级 FTS/分页性能 | keyset 分页 + 反规范化收藏列 + 批量事务；Stage 7 合成数据实测 |
| Cleaner 未接 Platform | V1 只做任务接口与本地投影；参数 schema 文档化 + 本地 mock 验证 |
| vendored SDK 升级 | NOTICE 记录来源；升级流程写入 PLATFORM_INTEGRATION.md |

## 0.5 阶段产物

- `docs/ARCHITECTURE.md`（模块契约、接口冻结清单）
- `docs/DATA_MODEL.md`（v1 schema 权威定义）
- `src/vendor/`（官方 SDK 内嵌 + NOTICE）
- 解决方案骨架（slnx + Directory.Build.props + nuget.config）

**Stage 0 通过。** 进入 Stage 1。

# Stage 1 施工单：Core 数据访问层

你是 WEN Sound Library 项目的 Stage 1 施工代理，负责实现 Core 数据访问层。
工作目录：E:/WorkBuddy Ai/2026-10-13-14-53-41（Windows，.NET 10 SDK 已安装）。

## 第一步：阅读契约

- docs/ARCHITECTURE.md（模块划分、接口冻结清单 §5、约定）
- docs/DATA_MODEL.md（v1 schema 权威定义；DDL 原样落地，禁止擅改表/列/索引）

## 允许创建/修改的路径（不得触碰其他任何文件，尤其 src/vendor/、App、其他 csproj）

- src/WENSoundLibrary.Core/Common/
- src/WENSoundLibrary.Core/Models/
- src/WENSoundLibrary.Core/Data/
- tests/WENSoundLibrary.Core.Tests/

## 固定枚举词汇表（后续所有阶段共用，必须一致）

- AudioFileState { Known=0, Missing=1, OfflineVolume=2, Conflict=3 }
- ProbeStatus { Ok=0, Failed=1 }
- HashStatus { Pending=0, Computing=1, Computed=2, Failed=3 }
- PlatformSyncState { NotRegistered=0, Queued=1, Registered=2, Projected=3, Error=4 }
- RenameStatus { Applied=0, Undone=1, Failed=2 }
- ScanSessionStatus { Running=0, Completed=1, Failed=2, Cancelled=3, Interrupted=4 }
- ScanMode { Full=0, Incremental=1 }
- OutboxStatus { Pending=0, Done=1, FailedPermanent=2 }
- TaskProjectionStatus { WaitingSubmit=0, Submitted=1, Accepted=2, Running=3, PartialSuccess=4, Completed=5, Failed=6, WaitingForUser=7, Cancelled=8, Recoverable=9 }

Platform 契约 TaskStatus 到本枚举的映射放在 Platform 适配层，Core 只用本表。

## 核心模型（record、不可变、时间一律 long unix-ms UTC）

SoundLibrary / AudioFile / AudioListItem（列表投影）/ AudioFileDetails / TagRecord /
CategoryRecord / ScanSession / RenameHistoryEntry / OutboxMessage / TaskProjection /
TaskAssetChange。字段与 DATA_MODEL.md §2/§3 一一对应。

## 硬性要求

1. 0001_initial.sql = DATA_MODEL.md §3 DDL 原样 + 种子分类（≤8 条，is_custom=0：UI/Foley/Ambience/Impacts/Weapons/Vehicles/Nature/Music）+ §0 PRAGMA。
2. SqliteDatabase：单共享连接、WAL、foreign_keys=ON、busy_timeout、cache_size=-64000；OpenAsync 执行 MigrationRunner；数据库路径由调用方决定（测试用临时目录）。
3. MigrationRunner：版本单调、checksum 校验（SQL 文本 SHA256）、迁移内事务、幂等；校验失败抛 AppError。
4. IUnitOfWork：`Task<T> InTransactionAsync<T>(Func<SqliteConnection, SqliteTransaction, Task<T>> body, CancellationToken ct)`，放 Data 下供后续服务层复用。
5. FTS5 维护（关键）：fts_rowid 用 `SELECT COALESCE(MAX(fts_rowid),0)+1 FROM audio_files` 分配；文本变更后用 FTS5 'delete' 命令按 rowid 删旧行再插新行；content = file_name + display_name + description + notes + 标签名（空格分隔）。「刷新单文件 FTS」做成 AudioFileRepository 公开方法，Search/Tags 服务复用。
6. 仓储：LibraryRepository / AudioFileRepository（量签名查询、keyset 查询、批量写入、FTS 刷新、状态更新、同内容提示查询）/ MetadataRepository（file_user_meta+tags+categories，支持批量事务）/ FolderRepository / HistoryRepository（scan_sessions、operation_log、rename_history）/ PlatformRepository（outbox、task_projection、event_cursor、processed_events）/ SettingsRepository。全部异步 API。
7. 性能纪律：批量写 500 行/批；列表查询只取分页行；严禁把全表拉进内存的 API。
8. 风格：nullable enable、异步后缀 Async、关键处中文注释、无 TODO。

## 测试要求

tests/WENSoundLibrary.Core.Tests 下为每个仓储写 xunit 测试（命名 `Method_Condition_Expectation`，合成数据加 `[Trait("Data","Synthetic")]`）：
迁移幂等重放、CRUD、**keyset 分页在排序键有重复值时正确翻页（重点）**、同内容查询、FTS 增删改查、批量事务回滚、种子分类存在。

## 验证命令（在工作目录执行）

```
dotnet build WEN-Sound-Library.slnx -v q     # 必须 0 error（含 App/vendor，不要破坏它们）
dotnet test tests/WENSoundLibrary.Core.Tests -v q   # 必须全绿
```

## 汇报格式（≤500 字，不要贴大段代码）

① 实际创建的文件清单；② 每个仓储的公开 API 签名一览（这是后续阶段的调用契约，务必完整准确）；③ 测试通过数；④ 与 DATA_MODEL.md 的任何偏差及处理。




# Platform 接入说明（当前：协议 1.2）

WEN Sound Library 使用仓库内嵌的官方 `WEN.Audio.SDK` + `WEN.Audio.Contracts`（版本与升级方式见 `src/vendor/NOTICE.md`），不直接访问 Platform 内部数据库/管道实现。身份：`wen.sound-library` / `ApplicationKind.SoundLibrary`，能力声明见 `src/WENSoundLibrary.Core/Platform/PlatformConstants.cs`。离线时 Gateway 进入 Unavailable，本地 SQLite 与 NAudio 不依赖 Platform。

## 身份与本地数据

对应关系：`audio_files.id` 是 Library 本地记录，`platform_asset_id` 是 Platform Asset ID；`content_hash` 对应内容指纹但不能作为 Asset ID，`path` 是当前缓存位置，用户编辑保存在 `file_user_meta` 和 `file_tags`。内容相同的不同文件副本保持两条记录与独立身份。`operation_log` / `task_projection` / `event_cursor` 跟踪操作、任务和事件消费。

## 同步

本地编辑先提交本地事务，再通过 outbox 以幂等键投影元数据；连接/发送失败保留待发项并重试。

注册成功后，除了写回 `platform_asset_id`，还会在 Platform 侧 `BindAssetFile` 登记**文件身份**（ADR-012）。没有这一步，别的应用无法按路径反查（`GetAssetFileByPath` 恒为未找到），Cleaner 只能按文件名猜，猜错就把同一条素材认成两条。绑定失败不回滚注册（资产身份已经拿到），只记 WARN 留痕。

`EventProcessor` 对事件序号、处理记录、路径冲突执行 R1–R7 规则；平台事件不覆盖 Library 用户确认标签/描述。整理任务见 `CLEANER_WORKFLOW.md`。

### 位置变更事件有两种载荷形状，都必须容忍

| 来源 | 载荷 |
|---|---|
| `UpdateAssetLocation` | `assetId` + `oldPath` + `newPath` |
| `MoveAssetFile`（v1.2 / ADR-012） | `fileId` + `previousPath` + `newPath`，**没有 assetId** |

文件形状的资产身份从信封 `EventEnvelope.AssetId` 取。历史教训：按单一形状 `Deserialize<AssetMovedPayload>` 时，文件形状缺 `assetId` 直接反序列化失败，事件被当成"无需动作"——事件到了、游标推进了、本地一个字节没改，日志里也看不出异常。现有实现见 `EventProcessor.TryReadLocationChange`，两种形状都有单元测试钉住。

## 测试

离线/替身测试（默认全量跑）：`FakePlatformHost` 提供管道级替身，覆盖注册反查、元数据投影、任务投影。

真实宿主联调（默认跳过）：`RealPlatformClosedLoopTests` 会启动真实的 `WEN.Audio.Platform` 宿主进程，走真实注册表、鉴权、事件派发与 SQLite 存储，验证「注册 → 身份落本地 → 另一个应用改名/移动 → 事件到达 → 本地路径跟随、身份不变」。

```powershell
$env:WEN_PLATFORM_HOST = "E:\WEN\WENAudioBus\platform\src\WEN.Audio.Platform\bin\Release\net10.0-windows\WEN.Audio.Platform.Host.exe"
dotnet test tests/WENSoundLibrary.Integration.Tests -c Debug --filter "FullyQualifiedName~RealPlatformClosedLoopTests"
```

替身不校验令牌/会话，因此**看不见**"在主管道注册、拿主管道令牌去事件管道订阅"这类缺陷；只有真宿主能判定。发布前至少跑一次真机联调。

## 数据层并发（已处理）

数据层是**单共享连接**：`SqliteDatabase` 只有一个 `SqliteConnection`，仓储各方法直接用 `Connection.CreateCommand()`。
接入平台事件流之后，后台线程（事件处理 / 发件箱）开始与界面线程真的同时操作这条连接，因此必须先弄清哪些并发是安全的。

实测结论（先用探针量，不是推测）：

| 场景 | 结果 |
|---|---|
| Reader 没读完时，同连接再发一条命令 | **安全**。每条命令各自持有独立语句，不报错 |
| 6 线程并发写，每次一个事务 | **120 次里 100 次失败**：`does not support nested transactions` / `cannot start a transaction within a transaction` |
| 事务进行中执行 `VACUUM INTO`（备份） | **直接失败**：`cannot VACUUM from within a transaction` |

也就是说，危险的不是"读"，而是"事务"。一条连接同一时刻只能有一个事务，后进入者必然失败。

处理方式：`DbWriteGate`（`Data/DbWriteGate.cs`）把写事务串行化，`UnitOfWork` 在 BEGIN 之前排队、COMMIT/ROLLBACK 之后释放；
`SqliteDatabase.RunExclusiveAsync` 让 `VACUUM INTO` / `wal_checkpoint` 这类"不属于事务但不能与事务并存"的语句
也借用同一条通道。读操作不进入闸门，界面列表刷新不会被写阻塞。

两处细节：

- **可重入**：事务体内再发起事务本来就非法。闸门在"已持有闸门的同一逻辑流程"里直接放行，让底层抛出原本那条清晰错误，
  而不是在这里永久等待（否则会变成死锁，比报错更难查）。
- **代价**：写操作改为排队。批量写是 500 行/事务，排队时间在几十毫秒量级；换来的是"不再随机失败"。

护栏是 `tests/WENSoundLibrary.Integration.Tests/Platform/DatabaseConcurrencyTests.cs`：
并发事务零失败且全部落库、事务不重叠、写事务开着时读仍可用、嵌套事务快速失败（不挂住）、备份与写事务并存时成功。
其中"并发事务"与"备份"两条做过变异验证：摘掉闸门后确实失败（100 次失败 / `cannot VACUUM`），恢复后通过。

## 已知限制

- 单写者模型未变：写事务仍然是全局串行的。这是单连接架构的固有形态，不是本次引入的。
- 读操作在写事务进行期间可能读到该事务尚未提交的数据（同连接同上下文）。界面刷新短、影响面小，暂未处理。
- V1 未完成"在线 Platform 主机 + Cleaner + Audio Bus"的真实三方联调；Cleaner 侧的身份映射已在 Cleaner 仓库单独完成并验证。

## 打包

发布包内含 SDK DLL 与 SQL 迁移脚本，不需要本机存在 Platform 仓库；只有实际跨应用连接需要运行 Platform Host。升级 SDK 时先核对 Platform 官方协议版本与版本矩阵，整体替换 `src/vendor` 两个项目，再跑离线启动、协议兼容、事件幂等与真机联调回归，禁止直接改写 vendored 源码。

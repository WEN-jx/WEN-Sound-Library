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

## 已知限制

- **数据层是单共享连接且无串行化**：`SqliteDatabase` 只有一个 `SqliteConnection`，仓储各方法直接用 `Connection.CreateCommand()`。事件处理在 SDK 后台线程上写库，若同一时刻 UI 线程也读写，会撞上"同一连接上一个未读完的 Reader"。这是接入事件流后暴露出来的既有限制（详见阶段报告），当前规避方式是让事件处理与用户操作不并发到同一时刻，长期方案是在数据层加串行闸门。
- V1 未完成"在线 Platform 主机 + Cleaner + Audio Bus"的真实三方联调；Cleaner 侧的身份映射已在 Cleaner 仓库单独完成并验证。

## 打包

发布包内含 SDK DLL 与 SQL 迁移脚本，不需要本机存在 Platform 仓库；只有实际跨应用连接需要运行 Platform Host。升级 SDK 时先核对 Platform 官方协议版本与版本矩阵，整体替换 `src/vendor` 两个项目，再跑离线启动、协议兼容、事件幂等与真机联调回归，禁止直接改写 vendored 源码。

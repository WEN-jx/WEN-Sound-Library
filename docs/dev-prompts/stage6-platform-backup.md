# Stage 6 施工单：Platform 1.0 接入适配器 + Cleaner 工作流 + 备份

你是 WEN Sound Library Stage 6 施工代理。工作目录：E:/WorkBuddy Ai/2026-10-13-14-53-41。

## 必读（按顺序）

1. **Platform 官方接入规范（Library 专属）**：E:/WorkBuddy Ai/2026-10-12-21-01-52/WEN-Audio-Platform/handoff/Step5_Library_Integration_Spec.md —— 本文是接入宪法，逐条落实。
2. docs/ARCHITECTURE.md（§5 网关契约、§6 所有权、§7 集成摘要）
3. src/vendor/WEN.Audio.SDK/（PlatformClient.cs、SdkOptions.cs、PipeTransport.cs——官方 SDK，只读，禁止修改）
4. src/vendor/WEN.Audio.Contracts/（AssetModel/MetadataModel/EventsModel/TasksModel/Enums/Ids/JsonRpcModel——协议类型）
5. src/WENSoundLibrary.Core/Platform/IPlatformGateway.cs（你要实现的冻结接口）
6. src/WENSoundLibrary.Core/Backup/IBackupService.cs
7. src/WENSoundLibrary.Core/Data/Repositories/PlatformRepository.cs（outbox/task/event 现成能力）
8. src/WENSoundLibrary.Core/Data/SettingsRepository.cs（令牌/游标持久化）

## 你负责创建/修改的路径

- src/WENSoundLibrary.Core/Platform/**（新建）
- src/WENSoundLibrary.Core/Backup/**（新建）
- tests/WENSoundLibrary.Core.Tests/Platform/**、tests/WENSoundLibrary.Integration.Tests/Platform/**（新建）

不得触碰其他路径。src/vendor/、App、Core 其他模块只读。

## 功能要求

### A. PlatformGateway（离线优先）

- SdkOptions 硬编码应用身份：ApplicationId="wen.sound-library"、DisplayName="WEN Sound Library"、
  Version="1.0.0"、Kind=SoundLibrary、Capabilities=[Scan, Hash, Search, Preview, Tag, AssetManagement, ImportPlace]；
  ConnectTimeoutMs=3000；AutoStartHost=false（V1 不代拉 Host）。
- StartAsync：ConnectAsync 失败/超时/管道不存在 → State=Unavailable + Notice（"Platform 未运行…本地功能不受影响"），**绝不抛出**；成功后 Connected + 保存令牌（SettingsRepository）。
- 断线：捕获 IO/管道异常 → Reconnecting + 指数退避重连（1s→2min 封顶，持续尝试，可取消）；重连成功回 Connected。
- StopAsync：断开并置 Disconnected。
- CallAsync：未连接抛 PlatformOfflineException；透传 SDK 异常（PlatformCallException）给调用方处理。
- StateChanged/Notice 事件线程安全（事件在后台线程抛出，调用方封送）。

### B. PlatformSyncService（资产注册/元数据投影）

- 新文件注册（Step5 §3.1）：platform_sync_state=NotRegistered 的文件 → 入 outbox（kind=RegisterAsset，
  idempotencyKey="lib-reg-{fileId}-{createdAtMs}"）。Worker 在线时执行：先 `SearchAssets(fileName=文件名)` 反查
  （按 path 精确匹配 adopted），命中→落 platform_asset_id=Registered；未命中→`CreateAsset(AssetDraft{Locations,
  ContentHash=contentHash(有则), User=UserMetadata{Tags,Category,Favorite,Notes,DisplayName}, Libraries=[LibraryRef]})`。
- 用户元数据投影（Step5 §3.2）：轮询 file_user_meta.updated_at_ms 大于本地投影游标（settings 存）的增量，
  逐文件 enqueue UpdateMetadata(idempotencyKey="lib-user-{assetId}-{updatedAtMs}")。失败只入重试队列，
  **本地即时生效不等平台**。
- 幂等：outbox 唯一键 + SDK 侧 IdempotencyKey 双保险；重复入队被唯一索引拒绝时视为已排程。

### C. EventProcessor（Step5 §4 R1-R7 逐条实现）

- R1 按 Sequence 升序处理；发现缺口（next expected > 当前）→ 等待/补拉，**缺口期内禁止破坏性动作**（标记 deferred）。
- R2 sequence ≤ event_cursor → 跳过（重复补投）。
- R3 每个 IdempotencyKey 记 processed_events；同键不重复执行破坏性动作。
- R4 AssetMoved：本地 path == payload.OldPath 才更新（防自重放）；不等则记录 skip 原因。
- R5 AssetHashUpdated：仅 Status==Computed 更新 content_hash/hash_status；Pending 不动本地指纹。
- R6 PendingVerification 事件资产：加入内存 PendingVerificationFileIds（并持久化 settings），
  暴露只读集合给 UI 标"待确认"；禁止自动合并。
- R7 LoopGuard 因果链：不做二次自动响应。
- 消费入口：`ProcessAsync(EventEnvelope)` + `OnPlatformEvent` 挂到网关的订阅（订阅封装在 PlatformGateway 或本类，注明选择）。

### D. OrganizeTaskClient（Step5 §3.4/§6，禁止直连 Cleaner）

- CreateOrganizeTaskAsync(libraryId, audioFileIds, ruleParameters JsonObject, correlationId, idempotencyKey) →
  `CreateTask(TaskCreateRequest{Type=OrganizeLibrary, TargetApplicationId="wen.sound-cleaner", InputAssets,
  Parameters, CorrelationId, IdempotencyKey})`；任务落 task_projection（初始 WaitingSubmit→Submitted）。
- 任务状态映射到 TaskProjectionStatus（0..9，见 Models/Enums.cs）；TaskCompleted 时
  SuccessCount>0/FailureCount>0/SkippedCount>0 → PartialSuccess（部分成功单列，Step5 §6 状态模型）。
- 结果应用：逐条 TaskAssetChange：本地 path==OldLocation → 更新 path/file_name/state（ Cleaner 返回是物理事实来源）；
  不匹配 → applied=0 + notice + （必要时）本地 state=Conflict。
- 展示辅助：中文状态文案映射（待整理/已提交/执行中/部分成功/已完成/失败/等待用户/已取消/可恢复）
  与是否"可恢复"判定（Recoverable/Interrupted 允许重试）。

### E. OutboxWorker

- 循环（可取消）：取 due（status=Pending, next_attempt_at_ms<=now，按创建序）→ 网关在线则执行 →
  成功 MarkDone / 失败指数退避（attempts*2s 封顶 5min）；离线 → 原样不动。
- 连续失败 N 次（默认 8）→ FailedPermanent + Notice（用户可见，不静默）。

### F. BackupService（开发单 §十）

- CreateBackupAsync：`VACUUM INTO @path`（一致性快照，WAL 安全）；写旁车 manifest（JSON，含 app 版本、
  schema 版本、文件数、库数、db 文件 SHA256）。
- VerifyBackupAsync：打开副本 PRAGMA integrity_check + 版本/计数比对 → Valid/Error。
- RestoreBackupAsync：先把当前库整体备份到 temp（防误操作），再原子替换目标库文件；manifest 校验失败拒绝恢复。

## 测试要求（合成数据；`[Trait("Data","Synthetic")]`）

- 网关：Platform 不可达 → StartAsync 不抛、State=Unavailable、Notice 有内容；状态机转换。
- Outbox：入队唯一键冲突忽略；退避计算；离线时 Worker 不动队列；FailedPermanent 阈值与 Notice。
- EventProcessor：R2 重复 sequence 跳过；R4 路径不匹配不误改；R5 Pending 不更新指纹；R6 待确认集合；
  合成 EventEnvelope JSON（AssetMoved/AssetHashUpdated/TaskCompleted with partial result）驱动的完整路径。
- Task：状态映射（含 PartialSuccess）；changes 应用与冲突保留；中文文案映射表完整 10 态。
- Backup：create→verify→restore 全链路（临时目录）；损坏 manifest 拒绝恢复。
- 命名 `Method_Condition_Expectation`。
- 注：V1 不要求连接真实 Platform Host；用进程内替身/直接构造仓储与事件对象完成上述规则测试即可，
  但不得因此降低规则实现完整性。

## 验证

```
dotnet build WEN-Sound-Library.slnx -v q
dotnet test tests/WENSoundLibrary.Core.Tests -v q
dotnet test tests/WENSoundLibrary.Integration.Tests -v q
```

## 汇报（≤600 字）

文件清单；Platform 相关服务公开 API（后续 UI 接线用）；测试数；与 Step5 规范的偏差（如有）。




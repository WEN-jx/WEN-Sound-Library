# WEN Sound Library ↔ WEN Sound Cleaner 任务参数契约（V1.0.0）

> 版本：1.0.0 ｜ 日期：2026-10-14 ｜ 状态：已与 Cleaner V1.0.0 实际实现逐项核对
> 依据：Platform 1.0 冻结契约 `docs/Spec/task-protocol.md`（2026-10-12 基线）+ Cleaner V1.0.0
> 源码 `src/WENSoundCleaner.Core/Platform/Tasks/PlatformTaskHandlers.cs` / `PlatformTaskLoop.cs`
> （`/e/WorkBuddy Ai/SoundCleaner`，git `d9faec1`）。
> **本文件是 Library 侧发送参数的唯一正式依据；此前 UI 发送的 `{scope, count}` 为示例数据，从未被任何实现读取，已移除。**

## 1. 契约边界（三条硬规则）

1. Library **不得直连 Cleaner**：一切任务经 Platform 1.0 的 `CreateTask` → Cleaner 轮询 `ListPendingTasks` 承接（Step5 §6）。
2. Library **不得修改 Platform 1.0 冻结契约**：任务类型、状态机、错误码以 Platform 1.0 为准；本文件只描述"参数"这一层。
3. Library **不得发送示例参数**：参数结构要么有 Cleaner 实现的读取点，要么为空（null）。没有契约的能力不得发明字段。

## 2. 通用请求结构（Platform 1.0 task-protocol §3.1）

Library → Platform `CreateTask`：

| 字段 | 类型 | 必填 | 说明 |
|---|---|---|---|
| `type` | TaskType 枚举 | 是 | 见 §3 能力矩阵 |
| `targetApplicationId` | string | 是 | 固定 `"wen.sound-cleaner"`（`PlatformConstants.CleanerApplicationId`） |
| `inputAssets` | AssetId[] | 是 | 本地文件经 `audio_files.platform_asset_id` 解析；未注册文件在发起前即被拒绝（`TASK_ASSET_NOT_REGISTERED`），不进入任务 |
| `parameters` | object \| null | 否 | **按任务类型而定，见 §3** |
| `correlationId` | string | 否 | 业务关联 ID |
| `idempotencyKey` | string | 否（Library 恒填） | Library 侧前缀 `lib-hash-`（哈希）/ `lib-organize-`（整理，保留未用）；同键重提交返回同一任务 |

结果侧：Cleaner 完成后回传 `TaskResult{ successCount, failureCount, skippedCount, changes[], errors[], summary }`；
`changes[]` 逐项带 `assetId / oldLocation / newLocation / state / operationId`。
Library 的结果应用规则（`OrganizeTaskClient.ApplyTaskChangesAsync`）：以 Cleaner 返回为物理事实来源，
逐项与本地路径比对，一致才更新；不一致 → 本地 `state=Conflict` + 用户可见 Notice，禁止误改。

## 3. 能力矩阵（与 Cleaner V1.0.0 实际实现核对结果）

| 任务类型 | Library 参数契约 | Cleaner 行为 | 破坏性 | V1 状态 |
|---|---|---|---|---|
| `HashAsset` (3) | **无参数（null）** | 对每个输入资产重算 SHA256（读文件、写 Cleaner 本地库 FileHash、发布 `AssetHashUpdated` 事件）。未在 Cleaner 本地登记的资产被跳过（`ASSET_NOT_MAPPED_LOCALLY`，计入 skipped） | 否 | ✅ **V1 唯一真实可用的自动协作**：Cleaner 默认授权放行非破坏性任务（`PlatformTaskAuthorization.Default`：`AllowedTypes=null` + `AllowDestructiveTasks=false`），无需人工批准 |
| `MoveAsset` (2) / `RenameAsset` (1) | `targetPath`: string（必填，非空白）；`confirmed`: `true`（破坏性操作必填，否则 `DESTRUCTIVE_OPERATION_NOT_CONFIRMED`） | 走 Cleaner 封板的 `FileMoveWorkflow`（12 项前置校验 → 搬运 → DB 同步 → 局部复核扫描） | 是 | ⚠️ 契约明确但 V1 **不提供入口**：需 Cleaner 内用户批准（`WaitingForUser`）才能执行；Library 自有重命名引擎（Stage 5）已覆盖本地产物，无需经 Cleaner |
| `OrganizeLibrary` (0) | **无契约——不存在参数 schema** | **按设计拒绝**：`PlatformTaskLoop` 无对应处理器，立即 `FailTask(TASK_TYPE_UNSUPPORTED)` | — | ❌ Cleaner V1.0.0 明确不实现"按规则重组整个库"（源码注释：诚实的"不支持"远好过猜出来的"差不多"）。Library UI 不提供该入口；`OrganizeTaskClient.CreateOrganizeTaskAsync` 仅为 Platform 契约前向兼容保留，参数传 null。见 ADR-0001 |

### 结果码约定（Cleaner 侧产生，Library 侧如实展示）

| 错误码 | 含义 | Library 行为 |
|---|---|---|
| `TASK_TYPE_UNSUPPORTED` | Cleaner 无该类型处理器（OrganizeLibrary 必然命中） | 任务投影置为失败态，任务中心显示原文 |
| `DESTRUCTIVE_OPERATION_NOT_CONFIRMED` | 破坏性任务缺 `confirmed: true` | 同上（V1 无入口，防御性保留） |
| `ASSET_NOT_MAPPED_LOCALLY` / `LOCAL_FILE_RECORD_MISSING` | 资产在 Cleaner 本地无记录 | 计入 `skippedCount`，结果摘要如实显示 |
| `HASH_FAILED` | 单文件哈希计算失败 | 计入 `failureCount`，不隐恶 |

## 4. Library 侧实现（V1）

- 发起：`OrganizeTaskClient.CreateHashTaskAsync(libraryId, audioFileIds, correlationId, idempotencyKey)` →
  `CreateTaskCoreAsync(TaskType.HashAsset, parameters: null, ...)`；幂等键 `lib-hash-{fileId}-{createdAtMs}`。
- 离线/失败：保留 `WaitingSubmit` 占位投影（可重试、用户可见），错误码 `PLATFORM_OFFLINE` / `PLATFORM_CALL_FAILED`。
- 回流：Cleaner 的 `AssetHashUpdated`（Computed）事件由 Library `EventProcessor`（R5）写回本地 hash；
  `TaskCompleted` 的 `changes[]` 由 `ApplyTaskChangesAsync` 逐项核对应用。
- UI：任务中心仅提供"为选中文件发起哈希校验"；对话框常驻能力说明（§3 矩阵摘要），不展示整理任务入口。

## 5. 验证方式（可复现）

| 验证 | 位置 | 断言 |
|---|---|---|
| HashAsset 提交不带参数、目标为 Cleaner | `PlatformEndToEndTests.HashTaskFlow_SubmitsHashAssetWithoutParameters_AndProjectsSubmitted` | 经真实 FakePlatformHost 管线捕获 `CreateTask` 参数：`type=HashAsset`、`targetApplicationId=wen.sound-cleaner`、`parameters` 为 null/空 |
| 离线占位与类型投影 | `OrganizeTaskClientTests.CreateHashTaskAsync_WhenGatewayOffline_LeavesWaitingSubmitPlaceholder` | `WaitingSubmit` + `Type=3` |
| 空输入拒绝 | `OrganizeTaskClientTests.CreateHashTaskAsync_WhenNoInput_FailsWithReason` | `TASK_NO_INPUT` |
| 三方真实联调 | `outputs/Three_Product_Integration_Report.md` | 真实 Platform Host + 真实 Cleaner 进程 + Library |

## 6. 未来升级路径（不擅改 Platform 1.0）

若 Cleaner 未来版本实现 OrganizeLibrary：① 先在 Cleaner 定义并稳定其参数 schema；② 双方签署后更新本文件版本；③ Library 的 `CreateOrganizeTaskAsync` 入口随 UI 一并开放。若 Platform 需要新任务类型/新语义：走 Platform 版本升级 + ADR，不得私下扩展 1.0 线。

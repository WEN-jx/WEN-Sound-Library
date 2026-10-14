# Cleaner 任务交接说明（V1.0.0 已核对 · 2026-10-14 更新）

**正式参数契约见 [`CLEANER_TASK_CONTRACT.md`](CLEANER_TASK_CONTRACT.md)；OrganizeLibrary 的处置决策见 [`ADR/0001`](ADR/0001-organizelibrary-unsupported-in-v1.md)。**

流程（V1 唯一可用路径）：Library 扫描并本地确认命名/分类 → 用户在 UI 选资产 → Platform 创建 `HashAsset` 任务（**无参数**）给 `wen.sound-cleaner` → Cleaner 自动重算 SHA256（非破坏性，读文件、写其本地库、发布 `AssetHashUpdated` 事件）→ Library 的 EventProcessor（R5：仅 Computed）把哈希写回本地；`TaskCompleted` 的 `changes[]` 由 `OrganizeTaskClient.ApplyTaskChangesAsync` 逐项与本地路径比对后再应用，路径冲突写 Conflict 并提示用户。Library 不能直接访问 Cleaner 私有数据库，亦不能假设提交等于成功。

本地投影状态：WaitingSubmit、Submitted、Accepted、Running、PartialSuccess、Completed、Failed、WaitingForUser、Cancelled、Recoverable。`correlationId` 贯穿请求/结果，`idempotencyKey` 用于重试去重；`task_asset_change` 持久化逐资产执行变化，失败/未应用可追踪。

历史修正记录（V1 之前的旧描述，保留备查）：早期文档设想 Library 发起 `OrganizeLibrary` 整理任务，且 UI 曾发送 `{scope, count}` 示例参数。**该参数从未被任何 Cleaner 实现读取，不是正式契约**；Cleaner V1.0.0 对该任务类型按设计返回 `TASK_TYPE_UNSUPPORTED`。现 UI 已移除整理任务入口，示例参数已从代码中移除。真实 Cleaner 源码核对结果：`/e/WorkBuddy Ai/SoundCleaner`（git `d9faec1`）。

补充约束：`MoveAsset` / `RenameAsset` 的契约（`targetPath` 必填 + `confirmed: true`，破坏性操作需 Cleaner 内用户批准）已记录在契约文档中，但 V1 不提供入口——Library 自有重命名引擎覆盖本地产物路径。

上线前联合验收：在专用测试副本上验证 CreateTask→接受→执行→部分成功/失败→事件重放→断线恢复→用户取消→路径冲突；特别核对同内容不同副本、磁盘离线及多库跨卷安全规则。不对用户原始素材做未授权操作。

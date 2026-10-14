# Cleaner 整理任务适配说明（待联合签署）

流程：Library 扫描并在本地确认命名/分类 → 在 UI 选资产 → Platform 创建 `OrganizeLibrary` 任务给 `wen.sound-cleaner` → 等待 Cleaner 实际执行 → 接收 `TaskResult.Changes` 并逐个比对旧位置，更新 Library 缓存；路径冲突写 Conflict 并提示用户。Library 不能直接访问 Cleaner 私有数据库，亦不能假设提交等于成功。

本地投影状态：WaitingSubmit、Submitted、Accepted、Running、PartialSuccess、Completed、Failed、WaitingForUser、Cancelled、Recoverable。`correlationId` 贯穿请求/结果，`idempotencyKey` 用于重试去重；`task_asset_change` 持久化逐资产执行变化，失败/未应用可追踪。

**V1 限制**：Platform 1.0 接口只定义 Parameters 为 JsonObject，官方接入规范要求两端另行约定“规则/分类/保护清单”schema。当前 UI 仅提交 `scope` 和 `count`，不包含可执行整理规则，不应将其作为正式 Cleaner 整理指令。用户与 Cleaner 团队确认 schema（版本号、库范围、资产列表、目标目录策略、冲突策略、保护清单、预览签名及失败恢复）前，不得启动真实物理整理。真实 Cleaner 尚未接任务面，因此目前仅能验证本地投影与模拟 SDK 事件/任务结果。

上线前联合验收：在专用测试副本上验证 CreateTask→接受→执行→部分成功/失败→事件重放→断线恢复→用户取消→路径冲突；特别核对同内容不同副本、磁盘离线及多库跨卷安全规则。不对用户原始素材做未授权操作。

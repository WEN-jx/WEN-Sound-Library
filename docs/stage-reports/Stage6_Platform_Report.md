# Stage 6：Platform 1.0 适配与 Cleaner 工作流

状态：正式 SDK 适配代码及离线/模拟测试通过，**未完成与真实 Cleaner 的联合测试**（2026-10-14）。

- `PlatformGateway` 使用 vendored 官方 .NET SDK，通过命名管道进行连接/版本协商，App ID=`wen.sound-library`；失败降级为不可用，不阻断本地扫描、搜索、播放或编辑。
- 本地发件箱、资产注册和元数据投影、R1–R7 事件消费/幂等游标、整理任务创建与 task_projection、Cleaner 返回变化的路径核对与冲突标记已实现；不同物理副本保留不同 Asset ID。
- `OrganizeTaskClient` 经 Platform `CreateTask(Type=OrganizeLibrary, TargetApplicationId=wen.sound-cleaner)`，不得直接调用 Cleaner 或私有数据库。Cleaner 返回的 TaskResult.Changes 是物理状态的事实来源；路径不匹配时保留冲突而非静默覆写。
- 限制：Cleaner 端任务参数 schema 尚未双方签署；UI 当前仅传 `scope` 与 `count`，并非真实整理规则/保护清单。不得将此接口误认为可进行安全的真实批量整理。离线任务需要用户恢复连接后重试；完整自动恢复闭环待联合测试确认。

---

## V1 封板轮补充（2026-10-14）：契约核对与修正

对真实 Cleaner 源码（`/e/WorkBuddy Ai/SoundCleaner`，git `d9faec1`）逐项核对结论：

1. **OrganizeLibrary 被 Cleaner V1.0.0 按设计拒绝**：`PlatformTaskLoop` 无该类型处理器，接单后立即 `FailTask(TASK_TYPE_UNSUPPORTED)`。源码注释明确"诚实的『不支持』远好过猜出来的『差不多』"。
2. **UI 的 `{scope, count}` 示例参数已移除**（违反"不得把示例数据当契约"）：任务提交改为类型无关内核 `CreateTaskCoreAsync(TaskType, parameters, ...)`，错误码中性化（`TASK_*`）。
3. **新增真实可用协作：HashAsset**（无参数，非破坏性，Cleaner 默认授权自动执行，哈希值经 `AssetHashUpdated` 事件回流，EventProcessor R5 写回本地）。任务中心 UI 改为"发起哈希校验"并常驻展示能力矩阵；整理任务入口移除（决策记录见 `docs/ADR/0001`）。
4. **正式契约文档**：`docs/CLEANER_TASK_CONTRACT.md`（能力矩阵、字段类型、必填/可选、结果码、验证方式）。
5. **测试**：Core +2（离线占位 `Type=3`、空输入拒绝）、Integration +1（`HashTaskFlow` 经真实 FakePlatformHost 管线断言无参数提交）；Core 168 / Integration 39 全绿。

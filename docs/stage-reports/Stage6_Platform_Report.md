# Stage 6：Platform 1.0 适配与 Cleaner 工作流

状态：正式 SDK 适配代码及离线/模拟测试通过，**未完成与真实 Cleaner 的联合测试**（2026-10-14）。

- `PlatformGateway` 使用 vendored 官方 .NET SDK，通过命名管道进行连接/版本协商，App ID=`wen.sound-library`；失败降级为不可用，不阻断本地扫描、搜索、播放或编辑。
- 本地发件箱、资产注册和元数据投影、R1–R7 事件消费/幂等游标、整理任务创建与 task_projection、Cleaner 返回变化的路径核对与冲突标记已实现；不同物理副本保留不同 Asset ID。
- `OrganizeTaskClient` 经 Platform `CreateTask(Type=OrganizeLibrary, TargetApplicationId=wen.sound-cleaner)`，不得直接调用 Cleaner 或私有数据库。Cleaner 返回的 TaskResult.Changes 是物理状态的事实来源；路径不匹配时保留冲突而非静默覆写。
- 限制：Cleaner 端任务参数 schema 尚未双方签署；UI 当前仅传 `scope` 与 `count`，并非真实整理规则/保护清单。不得将此接口误认为可进行安全的真实批量整理。离线任务需要用户恢复连接后重试；完整自动恢复闭环待联合测试确认。

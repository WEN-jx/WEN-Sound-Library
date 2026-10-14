# ADR-0001：Cleaner OrganizeLibrary 任务在 V1 标记为"按设计不支持"

- 状态：已接受（2026-10-14）
- 影响范围：Library 任务中心 UI、`OrganizeTaskClient`、Stage 6 报告
- 关联：`docs/CLEANER_TASK_CONTRACT.md`

## 背景

Stage 6 的设计意图是"Library 发现资产需要整理 → 创建 OrganizeLibrary 任务 → Cleaner 接手执行"。
封板勘察发现：Library UI 实际发送的参数是 `{scope, count}` 示例结构，而 **WEN Sound Cleaner
V1.0.0 的 `PlatformTaskLoop` 根本没有 OrganizeLibrary 处理器**——任务会在接单后立即以
`TASK_TYPE_UNSUPPORTED` 失败。这是 Cleaner 的有意设计（其源码注释：不满足"现成能力 + 做完后
DB/磁盘自洽"两类任务不做，"诚实的『不支持』远好过一个猜出来的『差不多』"）。

## 决策

1. **不在 Library 侧发明 OrganizeLibrary 参数 schema。** Platform 1.0 契约中
   `TaskRecord.Parameters` 是自由对象，没有任何已签署字段定义；发送示例字段等于伪造契约。
2. **Library UI 移除"新建整理任务"入口**，任务中心只提供"发起哈希校验"（HashAsset，Cleaner
   现成支持且非破坏性、默认自动执行）。对话框常驻展示真实能力矩阵。
3. `OrganizeTaskClient.CreateOrganizeTaskAsync` 保留（Platform 契约前向兼容），参数恒为 null，
   UI 不可达；幂等键前缀 `lib-organize-` 保留。
4. 参数改类型无关核心 `CreateTaskCoreAsync(TaskType, parameters, ...)`，错误码中性化
   （`TASK_*`），便于后续新增任务类型。
5. Cleaner 若未来实现 OrganizeLibrary：先在 Cleaner 落地并稳定参数 schema → 双方签署 →
   更新 `docs/CLEANER_TASK_CONTRACT.md` 版本 → Library 开放入口。**不修改 Platform 1.0 冻结契约。**

## 后果

- V1 的 Library→Cleaner 真实协作收敛为一条已验证路径：哈希校验（含事件回流闭环）。
- 用户不会看到"必然失败"的按钮；"整理整个库"能力缺口在契约文档与 ADR 中显式记录，不伪装成已完成。
- 测试：`HashTaskFlow`（集成，经真实 FakePlatformHost 管线）、2 个 Core 单测锁存占位/拒绝路径；
  旧的 Organize 测试改走中性错误码后全部保留。

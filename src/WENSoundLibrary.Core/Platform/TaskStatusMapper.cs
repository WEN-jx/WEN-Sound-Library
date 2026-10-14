using PlatformTaskStatus = WEN.Audio.Contracts.TaskStatus;
using WEN.Audio.Contracts;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Platform;

/// <summary>
/// 平台 TaskStatus（Contracts 0..9）→ 本地 TaskProjectionStatus（Models 0..9）映射与展示辅助。
/// Step5 §6 状态模型：TaskCompleted 时结果含失败/跳过 → PartialSuccess（部分成功单列）。
/// </summary>
public static class TaskStatusMapper
{
    /// <summary>
    /// 状态映射。Completed 的结果摘要（result 可空）决定 Completed 还是 PartialSuccess：
    /// SuccessCount&gt;0/FailureCount&gt;0/SkippedCount&gt;0 → PartialSuccess（Step5 §6）。
    /// </summary>
    public static TaskProjectionStatus Map(PlatformTaskStatus status, TaskResult? result = null)
    {
        if (status == PlatformTaskStatus.Completed)
        {
            // 部分成功单列：有失败或有跳过即 PartialSuccess（宪法 7.3）。
            return result is not null && (result.FailureCount > 0 || result.SkippedCount > 0)
                ? TaskProjectionStatus.PartialSuccess
                : TaskProjectionStatus.Completed;
        }

        return status switch
        {
            // Created/Pending 均未被接手 → 本地"已提交"。
            PlatformTaskStatus.Created => TaskProjectionStatus.Submitted,
            PlatformTaskStatus.Pending => TaskProjectionStatus.Submitted,
            PlatformTaskStatus.Accepted => TaskProjectionStatus.Accepted,
            PlatformTaskStatus.Running => TaskProjectionStatus.Running,
            PlatformTaskStatus.Failed => TaskProjectionStatus.Failed,
            PlatformTaskStatus.Cancelled => TaskProjectionStatus.Cancelled,
            PlatformTaskStatus.WaitingForUser => TaskProjectionStatus.WaitingForUser,
            // Interrupted 可被目标应用恢复（TaskStateMachine：Interrupted→Recoverable）；
            // 本地投影不单列 Interrupted，统一归入"可恢复"。
            PlatformTaskStatus.Interrupted => TaskProjectionStatus.Recoverable,
            PlatformTaskStatus.Recoverable => TaskProjectionStatus.Recoverable,
            _ => TaskProjectionStatus.Submitted,
        };
    }

    /// <summary>中文状态文案（UI 状态规范：禁止静默失败，状态必须可读）。</summary>
    public static string Describe(TaskProjectionStatus status) => status switch
    {
        TaskProjectionStatus.WaitingSubmit => "待整理",
        TaskProjectionStatus.Submitted => "已提交",
        TaskProjectionStatus.Accepted => "已受理",
        TaskProjectionStatus.Running => "执行中",
        TaskProjectionStatus.PartialSuccess => "部分成功",
        TaskProjectionStatus.Completed => "已完成",
        TaskProjectionStatus.Failed => "失败",
        TaskProjectionStatus.WaitingForUser => "等待用户",
        TaskProjectionStatus.Cancelled => "已取消",
        TaskProjectionStatus.Recoverable => "可恢复",
        _ => "未知状态",
    };

    /// <summary>是否"可恢复"（允许重试）：Recoverable/Interrupted（Step5 §6；Interrupted 已映射为 Recoverable）。</summary>
    public static bool IsRecoverable(TaskProjectionStatus status) =>
        status == TaskProjectionStatus.Recoverable;
}

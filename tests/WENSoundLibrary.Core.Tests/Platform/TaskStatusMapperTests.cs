using PlatformTaskStatus = WEN.Audio.Contracts.TaskStatus;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Tests.Platform;

/// <summary>TaskStatusMapper：平台状态 → 本地投影状态（含 PartialSuccess）与中文文案/可恢复判定。</summary>
[Trait("Data", "Synthetic")]
public sealed class TaskStatusMapperTests
{
    [Fact]
    public void Map_PlatformStatuses_CoverFullLocalStateModel()
    {
        Assert.Equal(TaskProjectionStatus.Submitted, TaskStatusMapper.Map(PlatformTaskStatus.Created));
        Assert.Equal(TaskProjectionStatus.Submitted, TaskStatusMapper.Map(PlatformTaskStatus.Pending));
        Assert.Equal(TaskProjectionStatus.Accepted, TaskStatusMapper.Map(PlatformTaskStatus.Accepted));
        Assert.Equal(TaskProjectionStatus.Running, TaskStatusMapper.Map(PlatformTaskStatus.Running));
        Assert.Equal(TaskProjectionStatus.Failed, TaskStatusMapper.Map(PlatformTaskStatus.Failed));
        Assert.Equal(TaskProjectionStatus.Cancelled, TaskStatusMapper.Map(PlatformTaskStatus.Cancelled));
        Assert.Equal(TaskProjectionStatus.WaitingForUser, TaskStatusMapper.Map(PlatformTaskStatus.WaitingForUser));
        Assert.Equal(TaskProjectionStatus.Recoverable, TaskStatusMapper.Map(PlatformTaskStatus.Interrupted));
        Assert.Equal(TaskProjectionStatus.Recoverable, TaskStatusMapper.Map(PlatformTaskStatus.Recoverable));
    }

    [Fact]
    public void Map_WhenTaskCompletedWithFailuresOrSkips_ReturnsPartialSuccess()
    {
        var clean = new WEN.Audio.Contracts.TaskResult { SuccessCount = 3, FailureCount = 0, SkippedCount = 0 };
        var withFailures = clean with { FailureCount = 1 };
        var withSkips = clean with { SkippedCount = 2 };

        Assert.Equal(TaskProjectionStatus.Completed, TaskStatusMapper.Map(PlatformTaskStatus.Completed, clean));
        Assert.Equal(TaskProjectionStatus.PartialSuccess, TaskStatusMapper.Map(PlatformTaskStatus.Completed, withFailures));
        Assert.Equal(TaskProjectionStatus.PartialSuccess, TaskStatusMapper.Map(PlatformTaskStatus.Completed, withSkips));
    }

    [Fact]
    public void Describe_CoversAllTenLocalStates()
    {
        Assert.Equal("待整理", TaskStatusMapper.Describe(TaskProjectionStatus.WaitingSubmit));
        Assert.Equal("已提交", TaskStatusMapper.Describe(TaskProjectionStatus.Submitted));
        Assert.Equal("已受理", TaskStatusMapper.Describe(TaskProjectionStatus.Accepted));
        Assert.Equal("执行中", TaskStatusMapper.Describe(TaskProjectionStatus.Running));
        Assert.Equal("部分成功", TaskStatusMapper.Describe(TaskProjectionStatus.PartialSuccess));
        Assert.Equal("已完成", TaskStatusMapper.Describe(TaskProjectionStatus.Completed));
        Assert.Equal("失败", TaskStatusMapper.Describe(TaskProjectionStatus.Failed));
        Assert.Equal("等待用户", TaskStatusMapper.Describe(TaskProjectionStatus.WaitingForUser));
        Assert.Equal("已取消", TaskStatusMapper.Describe(TaskProjectionStatus.Cancelled));
        Assert.Equal("可恢复", TaskStatusMapper.Describe(TaskProjectionStatus.Recoverable));

        // 10 态全覆盖（无遗漏分支）。
        Assert.All(Enum.GetValues<TaskProjectionStatus>(), s => Assert.NotEqual("未知状态", TaskStatusMapper.Describe(s)));
    }

    [Fact]
    public void IsRecoverable_OnlyForRecoverableState()
    {
        Assert.True(TaskStatusMapper.IsRecoverable(TaskProjectionStatus.Recoverable));
        Assert.False(TaskStatusMapper.IsRecoverable(TaskProjectionStatus.Failed));
        Assert.False(TaskStatusMapper.IsRecoverable(TaskProjectionStatus.Running));
        Assert.False(TaskStatusMapper.IsRecoverable(TaskProjectionStatus.Completed));
    }
}

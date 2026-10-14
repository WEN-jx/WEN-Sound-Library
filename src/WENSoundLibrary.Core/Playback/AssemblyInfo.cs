using System.Runtime.CompilerServices;

// 测试以 FakeWavePlayer 驱动 NAudioPlaybackEngine，需要访问内部 IWavePlayer 抽象（施工单：可测试性设计）。
[assembly: InternalsVisibleTo("WENSoundLibrary.Core.Tests")]

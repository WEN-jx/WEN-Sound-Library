# Stage 3a 施工单：试听引擎与波形（Core/Playback）

你是 WEN Sound Library Stage 3a 施工代理。工作目录：E:/WorkBuddy Ai/2026-10-13-14-53-41。
Stage 1（数据层）已完成：53 测试全绿，全解决方案 0 warning。

## 必读

1. docs/ARCHITECTURE.md（§5 播放契约、§5.1 UI 解耦铁律、§9 性能）
2. src/WENSoundLibrary.Core/Playback/IPlaybackEngine.cs（你要实现的冻结接口，含 IWaveformBuilder）
3. src/WENSoundLibrary.Core/Data/SqliteDatabase.cs（了解即可）
4. tests/WENSoundLibrary.Integration.Tests/Utilities/TestWavWriter.cs（合成 WAV，只读复用）

## 你负责创建/修改的路径

- src/WENSoundLibrary.Core/Playback/**（新建；NAudio 封装）
- tests/WENSoundLibrary.Core.Tests/Playback/**（新建）

不得触碰其他路径。src/vendor/、App、Core 其他目录只读。

## 功能要求（开发单 §3.3：真正可用的试听体验；播放引擎与界面分离）

1. **NAudioPlaybackEngine**（实现 IPlaybackEngine）：
   - 解码：NAudio `AudioFileReader`（WAV 直读；MP3 走 MediaFoundation，Windows 可用）。
   - 输出：`WaveOutEvent`（默认设备）；加载失败/解码失败/输出设备不可用 → **不抛到 UI**：置 State=Error 并发 `Error` 事件（Fatal=false 表示引擎仍可继续下一个文件；Stop() 后恢复 Stopped）。
   - LoadAsync(path, ct)：加载期间 State=Loading；完成后发 `Loaded(Duration)`；切换文件时先安全停止上一个。
   - Play/Pause/Stop；`Position` set 支持拖动（映射到 reader 采样位置，seek 后 PositionChanged 立即刷新一次）。
   - `Volume` 0..1（钳制），映射 WaveOutEvent.Volume。
   - `PositionChanged` 约 10Hz（计时器或 100ms 节流），在引擎线程抛出——文档注明 UI 需封送；不得假设 UI 线程。
   - 线程安全：跨线程调用安全；Dispose 停止一切。
   - **可测试性设计**：把 WaveOutEvent 抽象为内部接口 `IWavePlayer`（Play/Pause/Stop/Volume/Position state/Init(provider)+Dispose + PlaybackStopped 事件）；测试用 FakeWavePlayer，绝不实例化真实声卡（CI 无音频设备）。
2. **WaveformBuilder**（实现 IWaveformBuilder）：
   - AudioFileReader 流式读全曲，聚合为 width 列 (min,max)（声道取平均或首声道，注明选择）；不全量物化样本。
   - 结果按 (path, 文件大小, mtime, width) 做小容量内存缓存（≤32 条 LRU）；缓存命中不发磁盘 I/O。
   - 不可读文件 → 抛含路径的异常（由调用方转 Error 事件），禁止静默空波形。

## 测试要求（Core.Tests/Playback，全部合成数据）

- 状态机：Load→Loaded→Play→Pause→Stop 系列（FakeWavePlayer 驱动）；Load 失败→Error 事件+State=Error；Stop 后可再 Load。
- Volume 钳制（-0.5/1.5 归位）；拖动 Position 后立刻发一次 PositionChanged。
- WaveformBuilder：16 位正弦 WAV 的峰值数量=width、值域≈[-1,1]；缓存命中；不存在文件抛异常。
- 命名 `Method_Condition_Expectation`；`[Trait("Data","Synthetic")]`。

## 验证

```
dotnet build WEN-Sound-Library.slnx -v q
dotnet test tests/WENSoundLibrary.Core.Tests -v q
```

## 汇报（≤400 字）

文件清单；引擎公开 API；测试数；与 IPlaybackEngine 契约的偏差（如有）。


# Stage V6 · 全格式技术元数据一次性采集

> 版本：1.6.0 ｜ 日期：2026-11-05 ｜ 状态：已完成

## 1. 为什么做这一版

用户在真实音效库上发现：扫描进来的文件，信息面板里「时长 / 位深 / 码率 / 编码 / 声道 / 采样率」大量显示 `--`。
查库确认（`library.db`）：

| 指标 | 数值 |
|---|---|
| 音频记录总数 | 538,072 |
| 技术字段为空 | 523,171（97%） |
| `.wav` 中时长为空 | 489,866 |
| `.aif` 记录 | 6,157（旧版不支持该容器，全部探测失败） |
| 探测失败记录 | 362（其中 105 个是 ADPCM WAV，被判「不支持的格式 tag=2」） |

两条根因：

1. **探测器只认 `.wav` / `.mp3`**。AIFF（音效库常见母版格式）、FLAC、OGG、M4A 一律 `Fail`，字段全空。
2. **扫描入口不筛扩展名**。`.sfk`、`.txt`、`.pdf`、`.hdp` 甚至 macOS 的 `._xxx` AppleDouble 都被当成音频入库，既污染列表又永远探测失败。

## 2. 这一版做了什么

### 2.1 新增四个容器探测器（纯解析，不解码）

| 容器 | 实现 | 覆盖要点 |
|---|---|---|
| AIFF / AIFF-C | `AiffProbe` | FORM/AIFF\|AIFC、COMM（80 位扩展精度采样率）、SSND；compressionType → PCM / Float32 / µ-law / A-law / IMA4 |
| FLAC | `FlacProbe` | fLaC + METADATA 链；STREAMINFO 的 20 位采样率 / 3 位声道 / 5 位位深 / 36 位总采样数 |
| OGG | `OggProbe` | Vorbis / Opus 识别头；时长取末页 granule（Opus 按 48 kHz 时钟） |
| MP4 / M4A | `Mp4Probe` | box 树 mvhd/mdhd + stsd 音频采样条目；AAC / ALAC / AC-3 / PCM；ALAC 走内嵌配置盒取真实位深 |

`ProbeDispatcher.SupportedExtensions` 成为唯一扩展名白名单：
`.wav .wave .mp3 .aif .aiff .aifc .flac .ogg .oga .opus .m4a .mp4 .m4b`。

### 2.2 放宽 WAV 编码支持

原先只允许 `tag=1(PCM) / 3(Float) / 0xFFFE(Extensible)`，ADPCM 录音（`tag=2`）整条判失败。
现按映射表接受 `ADPCM / IMA ADPCM / A-law / µ-law / MPEG / MP3 / AAC / WMA`——这些容器的 `byteRate` 同样能算时长，不该整体拒绝。

### 2.3 扫描入口只收音频

`LibraryScanner.ShouldIndex`：
- 扩展名必须在白名单内；
- 跳过 `._xxx`（AppleDouble）、`.DS_Store`、`Thumbs.db`、`desktop.ini`。

入库记录不再包含非音频文件；存量里约 250 条 `.sfk/.txt/.pdf` 会在下次扫描时因磁盘未枚举到而转为「缺失」状态（记录不删，可辨认）。

### 2.4 存量记录自愈

增量扫描原先只按 `(size, mtime)` 判断是否重探，导致升级后旧记录永远空着。
`AudioFileSignature` 新增 `NeedsProbe`，SQL 侧判 `probe_status <> 0 OR duration_ms IS NULL`：
文件没改但上次探测失败 / 关键字段缺失 → 本次扫描补探。**重新扫描一次即可补齐 52 万条存量元数据。**

### 2.5 界面一次看全

- 列表新增三列：**位深 / 码率 / 编码**（原有时长、采样率、声道）。
- 详情面板六项本来齐全，码率单位修正为 `kbps`（数据层统一存 bit/s，显示时 /1000）。
- 工具栏新增 **「✦ AI 识别」** 按钮（原入口只在「菜单 ▾」里，不易发现）；分类仍全部交给 AI。

## 3. 验证

### 合成样本（单元测试，6 条）
`tests/WENSoundLibrary.Core.Tests/Audio/ProbeFormatsTests.cs`：AIFF 24bit/48k、FLAC 16bit/44.1k、OGG Vorbis、M4A AAC 的时长 / 采样率 / 声道 / 位深 / 码率 / 编码逐项断言，加「不支持扩展名必须带原因失败」。

### 真实文件（本机库抽样）

| 样本 | 结果 |
|---|---|
| 真实 AIFF 25 个（H:\SFX、H:\AMB） | 25/25 成功；样例 10.4 s / 44.1 kHz / 2ch / 24 bit / 2116.8 kbps / PCM |
| 真实 WAV 40 个（含 15 个历史失败 ADPCM） | 36 成功；4 个失败均为真实文件问题（截断 / 伪装成 `.wav` 的 MP3/ID3） |

### 回归
- Core：253 通过（+6）
- Integration：51 通过 / 2 跳过
- Release：0 警告 0 错误

## 4. 已知边界

- OGG 只支持 Vorbis / Opus（不解析 Speex / Theora）。
- MP4 只读 `moov`（前置或后置均可），不支持分片 MP4（`moof` 为首）的时长。
- AIFF 的 `numSampleFrames=0` 时用 SSND 字节数估算，极少数流式写入的 AIFF 会偏差。
- 52 万条存量元数据需要用户手动「重新扫描」一次才会补齐；本版不自动后台扫描（避免占用磁盘 IO）。

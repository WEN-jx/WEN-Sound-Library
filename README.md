# WEN Sound Library

**Windows 桌面音效素材管理工具** —— 扫描本地音效库、秒级试听、全文检索、打标签分类、
按行业规范（UCS 8.2.1）命名，并可选接入 WEN Audio Platform 做跨应用资产管理。

全离线运行，不上传任何音频；AI 分类是本地 ONNX 推理，不需要显卡、不联网、不装 Python。

---

## 1. 这是什么

一个给**影视 / 游戏 / 广告的声音设计与后期**用的素材库管理器。你有一堆散落在各个硬盘里的
WAV、MP3、AIFF、FLAC，它负责让你**在 3 秒内找到并试听那一条**，然后把它命名成团队都认的名字。

**它是什么**

- 本地音效库的索引器 + 检索器 + 元数据编辑器
- 试听工具（波形、波形定位、键盘流的连续试听）
- 批量命名 / 分类工具（含 UCS 官方分类表）

**它不是什么**

- 不是文件搜索器（不做全盘 `find`，只索引你明确添加的音效库目录）
- 不是音频编辑器（不改音频内容，不做降噪、剪辑、转码）
- 不是云盘（数据全在本机，不做上传同步）
- **不会删你的文件**：列表里"移除"只删索引记录，磁盘文件不动

---

## 2. 功能一览

| 能力 | 说明 |
|---|---|
| **扫描入库** | 添加文件夹即建库；增量扫描（按大小 + 修改时间签名跳过未变文件），可取消 / 续扫；支持 10 万级素材 |
| **技术信息采集** | 扫描时一次性读文件头，采集 **时长 / 采样率 / 声道 / 位深 / 码率 / 编码**，不解码整段音频 |
| **试听** | 双击即播；空格暂停、Esc 停止、↑↓ 连续试听（可在设置里关掉自动播）；波形单击定位、双击设入点 / `Shift`+双击设出点 |
| **检索** | 关键词全文检索（SQLite FTS5）+ 格式 / 采样率 / 声道 / 时长区间 / 仅收藏 组合筛选，结果 keyset 分页 |
| **元数据** | 标签、分类、描述、备注、收藏、显示名；单条编辑或 `Ctrl+E` 批量编辑（事务 + 逐条结果） |
| **AI 识别** | 默认 **CED-mini**（AudioSet 527 类，mAP 0.454），可切回 YAMNet（521 类，可读 120 秒）；离线 CPU 推理 → 一级分类（环境声 / 音效 / 人声 / 动物 / 音乐 / 机械与交通）→ UCS 子类；**已有明确名称的素材保留原名**，只识别 `1234.wav` 这类通用名 |
| **UCS 命名** | 内置 UCS 8.2.1 官方分类表（82 大类 / 752 子类）；`CatID_描述_署名_来源` 四段式命名，预览 → 确认 → 执行 → 可回退 |
| **批量重命名** | 模板化规则（`{name}` `{index}` `{date}` `{ext}`），默认**只改显示名**，可显式勾选"物理重命名" |
| **计算信息** | 对勾选文件或整库缺失项重新探测六项技术信息，结果就地刷新表格；非音频索引跳过而非报失败 |
| **库整理** | 分析目录结构 → 给出建议分类与名称 → 勾选后批量应用（可选同步写入 UCS 分类 / 物理改名） |
| **任务中心** | 交给 WEN Sound Cleaner 的整理任务统一跟踪状态（待整理 / 执行中 / 部分成功 / 已完成 / 失败…） |
| **备份 / 恢复** | 数据库 `VACUUM INTO` 快照，可校验后恢复 |
| **后台常驻** | 关闭 / 最小化默认收进系统托盘继续运行（扫描、计算不中断）；双击恢复，窗口位置与大小记忆 |
| **交给下游** | 选中行直接**拖到 DAW / 资源管理器**（标准 FileDrop，无需插件）；右键**用外部编辑器打开**（Audition / RX / Sound Forge / Audacity 自动探测） |
| **数据位置可改** | 设置 → 数据与信息 →「更改位置…」，把索引与日志搬到任意磁盘（D:\、移动硬盘），不占系统盘；盘不在时自动退回默认目录 |
| **平台联动（可选）** | 检测到 WEN Audio Platform 时注册自身、同步资产 ID 与用户元数据；未安装则全部本地功能照常可用 |

---

## 3. 界面结构

```
┌──────────────────────────────────────────────────────────────────────┐
│ 工具栏：＋ 音效库   ✦ AI 识别   ⨍ 计算信息   ⧉ 任务中心   ⚙ 设置      │
├────────────┬─────────────────────────────────────┬───────────────────┤
│ 左侧导航    │ 搜索框 + 筛选 chips                  │ 右侧详情           │
│ 全部文件    │─────────────────────────────────────│  信息 / 元数据 / 历史│
│ 收藏        │ ☐ ★ 名称        分类  时长  格式 …  │                   │
│ 音效库列表  │ ☐ ☆ 爆炸_低沉   爆炸  00:03  WAV …  │                   │
│ 分类        │ ☐ ☆ 雨_屋檐     环境  00:12  WAV …  │                   │
├────────────┴─────────────────────────────────────┴───────────────────┤
│ 试听条：▶ ⏸ ⏹  波形  ────────●───────  音量                          │
├──────────────────────────────────────────────────────────────────────┤
│ 状态栏：平台状态 · 扫描 / 计算进度 · 最近一条操作提示                  │
└──────────────────────────────────────────────────────────────────────┘
```

---

## 4. 支持的音频格式

| 容器 | 扩展名 | 可读技术信息 |
|---|---|---|
| WAV / WAVE | `.wav` `.wave` | 时长、采样率、声道、位深、码率、编码（PCM / ADPCM / Float / A-law / µ-law / IMA ADPCM / MPEG…） |
| MP3 | `.mp3` | 时长、采样率、声道、码率、编码、ID3 基础信息 |
| AIFF / AIFC | `.aif` `.aiff` `.aifc` | 时长、采样率（80 位扩展精度）、声道、位深、编码（PCM / Float / µ-law / A-law / IMA4） |
| FLAC | `.flac` | 时长、采样率、声道、位深、码率（由 STREAMINFO 推算）、编码 |
| OGG | `.ogg` `.oga` `.opus` | Vorbis / Opus 识别，时长取末页 granule |
| MP4 容器音频 | `.m4a` `.mp4` `.m4b` | AAC / ALAC / AC-3 / PCM，含 ALAC 内嵌配置 |

扫描入口有白名单：`._xxx`、`.DS_Store`、`Thumbs.db`、`desktop.ini`、`.sfk`、`.txt`、`.pdf`
等非音频文件不会被误收录。

---

## 5. 系统要求

| 项 | 要求 |
|---|---|
| 系统 | Windows 10 1809+ / Windows 11，x64 |
| 运行时 | **MSI 版自带** .NET 10 Desktop Runtime；便携版需自行安装 |
| 磁盘 | 程序约 75 MB（含 AI 模型）；数据库随素材条数增长，不额外存音频副本 |
| 显卡 | 不需要，AI 推理走 CPU |
| 网络 | 完全不需要（平台联动除外） |

---

## 6. 安装

**方式一：安装包（推荐）**

```
installer/WEN-Sound-Library-<版本>.msi
```

per-user 安装，装到 `%LOCALAPPDATA%\Programs\WEN Sound Library`，不需要管理员权限。

**方式二：便携版**

`publish-sc/` 目录整体拷走，双击 `WENSoundLibrary.App.exe`。框架依赖版需要机器上有
.NET 10 Desktop Runtime；自包含版（`build_msi.sh` 产出的那种）不需要。

**命令行参数**（排查问题用）

```
WENSoundLibrary.App.exe --data-root=D:\WSL-Test     # 使用独立数据目录，不碰正式库
WENSoundLibrary.App.exe --smoke --data-root=...     # 无界面自检：建库/迁移/写读一遍
```

---

## 7. 快速上手

1. 点工具栏 **＋ 音效库**，选一个音效目录 → 自动开始扫描（状态栏显示进度，可随时取消）
2. **双击**任意一行试听；`空格` 暂停、`Esc` 停止、`↑`/`↓` 顺着听
3. 在搜索框输入关键词（支持中文/英文/文件名片段），配合格式、采样率、声道、时长筛选
4. 选中素材 → 右侧详情填**标签 / 分类 / 描述**；`Ctrl+E` 可批量改
5. 想让机器帮你分类：选中（或整库）→ **✦ AI 识别** → 看预览表 → 勾选要应用的行 → 应用
6. 技术信息列有 `--` 时，点 **⨍ 计算信息** 补算（有勾选算勾选，没勾选补当前库缺失项）

---

## 8. 快捷键

| 快捷键 | 动作 |
|---|---|
| `Ctrl + F` 或 `/` | 聚焦搜索框 |
| `空格` | 播放 / 暂停 |
| `Enter` | 试听选中素材 |
| `↑` / `↓` | 上一条 / 下一条（可设自动试听） |
| `Esc` | 停止播放 |
| `F` | 收藏 / 取消收藏 |
| `Ctrl + A` | 全选当前列表 |
| `Ctrl + E` | 批量编辑选中素材 |
| `Ctrl + R` | 批量重命名 |
| `Ctrl + T` | 打开任务中心 |
| `Ctrl + D` | 显示 / 隐藏右侧详情面板 |
| 双击行 / 右键行 | 试听 / 上下文菜单 |

---

## 9. 数据、隐私与安全

**数据放在哪**

```
%LOCALAPPDATA%\WEN Sound Library\
  data\library.db        # SQLite（WAL），全部索引与元数据
  logs\app-YYYYMMDD.log  # 运行日志，按天切分
  data-root.txt          # 可选：数据位置改到其他磁盘后，这里记一行目标路径
```

设置 → 数据与信息 里有「更改位置… / 打开数据目录 / 打开日志目录 / 清理日志」，
可把索引与日志搬到任意磁盘（素材音频文件不动）；自定义位置的盘不在时会自动退回默认目录。

**隐私**

- 不联网、不埋点、不上传音频与文件列表
- AI 分类在本机 CPU 上推理（模型随包分发）
- 只有在你安装了 WEN Audio Platform 并运行时，才会向本机平台进程发送资产/元数据事件

**安全**

- 只**读**你的音频文件；除"物理重命名 / 整理任务"外不写素材目录
- 物理重命名必须显式勾选，且先预览、可**回退上一批**
- 列表里"移除"只删索引，不删文件
- 批量操作一律"先预览、再确认"
- 数据库写入经统一事务闸门串行化，异常进操作日志与状态栏，不静默吞

---

## 10. 从源码构建与测试

```bash
# 构建（Release）
dotnet build -c Release

# 单元测试 + 集成测试
dotnet test tests/WENSoundLibrary.Core.Tests -c Release
dotnet test tests/WENSoundLibrary.Integration.Tests -c Release

# 框架依赖发布
dotnet publish src/WENSoundLibrary.App -c Release -r win-x64 --self-contained false -o publish-sc

# 自包含 per-user MSI（需 WiX v7 + Python 3.10+）
installer/build_msi.sh 1.7.0
```

当前状态：Core **261** 个单元测试、Integration **51** 个端到端测试全绿（2 个真机平台用例默认跳过）。

版本号唯一来源是 `Directory.Build.props` 的 `<Version>`，`build_msi.sh` 用 `-p:Version=` 覆盖，
保证程序集版本与 MSI ProductVersion 一致。

---

## 11. 仓库结构

```
WEN Sound Library/Project/
  src/vendor/                    # WEN.Audio.Contracts + WEN.Audio.SDK（官方 SDK 内嵌副本，勿改）
  src/WENSoundLibrary.Core/      # 全部业务逻辑，无 UI 依赖（扫描/探测/检索/元数据/重命名/AI/平台/备份）
  src/WENSoundLibrary.App/       # WPF 界面（Views + ViewModels + 主题）
  tests/WENSoundLibrary.Core.Tests/
  tests/WENSoundLibrary.Integration.Tests/
  docs/                          # 架构、数据模型、平台接入、各阶段验收报告
  installer/                     # WiX 定义与可复现 MSI 构建脚本
```

**硬规则**：Core 不得引用 WPF；App 不得直接写 SQL、不得自己扫盘 —— 一律通过 Core 接口。

---

## 12. 文档

| 文档 | 内容 |
|---|---|
| [`docs/USER_GUIDE.md`](docs/USER_GUIDE.md) | 使用手册：每个功能怎么用、出问题怎么查 |
| [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) | 架构、模块划分、服务契约、性能指标 |
| [`docs/DATA_MODEL.md`](docs/DATA_MODEL.md) | 表结构、ID 纪律（本地 ID ≠ Asset ID ≠ Content ID） |
| [`docs/PLATFORM_INTEGRATION.md`](docs/PLATFORM_INTEGRATION.md) | 与 WEN Audio Platform 的协议与降级策略 |
| [`docs/USER_DATA_PROTECTION.md`](docs/USER_DATA_PROTECTION.md) | 用户数据保护承诺 |
| [`docs/CLEANER_WORKFLOW.md`](docs/CLEANER_WORKFLOW.md) | 与 Sound Cleaner 的整理任务协作流程 |
| [`docs/COMPETITIVE_ANALYSIS.md`](docs/COMPETITIVE_ANALYSIS.md) | 与 SoundSeeker / SoundQ / Soundly 的差异化分析 |
| [`docs/stage-reports/`](docs/stage-reports/) | 每个阶段（V1…V7）的验收报告与偏差记录 |
| [`CHANGELOG.md`](CHANGELOG.md) | 版本更新说明 |

---

## 13. 版本

当前版本 **1.10.0**。版本号与功能阶段对应：V4 = 1.4.0、V5 = 1.5.0、V6 = 1.6.0、V7 = 1.7.0、
V8 = 1.8.0、V9 = 1.9.0、V10 = 1.10.0，逐版变更见 [CHANGELOG.md](CHANGELOG.md)。

---

## 14. 第三方组件

| 组件 | 用途 | 许可 |
|---|---|---|
| [NAudio](https://github.com/naudio/NAudio) 2.2.1 | 音频解码与播放 | MIT |
| [Microsoft.Data.Sqlite](https://learn.microsoft.com/dotnet/standard/data/sqlite/) 9.0.10 + SQLitePCLRaw 2.1.13 | 本地数据库（含 FTS5） | MIT / Apache-2.0 |
| [Microsoft.ML.OnnxRuntime](https://onnxruntime.ai/) 1.20.1 | 本地 AI 推理 | MIT |
| [YAMNet ONNX](https://huggingface.co/audiomagic/yamnet-onnx)（Google YAMNet / AudioSet 521 类） | 声音事件分类 | Apache-2.0 |
| [UCS 8.2.1 官方分类表](https://universalcategorysystem.com/) | 音效分类与命名规范 | CC0 |
| WEN.Audio.SDK（vendored） | 平台协议客户端 | 见 `src/vendor/NOTICE.md` |

本仓库当前未附带 LICENSE 文件（默认保留所有权利）；如需开源请先补充许可证。

# WEN Sound Library — 项目迁移完整性审计报告（MIGRATION-INTEGRITY-REPORT）

- 审计日期：2026-10-18
- 审计人：OpenCode agent（WEN Sound Library 迁移/UI2.0 专项）
- 审计性质：**只读**（本阶段未修改任何业务代码、UI 代码或数据库内容）
- 报告对应代码状态：HEAD = `7d46895034569c8b491e534f05426a2aa9ee6d06`（commit `7d46895`）

---

## 0. 结论摘要（TL;DR）

1. **真实工程不在 C 盘**。C 盘只有「安装目录 + 运行数据 + 桌面测试副本 + 备份」，没有源码仓库。
   权威源码工程在 **E 盘**：`E:\WorkBuddy Ai\2026-10-13-14-53-41\`。
2. 此前报告的两次提交**均已实际存在**并已核实：
   - UI 整改 `85806c0` ✅（存在，且是 `7d46895` 的父提交）
   - 手动验收清单 `7d46895` ✅（= 当前 HEAD）
3. Git 仓库完整：`git fsck --full` 无错误，reflog 完整，单分支 `main`，无远程。
4. **存在未提交修改，必须保护**：1 个已跟踪文件被修改 + 34 个未跟踪截图（均在 `outputs/`）。
5. 正式数据库 `library.db` 完整（`integrity_check = ok`），当前为空库（0 库 / 0 素材 / 8 分类），
   md5 `7497ca56edd90115101e65ea796ea5c0`。
6. E 盘剩余 336.5 GB，充足；**C 盘仅剩 6.82 GB**（迁移与清理的必要性成立）。
7. 发现 **E 盘根目录有 291 个游离文件（1.18 GB）**，其中含一份 WEN Sound Library 自包含发布残骸
   （`WENSoundLibrary.App.exe` 等）+ 3 个迁移 SQL + 1 个 1 GB 临时文件。已在第 7 节记录。
8. **迁移风险总体可控**；主要风险与对策见第 8 节。

---

## 1. 原始 / 相关路径盘点

### 1.1 权威源码工程（唯一）

| 项 | 值 |
| --- | --- |
| 路径 | `E:\WorkBuddy Ai\2026-10-13-14-53-41\` |
| 是否为 Git 仓库 | 是（`.git/` 存在） |
| 当前 HEAD | `7d46895034569c8b491e534f05426a2aa9ee6d06` |
| 分支 | `main`（唯一本地分支，无远程、无 tag） |
| 解决方案 | `WEN-Sound-Library.slnx`（src 4 项 + tests 3 项） |
| 最近修改 | 2026-10-18 23:20（本次审计前有活动） |

### 1.2 其他候选副本（逐一判定）

| 路径 | 内容 | 判定 |
| --- | --- | --- |
| `E:\WorkBuddy Ai\2026-10-13-14-41\` | 空目录（0 项） | 非工程，忽略 |
| `E:\WorkBuddy Ai\2026-10-16-01-09-15\` | 空目录（0 项） | 非工程，忽略 |
| `E:\WorkBuddy Ai\2026-10-13-19-51-20\` | 仅 `Antigravity-x64.exe` | 非工程，忽略 |
| `E:\Temp\wensl-stage6-verify\` | 目录骨架（0 文件，仅空 src/tests/vendor 目录） | 测试残留，非工程 |
| `E:\WorkBuddy Ai\2026-10-12-21-01-52\WEN-Audio-Platform\` | 平台产品源码 | **另一个项目**（WEN Audio Platform），不迁移 |
| `E:\Visualstudio\WENAudioBus\` | 音效总线产品（当前有进程在跑） | **另一个项目**，不迁移 |
| `E:\WorkBuddy Ai\SoundCleaner\`、`E:\WEN Sound Cleaner Data\` | 音效清理器产品 | **另一个项目**，不迁移 |
| `E:\` 根目录游离文件（291 个） | 含 WEN Sound Library 发布残骸 + 临时文件 | 见第 7 节 |

> **判定**：`E:\WorkBuddy Ai\2026-10-13-14-53-41\` 是唯一的最新权威工程。
> 其余目录要么为空、要么属于 **其他 WEN 产品**（Platform / AudioBus / SoundCleaner），
> 按任务约束一律不迁移、不清理。

### 1.3 C 盘与 WEN Sound Library 相关的位置（安装 / 数据 / 副本）

| 路径 | 类型 | 文件数 | 大小 | 说明 |
| --- | --- | --- | --- | --- |
| `C:\Users\W E N\AppData\Local\Programs\WEN Sound Library\` | 已安装程序（1.0.2 自包含） | 490 | 174.75 MB | 用户当前安装版本；**不卸载** |
| `C:\Users\W E N\AppData\Local\WEN Sound Library\data\library.db` | **正式运行数据库** | 1 | 0.25 MB | SQLite，WAL 模式，空库 |
| `C:\Users\W E N\AppData\Local\WEN Sound Library\logs\` | 运行日志 | 0 | — | 空（当前无日志文件） |
| `C:\Users\W E N\Desktop\WEN Sound Library Test\` | 桌面测试副本（1.0.2 自包含） | 491 | 175.02 MB | 由 `--data-root` 隔离；测试版 |
| `C:\Users\W E N\Desktop\WEN-Sound-Library-Backup-20261017-153941\library.db` | 数据库备份（与正式库同哈希） | 1 | 0.25 MB | 用户手工备份 |
| `C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk` | 桌面快捷方式 | 1 | — | 指向桌面测试副本，带 `--data-root` |
| `C:\Users\W E N\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\WEN Sound Library\WEN Sound Library.lnk` | 开始菜单快捷方式 | 1 | — | 指向已安装版本（正式版） |

**属于其他 WEN 产品（保留，不动）**：
`C:\Users\W E N\AppData\Local\WEN Audio Platform\`（`platform.db` + `-shm` + `-wal`，4096+32768+185432 字节）、
`C:\Users\W E N\AppData\Local\WEN Audio Bus\`、`WEN Audio Bus.lnk`（开始菜单/启动夹）。

**C 盘 WEN Sound Library 专属占用合计 ≈ 350 MB。**

---

## 2. 完整性扫描

### 2.1 权威工程总体量

| 指标 | 值 |
| --- | --- |
| 文件总数（含 `.git`） | **7,464** |
| 总大小 | **2,769,321,984 字节 ≈ 2.58 GiB** |
| `.git/` 文件数 / 大小 | 601 / 28.51 MB |
| 工作区（非 `.git`）文件数 / 大小 | 6,863 / 2,806.02 MB |

### 2.2 顶层目录构成

| 目录 | 文件数 | 大小(MB) | 性质 |
| --- | --- | --- | --- |
| `.git` | 601 | 28.51 | Git 仓库（分支/reflog/对象） |
| `.nuget` | 1,290 | 543.17 | 本地 NuGet 缓存（**被 .gitignore 忽略**，可再生） |
| `.workbuddy-ai` | 6 | 0.03 | Agent 记忆（含 `MEMORY.md`，被忽略） |
| `docs` | 23 | 0.09 | 架构/数据模型/阶段报告/ADR/开发提示词 |
| `installer` | 17 | 172.26 | WiX 安装器源 + 各版本 MSI + 安装日志 |
| `outputs` | 1,285 | 863.37 | 验收报告 / 截图 / 发布产物 / 性能合成库 / 工具脚本 |
| `publish-sc` | 490 | 174.75 | 1.0.2 自包含发布（被忽略，可再生产物） |
| `scratch` | 1,561 | 559.35 | 测试复现工作区（被忽略，可再生） |
| `src` | 1,257 | 254.37 | 源码（含 bin/obj 构建中间物） |
| `tests` | 930 | 235.85 | 测试工程（含 bin/obj） |

### 2.3 文件分类数量（不含 `.git`）

| 分类 | 文件数 | 大小(MB) |
| --- | --- | --- |
| C# 源码 `.cs` | 336 | 1.12 |
| XAML / 资源（`.xaml/.resx/.ico/.png/.bmp/...`） | 149 | 155.74 |
| 项目/脚本/配置（`.slnx/.csproj/.props/.ps1/.py/.wxs/...`） | 165 | 0.61 |
| Markdown 文档 `.md` | 57 | 0.25 |
| SQL 迁移脚本 `.sql` | 57 | 0.20 |
| 数据库 `.db`（含性能合成库） | 3 | 317.45 |
| 程序集 `.dll/.exe/.pdb` | 4,204 | 1,250.76 |
| MSI 安装包（`.msi/.wixpdb/.wixobj`） | 14 | 171.15 |
| 日志/文本 `.log/.txt` | 88 | 2.17 |
| NuGet 缓存（被忽略） | 1,290 | 543.17 |
| Scratch（被忽略） | 1,561 | 559.35 |

> 注：`.dll` 数量庞大是因为 `.nuget` 缓存、`bin/obj`、以及自包含发布（`publish-sc` / 桌面测试副本）内含完整 .NET 运行时。

### 2.4 缺失 / 损坏文件

- **未发现缺失或损坏文件**。`git fsck --full` 输出为空（无 dangling/corrupt 对象）。
- 全部 23 个数据库表可查询，SQLite `integrity_check = ok`。

### 2.5 未提交修改（**必须保护**）

`git status --porcelain` 共 35 行（1 修改 + 34 未跟踪），全部位于 `outputs/`：

- **已跟踪被修改（1）**：`outputs/V1-UI-MANUAL-ACCEPTANCE.md`
  - 差异性质：**行尾（LF→CRLF）+ 表格空白重排**，正文语义未变；这是用户在 2026-10-18 的编辑/格式化。
  - **处置：原样保留，迁移时逐字节复制，提交时先保护。**
- **未跟踪（34）**：`outputs/d-nav-*.png`、`outputs/d-toolbar-*.png`、`outputs/d1-initial.png`、
  `outputs/d8-*.png`、`outputs/d10-*.png` 等 UI 采图（本机实机验收过程中产生）。
  - **处置：原样保留。**

无 `git stash` 内容。

### 2.6 数据库状态

| 项 | 值 |
| --- | --- |
| 正式库路径 | `C:\Users\W E N\AppData\Local\WEN Sound Library\data\library.db` |
| 大小 | 258,048 字节 |
| md5 | `7497ca56edd90115101e65ea796ea5c0` |
| sha256 | `7c149bfc5474ab6ed3f0f4efe53b27acbe7d28787f6a31da6950cceeda5cf545` |
| `PRAGMA integrity_check` | `ok` |
| `journal_mode` | `wal` |
| 表数量 | 23 |
| 迁移记录 | 0001_initial / 0002_global_name_index / 0003_facet_indexes（3 条） |
| 数据量 | 库 0 / 文件 0 / 分类 8 / 标签 0 / 收藏 0（**空库**） |
| 是否有 WAL/SHM 残file | 否（无 `-wal` / `-shm`），库处于一致状态 |
| 备份 | 桌面备份 `library.db` 与正式库**哈希完全一致** |

### 2.7 资源文件状态

- XAML 主题/视图、`Directory.Build.props`、`nuget.config`、`Product.wxs` 生成器与 `Product.wxs`、
  图标/`resources.dll` 均在位。
- `installer/Product.wxs`（59,628 字节）与 `installer/tools/` 生成器在位（不可手改，由生成器产出）。

### 2.8 磁盘容量

| 盘 | 已用 | 可用 |
| --- | --- | --- |
| C | 132.31 GB | **6.82 GB**（紧张） |
| E | 128.5 GB | **336.5 GB**（充足） |
| D / F / G / H | — | 132.6 / 141.1 / 290.1 / 2345.2 GB |

> E 盘容量充足，满足「完整复制 + 保留原工程 + 新建三级目录」的空间需求。

---

## 3. Git 仓库状态

| 项 | 值 |
| --- | --- |
| `git fsck --full` | 无错误（干净） |
| 对象 | 578 loose objects，28.43 MiB，**无 pack**（仓库从未 `gc`） |
| 分支 | `main`（唯一） |
| 远程 | 无（本地独立仓库） |
| tag | 无 |
| reflog | 完整，可追溯至 `0fb00d7`（V1 基线） |
| HEAD | `7d46895034569c8b491e534f05426a2aa9ee6d06` |
| 工作区 | 非干净（见 2.5；**用户保留修改**） |

**提交历史（近 18 条）**：
```
7d46895 docs: V1 UI/UX 手动验收清单（24 项，实机验收延后期间供用户自行验证）   ← HEAD
85806c0 feat(app): V1 UI/UX 十四章节整改（代码完成，实机验收待用户窗口期执行）  ← 报告的「UI 整改」
3c4e152 docs: 桌面测试版部署最终交付报告（施工单第 8 章 10 项）
07ad244 feat(app): --data-root 独立数据目录参数 + 桌面测试版部署验证工具链
ab1a8a7 1.0.2 升级安全核验：SAFE TO UPGRADE 判定 + D6 版本号缺陷修复
441c4c0 V1 质量专项审计：D1-D5 根因修复 + 全量回归 + 1.0.2 交付物 + 8 份 V1 报告
49b02dc fix(installer): 8.3 short-name rename must not match canonical MSI name
9a08a37 docs(reports): correct test count to 204 ... + stale-data notices
31c7100 feat(installer): reproducible per-user MSI build chain + GUI startup fixes
38b3180 feat(platform): real Cleaner task contract - HashAsset hand-off, ADR-0001
53915af chore: gitignore scratch/ (dedup)
b03ed6e chore: ignore scratch/ (test repro workspace)
345a3fa perf(facets+fts): migration 0003 facet indexes, index-driven dense-FTS paging
0fb00d7 chore: baseline - WEN Sound Library V1.0.0 Stage 0-7 complete (201 tests green...)
```

**报告的两次提交核实结论**：
- `85806c0` ✅ **存在**（UI/UX 整改，父提交即 HEAD 的上一版）
- `7d46895` ✅ **存在**（= 当前 HEAD，手动验收清单）

---

## 4. 工程结构（供迁移与后续开发参照）

```
WEN-Sound-Library.slnx
├─ src/
│  ├─ vendor/WEN.Audio.Contracts/     （Platform SDK 合同，源码内置）
│  ├─ vendor/WEN.Audio.SDK/           （Platform SDK，源码内置）
│  ├─ WENSoundLibrary.Core/           （net10.0；Audio/Backup/Common/Data/Models/
│  │                                    Platform/Playback/Rename/Scan/Search/Tags）
│  └─ WENSoundLibrary.App/            （net10.0-windows；WPF；Themes/Views/ViewModels/Views/Dialogs）
├─ tests/
│  ├─ WENSoundLibrary.Core.Tests/         （Audio/Platform/Playback/Search）
│  ├─ WENSoundLibrary.Integration.Tests/  （Platform/Rename/Scan/Utilities）
│  └─ WENSoundLibrary.PerfTests/
├─ installer/    （Product.wxs + tools/generate_product_wxs.py + build_msi.sh/.cmd + MSI）
├─ docs/         （ARCHITECTURE / DATA_MODEL / PLATFORM_INTEGRATION / ADR / stage-reports / dev-prompts）
└─ outputs/      （V1 报告、UI 截图、发布产物、性能合成库、验收脚本）
```

**数据库迁移链**：`src/WENSoundLibrary.Core/Data/Migrations/0001..0003*.sql`
（0001 初始；0002 全局名称索引；0003 facets/FTS 索引优化）→ 随包分发至运行目录 `Data\Migrations\`。

**关键约定（来自 MEMORY.md，迁移后必须延续）**：
- 用户数据优先：`%LOCALAPPDATA%\WEN Sound Library\` 与安装目录硬隔离。
- 诚实性纪律：只声明实测过的。
- Cleaner 协作边界（ADR-0001）：V1 仅 `HashAsset`；`OrganizeLibrary` 设计不支持。
- WiX：per-user 免 UAC，固定 UpgradeCode，升级只提版本号；`Product.wxs` 由生成器产出，勿手改。
- WPF 不得设 `InvariantGlobalization`（GUI 启动即挂）。

---

## 5. 工具链可用性（迁移后构建/测试前提）

| 工具 | 版本 / 路径 | 状态 |
| --- | --- | --- |
| .NET SDK | `10.0.401`（`C:\Program Files\dotnet\sdk`） | ✅ |
| Git | `2.56.0.windows.2` | ✅ |
| Python | `3.12.10` | ✅ |
| Robocopy | `C:\Windows\system32\Robocopy.exe` | ✅ |

---

## 6. 迁移目标（固定目录）

| 用途 | 目标路径 | 迁移前状态 |
| --- | --- | --- |
| 源码工程 | `E:\WEN Sound Library Project\` | 不存在（可安全新建） |
| 运行数据 | `E:\WEN Sound Library Data\` | 不存在（可安全新建） |
| 发布文件 | `E:\WEN Sound Library Releases\` | 不存在（可安全新建） |

三个目标目录均**尚未存在**，故不存在「覆盖未知 E 盘目录」的风险。

---

## 7. 额外发现：E 盘根目录游离文件（291 个 / 1.18 GB）

`E:\` 根目录存在 291 个游离文件，合计 **1,183.17 MB**，其中：

- **WEN Sound Library 发布残骸**：`WENSoundLibrary.App.exe/.dll/.deps.json/.runtimeconfig.json`、
  `WENSoundLibrary.Core.dll`、`WEN.Audio.Contracts.dll`、`WEN.Audio.SDK.dll`，
  以及整片 .NET 运行时 DLL（`System.*.dll`、`Presentation*.dll` 等）。
- **迁移 SQL 游离**：`0001_initial.sql`、`0002_global_name_index.sql`、`0003_facet_indexes.sql`
  （与工程内迁移脚本同名，疑似过往在本目录运行程序时被写出）。
- **非本项目的大文件**：`rtr69F2.tmp`（**1 GB**）、两个 `.torrent` 文件、`DumpStack.log`。

**处置建议**：WEN 相关游离发布文件在迁移校验通过后定向清理（属「旧发布文件/旧构建产物」范畴）；
`rtr69F2.tmp` 与 `.torrent` **非本项目所有，不动**（列入「无法确认归属，不清理」）。
本报告仅记录，本阶段**不执行**任何清理。

---

## 8. 迁移风险与对策

| # | 风险 | 等级 | 对策 |
| --- | --- | --- | --- |
| R1 | 未提交修改（`V1-UI-MANUAL-ACCEPTANCE.md` + 34 截图）在复制中丢失 | 高 | 逐字节完整目录复制（非 `git clone`）；复制后对哈希；提交前先保护 |
| R2 | `.git` 对象未打包（578 loose），复制中断导致对象缺失 | 中 | 复制后 `git fsck --full` + `git rev-parse HEAD` 对比 |
| R3 | 大目录（`.nuget`/`scratch`/`outputs`/`publish-sc` ≈ 1.9 GB）复制耗时或中断 | 中 | Robocopy `/E /R:2 /W:2 /MT:16`；分批 SHA-256 校验；失败重试差异 |
| R4 | 数据库在 WAL 模式下复制导致不一致 | 低 | 当前库一致（无 WAL/SHM）；用 SQLite `VACUUM INTO`/文件复制 + 复制后 `integrity_check` |
| R5 | 正式安装版本被误卸载 | 高 | 迁移阶段**不卸载**；仅在第 3 阶段全部验证通过后处理 |
| R6 | 误迁移其他 WEN 产品数据（Platform/AudioBus/Cleaner） | 中 | 明确白名单；`platform.db` 属 WEN Audio Platform，**不迁移** |
| R7 | C 盘紧张（6.82 GB）致复制缓存/构建失败 | 中 | 构建/中间产物全部落在 E 盘；C 盘只读不改 |
| R8 | 复制后程序仍引用 C 盘旧路径 | 中 | 迁移后以 E 盘源码构建、以 E 盘数据根运行，实测验证 |
| R9 | 未跟踪截图缺失影响验收证据 | 低 | 一并复制并再次 `git status` 对比 |

---

## 9. 本阶段（第一部分）完成判定

- [x] 找到真实工程并核实不是安装目录
- [x] 逐一记录所有候选副本并判定权威工程
- [x] 完成源码/项目/解决方案/Git/.gitignore/配置/测试/文档/MEMORY/输出/发布/数据库/资源/未提交修改的全量扫描
- [x] 生成本报告
- [x] **未修改任何业务代码、UI 代码或数据库**（本阶段只读）

**下一步（第二部分）**：将 `E:\WorkBuddy Ai\2026-10-13-14-53-41\` 完整复制到
`E:\WEN Sound Library Project\`，进行 SHA-256 级校验，迁移数据库至
`E:\WEN Sound Library Data\`，并在 E 盘工程执行 Release 构建与测试。
在第二部分校验通过前，**不得开始 UI 修改**。

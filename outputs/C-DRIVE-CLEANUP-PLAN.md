# WEN Sound Library · C 盘定向清理方案

> 状态：**方案已就绪，尚未执行任何删除**。删除属破坏性操作，需用户明确授权后逐项执行。
>
> 声明：施工单中「执行清理的 12 项前置条件」原文不在本机（仅存于最初对话，当前上下文只剩摘要），
> 本文以「可核查的实际清单 + 明确的不可删除理由」替代，不假装满足未知条件。

## 一、C 盘现状

| 项 | 值 |
|----|----|
| C 盘可用空间 | 16.04 GB（调查时点） |
| E 盘可用空间 | 约 336 GB |

> 注：迁移启动时记录 C 盘仅剩 6.82 GB，本次调查时已回升至 16.04 GB，清理的紧迫性已下降。

## 二、实际盘点：C 盘上与 WEN Sound Library 相关的全部条目

| # | 路径 | 大小 | 性质 | 结论 |
|---|------|------|------|------|
| 1 | `C:\Users\W E N\AppData\Local\Programs\WEN Sound Library` | 174.8 MB / 490 文件 | **已安装的正式版** | ❌ **保留**（约束：不得卸载现有安装版本） |
| 2 | `C:\Users\W E N\AppData\Local\WEN Sound Library` | 0.25 MB | **迁移前的正式数据根**（`data\library.db` SHA-256 = `7c149bfc…c545`，与迁移前正式库完全一致；另有 `logs\`） | ❌ **保留**：① 它是迁移前的原始库，是「数据未丢失」的直接物证；② **安装版默认数据根仍指向此处**（`data-root.txt` 机制尚未实施），删掉等于让安装版的库静默清空 |
| 3 | `C:\Users\W E N\Desktop\WEN Sound Library Test` | 175.0 MB / 491 文件 | 自包含发布副本 + `Data\library.db`（SHA-256 `bfc8b28a…2f06`，与 #2 不同）+ `logs\` | ⚠️ **唯一体量候选，但不可擅自删**：桌面快捷方式「WEN Sound Library 测试版.lnk」的 **Target 正是此目录**，Argument 为 `--data-root="…\WEN Sound Library Test"`。这是**用户在用的测试版**，且是其 `Data\library.db`（可能含用户测试会话状态）的唯一存放处 |
| 4 | `C:\Users\W E N\Desktop\WEN-Sound-Library-Backup-20261017-153941` | 0.25 MB / 1 文件 | **用户自行制作的库备份**（`library.db`，SHA-256 同为 `7c149bfc…c545`） | ❌ **保留**（用户数据） |
| 5 | `C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk` | <1 KB | 用户桌面快捷方式 | ❌ 保留（用户环境） |
| 6 | `C:\Users\W E N\Documents\默认项目` | 0 | 当前会话工作目录（空） | ❌ 保留 |
| 7 | `C:\Users\W E N\.nuget\packages` | 706.9 MB | **跨项目共享**的 NuGet 全局缓存（本工程已改指向 `E:\…\.nuget\packages`，但其他项目仍依赖此缓存） | ❌ **不属本项目专有**，清理会导致所有 .NET 项目重新下载依赖 |
| 8 | `C:\Users\W E N\AppData\Local\Temp` | 2392.5 MB | 系统临时目录（其中**未发现**任何名称含 `WEN`/`wensound`/`SoundLibrary` 的条目） | ❌ **不属本项目**，约束禁止清理无关临时文件 |

补充核查：**C 盘未发现本项目源码工程**（`Get-ChildItem C:\ -Recurse -Depth 7 -Include WEN-Sound-Library.slnx,.sln` 无结果）。
所谓「C 盘原工程回退副本」实际位于 `E:\WorkBuddy Ai\2026-10-13-14-53-41`，本就在 E 盘，不涉及 C 盘清理。

## 三、结论与建议

**结论：C 盘上没有「明确属于 WEN Sound Library 且可判定为废弃」的可清理对象。**

八项条目中，1/2/4/5/6 属「用户环境与用户数据」、7/8 属「非本项目专有」，唯一有体量的是 #3，
但 #3 是**用户桌面快捷方式指向的在用测试版**。

### 建议动作（按风险从低到高，逐项需授权）

| 级别 | 动作 | 回收 | 前置条件 |
|------|------|------|----------|
| A | **不做任何删除**（推荐） | 0 | 无 |
| B | 清理 #3 的 `logs\`（仅日志，不动 `Data\` 与程序） | 通常 < 1 MB | 无 |
| C | 删除 #3 整个「WEN Sound Library Test」（175 MB） | 175 MB | ① 用户确认不再使用该测试版；② 同时删除/重定向桌面快捷方式 #5；③ 如需保留其测试库，先备份 `Data\library.db` |
| D | 删除 #2 迁移前数据根（0.25 MB） | 0.25 MB | **必须先实施 `data-root.txt`**，让安装版默认数据根指向 `E:\WEN Sound Library Data`，否则安装版会静默重建空库 |
| E | 清理 #7 NuGet 缓存 | 706.9 MB | 影响所有 .NET 项目，**不属本项目清理范围**，建议不动 |

## 四、若用户授权 C 项，将执行的最小命令集（仅列示，尚未执行）

```powershell
# 1) 先备份测试版的库（保险）
Copy-Item "C:\Users\W E N\Desktop\WEN Sound Library Test\Data\library.db" `
          "E:\WEN Sound Library Releases\2026-10-19-UI2\05-Git\test-edition-library.db.bak"

# 2) 删除测试版目录（不使用回收站清除命令，交由系统常规方式）
Remove-Item "C:\Users\W E N\Desktop\WEN Sound Library Test" -Recurse -Force

# 3) 删除对应快捷方式（或改为指向新位置）
Remove-Item "C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk" -Force
```

**明确不会做的动作**（无论是否授权 A–E）：
卸载已安装正式版、删除 `AppData\Local\WEN Sound Library`（在 D 的前置条件满足前）、删除用户备份、
删除 `Documents\默认项目`、清理与 WEN 无关的临时文件、清空回收站。

# WEN Sound Library · C 盘定向清理报告

- 日期：2026-10-19
- 用户决定：**方案 A —— 不做任何删除**
- 本次执行的删除操作：**0 项，0 字节**
- 结论：C 盘不存在「明确属于 WEN Sound Library 且可判定为废弃」的可清理对象；盘点后维持原状。

## 一、盘点结果（8 项全覆盖）

| # | 路径 | 大小 | 性质 | 处置 |
|---|------|------|------|------|
| 1 | `C:\Users\W E N\AppData\Local\Programs\WEN Sound Library` | 174.8 MB | 已安装正式版 | 保留（约束：不得卸载） |
| 2 | `C:\Users\W E N\AppData\Local\WEN Sound Library` | 0.25 MB | 迁移前正式数据根（`library.db` SHA-256 `7c149bfc…c545`）+ `logs\` | 保留（安装版默认数据根仍指向此处；且为迁移前原始库物证） |
| 3 | `C:\Users\W E N\Desktop\WEN Sound Library Test` | 175.0 MB | 自包含发布副本 + `Data\library.db`（`bfc8b28a…2f06`）+ `logs\`；**桌面快捷方式 Target 即此目录** | 保留（用户在用的测试版） |
| 4 | `C:\Users\W E N\Desktop\WEN-Sound-Library-Backup-20261017-153941` | 0.25 MB | 用户自制库备份（`7c149bfc…c545`） | 保留（用户数据） |
| 5 | `C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk` | <1 KB | 用户桌面快捷方式 | 保留 |
| 6 | `C:\Users\W E N\Documents\默认项目` | 0 | 本会话工作目录（空） | 保留 |
| 7 | `C:\Users\W E N\.nuget\packages` | 706.9 MB | 跨项目共享 NuGet 缓存 | 不在本项目清理范围 |
| 8 | `C:\Users\W E N\AppData\Local\Temp` | 2392.5 MB | 系统临时目录（**无任何 WEN 相关条目**） | 不在本项目清理范围 |

## 二、核查证据（可复核）

```powershell
# 1) 三个历史库一致性核对
#    迁移前正式库        = 7c149bfc5474ab6ed3f0f4efe53b27acbe7d28787f6a31da6950cceeda5cf545
#    AppData\Local\WEN…  = 7c149bfc…（与迁移前完全一致）
#    桌面 Backup         = 7c149bfc…（同一份）
#    桌面 Test\Data      = bfc8b28aba994059b898f2a087935fb5136706fccda30ca03f9bf8a353bb2f06（另一份，用户测试会话）
#    E 盘迁移后正式库    = bb5ffca1eaa4ec4bfa9be2c4d488ba1ddbf773605214eab37fe9bd0e948531c2

# 2) 桌面快捷方式指向
#    Target : C:\Users\W E N\Desktop\WEN Sound Library Test\WENSoundLibrary.App.exe
#    Args   : --data-root="C:\Users\W E N\Desktop\WEN Sound Library Test"

# 3) C 盘不存在本项目源码工程
#    Get-ChildItem C:\ -Recurse -Depth 7 -Include WEN-Sound-Library.slnx,.sln  → 无结果
#    原工程回退副本实位于 E:\WorkBuddy Ai\2026-10-13-14-53-41（本就在 E 盘）
```

## 三、磁盘空间

| 盘 | 调查时点可用 |
|----|--------------|
| C: | 16.04 GB（迁移启动时为 6.82 GB，紧迫性已下降） |
| E: | 约 336 GB |

## 四、未执行动作（明确声明）

以下动作**无论何种情况都未执行**，且本次未做任何删除：

- 未卸载 / 未升级已安装正式版
- 未删除 `AppData\Local\WEN Sound Library`（迁移前数据根）
- 未删除用户备份、未删除桌面快捷方式
- 未清理 `Temp`、未清理 NuGet 缓存、未清空回收站
- 未删除 C 盘原工程（核查确认其本不在 C 盘）

## 五、后续（如需释放空间时的建议顺序）

| 级别 | 动作 | 回收 | 前置条件 |
|------|------|------|----------|
| A | 不删除（**本次已采用**） | 0 | — |
| B | 只清测试版 `logs\` | < 1 MB | 无 |
| C | 删测试版整目录 + 快捷方式 | 175 MB | 需你确认不再使用；建议先备份其 `Data\library.db` |
| D | 删迁移前数据根 | 0.25 MB | **必须先实施 `data-root.txt`**（用户已选择暂不实施） |
| E | 清 NuGet 缓存 | 706.9 MB | 影响所有 .NET 项目，不属本项目范围 |

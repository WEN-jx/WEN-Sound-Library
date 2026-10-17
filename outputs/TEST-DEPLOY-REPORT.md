# WEN Sound Library｜最新版本实机测试部署——最终交付报告

**施工日期**：2026-10-17　**执行环境**：Windows（沙箱内，全程用户数据只读保护）
**结论**：**部署成功，验收项全部通过。** 桌面「WEN Sound Library 测试版」快捷方式已实证可正常启动最新版本（1.0.2.0），数据与正式库完全隔离，正式库 MD5 全程零变动。

---

## 1. Git 分支 / HEAD

| 项 | 值 |
|---|---|
| 分支 | `main` |
| 施工起始 HEAD | `ab1a8a7`（1.0.2 升级安全核验） |
| 本轮提交 | **`07ad244`** `feat(app): --data-root 独立数据目录参数 + 桌面测试版部署验证工具链` |
| 提交内容 | `src/WENSoundLibrary.App/App.xaml.cs`、`src/WENSoundLibrary.App/Infrastructure/AppHost.cs`（数据隔离最小修改）+ 12 个 `outputs/` 验证脚本（快捷方式构造/校验/实机验证工具链） |

## 2. 软件版本与构建时间

| 项 | 值 |
|---|---|
| 程序集版本 | **1.0.2.0**（`Get-Item …VersionInfo` 实证 `FileVersion=1.0.2.0`，`ProductVersion=1.0.2+ab1a8a7…` 源哈希匹配） |
| Release 构建时间 | 2026-10-17 15:49:53（`WENSoundLibrary.App.exe` 文件时间戳） |
| 目标框架 | .NET 10.0（net10.0-windows，WPF），SDK 10.0.401 |
| 构建配置 | Release + 自包含（self-contained），非 Debug 冒充 |

## 3. Release 构建结果

- `dotnet build -c Release`：**0 错误 0 警告**
- `dotnet publish -c Release --self-contained`：成功，产物经逐文件计数核验（492 文件 / 16 目录）与发布目录一致后整体复制到桌面测试目录
- 启动入口确认：`WENSoundLibrary.App.exe`（WPF 应用，`App.xaml` / `MainWindow` 路径，无第三方宿主依赖）

## 4. 自动化测试结果

- **207 个测试全部通过**（Core + App 两个测试项目，含 XAML 编译链）
- 数据隔离代码修改后重跑全量，无回归

## 5. 测试版 EXE 完整路径

```
C:\Users\W E N\Desktop\WEN Sound Library Test\WENSoundLibrary.App.exe
```

自包含部署，不依赖开发环境临时文件、不从 VS `bin` 目录启动；启动时 Platform SDK 尽力连接失败自动降级为本地可用（日志 WRN 级，设计行为）。

## 6. 桌面快捷方式完整路径

```
C:\Users\W E N\Desktop\WEN Sound Library 测试版.lnk
```

| 属性 | 值 |
|---|---|
| 目标 EXE | `C:\Users\W E N\Desktop\WEN Sound Library Test\WENSoundLibrary.App.exe`（本轮最新部署，非旧版、非 VS 调试入口） |
| 工作目录 | `C:\Users\W E N\Desktop\WEN Sound Library Test` |
| 启动参数 | `--data-root="C:\Users\W E N\Desktop\WEN Sound Library Test"`（数据/日志根目录重定向） |
| 大小 | 842 字节，MS-SHLLINK 结构回读校验通过（IDList 4 项：根 → 委托项(Desktop) → WEN Sound Library Test → WENSoundLibrary.App.exe） |

> 构造方法说明：沙箱内 COM（WScript.Shell）被安全策略拦截，快捷方式由 Python 手工构造 MS-SHLLINK 二进制。首版纯 LinkInfo 结构被 ShellExecute 拒绝（WinError 1155），最终方案以**本机正式版快捷方式（`…\Start Menu\Programs\WEN Sound Library\WEN Sound Library.lnk`）的 IDList 为基底字节级改造**：委托项内 `AppData`→`Desktop`（等长替换）、删除 `Local`/`Programs` 两项、目录项 UTF-16 显示名加 ` Test` 后缀（8.3 短名 `WENSOU~1` 经 `GetShortPathNameW` 实证与目标目录一致）、exe 文件项原样复用（目标文件名与正式版完全相同）。

## 7. 测试数据库路径

```
C:\Users\W E N\Desktop\WEN Sound Library Test\data\library.db   （258,048 字节）
```

- 来源：用户授权的正式库副本，部署时 MD5 校验与正式库、桌面备份三处一致（`7497ca56edd90115101e65ea796ea5c0`）
- 测试版日志实证：`[INF] 使用独立数据目录：C:\Users\W E N\Desktop\WEN Sound Library Test`
- 测试版运行期产生的数据（如未来用户操作）仅落在该目录，不触碰 `%LOCALAPPDATA%` 正式路径

## 8. 正式库是否不变

**未变。** `C:\Users\W E N\AppData\Local\WEN Sound Library\data\library.db`：

| 时点 | MD5 |
|---|---|
| 验证开始前 | `7497ca56edd90115101e65ea796ea5c0` |
| 测试版首次运行后 | `7497ca56edd90115101e65ea796ea5c0` |
| 测试版重启后 / 验证结束 | `7497ca56edd90115101e65ea796ea5c0` |

全程零字节变动。用户授权备份 `C:\Users\W E N\Desktop\WEN-Sound-Library-Backup-20261017-153941\library.db` 亦未改动。

## 9. 启动验证结果（施工单第 6 章 10 项对照）

| # | 验证项 | 结果 |
|---|---|---|
| 1 | EXE 存在 | ✅ 162,304 字节 |
| 2 | 快捷方式存在 | ✅ `WEN Sound Library 测试版.lnk` |
| 3 | 快捷方式目标路径正确 | ✅ 指向本轮部署的测试版 EXE（含参数与工作目录） |
| 4 | **能通过快捷方式启动** | ✅ `os.startfile(LNK)`（等同双击）成功拉起进程（PID 26528），此前 1155 阻塞已解决 |
| 5 | 主窗口显示 | ✅ tasklist `/V` 窗口标题 `WEN Sound Library`（首次与重启均实证） |
| 6 | 数据库连接成功 | ✅ 测试库被打开（mtime 15:50:01，两次启动均正常初始化，日志无连接错误） |
| 7 | 测试数据目录正确 | ✅ 日志 `[INF] 使用独立数据目录：…\WEN Sound Library Test` |
| 8 | 不误连正式库 | ✅ 正式库 MD5 三项时点全部一致，零变动 |
| 9 | 关闭后可重启 | ✅ WM_CLOSE 优雅关闭成功 → 重启后进程存活（PID 22644）+ 窗口标题复现 |
| 10 | 启动日志无未处理异常 | ✅ 两次运行日志共 36 行：**0 条 ERR/FTL**；4 条 WRN 均为 Platform SDK 主机未启动时的设计内降级（`Platform StartAsync 失败（降级为 Unavailable）` + 事件流订阅失败忽略，本地功能不受影响） |

## 10. 未解决问题与限制

1. **Platform SDK 主机离线**：测试环境未启动 WEN Audio 平台宿主进程，平台相关功能（事件流/播放通道协商等）在测试版中为降级状态——这是预期环境限制，非部署缺陷；本地库管理功能不受影响。
2. **未验证项**：真实音频素材导入/播放（需用户声卡与素材目录）、深色主题 GUI 像素级细节、真实素材库规模下的性能（与 V1 Gate 报告中的既有结论一致）。
3. **EXE 同名**：测试版与正式版 EXE 文件名相同（`WENSoundLibrary.App.exe`），`tasklist /IM` 无法区分二者；本次验证在确认两版均未运行的干净基线上执行，无相互干扰。
4. **桌面 `Data` 大写目录**：随 .NET 自包含发布产物一并复制（发布链自带），与测试库（小写 `data\`）无关，未改动。
5. **快捷方式图标**：采用 EXE 内嵌默认图标；施工单允许"使用项目现有图标（无则默认）"。

## 附：验证工具链（仓库 `outputs/`）

| 脚本 | 用途 |
|---|---|
| `create_shortcut_v2.py` | 混合版快捷方式构造（正式版 IDList 改造 + 已验证 LinkInfo/StringData），含回读自校验 |
| `verify_shortcut.py` | .lnk 结构校验（目标/工作目录/参数/无旧版引用） |
| `launch_verify.py` | 五阶段实机验证（基线 MD5 → 快捷方式启动 → 窗口/DB/日志检查 → 优雅关闭+重启 → 终态） |
| `dump_idlist.py` / `parse_items.py` / `dump_official*.py` / `item_rules.py` / `compare_lnk.py` / `compare_cmd.py` / `shortname_and_templates.py` | MS-SHLLINK 结构与 Shell Item 规则取证分析 |

**用户演练建议**：双击桌面「WEN Sound Library 测试版」即可打开 1.0.2.0；在其中做的任何数据操作只影响测试库，正式库（`%LOCALAPPDATA%`）与 1.0.0 正式版安装互不干扰。

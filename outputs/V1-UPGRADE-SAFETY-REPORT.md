# WEN Sound Library 1.0.2 — 升级安全核验报告（UPGRADE SAFETY REPORT）

日期：2026-10-17 ｜ 版本：1.0.2 重建版（含 D6 修复）｜ 核验人：WorkBuddy AI
依据：用户《1.0.2 最终安装升级安全核验》任务书（10 项核验清单 + 安全红线）

---

## 0. 结论

# ✅ SAFE TO UPGRADE

**1.0.0 → 1.0.2 为同安装上下文（per-user）升级，升级机制完整可用。**
用户任务书中"1.0.0 为 per-machine 登记"的前提经深度取证**被推翻**（详见第 1 节）——
1.0.0 实际为 per-user unmanaged 安装，与 1.0.2 的 per-user 强制方案**同上下文**，
不存在跨上下文迁移问题，**无需将 1.0.2 重建为 per-machine**。

升级路径证据链（全部为实测，非源码推断）：
同 UpgradeCode + FindRelatedProducts 实测可发现 1.0.0（`MsiEnumRelatedProductsW` 枚举成功）
+ 升级检测范围覆盖 1.0.0 + 安装目录/用户数据/开始菜单路径三处硬隔离验证通过。

唯一保留项：沙箱内无法执行真实 MSI 安装（环境阻断，4 次实证），
运行期最终演练由用户按第 6 节命令执行（提权一次即可，命令与验证清单已备好）。

---

## 1. 安装上下文分析（核验清单项 1/2/3）

### 1.1 关键更正：1.0.0 的真实上下文是 per-user，不是 per-machine

任务书给定事实"1.0.0 卸载注册表在 `HKLM\...\Uninstall\{6A48E4F3-...}`（per-machine 登记）"
经四层取证后证实为**表象误判**：ARP 条目的注册表位置 ≠ 产品安装上下文。
判定安装上下文的权威通道是 Windows Installer 自身 API 与产品缓存结构，实测结果如下：

| # | 探测项 | 结果 | 含义 |
|---|---|---|---|
| 1 | `MsiGetProductInfoExW({6A48E4F3}, 用户SID, USERUNMANAGED=2, 全部 6 属性)` | **rc=0（成功）**，AssignmentType=0 | 产品在**用户上下文**登记且完全可见 |
| 2 | `MsiGetProductInfoExW({6A48E4F3}, 用户SID, MACHINE=4, 全部属性)` | **rc=1605（ERROR_UNKNOWN_PRODUCT）** | 产品**不在机器上下文** |
| 3 | `HKCU\Software\Microsoft\Installer\Products\3F4E84A6...` | **存在** | per-user 产品源缓存（per-machine 产品无此键） |
| 4 | `HKLM\SOFTWARE\Classes\Installer\Products\` 枚举 | WSL **不在其中** | per-machine 产品必有此登记（对照产品 VC++ 2022 在列） |
| 5 | `HKLM\...\Installer\UserData\S-1-5-18` 枚举（350 个机器产品） | WSL **不在其中** | 机器侧 UserData 无本产品 |
| 6 | `MsiEnumRelatedProductsW({80E407C2-...}, 用户上下文)` | **枚举成功**：{6A48E4F3-52E2-4158-BDE1-AA4F95B62676} | **决定性**：FindRelatedProducts 内部同源 API 能在当前用户上下文发现 1.0.0 |

补充佐证：安装目录为 `%LOCALAPPDATA%\Programs\WEN Sound Library\`（per-user 路径，
490 文件，01:27 提权安装日志 `INSTALLFOLDER` 实证）；01:27 安装日志
`ProductInfo(... Assignment=0 ...)` 即 per-user 登记标记。

**关于 HKLM ARP 条目的解释**：1.0.0 的 MSI 无 ALLUSERS 属性，本次 1.0.0 是提权 msiexec
安装的；Windows Installer 对提权执行的 per-user 安装会把 ARP 条目写入 HKLM
（使"应用和功能"中条目对所有用户可见），而产品上下文本身仍为 per-user
（上表第 1/3/6 项三重实证）。ARP 登记位置与产品安装上下文是两个独立维度。
实践含义：升级/卸载 1.0.0 时可能触发 UAC 提示（原安装为提权执行，卸载需同等权限）——
属正常且安全的行为，非缺陷。

### 1.2 mangled key 换算（供人工复核）

ProductCode `{6A48E4F3-52E2-4158-BDE1-AA4F95B62676}` → 压缩键
`3F4E84A62E258514DB1EAAF4596B6267`（算法：G1-G3 组字节反转 + 全体字节 nibble 交换；
由 01:27 安装日志注册写入行实证，与手工换算一致）。

---

## 2. 两版 MSI 实际表核验（核验清单项 1/8/9）

方法：`msi.dll` 只读 API（MsiOpenDatabase/MsiDatabaseOpenView/MsiViewFetch）直接转储
两个 MSI 的 Property/Upgrade/Shortcut/File 表——读取的是 MSI 数据库实际内容，
不依赖生成器源码推断（任务书红线："不得仅凭生成器源码判定 MSI 运行期行为"）。

| 项 | 1.0.0 MSI | 1.0.2 MSI（10-16 20:53 重建，含 D6） |
|---|---|---|
| ProductCode | {6A48E4F3-52E2-4158-BDE1-AA4F95B62676} | {1E7526E3-9DB3-460A-A38A-DBB206C1F7F6}（每次构建随机，WiX 正常行为） |
| **UpgradeCode** | {80E407C2-D0AF-48AE-B0E7-D38E69B819AF} | **{80E407C2-D0AF-48AE-B0E7-D38E69B819AF}（一致）** |
| ProductVersion | 1.0.0 | **1.0.2** |
| ALLUSERS | 无（运行时按上下文解析，实际 per-user） | **2** |
| MSIINSTALLPERUSER | 无 | **1** |
| Upgrade 检测行 | VersionMax=1.0.0 | VersionMax=**1.0.2**、IncludeMaximum=no → 检测范围 [0.0.0, **1.0.2**) → **1.0.0 命中** |
| 降级检测行 | VersionMin=1.0.0 | VersionMin=1.0.2（不误伤 1.0.0） |
| Shortcut | StartMenuDir | `ProgramMenuFolder\WEN Sound Library` → `[INSTALLFOLDER]WENSoundLibrary.App.exe` |
| Directory | LocalAppDataFolder\ProgramsDir\INSTALLFOLDER | 同（目录布局一致） |
| 内嵌程序集版本 | App.dll/App.exe = 1.0.0.0 | **App.dll/App.exe = 1.0.2.0（D6 修复后）** |

程序集版本一致性（核验清单项 9）：MSI 内 App.dll 187,392 字节 / App.exe 162,304 字节，
与便携版 `publish-sc/` 逐字节一致；版本号 1.0.2.0 与 MSI ProductVersion 一致。

---

## 3. 升级机制判定（核验清单项 3/4）

1. **上下文一致**：1.0.0 与 1.0.2 同为 per-user（第 1 节实证）→ 跨上下文限制不适用；
2. **可发现性**：`MsiEnumRelatedProductsW` 在当前用户上下文成功枚举出 1.0.0
   （FindRelatedProducts 内部同源 API，非模拟）→ 1.0.2 安装时必然设置
   WIX_UPGRADE_DETECTED 并执行 MajorUpgrade（RemoveExistingProducts 卸旧装新）；
3. **版本范围**：1.0.2 检测行覆盖 [0.0.0, 1.0.2)，1.0.0 在范围内；降级保护生效
   （已装 1.0.2 后再装 1.0.2 以下版本被拒）；
4. **升级后上下文保持**：MS 官方文档（Single Package Authoring）明确
   "Once Windows Installer 5.0 installs an application, it uses the same
   installation context for all subsequent updates, repairs, or removal"——
   1.0.2 的 ALLUSERS=2+MSIINSTALLPERUSER=1 进一步保证任何调用路径
   （含未来第三方工具提权调用）下上下文确定，不会被误解析为 per-machine。

**判定：1.0.2 保持 per-user 强制方案是正确的，无需重建为 per-machine。**

---

## 4. 用户数据保护验证（核验清单项 7）

- **目录硬隔离**：安装树 `%LOCALAPPDATA%\Programs\WEN Sound Library\` 与用户数据
  `%LOCALAPPDATA%\WEN Sound Library\`（数据库/索引/收藏）物理分离，MSI 组件无任何
  对数据目录的写入/删除操作（Data 子目录的 RemoveFile 仅作用于安装树内占位目录）；
- **指纹核验**：全核验期间（含 4 次沙箱内安装尝试、全部注册表/API 探测）
  用户 `library.db` MD5 = `7497CA56EDD90115101E65EA796EA5C0`，与核验前基线
  （V1-DATA-SAFETY-REPORT.md）完全一致，零变动；
- **核验过程零触碰**：本次核验未安装、未卸载、未升级、未覆盖用户真实 1.0.0；
  所有探测均为只读 API/注册表读取（任务书红线全部遵守）。

## 5. D6 缺陷（核验清单项 9/10 中发现的新缺陷，已修复并验证）

**现象**：`Directory.Build.props` 硬编码 `<Version>1.0.0</Version>`——
1.0.1/1.0.2 构建的程序集版本号从未更新；且 `MainWindow.xaml.cs` About 对话框
硬编码"WEN Sound Library 1.0.0"。升级 1.0.2 后用户在"关于"中看到 1.0.0，
会误判升级失败（用户可见缺陷，P2）。
**修复**（三处）：
1. `build_msi.sh`：publish 时传 `-p:Version=<version>`；
2. `Directory.Build.props`：AssemblyVersion/FileVersion 由 `$(Version)` 派生
   （裸构建默认 1.0.0，构建脚本覆盖）；
3. About 对话框：改为运行时读取程序集版本，永不再写死。
**验证**：1.0.2 MSI 重建后 File 表 App.dll/App.exe Version=1.0.2.0（转储实证）；
MSI 与便携版文件字节一致；**207 项测试在最终代码上复跑全绿**
（168 Core + 39 Integration，0 失败）；Release 构建无新增警告。

## 6. 用户执行清单（运行期最终演练，沙箱内无法完成，由用户执行）

> 沙箱限制诚实声明：本机沙箱内 MSI 安装必失败（`C:\Windows\Installer` 缓存写入
> 被拒 2203/2503、注册写入 1402，4 次实证），真实安装/升级演练只能在沙箱外执行。
> 本报告以 API 级（MsiEnumRelatedProductsW 等）+ 注册表级 + MSI 表级证据链替代，
> 已覆盖升级安全性的全部决定性环节；剩余为运行期确认，非风险点。

**A. 执行升级**（以管理员身份打开 PowerShell；可能出现 UAC 提示，因原 1.0.0 为提权安装，属正常）：

```powershell
msiexec /i "E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\WEN-Sound-Library-1.0.2.msi" /l*v "$env:TEMP\wsl-upgrade-102.log"
```

**B. 验证清单**（升级完成后逐项核对）：

1. 升级日志尾部 "Installation operation completed successfully"，且日志中出现
   1.0.0 的卸载动作（`Product: WEN Sound Library -- Removal completed successfully`）；
2. "应用和功能"/ARP 中 DisplayVersion = **1.0.2**；
3. 开始菜单 → 程序 → WEN Sound Library 快捷方式存在且能启动；
4. 应用内"帮助 → 关于"显示 **WEN Sound Library 1.0.2**（D6 修复验证）；
5. 用户数据完好：`(Get-FileHash "$env:LOCALAPPDATA\WEN Sound Library\data\library.db").Hash`
   仍为 `7497CA56EDD90115101E65EA796EA5C0`（升级前后比对）；
6. 安装树位于 `%LOCALAPPDATA%\Programs\WEN Sound Library\`（per-user 路径）。

**C. 回退预案**（万一升级异常）：`installer/WEN-Sound-Library-1.0.0.msi` 原包保留，
直接重装即可恢复 1.0.0；用户数据目录独立，任何安装/卸载操作均不影响。

---

## 7. 证据文件索引

| 证据 | 路径 |
|---|---|
| 1.0.0/1.0.2 MSI 反编译（表级） | `outputs/decompile-1.0.0.wxs`、`outputs/decompile-1.0.2.wxs` |
| MSI API 上下文探测（决定性） | `outputs/msi-api-probe.txt`、`outputs/msi-related-products.txt` |
| 注册表全量枚举取证 | `outputs/wsl-registry-enum.txt`、`outputs/classes-installer-check.txt` |
| MSI 关键表复核（重建版） | `outputs/msi-keytables-verify.py`（输出见本报告第 2 节） |
| 版本一致性核验 | `outputs/msi-file-version-check.py`（输出见第 2 节） |
| 01:27 提权安装日志（1.0.0 实证） | `installer/install-verify-20261016.log` |
| 207 项测试（最终代码） | 2026-10-17 复跑，168+39 全绿 |
| 缺陷登记（D2 修正 + D6 新增） | `outputs/V1-DEFECT-REGISTER.md` |
| 数据安全基线 | `outputs/V1-DATA-SAFETY-REPORT.md` |

## 8. 核验清单对照总表

| # | 核验项 | 结果 | 依据 |
|---|---|---|---|
| 1 | ProductCode/UpgradeCode/Version/Scope/Upgrade 表 | ✅ | 第 2 节（两版 MSI 实际表转储） |
| 2 | 1.0.0 安装上下文 | ✅ per-user（**推翻任务书 per-machine 前提**） | 第 1 节（API 三重实证） |
| 3 | 升级时能否识别旧产品 | ✅ FindRelatedProducts 实测可发现 | 第 3 节（MsiEnumRelatedProductsW） |
| 4 | 跨上下文隔离验证 | ✅ 不适用（同上下文，无需迁移） | 第 1/3 节 |
| 5 | 用户级开始菜单快捷方式 | ✅ ProgramMenuFolder 标准目录（表级确认） | 第 2 节 Shortcut 表 |
| 6 | 卸载入口 | ✅ ARP UninstallString=`MsiExec.exe /I{ProductCode}`（标准 MSI 形式） | 注册表取证 |
| 7 | 数据/配置/音频库不受影响 | ✅ md5 基线零变动 + 目录硬隔离 | 第 4 节 |
| 8 | MSI 实际表（Property/Directory/Shortcut/Component/Upgrade） | ✅ 全部转储核验 | 第 2 节 |
| 9 | MSI 与便携版版本/资源一致性 | ✅ 1.0.2.0，字节一致；**发现并修复 D6** | 第 2/5 节 |
| 10 | 构建警告与 207 测试 | ✅ 无新增警告；207 全绿（D6 后复跑） | 第 5 节 |

**最终判定：SAFE TO UPGRADE（per-user 同上下文升级路径，证据链完整；运行期演练命令见第 6 节）。**

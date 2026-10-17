# WEN Sound Library V1 安装器报告（INSTALLER REPORT）

日期：2026-10-16 ｜ 版本：1.0.2 修复版 ｜ 依用户 V1 质量专项授权书第七部分（安装包与正式发布测试）编制

## 1. 交付物清单

| 交付物 | 路径 | 规格 |
|---|---|---|
| **主交付：安装器** | `installer/WEN-Sound-Library-1.0.2.msi` | 59,712,014 字节（57 MB）；490 文件/17 组件；自包含 .NET 10 Windows Desktop 运行时；2026-10-16 20:53 重建（含 D6 版本修复） |
| 兜底：便携版 | `publish-sc/`（490 文件，自包含） | 与 MSI 内嵌文件逐字节一致（App.dll 187,392 / App.exe 162,304，版本 1.0.2.0） |
| 安装说明 | `outputs/INSTALL.txt` | 已更新（D1-D6 修复清单 + 升级安全判定 + 运行期验证状态） |
| 升级安全核验 | `outputs/V1-UPGRADE-SAFETY-REPORT.md` | 判定 SAFE TO UPGRADE；用户演练命令与验证清单 |

重建命令（确定性）：`installer/build_msi.sh 1.0.2`
（publish → generate_product_wxs.py → wix build；wxs 为确定性输出：组件 GUID=UUID5、文件排序稳定）

## 2. 静态验证结果（INS-01 ~ INS-04，全部通过）

| 编号 | 验证项 | 预期 | 实际 | 证据 |
|---|---|---|---|---|
| INS-01 | 文件清单 | 490 文件与 publish 源一致、无 pdb | ✅ 一致（重新构建后复核） | 构建日志文件分组统计 |
| INS-02 | ICE 校验 | 无新增阻断级 | ✅ 仅余 ICE64/ICE60/ICE91（与 1.0.0 相同已知可接受项：ICE64=ProgramsDir 共享目录不挂 RemoveFile，安全优先取舍） | wix build 输出 |
| INS-03 | D2 per-user 强制 | ALLUSERS=2 + MSIINSTALLPERUSER=1 写入 Property 表 | ✅ `<Property Id="ALLUSERS" Value="2" />` / `<Property Id="MSIINSTALLPERUSER" Value="1" />` | `grep installer/Product.wxs` |
| INS-04 | D1 快捷方式目录 | ProgramMenuFolder 标准目录 | ✅ `<StandardDirectory Id="ProgramMenuFolder">` + StartMenuShortcutComponent | `grep installer/Product.wxs` |

Product.wxs 头注释完整记录 D1/D2 的根因与方案取舍（含被废弃的构建后补丁路径实证）。

## 3. D2 方案说明（MS 官方 Single Package Authoring）

- `Scope="perUser"` 单独使用只设 `InstallPrivileges=limited`，**不写 ALLUSERS**——
  安装上下文依赖调用路径（提权/非提权），存在不确定性（**2026-10-17 修订**：
  初版"提权即解析为 per-machine"的结论已被升级安全核验推翻——1.0.0 经 API 三重
  实证为 per-user unmanaged 安装，HKLM ARP 条目系提权执行 per-user 安装时
  Windows Installer 的登记行为，详见 `V1-UPGRADE-SAFETY-REPORT.md` 第 1 节）；
- 构建后补丁全部失败（实证废弃）：`Value=""` → WIX0006；`Value="{}"` → 写入字面量"{}"；
  `Secure="yes"` 无 Value → 静默跳过；Python msilib/COM/P/Invoke 空值路径 → MSI 引擎拒绝（rc=1627）；
- **采用方案**：`ALLUSERS=2` + `MSIINSTALLPERUSER=1`（MSI 5.0+，Win10/11 内置）——
  两值均非空可原生写入，任何调用路径下安装器均按 MSIINSTALLPERUSER 解析为 per-user；
  MS 文档：安装后所有更新/修复/卸载沿用同一安装上下文。

## 4. 运行期验证——升级安全判定与用户执行命令

> **2026-10-17 升级安全核验结论：SAFE TO UPGRADE**（证据链见
> `outputs/V1-UPGRADE-SAFETY-REPORT.md`：同 UpgradeCode、同 per-user 上下文、
> `MsiEnumRelatedProductsW` 实测可发现 1.0.0、Upgrade 检测范围覆盖 1.0.0、
> 用户数据目录硬隔离且 md5 基线零变动）。
>
> 沙箱限制：沙箱内 MSI 安装必失败（Installer 缓存/注册写入被阻断，4 次实证），
> 真实升级演练由用户执行；命令如下。

**A. 1.0.0 → 1.0.2 升级**（以管理员身份打开 PowerShell；可能弹 UAC——
原 1.0.0 为提权安装，其卸载需同等权限，属正常行为）

```powershell
msiexec /i "E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\WEN-Sound-Library-1.0.2.msi" /l*v "$env:TEMP\wsl-upgrade-102.log"
```

预期：自动卸 1.0.0 装 1.0.2；日志尾部 "Installation operation completed successfully"。

**B. 验证清单**（升级完成后逐项核对，全部打勾即演练通过）

1. "应用和功能"中 DisplayVersion = 1.0.2；
2. 开始菜单 → 程序 → WEN Sound Library 快捷方式存在且可启动；
3. 应用"帮助 → 关于"显示 **1.0.2**（D6 修复验证）；
4. 用户数据完好：
   `(Get-FileHash "$env:LOCALAPPDATA\WEN Sound Library\data\library.db").Hash`
   仍为 `7497CA56EDD90115101E65EA796EA5C0`；
5. 安装树位于 `%LOCALAPPDATA%\Programs\WEN Sound Library\`（per-user 路径）。

**C. 安装后冒烟**

```powershell
& "$env:LOCALAPPDATA\Programs\WEN Sound Library\WENSoundLibrary.App.exe" --smoke
```

预期：输出 `SMOKE OK`，退出码 0。

**D. 卸载演练（最后执行）**

```powershell
msiexec /x "E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\WEN-Sound-Library-1.0.2.msi" /l*v "$env:TEMP\wsl-102-uninstall.log"
```

预期：安装树清理干净；用户数据目录原样保留；开始菜单快捷方式移除；
无残留服务/启动项。

**回退预案**：万一升级异常，`installer/WEN-Sound-Library-1.0.0.msi` 原包保留，
直接重装恢复 1.0.0；用户数据目录独立，不受任何安装/卸载影响。

## 5. 与 1.0.0 的关系

- UpgradeCode 固定：1.0.0 → 1.0.2 为同产品同上下文升级（自动卸旧装新，拒绝降级）；
- **1.0.2 保持 per-user 强制方案是正确的**——1.0.0 实际为 per-user 安装
  （API 实证），同上下文升级无需迁移；ALLUSERS=2+MSIINSTALLPERUSER=1 保证
  任何调用路径下上下文确定；
- 1.0.2 修复内容（D1-D6）详见 `outputs/V1-DEFECT-REGISTER.md` 与 `outputs/INSTALL.txt`；
- 已安装 1.0.0 的用户升级前建议先在应用内"文件 → 创建备份"（数据目录本就独立，
  此为纵深保险）。

## 6. 已知限制

- 沙箱内 MSI 安装/升级必失败（Installer 缓存与注册写入被环境阻断，4 次实证）——
  运行期演练须在沙箱外由用户执行，命令见第 4 节；
- ICE64（共享目录不挂 RemoveFile）为有意取舍：避免误删用户共享目录，安全优先；
- 便携版与安装器同为自包含构建（publish-sc/），MSI 内嵌文件与便携版逐字节一致。

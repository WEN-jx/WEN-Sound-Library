# WEN Sound Library V1 安装器报告（INSTALLER REPORT）

日期：2026-10-16 ｜ 版本：1.0.2 修复版 ｜ 依用户 V1 质量专项授权书第七部分（安装包与正式发布测试）编制

## 1. 交付物清单

| 交付物 | 路径 | 规格 |
|---|---|---|
| **主交付：安装器** | `installer/WEN-Sound-Library-1.0.2.msi` | 59,712,014 字节（57 MB）；490 文件/17 组件；自包含 .NET 10 Windows Desktop 运行时 |
| 兜底：便携版 | `outputs/WEN-Sound-Library-1.0.2-win-x64\` | 22 文件；框架依赖（需 .NET 10 Windows Desktop Runtime） |
| 安装说明 | `outputs/INSTALL.txt` | 已更新（D1-D5 修复清单 + 运行期验证状态） |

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

- `Scope="perUser"` 单独使用只设 `InstallPrivileges=limited`，**不写 ALLUSERS**——提权令牌下
  Windows Installer 仍按 per-machine 解释（1.0.0 实证：ARP 入 HKLM）；
- 构建后补丁全部失败（实证废弃）：`Value=""` → WIX0006；`Value="{}"` → 写入字面量"{}"；
  `Secure="yes"` 无 Value → 静默跳过；Python msilib/COM/P/Invoke 空值路径 → MSI 引擎拒绝（rc=1627）；
- **采用方案**：`ALLUSERS=2` + `MSIINSTALLPERUSER=1`（MSI 5.0+，Win10/11 内置）——
  两值均非空可原生写入，安装器按 MSIINSTALLPERUSER 解析为 per-user 默认安装上下文。

## 4. 运行期验证（待用户执行）——提权安装命令

> **授权书约束**：严禁在用户机器上擅自重新安装/升级/卸载或覆盖现有 1.0.0；
> 以下命令由用户自行执行。**本机实测：非提权安装返回 1603**
> （`C:\Windows\Installer\inprogressinstallinfo.ipi` 写入被拒，错误 2503/0x80030005——
> 疑为前次失败事务占用 Installer 缓存；Product.wxs 已重生成重建，待提权复验）。

**A. 提权安装（验证 D2：per-user 保持 + D1：开始菜单快捷方式）**

```powershell
# 以管理员身份打开 PowerShell，执行：
msiexec /i "E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\WEN-Sound-Library-1.0.2.msi" /l*v "$env:TEMP\wsl-102-install.log"
```

预期结果（请回填）：
1. 安装完成，无 1603；
2. **ARP 条目在 HKCU**（验证 D2）：注册表
   `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\` 下存在本产品
   （ProductCode 见 MSI Property 表；HKLM 下**不应**存在）；
3. **开始菜单快捷方式在用户目录**（验证 D1）：`%APPDATA%\Microsoft\Windows\Start Menu\Programs\WEN Sound Library\` 下有快捷方式；
4. 安装树：`%LOCALAPPDATA%\Programs\WEN Sound Library\` 完整。

**B. 安装后冒烟**

```powershell
& "$env:LOCALAPPDATA\Programs\WEN Sound Library\WENSoundLibrary.App.exe" --smoke
```

预期：输出 `SMOKE OK`，退出码 0。

**C. 覆盖升级（先装 1.0.2，再用同包升级一次，验证自动卸旧装新）**

```powershell
msiexec /i "E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\WEN-Sound-Library-1.0.2.msi" /l*v "$env:TEMP\wsl-102-upgrade.log"
```

预期：自动卸旧装新；`%LOCALAPPDATA%\WEN Sound Library\` 用户数据完好（升级前后比对 library.db 指纹）。

**D. 卸载演练（最后执行）**

```powershell
msiexec /x "E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\WEN-Sound-Library-1.0.2.msi" /l*v "$env:TEMP\wsl-102-uninstall.log"
```

预期：安装树清理干净；用户数据目录原样保留；开始菜单快捷方式移除；
无残留服务/启动项。

## 5. 与 1.0.0 的关系

- UpgradeCode 固定：1.0.0 → 1.0.2 为同产品升级（自动卸旧装新，拒绝降级）；
- 1.0.2 修复内容（D1-D5）详见 `outputs/V1-DEFECT-REGISTER.md` 与 `outputs/INSTALL.txt`；
- 已安装 1.0.0 的用户升级前建议先在应用内"文件 → 创建备份"。

## 6. 已知限制

- 本机非提权安装 1603（Installer 缓存写入被拒）——需提权执行，见第 4 节；
- ICE64（共享目录不挂 RemoveFile）为有意取舍：避免误删用户共享目录，安全优先；
- 便携版为框架依赖版（需 .NET 10 Windows Desktop Runtime）；安装器为自包含（零外部依赖）。

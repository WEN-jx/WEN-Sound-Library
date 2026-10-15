# Stage 8：安装程序（per-user MSI）与发布打包

日期：2026-10-15。状态：**安装器开发完成并通过静态/构建验证；真实安装/卸载/升级演练按用户要求推迟，未执行。**

## 1. 交付物

| 产物 | 说明 |
|---|---|
| `installer/WEN-Sound-Library-1.0.0.msi` | per-user、自包含安装包（58 MB，内含 .NET 10 Windows Desktop 运行时，目标机零外部依赖） |
| `installer/build_msi.sh` / `build_msi.cmd` | 一键可复现构建脚本（publish → 生成 wxs → wix build） |
| `installer/tools/generate_product_wxs.py` + `installer/Product.wxs` | 文件清单驱动的 wxs 生成器；`Product.wxs` 为生成物（490 文件 / 16 组件），已在版本控制内 |
| `publish-sc/` | MSI 的文件来源（Release 自包含 publish，无 .pdb，已 gitignore） |

## 2. 安装包设计

- **per-user、免 UAC**：`Scope="perUser"`，安装目录 `%LOCALAPPDATA%\Programs\WEN Sound Library\`，全程不需要管理员权限。
- **用户数据硬隔离**：数据库/索引/收藏位于 `%LOCALAPPDATA%\WEN Sound Library\data\`，wxs 中不存在任何指向该目录的资源——安装、升级、卸载在文件层面均不可能触达用户数据。
- **升级语义**：固定 `UpgradeCode=80e407c2-d0af-48ae-b0e7-d38e69b819af` + `MajorUpgrade`（AllowDowngrades=no）。同 UpgradeCode 的新版本自动卸旧装新；低版本被拒绝并给出中文提示。后续版本只需在 `build_msi.sh <new-version>` 提升版本号，组件 GUID 由 UUID5 确定性派生，跨构建稳定，不破坏升级链。
- **事务与清理**：MSI 失败整体回滚；不注册服务、不加启动项、不写系统目录；每个组件登记 `RemoveFile`/`RemoveFolder(uninstall)`。
- **开始菜单快捷方式**：per-user `%APPDATA%\...\Start Menu\Programs\WEN Sound Library\`，卸载随删。

## 3. 已验证（静态/构建层，本次会话实测）

1. `installer/build_msi.sh 1.0.0` 端到端跑通：publish → wxs → MSI，退出码 0。
2. **确定性**：重跑 `generate_product_wxs.py` 与 10-15 02:57 所用 wxs diff 为空；文件清单与 `publish-sc/` 实际内容逐一比对一致（490 = 490）。
3. wxs 覆盖 `Data/Migrations` 全部 3 个迁移脚本（0001_initial / 0002_global_name_index / 0003_facet_indexes），随包分发，目标机首启可执行迁移。
4. 发布编排排除调试符号（`-p:DebugType=none -p:DebugSymbols=false`），MSI 内不含任何 `.pdb`（曾发现默认 publish 会多带 4 个符号文件，已在脚本中显式消除）。
5. `wix build` 成功即满足显式 ICE 规则（见下）；包内版本号 1.0.0、Scope=perUser、UpgradeCode 与设计一致。

### ICE 取舍（已知且有意接受）

- ICE64：共享目录 `%LOCALAPPDATA%\Programs` 与开始菜单 `...\Microsoft\Windows` 节点不挂 RemoveFile——卸载时误删将波及其他程序，安全优先。
- ICE91：per-user 目录不随 ALLUSERS 变化（warning），与本包"仅 per-user"定位一致。
- ICE60：个别无版本资源文件未声明 Language（warning）。

ICE38/ICE57（per-user 组件 KeyPath = HKCU 注册表值）已显式满足。

## 4. 推迟项（测试侧，等用户通知后执行）

以下均为**运行期验证**，本次未执行，不宣称通过：

1. **干净机安装**：免 UAC 完成安装；检查 ARP（应用和功能）条目、开始菜单快捷方式、`%LOCALAPPDATA%\Programs\WEN Sound Library\` 文件树完整。
2. **安装后启动**：`WENSoundLibrary.App.exe --smoke` 期望 `SMOKE OK`；GUI 主窗口正常显示（10-15 01:51 的 ProgressBar OneWay 绑定修复后尚未复跑 GUI）。
3. **升级演练**：构造 1.0.1（或修改版 1.0.0）覆盖安装，验证自动卸旧装新与降级拒绝；用户数据库在升级后完好。
4. **卸载演练**：卸载后安装树被完整清理；`%LOCALAPPDATA%\WEN Sound Library\` 用户数据原样保留；无残留服务/启动项。
5. **1603 疑点复验**：10-15 00:47/00:49 两次 `msiexec` 安装返回 1603，日志指向 `C:\Windows\Installer\inprogressinstallinfo.ipi` 写入被拒（错误 2503，0x80030005）。疑因为前一次失败事务未清理占用 Installer 缓存。Product.wxs 已于 02:57 重生成并重建 MSI，但**修复后再未复验安装**——复验列入本清单第 1 项。

## 5. 与其他 Stage 的关系

- Stage 7 报告中"未提供 MSI/EXE 安装器"的阻断项，开发侧已闭合；Gate 结论的最终更新见 `outputs/V1_Gate_Report.md`（仍为"未通过"，待本报告第 4 节演练闭环后重跑）。
- 便携版 `outputs/WEN-Sound-Library-v1-win-x64/` 保留为无安装器场景的兜底交付（framework-dependent，需预装 .NET 10 Windows Desktop Runtime）。

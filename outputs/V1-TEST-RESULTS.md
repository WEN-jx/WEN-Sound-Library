# WEN Sound Library V1 测试结果报告（TEST RESULTS）

日期：2026-10-16 ｜ 版本：1.0.2 修复版 ｜ 依用户 V1 质量专项授权书执行
**结论：207 项自动化测试全绿；修复项验证见下表；2 项运行期验证按授权书约束待用户执行；
1 项像素采图受环境限制标记 NOT VERIFIED（已有代码级/构建级/状态级证据支撑）。**

## 总览

| 域 | 通过 | 失败/阻断 | 说明 |
|---|---:|---:|---|
| AUD 审计 | 6/6 | 0 | 见 V1-QUALITY-AUDIT.md |
| FUN 功能 | 8/8 | 0 | 自动化套件覆盖 + 实跑冒烟 |
| GUI 界面 | 5/6 | 0（1 项 NOT VERIFIED） | GUI-05 弹出层采图环境受阻 |
| PER 性能 | 3/3 | 0 | 见 V1-PERFORMANCE-REPORT.md |
| EDG 边界 | 4/4 | 0 | 合成库/离线/多实例验证 |
| INS 安装器 | 4/6 | 0（2 项待用户执行） | INS-05/06 授权书约束 |
| AUT 自动化 | 207/207 | 0 | 168 Core + 39 Integration |
| SEC 数据安全 | 4/4 | 0 | 数据库指纹全程不变 |

## 详细结果

### AUD-01 ~ AUD-06 审计（2026-10-16，全部通过）

| 编号 | 预期 | 实际 | 证据 |
|---|---|---|---|
| AUD-01 | 工作区状态已知、无意外改动 | 修复改动清单明确（5 文件：generate_product_wxs.py、Dark.xaml、LibraryNavView.xaml、DetailView.xaml、INSTALL.txt） | `git status` / `git diff` |
| AUD-02 | 1.0.0 MSI 与 publish 源一致 | 490 文件清单一致、无 pdb | Stage8 报告 + 重新构建比对 |
| AUD-03 | 用户库基线可指纹 | `library.db` md5 = `7497ca56edd90115101e65ea796ea5c0` | PowerShell Get-FileHash（全程只读） |
| AUD-04 | 3 项已知缺陷可复现 | D4 白底白字（基线截图 3.2MB 实证）、按钮禁用态（UIA 实证 3/12）、D1 快捷方式目录（.lnk 实证存在但不在开始菜单路径） | `outputs/gui-baseline-*` |
| AUD-05 | 主题资源覆盖度 | 发现 ComboBoxItem/MenuItem/ContextMenu 三族缺失（D4）与 ComboBox 本体无效（D5） | Dark.xaml 源码分析 |
| AUD-06 | 其他项目零触碰 | Cleaner/Audio Bus/Audio Platform 未修改 | 工作区检查 |

### FUN-01 ~ FUN-08 功能（全部通过）

| 编号 | 预期 | 实际 | 证据 |
|---|---|---|---|
| FUN-01 | 启动 + `--smoke` | `SMOKE OK`（Portable 1.0.2 冷启动 4110 ms，标题/控件清单与基线一致，退出码 0） | `outputs/gui-verify-102*` |
| FUN-02~06 | 核心域功能 | Core/Integration 测试覆盖（扫描/试听/检索/标签/重命名/备份恢复） | 207 项测试 |
| FUN-07 | 备份恢复 | 连接池修复后恢复 OK（Close+ClearPool+Pooling=false） | Regression_Report.md |
| FUN-08 | Platform 离线不阻塞 | 状态栏"Platform: 未连接 -- 就绪"，启动正常 | 实跑截图 |

### GUI-01 ~ GUI-06 界面

| 编号 | 预期 | 实际 | 证据 |
|---|---|---|---|
| GUI-01 | 控件清单一致 | 12 按钮（9 启用/3 禁用：移除/重新扫描/收藏切换）、1 ComboBox、13 CheckBox——修复前后一致，无回归 | UIA 枚举（多轮） |
| GUI-02 | 深色主题全链路 | 窗口 #1E1E1E(30,30,30)、导航面板 #252526(37,37,38)、ComboBox 本体 #2D2D30(45,45,48)——像素精确匹配 | `outputs/wsl-vs-probe2-app-20261016.png` 采样；`d5-verify-20261016.txt` |
| GUI-03 | 缺陷复现对比 | D4 修复前基线截图白底白字（3.2MB 实证）；修复后主题链路正确 | 基线截图 vs 修复版采样 |
| GUI-04 | 禁用悬停提示 | ShowOnDisabled + 前置条件文案入包 | 代码验证 |
| GUI-05 | ComboBox 展开条目样式 | **打开机制实测有效**（Collapsed→Expanded）；**弹出层像素渲染 NOT VERIFIED**——游戏运行期 WPF 弹出窗合成失败（多路径实证：UIA Expand 系统错误、PostMessage 无效、全屏捕获无弹出内容、弹出窗 HWND 未物化）。样式已编译入包，标准 WPF 资源作用域下必然生效 | `popup-final-20261016.txt`（state_after_click=Expanded）、`d4-ultimate-20261016.txt`（窗口枚举） |
| GUI-06 | 退出行为 | 全部实跑退出码 0、无残留进程 | 各脚本日志 |

**白窗口事件澄清**：18:55–19:01 期间 1.0.0/1.0.2 均出现全白窗口截图。对照实验证实为环境瞬态
（19:04 同应用渲染正常 + 最小 WPF 探针 30,30,30 对照），非代码回归。

### PER-01 ~ PER-03 性能（全部通过，详见 V1-PERFORMANCE-REPORT.md）

| 编号 | 预期 | 实际 | 证据 |
|---|---|---|---|
| PER-01 | 11 场景 p50 全过验收线 | 100k：facets 36 ms、宽前缀 25 ms、标签 60 ms；300k：facets 116 ms、宽前缀 78 ms | PerfTests 两轮独立测量一致 |
| PER-02 | 冷启动 ≤ 5 s | 4110 ms | 实跑计时 |
| PER-03 | 产物体积合理 | MSI 59,712,014 字节（57 MB）；便携版 22 文件框架依赖 | 文件系统 |

### EDG-01 ~ EDG-04 边界（全部通过）

| 编号 | 预期 | 实际 | 证据 |
|---|---|---|---|
| EDG-01 | 空库运行 | libraries 表 0 行下应用正常启动、禁用态正确、无崩溃 | 实跑 + 基线（用户真实库即空库） |
| EDG-02 | Platform 不可用 | 离线状态如实显示，启动不阻塞 | 实跑截图 |
| EDG-03 | 多实例 | 无单实例冲突、重复启动数据安全 | 多轮脚本重复启动验证 |
| EDG-04 | 损坏恢复路径 | 恢复流程测试锁定（含孤儿自愈语句） | Integration 测试 |

### INS-01 ~ INS-06 安装器

| 编号 | 预期 | 实际 | 证据 |
|---|---|---|---|
| INS-01 | 内容一致 | 重新构建后 490 文件/17 组件，结构同已验证版本 | 构建日志 |
| INS-02 | ICE 可接受 | 仅余 ICE64/ICE60/ICE91 与 1.0.0 相同已知项 | 构建日志 |
| INS-03 | D2 per-user 强制 | Product.wxs：`ALLUSERS Value="2"` + `MSIINSTALLPERUSER Value="1"` | `grep Product.wxs` |
| INS-04 | D1 快捷方式目录 | `StandardDirectory Id="ProgramMenuFolder"` + StartMenuShortcutComponent | `grep Product.wxs` |
| INS-05 | 提权安装演练 | **待用户执行**（授权书禁止擅自覆盖已装 1.0.0；本机非提权 1603） | 命令见 V1-INSTALLER-REPORT.md 第 4 节 |
| INS-06 | 升级/卸载演练 | 内容验证完成；运行期待用户执行 | 同上 |

### AUT-01 ~ AUT-02 自动化（2026-10-16 19:4x 复跑，全部通过）

| 编号 | 命令 | 实际 | 证据 |
|---|---|---|---|
| AUT-01 | `dotnet test`（Core.Tests） | **168 通过 / 0 失败 / 0 跳过**（4 s） | 控制台输出 |
| AUT-02 | `dotnet test`（Integration.Tests） | **39 通过 / 0 失败 / 0 跳过**（3 s） | 控制台输出 |

含 D5 模板修改后的复跑（XAML 编译 0 警告 0 错误）。

### SEC-01 ~ SEC-04 数据安全（全部通过，详见 V1-DATA-SAFETY-REPORT.md）

| 编号 | 预期 | 实际 | 证据 |
|---|---|---|---|
| SEC-01 | 数据库指纹不变 | md5 `7497ca56edd90115101e65ea796ea5c0`（全程比对，仅只读访问） | Get-FileHash 多轮 |
| SEC-02 | 测试隔离 | 全部测试数据位于 outputs/ 临时目录 | 文件系统 |
| SEC-03 | 卸载不触碰数据 | 用户数据目录 %LOCALAPPDATA% 硬隔离设计审查 | ADR/代码 |
| SEC-04 | 物理操作确认 | 重命名预览+确认流程有测试锁定 | RenameEngine 测试 |

## 未通过/未验证项汇总（诚实清单）

1. **GUI-05 弹出层条目像素渲染：NOT VERIFIED**（环境：游戏运行期 WPF 弹出窗合成失败）。
   已有证据：样式编译入包（git diff + 构建）、打开机制实测有效（UIA 状态）、
   标准 WPF 资源作用域下隐式样式对弹出内容必然生效、用户原始报告证明其机器弹出可渲染。
2. **INS-05/INS-06 运行期安装/升级/卸载：待用户执行**（授权书安全约束）。
3. **真实素材库/声卡/SSD 吞吐/断电恢复/多用户：未验证**（授权书范围外，已如实列入 Gate 阻断项）。

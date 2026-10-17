# WEN Sound Library V1 缺陷登记表（DEFECT REGISTER）

日期：2026-10-16 初版 ｜ 2026-10-17 升级安全核验修订（D2 结论修正 + D6 新增）｜ 版本：1.0.2 重建版 ｜ 审计人：WorkBuddy AI（依用户 V1 质量专项授权书执行）

## 缺陷总览

| 编号 | 级别 | 标题 | 状态（1.0.2） | 验证方式 |
|---|---|---|---|---|
| D1 | P1 | MSI 开始菜单快捷方式建到不在开始菜单路径的目录 | 已修复 | MSI 目录树反编译 + Shortcut 表转储验证 |
| D2 | P1 | 提权安装上下文不确定（无 ALLUSERS 属性） | 已修复 | Property 表验证；上下文实证见 D2 节与升级安全报告第 1 节 |
| D3 | P3 | 禁用按钮悬停无任何提示 | 已修复 | 代码验证 + 实跑控件清单 |
| D4 | P2 | 筛选下拉白底白字 | 已修复（样式入包） | 代码验证；弹出层像素渲染 NOT VERIFIED（环境） |
| D5 | P2 | 排序下拉框本体渲染白色（1.0.2 审计新发现） | 已修复 | 像素级实测（45,45,48）+ 弹出功能实测（Expanded） |
| D6 | P2 | 程序集版本号与 About 对话框硬编码 1.0.0（升级核验新发现） | 已修复 | MSI File 表转储（1.0.2.0）+ 207 测试复跑全绿 |

---

## 修订说明（2026-10-17，依《V1-UPGRADE-SAFETY-REPORT.md》）

- **D2 现象描述修正**：初版判定"1.0.0 提权安装后为 per-machine（ARP 入 HKLM）"。
  经升级安全核验四层取证（MsiGetProductInfoExW USERUNMANAGED rc=0/MACHINE rc=1605、
  HKCU\Software\Microsoft\Installer\Products 缓存存在、HKLM\SOFTWARE\Classes\Installer\Products
  无本产品、MsiEnumRelatedProductsW 枚举成功），**1.0.0 实际为 per-user unmanaged 安装**。
  HKLM ARP 条目系提权执行 per-user 安装时 Windows Installer 的登记行为
  （ARP 登记位置 ≠ 产品安装上下文）。ALLUSERS=2+MSIINSTALLPERUSER=1 修复的意义随之
  修正为：**消除无属性时安装上下文依赖调用路径的不确定性**（任何调用方式下均为 per-user），
  而非"纠正 per-machine 误解析"。1.0.0→1.0.2 为同上下文升级，判定 SAFE TO UPGRADE。
- **D6 新增**：升级核验清单项 9/10 中发现并已修复（详见 D6 节）。

---

## D1（P1）开始菜单快捷方式建错目录

**现象**：安装后开始菜单中找不到 WEN Sound Library 入口。
**根因**：`generate_product_wxs.py` 用 `AppDataFolder` 手工拼接 `Microsoft\Windows\WEN Sound Library` 目录树。
`AppDataFolder`（%APPDATA%\Roaming）解析出的路径不在任何开始菜单路径（用户/公共 ProgramMenuFolder）上，
快捷方式虽写入该目录（实测 2419 字节 .lnk 存在），但开始菜单永远不会显示它——"装了但找不到"。
**修复**：目录树改用 `<StandardDirectory Id="ProgramMenuFolder">`（标准用户开始菜单目录），
快捷方式组件挂到该目录下。
**验证**：1.0.2 MSI 反编译确认 `StandardDirectory Id="ProgramMenuFolder"` 与 `StartMenuShortcutComponent` 就位；
ICE 校验仅余与 1.0.0 相同的已知可接受项（ICE64/ICE60/ICE91 warnings，安全优先的有意取舍）。
**证据**：`outputs/gui-verify-*.txt` 系列、`installer/Product.wxs`（`grep ProgramMenuFolder`）。

## D2（P1）安装上下文不确定（2026-10-17 修订：初版"per-machine 误解析"结论已推翻）

**初版现象（已修正）**：1.0.0 在提权令牌下安装后，ARP 条目进入 HKLM，
初版据此判定为 per-machine 安装、与 per-user 定位矛盾。
**修订后事实**：`V1-UPGRADE-SAFETY-REPORT.md` 第 1 节四层取证证明 1.0.0 实为
**per-user unmanaged**（MsiGetProductInfoExW：USERUNMANAGED 全部属性 rc=0、
MACHINE 全部 rc=1605；HKCU\Software\Microsoft\Installer\Products 缓存存在；
HKLM\SOFTWARE\Classes\Installer\Products 无本产品；MsiEnumRelatedProductsW
在当前用户上下文枚举出 {6A48E4F3}）。HKLM ARP 条目是提权执行 per-user 安装时
Windows Installer 的登记行为，不等于 per-machine 上下文。
**根因（保留）**：WiX `Scope="perUser"` 只设 `InstallPrivileges=limited`，**不写 ALLUSERS 属性**——
安装上下文依赖调用路径（提权/非提权），存在不确定性。
构建后补丁路径全部失败（已实证废弃）：`Value=""` → WIX0006 拒绝；`Value="{}"` → 写入字面量"{}"（非空反而强制 per-machine）；
`Secure="yes"` 无 Value → 行被静默跳过；Python msilib（空串转 NULL/损坏文件）、COM WindowsInstaller（空串转 VT_NULL）、
P/Invoke msi.dll（MsiViewModify 空值 rc=1627）——MSI 引擎原生拒绝空字符串属性。
**修复（MS 官方 Single Package Authoring）**：`<Property Id="ALLUSERS" Value="2" />` +
`<Property Id="MSIINSTALLPERUSER" Value="1" />` 写入 Property 表。
ALLUSERS=2 使安装器按 MSIINSTALLPERUSER 解析上下文（MSI 5.0+，Win10/11 内置，两值均非空可原生写入）。
MS 文档明确：安装后所有更新/修复/卸载沿用同一安装上下文——1.0.2 升级后产品保持 per-user。
**验证**：1.0.2 MSI Property 表确认 `ALLUSERS=[2]` / `MSIINSTALLPERUSER=[1]` 就位；
1.0.0→1.0.2 升级安全性经 API/注册表/MSI 表三级证据链判定 **SAFE TO UPGRADE**
（见 `outputs/V1-UPGRADE-SAFETY-REPORT.md`）；运行期最终演练由用户按该报告第 6 节执行。

## D3（P3）禁用按钮悬停无提示

**现象**：用户报告"按钮无法点击"。核查实为设计行为误报：UIA 实证 12 个按钮中仅 3 个禁用
（移除/重新扫描/收藏切换），均依赖选中项；用户数据库 `libraries` 表 0 行（从未添加音效库），
禁用是正确的前置条件保护。**真问题是禁用时悬停灰色按钮无任何解释**（WPF 禁用控件默认不显示 ToolTip，
`ShowOnDisabled=False`）。
**修复**：三个按钮加 `ToolTipService.ShowOnDisabled="True"` + 提示语补前置条件说明
（"移除（仅断开关联，不删文件；需先选中一个音效库）"、"重新扫描选中的音效库（需先选中一个音效库）"、
"收藏切换（需先选中一个文件）"）。
**验证**：代码验证 + 实跑控件清单（12 按钮/9 启用/3 禁用，与基线一致，无回归）。

## D4（P2）筛选下拉白底白字

**现象**：筛选/排序下拉展开后条目白底白字，无法阅读。
**根因**：Dark.xaml 有 `ComboBox` 本体样式但**未样式化 `ComboBoxItem`**——下拉 Popup 内的条目容器
回退默认浅色主题（白色背景），叠加全局白色 Window Foreground（Text #F1F1F1）= 白底白字。
MenuItem 子菜单弹出面与 ContextMenu 表面同源同病。
**修复**：Dark.xaml 新增：
- `ComboBoxItem` 样式：Background=PanelAlt、Foreground=Text、IsMouseOver→Accent、IsSelected→Accent；
- `MenuItem` 样式补 Background=Panel + IsHighlighted→Accent + 禁用态 TextDim；
- `ContextMenu` 样式：Background=Panel + Foreground=Text + BorderBrush。
**验证**：样式已编译入 1.0.2 便携版与 MSI（git diff + 构建验证）；
下拉**打开机制实测有效**（UIA ExpandCollapse 状态 Collapsed→Expanded，真实鼠标点击）；
**弹出层条目像素渲染未能采图**——本机游戏运行期 WPF 弹出窗口合成失败（弹出窗 HWND 未物化，
多路径实证：UIA Expand 抛系统错误、PostMessage 无效、全屏捕获无弹出内容）。标准 WPF 资源作用域下
隐式样式对弹出内容必然生效（用户原始报告即证明其机器上弹出可渲染），该项按授权书
"无法验证的标记 NOT VERIFIED，不能伪装成 PASS"如实标注。

## D5（P2）排序下拉框本体渲染白色（1.0.2 审计新发现）

**现象**：审计期像素采样发现排序 ComboBox 本体渲染 rgb=236,236,236（近白，Aero2 默认外观），
与深色主题割裂（对照：同窗口其他控件均正确深色）。
**根因**：WPF Aero2 默认 ComboBox 模板的只读面（ToggleButton）用**主题级静态资源**绘制背景
（`ComboBox.Static.Background`，白色），**忽略 ComboBox.Background 属性**——
因此样式里 `Background=PanelAlt` 对本体完全无效。属 1.0.0 既有缺陷
（2026-10-16 01:14 基线截图已含此形态，非本次回归；git diff 证实样式自 1.0.0 未变）。
**修复**：重写 ComboBox 模板（根因修复，非表面补丁）：
- 本体表面 Border 经 `TemplateBinding Background/BorderBrush` 绑定主题画笔（PanelAlt）；
- 切换按钮铺满本体（任意位置点击均可开合，保持原生行为），箭头右对齐；
- 弹出层（PART_Popup）表面 Panel + Border，条目 ComboBoxItem 样式生效；
- 悬停/选中统一 Accent 高亮（与菜单高亮一致）。
**验证（像素级实测）**：1.0.2 便携版实跑——本体三点采样 `rgb=45,45,48`（= PanelAlt #2D2D30 精确匹配，
修复前 236,236,236）；下拉功能保持（Collapsed→Expanded）；截图像素确认深色背景 + 浅色文字 + 箭头。
207 项自动化测试全绿（XAML 模板编译 0 警告 0 错误）。

## D6（P2）程序集版本号与 About 对话框硬编码 1.0.0（2026-10-17 升级核验新发现）

**现象**：`Directory.Build.props` 硬编码 `<Version>1.0.0</Version>`——
1.0.1/1.0.2 构建的程序集版本号从未更新（MSI File 表实证：1.0.2 MSI 内 App.dll
版本仍为 1.0.0.0）；且 `MainWindow.xaml.cs` About 对话框硬编码
"WEN Sound Library 1.0.0"。升级 1.0.2 后用户在"关于"中看到 1.0.0，
会误判升级失败（用户可见）。
**根因**：版本号单一来源缺失——props 写死、UI 写死，与 MSI ProductVersion 无联动。
**修复**（三处，根因修复）：
1. `build_msi.sh`：publish 传 `-p:Version=<version>`；
2. `Directory.Build.props`：AssemblyVersion/FileVersion 由 `$(Version)` 派生
   （裸构建默认 1.0.0，构建脚本覆盖，注释已说明）；
3. About 对话框：运行时读取程序集版本，永不再写死。
**验证**：1.0.2 MSI 重建后 File 表 App.dll/App.exe Version=**1.0.2.0**（msi.dll API 转储实证），
与 MSI ProductVersion 及便携版逐字节一致（187,392/162,304 字节）；
207 项测试在最终代码上复跑全绿（168 Core + 39 Integration）。

---

## 未发现缺陷但值得记录的观察

- **白窗口瞬态**：18:55–19:01 期间 1.0.0 与 1.0.2 均出现全白窗口截图。对照实验证明是**环境问题**：
  同应用在 19:04 渲染正常（像素验证），最小 WPF 探针对照（30,30,30）证明渲染管线可用；
  时序与 Steam 游戏会话吻合（GPU 合成状态），非代码回归。
- **PostMessage 无效**：本环境下 PostMessage 注入的鼠标/键盘消息不被 WPF 应用处理
  （ComboBox 状态不随消息变化），但真实鼠标点击有效——属沙箱/环境限制，非应用缺陷。
- **ICE64**（ProgramsDir 共享目录不挂 RemoveFile）：已知可接受取舍（安全优先，
  避免误删用户目录），与 1.0.0 一致。

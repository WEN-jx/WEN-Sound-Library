# WEN Sound Library V1 质量审计报告（QUALITY AUDIT）

日期：2026-10-16 ｜ 版本：1.0.2 修复版 ｜ 依用户 V1 质量专项授权书第二部分（施工前完整审计）与全过程执行记录编制

## 1. 审计范围与方法

| 项 | 内容 |
|---|---|
| 对象 | WEN Sound Library V1（.NET 10：Core net10.0 + WPF App net10.0-windows；Platform SDK 源码内置于 src/vendor/） |
| 工作区 | `E:\WorkBuddy Ai\2026-10-13-14-53-41` |
| 基线版本 | 已安装 1.0.0（`C:\Users\W E N\AppData\Local\Programs\WEN Sound Library\`） |
| 方法 | 静态审计（git/源码/产物反编译）+ 运行期取证（UIA 枚举、屏幕捕获、像素采样、窗口枚举、MSI 反编译）+ 自动化测试（207 项） |
| 安全约束 | 用户数据只读；临时数据仅限 outputs/ 临时目录；不触碰其他项目；不覆盖已装 1.0.0 |

## 2. 施工前审计结论（AUD-01 ~ AUD-06，全部通过）

### AUD-01 Git 与工作区
- 工作区存在明确的中途修改清单（本次审计修复的 5 个文件），无意外脏改动；
- 历史提交完整（Stage 0-8 开发成果已提交）。

### AUD-02 安装产物
- 1.0.0 MSI：490 文件/16 组件，与 publish 源一致，无 pdb，自包含 .NET 10 运行时；
- 便携版（v1）：24 文件框架依赖。

### AUD-03 用户数据基线
- `%LOCALAPPDATA%\WEN Sound Library\data\library.db`：md5 `7497ca56edd90115101e65ea796ea5c0`；
- `libraries` 表 **0 行**（用户从未添加音效库）——这是"按钮禁用"现象的根因上下文；
- 全程只读访问，终态指纹不变（SEC-01 通过）。

### AUD-04 已知缺陷核对（用户报告 3 项）
| 用户报告 | 审计判定 |
|---|---|
| 快捷方式缺失 | **属实（D1）**：.lnk 文件存在（2419 字节）但目录不在任何开始菜单路径 |
| 按钮无法点击 | **误报（D3）**：禁用是正确前置条件保护；真问题是悬停无提示 |
| 白底白字 | **属实（D4）**：下拉条目白底白字，基线截图实证 |

### AUD-05 主题资源结构审计
- Dark.xaml 为唯一主题（App.xaml 无条件加载，无浅色主题）；
- 覆盖缺口定位：ComboBoxItem / MenuItem / ContextMenu 三族缺失样式（D4 根因）；
- **新发现 D5**：ComboBox 本体样式存在但对渲染无效（Aero2 模板怪癖，见缺陷登记）。

### AUD-06 项目隔离
- WEN Sound Cleaner / Audio Bus / Audio Platform 全程未触碰；
- 协作边界（ADR-0001）：V1 仅 HashAsset（非破坏性），OrganizeLibrary 按设计不支持。

## 3. 审计发现的缺陷与修复（D1-D5）

见 `V1-DEFECT-REGISTER.md`。摘要：

| 编号 | 级别 | 一句话根因 | 修复 | 验证 |
|---|---|---|---|---|
| D1 | P1 | wxs 用 AppDataFolder 手工拼开始菜单路径 | ProgramMenuFolder 标准目录 | MSI 反编译 |
| D2 | P1 | Scope=perUser 不写 ALLUSERS；空值补丁全失败 | ALLUSERS=2 + MSIINSTALLPERUSER=1（MS 官方 Single Package Authoring） | Property 表；运行期待用户 |
| D3 | P3 | 禁用控件默认不显示 ToolTip | ShowOnDisabled + 前置条件文案 | 代码 + 实跑 |
| D4 | P2 | ComboBoxItem/MenuItem/ContextMenu 无深色样式 | 补齐三族样式 | 代码；弹出层像素 NOT VERIFIED（环境） |
| D5 | P2 | Aero2 只读面用主题静态背景、忽略 Background 属性 | 重写 ComboBox 模板 | **像素级实测通过**（45,45,48） |

## 4. 质量维度评估

### 4.1 代码与构建质量 — 优
- Release 构建 0 警告 0 错误（含 D5 XAML 模板）；
- 207 项自动化测试全绿（168 Core + 39 Integration）；
- 测试禁用并行化保证确定性；
- 历史真实缺陷修复有回归测试锁定（连接池/备份恢复）。

### 4.2 视觉与交互质量 — 良（1 项环境受限）
- 深色主题全链路像素级验证通过（窗口/面板/菜单/播放器/状态栏/ComboBox 本体）；
- 禁用态、悬停提示、控件清单一致性验证通过；
- ComboBox 弹出层条目渲染受本机游戏运行期 WPF 弹出窗合成失败影响未能采图（NOT VERIFIED，标准资源作用域下必然生效）。

### 4.3 安装器质量 — 良（运行期待用户）
- MSI 内容/ICE/Property 表/目录树全部静态验证通过；
- per-user 强制方案采用 MS 官方 Single Package Authoring（ALLUSERS=2 + MSIINSTALLPERUSER=1）；
- 提权安装与升级/卸载演练按授权书约束由用户执行。

### 4.4 数据安全 — 优
- 用户数据库指纹全程不变；
- 测试数据物理隔离；
- 用户数据目录与安装目录硬隔离（安装/升级/卸载不触碰）；
- 物理操作（重命名）预览+确认。

### 4.5 性能 — 良（合成数据）
- 11 场景 p50 全部过验收线（100k/300k 两轮独立测量一致）；
- 真实素材库/声卡/SSD 未验证（如实标注）。

## 5. 与 V1 Gate 的衔接

- V1_Gate_Report.md（2026-10-15 版）判定"暂不封板"，阻断项为运行期验证整体推迟；
- 本审计+修复+回归后：**自动化、静态验证、GUI 像素验证、性能复测已完成**；
- 仍待用户执行：INS-05 提权安装、INS-06 升级/卸载演练（命令见 V1-INSTALLER-REPORT.md 第 4 节）；
- 仍不可验证（授权书范围外）：真实素材/声卡/SSD/断电恢复/多用户——Gate 最终结论待用户回填。

## 6. 审计诚实性声明

本报告所有 PASS 均有编号化证据（命令输出/截图/像素采样/反编译结果）；
NOT VERIFIED 与待用户执行项均显式列出，未伪装完成。
环境限制（游戏 GPU 合成、PostMessage 无效、COM 拦截）均已对照实验证实并记录。

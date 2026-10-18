# WEN Sound Library · UI 2.0 设计系统与能力保护说明

> 文档性质声明（重要）
>
> 施工单中「第四部分 §4.2 的 23 项设计系统」与「第五部分 14 项既有能力」的**原文已不在本机任何位置**，
> 仅存在于最初对话中（当前上下文只剩摘要）。因此本文的 23 项设计系统与 14 项既有能力清单，
> **由 agent 依据实际代码、既有报告（`V1-UI-GAP-REPORT.md` / `V1-UI-REVIEW.md`）与本次真实运行观测归纳而成，
> 不是施工单原文的誊抄**。凡与施工单原文不一致处，以原文为准；本文可作原文的补充对照。
>
> 所有结论均可由仓库内文件与真实运行产物复核，未作任何「看起来实现了」的推断。

---

## 一、必须保护的 14 项既有能力（回归红线）

以下能力**在 UI 2.0 改造中必须继续可用**；本次改造后逐项复核方式与证据列在末列。
UI 2.0 只改「呈现与信息层级」，不改这些能力的**行为契约**。

| # | 能力 | 代码入口（证据） | UI 2.0 后复核方式 |
|---|------|------------------|-------------------|
| 1 | 五区布局（工具栏 / 左导航 / 中列表 / 右详情 / 底播放+状态） | `Views/MainWindow.xaml` | `04-播放与波形.png`、`01-主界面-有内容.png` |
| 2 | 深色主题与控件样式一致（含弹出层深色化） | `Themes/Dark.xaml` | 全部 12 张截图；本轮新修禁用态/工具栏回退 |
| 3 | 虚拟化列表 + keyset 续页 + 多选 | `ViewModels/FileListViewModel.cs`、`Views/FileListView.xaml.cs` | 25 条真实数据全量渲染；滚轮续页沿用原逻辑 |
| 4 | FTS5 全文搜索 + 多维筛选 + 排序 + 结果计数 + facets | `Core/Search/AudioSearchService.cs`、`Views/SearchPanelView.xaml` | `05-搜索过滤.png`（impact → 4 项）、`06-筛选命中.png`（96000 → 1 项） |
| 5 | 播放引擎（播放/暂停/停止/上一首下一首/进度/音量/波形/拖动定位） | `ViewModels/PlayerViewModel.cs`、`Controls/WaveformControl` | `04-播放与波形.png`（真实播放 00:02 + 波形 + 走针） |
| 6 | 详情面板（技术字段 + 标签 + 四身份 + 重命名历史） | `ViewModels/DetailViewModel.cs`、`Views/DetailView.xaml` | `03-列表选择与详情.png` |
| 7 | 音频库增删移 + 重新扫描 + 取消 | `ViewModels/LibraryNavViewModel.cs` | `10-添加音效库.png`；导航区按钮全部可点 |
| 8 | 备份 / 恢复 / 批量编辑 / 批量重命名 / 任务中心 | `ViewModels/MainViewModel.cs`、`Views/Dialogs/*` | `09-任务中心.png`、`11-批量编辑.png`、`12-批量重命名.png` |
| 9 | 键盘快捷键（Space / Enter / ↑↓ / / / F / Ctrl+A / Ctrl+E / Ctrl+R / Ctrl+T） | `Views/MainWindow.xaml.cs` `PreviewKeyDown` | 未改代码；Enter 触发的试听已在 `04` 佐证 |
| 10 | Platform 状态与降级（不可用不得阻断本地功能） | `Infrastructure/AppHost.cs`、`ViewModels/StatusBarViewModel.cs` | 全部截图状态栏均显示「Platform：不可用（本地功能不受影响）」且列表可用 |
| 11 | 三态空状态（无库 / 无结果 / 加载中） | `ViewModels/FileListViewModel.cs`、`Views/FileListView.xaml` | `02-空状态-无音频库.png`、`07-无结果.png` |
| 12 | 区间预听（入点 / 出点 / 循环 / 清除 + 波形双击设入点） | `ViewModels/PlayerViewModel.cs`、`Views/PlayerView.xaml` | `04` 中入点/出点/循环/清除按钮在位可点 |
| 13 | 列头点击排序 + UCS 分类导航 | `Views/FileListView.xaml.cs`、`ViewModels/LibraryNavViewModel.cs` | 列头排序新增可视反馈（见 §3）；导航 8 个分类在左栏 |
| 14 | 数据隔离（`--data-root`）与用户数据安全 | `App.xaml.cs` | 全部截图均在 `E:\Temp\ui2\...` 独立根目录运行，未触碰正式库 |

> 本次改造**未触碰**任何 Core / Platform / 数据迁移 / 命令实现代码；
> 变更仅限 `Themes/*`、`Views/*.xaml`、`Views/FileListView.xaml.cs`、
> 以及一个对话框的资源缺失修复（见 §4）。这是「能力不被破坏」的结构性保证。

---

## 二、设计系统 23 项（agent 归纳）

### 2.1 令牌层（1–9）— 单一事实来源 `Themes/Tokens.xaml`

| # | 令牌组 | 取值 | 说明 |
|---|--------|------|------|
| 1 | 语义色板 | `BgColor/PanelColor/PanelAltColor/SurfaceColor/BorderColor/BorderStrongColor/TextColor/TextDimColor/TextFaintColor/AccentColor/AccentHoverColor/AccentPressedColor/WarnColor/BadColor/OkColor` | 15 个语义色，禁止在控件样式里写死色值 |
| 2 | 语义画刷 | 上述色板一一对应的 `SolidColorBrush` | 视图统一引用画刷键 |
| 3 | 字体族 | `FontUi` = Microsoft YaHei UI, Segoe UI；`FontMono` = Consolas… | 中文优先 |
| 4 | 字号阶梯 | `FontXs 11 / FontSm 12 / FontMd 13 / FontLg 15`（`SmallFont=11` 兼容旧键） | 4 级 |
| 5 | 字重 | Normal / SemiBold（分区标题、字标）/ Bold | 3 级 |
| 6 | 间距刻度 | `Space1 4 / Space2 6 / Space3 8 / Space4 12 / Space5 16 / Space6 24` | 4 的倍数 + 6 |
| 7 | 圆角 | `RadiusSm 2 / RadiusMd 4 / RadiusLg 8` | 3 级 |
| 8 | 尺寸 | `RowHeight 24 / ToolbarH 40 / ControlH 26 / InputH 24 / StatusH 26` | 信息密度优先 |
| 9 | 内边距 | `Pad 8,4 / PadButton 10,3 / PadInput 6,3 / PadTight 4,2` | 4 组 |

### 2.2 组件规范（10–23）— `Themes/Dark.xaml`

| # | 组件 | 状态覆盖 | 关键实现 / 本轮修复 |
|---|------|----------|---------------------|
| 10 | 按钮 | 默认 / 悬停 / 按下 / 禁用 + 4 种语义变体（默认、`PrimaryButton`、`GhostButton`、`ToolButton`） | **重写 ControlTemplate 为纯 TemplateBinding**。Aero2 默认模板在禁用/默认态用主题级静态画刷绘制，忽略 Style 的 Background，导致禁用按钮变浅灰（D5 同类根因） |
| 11 | 输入框 | 默认 / 聚焦（Accent 描边）/ 禁用 + 光标色 + 选区色 | `CaretBrush`、`SelectionBrush` |
| 12 | 下拉框 | 默认 / 悬停 / 展开 / 选中项 | 沿用 D5 修复后的模板；新增 ToolBar 作用域桥接 |
| 13 | 复选框 | 未选 / 悬停 / 选中（Accent 填充 + 勾）/ 禁用 | **自绘模板**（默认模板是浅色方框，在深色主题下是白块） |
| 14 | 列表行 | 悬停 / 选中 / 选中+悬停 | ListViewItem 触发器（保留既有已验证策略，不重写模板以免破坏 GridView 列绑定） |
| 15 | 列头 | 默认 / 悬停 / 当前排序列 | 新增：点击列头后该列字色转 Accent 并加粗（排序可视反馈） |
| 16 | 树节点 | 悬停 / 选中 / 非活动选中 | 通过覆盖 `SystemColors.HighlightBrushKey` 等系统键统一为品牌色，避免逐控件重写模板 |
| 17 | 标签页 | 默认 / 悬停 / 选中（Accent 下划线） | 自绘 TabItem 模板 |
| 18 | 滑块 | 轨道 / 已填充段 / 拖拽手柄 / 悬停 | 自绘 Slider 模板（Accent 已填充 + 圆形手柄） |
| 19 | 滚动条 | 轨道透明 / 手柄默认 / 手柄悬停 | 细窄 10px 深色自绘，含横向/纵向双模板 |
| 20 | 菜单 / 右键菜单 | 普通 / 高亮（Accent）/ 禁用 / 分隔符 | MenuItem / ContextMenu 深色化 |
| 21 | 工具提示 | 深色面 + 细边框 | `ToolTip` 样式 |
| 22 | 徽标 | `Badge`（警告）/ `BadgeBad`（错误）/ `BadgeOk`（正常） | 保留原两键并新增 Ok |
| 23 | 进度条 | 轨道 + 指示条 | 自绘模板（`PART_Track` / `PART_Indicator`） |

### 2.3 令牌与组件的强制约束

1. 控件样式**只允许**引用 `Tokens.xaml` 的键，不得再出现硬编码色值/尺寸。
2. 既有资源键（`Bg/Panel/PanelAlt/Border/Text/TextDim/Accent/Warn/Bad/RowHeight/SmallFont/Pad/Badge/BadgeBad/DimText/SectionHeader/SectionTitle`）**全部保留**，视图绑定零破坏。
3. 任何改动 `Dark.xaml` 后必须重跑 207 项测试（见 `UI2-TEST-REPORT.md`）。

### 2.4 反模式（本轮踩到的坑，已固化为规则）

- **Aero2 模板忽略 Background**：Button/ComboBox 等默认模板在部分状态用主题级静态画刷，`Style` 的 `Background` 会被覆盖 → 深色应用必须重写模板。
- **ToolBar 作用域样式键**：ToolBar 会按其专用资源键（`ToolBar.ButtonStyleKey` 等）覆盖内部控件样式；不显式桥接就会退回 Aero2 浅色。
- **系统选择色**：TreeView/ListBox/TextBox 选中态取 `SystemColors`，深色主题下会回退浅蓝/白 → 统一覆盖系统键。

---

## 三、界面级重做映射

| 界面 | UI 2.0 变更 | 依据 |
|------|-------------|------|
| 主窗口工具栏 | 新增应用标识色块 + `AppMark` 字标；按钮分层（主操作 / 常规 / 低频菜单）；分隔改为深色分隔条 | `01-主界面-有内容.png` |
| 搜索区 | 搜索框深色化 + 清除按钮 `✕` 深色化；结果计数「结果 N 项」 | `05-搜索过滤.png` |
| 结果列表 | 列头字色分层；点击排序高亮当前列；行高 24、悬停/选中清晰 | 同 `01` |
| 详情面板 | **修复既有布局缺陷**：`DockPanel` 中引导 `StackPanel` 默认 `Dock=Left`，会抢占宽度并把 `TabControl` 挤成竖排 | `02-空状态`（引导居中）与 `03`对比 |
| 空状态 | 三态各配图形符号 + 图标化主操作按钮 | `02-空状态-无音频库.png`、`07-无结果.png` |
| 播放区 | 传输按钮分层（播放=主色）；波形/进度/音量统一深色 | `04-播放与波形.png` |
| 对话框 | 全部随主题深色化（原先按钮/复选框是浅色块） | `09/10/11/12` |
| 任务栏/状态栏 | Platform 降级提示常驻、任务摘要、扫描进度 | 全部截图底部 |

---

## 四、本轮修掉的既有缺陷（非 UI 2.0 引入）

| 缺陷 | 影响 | 证据 | 处置 |
|------|------|------|------|
| `TaskCenterDialog.xaml` 使用 `{StaticResource Inverse}` 但未定义该资源 | 点击「任务中心」抛 `StaticResourceExtension` 异常，对话框完全无法打开 —— 「任务中心」能力实际不可用 | 修复前截图：状态栏「命令执行失败：在 System.Windows.StaticResourceExtension 上提供值时引发了异常」；该文件在 UI 2.0 前即存在且未被本次改动触及 | 补 `<conv:InverseBoolConverter x:Key="Inverse" />`，修复后正常打开（`09-任务中心.png`），提交 `7bd7fb3` |

---

## 五、与 Soundly / Soundminer 对标的采纳情况

详见 `UI2-DESIGN-RESEARCH.md`（第三部分，含证据分级）。本轮**实际落地**的对标项：

| 对标项 | 采纳 | 落地位置 |
|--------|------|----------|
| 信息密度优先、专业深色（非消费级圆润） | 是 | 令牌层尺寸/间距/字号 |
| 主操作与低频操作分层（减少工具栏噪音） | 是 | 工具栏按钮分层 + 低频进菜单 |
| 排序状态可视反馈 | 是 | 列头高亮当前排序列 |
| 选中态一致性（列表/树/输入框同色） | 是 | 系统选择色覆盖 |
| 波形 + 区间预听常驻播放栏 | 是（既有能力，保持） | `04-播放与波形.png` |
| 弹出层（菜单/下拉/提示）同主题 | 是 | 菜单/右键菜单/下拉/ToolTip 深色化 |
| 未采纳：过度动效、沉浸式媒体墙、需要平台在线的推荐位 | 否 | 与「本地优先、Platform 可降级」冲突 |

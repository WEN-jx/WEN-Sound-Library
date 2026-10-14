# Stage 3b 施工单：WPF 桌面端（完整 UI）

你是 WEN Sound Library Stage 3b 施工代理。工作目录：E:/WorkBuddy Ai/2026-10-13-14-53-41。
Core 已完成并通过 187 个测试（Scan/Audio/Playback/Search/Tags/Rename/Platform/Backup 全部就绪）；
你负责把 Core 能力组装成真正的桌面软件（开发单 §八：专业、简洁、面向大量音频文件）。

## 必读（按顺序）

1. docs/ARCHITECTURE.md（§5 契约、§8 UI 结构、§10 约定）
2. src/WENSoundLibrary.Core/ 下各服务实现（标注 public 的类与方法就是你的调用面）：
   Scan/ILibraryScanner.cs、Scan/LibraryService.cs、Audio/ProbeDispatcher.cs、
   Playback/IPlaybackEngine.cs + NAudioPlaybackEngine.cs、Search/IAudioSearchService.cs、
   Tags/IMetadataService.cs、Rename/IRenameEngine.cs、Platform/IPlatformGateway.cs、
   Platform/OutboxWorker.cs、Platform/OrganizeTaskClient.cs、Backup/IBackupService.cs
3. src/WENSoundLibrary.App/ 现有骨架（App.xaml、App.xaml.cs、MainWindow.xaml(.cs) 占位文件）
4. docs/PLATFORM_INTEGRATION.md（若存在）

## 你负责的路径（只此一处）

- src/WENSoundLibrary.App/**（全部新建/修改）
- src/WENSoundLibrary.App/WENSoundLibrary.App.csproj（仅可添加 PackageReference）

不得修改 src/WENSoundLibrary.Core/**、src/vendor/**、tests/**、任何文档。

## 应用结构（MVVM，手写 ObservableObject，不引第三方 MVVM 框架）

```
App.xaml(.cs)            无 StartupUri；OnStartup 构建 DI 容器并显示 MainWindow；支持 --smoke
Infrastructure/AppHost.cs            服务装配：DB 路径、打开+迁移、全部服务实例、启动 OutboxWorker/Platform（尽力而为）
Infrastructure/ServiceProvider.cs    简单 DI 容器（或 Microsoft.Extensions.DependencyInjection，二选一，报告选择）
Infrastructure/RelayCommand.cs       ICommand 实现
Infrastructure/ObservableObject.cs   INotifyPropertyChanged 基类
ViewModels/MainViewModel.cs          总装：导航/搜索/列表/详情/试听/状态栏六个子 VM
ViewModels/LibraryNavViewModel.cs    音效库树 + 收藏 + 全部文件
ViewModels/SearchPanelViewModel.cs   搜索词 + 筛选（格式/时长/采样率/位深/库/收藏）+ 排序
ViewModels/FileListViewModel.cs      虚拟列表 + keyset 续页 + 选择
ViewModels/DetailViewModel.cs        技术信息 + 用户元数据编辑 + 历史
ViewModels/PlayerViewModel.cs        播放/暂停/停止/拖动/音量/波形/上下曲
ViewModels/StatusBarViewModel.cs     Platform 状态 + 扫描进度 + 任务中心摘要
ViewModels/Dialogs/*.cs              添加音效库 / 批量编辑 / 重命名 / 任务中心 对话框 VM
Views/MainWindow.xaml(.cs)           主窗口（见下）
Views/LibraryNavView.xaml  SearchPanelView.xaml  FileListView.xaml  DetailView.xaml
Views/PlayerView.xaml（含 WaveformControl）  Dialogs/*.xaml
Themes/Dark.xaml                      专业深色主题（ResourceDictionary）
Controls/WaveformControl.cs           自定义 FrameworkElement：渲染 WaveformData 峰值 + 播放进度覆盖
Converters/*.cs                       时长/大小/采样率文本转换器等
```

## 主窗口布局（开发单 §8）

```
DockPanel:
  [Left 240px]  LibraryNavView（音效库列表+文件夹树+收藏节点；添加/移除库按钮）
  [Top]         SearchPanelView（搜索框 + 筛选 chips + 排序下拉 + 结果计数）
  [Center]      FileListView（ListView 虚拟化；列：显示名/文件名、时长、格式、采样率、声道、位深、收藏★、状态徽标）
  [Right 320px] DetailView（技术字段 + 内嵌元数据 + 用户字段编辑：显示名/分类/描述/备注/标签 + 收藏 + 平台ID + 重命名历史）
  [Bottom 110px] PlayerView（传输按钮、进度条、时间、波形、音量、上/下一曲、文件名）
  [StatusBar]   Platform 连接状态 + Notice + 扫描进度 + 任务状态计数
```

## 功能细则

1. **启动**：DB 位于 `%LOCALAPPDATA%\WEN Sound Library\data\library.db`（目录自动建）；
   启动时执行迁移；加载音效库列表与设置（窗口大小/音量/上次选库）。
   `--smoke` 参数：只完成上述初始化并打印 `SMOKE OK` 后退出（退出码 0），用于无头验证。
   **Platform 不可用不得阻止启动**：StartAsync 失败只置状态。
2. **导航**：库节点（显示名 + 卷状态 + 文件数）；文件夹树（FolderRepository.GetChildrenAsync 按需懒加载）；
   "全部文件"与"收藏"虚拟节点；点击=设置搜索范围并刷新列表；添加库（Ookii.Dialogs.Wpf 文件夹选择；
   若无该包则用 System.Windows.Forms.FolderBrowserDialog 并加 UseWindowsForms）；移除库（二次确认，
   只标记移除不删文件）；"重新扫描"按钮触发 LibraryScanner.ScanAsync，进度进状态栏，可取消。
3. **搜索/筛选**：输入即搜（300ms 防抖）；组合筛选；排序；结果计数（CountAsync）；
   facets 展示格式/采样率/位深/标签计数（GetFacetsAsync）。列表 keyset 续页：滚动到底自动取下一页。
4. **列表**：`VirtualizingStackPanel` + Recycling；不一次性拉全表；行高紧凑（22-26px）；
   双击=试听；多选（Ctrl/Shift）；右键菜单（试听/收藏/编辑标签/重命名/复制路径）。
5. **详情**：显示 AudioFileDetails 全部字段；用户字段可编辑并即时保存（MetadataService）；
   标签编辑（输入回车添加、点 x 删除）；收藏切换；显示"平台资产 ID/内容 ID/本地 ID/物理路径"四种身份；
   "待确认"徽章（Platform 模块的 PendingVerification 集合）；重命名历史列表。
6. **试听**：PlayerViewModel 持有唯一 IPlaybackEngine；引擎事件全部经 Dispatcher 封送；
   播放/暂停/停止/上曲/下曲；进度 Slider 支持拖动（拖动期间暂停 PositionChanged 刷新）；
   音量 Slider；WaveformControl 显示波形+进度线（异步构建，失败显示时长文本即可）；
   播放错误文件 → 状态区提示，不崩。
7. **批量操作**：多选后"批量编辑"对话框（标签/分类/收藏/描述/备注 + 预览影响数量 + 确认）；
   "批量重命名"对话框（规则输入 + 令牌说明 + 预览表 + 冲突标红 + 确认后执行，显示成败汇总 + 可回退按钮）。
8. **任务中心**（经 Platform 提交 Cleaner）：对话框中列出本地任务投影，中文状态
   （待整理/已提交/已受理/执行中/部分成功/已完成/失败/等待用户/已取消/可恢复），"重试"用于 Recoverable；
   仅在有平台连接时可新建整理任务（无连接时明确提示原因，不静默）。
9. **键盘**：Space 播放/暂停；Enter 试听选中项；↑/↓ 移动；`/` 聚焦搜索；F 收藏；
   Ctrl+A 全选；Delete 从列表移除视图（不动文件）。
10. **备份/恢复**：菜单"文件→创建备份…/恢复备份…"（IBackupService + Ookii 保存/打开对话框）。

## 工程约束

- 界面文字：简体中文；深色专业主题；信息密度优先，禁花哨动画拖慢操作。
- 所有 Core 调用必须 await + CancellationToken 友好；UI 线程禁止同步阻塞 IO。
- XAML 绑定错误会在 Debug 输出报错——完成后用 `--smoke` + 启动一次真实窗口验证无明显绑定错误。
- 不得引第三方 MVVM 包；可选 Ookii.Dialogs.Wpf（文件夹/文件对话框）与 Microsoft.Extensions.DependencyInjection。
- 允许修改 App.xaml/App.xaml.cs/MainWindow.xaml(.cs)（骨架替换）。

## 验证（必须全部通过）

```
dotnet build WEN-Sound-Library.slnx -v q                                    # 0 error
dotnet run --project src/WENSoundLibrary.App -- --smoke                      # 输出 SMOKE OK，退出码 0
```

如环境无法弹出真实窗口，至少在报告中说明并保证构建与 smoke 通过。

## 重要工作方式（避免循环检测误杀）

- **每条消息最多发起 3 个 Write 调用，且内容互不相同**；写完一批继续下一批。
- 单个文件超过 400 行时拆成 partial 或多个文件（如 PlayerView 拆 View + WaveformControl）。
- 不要重复提交完全相同的 Write 调用；若失败换内容或换方式。

## 汇报（≤600 字）

文件清单与每个文件职责；DI 方案；smoke 输出；窗口启动验证情况（如做了）；与契约的偏差。



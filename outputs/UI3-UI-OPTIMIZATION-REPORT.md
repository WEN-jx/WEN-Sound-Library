# UI 3.0 优化报告（本轮改动清单）

- 日期：2026-10-19（初版）/ 2026-10-20（用户反馈修复）
- 代码提交：`fe25f0a`（UI 改动）、`51106ce`（菜单 + 自动扫描）、`611eb54`（重叠库扫描）、`76cb011`（菜单弹层容器样式）
- 基线提交：`f3e3ffb`
- 测试版版本：`1.0.5-dev`（桌面测试版目录，未封版、未重建 MSI、未改动既有数据库结构）
- 运行方式：所有截图与验证均来自真实运行程序（WPF 主窗口 + UI Automation 驱动 + 实时屏幕抓取）；
  `PrintWindow` 对独立弹层会抓到空白/重影，菜单与列表证据改用实时抓屏。
  测试数据根 `E:\Temp\ui2\...`（隔离副本）与用户测试库 `D:\桌面D\WEN Sound Library UI Test\Data`（非正式库）

## 一、本轮修掉的真实缺陷

| # | 现象 | 原因 | 处理 |
|---|------|------|------|
| 1 | 勾选「仅收藏」后列表完全不变，是一个**摆设筛选** | `SearchPanelViewModel.BuildCriteria()` 没有把 `OnlyFavorites` 放进返回值，组合查询层拿不到该条件 | 把 `OnlyFavorites` 纳入 criteria，并与导航范围叠加（在某分类内也能只看收藏） |
| 2 | 未选择任何素材时，底部播放器定位条是一条**满格蓝线**，像"正在播放到末尾" | `Maximum = Duration`，空态 `Duration = 0`，WPF Slider 在 `Minimum = Maximum = 0` 时把整条轨道画成"已走满" | `Maximum` 保底为 `1`，空态只显示一条暗色空轨；并给禁用态加 `Opacity 0.4` |
| 3 | 窗口收到 900px 时，工具栏把「菜单」「设置」**裁到溢出区**，用户点不到 | 工具栏按内容排布且不换行，窄宽度下溢出 | 窄于 1024px 时隐藏产品名字样（保留图标与当前范围）+ 搜索框 280→240，腾出空间让菜单/设置始终可见 |
| 4 | 工具栏右端始终有一个 **16px 宽、无功能的白色溢出按钮** | WPF `ToolBar` 默认模板的 `OverflowButton` 在本主题下仍然显示 | 加载后定位 `OverflowButton` 并折叠（本窗口最小宽度 900，紧凑模式下所有按钮都放得下） |
| 5 | 关闭「快捷键提示条」会连「列 ▾」一起消失，列开关无处可寻 | 提示条 `Border` 的 `Visibility` 绑定了整行 | 改为只隐藏提示文字，「列 ▾」常驻 |
| 6 | 状态栏「待发」标签与数字被放在同一列，重叠成「25发」 | 两个 `TextBlock` 共用 `Grid.Column=3` | 合并为一个横向 `StackPanel`，标签 + 数字顺序排布 |
| 7 | 详情面板收起后，唯一的展开按钮随面板一起消失，**收起即无法恢复** | 展开控件在面板内部 | 收起态保留 30px 窄条 +「◀ 详情」按钮；新增 `Ctrl+D` 与菜单项 |
| 8 | 单文件无法设置分类，只能走「批量编辑」 | 详情页只读展示 `CategoryName` | 「元数据」页新增分类下拉，选择即保存，并就地刷新列表行（不整表重查） |

## 二、新增能力

1. **设置窗口**（工具栏「⚙ 设置」或「菜单 → 设置…」），四个页签：
   - 外观：素材列表行高（紧凑/标准/宽松）、快捷键提示条开关、窄窗口自动收起详情开关、逐列显示开关
   - 播放与交互：`↑ / ↓` 是否自动试听（关闭后只移动选择，不播放）
   - 数据与信息：版本、音效库/素材/分类数量、数据目录/数据库/日志路径 + 一键打开目录
   - 快捷键：与代码实际按键一一对应的一览表
2. **界面偏好持久化**：`Infrastructure/UiSettings.cs`，复用工程既有 `app_settings` 键值表
   （键：`ui.density` / `ui.showHintBar` / `ui.auditionOnArrow` / `ui.autoCollapseDetail` / `ui.hiddenColumns`），
   **不新增表、不改任何既有表结构**。
3. **筛选区换行**：由单行 `StackPanel` 改为 `WrapPanel`，每组「标签 + 取值」作为整体换行，
   窗口 ≤1280 时「位深 / 时长 / 仅收藏」不再被裁掉；并新增「清除筛选」按钮与空结果引导里的「清空全部筛选条件」。
4. **列表可读性**：启用横向滚动；「显示名 / 文件名」列吸收多余宽度（最小 168px）；
   列显示开关（设置页与列表内「列 ▾」共用同一份偏好）；排序方向箭头 ▲/▼ 回填；星标非收藏态弱化。
5. **工具栏去重**：「重新扫描」「打开所在文件夹」「关于」移入「菜单」，
   避免与左侧导航面板、右键菜单重复；工具栏新增「⚙ 设置」。

## 三、明确未做（守住边界）

- 未封版、未重建 MSI、未替换既有安装版；
- 未改动数据库结构与正式库数据（正式库 SHA-256 仍为迁移后值）；
- 未移动任何用户音频素材；
- 未提交/未清理用户既有 WIP（`outputs/V1-UI-MANUAL-ACCEPTANCE.md` 与 `outputs/d*.png`）。

## 四、用户反馈修复（2026-10-20）

| # | 现象 | 原因 | 处理 |
|---|------|------|------|
| 9 | 工具栏「菜单 ▾」点开后**浅底浅字，几乎看不清** | 自定义 `MenuItem` 样式只在主视觉树生效；子菜单在独立 `Popup` 视觉树里回退到 Aero2 浅色弹层，却继承了 `Menu` 的浅色 `Foreground` | 新增完整深色 `MenuItem` 模板（弹层/快捷键/箭头/分隔线）；并在 `Menu`、`ContextMenu`、`MenuItem` 上显式设置 `ItemContainerStyle=DarkMenuItem`，强制每一级子菜单都用同一份深色模板，不再依赖隐式样式 |
| 10 | 点「＋ 音效库」添加后，左侧出现库名但**列表里没有音效** | 旧逻辑只把库根路径写入 `libraries`，不触发扫描；`last_scan_at_ms` 一直为 `NULL` | 添加成功后立即对新增库触发首次扫描；启动时再对「从未扫描且目录仍存在」的库补扫一次（用户不必重新添加） |
| 11 | 父子目录/重叠目录各建一个库时，扫描报 `UNIQUE constraint failed: audio_files.path`，库永远扫不完 | `audio_files.path` 与 `folders.path` 都是全局唯一；两个库覆盖同一路径会整批写入失败 | 添加时直接拒绝父子/重叠目录并提示使用已有库；扫描入库前跳过已被其他库收录的路径；`folders` 投影遇同名路径跳过。兼容旧版本已写入的重叠库 |

### 真实验证（1.0.5-dev）

- **菜单**：发布版实时抓屏 `02-Screenshots/22-菜单-深色可读.png`，深色弹层、白字、`Ctrl+E / Ctrl+R / Ctrl+D` 快捷键列清晰。
- **自动扫描**：隔离数据根添加 25 个 WAV 的目录后，数据库立即变为 1 库 / 25 文件；启动自愈场景 `heal2-test`（库已存在但从未扫描）启动后自动补扫为 25 文件。
- **用户真实测试库**：`H:\2\2-法术巫术仙术魔法元素游戏技能Articulated Sounds Magic Elements Volume 2` 启动后自动扫描完成，`audio_files` 由 0 增至 **1796**（1795 个 WAV + 1 个 `Thumbs.db`），两个库的 `last_scan_at_ms` 均已写入；左侧导航显示主库 **1796 项**。
- **重叠库**：`Others` 是主库的子目录，旧版本添加的该库不再报错，扫描正常收尾（新增 0，文件已归属主库）；新版本再添加同类目录会被拒绝。
- 自动化测试：Core **168** + Integration **41** = **209 全绿**（新增 2 个重叠库测试）。
- 发布件冒烟：`WENSoundLibrary.App.exe --smoke` → `SMOKE OK`，退出码 0。

## 五、1.0.6-dev：库整理、UCS 命名与播放定位（2026-10-21）

- 版本：`1.0.6-dev`（桌面测试版；未封版、未创建正式 Release、未重建 MSI）
- 新增核心：`Organize/UcsCatalog.cs`、`Organize/LibraryOrganizer.cs`
- 新增界面：`Views/Dialogs/OrganizeDialog.xaml`、`ViewModels/Dialogs/OrganizeDialogViewModel.cs`
- 入口：主界面「菜单 → 库整理与 UCS 命名…」，快捷键 `Ctrl+Shift+R`

### 1. 新增能力

| 能力 | 行为 |
|------|------|
| 相似 / 同名文件夹扫描 | 只读分析当前库的文件夹投影，按名称归一化与相似度聚类，列出建议分类和位置，**不移动、不合并文件夹** |
| UCS 风格命名预览 | 生成 `CAT_Category_Subcategory_Description_Variation` 形式的逐文件新名称，零副作用；未知分类回退 `MIS` / `SFX` |
| 分类写入 | 复用分类表；整批单事务写入，失败整体回滚 |
| 显示名 / 物理名 | 默认只写显示名；物理重命名必须显式勾选并二次确认；只改文件名，不移动目录 |
| 库命名 | 只更新 `libraries.name`，不改磁盘目录 |
| 播放定位 | 进度条点击或拖动定位；波形单击从点击位置播放；双击设 In、`Shift`+双击设 Out；保留区间预听与循环 |

> “UCS 风格”采用产品内置的**常用分类节选**（Air / Ambience / Animals / Magic / Water 等），
> 不宣称覆盖 UCS 官方完整分类表。文件名生成只负责可读、稳定的结构，不代表官方认证命名。

### 2. 真实数据验证（只读分析 + 隔离副本应用）

- 真实测试库主库：**21 个文件夹**、**10 组相似/同名文件夹（20 个目录）**、**1795 个可命名文件**、**1 个系统文件跳过**。
- 库名建议：`Articulated Sounds Magic Elements Volume 2`。
- 在隔离副本 `E:\Temp\ui3\ApplyTestData` 上执行一次“分类 + 显示名 + 库名”：
  - 写入 **1795** 个显示名与分类；
  - 使用 **12** 个分类；
  - `libraries.name` 更新为建议库名；
  - `audio_files.path` 与 `folders.path` 集合与原库**完全一致**，未移动、未重命名素材。
- 原始桌面测试库 `D:\桌面D\WEN Sound Library UI Test\Data\data\library.db` 未被本次应用写入；
  正式库未触碰。

### 3. 真实运行验证（播放定位）

| 场景 | 结果 |
|------|------|
| 点击进度条轨道 | 跳转到点击位置并开始播放 |
| 拖动进度条滑块 | 正常定位，释放后不被 10Hz 位置刷新覆盖 |
| 波形单击 | 从点击位置开始播放 |
| 波形双击 | 设置入点 |
| `Shift` + 波形双击 | 设置出点 |
| 区间预听 | 播完区间后暂停并回到入点 |

### 4. 自动化与构建

- Release 构建：**0 警告 / 0 错误**。
- `WENSoundLibrary.Core.Tests`：**185 通过 / 0 失败 / 0 跳过**。
- `WENSoundLibrary.Integration.Tests`：**45 通过 / 0 失败 / 0 跳过**。
- 合计：**230 全绿**。
- 新增测试覆盖：UCS 分类推断、文件名生成、子分类提取、相似文件夹聚类、显示名/分类应用、
  物理重命名边界、库名只改显示名。

### 5. 截图（真实运行程序）

| 文件 | 内容 |
|------|------|
| `02-Screenshots/23-库整理-UCS预览.png` | 库整理对话框：相似文件夹、分类、逐文件 UCS 预览 |
| `02-Screenshots/24-库整理-应用结果.png` | 应用后的结果状态（分类 1795、命名成功 1795、库名已更新） |
| `02-Screenshots/25-播放状态-播放中.png` | 1.0.6 发布件真实运行：选中素材播放中，底部状态显示“播放中” |

> 播放定位（进度条点击/拖动、波形单击、双击 In/Out、区间预听）的验证结果见上表；
> 截图只展示可稳定抓取的界面状态，不用静态图冒充交互结果。

### 6. 安全边界

- 未封版、未创建正式 Release、未覆盖或卸载既有安装版、未重建/安装 MSI；
- 未改动正式数据库与数据库结构；未移动任何用户音频素材；
- 分析为只读；显示名是默认落点；物理重命名需显式勾选 + 二次确认；
- 未提交、未清理用户既有 WIP（`outputs/V1-UI-MANUAL-ACCEPTANCE.md` 与 `outputs/d*.png`）。

## 六、1.0.7-dev：后台扫描修复 + Sound Cleaner 只读导入（2026-10-22）

- 版本：`1.0.7-dev`（桌面测试版；未封版、未创建正式 Release、未覆盖既有安装、未重建 MSI）
- 代码提交：`e66d9d4`（后台扫描 + Sound Cleaner 导入）、`870c269`（状态栏轮询后台化）
- 发布件：`E:\Temp\ui3\publish-1.0.7`
  - 文件版本 `1.0.7.0`，产品版本 `1.0.7-dev+870c2696e8b7bbc90ea3c2c19c682bd251e6f190`
  - `Data\Migrations` 完整（`0001` / `0002` / `0003`）
- 新增核心：`Import/SoundCleanerImporter.cs`、`App/Infrastructure/SoundCleanerLocator.cs`
- 新增界面入口：主界面「菜单 → 从 Sound Cleaner 导入…」，状态栏显示导入进度

### 1. 修掉的真实缺陷：添加音效库后界面无响应

| 现象 | 根因 | 处理 |
|------|------|------|
| 添加音效库（尤其大库 / 外接盘）后主界面长时间无响应 | `LibraryScanner` 在第一次真正异步 IO 之前会**同步枚举整棵目录树并逐文件构造 `FileInfo`**，这段同步工作直接跑在 UI 线程上 | `MainViewModel.RunScanAsync` 用 `Task.Run` 在后台线程启动扫描，后续 `await` 续体也不再回到 Dispatcher |
| 扫描收尾时界面短暂卡住 | 状态栏每 4 秒一次的 DB 轮询与后台扫描共用同一个 SQLite 连接，扫描收尾重建 `folders` 的长事务会把 UI 线程上的查询堵住 | `StatusBarViewModel.RefreshCountsAsync` 的 DB 查询移到 `Task.Run`，UI 线程只接收结果并更新属性 |
| 添加库确认流程卡顿 | 确认时做路径校验、卷探测与 DB 写入 | `AddLibraryDialogViewModel.Confirm` 的校验与写入后台化 |

### 2. 新增能力：从 Sound Cleaner 只读导入

| 能力 | 行为 |
|------|------|
| 只读预览 | 自动定位 `E:\WEN Sound Cleaner Data`，只读打开源库（`SqliteOpenMode.ReadOnly` + `PRAGMA query_only=ON`），列出各库文件数与“新增 / 已存在同路径”分布 |
| 增量导入 | 按库读取，只复制当前 WEN 库中不存在的 `path`；已存在的 `path` 一律跳过，**不覆盖用户显示名 / 分类 / 收藏** |
| 同批去重 | 同一批导入内按规范化路径去重 |
| DELETED 过滤 | 源库中已标记 DELETED 的记录不导入 |
| 状态 / 时长 / 哈希映射 | 有效 SHA-256 → `HashStatus.Computed`，其余 `Pending`；有时长的写音频参数，无元数据的写 `ProbeStatus.Ok` + 空参数；MISSING / UNREADABLE → `AudioFileState.Missing` + `ProbeStatus.Failed` |
| folders 重建 | 按导入文件的目录重建 `folders`，与既有库共用目录时会复用而不是重复插入 |
| 重叠库处理 | 源库根路径与已有 WEN 库重叠时，**并列保留两个库**，不合并、不删除旧库；该行为已写进导入确认文案 |

### 3. 真实数据验证（只读源库 + 隔离副本导入）

- 真实 Sound Cleaner 源库：`E:\WEN Sound Cleaner Data\Database\wensoundcleaner.db`（约 372 MB），
  5 个库、**537,815** 个非 DELETED 文件（`2` / `1` / `SFX` / `AMB` / `新下载`）。
- 只读预览：成功读取上述 5 库与文件数，未写入源库。
- 全量导入到隔离副本 `E:\Temp\ui3\ImportTestData\data\library.db`：
  - 导入 **537,815**、失败 **0**，耗时约 **163.5s**；
  - 结果 DB 约 **684 MB**、**9,900** 个 folders、`integrity_check=ok`；
  - `hash_status`：**378,130** Computed / **159,685** Pending。
- 重叠导入到 `E:\Temp\ui3\ImportOverlapTest\library.db`（基于桌面测试库副本）：
  - 创建 4 库、复用 1 库；导入 **535,530**、跳过 **2,285**、失败 **0**，耗时约 **156s**；
  - 结果 DB 约 **685 MB**、**7** 库、**537,826** 文件、**9,901** folders、`integrity_check=ok`。
- 源库安全性：集成测试对源库做导入前后 SHA-256 比对，结果不变；导入路径不写入正式库
  `E:\WEN Sound Library Data`，不移动任何音频素材。

### 4. 真实运行验证（截图来自真实运行程序）

| 场景 | 结果 | 截图 |
|------|------|------|
| 537k 文件大库主界面 | 正常显示 5 个库与列表，界面可响应 | `E:\Temp\ui3\ui107\ui107-main-537k.png` |
| 导入确认对话框 | 列出 5 库共 537,815 文件，含重叠库并列说明；点“否”可正常关闭 | `E:\Temp\ui3\ui107\ui107-import-confirm.png` |
| 启动自动扫描（大库） | 扫描在后台进行，状态栏持续显示进度；`WM_NULL` 探测 0–9 ms | `E:\Temp\ui3\ui107\ui107-startup-scan.png` |
| 完整跑完一次启动扫描 | 状态栏“扫描完成：新增 13763，错误 344”，全程 `WM_NULL` 探测通过 | 隔离副本 `E:\Temp\ui3\StartupScanTest` |
| 部署版真实运行 | `1.0.7` 部署到 `D:\桌面D\WEN Sound Library UI Test`，扫描完成且界面响应正常 | `E:\Temp\ui3\ui107\ui107-deployed-final.png` |

### 5. 自动化与构建

- Release 构建：**0 警告 / 0 错误**。
- `WENSoundLibrary.Core.Tests`：**185 通过 / 0 失败 / 0 跳过**。
- `WENSoundLibrary.Integration.Tests`：**46 通过 / 0 失败 / 0 跳过**。
- 合计：**231 全绿**。
- 新增集成测试 `SoundCleanerImporterIntegrationTests`：预览、导入、跳过重复、DELETED 过滤、
  源库 SHA-256 前后不变、状态 / 哈希映射、folders 重建。

### 6. 部署与安全边界

- 部署前备份桌面测试库到 `E:\Temp\ui3\backup-before-107\library.db`（3 库、2,296 文件、`H:\1.last_scan_at_ms=NULL`，`integrity_check=ok`）；
- 验证产生的“扫描后”状态另存为证据 `E:\Temp\ui3\test-db-after-107-scan\library.db`；
- 部署脚本保留 `Data`（含 `data` / `logs` / `Migrations`），部署前后测试库 MD5 一致；
- 验证完成后已把桌面测试库**恢复为部署前原状**（3 库、2,296 文件、`H:\1.last_scan_at_ms=NULL`，`integrity_check=ok`）；
- 未封版、未创建正式 Release、未覆盖或卸载既有安装版、未重建 / 安装 MSI；
- 未写入正式库 `E:\WEN Sound Library Data`，未写入或损坏 Sound Cleaner 数据库，未移动用户音频素材；
- 未提交、未清理用户既有 WIP（`outputs/V1-UI-MANUAL-ACCEPTANCE.md` 与 `outputs/d*.png`）。

## 七、素材右键菜单（2026-10-22）

> 参考 Soundminer / Soundly 等专业素材工具的常用操作，但坚持“不删除、不移动用户素材”：菜单里不提供删除文件、移动到别处等破坏性动作。

### 1. 菜单结构（11 个顶层项 + 复制子菜单 3 项）

| 分组 | 菜单项 | 行为 |
|------|--------|------|
| 试听 | 试听（播放） | 从右键主行开始试听 |
| | 停止播放 | 停止当前试听，保留选中行 |
| 收藏 | 加入收藏 / 取消收藏（动态标题） | 按当前行收藏状态切换；重新打开菜单即显示正确标题 |
| 系统 | 打开所在文件夹 | Explorer `/select` 定位到文件 |
| | 用默认程序打开 | 交给 Windows 默认关联程序 |
| | 打开方式… | 调起系统“打开方式” |
| | 文件属性… | 调起系统文件属性对话框 |
| 复制 | 复制完整路径 | 多选时每行一条，按行拼接 |
| | 复制文件名 | 多选时每行一条 |
| | 复制文件（可粘贴到资源管理器 / DAW） | 写入 FileDropList，可直接粘贴为文件 |
| 编辑 | 重命名… | 复用既有“批量重命名”对话框，不直接改文件 |
| | 编辑标签 / 分类… | 复用既有“批量编辑”对话框 |
| 信息 | 查看详细信息 | 打开右侧详情并定位当前行 |

### 2. 多选与右键选择规则

- 右键落在**未选中行**：先清空旧选择，只选这一行，避免误把旧选择一起复制 / 操作。
- 右键落在**已选中行**：保留多选，复制类命令作用于全部已选行。
- 打开文件夹 / 默认程序 / 打开方式 / 属性：以右键主行为准，避免一次弹出多个窗口。
- 菜单中不加入删除文件、移动文件等破坏性命令；重命名 / 标签修改都必须进入既有确认对话框。

### 3. 本轮修掉的三个真实缺陷

| # | 现象 | 原因 | 处理 |
|---|------|------|------|
| 1 | 右键菜单完全打不开，状态栏出现“UI 异常：Object reference not set…” | `ContextMenu.ItemContainerStyle` 被设置为 `TargetType=MenuItem` 的 `DarkMenuItem`，菜单里的 `Separator` 也被套用该样式，WPF 抛 `InvalidOperationException` | 从 `ContextMenu` 样式移除 `ItemContainerStyle`；顶层项走 App 资源里的隐式 `MenuItem` 样式，子菜单仍由 `DarkMenuItem.ItemContainerStyle` 保证深色 |
| 2 | 菜单文字最左侧 1~2 个汉字被一条浅色竖条盖住 | Aero2 默认 `ContextMenu` 模板左侧带 28px“图标栏”矩形，本项目的深色 `MenuItem` 模板不预留这 28px | 为 `ContextMenu` 增加自定义模板：只保留 `Border` + `ScrollViewer` + `ItemsPresenter`，去掉系统图标栏 |
| 3 | 试听、收藏、查看详情、重命名等命令“点了没反应”；复制路径却正常 | `CommandParameter="{Binding SelectedItem, RelativeSource={RelativeSource AncestorType=ListView}}"` 在 ContextMenu 的独立 Popup 视觉树里找不到 ListView，参数为 null；复制命令内部退回 `SelectedItems`，所以看起来正常 | 统一改为 `{Binding PlacementTarget.DataContext.SelectedItem, RelativeSource={RelativeSource AncestorType=ContextMenu}}` |

### 4. 真实运行证据

| 截图 | 内容 |
|------|------|
| `E:\Temp\ui3\ui107\ctx-menu-main.png` | 主菜单 11 项，文字完整，深色弹层 |
| `E:\Temp\ui3\ui107\ctx-menu-copy.png` | “复制”子菜单 3 项 |
| `E:\Temp\ui3\ui107\ctx-menu-favorite.png` | 收藏后标题变为“取消收藏” |
| `E:\Temp\ui3\ui107\ctx-menu-multiselect.png` | 两行选中时菜单仍可用，复制作用于 2 行 |

- 自动化脚本：`E:\Temp\ui3\ui107-context-menu.ps1`
- 最终结果：**ALL CHECKS PASSED**（详见《UI3 测试报告》同名章节）
- 测试数据：`E:\Temp\ui3\StartupScanTest`（隔离副本，3 库、17,059 文件）；未写入正式库，未移动素材。

### 5. 技术债记录：Cleaner 只读直连

- 入口：顶部工具栏「菜单 ▾」→ 第二项「从 Sound Cleaner 导入…」。
- 现状：`SoundCleanerImporter` 以 `SqliteOpenMode.ReadOnly` + `PRAGMA query_only=ON` 只读打开
  `E:\WEN Sound Cleaner Data\Database\wensoundcleaner.db`，只复制当前库不存在的 `path`，
  不写入源库、不覆盖用户已有记录。
- 规范冲突：Platform《Step5 Library Integration Spec》§6 明确要求 Library 不直接调用 Cleaner、
  也不读写其数据库；当前只读直连仍属于同一类直连，只是把风险降到“只读”。
- 处理：本轮不扩大范围，先保留兼容导入并在代码注释中标注技术债；下一阶段改为
  Library → Platform `CreateTask`（如 `ImportFromCleaner`）→ Cleaner 执行 / 登记资产 →
  Library 通过 Platform 任务事件与资产登记导入，`correlationId` 贯通；
  Platform 不可用时本地功能不受影响，导入入口应明确提示。
- 目标：Platform 链路验收后删除 `SoundCleanerImporter` 的直连代码，Library 只认 Platform。

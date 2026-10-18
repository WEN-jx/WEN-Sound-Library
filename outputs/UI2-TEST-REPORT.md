# WEN Sound Library · UI 2.0 质量测试报告

- 工程：`E:\WEN Sound Library Project`
- 基线提交：`0035944`（UI 2.0 改造前）
- 交付提交：`f65011e`
- 日期：2026-10-19
- 结论：**构建 0 警告 0 错误；自动化测试 207/207 通过；`--smoke` 通过（退出码 0）；12 张真实运行截图全部取自真实程序。**

---

## 一、构建（Release）

| 项 | 命令 | 结果 |
|----|------|------|
| 全解决方案 | `dotnet build WEN-Sound-Library.slnx -c Release` | 成功，**0 警告 / 0 错误** |
| 应用工程 | `dotnet build src\WENSoundLibrary.App\WENSoundLibrary.App.csproj -c Release` | 成功，0 警告 / 0 错误 |
| 自包含发布 | `dotnet publish`（win-x64，自包含 .NET 10 Desktop） | 成功，`publish-sc\` 174.8 MB |
| 安装包 | `bash installer/build_msi.sh 1.0.3` | 成功，`WEN-Sound-Library-1.0.3.msi` 59,720,206 字节（490 文件 / 16 组件） |

## 二、自动化测试

| 套件 | 命令 | 结果 |
|------|------|------|
| Core.Tests | `dotnet test tests\WENSoundLibrary.Core.Tests\... -c Release --no-build` | **168 通过 / 0 失败 / 0 跳过** |
| Integration.Tests | `dotnet test tests\WENSoundLibrary.Integration.Tests\... -c Release --no-build` | **39 通过 / 0 失败 / 0 跳过** |
| 合计 | | **207 / 207 通过** |

> 必要性：`Themes/Dark.xaml` 含隐式样式（覆盖 ComboBox / ComboBoxItem / MenuItem / ContextMenu / ScrollBar 等），
> 项目 MEMORY 明确要求「改 Dark.xaml 后必须跑 207 项测试」。本次改动后已执行，无回归。

## 三、冒烟测试

```
> WENSoundLibrary.App.exe --smoke --data-root=E:\Temp\ui2\smoke-data
SMOKE OK
exit=0
```

**交付件本体也已验证**（不是只验证构建树）——直接运行交付目录中的便携版：

```
> E:\WEN Sound Library Releases\2026-10-19-UI2\03-Release-Artifacts\
     WEN-Sound-Library-1.0.3-portable\WENSoundLibrary.App.exe --smoke --data-root=...
SMOKE OK
exit=0
```

## 四、真实运行截图（12 张）

**方法（可复现）**：`E:\Temp\ui2\` 下自建工具链
`ui2-flow.py`（启动真实程序 → UI Automation 驱动 → `PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT)` 离屏截图 →
用 GDI `GetDIBits` 取位图 → 合成同进程的 WPF 弹出层窗口 → 关闭程序）。
数据来自 `seed.py` 生成的**独立测试库**（25 个真实 WAV + 独立 SQLite 库）。

| # | 截图 | 证明内容 |
|---|------|----------|
| 01 | `01-主界面-有内容.png` | 五区布局、工具栏分层、应用标识、列表列头、状态栏；25 项真实数据 |
| 02 | `02-空状态-无音频库.png` | 无库空状态（♪ 图形 + 主色「＋ 添加音频库」按钮） |
| 03 | `03-列表选择与详情.png` | 选中行高亮 + 详情面板（技术字段 / 四身份 / 状态） |
| 04 | `04-播放与波形.png` | **真实播放**（进度 00:02）+ 波形绘制 + 走针 + 传输按钮 + 区间预听控件 |
| 05 | `05-搜索过滤.png` | FTS 搜索 `impact` → 「结果 4 项」，搜索框与清除按钮深色化 |
| 06 | `06-筛选命中.png` | 勾选 `96000` → 「结果 1 项」；复选框为自绘 Accent 勾选态 |
| 07 | `07-无结果.png` | 无结果空状态（∅ 图形 + 引导文案） |
| 08 | `08-右键菜单.png` | 行右键菜单 5 项 + 分隔符，全深色（弹出层是独立 HWND，已合成） |
| 09 | `09-任务中心.png` | 任务中心对话框（本轮修复后才可打开）+ Platform 降级提示 |
| 10 | `10-添加音效库.png` | 添加音效库对话框（深色） |
| 11 | `11-批量编辑.png` | 批量编辑对话框（影响 1 个文件 + 各字段勾选项） |
| 12 | `12-批量重命名.png` | 批量重命名对话框（规则 / 令牌 / 预览表 / 回退） |

**非干扰保证**：驱动使用 UI Automation 模式（Select / Invoke / SetValue / Toggle）与**内部聚焦法**注入按键
（`AttachThreadInput` + `SetFocus` 后再 `SendMessage`），**不改变前台窗口、不注入全局键盘/鼠标、不抢焦点**。
截图使用 `PrintWindow` 离屏渲染，不要求窗口可见于最前。

**未被伪造**：截图未做任何后期绘制或设计稿替换；上表「证明内容」均可从图中直接读出（例如 04 的 `00:02` 进度与波形）。

## 五、测试隔离与清理

| 项 | 位置 | 说明 |
|----|------|------|
| 隔离数据根 | `E:\Temp\ui2\data`、`E:\Temp\ui2\empty-data`、`E:\Temp\ui2\smoke-data` | 全部通过 `--data-root` 指向，**未触碰正式库** `E:\WEN Sound Library Data` |
| 合成素材 | `E:\Temp\ui2\library`（25 个 WAV） | 由脚本生成，非用户素材 |
| 截图产物 | `E:\Temp\ui2\*.png` | 中间产物，交付副本已复制到 Releases 目录 |

## 六、未执行项（如实声明）

| 项 | 原因 |
|----|------|
| MSI 安装 / 升级验证 | 约束要求「不得卸载现有安装版本」；安装会覆盖既有安装（同一 INSTALLFOLDER），故仅构建并交付包体，未在本机执行安装 |
| 23 项设计系统 / 14 项能力的施工单原文对齐 | 原文不在本机（详见 `UI2-DESIGN-SYSTEM.md` 声明），清单为 agent 归纳 |

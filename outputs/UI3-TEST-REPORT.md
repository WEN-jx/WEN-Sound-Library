# UI 3.0 测试报告

- 日期：2026-10-19
- 被测提交：`fe25f0a`（基线 `f3e3ffb`）
- 构建：`dotnet build WEN-Sound-Library.slnx -c Release` → **0 error**；除 `NU1900`（离线环境下 NuGet 漏洞源不可达）外无告警，
  无任何代码告警（`CS*`）。

## 一、自动化测试

| 套件 | 结果 |
|------|------|
| `WENSoundLibrary.Core.Tests` | 通过 168 / 失败 0 / 跳过 0 |
| `WENSoundLibrary.Integration.Tests` | 通过 39 / 失败 0 / 跳过 0 |
| 合计 | **207 全绿** |

命令：
```powershell
dotnet test tests\WENSoundLibrary.Core.Tests\WENSoundLibrary.Core.Tests.csproj -c Release --no-build
dotnet test tests\WENSoundLibrary.Integration.Tests\WENSoundLibrary.Integration.Tests.csproj -c Release --no-build
```

## 二、源码树冒烟

```powershell
WENSoundLibrary.App.exe --smoke --data-root=E:\Temp\ui2\smoke-ui3     # SMOKE OK
```

## 三、真实运行验证（截图见 `02-Screenshots`）

| 场景 | 结果 | 截图 |
|------|------|------|
| 默认 1320 宽主界面（选中行 + 详情） | 正常 | `01-主界面-1320.png` |
| 「列 ▾」列显示开关 | 8 列 + 「显示全部列」，勾选态正确 | `02-列显示开关.png` |
| 设置 · 外观 | 行高下拉 + 3 个开关 + 8 个列开关 | `03-设置-外观.png` |
| 设置 · 播放与交互 | 自动试听开关 | `04-设置-播放与交互.png` |
| 设置 · 数据与信息 | 版本 **1.0.4**、1 个音效库、25 素材、8 分类、目录/库/日志路径 | `05-设置-数据与信息.png` |
| 设置 · 快捷键 | 13 条与代码一致 | `06-设置-快捷键.png` |
| 900 宽自动收起详情 | 右侧 30px 窄条「◀ 详情」，工具栏菜单/设置可见 | `07-900-自动收起详情.png` |
| 900 宽手动展开详情 | 详情 320px，列表横向滚动 | `08-900-展开详情.png` |
| 1420 宽 | 名称列吸收多余宽度，工具栏无溢出空按钮 | `09-宽窗-1420.png` |
| 「仅收藏」筛选 | 结果 25 → **5**，且全部带收藏星标 | `10-筛选-仅收藏.png` |
| 「清除筛选」 | 勾选清空、结果恢复 25 | `11-筛选-已清除.png` |
| 无音效库空状态 | 引导「＋ 添加音效库」，定位条为暗色空轨（无蓝条） | `12-空状态-无音效库.png` |
| 关闭自动试听前（选中第 2 行） | 详情 = 第 2 行 | `13-方向键前.png` |
| 设置里关闭「↑/↓ 自动试听」 | 开关 Off，写入 `app_settings` | `14-设置-关闭自动试听.png` |
| 按 `↓` 之后 | 选择移到第 3 行（`amb_ocean_waves_04.wav`），播放器仍「未选择文件 / 已停止」 | `15-方向键后-不自动播放.png` |
| 添加音效库对话框 | 536×227 正常 | `16-添加音效库.png` |
| 任务中心 | 784×495 正常 | `17-任务中心.png` |
| 批量编辑（经「菜单」进入） | 495×413 正常，影响 1 个文件 | `18-批量编辑.png` |
| 批量重命名（经「菜单」进入） | 784×578 正常 | `19-批量重命名.png` |
| 详情「元数据」页分类下拉 | 显示当前分类 `Ambience`，可选可改 | `21-详情-元数据分类.png` |

> 说明：`03/04/06` 与 `05` 出自设置窗口（`05` 由交付的 1.0.4 测试版本体运行抓取，故版本显示 1.0.4）。

## 四、交付件本体验证（桌面测试版）

- 发布：`dotnet publish src\WENSoundLibrary.App\WENSoundLibrary.App.csproj -c Release -r win-x64 --self-contained true -p:Version=1.0.4 -p:InformationalVersion=1.0.4-dev`，490 文件 / 174.8 MB，自包含（无需预装 .NET）。
- 文件版本：`1.0.4.0`；产品版本：`1.0.4-dev+fe25f0a…`。
- `--smoke`：`SMOKE OK`。
- 快捷方式（Known Folder API 取真实桌面）启动验证：
  - 桌面 = `D:\桌面D`；快捷方式 = `WEN Sound Library UI 测试版.lnk`
  - 启动进程镜像 = `<桌面>\WEN Sound Library UI Test\WENSoundLibrary.App.exe`（MATCH = True）
  - 独立数据根 `<桌面>\WEN Sound Library UI Test\Data\data\library.db` 自动创建成功
  - 启动方式为最小化不抢焦点（`SW_SHOWMINNOACTIVE`），验证后立即关闭

## 五、已知问题（非本轮引入，未处理）

| 现象 | 说明 |
|------|------|
| 状态栏 `Platform：不可用（本地功能不受影响）`，启动时约 40s 连接超时并写 WRN 日志 | 离线环境下的 Platform 网关降级，本地功能不受影响；非本轮缺陷 |
| 标题栏为红色 | 用户系统 DWM `AccentColor` 设置，非程序缺陷 |
| 内容区最右端的窄条（详情面板收起态）为深色 | 属设计（可点击展开），非缺陷 |

## 六、未验证/未覆盖

- MSI 安装路径未改动，未做安装验证（本轮不封版）。
- 快捷键 `Ctrl+A/Ctrl+E/Ctrl+R/Ctrl+T/Ctrl+D` 的按键注入无法通过消息通道稳定模拟（WPF 读真实键盘修饰键），
  其中 `Ctrl+D` 通过「菜单 → 显示/隐藏详情面板」与按钮等价路径验证；其余快捷键对应命令已在 2.0 轮验证过。

# Stage V7 · 「计算信息」按钮 + 行首勾选框

> 版本：1.7.0 ｜ 日期：2026-11-05 ｜ 状态：已完成

## 1. 为什么做这一版

V6 把六项技术元数据（时长 / 采样率 / 声道 / 位深 / 码率 / 编码）的采集补齐后，用户提出两个操作性需求：

1. **「加一个计算按钮，用于计算它的一些信息，就是位深、码率等等的这些信息。」**
   扫描是导入时一次性采集，但用户希望对**已经选中的文件**主动重算（换机器、补缺口、怀疑读数时），
   而不是整库重扫。
2. **「再加一个选择标志，就前面有个框可以点选的标志，用来点选。」**
   列表原来只有 Ctrl/Shift 多选，没有一个明确的“勾选”动作来承载批量操作的目标集合。

## 2. 这一版做了什么

### 2.1 Core：`ProbeComputeService`（`src/WENSoundLibrary.Core/Audio/ProbeComputeService.cs`）

| 入口 | 语义 |
|---|---|
| `ComputeByIdsAsync(ids, …)` | 用户勾选/选中项的**显式重算**（逐 id 取记录 → 探测 → 回写） |
| `ComputeByLibraryAsync(libraryId, onlyMissing, …)` | 整库补探；`onlyMissing=true` 只补 `probe_status<>0` 或 `duration_ms IS NULL` 的缺口行（复用 `AudioFileSignature.NeedsProbe` 自愈语义） |

铁律（与扫描器一致）：

- **只读文件头，绝不修改音频文件本身**；回写走既有 `AudioFileRepository.UpdateProbeAsync`（六字段 + probe_status/probe_error）。
- 磁盘上已不存在的文件：**跳过、不写库、不清旧值**，原因进错误清单（禁止静默忽略）。
- 探测失败：写 `probe_status=Failed + probe_error`，继续下一个，不中断整批。
- 取消：入口与逐文件双重检查 `CancellationToken`，已完成的写库保留（与扫描“取消也落盘部分结果”同语义）。
- 进度：`ProbeComputeProgress(Done, Total, CurrentPath)`，小批量逐个报、大批量每 ~0.5% 报一次；回调异常吞掉不影响重算。

### 2.2 App：工具栏「⨍ 计算信息」

`MainViewModel.ComputeInfoAsync` 的作用范围决策：

1. 有勾选/选中 → 只算选中项（`ComputeByIdsAsync`）；
2. 未选中且左侧选中了某个音效库 → 补算该库缺失项（`onlyMissing`）；
3. 两者都没有 → 状态栏提示“请先勾选 / 选择文件，或在左侧选择一个音效库”。

进度与取消**复用扫描状态栏通道**（`Status.StartCompute/UpdateCompute/EndCompute/CancelCompute` + 既有 `CancelScanCommand`），
不新增并发任务类型；完成后 `FileListViewModel.ApplyProbeResults` **就地刷新已加载行的六列文本**，
保留勾选与滚动位置（不整表重查）。右键菜单同步提供「计算技术信息」。

### 2.3 App：行首勾选框（`FileListView`）

- 新增行首勾选列（表头复选框 = 全选 / 全不选**当前已加载行**，三态：全选 / 全不选 / 部分选中 indeterminate）。
- 勾选与 `ListView` 选择**双向同步**：点行首框 = 加法语义选中该行（不动其他已选行）；
  行点击 / Ctrl / Shift 选择变化时，勾选框与表头三态自动回填（`FileListViewModel.SyncSelection`）。
- 因此**所有既有批量操作（AI 识别所选、批量编辑、重命名、计算信息）自动获得勾选语义**，无需改动各对话框。
- 续页新行默认未勾选：原为“全选”时表头降级为部分选中，三态保持准确。
- 「列 ▾」开关补上 V6 遗漏的位深 / 码率 / 编码三列。

## 3. 测试

| 套件 | 结果 |
|---|---|
| Core.Tests | **261 通过**（V6 253 + V7 新增 8） |
| Integration.Tests | 51 通过 / 2 跳过（Platform 真机闭环，维持原状） |
| Release 构建 | 0 警告 / 0 错误 |

新增 `ProbeComputeServiceTests`（合成 WAV 落真实临时文件）：按 id 重算六字段写回、
坏文件写 Failed + 原因、磁盘缺失跳过不写库、`onlyMissing` 只补缺口行、强制全库重算、
进度报到 100%、预取消零写入、空 id 空报告。

## 4. 偏差与后续

- 「计算信息」只更新**已加载行**的显示；跨页结果以下次查询为准（不为此触发整表重载，避免丢失勾选）。
- 写回 `UPDATE` 命中 0 行（探测期间记录被删/被并库替换）现在**计为失败并给出原因**，
  不再因为“文件头读成功”就报成功——否则用户会看到“算过了、重开还是空”。
- 表头全选作用于“当前已加载行”（虚拟列表 + keyset 续页的天然边界），tooltip 已注明；
  如需“全库（含未加载）重算”，用工具栏「⨍ 计算信息」在未选中时走整库补探，或后续可加“全选整个查询结果”。

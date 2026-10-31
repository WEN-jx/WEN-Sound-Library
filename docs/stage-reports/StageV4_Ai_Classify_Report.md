# V4 — AI 识别与一键 UCS 分类/重命名（Stage Report）

日期：2026-10-30

## 目标

扫描到大量音效后，用 AI 一键识别每个文件的声音类型（风声/草声/水声/脚步/whoosh/鼓…），
完成第一遍初筛分类，并按 UCS 统一命名格式一键重命名。

## 选型（调研结论）

| 候选 | 结论 |
|------|------|
| **YAMNet ONNX（选用）** | Apache 2.0，~15MB，521 类 AudioSet 标签，mel 前端烘焙在模型图内（输入即 16kHz 波形），`Microsoft.ML.OnnxRuntime` 纯 CPU 离线推理，无 Python |
| CLAP（LAION）零样本 | 可自定义任意文本标签（如"山谷的风声"），但 ~160MB 起、需在 C# 补 mel 前端 + tokenizer → 留作下一阶段（`IAudioClassifier` 已抽象） |
| PANNs CNN14 | 精度略高但 80MB 且需自实现 mel 前端，性价比低 |

模型来源：HuggingFace `audiomagic/yamnet-onnx`（tf2onnx 直转、权重未改），随安装包分发（`Ai/Models/`），许可与出处见 `Ai/Models/NOTICE.md`。

## 实现

- **Core 新增 `.Ai` 模块**
  - `YamnetClassifier`：NAudio 解码（任意 Core 支持格式 → 16kHz 单声道，下混 + WDL 重采样，封顶 120s）→ ONNX CPU 推理 → **峰值保持聚合**（每类取前 20% 帧均值，抗瞬态漏检）→ 剔除 Silence 后阈值内 Top-K。
  - `AudioSetUcsMapper`：**521 类全覆盖**显式映射表（含中文标签 + UCS CatId，524 条目），未收录回退 `UcsCatalog.InferFromText`，最终 MIS。
  - `AiOrganizeService`：识别 → 生成 `LibraryAnalysis`（复用 `NamingFileRow`，新增 AI 字段）→ `ApplyAsync` 复用 `LibraryOrganizer.ApplyAsync`（写分类 + `RenameEngine` 预览/冲突/历史/回退）；AI 标签以 `MetaSource.Ai` **只增不删**直写 `tags`/`file_tags`（`SetTagsCoreAsync` 是整体替换语义，会覆盖用户标签，故不走 `AudioFileFieldEdit.Tags`）。
  - 命名：`UcsNaming.BuildFileName` → `CAT_Category_Description_Variation`；描述默认取 AI 英文标签首段（"Whoosh, swoosh, swish" → Whoosh），可切换为沿用原文件名描述。
- **App**：菜单「AI 识别与一键分类…」→ `AiClassifyDialog`（引擎状态/置信度阈值/全选 → DataGrid 预览：识别结果/置信度/UCS 分类/新旧文件名/状态 → 应用选中项）。物理重命名保持默认关、确认弹窗、可回退。
- **降级**：模型缺失或识别失败时回退"按路径/文件名推断分类"，流程不中断。

## 测试（Core.Tests，含真模型推理）

- `AudioSetUcsMapperTests`（22）：高频类别映射锚点（Wind→AIR、Rustling leaves→NAT、Water/Splash→WAT、Footsteps→FOL、Whoosh→SFX、Drum→MUS、Gunshot→WPN…）、未知/空标签回退、中文标签。
- `YamnetClassifierTests`（2）：**真模型 + 真 ONNX Runtime** 推理冒烟（440Hz 正弦波 / 白噪声 WAV → 合法预测、置信度降序、0..1 区间）。
- 修了一个真 bug：标签表加载把 CSV 表头计入导致数组 522（应为 521），形状校验失败。
- `YamnetClassifierTests` 追加 3 条回归：44.1kHz 单声道/立体声 5 秒（防重采样容量溢出）、纯静音兜底。`AudioSetUcsMapperTests` 追加全量覆盖校验（521 类必须显式映射且有中文名）。
- 全量：**Core.Tests 215 通过 / 0 失败；Integration.Tests 51 通过 / 2 跳过**（Debug + Release 构建均 0 警告 0 错误）。

## 边界与后续

- 识别的是 AudioSet 固定 521 类；"山谷的风声"这类自由描述需 CLAP 零样本（下一阶段，接口已就位）。
- 长音频（>120s）只取前 120s 参与识别（音效场景足够）。
- AI 标签写入发生在 `ApplyAsync` 之后；`OrganizeApplyOptions` 未改动，库整理流程不受影响。

## 真实音频复测（2026-10-31，收尾验证）

用 ESC-50 真实环境音（CC BY-NC，12 类 × 2 段 = 24 段，44.1kHz/5s）跑真实解码 + 推理链，暴露出三个问题并已修复：

1. **重采样容量溢出（致命）**：`monoLength * 16000` 在 5 秒 44.1kHz 下 ≈ 3.5e9，溢出 int 变负数 → `new List<float>(负数)` 抛 `ArgumentOutOfRangeException`。**23/24 段真实音频直接失败**（原有测试全用 16kHz，走不到重采样分支，因此没暴露）。改用 long 计算并夹取上限。
2. **瞬态音效被判成 Silence**：原聚合为全帧均值，敲门/水滴/玻璃碎只有一两帧有能量，被静音帧稀释。改为峰值保持（每类取前 20% 帧均值）。
3. **Silence 压掉真实事件**：峰值聚合下 Silence 在静音帧恒为 1.0。改为把 Silence 排除出候选，仅在无事件超阈值时兜底。
4. **映射缺口 89 个**：`Walk, footsteps`/`Run`/`Shuffle`/`Hands`/`Burst, pop` 及全部乐器、音乐风格此前落到英文兜底 + MIS。已全部补齐（521/521）。

复测结果：**Top-1 命中 16/24（67%），Top-3 命中 22/24（92%）**，单段推理 11–67ms（含解码）。典型：玻璃碎→Glass/Breaking/Shatter、敲门→Knock/Door、水滴→Drip/Plop、雨→Rain/Water、海浪→Ocean/Waves、键盘→Typing、鸟→Bird/Animal。剩余误差集中在"风噪/火焰"这类宽带噪声（被判成 Thunderstorm/Vehicle），属 YAMNet 在 AudioSet 上的固有混淆；预览确认环节可人工纠正。

> 复测脚本为临时工程（不在仓库内），数据仅本地验证用，未随仓库分发。

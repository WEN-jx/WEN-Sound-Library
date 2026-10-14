# Stage 2 施工单：多音效库扫描、音频探测、内容哈希

你是 WEN Sound Library Stage 2 施工代理。工作目录：E:/WorkBuddy Ai/2026-10-13-14-53-41。
Stage 1（Core 数据层）已完成并通过验证：53 个测试全绿，全解决方案 0 warning。

## 必读（按顺序）

1. docs/ARCHITECTURE.md（尤其 §4、§5.1、§9 性能条款、§10 约定）
2. docs/DATA_MODEL.md（schema 权威）
3. docs/stage-reports/Stage0_Audit_Report.md（风险与决策）
4. src/WENSoundLibrary.Core/Scan/ILibraryScanner.cs（你要实现的冻结接口）
5. src/WENSoundLibrary.Core/Models/AudioFile.cs、Library.cs、AudioProjections.cs
6. src/WENSoundLibrary.Core/Data/Repositories/ 下现成仓储（Signature 流式查询、批量写入、状态更新、FTS 刷新都在 AudioFileRepository；会话在 HistoryRepository）
7. tests/WENSoundLibrary.Integration.Tests/Utilities/TestWavWriter.cs（合成 WAV 生成器，只读复用，勿改）

## 你负责创建/修改的路径（不得触碰其他路径；特别声明：src/vendor/、App、其他 Core 目录只读）

- src/WENSoundLibrary.Core/Audio/**（新建）
- src/WENSoundLibrary.Core/Scan/**（新建）
- src/WENSoundLibrary.Core/Data/Repositories/AudioFileRepository.Write.cs、AudioFileRepository.cs（仅在缺方法时扩展，并在报告中说明）
- tests/WENSoundLibrary.Core.Tests/Audio/**（新建）
- tests/WENSoundLibrary.Integration.Tests/Scan/**（新建）

## 功能要求（对应开发单 §3.1/§3.2/§9/§10）

1. **AudioProbe**（纯解析，不解码）：
   - WAV：RIFF/RF64 解析；fmt / bext / LIST-INFO / id3 块；时长优先 data 块帧数，无 data 用 byteRate 估算；位深/采样率/声道/比特率；异常格式返回 `ProbeResult.Fail` 带原因（禁止静默忽略）。
   - MP3：ID3v2 跳过；帧头解析（MPEG1/2/2.5 Layer II/III 位速率表、采样率表、帧长）；Xing/VBRI 头存在时以其帧数计时长，否则数帧；VBR 报告平均比特率。
   - 其他扩展名：Format=Other，回退 Probe 失败（记录原因，不崩扫描）。
   - 探测入口按扩展名分派（.wav/.mp3 大小写不敏感）。
2. **ContentHasher**：流式 SHA-256（64KB 缓冲），支持 CancellationToken；提供 64 位小写 hex。
3. **LibraryScanner**（实现 ILibraryScanner）：
   - 多根目录：Library.RootPath 下递归枚举；扫描期间新增文件同批发现（不要求单目录）。
   - 增量：流式读 `(path,file_size,modified_time_ms)` 签名流，与新文件系统比对——新→探测入库，变→重探测更新，未见→缺失判定。
   - 缺失判定铁律（开发单 §3.1/§10）：先判卷在线（默认实现用 `new DriveInfo(root).IsReady` 或 root 可达性；**必须允许注入卷探测委托以便测试**）。卷离线→`state=OfflineVolume`；卷在线且文件确实不在→`state=Missing`。绝不清空数据、绝不自动标记删除。
   - 进度：IProgress&lt;ScanProgress&gt;（含 CurrentPath、分数）；取消：CancellationToken 优雅停止并落盘部分结果；恢复：`scan_sessions.cursor_path` 续扫（ResumeAsync 按 sessionId）。
   - 写库：500 行/批，每批一个事务；失败批次整体回滚重试一次后记录 error 并继续；探测失败写 probe_status=Failed + probe_error；FTS 在插入/更新后刷新（用仓储现成方法）。
   - 报告：ScanReport.FileErrors 逐条列 路径+原因（开发单 §3.1 错误报告）。
   - 扫描结束后维护 folders 投影（FolderRepository.ReplaceFoldersAsync/UpdateCountsAsync）。
4. **LibraryService**（Core/Scan/）：
   - AddLibraryAsync（路径合法校验、卷 ID 解析、根路径去重、可空 Name 默认目录名、写 libraries）；
   - RemoveLibraryAsync（is_removed=1，不删任何文件与记录，重新连接可恢复）；
   - ListLibrariesAsync / GetVolumeStatusAsync(libraryId)（Online/Offline + 缺失计数，只读语义）。
5. 性能：10 万文件量级扫描吞吐目标 ≥1000 文件/秒（SSD，含探测）；内存平稳（签名流式，不全量物化）。

## 测试要求

- Core.Tests/Audio：WAV 头解析（16/24/32 位、单/多声道、LIST-INFO、bext、缺 data 块、截断文件→Fail）；MP3 合成帧头 fixture（CBR/VBR  Xing、ID3 跳过、坏头→Fail）；ContentHasher 已知向量（"abc" 的 sha256 前几位）。
- Integration.Tests/Scan（真实临时目录 + TestWavWriter）：首扫入库；再扫零变更；改内容（重写文件换长度）→ updated；删文件→ Missing；卷离线委托返回 false → OfflineVolume 且记录不被清理；取消扫描后 ResumeAsync 完成剩余；扫描错误（0 字节/非音频文件）进入报告不崩。
- 所有合成数据加 `[Trait("Data","Synthetic")]`。

## 验证

```
dotnet build WEN-Sound-Library.slnx -v q     # 0 error（App/其他项目保持通过）
dotnet test tests/WENSoundLibrary.Core.Tests -v q
dotnet test tests/WENSoundLibrary.Integration.Tests -v q
```

## 汇报（≤500 字）

文件清单；LibraryScanner/LibraryService/Probe 公开 API 签名；测试数（通过/总数）；遇到的偏差与处理。


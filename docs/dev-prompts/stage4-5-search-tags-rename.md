# Stage 4+5 施工单：搜索筛选、标签分类收藏、安全重命名

你是 WEN Sound Library Stage 4+5 施工代理。工作目录：E:/WorkBuddy Ai/2026-10-13-14-53-41。
Stage 1（数据层）已完成：53 测试全绿，全解决方案 0 warning。

## 必读

1. docs/ARCHITECTURE.md（§5 三个契约、§5.1、§6 数据所有权、§9 性能）
2. docs/DATA_MODEL.md（§4 查询策略：keyset/FTS/收藏反规范化）
3. src/WENSoundLibrary.Core/Search/IAudioSearchService.cs
4. src/WENSoundLibrary.Core/Tags/IMetadataService.cs
5. src/WENSoundLibrary.Core/Rename/IRenameEngine.cs
6. src/WENSoundLibrary.Core/Models/（AudioProjections.cs 的 AudioListItemQuery/AudioFileFieldEdit 等）
7. src/WENSoundLibrary.Core/Data/Repositories/MetadataRepository*.cs、AudioFileRepository.Query.cs（现成能力，缺什么在这两个文件里扩展）
8. tests/WENSoundLibrary.Integration.Tests/Utilities/TestWavWriter.cs（只读复用）

## 你负责创建/修改的路径

- src/WENSoundLibrary.Core/Search/**（新建）
- src/WENSoundLibrary.Core/Tags/**（新建）
- src/WENSoundLibrary.Core/Rename/**（新建）
- src/WENSoundLibrary.Core/Data/Repositories/AudioFileRepository.Query.cs、MetadataRepository*.cs（仅在缺方法时扩展并报告）
- src/WENSoundLibrary.Core/Data/FtsIndex.cs（仅在缺 FTS 手段时扩展并报告）
- tests/WENSoundLibrary.Core.Tests/{Search,Tags,Rename}/**（新建）
- tests/WENSoundLibrary.Integration.Tests/{Search,Tags,Rename}/**（新建）

不得触碰其他路径。src/vendor/、App、其他 Core 目录只读。

## 功能要求

### A. AudioSearchService（开发单 §3.4）

- Text → `files_fts MATCH`（支持前缀 `abc*`、多词 AND、引号短语；解析失败降级为文件名 LIKE 并在日志说明）。
- 过滤：库范围（多选）、文件夹前缀（path LIKE 'prefix%'，注意转义）、标签（AND 语义，全部命中）、分类、收藏、格式（extension IN，大小写归一）、时长区间、采样率集合、位深集合、状态集合。
- 排序与 keyset 游标：Name/DurationMs/FileSize/ModifiedTimeMs/CreatedAtMs × 升降序；游标编码排序键+id（Base64 或紧凑文本，需可解析、不可伪造崩溃——解析失败抛 ArgumentException）。
- ApproxTotal：可先用 COUNT 近似（大库允许 ~10% 误差，注释说明）或上下界实现。
- GetFacetsAsync：在 scope 内统计格式/采样率/位深/标签计数（限内部分组 SQL，不许全表物化）。
- 扫描期间 UI 不卡：查询都在后台执行（调用方负责）；引擎不得有静态可变状态。

### B. MetadataService（开发单 §3.5/§五 字段所有权）

- 所有用户字段写入带 `MetaSource`（默认 User；AI 建议必须显式 Ai 且不得冒充用户确认）。
- 单文件编辑：显示名/描述/备注/收藏/分类/标签集合替换（标签按 normalized_name 匹配，忽略大小写；空集合=清空）。
- BatchEditAsync：逐文件独立事务（单文件失败不影响其他文件，继续执行并收集失败），最后写 operation_log；用户数据优先级一切高于自动结果（本服务是权威写入方）。
- 收藏同时维护 audio_files.favorite 反规范化（同事务）。
- 分类 CRUD：创建/重名拒绝/重命名/删除（删除即解除文件关联，不删文件）；UCS CatID 可选。
- 任何用户元数据变更必须触发 FTS 刷新（AudioFileRepository.RefreshFtsAsync）。

### C. RenameEngine（开发单 §3.6：先预览、查冲突、确认后执行、历史与恢复）

- 规则令牌：`{name}`（当前显示名优先、否则去扩展名的文件名）、`{index:N}`（起始序号+补零）、`{date:FORMAT}`（文件 mtime 本地时间）、`{category}`、`{ext}`。
- 清洗：非法文件名字符替换为 `_`；首尾点/空格修剪；保留原扩展名（LowercaseExtension 可选）。
- Preview：逐项生成新名；冲突检测=清单内重名、目标路径已存在、与旧名相同（标 no-op）、跨库路径（物理改名仅限同库同盘——不同卷报冲突）。预览零副作用。
- ExecuteAsync(RenamePlan)：
  - `ChangePhysicalFile=false`：只写 file_user_meta.display_name（永不碰文件系统——铁律）。
  - `ChangePhysicalFile=true`：每文件 try/catch：File.Move（同卷原子）→ 更新 path/file_name/updated_at + rename_history(status=Applied)；失败写 history(status=Failed, error) 并继续。
  - 执行前再次校验冲突（预览后世界可能已变）；全部物理改写在一个 session 语义下逐文件提交。
- UndoBatchAsync(batchId)：对 Applied 且未被后续操作覆盖的历史项反向执行（显示名改回/物理 Move 回 old_path，目标已占用→失败项收集）。
- 每次执行写 operation_log（kind=Rename, scope=batchId）。

## 测试要求（合成数据 + TestWavWriter 造真实文件；`[Trait("Data","Synthetic")]`）

- Search：FTS 命中文件名/显示名/描述/备注/标签；前缀与短语；过滤组合（格式+时长+采样率+收藏+库范围+文件夹前缀）；keyset 翻页连续无重漏（排序键含重复值）；游标损坏→ArgumentException；facet 计数正确。
- Tags：单字段编辑与来源标记；批量编辑部分失败（中间塞一个不存在 id）→ 其他成功、失败被收集、DB 无部分写入；收藏反规范化一致；标签大小写去重；分类重名拒绝、删除解除关联；AI 来源标签在数据里可区分。
- Rename：`{name}/{index}/{date}/{category}/{ext}` 渲染；非法字符清洗；预览冲突（重名/已存在/跨卷）；display-only 不碰 FS；物理改名成功→history=Applied 且 path 更新；失败→history=Failed；Undo 恢复文件与 history=Undone；no-op 项不产生 history。
- 命名 `Method_Condition_Expectation`。

## 验证

```
dotnet build WEN-Sound-Library.slnx -v q
dotnet test tests/WENSoundLibrary.Core.Tests -v q
dotnet test tests/WENSoundLibrary.Integration.Tests -v q
```

## 汇报（≤600 字）

文件清单；三个服务的公开 API；测试数；对仓储/FTS 的扩展点；与契约的偏差。



# Stage 5b 施工单：补全 RenameEngine 与 Search/Tags/Rename 测试

你是 WEN Sound Library 补丁施工代理。工作目录：E:/WorkBuddy Ai/2026-10-13-14-53-41。
当前状态：主树 `dotnet build WEN-Sound-Library.slnx` 0 error；测试 149+30 全绿。
Search/Tags 服务源码已由前序代理完成，但 **RenameEngine 未写、相关测试未写**，你负责补全。

## 必读

1. docs/dev-prompts/stage4-5-search-tags-rename.md 的 C 节（RenameEngine 完整需求）
2. src/WENSoundLibrary.Core/Rename/IRenameEngine.cs（冻结接口）
3. src/WENSoundLibrary.Core/Tags/MetadataService.cs（仓储调用范式参考）
4. src/WENSoundLibrary.Core/Data/Repositories/MetadataRepository.Stage45.cs（GetRenameContextsAsync 现成）
5. src/WENSoundLibrary.Core/Data/Repositories/HistoryRepository.cs（rename_history 现成方法）
6. src/WENSoundLibrary.Core/Models/History.cs（RenameHistoryEntry 字段）

## 你负责创建/修改的路径（只此三处）

- src/WENSoundLibrary.Core/Rename/**（新建 RenameEngine.cs）
- tests/WENSoundLibrary.Core.Tests/Rename/**（新建）
- tests/WENSoundLibrary.Integration.Tests/Rename/**（新建）

不得修改其他任何文件。若发现必须的仓储方法缺失，在报告中说明，不要自行改仓储。

## RenameEngine 实现要点（详见 stage4-5 施工单 C 节，此处重申铁律）

- 规则令牌：`{name}`（显示名优先，否则去扩展名文件名）、`{index:N}`（StartIndex 起、IndexPadding 补零）、
  `{date:FORMAT}`（文件 mtime 本地时间）、`{category}`、`{ext}`。
- 清洗：Windows 非法字符 `\ / : * ? " < > |` → `_`；修剪首尾点与空格；保留原扩展名。
- Preview 零副作用；冲突=清单内重名、目标已存在、no-op（新旧同名）、跨卷（物理改名仅同盘）。
- ExecuteAsync：`ChangePhysicalFile=false` 只写 display_name；`true` 每文件 try/catch，File.Move 后
  更新 path/file_name/updated_at 并写 rename_history(Applied)，失败写 history(Failed)+error 并继续；
  执行前二次校验冲突；全程写 operation_log。
- UndoBatchAsync：对 Applied 历史反向执行（显示名改回或物理 Move 回 old_path，占用→失败收集），置 Undone。

## 测试要点（`[Trait("Data","Synthetic")]`，命名 `Method_Condition_Expectation`）

- 令牌渲染与清洗；预览冲突四类；display-only 不碰文件系统（Integration 中用 TestWavWriter 造真实文件验证
  File.Exists/内容不变）；物理改名成功→history=Applied+path 更新；失败→Failed；Undo 恢复文件与 history=Undone；
  no-op 不写 history；连续索引与补零（{index:3}）。

## 重要工作方式（避免再次触发循环检测）

- 每次消息最多写 2 个文件；写完一个文件再进行下一个；不要重试一模一样的 Write 调用。
- 若顺序：RenameEngine.cs → Core.Tests/Rename/*.cs → Integration.Tests/Rename/*.cs。

## 验证（全部通过才算完成）

```
dotnet build WEN-Sound-Library.slnx -v q
dotnet test tests/WENSoundLibrary.Core.Tests -v q
dotnet test tests/WENSoundLibrary.Integration.Tests -v q
```

## 汇报（≤300 字）：文件清单、测试数、与接口的偏差。


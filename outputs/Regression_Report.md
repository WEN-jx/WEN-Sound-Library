# WEN Sound Library V1 回归报告

> **数据时效声明（2026-10-15）**：本报告对应 **2026-10-14 的代码状态**。
> 2026-10-15 的 GUI 启动修复（不变全球化移除、主窗口响亮失败、LibraryNavView 根元素、OneWay 绑定）
> 与 MSI 打包**尚未重跑测试套件**（随测试阶段执行）。引用本文结论时请以此为上下文。

## 复跑结果（2026-10-16，含 GUI 修复与 MSI 打包后的当前代码）

| 验证项 | 命令/样本 | 结果 |
|---|---|---|
| 全解决方案 Release 构建 | `dotnet build WEN-Sound-Library.slnx -c Release` | 0 错误，0 警告 |
| Core 单元测试 | `dotnet test tests/WENSoundLibrary.Core.Tests -c Release` | **168 通过 / 0 失败**（10-14 轮为 166） |
| Integration 测试 | `dotnet test tests/WENSoundLibrary.Integration.Tests -c Release` | **39 通过 / 0 失败**（10-14 轮为 38） |
| 性能复测（合成） | PerfTests 100k / 300k | 全场景过验收线；facets 36/116 ms、宽前缀 25/78 ms，见 `Performance_Report.md` |

测试总数 168+39=207 全绿。安装/卸载/升级演练、GUI 实跑见 `docs/stage-reports/Stage8_Installer_Report.md` 第 4 节（随测试阶段补充实测结果）。

---

2026-10-14（V1 封板轮）｜ **代码与合成素材自动化验收通过，真实工作流验收进行中。**

| 验证项 | 命令/样本 | 结果 |
|---|---|---|
| 全解决方案 Release 构建 | `dotnet build WEN-Sound-Library.slnx -c Release` | 0 错误，0 警告 |
| Core 单元测试 | `dotnet test tests/WENSoundLibrary.Core.Tests -c Release` | **166 通过 / 0 失败** |
| Integration 测试 | `dotnet test tests/WENSoundLibrary.Integration.Tests -c Release` | **38 通过 / 0 失败** |
| 发布物独立启动 | `WENSoundLibrary.App.exe --smoke`（Platform 不在线） | `SMOKE OK` |
| 大库查询 | 10万、30万合成行 | 见 `Performance_Report.md`；全部场景过验收线 |
| 包内迁移 | `Data/Migrations/0001` + `0002` + `0003` | 已随发布输出打包 |
| 旧库升级 | 0001+0002 → 0003（`ApplyAsync_UpgradeFromV2_...`） | 数据保留、索引就位、重放为 0 |
| 备份恢复（修复验证） | 独立复现程序 + 测试链 | Close()+ClearPool+Pooling=false 后恢复 OK |

本轮新增回归（3 个 Core 测试 + 1 个确定性修复）：
- `MigrationRunnerTests.ApplyAsync_UpgradeFromV2_KeepsDataAndCreatesFacetIndexes`：旧库升级路径覆盖；
- `SearchAndTagsTests.Facets_TagGlobalAndRawExtensionGrouping_MatchLegacySemantics`：facet 优化前后口径等价（含大小写扩展名合并、全局直连 vs JOIN 路径）；
- `SearchAndTagsTests.IndexDrivenFtsPage_DensePrefix_KeysetWalkMatchesReferenceOrder`：密集/稀疏两种执行计划的输出与全量参考序列逐行一致（升/降序 keyset 翻页）；
- Core 测试程序集启用 `DisableTestParallelization`：修复 `ClearAllPools` 跨类原生句柄竞争（偶发 ObjectDisposedException），suite 改为确定性串行执行。

修复的真实缺陷（非测试修饰）：`SqliteDatabase` 连接池化导致 `Close()` 后文件句柄仍被池持有 → 备份恢复 `File.Move` 覆盖主库必失败（Access Denied）。复现程序实证：修复前 RESTORE 失败、修复后 RESTORE OK 且重开库状态正确。

覆盖：初始/增量迁移与哈希校验、仓储 CRUD/事务回滚/游标翻页、WAV/MP3 探测、扫描取消/恢复与离线卷、播放引擎假设备、FTS/标签与来源、重命名预览执行/撤销、SDK 网关离线行为与事件投影、备份创建/校验/恢复（测试临时数据库）。

未覆盖且阻止"生产封板"的项目：真实 Platform Host + Cleaner 三方联合任务闭环、OrganizeLibrary 契约状态（Cleaner V1.0.0 按设计拒绝，见 ADR）、真实专业素材与声卡试听、Windows GUI 人工验收、30 万真实文件扫描/断电恢复、安装器升级与卸载。将这些项作为发布候选版风险保留，不能称为正式 V1 安装验收通过。

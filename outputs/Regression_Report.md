# WEN Sound Library V1 回归报告

2026-10-14 ｜ **代码与合成素材自动化验收通过，真实工作流验收未完成。**

| 验证项 | 命令/样本 | 结果 |
|---|---|---|
| 全解决方案 Release 构建 | `dotnet build WEN-Sound-Library.slnx -c Release` | 0 错误，0 警告 |
| Core 单元测试 | `dotnet test tests/WENSoundLibrary.Core.Tests -c Release` | **163 通过 / 0 失败** |
| Integration 测试 | `dotnet test tests/WENSoundLibrary.Integration.Tests -c Release` | **38 通过 / 0 失败** |
| 发布物独立启动 | `WENSoundLibrary.App.exe --smoke`（Platform 不在线） | `SMOKE OK` |
| 大库查询 | 10万、30万合成行 | 见 `Performance_Report.md`；facets 仍未达标 |
| 包内迁移 | `Data/Migrations/0001_initial.sql`、`0002_global_name_index.sql` | 已随发布输出打包 |

覆盖：初始/增量迁移与哈希校验、仓储 CRUD/事务回滚/游标翻页、WAV/MP3 探测、扫描取消/恢复与离线卷、播放引擎假设备、FTS/标签与来源、重命名预览执行/撤销、SDK 网关离线行为与事件投影、备份创建/校验/恢复（测试临时数据库）。

未覆盖且阻止“生产封板”的项目：真实 Platform Host + Cleaner 三方联合任务闭环、物理文件整理 schema 签署、真实专业素材与声卡试听、Windows GUI 人工验收、30 万真实文件扫描/断电恢复、安装器升级与卸载、数据库灾备演习、facets 目标性能、标签查询在真实中文标签分布下的表现。将这些项作为发布候选版风险保留，不能称为正式 V1 安装验收通过。

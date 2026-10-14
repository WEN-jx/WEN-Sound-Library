# Stage 1：核心架构、数据库与数据模型

状态：实现并通过回归验证（2026-10-14）。

- 独立 .NET 10 Core 与 WPF App，正式 Platform SDK/Contracts 内嵌副本位于 `src/vendor/`；Core 不引用 WPF。
- SQLite 单连接、WAL、FTS5、事务仓储。原始迁移 `0001_initial.sql` 保持校验和不变；增量 `0002_global_name_index.sql` 增加跨库文件名 keyset 索引。启动按版本迁移、校验 SQL SHA256 并拒绝历史迁移文件被篡改。发布物包含 `Data/Migrations`。
- 数据表：libraries、audio_files、file_user_meta、tags、categories、file_tags、files_fts、folders、scan_sessions、operation_log、rename_history、outbox_messages、task_projection、task_asset_change、event_cursor、processed_events、app_settings、schema_migrations。身份隔离：本地记录 ID、Platform Asset ID、Content ID、用户元数据、物理路径各自保存，绝不以相同内容哈希合并不同副本。
- 仓储分离：Library、AudioFile、Metadata、Folder、History、Platform、Settings；FTS 维护与标签/显示名更新同事务，列表及搜索按页返回。
- 版本升级策略：备份现有数据库及 `.manifest.json`，关闭旧版后安装新版，启动自动应用仅新增迁移；不得改写 0001，回滚需恢复旧版数据库备份，降级不可直接打开新 schema。数据库路径 `%LOCALAPPDATA%/WEN Sound Library/data/library.db`。

验证：Release 构建 0 错误 0 警告；数据库、迁移和仓储测试包含在 162 项 Core 测试中。限制：本地数据库单连接，尚未量测多进程并发写入；升级前需保证备份可校验。

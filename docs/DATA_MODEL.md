# WEN Sound Library — 数据模型与数据库设计（v1）

> SQLite + WAL + FTS5。本文件是权威 schema；实现为 `src/WENSoundLibrary.Core/Data/Migrations/0001_initial.sql`，
> 由 `MigrationRunner` 按 checksum 执行。禁止在代码里隐式建表。

## 0. 连接与 PRAGMA

```
journal_mode=WAL; synchronous=NORMAL; foreign_keys=ON; busy_timeout=5000;
temp_store=MEMORY; cache_size=-64000;  -- 64MB page cache
```

## 1. 表清单（全部时间戳为 UTC unix 毫秒 INTEGER）

| 表 | 用途 |
|----|------|
| `schema_migrations` | 迁移版本 + checksum |
| `app_settings` | UI 偏好等 KV |
| `libraries` | 音效库根目录 |
| `audio_files` | 音频文件主表（技术信息 + 平台镜像 + 生命周期） |
| `file_user_meta` | Library 权威用户元数据（显示名/分类/描述/备注/收藏） |
| `categories` | 分类（自定义 + UCS CatID 可选） |
| `tags` / `file_tags` | 标签（带来源） |
| `files_fts` | FTS5 全文索引（file_id UNINDEXED + content） |
| `folders` | 文件夹投影（导航树/计数/缺失检测） |
| `scan_sessions` | 扫描会话（进度/取消/恢复/错误） |
| `operation_log` | 重要操作登记（Operation ID 本地映射） |
| `rename_history` | 重命名历史（含回退） |
| `outbox_messages` | Platform 离线操作队列（幂等） |
| `task_projection` / `task_asset_change` | Cleaner 任务本地跟踪 |
| `event_cursor` / `processed_events` | 事件消费游标 + 幂等 |

## 2. ID 与身份纪律（开发单第四节）

- 本地记录 ID：UUIDv7 文本（`Guid.CreateVersion7()`），**不与** Platform Asset ID 通用。
- `platform_asset_id`：Platform 分配的 Asset ID，可空；注册后落库。
- `content_hash`：sha256 小写 hex；`hash_status=2(Computed)` 才允许用于「同内容提示」，
  且只提示不合并（宪法 4.1：不同物理副本不得错误合并）。
- `favorite` 在 `file_user_meta` 为权威，`audio_files.favorite` 为**反规范化副本**
  由 `MetadataService` 同事务维护（筛选性能用）。

## 3. 完整 DDL

```sql
CREATE TABLE schema_migrations (
  version      INTEGER PRIMARY KEY,
  name         TEXT NOT NULL,
  checksum     TEXT NOT NULL,
  applied_at_ms INTEGER NOT NULL
);

CREATE TABLE app_settings (
  key   TEXT PRIMARY KEY,
  value TEXT NOT NULL
);

CREATE TABLE libraries (
  id            TEXT PRIMARY KEY,
  name          TEXT NOT NULL,
  root_path     TEXT NOT NULL,
  volume_id     TEXT,
  is_removed    INTEGER NOT NULL DEFAULT 0,
  created_at_ms INTEGER NOT NULL,
  updated_at_ms INTEGER NOT NULL,
  last_scan_at_ms INTEGER
);
CREATE UNIQUE INDEX ux_libraries_root ON libraries(root_path) WHERE is_removed = 0;

CREATE TABLE audio_files (
  id                 TEXT PRIMARY KEY,
  library_id         TEXT NOT NULL REFERENCES libraries(id),
  path               TEXT NOT NULL,
  file_name          TEXT NOT NULL,
  extension          TEXT NOT NULL,
  file_size          INTEGER NOT NULL,
  modified_time_ms   INTEGER NOT NULL,
  duration_ms        INTEGER,
  sample_rate        INTEGER,
  channels           INTEGER,
  bit_depth          INTEGER,
  bitrate            INTEGER,
  codec              TEXT,
  embedded_meta_json TEXT,
  probe_status       INTEGER NOT NULL DEFAULT 0,
  probe_error        TEXT,
  content_hash       TEXT,
  hash_status        INTEGER NOT NULL DEFAULT 0,
  hashed_at_ms       INTEGER,
  platform_asset_id  TEXT,
  platform_sync_state INTEGER NOT NULL DEFAULT 0,
  favorite           INTEGER NOT NULL DEFAULT 0,
  state              INTEGER NOT NULL DEFAULT 0,
  fts_rowid          INTEGER NOT NULL DEFAULT 0,
  first_seen_at_ms   INTEGER NOT NULL,
  updated_at_ms      INTEGER NOT NULL,
  last_seen_scan_id  TEXT
);
CREATE UNIQUE INDEX ux_audio_files_path   ON audio_files(path);
CREATE UNIQUE INDEX ux_audio_files_ftsrow ON audio_files(fts_rowid) WHERE fts_rowid <> 0;
CREATE INDEX ix_audio_files_sig    ON audio_files(library_id, file_size, modified_time_ms);
CREATE INDEX ix_audio_files_sort   ON audio_files(library_id, file_name COLLATE NOCASE, id);
CREATE INDEX ix_audio_files_hash   ON audio_files(content_hash) WHERE hash_status = 2;
CREATE INDEX ix_audio_files_plat   ON audio_files(platform_asset_id) WHERE platform_asset_id IS NOT NULL;
CREATE INDEX ix_audio_files_state  ON audio_files(state, id);

CREATE TABLE file_user_meta (
  audio_file_id   TEXT PRIMARY KEY REFERENCES audio_files(id) ON DELETE CASCADE,
  display_name    TEXT,
  category_id     TEXT REFERENCES categories(id),
  description     TEXT,
  notes           TEXT,
  favorite        INTEGER NOT NULL DEFAULT 0,
  favorited_at_ms INTEGER,
  updated_at_ms   INTEGER NOT NULL,
  source          INTEGER NOT NULL DEFAULT 2
);

CREATE TABLE categories (
  id           TEXT PRIMARY KEY,
  name         TEXT NOT NULL,
  ucs_cat_id   TEXT,
  parent_id    TEXT REFERENCES categories(id),
  is_custom    INTEGER NOT NULL DEFAULT 1,
  sort_order   INTEGER NOT NULL DEFAULT 0,
  created_at_ms INTEGER NOT NULL
);
CREATE UNIQUE INDEX ux_categories_name ON categories(name);

CREATE TABLE tags (
  id              TEXT PRIMARY KEY,
  name            TEXT NOT NULL,
  normalized_name TEXT NOT NULL,
  created_at_ms   INTEGER NOT NULL
);
CREATE UNIQUE INDEX ux_tags_normalized ON tags(normalized_name);

CREATE TABLE file_tags (
  audio_file_id  TEXT NOT NULL REFERENCES audio_files(id) ON DELETE CASCADE,
  tag_id         TEXT NOT NULL REFERENCES tags(id) ON DELETE CASCADE,
  source         INTEGER NOT NULL DEFAULT 2,
  created_at_ms  INTEGER NOT NULL,
  PRIMARY KEY (audio_file_id, tag_id)
);
CREATE INDEX ix_file_tags_tag ON file_tags(tag_id);

CREATE VIRTUAL TABLE files_fts USING fts5(
  file_id UNINDEXED,
  content
);

CREATE TABLE folders (
  id                 TEXT PRIMARY KEY,
  library_id         TEXT NOT NULL REFERENCES libraries(id),
  path               TEXT NOT NULL,
  parent_path        TEXT NOT NULL,
  name               TEXT NOT NULL,
  depth              INTEGER NOT NULL,
  file_count         INTEGER NOT NULL DEFAULT 0,
  missing_file_count INTEGER NOT NULL DEFAULT 0,
  updated_at_ms      INTEGER NOT NULL
);
CREATE UNIQUE INDEX ux_folders_path ON folders(path);
CREATE INDEX ix_folders_parent ON folders(library_id, parent_path);

CREATE TABLE scan_sessions (
  id            TEXT PRIMARY KEY,
  library_id    TEXT NOT NULL REFERENCES libraries(id),
  mode          INTEGER NOT NULL,
  started_at_ms INTEGER NOT NULL,
  finished_at_ms INTEGER,
  status        INTEGER NOT NULL,
  cursor_path   TEXT,
  files_seen    INTEGER NOT NULL DEFAULT 0,
  added         INTEGER NOT NULL DEFAULT 0,
  updated       INTEGER NOT NULL DEFAULT 0,
  missing       INTEGER NOT NULL DEFAULT 0,
  errors        INTEGER NOT NULL DEFAULT 0,
  error_json    TEXT
);

CREATE TABLE operation_log (
  id             TEXT PRIMARY KEY,
  kind           INTEGER NOT NULL,
  status         INTEGER NOT NULL,
  scope_json     TEXT,
  started_at_ms  INTEGER NOT NULL,
  finished_at_ms INTEGER,
  detail_json    TEXT
);

CREATE TABLE rename_history (
  id            TEXT PRIMARY KEY,
  audio_file_id TEXT NOT NULL,
  batch_id      TEXT NOT NULL,
  rule_json     TEXT,
  old_path      TEXT NOT NULL,
  new_path      TEXT NOT NULL,
  old_file_name TEXT NOT NULL,
  new_file_name TEXT NOT NULL,
  status        INTEGER NOT NULL,
  error         TEXT,
  created_at_ms INTEGER NOT NULL,
  undone_at_ms  INTEGER
);
CREATE INDEX ix_rename_history_file  ON rename_history(audio_file_id, created_at_ms);
CREATE INDEX ix_rename_history_batch ON rename_history(batch_id);

CREATE TABLE outbox_messages (
  id                TEXT PRIMARY KEY,
  kind              INTEGER NOT NULL,
  payload_json      TEXT NOT NULL,
  idempotency_key   TEXT NOT NULL,
  created_at_ms     INTEGER NOT NULL,
  attempts          INTEGER NOT NULL DEFAULT 0,
  next_attempt_at_ms INTEGER NOT NULL,
  last_error        TEXT,
  status            INTEGER NOT NULL DEFAULT 0
);
CREATE UNIQUE INDEX ux_outbox_idem ON outbox_messages(idempotency_key);
CREATE INDEX ix_outbox_due ON outbox_messages(status, next_attempt_at_ms);

CREATE TABLE task_projection (
  id                    TEXT PRIMARY KEY,
  type                  INTEGER NOT NULL,
  status                INTEGER NOT NULL,
  target_application_id TEXT NOT NULL,
  correlation_id        TEXT,
  idempotency_key       TEXT,
  input_count           INTEGER NOT NULL DEFAULT 0,
  success_count         INTEGER NOT NULL DEFAULT 0,
  failure_count         INTEGER NOT NULL DEFAULT 0,
  skipped_count         INTEGER NOT NULL DEFAULT 0,
  waiting_reason        TEXT,
  error_json            TEXT,
  result_json           TEXT,
  created_at_ms         INTEGER NOT NULL,
  updated_at_ms         INTEGER NOT NULL,
  completed_at_ms       INTEGER
);

CREATE TABLE task_asset_change (
  task_id     TEXT NOT NULL REFERENCES task_projection(id) ON DELETE CASCADE,
  asset_id    TEXT NOT NULL,
  old_path    TEXT,
  new_path    TEXT,
  new_state   INTEGER,
  operation_id TEXT,
  applied     INTEGER NOT NULL DEFAULT 0,
  applied_at_ms INTEGER,
  PRIMARY KEY (task_id, asset_id, IFNULL(new_path, ''))
);

CREATE TABLE event_cursor (
  consumer_id    TEXT PRIMARY KEY,
  sequence       INTEGER NOT NULL
);

CREATE TABLE processed_events (
  idempotency_key TEXT PRIMARY KEY,
  processed_at_ms INTEGER NOT NULL
);
```

## 4. 关键查询策略

- **Keyset 分页**（禁 OFFSET 深翻页）：
  `WHERE (file_name > @k1) OR (file_name = @k1 AND id > @k2) ORDER BY file_name COLLATE NOCASE, id LIMIT @n`
  逆序镜像处理；时长/时间排序同理各建对应索引。
- **全文搜索**：`files_fts MATCH ?` → `JOIN audio_files ON fts_rowid = rowid`；
  `fts_rowid` 通过 `MAX(fts_rowid)+1` 分配；文本变更时先 `'delete'` 命令按 rowid 删旧行再插新行
  （FTS5 普通表，非 contentless，保证可按 rowid 精确维护）。
- **收藏筛选**：`audio_files.favorite`（反规范化，同事务维护）。
- **分类/标签筛选**：`EXISTS (SELECT 1 FROM file_tags ...)` + `file_user_meta.category_id`。
- **同内容提示**：`WHERE content_hash = ? AND hash_status = 2 AND id != ?`（只提示，不合并）。
- **大库扫描**：装入 `(library_id, file_size, modified_time_ms)` 签名流，逐批（500）比对；
  写入每 500-1000 行一个事务。

## 5. 迁移与兼容

已发布迁移（`src/WENSoundLibrary.Core/Data/Migrations/`，随发布包输出）：

| 版本 | 文件 | 内容 |
|----|------|------|
| 0001 | `0001_initial.sql` | 本文件 §0 PRAGMA + §3 全部表/索引/种子分类（checksum 冻结，禁止改写） |
| 0002 | `0002_global_name_index.sql` | `ix_audio_files_global_name ON audio_files(file_name COLLATE NOCASE, id)`：跨库 keyset 浏览排序索引（≤ 100 万行内为普通 CREATE INDEX，直接执行；记录数显著更大时改用分批建索引的后续迁移） |
| 0003 | `0003_facet_indexes.sql` | facets 低基数维度索引（extension / sample_rate / bit_depth）+ 孤儿 file_tags 自愈：分组统计改走覆盖索引顺序扫描（300k 实测 facets 535→113 ms）；键归一化移到应用层，计数口径不变 |

- `MigrationRunner`：版本号单调递增，执行前校验 checksum（防手改）；
  每次迁移包在事务里；失败即停止并记录。已应用的版本必须构成文件序列前缀。
- 备份恢复见 `PLATFORM_INTEGRATION.md` 与 `USER_DATA_PROTECTION.md`。

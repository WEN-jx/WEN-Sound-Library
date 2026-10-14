-- ============================================================================
-- WEN Sound Library — 初始 schema（v1）
-- 内容：docs/DATA_MODEL.md §0 PRAGMA + §3 DDL（原样落地，禁止擅改表/列/索引）
--       + 种子分类（≤8 条，is_custom=0）。
-- 由 MigrationRunner 对整文件文本做 SHA256 校验后，在单事务内执行；
-- PRAGMA 语句被 MigrationRunner 提取到事务外先行应用。
-- ============================================================================

PRAGMA journal_mode=WAL;
PRAGMA synchronous=NORMAL;
PRAGMA foreign_keys=ON;
PRAGMA busy_timeout=5000;
PRAGMA temp_store=MEMORY;
PRAGMA cache_size=-64000;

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
  applied_at_ms INTEGER
);
-- 偏差说明（对 DATA_MODEL.md §3 的唯一必要修正）：原 DDL 的
-- PRIMARY KEY (task_id, asset_id, IFNULL(new_path, '')) 在 PRIMARY KEY 约束中使用表达式，
-- SQLite 直接报错（expressions prohibited in PRIMARY KEY and UNIQUE constraints）。
-- 语义（该三元组唯一）原样保留：改为等价的 UNIQUE INDEX。
CREATE UNIQUE INDEX ux_task_asset_change_pk ON task_asset_change(task_id, asset_id, IFNULL(new_path, ''));

CREATE TABLE event_cursor (
  consumer_id    TEXT PRIMARY KEY,
  sequence       INTEGER NOT NULL
);

CREATE TABLE processed_events (
  idempotency_key TEXT PRIMARY KEY,
  processed_at_ms INTEGER NOT NULL
);

-- 种子分类（系统内置，is_custom=0，排序稳定；用户自定义分类由 Metadata 阶段创建）
INSERT INTO categories (id, name, ucs_cat_id, parent_id, is_custom, sort_order, created_at_ms) VALUES
  ('cat-ui',       'UI',       NULL, NULL, 0, 1, CAST(strftime('%s','now') AS INTEGER) * 1000),
  ('cat-foley',    'Foley',    NULL, NULL, 0, 2, CAST(strftime('%s','now') AS INTEGER) * 1000),
  ('cat-ambience', 'Ambience', NULL, NULL, 0, 3, CAST(strftime('%s','now') AS INTEGER) * 1000),
  ('cat-impacts',  'Impacts',  NULL, NULL, 0, 4, CAST(strftime('%s','now') AS INTEGER) * 1000),
  ('cat-weapons',  'Weapons',  NULL, NULL, 0, 5, CAST(strftime('%s','now') AS INTEGER) * 1000),
  ('cat-vehicles', 'Vehicles', NULL, NULL, 0, 6, CAST(strftime('%s','now') AS INTEGER) * 1000),
  ('cat-nature',   'Nature',   NULL, NULL, 0, 7, CAST(strftime('%s','now') AS INTEGER) * 1000),
  ('cat-music',    'Music',    NULL, NULL, 0, 8, CAST(strftime('%s','now') AS INTEGER) * 1000);

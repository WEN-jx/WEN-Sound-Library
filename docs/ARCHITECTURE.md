# WEN Sound Library — Architecture

> Version 1.0 draft — Stage 0.

## 1. Positioning

WEN Sound Library is a standalone Windows desktop application for professional sound-effects
asset management (scan / audition / search / tag / describe / organize). It is **not** a
Cleaner companion screen and **not** a file searcher.

It depends on nothing else at runtime: when WEN Audio Platform is not running, every local
feature (scan, audition, search, filter, tags, metadata editing, rename) keeps working.
Platform 1.0 provides identity, events and cross-app task infrastructure only.

## 2. Technology stack

| Layer | Choice | Reason |
|-------|--------|--------|
| Runtime | .NET 10 (net10.0) | Installed SDK 10.0.401; matches Cleaner (WPF/.NET) |
| UI | WPF + MVVM | Native Windows desktop, virtualization for 100k+ rows |
| Storage | SQLite (Microsoft.Data.Sqlite, bundled e_sqlite3 **with FTS5**), WAL mode | Zero-config, fast, indexable, well understood |
| Audio decode | NAudio | Mature, WAV/MP3 on Windows, sample-accurate seek |
| AI classify | Microsoft.ML.OnnxRuntime + YAMNet ONNX (AudioSet 521 类, Apache 2.0, 随包分发) + UCS 8.2.1 官方分类表 (CC0) | V4/V5「AI 识别」：离线 CPU 推理，无 Python、不联网 |
| Platform | Official `WEN.Audio.SDK` (vendored, see src/vendor/NOTICE.md) | Spec: must use official SDK/protocol |
| Tests | xunit | Standard .NET test stack |

All third-party packages restore from nuget.org (offline-restore fallback: none needed;
delivery publish is framework-dependent unless stated otherwise).

## 3. Repository layout

```
WEN-Sound-Library/
  src/vendor/                  # WEN.Audio.Contracts + WEN.Audio.SDK（官方 SDK 内嵌副本，勿改）
  src/WENSoundLibrary.Core/    # ALL business logic, headless (no WPF reference)
  src/WENSoundLibrary.App/     # WPF UI (Views + ViewModels + theming only)
  tests/WENSoundLibrary.Core.Tests/         # unit tests of Core internals
  tests/WENSoundLibrary.Integration.Tests/  # DB/scanner/search/rename end-to-end with temp dirs
  tests/WENSoundLibrary.PerfTests/          # synthetic-data scale benchmarks (10w/30w rows)
  docs/                        # stage reports + delivery docs
```

**Hard rule**: Core must never reference WPF. App must never contain SQL or file-system
scanning logic — it calls Core services through interfaces.

## 4. Core module map (namespace `WENSoundLibrary.Core.*`)

| Module | Namespace | Responsibility |
|--------|-----------|----------------|
| Common | `.Common` | `AppError`, `Result`, `TimeProvider`-based clock, UUIDv7 ids, `IAppLog` |
| Data | `.Data` | `SqliteDatabase`, `MigrationRunner`, transactions, repositories |
| Models | `.Models` | Immutable records: `SoundLibrary`, `AudioFile`, `TagRecord`, `CategoryRecord`, `RenameHistoryEntry`, `TaskProjection`, `OutboxMessage`, ... |
| Scan | `.Scan` | `LibraryScanner`, `ScanOptions`, `ScanProgress`, `ScanReport`, incremental signatures, sessions |
| Audio | `.Audio` | `IAudioProbe` + 五类容器探测器（WAV/MP3/**AIFF/FLAC/OGG/MP4-M4A**，`ProbeDispatcher` 按扩展名分派）, `ContentHasher`, `WaveformBuilder`, **V7** `ProbeComputeService`（按 id / 按库补探，重算六项技术元数据写回，只读文件头） |
| Playback | `.Playback` | `IPlaybackEngine` (NAudio), decoupled from UI by events |
| Search | `.Search` | `AudioSearchQuery`, `AudioSearchService` (FTS5 + filters + keyset paging) |
| Tags | `.Tags` | `MetadataService` (tags/category/description/notes/favorite/display name, batch txn, source attribution) |
| Rename | `.Rename` | `RenameRuleEngine`, `RenamePlanner`, `RenameExecutor` (preview → confirm → execute → history → undo) |
| Ai | `.Ai` | V4/V5 AI 识别：`IAudioClassifier` + `YamnetClassifier` (ONNX；解码→16k 单声道→**峰值保持聚合**，Silence 仅兜底), `AudioSetUcsMapper` (521 类全覆盖→内置分类), **V5** `UcsOfficialCatalog` (UCS 8.2.1 官方 82 大类 / 752 子类 + 大类关键词表), `SoundTaxonomy` (一级：环境声/音效/人声/动物/音乐/机械与交通), `UcsResolver` (标签 → 大类 → 子类的两段式解析), `AiOrganizeService` (识别→两级分类→UCS 四段式命名预览→复用 Organize/Rename 执行链，AI 标签只增不删) |
| Folders | `.Folders` | folder projection queries (counts, empty, missing, moved) |
| Platform | `.Platform` | `PlatformGateway`, `PlatformSyncService`, `EventProcessor`, `OutboxWorker`, `OrganizeTaskClient` |
| Backup | `.Backup` | `BackupService` (VACUUM INTO), `BackupManifest` |
| Diagnostics | `.Diagnostics` | file logger into `%LOCALAPPDATA%/WEN Sound Library/logs` |

## 5. Key service contracts (stable interfaces — implement, do not redesign)

```csharp
// ---- Data ----
public interface IDatabase
{
    SqliteConnection Connection { get; }       // single shared connection, WAL, foreign_keys=ON
    IUnitOfWork CreateUnitOfWork();            // explicit BEGIN IMMEDIATE ... COMMIT/ROLLBACK
}

// ---- Audio probe (pure CPU/IO, no decode) ----
public interface IAudioProbe
{
    AudioFormat Format { get; }
    ProbeResult Probe(string path, long fileSize);   // ProbeResult: Success/Failure + fields + error
}

// ---- Playback engine (thread-safe; runs its own audio thread) ----
public interface IPlaybackEngine : IDisposable
{
    PlaybackState State { get; }
    double Volume { get; set; }                  // 0..1
    TimeSpan Position { get; set; }
    TimeSpan Duration { get; }
    Task LoadAsync(string path, CancellationToken ct);
    void Play(); void Pause(); void Stop();
    event EventHandler<PlaybackState>? StateChanged;
    event EventHandler<TimeSpan>? PositionChanged;   // ~10Hz, raised on audio thread
    event EventHandler<PlaybackError>? Error;         // never throws to UI thread
}

// ---- Search ----
public interface IAudioSearchService
{
    Task<SearchPage<AudioListItem>> SearchAsync(AudioSearchQuery q, CancellationToken ct);
    Task<IReadOnlyList<AudioListItem>> NextPageAsync(SearchPage<AudioListItem> prev, CancellationToken ct); // keyset
    Task<long> CountAsync(AudioSearchQuery q, CancellationToken ct);
}

// ---- Metadata (Library-owned fields) ----
public interface IMetadataService
{
    Task SetTagsAsync(string audioFileId, IReadOnlyList<string> tags, CancellationToken ct);
    Task SetCategoryAsync(string audioFileId, string? categoryId, CancellationToken ct);
    Task SetDescriptionAsync(string audioFileId, string? description, CancellationToken ct);
    Task SetNotesAsync(string audioFileId, string? notes, CancellationToken ct);
    Task SetFavoriteAsync(string audioFileId, bool favorite, CancellationToken ct);
    Task SetDisplayNameAsync(string audioFileId, string? displayName, CancellationToken ct);
    Task<BatchEditResult> BatchEditAsync(BatchEditRequest request, CancellationToken ct); // txn + per-item result
}

// ---- Rename ----
public interface IRenameEngine
{
    RenamePreview Preview(IReadOnlyList<RenameInput> inputs, RenameRule rule);
    Task<RenameOutcome> ExecuteAsync(RenamePlan plan, CancellationToken ct);   // writes history; undo via UndoAsync
    Task<RenameOutcome> UndoAsync(string historyId, CancellationToken ct);
}

// ---- Scan ----
public interface ILibraryScanner
{
    Task<ScanReport> ScanAsync(ScanOptions options, IProgress<ScanProgress> progress, CancellationToken ct);
    Task<ScanReport> ResumeAsync(string sessionId, IProgress<ScanProgress> progress, CancellationToken ct);
    Task VerifyLibraryAsync(string libraryId, CancellationToken ct);   // volume online? missing? no writes except state
}

// ---- Platform gateway (offline-first wrapper over official SDK) ----
public interface IPlatformGateway
{
    ConnectionStateEx State { get; }              // Disconnected/Connecting/Connected/Reconnecting/Unavailable
    event EventHandler<ConnectionStateEx>? StateChanged;
    Task StartAsync(CancellationToken ct);        // connect+register; failure → Unavailable (never throws)
    Task StopAsync(CancellationToken ct);
    Task<T> CallAsync<T>(string operation, Func<PlatformClient, Task<T>> action, CancellationToken ct);
}

// ---- Backup ----
public interface IBackupService
{
    Task<BackupManifest> CreateBackupAsync(string targetPath, CancellationToken ct);   // VACUUM INTO
    Task<BackupVerifyResult> VerifyBackupAsync(string path, CancellationToken ct);
    Task RestoreBackupAsync(string path, CancellationToken ct);
}
```

### 5.1 Layering rules

- App → Core services via these interfaces only. ViewModels never see `SqliteConnection`.
- UI thread must never block on IO: scans/searches/hashing run on background threads; results
  are delivered through `IProgress<T>` / events marshaled by the caller.
- Every Core public async method takes a `CancellationToken`.
- Errors: return `Result`/typed outcome objects for expected failures (file unreadable, sync
  conflict); throw only for programmer errors. No silent swallowing — every failure lands in
  a report, the operation log, or the UI status area.

## 6. Data ownership (from Platform constitution + Step5 spec)

| Field group | Authority | Stored where |
|-------------|-----------|--------------|
| tags / category / description / notes / favorite / display name | Library (User metadata) | `file_user_meta`, `file_tags` (+ Platform projection via `UpdateMetadata`) |
| physical file state / location / hash state / move history | Cleaner (result of organize tasks) | local `audio_files` (cached) updated from Cleaner task results |
| asset identity (UUIDv7), content identity (sha256), events, tasks | Platform | `audio_files.platform_asset_id`, `content_hash` (mirror) |

ID discipline (never conflate): local record id (UUIDv7) ≠ Platform Asset ID ≠ Content ID ≠
user metadata id ≠ physical path. Different physical copies of identical content are
**never** merged; equality of content only creates a *hint* (same Content ID), and only
after `AssetHashUpdated(status=Computed)`.

## 7. Platform integration summary (protocol 1.2; details in PLATFORM_INTEGRATION.md)

- Identity: `ApplicationId = "wen.sound-library"`, `Kind = SoundLibrary`,
  `Capabilities = [Scan, Hash, Search, Preview, Tag, AssetManagement, ImportPlace]`.
- Connect: SDK `ConnectAsync` registers + checks compatibility. Failure ⇒ `Unavailable`
  and Library keeps working locally (Step5 §7 degradation check).
- New files: background `PlatformSyncService` tries `SearchAssets(fileName)` → adopt
  `platform_asset_id`, else `CreateAsset` (locations + contentHash + library refs), then
  `BindAssetFile` so the asset also has a platform-side **file identity** other apps can
  resolve by path (ADR-012).
  All online operations are queued through an **outbox** with idempotency keys; retried
  with backoff; replay-safe.
- User edits: write local DB first (authoritative), then queue `UpdateMetadata` with
  `UserMetadata` and idempotency key `lib-user-{assetId}-{ts}`.
- Events: R1..R7 consumption rules of Step5 §4, enforced by `EventProcessor`
  (sequence cursor + processed-idempotency table; AssetMoved verified against local path;
  hash only updated from Computed status; PendingVerification assets flagged in UI).
- Tasks: `OrganizeTaskClient` creates `OrganizeLibrary` tasks to `wen.sound-cleaner`
  (never direct calls), tracks the full status model
  (待整理/已提交/执行中/部分成功/已完成/失败/等待用户/已取消/可恢复), and applies
  `TaskResult.Changes[]` — Cleaner's result is the source of truth for physical location.

## 8. UI structure (App)

```
MainWindow = [ Left: library/folder nav + favorites ]
           + [ Top: search bar + filter chips ]
           + [ Center: virtualized audio list (keyset paging, ~100 rows/page) ]
           + [ Right: detail/metadata panel (tabs: 信息 / 标签 / 历史) ]
           + [ Bottom: audition bar (transport, waveform, volume) ]
           + [ Status bar: Platform state + scan/task progress ]
```

Keyboard: Space = play/pause, ↑/↓ = move, Enter = audition, `/` = focus search,
`F` = favorite, `Ctrl+F` = search, `Delete` = remove from view (never deletes files).
All bulk operations must show a preview + explicit confirmation.

V7 additions：素材列表行首勾选框（与 ListView 选择双向同步，表头复选框 = 全选/全不选当前已加载行），
工具栏「⨍ 计算信息」（重算勾选/选中项的技术信息；未选中时补算当前音效库缺失项）与右键
「计算技术信息」共用 `MainViewModel.ComputeInfoAsync` → `ProbeComputeService`，进度与取消复用扫描状态栏通道。

## 9. Performance envelope (must hold; verified in Stage 7 with SYNTHETIC data)

- 300,000 indexed files: list page load < 300 ms, text search < 500 ms,
  filter switch < 200 ms, UI responsive (no full-table loads).
- Scan: ≥ 1,000 files/s incremental on SSD; batch DB writes (500-1000 rows/txn);
  cancel & resume; offline volume ⇒ `OfflineVolume` (never auto-missing).

## 10. Conventions

- Names: PascalCase types; `I`-prefixed interfaces; async suffix `Async`; private `_camel`.
- Strings: `string.Empty`, never `null` literals; interpolated strings preferred.
- Time: UTC everywhere (`TimeProvider` injectable); storage as INTEGER unix-ms.
- Every table write that matters also writes `operation_log` / `rename_history` /
  `task_projection` rows so the UI can always show "what happened, is it recoverable".
- Tests: naming `Method_Condition_Expectation`; synthetic fixtures marked `[Trait("Data","Synthetic")]`.
- Commits: conventional prefixes (feat/fix/docs/test/perf/refactor/build/ci).

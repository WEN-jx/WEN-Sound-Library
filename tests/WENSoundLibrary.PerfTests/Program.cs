using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Search;

namespace WENSoundLibrary.PerfTests;

/// <summary>
/// 合成数据规模基准（SYNTHETIC DATA ONLY）。
/// 结果只反映合成数据在给定规模下的索引/查询吞吐能力，不代表真实音效库表现。
/// 用法：PerfTests.exe [rows] [dbPath]
/// </summary>
internal static class Program
{
    private const string Marker = "SYNTHETIC";

    private static string CatId = "cat-1";

    private static async Task<int> Main(string[] args)
    {
        var rows = args.Length > 0 && int.TryParse(args[0], out var r) ? r : 100_000;
        var dbPath = args.Length > 1 ? args[1]
            : Path.Combine(Path.GetTempPath(), $"wensl-perf-{Marker.ToLowerInvariant()}-{rows:N0}.db");

        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }

        Console.WriteLine($"== WEN Sound Library PERF ({Marker} DATA, rows={rows:N0}) ==");
        Console.WriteLine($"db: {dbPath}");

        await using var db = await SqliteDatabase.OpenAsync(dbPath, null, CancellationToken.None);

        var sw = Stopwatch.StartNew();
        await SeedAsync(db, rows);
        sw.Stop();
        var sizeMb = new FileInfo(dbPath).Length / 1024.0 / 1024.0;
        Console.WriteLine($"seed: {rows:N0} rows in {sw.Elapsed.TotalSeconds:F1}s ({rows / sw.Elapsed.TotalSeconds:F0} rows/s), db={sizeMb:F1} MB");

        var search = new AudioSearchService(db);

        await BenchAsync("P1  name-asc first page (100)", search,
            new AudioSearchQuery(PageSize: 100));
        await BenchAsync("P2  page forward x10 (keyset)", search,
            new AudioSearchQuery(PageSize: 100), pages: 10);
        await BenchAsync("P3  text exact token", search,
            new AudioSearchQuery(Text: "sfx-000123", PageSize: 100));
        await BenchAsync("P4  text prefix broad (sfx*)", search,
            new AudioSearchQuery(Text: "sfx*", PageSize: 100));
        await BenchAsync("P5  filters format+duration+rate", search,
            new AudioSearchQuery(Formats: new[] { "wav" }, MinDurationMs: 2000, MaxDurationMs: 8000,
                SampleRates: new[] { 48000 }, PageSize: 100));
        await BenchAsync("P6  tag filter (1 tag)", search,
            new AudioSearchQuery(TagNames: new[] { "t000" }, PageSize: 100));
        await BenchAsync("P7  favorite only", search,
            new AudioSearchQuery(Favorite: true, PageSize: 100));
        await BenchAsync("P8  category + state + sort duration", search,
            new AudioSearchQuery(CategoryId: CatId, SortField: AudioSortField.DurationMs,
                Descending: true, PageSize: 100));
        await BenchAsync("P9  count(filter)", search,
            new AudioSearchQuery(Formats: new[] { "mp3" }, MinDurationMs: 1000), countOnly: true);
        await BenchAsync("P10 two-library scope", search,
            new AudioSearchQuery(LibraryIds: new[] { "lib-1", "lib-2" }, PageSize: 100));

        var facets = Stopwatch.StartNew();
        _ = await search.GetFacetsAsync(new AudioSearchQuery(), CancellationToken.None);
        facets.Stop();
        Console.WriteLine($"P11 facets (all): {facets.ElapsedMilliseconds} ms");

        Console.WriteLine($"== done ({MARKER_ONLY}) ==");
        return 0;
    }

    private const string MARKER_ONLY = "SYNTHETIC DATA RESULTS — NOT A REAL LIBRARY MEASUREMENT";

    private static async Task BenchAsync(string label, IAudioSearchService search, AudioSearchQuery q, int pages = 1, bool countOnly = false)
    {
        const int runs = 3;
        var samples = new List<long>();
        long observed = 0;
        for (var i = 0; i < runs; i++)
        {
            var sw = Stopwatch.StartNew();
            if (countOnly)
            {
                observed = await search.CountAsync(q, CancellationToken.None);
            }
            else
            {
                var cursor = q.Cursor;
                var current = q with { Cursor = cursor };
                for (var p = 0; p < pages; p++)
                {
                    var page = await search.SearchAsync(current, CancellationToken.None);
                    observed = page.ApproxTotal;
                    if (page.NextCursor is null)
                    {
                        break;
                    }

                    current = current with { Cursor = page.NextCursor };
                }
            }

            sw.Stop();
            samples.Add(sw.ElapsedMilliseconds);
        }

        samples.Sort();
        var med = samples[samples.Count / 2];
        Console.WriteLine($"{label,-42} p50={med,5} ms  max={samples[^1],5} ms  (n≈{observed:N0})");
    }

    private static async Task SeedAsync(SqliteDatabase db, int rows)
    {
        var conn = db.Connection;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var rand = new Random(20261013);
        // 扩展名与生产扫描一致：Path.GetExtension().ToLowerInvariant() → 带前导点。
        var exts = new[] { ".wav", ".wav", ".wav", ".mp3", ".mp3", ".aiff" };
        var rates = new[] { 44100, 48000, 48000, 96000 };
        var depths = new[] { 16, 16, 24, 32 };
        var cats = new[] { "Foley", "Ambience", "UI", "Weapons", "Nature" };
        var categoryIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using (var categoryCmd = conn.CreateCommand())
        {
            categoryCmd.CommandText = "SELECT name, id FROM categories";
            await using var reader = await categoryCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                categoryIds[reader.GetString(0)] = reader.GetString(1);
            }
        }

        await using (var tx = conn.BeginTransaction())
        {
            await ExecAsync(conn, tx, "INSERT INTO libraries (id,name,root_path,volume_id,is_removed,created_at_ms,updated_at_ms) VALUES " +
                "('lib-1','合成库 A','C:/sfx/a','C:',0,$t,$t)," +
                "('lib-2','合成库 B','D:/sfx/b','D:',0,$t,$t)," +
                "('lib-3','合成库 C','E:/sfx/c','E:',0,$t,$t)", ("$t", now));

            // 使用迁移种子的真实分类 ID，确保分类筛选的命中率有代表性。
            CatId = categoryIds["Foley"];

            for (var t = 0; t < 500; t++)
            {
                await ExecAsync(conn, tx,
                    "INSERT INTO tags (id,name,normalized_name,created_at_ms) VALUES ($i,$n,$l,$t)",
                    ("$i", $"tag-{t}"), ("$n", $"T{t:000}"), ("$l", $"t{t:000}"), ("$t", now));
            }

            await tx.CommitAsync();
        }

        long ftsRow = 0;
        for (var start = 0; start < rows; start += 500)
        {
            await using var tx = conn.BeginTransaction();
            for (var i = start; i < Math.Min(start + 500, rows); i++)
            {
                ftsRow++;
                var ext = exts[rand.Next(exts.Length)];
                var lib = $"lib-{(i % 3) + 1}";
                var cat = cats[rand.Next(cats.Length)];
                var catName = cat;
                var name = $"SFX_{catName}_{i:000000}{ext}";
                var path = $"X:/sfx/{catName}/{name}";
                var duration = rand.Next(100, 30_000);
                var rate = rates[rand.Next(rates.Length)];
                var depth = depths[rand.Next(depths.Length)];
                var favorite = rand.Next(100) < 15 ? 1 : 0;
                var id = $"af-{i:000000}";

                await ExecAsync(conn, tx,
                    "INSERT INTO audio_files (id,library_id,path,file_name,extension,file_size,modified_time_ms," +
                    "duration_ms,sample_rate,channels,bit_depth,bitrate,codec,probe_status,hash_status," +
                    "platform_sync_state,favorite,state,fts_rowid,first_seen_at_ms,updated_at_ms) VALUES " +
                    "($id,$lib,$path,$fn,$ext,$size,$mt,$dur,$rate,2,$depth,$br,'pcm',0,0,0,$fav,0,$fts,$fs,$up)",
                    ("$id", id), ("$lib", lib), ("$path", path), ("$fn", name), ("$ext", ext),
                    ("$size", rand.Next(50_000, 8_000_000)), ("$mt", now - rand.Next(0, 30_000_000)),
                    ("$dur", duration), ("$rate", rate), ("$depth", depth),
                    ("$br", rate * 2 * 16 / 1000), ("$fav", favorite), ("$fts", ftsRow), ("$fs", now), ("$up", now));

                var display = rand.Next(100) < 60 ? $"{catName} 音效 {i % 997:000}" : null;
                var desc = rand.Next(100) < 40 ? $"合成描述 {i}" : null;
                await ExecAsync(conn, tx,
                    "INSERT INTO file_user_meta (audio_file_id,display_name,category_id,description,notes,favorite,favorited_at_ms,updated_at_ms,source) VALUES " +
                    "($id,$dn,$cat,$d,NULL,$fav,$fs,$up,2)",
                    ("$id", id), ("$dn", (object?)display ?? DBNull.Value), ("$cat", categoryIds[catName]),
                    ("$d", (object?)desc ?? DBNull.Value), ("$fav", favorite), ("$fs", now), ("$up", now));

                var content = new StringBuilder(name.Length + 64);
                content.Append(name).Append(' ').Append(display).Append(' ').Append(desc);
                var tagCount = rand.Next(100) < 30 ? rand.Next(1, 4) : 0;
                for (var tg = 0; tg < tagCount; tg++)
                {
                    var tagId = $"tag-{rand.Next(500)}";
                    await ExecAsync(conn, tx,
                        "INSERT OR IGNORE INTO file_tags (audio_file_id,tag_id,source,created_at_ms) VALUES ($id,$tg,2,$t)",
                        ("$id", id), ("$tg", tagId), ("$t", now));
                    content.Append(' ').Append($"T{int.Parse(tagId[4..], CultureInfo.InvariantCulture):000}");
                }

                await ExecAsync(conn, tx,
                    "INSERT INTO files_fts (rowid,file_id,content) VALUES ($fts,$id,$c)",
                    ("$fts", ftsRow), ("$id", id), ("$c", content.ToString().ToLowerInvariant()));

                if (i % 5000 == 0)
                {
                    Console.WriteLine($"  ... seeded {i:N0}");
                }
            }

            await tx.CommitAsync();
        }

        await ExecAsync(conn, null, "PRAGMA optimize");
        Console.WriteLine("  index optimize done");
    }

    private static async Task ExecAsync(SqliteConnection conn, SqliteTransaction? tx, string sql, params (string, object)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (k, v) in parameters)
        {
            cmd.Parameters.AddWithValue(k, v);
        }

        await cmd.ExecuteNonQueryAsync();
    }
}

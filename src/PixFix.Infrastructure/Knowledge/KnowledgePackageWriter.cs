using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using PixFix.Infrastructure.Backup;
using PixFix.Infrastructure.Data;
using PixFix.Infrastructure.Legacy;

namespace PixFix.Infrastructure.Knowledge;

/// <summary>Ergebnis eines erstellten Wissenspakets.</summary>
public sealed record KnowledgePackageResult(string File, int EntryCount, int FileCount, long Length);

/// <summary>
/// Wissenspaket (SPEC F18): ausgewählte Einträge der Wissensdatenbank mit ihren Bildern zum Weitergeben an Kollegen.
/// Aufbau wie eine Sicherung 4.0 (Datenbank-Snapshot, Dateien der Ablage, Manifest mit Länge und SHA-256), die Datenbank
/// enthält aber nur die Wissenseinträge – keine Anrufe, Vorlagen, Schreibbereiche, Einstellungen und keinen Papierkorb.
/// </summary>
public sealed class KnowledgePackageWriter(AppPaths paths, PixFixDatabase database, TimeProvider? timeProvider = null)
{
    public const string Extension = ".pixfix-wissen";

    /// <summary>Nur diese Tabellen behalten ihren Inhalt; alle anderen werden im Snapshot geleert.</summary>
    private static readonly HashSet<string> KeptTables = new(StringComparer.Ordinal)
    {
        "knowledge_sections", "knowledge_entries", "knowledge_entry_images", "assets", "copy_actions",
    };

    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;

    /// <remarks>Abbrechen über <paramref name="cancellationToken"/> löscht die halbfertige Datei.</remarks>
    public KnowledgePackageResult Create(
        string targetFile,
        IReadOnlyCollection<string> entryIds,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFile);
        ArgumentNullException.ThrowIfNull(entryIds);
        if (entryIds.Count == 0)
        {
            throw new BackupException("Es ist kein Eintrag ausgewählt.");
        }

        var target = Path.GetFullPath(targetFile);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var partial = target + ".partial";
        var work = Path.Combine(paths.CacheDirectory, "knowledge-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            progress?.Report(new ImportProgress(2, "Einträge werden zusammengestellt …"));
            var snapshot = Path.Combine(work, BackupManifest.DatabaseEntry);
            using (var db = database.Open())
            {
                db.Execute("VACUUM INTO $path;", null, ("$path", snapshot));
            }

            var (schemaVersion, counts, assets) = Reduce(snapshot, entryIds);
            BackupWriter.TryDelete(partial);

            var files = new List<BackupFileEntry>();
            using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
            {
                files.Add(BackupWriter.AddFile(zip, snapshot, BackupManifest.DatabaseEntry, CompressionLevel.Optimal));
                var done = 0;
                foreach (var relative in assets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var source = Path.Combine(paths.DataDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(source))
                    {
                        throw new BackupException($"Die Datei „{relative}“ fehlt im Datenordner. Bitte „Datenbestand prüfen“ ausführen.");
                    }

                    files.Add(BackupWriter.AddFile(zip, source, relative, CompressionLevel.Fastest));
                    done++;
                    progress?.Report(new ImportProgress(5 + (int)(80L * done / Math.Max(1, assets.Count)), $"Bilder werden gepackt ({done} von {assets.Count}) …"));
                }

                var manifest = new BackupManifest(
                    BackupManifest.PackageFormatName,
                    BackupManifest.CurrentVersion,
                    time.GetUtcNow(),
                    BackupWriter.ProgramVersion,
                    schemaVersion,
                    counts,
                    files);
                var entry = zip.CreateEntry(BackupManifest.FileName, CompressionLevel.Optimal);
                using var stream = entry.Open();
                JsonSerializer.Serialize(stream, manifest, BackupArchive.JsonOptions);
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new ImportProgress(90, "Wissenspaket wird geprüft …"));
            BackupArchive.Verify(partial);
            File.Move(partial, target, overwrite: true);
            progress?.Report(new ImportProgress(100, "Wissenspaket erstellt."));
            return new KnowledgePackageResult(target, (int)counts["knowledge_entries"], files.Count, new FileInfo(target).Length);
        }
        catch
        {
            BackupWriter.TryDelete(partial);
            throw;
        }
        finally
        {
            BackupWriter.TryDeleteDirectory(work);
        }
    }

    /// <summary>
    /// Snapshot auf die ausgewählten Einträge verkleinern: alles andere löschen, persönliche Zustände zurücksetzen und
    /// nur die Dateien behalten, die diese Einträge verwenden. Liefert Schemaversion, Anzahlen und die Dateien.
    /// </summary>
    private static (int SchemaVersion, Dictionary<string, long> Counts, List<string> Assets) Reduce(string snapshot, IReadOnlyCollection<string> entryIds)
    {
        using var db = BackupWriter.OpenUnpooled(snapshot);
        var schemaVersion = PixFixDatabase.GetSchemaVersion(db);
        using (var tx = db.BeginTransaction())
        {
            db.Execute("CREATE TEMP TABLE keep_entries(id TEXT PRIMARY KEY);", tx);
            foreach (var id in entryIds.Distinct(StringComparer.Ordinal))
            {
                db.Execute("INSERT INTO keep_entries(id) VALUES($id);", tx, ("$id", id));
            }

            foreach (var table in ReadTableNames(db, tx).Where(t => !KeptTables.Contains(t)))
            {
                db.Execute("DELETE FROM \"" + table.Replace("\"", "\"\"", StringComparison.Ordinal) + "\";", tx);
            }

            db.Execute("DELETE FROM knowledge_entries WHERE id NOT IN (SELECT id FROM keep_entries);", tx);
            db.Execute("DELETE FROM knowledge_entry_images WHERE entry_id NOT IN (SELECT id FROM knowledge_entries);", tx);
            db.Execute("DELETE FROM copy_actions WHERE owner_kind <> 'knowledge' OR owner_id NOT IN (SELECT id FROM knowledge_entries);", tx);
            db.Execute("DELETE FROM knowledge_sections WHERE id NOT IN (SELECT section_id FROM knowledge_entries);", tx);
            db.Execute(
                """
                DELETE FROM assets WHERE id NOT IN (
                    SELECT asset_id FROM knowledge_entry_images
                    UNION SELECT content_asset_id FROM knowledge_entries WHERE content_asset_id IS NOT NULL);
                """,
                tx);

            // Persönliches bleibt beim Absender: Favorit, Schutz und die Herkunft seiner eigenen Übernahmen.
            db.Execute("UPDATE knowledge_entries SET is_favorite = 0, is_protected = 0, origin = '', origin_utc = NULL;", tx);
            db.Execute("DROP TABLE keep_entries;", tx);
            tx.Commit();
        }

        var counts = new Dictionary<string, long>
        {
            ["knowledge_entries"] = db.Count("knowledge_entries"),
            ["knowledge_entry_images"] = db.Count("knowledge_entry_images"),
            ["assets"] = db.Count("assets"),
        };
        if (counts["knowledge_entries"] == 0)
        {
            throw new BackupException("Keiner der ausgewählten Einträge ist noch vorhanden.");
        }

        var assets = new List<string>();
        using (var command = SqliteExtensions.Create(db, "SELECT relative_path FROM assets ORDER BY relative_path;", null))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                assets.Add(BackupArchive.SafeRelativePath(reader.GetString(0)));
            }
        }

        db.Execute("VACUUM;");
        return (schemaVersion, counts, assets);
    }

    private static List<string> ReadTableNames(Microsoft.Data.Sqlite.SqliteConnection db, Microsoft.Data.Sqlite.SqliteTransaction tx)
    {
        var names = new List<string>();
        using var command = SqliteExtensions.Create(db, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';", tx);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    /// <summary>Vorschlag für den Dateinamen eines neuen Pakets.</summary>
    public static string DefaultFileName(DateTimeOffset localNow) =>
        "Wissen-" + localNow.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture) + Extension;
}

using System.Globalization;
using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using PixFix.Core.Knowledge;
using PixFix.Infrastructure.Assets;
using PixFix.Infrastructure.Backup;
using PixFix.Infrastructure.Data;
using PixFix.Infrastructure.Legacy;

namespace PixFix.Infrastructure.Knowledge;

/// <summary>Verhältnis eines Eintrags der Quelle zum eigenen Bestand.</summary>
public enum KnowledgeImportState
{
    /// <summary>Diese Id gibt es im eigenen Bestand nicht.</summary>
    New,

    /// <summary>Gleiche Id, gleicher Inhalt – nichts zu tun.</summary>
    Same,

    /// <summary>Gleiche Id, anderer Inhalt – der Nutzer entscheidet.</summary>
    Different,
}

/// <summary>Was mit einem Eintrag der Quelle geschehen soll.</summary>
public enum KnowledgeImportChoice
{
    /// <summary>Nicht übernehmen.</summary>
    Skip,

    /// <summary>Neuen Eintrag übernehmen (nur bei <see cref="KnowledgeImportState.New"/>).</summary>
    Take,

    /// <summary>Als zusätzlichen Eintrag mit neuer Id übernehmen (bei <see cref="KnowledgeImportState.Different"/>).</summary>
    Copy,

    /// <summary>Den eigenen Eintrag ersetzen; er wandert in den Papierkorb (bei <see cref="KnowledgeImportState.Different"/>).</summary>
    Replace,
}

/// <summary>Ein Eintrag der Quelle in der Auswahl.</summary>
public sealed record KnowledgeImportCandidate(
    string Id,
    string Title,
    string SectionName,
    bool IsArchived,
    int ImageCount,
    KnowledgeImportState State,
    bool LocalIsProtected);

/// <summary>Geprüfte Quelle mit ihren Einträgen.</summary>
public sealed record KnowledgeImportPreview(string File, string KindText, string Created, IReadOnlyList<KnowledgeImportCandidate> Candidates);

/// <summary>Ergebnis einer Übernahme.</summary>
public sealed record KnowledgeImportResult(
    int Taken,
    int Copied,
    int Replaced,
    int Skipped,
    int NewSections,
    int NewFiles,
    string? SafetyBackup,
    IReadOnlyList<string> Warnings)
{
    public int Total => Taken + Copied + Replaced;

    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine(Total == 0 ? "Es wurde nichts übernommen." : "Wissen übernommen.");
        text.AppendLine(CultureInfo.CurrentCulture, $"Neu übernommen:      {Taken}");
        text.AppendLine(CultureInfo.CurrentCulture, $"Als Kopie angelegt:  {Copied}");
        text.AppendLine(CultureInfo.CurrentCulture, $"Eigene ersetzt:      {Replaced}");
        text.AppendLine(CultureInfo.CurrentCulture, $"Übersprungen:        {Skipped}");
        text.AppendLine(CultureInfo.CurrentCulture, $"Neue Abschnitte:     {NewSections}");
        text.AppendLine(CultureInfo.CurrentCulture, $"Neue Bilder/Dateien: {NewFiles}");
        if (SafetyBackup is not null)
        {
            text.AppendLine().AppendLine("Der vorherige Stand wurde gesichert:").AppendLine(SafetyBackup);
        }

        foreach (var warning in Warnings)
        {
            text.AppendLine().AppendLine("Hinweis: " + warning);
        }

        return text.ToString();
    }
}

/// <summary>
/// Wissen eines Kollegen in den eigenen Bestand übernehmen (SPEC F18). Quelle ist ein Wissenspaket oder eine Sicherung
/// 4.0; gelesen wird daraus nur die Wissensdatenbank. Anders als die Wiederherstellung ersetzt das nichts, sondern ergänzt:
/// vorhandene Einträge bleiben, gleiche Ids mit anderem Inhalt werden nie stillschweigend überschrieben. Die Übernahme läuft
/// in einer Transaktion; vorher wird der eigene Stand gesichert.
/// </summary>
public sealed class KnowledgeImporter(
    AppPaths paths,
    PixFixDatabase database,
    AssetStore assets,
    BackupWriter writer,
    TimeProvider? timeProvider = null)
{
    /// <summary>Längste Herkunftsangabe am Eintrag.</summary>
    public const int MaxOriginLength = 60;

    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;

    /// <summary>Quelle vollständig prüfen (jede Datei gegen ihre Prüfsumme) und ihre Einträge mit dem eigenen Bestand vergleichen.</summary>
    public KnowledgeImportPreview Inspect(string archiveFile, IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archiveFile);
        progress?.Report(new ImportProgress(1, "Datei wird geprüft …"));
        var info = BackupArchive.Verify(
            archiveFile,
            new SyncProgress<(int Done, int Total)>(p =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new ImportProgress(1 + (80 * p.Done / Math.Max(1, p.Total)), $"Datei wird geprüft ({p.Done} von {p.Total}) …"));
            }));

        return WithSource(archiveFile, (_, _, source) =>
        {
            progress?.Report(new ImportProgress(90, "Einträge werden verglichen …"));
            var entries = ReadEntries(source);
            using var local = database.Open();
            var candidates = entries
                .Select(e =>
                {
                    var mine = ReadLocal(local, null, e.Id);
                    var state = mine is null
                        ? KnowledgeImportState.New
                        : mine.Value.Fingerprint == e.Fingerprint ? KnowledgeImportState.Same : KnowledgeImportState.Different;
                    return new KnowledgeImportCandidate(e.Id, e.Title, e.SectionName, e.IsArchived, e.Images.Count, state, mine?.IsProtected ?? false);
                })
                .ToList();
            progress?.Report(new ImportProgress(100, "Geprüft."));
            return new KnowledgeImportPreview(archiveFile, info.KindText, info.Created, candidates);
        });
    }

    /// <summary>Die gewählten Einträge übernehmen. Einträge ohne Wahl werden übersprungen.</summary>
    /// <param name="choices">Wahl je Eintrags-Id der Quelle.</param>
    /// <param name="origin">Herkunft (Name oder Kürzel des Kollegen); wird am Eintrag gespeichert.</param>
    /// <param name="safetyFolder">Ordner für die Sicherung des eigenen Stands vor der Übernahme.</param>
    public KnowledgeImportResult Import(
        string archiveFile,
        IReadOnlyDictionary<string, KnowledgeImportChoice> choices,
        string origin,
        string safetyFolder,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archiveFile);
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentException.ThrowIfNullOrWhiteSpace(safetyFolder);
        origin = CleanOrigin(origin);

        return WithSource(archiveFile, (zip, info, source) =>
        {
            progress?.Report(new ImportProgress(5, "Auswahl wird vorbereitet …"));
            var wanted = ReadEntries(source)
                .Select(e => (Entry: e, Choice: choices.TryGetValue(e.Id, out var choice) ? choice : KnowledgeImportChoice.Skip))
                .ToList();
            var selected = wanted.Where(w => w.Choice != KnowledgeImportChoice.Skip).ToList();
            var skipped = wanted.Count - selected.Count;
            if (selected.Count == 0)
            {
                return new KnowledgeImportResult(0, 0, 0, skipped, 0, 0, null, []);
            }

            var sourceAssets = ReadAssets(source);
            var needed = selected
                .SelectMany(s => s.Entry.Images.Select(i => i.AssetId).Append(s.Entry.ContentAssetId))
                .Where(id => !string.IsNullOrEmpty(id))
                .Select(id => id!)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            foreach (var id in needed.Where(id => !sourceAssets.ContainsKey(id)))
            {
                throw new BackupException($"Die Quelle ist unvollständig: Die Datei {id} fehlt in ihrem Verzeichnis.");
            }

            var missing = FilterMissingLocally(needed, sourceAssets);
            var extracted = ExtractAssets(zip, info, missing.Select(id => sourceAssets[id]).ToList(), source.WorkDirectory, progress, cancellationToken);

            var safety = SafetyBackup(safetyFolder, progress, cancellationToken);

            progress?.Report(new ImportProgress(80, "Einträge werden übernommen …"));
            var started = time.GetUtcNow();
            var warnings = new List<string>();
            int taken = 0, copied = 0, replaced = 0, newSections = 0;
            using var db = database.Open();
            using var tx = db.BeginTransaction();

            foreach (var id in missing)
            {
                var stored = assets.Import(extracted[id], db, tx, started);
                if (!string.Equals(stored.Id, id, StringComparison.Ordinal))
                {
                    throw new BackupException($"Die Datei „{sourceAssets[id].RelativePath}“ passt nicht zu ihrer Kennung.");
                }

                db.Execute("UPDATE assets SET original_name = $name WHERE id = $id;", tx, ("$id", id), ("$name", sourceAssets[id].OriginalName));
            }

            foreach (var (entry, choice) in selected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var mine = ReadLocal(db, tx, entry.Id);
                var targetId = entry.Id;
                var title = entry.Title;
                switch (choice)
                {
                    case KnowledgeImportChoice.Take when mine is null:
                        taken++;
                        break;
                    case KnowledgeImportChoice.Copy:
                        targetId = Guid.NewGuid().ToString("N");
                        title = entry.Title + (origin.Length > 0 ? $" (von {origin})" : " (Kopie)");
                        copied++;
                        break;
                    case KnowledgeImportChoice.Replace when mine is { IsProtected: false }:
                        KnowledgeRepository.TrashEntry(db, tx, entry.Id, started);
                        replaced++;
                        break;
                    case KnowledgeImportChoice.Replace when mine is null:
                        taken++;
                        break;
                    case KnowledgeImportChoice.Replace:
                        warnings.Add($"„{entry.Title}“ wurde nicht ersetzt, weil der eigene Eintrag geschützt ist.");
                        skipped++;
                        continue;
                    default:
                        // „Übernehmen“ für eine Id, die es inzwischen gibt: nie überschreiben.
                        warnings.Add($"„{entry.Title}“ wurde übersprungen, weil es den Eintrag im eigenen Bestand schon gibt.");
                        skipped++;
                        continue;
                }

                var (sectionId, created) = GetOrCreateSection(db, tx, entry.SectionName);
                newSections += created ? 1 : 0;
                InsertEntry(db, tx, entry, targetId, title, sectionId, origin, started);
            }

            var result = new KnowledgeImportResult(taken, copied, replaced, skipped, newSections, missing.Count, safety, warnings);
            db.Execute(
                "INSERT INTO import_log(source, started_utc, finished_utc, succeeded, report) VALUES($source, $start, $end, 1, $report);",
                tx,
                ("$source", "Wissen: " + Path.GetFileName(archiveFile)),
                ("$start", started.ToDb()),
                ("$end", time.GetUtcNow().ToDb()),
                ("$report", result.ToText()));

            // Letzte Gelegenheit zum Abbrechen – bis hierhin ist der eigene Bestand unverändert.
            cancellationToken.ThrowIfCancellationRequested();
            tx.Commit();
            progress?.Report(new ImportProgress(100, "Wissen übernommen."));
            return result;
        });
    }

    /// <summary>Herkunftsangabe säubern: einzeilig, ohne Steuerzeichen, begrenzte Länge.</summary>
    public static string CleanOrigin(string? origin)
    {
        // Steuerzeichen (Tab, Zeilenumbruch) wie Leerzeichen behandeln, mehrere Leerzeichen zu einem zusammenziehen.
        var text = string.Join(' ', new string((origin ?? string.Empty).Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return text.Length > MaxOriginLength ? text[..MaxOriginLength].TrimEnd() : text;
    }

    // ------------------------------------------------------------------ Quelle

    private sealed record Source(SqliteConnection Connection, string WorkDirectory);

    private sealed record SourceImage(string AssetId, string? LegacyPath, string OcrText);

    private sealed record SourceAsset(string Id, string RelativePath, string? OriginalName);

    private sealed record SourceEntry(
        string Id,
        string Title,
        string SectionName,
        string Tags,
        string OcrText,
        string PlainText,
        string ContentFormat,
        string? Content,
        string? ContentAssetId,
        bool IsArchived,
        string CreatedUtc,
        string UpdatedUtc,
        List<SourceImage> Images,
        List<(string Text, int Occurrence)> CopyActions)
    {
        public string Fingerprint => KnowledgeFingerprint.Compute(Title, Tags, ContentFormat, Content, ContentAssetId, Images.Select(i => i.AssetId));
    }

    /// <summary>
    /// Datenbank der Quelle in einen Arbeitsordner entpacken (gegen ihre Prüfsumme geprüft), prüfen und auf das aktuelle Schema
    /// bringen – nur die Kopie, die Quelldatei wird nie verändert. Der Arbeitsordner wird danach gelöscht.
    /// </summary>
    private T WithSource<T>(string archiveFile, Func<ZipArchive, BackupInfo, Source, T> work)
    {
        var workDirectory = Path.Combine(paths.CacheDirectory, "knowledge-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDirectory);
        try
        {
            using var zip = BackupArchive.OpenZip(archiveFile);
            var info = BackupArchive.ReadInfo(zip, archiveFile);
            if (info.Kind is BackupKind.Legacy21 or BackupKind.Legacy30)
            {
                throw new BackupException(
                    "Aus einer Sicherung von PixFix 69 lässt sich Wissen nicht einzeln übernehmen. Bitte ein Wissenspaket oder eine Sicherung des neuen PixFix verwenden.");
            }

            var databaseFile = Path.Combine(workDirectory, BackupManifest.DatabaseEntry);
            BackupArchive.ExtractVerified(
                zip,
                info.Files.Where(f => f.Path == BackupManifest.DatabaseEntry).ToList(),
                workDirectory,
                _ => databaseFile);

            using var connection = BackupWriter.OpenUnpooled(databaseFile);
            if (connection.Scalar("PRAGMA integrity_check;") as string != "ok")
            {
                throw new BackupException("Die Datenbank in der Datei ist beschädigt (integrity_check).");
            }

            var version = PixFixDatabase.GetSchemaVersion(connection);
            if (version > PixFixDatabase.LatestSchemaVersion)
            {
                throw new BackupException("Die Datei stammt aus einer neueren PixFix-Version. Bitte zuerst PixFix aktualisieren.");
            }

            if (version == 0)
            {
                throw new BackupException("Die Datei enthält keine PixFix-Datenbank.");
            }

            PixFixDatabase.Migrate(connection);
            return work(zip, info, new Source(connection, workDirectory));
        }
        finally
        {
            BackupWriter.TryDeleteDirectory(workDirectory);
        }
    }

    private static List<SourceEntry> ReadEntries(Source source)
    {
        var db = source.Connection;
        var entries = new List<SourceEntry>();
        using (var command = SqliteExtensions.Create(
            db,
            """
            SELECT e.id, e.title, s.name AS section_name, e.tags, e.ocr_text, e.plain_text, e.content_format, e.content,
                   e.content_asset_id, e.is_archived, e.created_utc, e.updated_utc
            FROM knowledge_entries e JOIN knowledge_sections s ON s.id = e.section_id
            ORDER BY s.sort_order, s.name, e.sort_order, e.title;
            """,
            null))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                entries.Add(new SourceEntry(
                    reader.GetText("id"),
                    reader.GetText("title"),
                    reader.GetText("section_name"),
                    reader.GetText("tags"),
                    reader.GetText("ocr_text"),
                    reader.GetText("plain_text"),
                    reader.GetText("content_format"),
                    NullIfEmpty(reader.GetText("content")),
                    NullIfEmpty(reader.GetText("content_asset_id")),
                    reader.GetFlag("is_archived"),
                    reader.GetText("created_utc"),
                    reader.GetText("updated_utc"),
                    [],
                    []));
            }
        }

        var byId = entries.Where(e => e.Id.Length > 0).GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        using (var command = SqliteExtensions.Create(
            db, "SELECT entry_id, asset_id, legacy_path, ocr_text FROM knowledge_entry_images ORDER BY entry_id, ordinal;", null))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (byId.TryGetValue(reader.GetText("entry_id"), out var entry))
                {
                    entry.Images.Add(new SourceImage(reader.GetText("asset_id"), NullIfEmpty(reader.GetText("legacy_path")), reader.GetText("ocr_text")));
                }
            }
        }

        using (var command = SqliteExtensions.Create(
            db, "SELECT owner_id, text, occurrence FROM copy_actions WHERE owner_kind = 'knowledge' ORDER BY owner_id, ordinal;", null))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (byId.TryGetValue(reader.GetText("owner_id"), out var entry))
                {
                    entry.CopyActions.Add((reader.GetText("text"), (int)reader.GetInteger("occurrence")));
                }
            }
        }

        return [.. byId.Values];
    }

    private static Dictionary<string, SourceAsset> ReadAssets(Source source)
    {
        var result = new Dictionary<string, SourceAsset>(StringComparer.Ordinal);
        using var command = SqliteExtensions.Create(source.Connection, "SELECT id, relative_path, original_name FROM assets;", null);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var relative = BackupArchive.SafeRelativePath(reader.GetText("relative_path"));
            if (!relative.StartsWith(BackupManifest.AssetsPrefix, StringComparison.Ordinal))
            {
                throw new BackupException($"Unerwartete Datei in der Quelle: {relative}");
            }

            result[reader.GetText("id")] = new SourceAsset(reader.GetText("id"), relative, NullIfEmpty(reader.GetText("original_name")));
        }

        return result;
    }

    /// <summary>Dateien, die im eigenen Bestand fehlen (nicht verzeichnet oder Datei nicht vorhanden).</summary>
    private List<string> FilterMissingLocally(List<string> needed, Dictionary<string, SourceAsset> sourceAssets)
    {
        using var db = database.Open();
        return needed
            .Where(id => db.Scalar("SELECT relative_path FROM assets WHERE id = $id;", null, ("$id", id)) is not string relative
                || !File.Exists(assets.GetFullPath(relative)))
            .Where(sourceAssets.ContainsKey)
            .ToList();
    }

    /// <summary>Entpackt die fehlenden Dateien in den Arbeitsordner; jede wird gegen Länge und SHA-256 des Manifests geprüft.</summary>
    private static Dictionary<string, string> ExtractAssets(
        ZipArchive zip,
        BackupInfo info,
        List<SourceAsset> wanted,
        string workDirectory,
        IProgress<ImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        var manifest = info.Files.ToDictionary(f => BackupArchive.SafeRelativePath(f.Path), f => f, StringComparer.Ordinal);
        var files = new List<BackupFileEntry>();
        foreach (var asset in wanted)
        {
            files.Add(manifest.TryGetValue(asset.RelativePath, out var file)
                ? file
                : throw new BackupException($"Die Datei „{asset.RelativePath}“ fehlt in der Quelle."));
        }

        BackupArchive.ExtractVerified(
            zip,
            files,
            workDirectory,
            relative => Path.Combine(workDirectory, relative.Replace('/', Path.DirectorySeparatorChar)),
            (done, total) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new ImportProgress(10 + (50 * done / Math.Max(1, total)), $"Bilder werden geprüft und entpackt ({done} von {total}) …"));
            });
        return wanted.ToDictionary(a => a.Id, a => Path.Combine(workDirectory, a.RelativePath.Replace('/', Path.DirectorySeparatorChar)), StringComparer.Ordinal);
    }

    // ------------------------------------------------------------------ Eigener Bestand

    private static (string Fingerprint, bool IsProtected)? ReadLocal(SqliteConnection db, SqliteTransaction? tx, string entryId)
    {
        string title, tags, format;
        string? content, contentAsset;
        bool isProtected;
        using (var command = SqliteExtensions.Create(
            db, "SELECT title, tags, content_format, content, content_asset_id, is_protected FROM knowledge_entries WHERE id = $id;", tx, ("$id", entryId)))
        using (var reader = command.ExecuteReader())
        {
            if (!reader.Read())
            {
                return null;
            }

            title = reader.GetText("title");
            tags = reader.GetText("tags");
            format = reader.GetText("content_format");
            content = NullIfEmpty(reader.GetText("content"));
            contentAsset = NullIfEmpty(reader.GetText("content_asset_id"));
            isProtected = reader.GetFlag("is_protected");
        }

        var images = new List<string>();
        using (var command = SqliteExtensions.Create(
            db, "SELECT asset_id FROM knowledge_entry_images WHERE entry_id = $id ORDER BY ordinal;", tx, ("$id", entryId)))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                images.Add(reader.GetText("asset_id"));
            }
        }

        return (KnowledgeFingerprint.Compute(title, tags, format, content, contentAsset, images), isProtected);
    }

    /// <summary>Abschnitt über den Namen finden (ohne Groß-/Kleinschreibung) oder am Ende anlegen.</summary>
    private static (string Id, bool Created) GetOrCreateSection(SqliteConnection db, SqliteTransaction tx, string sectionName)
    {
        var name = string.IsNullOrWhiteSpace(sectionName) ? KnowledgeRepository.DefaultSection : sectionName.Trim();
        if (db.Scalar("SELECT id FROM knowledge_sections WHERE name = $name COLLATE NOCASE ORDER BY sort_order LIMIT 1;", tx, ("$name", name)) is string id)
        {
            return (id, false);
        }

        id = Guid.NewGuid().ToString("N");
        var order = Convert.ToInt32(db.Scalar("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM knowledge_sections;", tx), CultureInfo.InvariantCulture);
        db.Execute("INSERT INTO knowledge_sections(id, name, sort_order) VALUES($id, $name, $order);", tx, ("$id", id), ("$name", name), ("$order", order));
        return (id, true);
    }

    /// <summary>
    /// Eintrag hinten im Abschnitt anlegen. Persönliche Zustände des Kollegen (Favorit, Geschützt, Archiviert, Reihenfolge)
    /// werden nicht übernommen; Bild, OCR-Text und Inhalt bleiben zusammen (SPEC F1).
    /// </summary>
    private static void InsertEntry(
        SqliteConnection db,
        SqliteTransaction tx,
        SourceEntry entry,
        string id,
        string title,
        string sectionId,
        string origin,
        DateTimeOffset now)
    {
        var order = Convert.ToInt32(
            db.Scalar("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM knowledge_entries WHERE section_id = $s;", tx, ("$s", sectionId)),
            CultureInfo.InvariantCulture);
        db.Execute(
            """
            INSERT INTO knowledge_entries(id, section_id, title, tags, ocr_text, plain_text, content_format, content, content_asset_id,
                sort_order, is_favorite, is_protected, is_archived, created_utc, updated_utc, origin, origin_utc)
            VALUES($id, $section, $title, $tags, $ocr, $plain, $format, $content, $asset, $order, 0, 0, 0, $created, $updated, $origin, $now);
            """,
            tx,
            ("$id", id),
            ("$section", sectionId),
            ("$title", string.IsNullOrWhiteSpace(title) ? "Ohne Titel" : title.Trim()),
            ("$tags", entry.Tags),
            ("$ocr", entry.OcrText),
            ("$plain", entry.PlainText),
            ("$format", entry.ContentFormat),
            ("$content", entry.Content),
            ("$asset", entry.ContentAssetId),
            ("$order", order),
            ("$created", entry.CreatedUtc.Length > 0 ? entry.CreatedUtc : now.ToDb()),
            ("$updated", entry.UpdatedUtc.Length > 0 ? entry.UpdatedUtc : now.ToDb()),
            ("$origin", origin),
            ("$now", now.ToDb()));

        for (var i = 0; i < entry.Images.Count; i++)
        {
            db.Execute(
                """
                INSERT INTO knowledge_entry_images(entry_id, ordinal, asset_id, is_primary, legacy_path, ocr_text)
                VALUES($entry, $ordinal, $asset, $primary, $legacy, $ocr);
                """,
                tx,
                ("$entry", id),
                ("$ordinal", i),
                ("$asset", entry.Images[i].AssetId),
                ("$primary", (i == 0).ToDb()),
                ("$legacy", entry.Images[i].LegacyPath),
                ("$ocr", entry.Images[i].OcrText));
        }

        for (var i = 0; i < entry.CopyActions.Count; i++)
        {
            db.Execute(
                "INSERT INTO copy_actions(owner_kind, owner_id, ordinal, text, occurrence) VALUES('knowledge', $id, $ordinal, $text, $occ);",
                tx,
                ("$id", id),
                ("$ordinal", i),
                ("$text", entry.CopyActions[i].Text),
                ("$occ", Math.Max(0, entry.CopyActions[i].Occurrence)));
        }
    }

    /// <summary>Sicherung des eigenen Stands vor der Übernahme (nur wenn Daten vorhanden sind); liefert die Datei.</summary>
    private string? SafetyBackup(string safetyFolder, IProgress<ImportProgress>? progress, CancellationToken cancellationToken)
    {
        using (var db = database.Open())
        {
            if (PixFixDatabase.HasNoUserData(db))
            {
                return null;
            }
        }

        progress?.Report(new ImportProgress(65, "Eigener Stand wird vorher gesichert …"));
        var stamp = time.GetLocalNow().ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
        return writer.Create(Path.Combine(safetyFolder, $"Vor-Wissensuebernahme-{stamp}.pixfix"), null, cancellationToken).File;
    }

    private static string? NullIfEmpty(string value) => value.Length > 0 ? value : null;

    /// <summary>Synchroner Fortschritt (<see cref="Progress{T}"/> würde auf den Thread-Pool umleiten).</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

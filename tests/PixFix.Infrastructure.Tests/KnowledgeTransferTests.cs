using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PixFix.Core.Common;
using PixFix.Infrastructure.Assets;
using PixFix.Infrastructure.Backup;
using PixFix.Infrastructure.Calls;
using PixFix.Infrastructure.Data;
using PixFix.Infrastructure.Knowledge;

namespace PixFix.Infrastructure.Tests;

/// <summary>Wissenspaket und Übernahme in den eigenen Bestand (SPEC F18) – zwei Arbeitsplätze mit getrennten Datenordnern.</summary>
public sealed class KnowledgeTransferTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "pixfix-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Station sender;
    private readonly Station receiver;

    public KnowledgeTransferTests()
    {
        sender = new Station(Path.Combine(root, "absender"));
        receiver = new Station(Path.Combine(root, "empfaenger"));
    }

    private string Package => Path.Combine(root, "austausch", "wissen" + KnowledgePackageWriter.Extension);

    private string SafetyFolder => Path.Combine(root, "sicherungen");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Ein Arbeitsplatz: eigener Datenordner mit Datenbank, Ablage und den Diensten für Export und Übernahme.</summary>
    private sealed class Station
    {
        public Station(string folder)
        {
            Paths = new AppPaths(folder);
            Paths.EnsureCreated();
            Database = new PixFixDatabase(Paths);
            Database.Migrate();
            var assets = new AssetStore(Paths);
            Repository = new KnowledgeRepository(Database, assets);
            Writer = new BackupWriter(Paths, Database);
            Packages = new KnowledgePackageWriter(Paths, Database);
            Importer = new KnowledgeImporter(Paths, Database, assets, Writer);
            Restore = new RestoreService(Paths, Writer, TimeZoneInfo.Utc);
        }

        public AppPaths Paths { get; }

        public PixFixDatabase Database { get; }

        public KnowledgeRepository Repository { get; }

        public BackupWriter Writer { get; }

        public KnowledgePackageWriter Packages { get; }

        public KnowledgeImporter Importer { get; }

        public RestoreService Restore { get; }

        /// <summary>Eintrag mit einem Bild (Inhalt aus <paramref name="imageSeed"/>), OCR-Text und einem Kopier-Button.</summary>
        public string AddEntry(string section, string title, byte imageSeed, string text = "Lösung")
        {
            var id = Repository.CreateEntry(section, title);
            var image = Repository.StoreImage([1, 2, 3, imageSeed], ".png");
            Repository.SaveContent(id, new KnowledgeContentUpdate("<FlowDocument>" + text + "</FlowDocument>", text, [image]));
            Repository.AddImageOcr(id, image, "Fehlertext " + imageSeed);
            Repository.AddCopyAction(id, new CopyAction("kopier mich", 0));
            return id;
        }

        public int CallCount => new CallRepository(Database).LoadAll().Count;
    }

    private static Dictionary<string, KnowledgeImportChoice> Choose(KnowledgeImportPreview preview, KnowledgeImportChoice forDifferent = KnowledgeImportChoice.Skip) =>
        preview.Candidates.ToDictionary(
            c => c.Id,
            c => c.State switch
            {
                KnowledgeImportState.New => KnowledgeImportChoice.Take,
                KnowledgeImportState.Different => forDifferent,
                _ => KnowledgeImportChoice.Skip,
            });

    private KnowledgeImportResult TakeEverything(string file, KnowledgeImportChoice forDifferent = KnowledgeImportChoice.Skip) =>
        receiver.Importer.Import(file, Choose(receiver.Importer.Inspect(file), forDifferent), "Anna", SafetyFolder);

    // ------------------------------------------------------------------ Wissenspaket

    [Fact]
    public void PackageContainsOnlyTheSelectedKnowledge()
    {
        var a = sender.AddEntry("Netzwerk", "Konnektor", 10);
        sender.AddEntry("Drucker", "Papierstau", 20);
        sender.Repository.SetFlags(a, favorite: true, isProtected: true, archived: false);
        new CallRepository(sender.Database).Create();

        var result = sender.Packages.Create(Package, [a]);
        var info = BackupArchive.Verify(Package);

        Assert.Equal(BackupKind.KnowledgePackage, info.Kind);
        Assert.Equal(1, result.EntryCount);
        Assert.Equal(1, info.Counts["knowledge_entries"]);
        Assert.Single(info.Files, f => f.Path.StartsWith("assets/", StringComparison.Ordinal));
        Assert.False(File.Exists(Package + ".partial"));

        using var db = OpenPackageDatabase(Package);
        Assert.Equal(1L, db.Count("knowledge_entries"));
        Assert.Equal(1L, db.Count("knowledge_sections"));
        Assert.Equal(0L, db.Count("calls"));
        Assert.Equal(0L, db.Count("settings"));
        Assert.Equal(0L, db.Count("trash"));
        Assert.Equal(0L, Convert.ToInt64(db.Scalar("SELECT is_favorite + is_protected FROM knowledge_entries;"), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void PackageWithoutEntriesIsRefused()
    {
        Assert.Throws<BackupException>(() => sender.Packages.Create(Package, []));
        Assert.Throws<BackupException>(() => sender.Packages.Create(Package, ["gibt-es-nicht"]));
        Assert.False(File.Exists(Package));
    }

    [Fact]
    public void RestoreRefusesAPackageAndKeepsTheData()
    {
        sender.Packages.Create(Package, [sender.AddEntry("Netzwerk", "Konnektor", 10)]);
        receiver.AddEntry("Eigenes", "Mein Eintrag", 30);
        new CallRepository(receiver.Database).Create();

        var report = receiver.Restore.RestoreArchive(Package, SafetyFolder);

        Assert.False(report.Succeeded);
        Assert.Contains(report.Errors, e => e.Contains("Wissenspaket", StringComparison.Ordinal));
        Assert.Single(receiver.Repository.LoadAll());
        Assert.Equal(1, receiver.CallCount);
    }

    // ------------------------------------------------------------------ Übernahme

    [Fact]
    public void NewEntriesArriveCompleteAndWithoutPersonalState()
    {
        var a = sender.AddEntry("Netzwerk", "Konnektor", 10, "Stecker prüfen");
        sender.Repository.SetFlags(a, favorite: true, isProtected: true, archived: true);
        sender.Packages.Create(Package, [a]);

        var preview = receiver.Importer.Inspect(Package);
        var candidate = Assert.Single(preview.Candidates);
        Assert.Equal(KnowledgeImportState.New, candidate.State);
        Assert.True(candidate.IsArchived);
        Assert.Equal(1, candidate.ImageCount);

        var result = receiver.Importer.Import(Package, Choose(preview), "  Anna\r\n ", SafetyFolder);

        Assert.Equal((1, 0, 0, 0), (result.Taken, result.Copied, result.Replaced, result.Skipped));
        Assert.Equal(1, result.NewSections);
        Assert.Equal(1, result.NewFiles);
        Assert.Null(result.SafetyBackup);   // leerer Bestand: nichts zu sichern

        var entry = Assert.Single(receiver.Repository.LoadAll());
        Assert.Equal(a, entry.Id);
        Assert.Equal("Konnektor", entry.Title);
        Assert.Equal("Netzwerk", entry.SectionName);
        Assert.Equal("Anna", entry.Origin);
        Assert.Equal("Fehlertext 10", entry.OcrText);
        Assert.False(entry.IsFavorite || entry.IsProtected || entry.IsArchived);

        var content = receiver.Repository.LoadContent(a)!;
        Assert.Equal("<FlowDocument>Stecker prüfen</FlowDocument>", content.InlineContent);
        var image = Assert.Single(content.Images);
        Assert.Equal("Fehlertext 10", image.OcrText);
        Assert.Equal(new byte[] { 1, 2, 3, 10 }, File.ReadAllBytes(image.File));
        Assert.Equal("kopier mich", Assert.Single(receiver.Repository.LoadCopyActions(a)).Text);

        using var db = receiver.Database.Open();
        Assert.Equal(1L, db.Count("import_log"));
        Assert.False(Directory.Exists(Path.Combine(receiver.Paths.CacheDirectory)) && Directory.GetDirectories(receiver.Paths.CacheDirectory, "knowledge-import-*").Length > 0);
    }

    [Fact]
    public void SecondImportRecognisesTheSameEntries()
    {
        sender.Packages.Create(Package, [sender.AddEntry("Netzwerk", "Konnektor", 10)]);
        TakeEverything(Package);

        var preview = receiver.Importer.Inspect(Package);
        var result = receiver.Importer.Import(Package, Choose(preview), "Anna", SafetyFolder);

        Assert.Equal(KnowledgeImportState.Same, Assert.Single(preview.Candidates).State);
        Assert.Equal(0, result.Total);
        Assert.Single(receiver.Repository.LoadAll());
        Assert.False(Directory.Exists(SafetyFolder));   // nichts gewählt: keine Sicherung nötig
    }

    [Fact]
    public void ChangedEntryIsNeverOverwrittenSilently()
    {
        var a = sender.AddEntry("Netzwerk", "Konnektor", 10, "Fassung Anna");
        sender.Packages.Create(Package, [a]);
        TakeEverything(Package);
        receiver.Repository.SaveContent(a, new KnowledgeContentUpdate("<FlowDocument>meine Fassung</FlowDocument>", "meine Fassung", []));

        var preview = receiver.Importer.Inspect(Package);
        Assert.Equal(KnowledgeImportState.Different, Assert.Single(preview.Candidates).State);

        // „Übernehmen“ für eine vorhandene Id überschreibt nicht.
        var forced = receiver.Importer.Import(Package, new Dictionary<string, KnowledgeImportChoice> { [a] = KnowledgeImportChoice.Take }, "Anna", SafetyFolder);
        Assert.Equal(0, forced.Total);
        Assert.Single(forced.Warnings);
        Assert.Equal("<FlowDocument>meine Fassung</FlowDocument>", receiver.Repository.LoadContent(a)!.InlineContent);

        var skipped = TakeEverything(Package, KnowledgeImportChoice.Skip);
        Assert.Equal(0, skipped.Total);
        Assert.Equal("<FlowDocument>meine Fassung</FlowDocument>", receiver.Repository.LoadContent(a)!.InlineContent);
    }

    [Fact]
    public void ChangedEntryCanBeTakenAsACopy()
    {
        var a = sender.AddEntry("Netzwerk", "Konnektor", 10, "Fassung Anna");
        sender.Packages.Create(Package, [a]);
        TakeEverything(Package);
        receiver.Repository.SaveContent(a, new KnowledgeContentUpdate("<FlowDocument>meine Fassung</FlowDocument>", "meine Fassung", []));

        var result = TakeEverything(Package, KnowledgeImportChoice.Copy);

        Assert.Equal(1, result.Copied);
        Assert.NotNull(result.SafetyBackup);
        Assert.True(File.Exists(result.SafetyBackup));
        var all = receiver.Repository.LoadAll();
        Assert.Equal(2, all.Count);
        var copy = Assert.Single(all, e => e.Id != a);
        Assert.Equal("Konnektor (von Anna)", copy.Title);
        Assert.Equal("<FlowDocument>Fassung Anna</FlowDocument>", receiver.Repository.LoadContent(copy.Id)!.InlineContent);
        Assert.Equal("<FlowDocument>meine Fassung</FlowDocument>", receiver.Repository.LoadContent(a)!.InlineContent);
    }

    [Fact]
    public void ChangedEntryCanReplaceMineWhichGoesToTheTrash()
    {
        var a = sender.AddEntry("Netzwerk", "Konnektor", 10, "Fassung Anna");
        sender.Packages.Create(Package, [a]);
        TakeEverything(Package);
        receiver.Repository.UpdateMetadata(a, "Mein Titel", "Netzwerk", string.Empty);

        var result = TakeEverything(Package, KnowledgeImportChoice.Replace);

        Assert.Equal(1, result.Replaced);
        Assert.Equal("Konnektor", Assert.Single(receiver.Repository.LoadAll()).Title);
        Assert.Equal("Mein Titel", Assert.Single(receiver.Repository.LoadTrash()).Title);
    }

    [Fact]
    public void ProtectedEntryIsNeverReplaced()
    {
        var a = sender.AddEntry("Netzwerk", "Konnektor", 10);
        sender.Packages.Create(Package, [a]);
        TakeEverything(Package);
        receiver.Repository.UpdateMetadata(a, "Mein Titel", "Netzwerk", string.Empty);
        receiver.Repository.SetFlags(a, favorite: false, isProtected: true, archived: false);

        var preview = receiver.Importer.Inspect(Package);
        var result = receiver.Importer.Import(Package, Choose(preview, KnowledgeImportChoice.Replace), "Anna", SafetyFolder);

        Assert.True(Assert.Single(preview.Candidates).LocalIsProtected);
        Assert.Equal(0, result.Replaced);
        Assert.Single(result.Warnings);
        Assert.Equal("Mein Titel", Assert.Single(receiver.Repository.LoadAll()).Title);
        Assert.Empty(receiver.Repository.LoadTrash());
    }

    [Fact]
    public void SectionsAreMatchedByNameIgnoringCase()
    {
        receiver.AddEntry("netzwerk", "Eigener Eintrag", 30);
        sender.Packages.Create(Package, [sender.AddEntry("Netzwerk", "Konnektor", 10), sender.AddEntry("Drucker", "Papierstau", 20)]);

        var result = TakeEverything(Package);

        Assert.Equal(1, result.NewSections);
        Assert.Equal(new[] { "netzwerk", "Drucker" }, receiver.Repository.LoadSectionNames());
        Assert.Equal(2, receiver.Repository.LoadAll().Count(e => e.SectionName == "netzwerk"));
    }

    [Fact]
    public void ImagesAlreadyInTheStoreAreNotCopiedAgain()
    {
        receiver.AddEntry("Eigenes", "Gleiches Bild", 10);
        sender.Packages.Create(Package, [sender.AddEntry("Netzwerk", "Konnektor", 10)]);

        var result = TakeEverything(Package);

        Assert.Equal(1, result.Taken);
        Assert.Equal(0, result.NewFiles);
        using var db = receiver.Database.Open();
        Assert.Equal(1L, db.Count("assets"));
    }

    [Fact]
    public void FullBackupAsSourceBringsOnlyKnowledge()
    {
        sender.AddEntry("Netzwerk", "Konnektor", 10);
        new CallRepository(sender.Database).Create();
        var backup = Path.Combine(root, "austausch", "anna.pixfix");
        sender.Writer.Create(backup);

        var result = TakeEverything(backup);

        Assert.Equal(1, result.Taken);
        Assert.Single(receiver.Repository.LoadAll());
        Assert.Equal(0, receiver.CallCount);
    }

    [Fact]
    public void CancelledImportLeavesTheStockUnchanged()
    {
        sender.Packages.Create(Package, [sender.AddEntry("Netzwerk", "Konnektor", 10)]);
        var choices = Choose(receiver.Importer.Inspect(Package));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => receiver.Importer.Import(Package, choices, "Anna", SafetyFolder, null, cancelled.Token));

        Assert.Empty(receiver.Repository.LoadAll());
        using var db = receiver.Database.Open();
        Assert.Equal(0L, db.Count("knowledge_sections"));
        Assert.Equal(0L, db.Count("import_log"));
    }

    // ------------------------------------------------------------------ Beschädigte und fremde Quellen

    [Fact]
    public void DamagedImageIsRejectedBeforeAnythingChanges()
    {
        sender.Packages.Create(Package, [sender.AddEntry("Netzwerk", "Konnektor", 10)]);
        Rewrite(Package, files =>
        {
            var image = files.Keys.Single(k => k.StartsWith("assets/", StringComparison.Ordinal));
            files[image] = [6, 6, 6, 6];
        });

        Assert.Throws<BackupException>(() => receiver.Importer.Inspect(Package));
        Assert.Empty(receiver.Repository.LoadAll());
    }

    [Fact]
    public void SourceFromANewerVersionIsRejected()
    {
        sender.Packages.Create(Package, [sender.AddEntry("Netzwerk", "Konnektor", 10)]);
        Rewrite(Package, files => files["pixfix.db"] = WithDatabase(files["pixfix.db"], db => db.Execute("PRAGMA user_version = 999;")), fixManifest: true);

        var error = Assert.Throws<BackupException>(() => receiver.Importer.Inspect(Package));

        Assert.Contains("aktualisieren", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PathsInsideTheSourceAreNotTrusted()
    {
        sender.Packages.Create(Package, [sender.AddEntry("Netzwerk", "Konnektor", 10)]);
        Rewrite(
            Package,
            files => files["pixfix.db"] = WithDatabase(files["pixfix.db"], db => db.Execute("UPDATE assets SET relative_path = '../../boese.png';")),
            fixManifest: true);
        var choices = Choose(receiver.Importer.Inspect(Package));

        Assert.Throws<BackupException>(() => receiver.Importer.Import(Package, choices, "Anna", SafetyFolder));

        Assert.Empty(receiver.Repository.LoadAll());
        Assert.False(File.Exists(Path.Combine(root, "boese.png")));
    }

    [Fact]
    public void OriginIsCleaned()
    {
        Assert.Equal("Anna B.", KnowledgeImporter.CleanOrigin("  Anna\tB.\r\n"));
        Assert.Equal(KnowledgeImporter.MaxOriginLength, KnowledgeImporter.CleanOrigin(new string('x', 200)).Length);
        Assert.Equal(string.Empty, KnowledgeImporter.CleanOrigin(null));
    }

    // ------------------------------------------------------------------ Hilfen

    private SqliteConnection OpenPackageDatabase(string package)
    {
        var file = Path.Combine(root, "geprueft-" + Guid.NewGuid().ToString("N") + ".db");
        using (var zip = ZipFile.OpenRead(package))
        {
            zip.GetEntry("pixfix.db")!.ExtractToFile(file);
        }

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>Datenbank aus dem Archiv ändern und als Bytes zurückgeben.</summary>
    private byte[] WithDatabase(byte[] data, Action<SqliteConnection> change)
    {
        var file = Path.Combine(root, "umbau-" + Guid.NewGuid().ToString("N") + ".db");
        File.WriteAllBytes(file, data);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString()))
        {
            connection.Open();
            change(connection);
        }

        return File.ReadAllBytes(file);
    }

    /// <summary>
    /// Archiv mit geänderten Dateien neu schreiben. Mit <paramref name="fixManifest"/> passen Länge und SHA-256 im Manifest zu
    /// den neuen Inhalten (eine in sich stimmige, aber inhaltlich manipulierte Quelle); ohne bleibt das alte Manifest stehen.
    /// </summary>
    private static void Rewrite(string archive, Action<Dictionary<string, byte[]>> change, bool fixManifest = false)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using (var zip = ZipFile.OpenRead(archive))
        {
            foreach (var entry in zip.Entries)
            {
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                files[entry.FullName] = buffer.ToArray();
            }
        }

        change(files);
        if (fixManifest)
        {
            var manifest = JsonSerializer.Deserialize<BackupManifest>(files[BackupManifest.FileName])!;
            var fixedFiles = manifest.Files
                .Select(f => new BackupFileEntry(f.Path, files[f.Path].LongLength, Convert.ToHexStringLower(SHA256.HashData(files[f.Path]))))
                .ToList();
            files[BackupManifest.FileName] = JsonSerializer.SerializeToUtf8Bytes(manifest with { Files = fixedFiles });
        }

        File.Delete(archive);
        using var output = ZipFile.Open(archive, ZipArchiveMode.Create);
        foreach (var (name, data) in files)
        {
            using var stream = output.CreateEntry(name).Open();
            stream.Write(data);
        }
    }
}

using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PixFix.App.Backup;
using PixFix.Infrastructure.Backup;
using PixFix.Infrastructure.Knowledge;

namespace PixFix.App.Knowledge;

/// <summary>
/// Dienste für „Wissen exportieren“ und „Wissen übernehmen“ (SPEC F18), gebündelt für die beiden Fenster. Export und
/// Übernahme teilen sich die Sperre der Sicherung, damit sie nie gleichzeitig mit einer (automatischen) Sicherung laufen.
/// </summary>
public sealed class KnowledgeTransfer(
    KnowledgePackageWriter packages,
    KnowledgeImporter importer,
    BackupCoordinator coordinator,
    ILogger<KnowledgeTransfer> logger)
{
    public const string PackageFilter = "PixFix-Wissenspaket (*.pixfix-wissen)|*.pixfix-wissen";

    public const string SourceFilter =
        "Wissenspaket oder Sicherung (*.pixfix-wissen;*.pixfix)|*.pixfix-wissen;*.pixfix|Alle Dateien (*.*)|*.*";

    public KnowledgePackageWriter Packages { get; } = packages;

    public KnowledgeImporter Importer { get; } = importer;

    public ILogger Logger { get; } = logger;

    /// <summary>Ordner für die Sicherung des eigenen Stands vor einer Übernahme.</summary>
    public string SafetyFolder => coordinator.Folder;

    /// <summary>
    /// Führt <paramref name="work"/> aus, wenn gerade keine Sicherung läuft. Liefert eine Meldung für die Oberfläche, wenn
    /// der Vorgang nicht starten konnte oder fehlgeschlagen ist; <c>null</c> bei Erfolg. Abbruch wird weitergereicht.
    /// </summary>
    public async Task<string?> RunAsync(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (!coordinator.TryEnter())
        {
            return "Gerade läuft eine Sicherung. Bitte einen Moment warten und erneut versuchen.";
        }

        try
        {
            await work().ConfigureAwait(true);
            return null;
        }
        catch (Exception ex) when (ex is BackupException or IOException or UnauthorizedAccessException or SqliteException or InvalidDataException)
        {
            Logger.LogWarning(ex, "Wissensübernahme oder -export fehlgeschlagen");
            return ex.Message;
        }
        finally
        {
            coordinator.Exit();
        }
    }
}

using System.IO;
using Microsoft.Extensions.Logging;
using PixFix.Infrastructure.Settings;
using PixFix.Infrastructure.Speech;

namespace PixFix.App.Editing;

/// <summary>
/// Diktat für den Editor: Aufnahme starten, beenden und mit dem lokalen Whisper in Text umwandeln. Es läuft immer
/// höchstens eine Aufnahme; die Audiodatei liegt nur kurz im Temp-Ordner und wird danach gelöscht.
/// </summary>
public sealed class DictationService(SettingsRepository settings, WhisperTranscriber transcriber, ILogger<DictationService> logger)
{
    private MicrophoneRecording? recording;
    private string? folder;

    public bool IsRecording => recording is not null;

    /// <summary>Editor, der die laufende Aufnahme gestartet hat.</summary>
    public object? Owner { get; private set; }

    /// <summary>Was zum Diktieren noch fehlt; <c>null</c> = eingerichtet.</summary>
    public string? MissingSetup() => DictationOptions.Load(settings).MissingSetup();

    public async Task StartAsync(object owner)
    {
        if (recording is not null)
        {
            throw new DictationException("Es läuft bereits eine Aufnahme.");
        }

        if (MissingSetup() is { } missing)
        {
            throw new DictationException(missing);
        }

        var target = Path.Combine(Path.GetTempPath(), "PixFix-Diktat", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        try
        {
            recording = await MicrophoneRecording.StartAsync(Path.Combine(target, "aufnahme.wav"));
            folder = target;
            Owner = owner;
            logger.LogInformation("Diktat: Aufnahme gestartet");
        }
        catch (DictationException ex)
        {
            logger.LogWarning(ex, "Diktat: Aufnahme konnte nicht gestartet werden");
            DeleteFolder(target);
            throw;
        }
    }

    /// <summary>Beendet die Aufnahme und liefert den erkannten Text (leer, wenn nichts erkannt wurde).</summary>
    public async Task<string> StopAndTranscribeAsync(CancellationToken cancellationToken = default)
    {
        var current = recording ?? throw new DictationException("Es läuft keine Aufnahme.");
        var target = folder!;
        recording = null;
        folder = null;
        Owner = null;
        try
        {
            await StopAsync(current);
            var started = DateTime.Now;
            var text = await transcriber.TranscribeAsync(DictationOptions.Load(settings), current.FilePath, cancellationToken);
            logger.LogInformation("Diktat: {Length} Zeichen in {Seconds:F1} s erkannt", text.Length, (DateTime.Now - started).TotalSeconds);
            return text;
        }
        catch (DictationException ex)
        {
            logger.LogWarning(ex, "Diktat fehlgeschlagen");
            throw;
        }
        finally
        {
            DeleteFolder(target);
        }
    }

    /// <summary>Verwirft eine laufende Aufnahme (z. B. wenn der Editor geschlossen wird).</summary>
    public async Task CancelAsync()
    {
        if (recording is not { } current)
        {
            return;
        }

        var target = folder!;
        recording = null;
        folder = null;
        Owner = null;
        try
        {
            await StopAsync(current);
            logger.LogInformation("Diktat: Aufnahme verworfen");
        }
        catch (DictationException ex)
        {
            logger.LogWarning(ex, "Diktat: Aufnahme konnte nicht sauber beendet werden");
        }
        finally
        {
            DeleteFolder(target);
        }
    }

    private static async Task StopAsync(MicrophoneRecording current)
    {
        try
        {
            await current.DisposeAsync();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException)
        {
            throw new DictationException("Die Aufnahme konnte nicht beendet werden: " + ex.Message, ex);
        }
    }

    private void DeleteFolder(string target)
    {
        try
        {
            Directory.Delete(target, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Diktat: Temp-Ordner {Folder} konnte nicht gelöscht werden", target);
        }
    }
}

using System.Runtime.InteropServices;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace PixFix.Infrastructure.Speech;

/// <summary>
/// Nimmt mit dem Standardmikrofon von Windows auf (eingebaute Windows-Medienaufnahme, kein Zusatzpaket) und schreibt
/// WAV in 16 kHz, mono, 16 Bit – das Format, das Whisper erwartet.
/// </summary>
public sealed class MicrophoneRecording : IAsyncDisposable
{
    private readonly MediaCapture capture;
    private LowLagMediaRecording? recording;

    private MicrophoneRecording(MediaCapture capture, LowLagMediaRecording recording, string file)
    {
        this.capture = capture;
        this.recording = recording;
        FilePath = file;
    }

    /// <summary>Zieldatei der Aufnahme (vollständig erst nach <see cref="StopAsync"/>).</summary>
    public string FilePath { get; }

    /// <summary>Startet die Aufnahme nach <paramref name="wavFile"/>; der Ordner muss existieren.</summary>
    public static async Task<MicrophoneRecording> StartAsync(string wavFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wavFile);
        var path = Path.GetFullPath(wavFile);
        var capture = new MediaCapture();
        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                StreamingCaptureMode = StreamingCaptureMode.Audio,
                MediaCategory = MediaCategory.Speech,
            });

            var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)!);
            var file = await folder.CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
            var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
            profile.Audio = AudioEncodingProperties.CreatePcm(16000, 1, 16);
            var recording = await capture.PrepareLowLagRecordToStorageFileAsync(profile, file);
            await recording.StartAsync();
            return new MicrophoneRecording(capture, recording, path);
        }
        catch (UnauthorizedAccessException ex)
        {
            capture.Dispose();
            throw new DictationException(
                "Kein Zugriff auf das Mikrofon. Bitte in den Windows-Einstellungen unter Datenschutz → Mikrofon den Zugriff "
                + "für Desktop-Apps erlauben.",
                ex);
        }
        catch (COMException ex)
        {
            capture.Dispose();
            throw new DictationException("Kein Mikrofon gefunden oder es ist belegt: " + ex.Message, ex);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException)
        {
            capture.Dispose();
            throw new DictationException("Die Aufnahme konnte nicht gestartet werden: " + ex.Message, ex);
        }
    }

    /// <summary>Beendet die Aufnahme und schließt die Datei.</summary>
    public async Task StopAsync()
    {
        if (recording is { } running)
        {
            recording = null;
            await running.FinishAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopAsync().ConfigureAwait(false);
        }
        finally
        {
            capture.Dispose();
        }
    }
}

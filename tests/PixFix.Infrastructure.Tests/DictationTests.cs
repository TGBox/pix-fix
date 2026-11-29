using PixFix.Infrastructure.Data;
using PixFix.Infrastructure.Settings;
using PixFix.Infrastructure.Speech;

namespace PixFix.Infrastructure.Tests;

/// <summary>Diktat mit lokalem Whisper: Aufrufparameter, Auswertung der Ausgabe und Einstellungen.</summary>
public sealed class DictationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "pixfix-dictation-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void WhisperCppTemplateGetsAllPlaceholders()
    {
        var audio = Path.Combine(directory, "aufnahme.wav");

        var arguments = WhisperTranscriber.BuildArguments(DictationOptions.WhisperCppArguments, audio, @"C:\Modelle\ggml small.bin", "de");

        Assert.Equal(
            $"-m \"C:\\Modelle\\ggml small.bin\" -f \"{audio}\" -l de -nt -np -otxt -of \"{Path.Combine(directory, "aufnahme")}\"",
            arguments);
    }

    [Fact]
    public void PythonTemplateWritesIntoRecordingFolder()
    {
        var audio = Path.Combine(directory, "aufnahme.wav");

        var arguments = WhisperTranscriber.BuildArguments(DictationOptions.PythonWhisperArguments, audio, "small", "de");

        Assert.Contains($"--output_dir \"{directory}\"", arguments, StringComparison.Ordinal);
        Assert.Contains("--model \"small\"", arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("{", arguments, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  Hallo Welt.\n", "Hallo Welt.")]
    [InlineData("[00:00:00.000 --> 00:00:02.500]   Der Konnektor\n[00:00:02.500 --> 00:00:04.000]   startet neu.", "Der Konnektor startet neu.")]
    [InlineData("[BLANK_AUDIO]", "")]
    [InlineData("Bitte warten. [ Silence ] Danke.", "Bitte warten. Danke.")]
    [InlineData("Erste Zeile\r\nzweite Zeile", "Erste Zeile zweite Zeile")]
    public void TranscriptBecomesPlainText(string raw, string expected) =>
        Assert.Equal(expected, WhisperTranscriber.CleanTranscript(raw));

    [Theory]
    [InlineData("""{"text":" Karte neu stecken."}""", " Karte neu stecken.")]
    [InlineData("Karte neu stecken.\n", "Karte neu stecken.")]
    public void ServerAnswerIsJsonOrPlainText(string body, string expected) =>
        Assert.Equal(expected, WhisperTranscriber.ParseServerResponse(body));

    [Theory]
    [InlineData("""{"error":{"message":"model not found"}}""")]
    [InlineData("""{"segments":[]}""")]
    [InlineData("""{"text": """)]
    public void ServerErrorsBecomeDictationExceptions(string body) =>
        Assert.Throws<DictationException>(() => WhisperTranscriber.ParseServerResponse(body));

    [Theory]
    [InlineData("", "Hallo", "Hallo")]
    [InlineData("Text ", "Hallo", "Hallo")]
    [InlineData("Text.", "Hallo", " Hallo")]
    [InlineData("Satz", "weiter", " weiter")]
    [InlineData("(", "Hinweis", "Hinweis")]
    public void DictationIsSeparatedFromPrecedingText(string before, string transcript, string expected) =>
        Assert.Equal(expected, WhisperTranscriber.JoinAfter(before, transcript));

    [Fact]
    public void DefaultsAreOffWithWhisperCppTemplateAndGerman()
    {
        var options = DictationOptions.Load(CreateRepository());

        Assert.Equal(DictationMode.Off, options.Mode);
        Assert.Equal(DictationOptions.WhisperCppArguments, options.Arguments);
        Assert.Equal(DictationOptions.DefaultServerUrl, options.ServerUrl);
        Assert.Equal("de", options.Language);
        Assert.NotNull(options.MissingSetup());
    }

    [Fact]
    public void ProgramModeNeedsExistingProgramAndModel()
    {
        var settings = CreateRepository();
        settings.Set(SettingKeys.DictationMode, SettingKeys.DictationModeProgram);
        Assert.Contains("Kein Whisper-Programm", DictationOptions.Load(settings).MissingSetup(), StringComparison.Ordinal);

        settings.Set(SettingKeys.DictationProgram, Path.Combine(directory, "fehlt.exe"));
        Assert.Contains("nicht gefunden", DictationOptions.Load(settings).MissingSetup(), StringComparison.Ordinal);

        var program = Path.Combine(directory, "whisper-cli.exe");
        File.WriteAllText(program, "x");
        settings.Set(SettingKeys.DictationProgram, "\"" + program + "\"");
        Assert.Contains("Kein Whisper-Modell", DictationOptions.Load(settings).MissingSetup(), StringComparison.Ordinal);

        settings.Set(SettingKeys.DictationModel, "ggml-small.bin");
        Assert.Null(DictationOptions.Load(settings).MissingSetup());
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080/inference", true)]
    [InlineData("https://whisper.invalid/v1/audio/transcriptions", true)]
    [InlineData("ftp://localhost/whisper", false)]
    [InlineData("localhost:8080", false)]
    public void ServerModeNeedsHttpAddress(string url, bool valid)
    {
        var settings = CreateRepository();
        settings.Set(SettingKeys.DictationMode, SettingKeys.DictationModeServer);
        settings.Set(SettingKeys.DictationServerUrl, url);

        Assert.Equal(valid, DictationOptions.Load(settings).MissingSetup() is null);
    }

    private SettingsRepository CreateRepository()
    {
        var paths = new AppPaths(directory);
        paths.EnsureCreated();
        var database = new PixFixDatabase(paths);
        database.Migrate();
        return new SettingsRepository(database);
    }
}

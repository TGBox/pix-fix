using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PixFix.Infrastructure.Speech;

/// <summary>Fehler beim Diktat mit einer Meldung, die direkt angezeigt werden kann.</summary>
public sealed class DictationException : Exception
{
    public DictationException()
    {
    }

    public DictationException(string message)
        : base(message)
    {
    }

    public DictationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Wandelt eine Aufnahme mit einem lokal vorhandenen Whisper in Text um – entweder per Programmaufruf (whisper.cpp,
/// openai-whisper) oder per HTTP an einen lokalen Server (whisper.cpp-Server <c>/inference</c> oder OpenAI-kompatibel
/// <c>/v1/audio/transcriptions</c>). Es werden keine Daten an fremde Dienste geschickt, nur an die eingetragene Adresse.
/// </summary>
public sealed partial class WhisperTranscriber(HttpClient http)
{
    /// <summary>Lange Aufnahmen auf langsamen Rechnern brauchen Zeit; danach wird abgebrochen.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    /// <summary>HttpClient für den Server; das Zeitlimit regelt <see cref="Timeout"/> per CancellationToken.</summary>
    public static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PixFix-Diktat", "1.0"));
        return client;
    }

    public async Task<string> TranscribeAsync(DictationOptions options, string audioFile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(audioFile);
        if (options.MissingSetup() is { } missing)
        {
            throw new DictationException(missing);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            var text = options.Mode == DictationMode.Server
                ? await TranscribeWithServerAsync(options, audioFile, timeout.Token).ConfigureAwait(false)
                : await TranscribeWithProgramAsync(options, audioFile, timeout.Token).ConfigureAwait(false);
            return CleanTranscript(text);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DictationException("Whisper hat nicht innerhalb von 5 Minuten geantwortet.");
        }
    }

    // ------------------------------------------------------------------ Programm

    private static async Task<string> TranscribeWithProgramAsync(DictationOptions options, string audioFile, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(audioFile))!;
        var start = new ProcessStartInfo(options.Program, BuildArguments(options.Arguments, audioFile, options.Model, options.Language))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = folder,
        };

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new DictationException("Whisper-Programm konnte nicht gestartet werden: " + ex.Message, ex);
        }

        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        var stdout = await output.ConfigureAwait(false);
        var stderr = await errors.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new DictationException(
                $"Whisper-Programm beendet mit Fehlercode {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {LastLine(stderr, stdout)}");
        }

        // Ausgabedatei bevorzugen (whisper.cpp -otxt, openai-whisper --output_format txt), sonst Bildschirmausgabe.
        var textFile = Directory.EnumerateFiles(folder, "*.txt").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        return textFile is not null
            ? await File.ReadAllTextAsync(textFile, cancellationToken).ConfigureAwait(false)
            : stdout;
    }

    /// <summary>Setzt die Platzhalter {audio}, {model}, {language}, {output} (ohne .txt) und {outdir} ein.</summary>
    public static string BuildArguments(string template, string audioFile, string model, string language)
    {
        ArgumentNullException.ThrowIfNull(template);
        var audio = Path.GetFullPath(audioFile);
        var folder = Path.GetDirectoryName(audio)!;
        return template
            .Replace("{audio}", audio, StringComparison.Ordinal)
            .Replace("{model}", model, StringComparison.Ordinal)
            .Replace("{language}", language, StringComparison.Ordinal)
            .Replace("{output}", Path.Combine(folder, Path.GetFileNameWithoutExtension(audio)), StringComparison.Ordinal)
            .Replace("{outdir}", folder, StringComparison.Ordinal);
    }

    private static string LastLine(string stderr, string stdout)
    {
        var text = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return string.IsNullOrEmpty(line) ? "keine Meldung" : line;
    }

    // ------------------------------------------------------------------ Server

    private async Task<string> TranscribeWithServerAsync(DictationOptions options, string audioFile, CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();
        var audio = new ByteArrayContent(await File.ReadAllBytesAsync(audioFile, cancellationToken).ConfigureAwait(false));
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "file", Path.GetFileName(audioFile));
        form.Add(new StringContent("json"), "response_format");
        if (!string.Equals(options.Language, "auto", StringComparison.OrdinalIgnoreCase))
        {
            form.Add(new StringContent(options.Language), "language");
        }

        if (options.ServerModel.Length > 0)
        {
            form.Add(new StringContent(options.ServerModel), "model");
        }

        try
        {
            using var response = await http.PostAsync(new Uri(options.ServerUrl), form, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new DictationException(
                    $"Whisper-Server antwortet mit HTTP {((int)response.StatusCode).ToString(CultureInfo.InvariantCulture)}: {LastLine(body, string.Empty)}");
            }

            return ParseServerResponse(body);
        }
        catch (HttpRequestException ex)
        {
            throw new DictationException($"Whisper-Server unter {options.ServerUrl} nicht erreichbar: {ex.Message}", ex);
        }
    }

    /// <summary>JSON-Antwort <c>{"text": "…"}</c> (whisper.cpp und OpenAI-kompatibel) oder reiner Text.</summary>
    public static string ParseServerResponse(string body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var trimmed = body.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return trimmed;
        }

        try
        {
            using var document = JsonDocument.Parse(trimmed);
            if (document.RootElement.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                return text.GetString()!;
            }

            if (document.RootElement.TryGetProperty("error", out var error))
            {
                var message = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) ? m.ToString() : error.ToString();
                throw new DictationException("Whisper-Server meldet einen Fehler: " + message);
            }

            throw new DictationException("Unerwartete Antwort des Whisper-Servers (kein Feld „text“).");
        }
        catch (JsonException ex)
        {
            throw new DictationException("Antwort des Whisper-Servers ist kein gültiges JSON: " + ex.Message, ex);
        }
    }

    // ------------------------------------------------------------------ Text

    /// <summary>
    /// Macht aus der Whisper-Ausgabe Fließtext: Zeitstempel (<c>[00:00:00.000 --&gt; 00:00:02.000]</c>) und Marker wie
    /// <c>[BLANK_AUDIO]</c> entfernen, Zeilen zu einem Absatz verbinden.
    /// </summary>
    public static string CleanTranscript(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var withoutMarkers = Markers().Replace(Timestamps().Replace(text, " "), " ");
        return Whitespace().Replace(withoutMarkers, " ").Trim();
    }

    /// <summary>Text zum Einfügen hinter <paramref name="before"/>: ein Leerzeichen davor, wenn sonst Wörter zusammenkleben.</summary>
    public static string JoinAfter(string before, string transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        if (transcript.Length == 0 || string.IsNullOrEmpty(before) || char.IsWhiteSpace(before[^1]) || before[^1] is '(' or '"' or '„')
        {
            return transcript;
        }

        return " " + transcript;
    }

    [GeneratedRegex(@"\[\d{1,2}:\d{2}(:\d{2})?[.,]\d{3}\s*-->\s*\d{1,2}:\d{2}(:\d{2})?[.,]\d{3}\]")]
    private static partial Regex Timestamps();

    [GeneratedRegex(@"\[\s*(BLANK_AUDIO|SILENCE|MUSIC|NO_SPEECH|Musik|Stille)\s*\]|\((Musik|Stille)\)", RegexOptions.IgnoreCase)]
    private static partial Regex Markers();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

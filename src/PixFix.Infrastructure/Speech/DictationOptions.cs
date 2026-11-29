using PixFix.Infrastructure.Settings;

namespace PixFix.Infrastructure.Speech;

/// <summary>Wie das Diktat Whisper anspricht.</summary>
public enum DictationMode
{
    Off,
    Program,
    Server,
}

/// <summary>Einstellungen des Diktats (siehe <see cref="SettingKeys"/>, Bereich „dictation.*“).</summary>
public sealed record DictationOptions(
    DictationMode Mode,
    string Program,
    string Model,
    string Arguments,
    string ServerUrl,
    string ServerModel,
    string Language)
{
    /// <summary>Vorlage für whisper.cpp (whisper-cli.exe): schreibt den Text ohne Zeitstempel nach {output}.txt.</summary>
    public const string WhisperCppArguments = "-m \"{model}\" -f \"{audio}\" -l {language} -nt -np -otxt -of \"{output}\"";

    /// <summary>Vorlage für openai-whisper aus Python (whisper.exe): schreibt den Text nach {outdir}\aufnahme.txt.</summary>
    public const string PythonWhisperArguments =
        "\"{audio}\" --model \"{model}\" --language {language} --output_format txt --output_dir \"{outdir}\" --fp16 False";

    /// <summary>Standardadresse des whisper.cpp-Servers (whisper-server.exe).</summary>
    public const string DefaultServerUrl = "http://127.0.0.1:8080/inference";

    public const string DefaultLanguage = "de";

    public static DictationOptions Load(SettingsRepository settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var mode = settings.Get(SettingKeys.DictationMode, SettingKeys.DictationModeOff).Trim() switch
        {
            SettingKeys.DictationModeProgram => DictationMode.Program,
            SettingKeys.DictationModeServer => DictationMode.Server,
            _ => DictationMode.Off,
        };
        var arguments = settings.Get(SettingKeys.DictationArguments).Trim();
        var url = settings.Get(SettingKeys.DictationServerUrl).Trim();
        var language = settings.Get(SettingKeys.DictationLanguage).Trim();
        return new DictationOptions(
            mode,
            settings.Get(SettingKeys.DictationProgram).Trim().Trim('"'),
            settings.Get(SettingKeys.DictationModel).Trim().Trim('"'),
            arguments.Length == 0 ? WhisperCppArguments : arguments,
            url.Length == 0 ? DefaultServerUrl : url,
            settings.Get(SettingKeys.DictationServerModel).Trim(),
            language.Length == 0 ? DefaultLanguage : language);
    }

    /// <summary>Was noch fehlt, damit diktiert werden kann; <c>null</c> = alles eingerichtet.</summary>
    public string? MissingSetup() => Mode switch
    {
        DictationMode.Off => "Das Diktat ist ausgeschaltet. Einrichten unter Einstellungen → Diktat.",
        DictationMode.Program when Program.Length == 0 => "Kein Whisper-Programm eingetragen (Einstellungen → Diktat).",
        DictationMode.Program when !File.Exists(Program) => "Whisper-Programm nicht gefunden: " + Program,
        DictationMode.Program when Arguments.Contains("{model}", StringComparison.Ordinal) && Model.Length == 0 =>
            "Kein Whisper-Modell eingetragen (Einstellungen → Diktat).",
        DictationMode.Server when !Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) =>
            "Ungültige Server-Adresse: " + ServerUrl,
        _ => null,
    };
}

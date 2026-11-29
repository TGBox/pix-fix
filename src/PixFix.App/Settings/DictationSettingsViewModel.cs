using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using PixFix.Infrastructure.Settings;
using PixFix.Infrastructure.Speech;

namespace PixFix.App.Settings;

/// <summary>Auswahl im Reiter „Diktat“ (Schlüssel aus <see cref="SettingKeys"/>, Anzeigetext).</summary>
public sealed record DictationModeOption(string Key, string Label);

/// <summary>Reiter „Diktat“: lokales Whisper als Programm oder Server anbinden.</summary>
public sealed class DictationSettingsViewModel : ObservableObject
{
    private readonly SettingsRepository settings;

    public DictationSettingsViewModel(SettingsRepository settings)
    {
        this.settings = settings;
        BrowseProgramCommand = new RelayCommand(BrowseProgram);
        BrowseModelCommand = new RelayCommand(BrowseModel);
        UseWhisperCppCommand = new RelayCommand(() => Arguments = DictationOptions.WhisperCppArguments);
        UsePythonWhisperCommand = new RelayCommand(() => Arguments = DictationOptions.PythonWhisperArguments);
        ResetServerUrlCommand = new RelayCommand(() => ServerUrl = DictationOptions.DefaultServerUrl);
    }

    public IReadOnlyList<DictationModeOption> Modes { get; } =
    [
        new(SettingKeys.DictationModeOff, "Aus"),
        new(SettingKeys.DictationModeProgram, "Whisper-Programm (z. B. whisper.cpp)"),
        new(SettingKeys.DictationModeServer, "Lokaler Whisper-Server (HTTP)"),
    ];

    public RelayCommand BrowseProgramCommand { get; }

    public RelayCommand BrowseModelCommand { get; }

    public RelayCommand UseWhisperCppCommand { get; }

    public RelayCommand UsePythonWhisperCommand { get; }

    public RelayCommand ResetServerUrlCommand { get; }

    public DictationModeOption SelectedMode
    {
        get
        {
            var key = settings.Get(SettingKeys.DictationMode, SettingKeys.DictationModeOff);
            return Modes.FirstOrDefault(m => m.Key == key) ?? Modes[0];
        }
        set
        {
            if (value is not null)
            {
                Save(SettingKeys.DictationMode, value.Key);
            }
        }
    }

    public bool IsProgramMode => SelectedMode.Key == SettingKeys.DictationModeProgram;

    public bool IsServerMode => SelectedMode.Key == SettingKeys.DictationModeServer;

    public string Program
    {
        get => settings.Get(SettingKeys.DictationProgram);
        set => Save(SettingKeys.DictationProgram, value);
    }

    public string Model
    {
        get => settings.Get(SettingKeys.DictationModel);
        set => Save(SettingKeys.DictationModel, value);
    }

    /// <summary>Aufrufparameter; leer gespeichert heißt whisper.cpp-Vorlage, die hier dann auch angezeigt wird.</summary>
    public string Arguments
    {
        get => DictationOptions.Load(settings).Arguments;
        set => Save(SettingKeys.DictationArguments, value);
    }

    public string ServerUrl
    {
        get => DictationOptions.Load(settings).ServerUrl;
        set => Save(SettingKeys.DictationServerUrl, value);
    }

    public string ServerModel
    {
        get => settings.Get(SettingKeys.DictationServerModel);
        set => Save(SettingKeys.DictationServerModel, value);
    }

    public string Language
    {
        get => DictationOptions.Load(settings).Language;
        set => Save(SettingKeys.DictationLanguage, value);
    }

    /// <summary>Prüfergebnis unter den Feldern.</summary>
    public string SetupStatus =>
        DictationOptions.Load(settings).MissingSetup()
        ?? "Eingerichtet. Im Editor auf „Diktieren“ klicken, sprechen und erneut klicken – der Text erscheint an der Cursorposition.";

    public bool IsSetupComplete => DictationOptions.Load(settings).MissingSetup() is null;

    /// <summary>Nach Wiederherstellung oder Import alle Felder neu lesen.</summary>
    public void Reload() => OnPropertyChanged(string.Empty);

    private void Save(string key, string? value)
    {
        settings.Set(key, value?.Trim() ?? string.Empty);
        OnPropertyChanged(string.Empty);
    }

    private void BrowseProgram()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Whisper-Programm auswählen",
            Filter = "Programme|*.exe|Alle Dateien|*.*",
        };
        if (dialog.ShowDialog() == true)
        {
            Program = dialog.FileName;
        }
    }

    private void BrowseModel()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Whisper-Modell auswählen",
            Filter = "Whisper-Modelle|*.bin;*.pt;*.gguf|Alle Dateien|*.*",
        };
        if (dialog.ShowDialog() == true)
        {
            Model = dialog.FileName;
        }
    }
}

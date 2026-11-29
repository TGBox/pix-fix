using System.ComponentModel;
using System.Globalization;
using System.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using PixFix.Infrastructure.Knowledge;
using PixFix.Infrastructure.Legacy;

namespace PixFix.App.Knowledge;

/// <summary>Wissenspaket aus ausgewählten Abschnitten oder dem geöffneten Eintrag erstellen (SPEC F18).</summary>
public partial class KnowledgeExportWindow : Window
{
    private readonly KnowledgeViewModel viewModel;
    private readonly List<SectionRow> rows;
    private CancellationTokenSource? running;

    public KnowledgeExportWindow(KnowledgeViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        rows = viewModel.LoadSections().Where(s => s.EntryCount > 0).Select(s => new SectionRow(s.Name, s.EntryCount)).ToList();
        Sections.ItemsSource = rows;
        if (viewModel.SelectedEntry is { } entry)
        {
            OnlyCurrent.Content = "Nur der geöffnete Eintrag „" + entry.Title + "“";
        }
        else
        {
            OnlyCurrent.Visibility = Visibility.Collapsed;
        }

        Closing += OnClosing;
        UpdateSummary();
    }

    /// <summary>Zeile der Abschnittsliste; das Häkchen wird direkt aus der Liste gesetzt.</summary>
    private sealed class SectionRow(string name, int entryCount)
    {
        public string Name { get; } = name;

        public int EntryCount { get; } = entryCount;

        public bool IsChecked { get; set; }
    }

    private List<string> SelectedIds()
    {
        if (OnlyCurrent.IsChecked == true && viewModel.SelectedEntry is { } current)
        {
            return [current.Id];
        }

        var sections = rows.Where(r => r.IsChecked).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        var archived = IncludeArchived.IsChecked == true;
        return viewModel.AllEntries
            .Where(e => sections.Contains(e.SectionName) && (archived || !e.IsArchived))
            .Select(e => e.Id)
            .ToList();
    }

    private void OnSelectionChanged(object sender, RoutedEventArgs e) => UpdateSummary();

    private void UpdateSummary()
    {
        if (Summary is null || Sections is null)
        {
            return;   // während InitializeComponent
        }

        Sections.IsEnabled = OnlyCurrent.IsChecked != true;
        IncludeArchived.IsEnabled = OnlyCurrent.IsChecked != true;
        var count = SelectedIds().Count;
        Summary.Text = count == 1 ? "1 Eintrag ausgewählt." : count.ToString(CultureInfo.CurrentCulture) + " Einträge ausgewählt.";
        Error.Text = string.Empty;
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var ids = SelectedIds();
        if (ids.Count == 0)
        {
            Error.Text = "Bitte mindestens einen Abschnitt mit Einträgen ankreuzen.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Wissenspaket speichern",
            Filter = KnowledgeTransfer.PackageFilter,
            FileName = KnowledgePackageWriter.DefaultFileName(DateTimeOffset.Now),
            DefaultExt = KnowledgePackageWriter.Extension,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var transfer = viewModel.Transfer;
        using var cts = new CancellationTokenSource();
        running = cts;
        SetBusy(true);
        var progress = new Progress<ImportProgress>(p =>
        {
            Progress.Value = p.Percent;
            ProgressText.Text = p.Message;
        });
        KnowledgePackageResult? result = null;
        try
        {
            var error = await transfer.RunAsync(async () =>
                result = await Task.Run(() => transfer.Packages.Create(dialog.FileName, ids, progress, cts.Token)).ConfigureAwait(true)).ConfigureAwait(true);
            if (error is not null)
            {
                Error.Text = error;
                return;
            }
        }
        catch (OperationCanceledException)
        {
            Error.Text = "Abgebrochen – es wurde kein Paket erstellt.";
            return;
        }
        finally
        {
            running = null;
            SetBusy(false);
        }

        if (result is not null)
        {
            transfer.Logger.LogInformation("Wissenspaket erstellt: {Entries} Einträge, {Files} Dateien", result.EntryCount, result.FileCount);
            MessageBox.Show(
                this,
                string.Create(CultureInfo.CurrentCulture, $"Wissenspaket erstellt und geprüft.\n\n{result.File}\n\n{result.EntryCount} Einträge, {result.Length / 1024.0 / 1024.0:0.0} MB"),
                "PixFix – Wissen exportieren",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            DialogResult = true;
        }
    }

    private void SetBusy(bool busy)
    {
        ExportButton.IsEnabled = !busy;
        CloseButton.Content = busy ? "Abbrechen" : "Schließen";
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            Error.Text = string.Empty;
            Progress.Value = 0;
        }
    }

    /// <summary>Während des Exports bricht Schließen nur ab; das Fenster bleibt offen, bis der Vorgang beendet ist.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (running is { } cts)
        {
            cts.Cancel();
            e.Cancel = true;
        }
    }
}

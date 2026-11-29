using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.Logging;
using PixFix.Infrastructure.Knowledge;
using PixFix.Infrastructure.Legacy;

namespace PixFix.App.Knowledge;

/// <summary>
/// Einträge aus dem Wissenspaket oder der Sicherung eines Kollegen auswählen und übernehmen (SPEC F18). Die Quelle wird beim
/// Öffnen vollständig geprüft; je Eintrag steht, ob er neu, schon vorhanden oder anders als der eigene ist.
/// </summary>
public partial class KnowledgeImportWindow : Window
{
    private readonly KnowledgeViewModel viewModel;
    private readonly string file;
    private List<ImportRow> rows = [];
    private CancellationTokenSource? running;

    public KnowledgeImportWindow(KnowledgeViewModel viewModel, string file)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.file = file;
        SourceText.Text = "Quelle: " + file;
        OriginBox.Text = KnowledgeImporter.CleanOrigin(Path.GetFileNameWithoutExtension(file));
        Closing += OnClosing;
        Loaded += async (_, _) => await InspectAsync().ConfigureAwait(true);
    }

    /// <summary>Wahlmöglichkeit in der Spalte „Was tun“.</summary>
    public sealed record ImportOption(KnowledgeImportChoice Choice, string Text);

    /// <summary>Zeile der Auswahl; die Wahl wird direkt aus der Liste gesetzt.</summary>
    private sealed class ImportRow
    {
        private static readonly ImportOption Skip = new(KnowledgeImportChoice.Skip, "Überspringen");

        public ImportRow(KnowledgeImportCandidate candidate)
        {
            Candidate = candidate;
            switch (candidate.State)
            {
                case KnowledgeImportState.New:
                    var take = new ImportOption(KnowledgeImportChoice.Take, "Übernehmen");
                    Options = [take, Skip];
                    Selected = candidate.IsArchived ? Skip : take;   // archivierte nicht vorausgewählt
                    break;
                case KnowledgeImportState.Different:
                    Options = candidate.LocalIsProtected
                        ? [Skip, new ImportOption(KnowledgeImportChoice.Copy, "Als Kopie übernehmen")]
                        :
                        [
                            Skip,
                            new ImportOption(KnowledgeImportChoice.Copy, "Als Kopie übernehmen"),
                            new ImportOption(KnowledgeImportChoice.Replace, "Meinen ersetzen (→ Papierkorb)"),
                        ];
                    Selected = Skip;
                    break;
                default:
                    Options = [Skip];
                    Selected = Skip;
                    break;
            }
        }

        public KnowledgeImportCandidate Candidate { get; }

        public string Title => Candidate.Title + (Candidate.IsArchived ? " (archiviert)" : string.Empty);

        public string SectionName => Candidate.SectionName;

        public string StateText => Candidate.State switch
        {
            KnowledgeImportState.New => "neu",
            KnowledgeImportState.Same => "schon vorhanden",
            _ => Candidate.LocalIsProtected ? "anders – meiner ist geschützt" : "anders als meiner",
        };

        public IReadOnlyList<ImportOption> Options { get; }

        public ImportOption Selected { get; set; }

        public bool CanChoose => Candidate.State != KnowledgeImportState.Same;
    }

    private async Task InspectAsync()
    {
        var transfer = viewModel.Transfer;
        KnowledgeImportPreview? preview = null;
        var error = await RunAsync((progress, token) => preview = transfer.Importer.Inspect(file, progress, token)).ConfigureAwait(true);
        if (error is not null || preview is null)
        {
            Error.Text = error ?? "Die Datei konnte nicht gelesen werden.";
            return;
        }

        SourceText.Text = $"Quelle: {preview.KindText} vom {preview.Created} – {file}";
        rows = preview.Candidates.Select(c => new ImportRow(c)).ToList();
        Items.ItemsSource = rows;
        UpdateSummary();
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var choices = rows.ToDictionary(r => r.Candidate.Id, r => r.Selected.Choice, StringComparer.Ordinal);
        var replace = choices.Values.Count(c => c == KnowledgeImportChoice.Replace);
        if (replace > 0)
        {
            var question = string.Create(
                CultureInfo.CurrentCulture,
                $"{replace} eigene(r) Eintrag/Einträge werden durch die Fassung des Kollegen ersetzt.\nDie eigene Fassung liegt danach im Papierkorb.\n\nFortfahren?");
            if (MessageBox.Show(this, question, "PixFix – Wissen übernehmen", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            {
                return;
            }
        }

        var transfer = viewModel.Transfer;
        var origin = OriginBox.Text;

        // Kein Eintrag bleibt im Editor offen: Sonst könnte dessen alter Stand nach dem Ersetzen wieder gespeichert werden.
        viewModel.CloseSelectedEntry();
        KnowledgeImportResult? result = null;
        var error = await RunAsync((progress, token) =>
            result = transfer.Importer.Import(file, choices, origin, transfer.SafetyFolder, progress, token)).ConfigureAwait(true);
        if (error is not null || result is null)
        {
            Error.Text = error ?? "Die Übernahme ist fehlgeschlagen. Der eigene Bestand ist unverändert.";
            return;
        }

        transfer.Logger.LogInformation(
            "Wissen übernommen: {Taken} neu, {Copied} als Kopie, {Replaced} ersetzt, {Skipped} übersprungen",
            result.Taken,
            result.Copied,
            result.Replaced,
            result.Skipped);
        viewModel.ReloadAfterImport(result.Total);
        MessageBox.Show(
            this,
            result.ToText(),
            "PixFix – Wissen übernehmen",
            MessageBoxButton.OK,
            result.Warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        DialogResult = true;
    }

    /// <summary>
    /// Führt einen Schritt im Hintergrund mit Fortschrittsanzeige aus. Liefert eine Meldung, wenn er nicht starten konnte,
    /// fehlgeschlagen ist oder abgebrochen wurde; <c>null</c> bei Erfolg.
    /// </summary>
    private async Task<string?> RunAsync(Action<IProgress<ImportProgress>, CancellationToken> step)
    {
        using var cts = new CancellationTokenSource();
        running = cts;
        SetBusy(true);

        // Hier anlegen, nicht im Hintergrund: Progress<T> meldet auf dem Thread, auf dem es entstanden ist.
        var progress = new Progress<ImportProgress>(p =>
        {
            Progress.Value = p.Percent;
            ProgressText.Text = p.Message;
        });
        try
        {
            return await viewModel.Transfer.RunAsync(() => Task.Run(() => step(progress, cts.Token))).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return "Abgebrochen – der eigene Bestand ist unverändert.";
        }
        finally
        {
            running = null;
            SetBusy(false);
        }
    }

    private void OnChoiceChanged(object sender, SelectionChangedEventArgs e) => UpdateSummary();

    private void UpdateSummary()
    {
        if (Summary is null)
        {
            return;   // während InitializeComponent
        }

        var total = rows.Count;
        var fresh = rows.Count(r => r.Candidate.State == KnowledgeImportState.New);
        var same = rows.Count(r => r.Candidate.State == KnowledgeImportState.Same);
        var different = total - fresh - same;
        var chosen = rows.Count(r => r.Selected.Choice != KnowledgeImportChoice.Skip);
        Summary.Text = string.Create(
            CultureInfo.CurrentCulture,
            $"{total} Einträge in der Quelle: {fresh} neu, {same} schon vorhanden, {different} anders als bei mir. Ausgewählt: {chosen}.");
        ImportButton.IsEnabled = running is null && chosen > 0;
        Error.Text = string.Empty;
    }

    private void SetBusy(bool busy)
    {
        ImportButton.IsEnabled = !busy && rows.Any(r => r.Selected.Choice != KnowledgeImportChoice.Skip);
        Items.IsEnabled = !busy;
        OriginBox.IsEnabled = !busy;
        CloseButton.Content = busy ? "Abbrechen" : "Schließen";
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            Error.Text = string.Empty;
            Progress.Value = 0;
        }
    }

    private void OnListSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Rand, Rahmen und senkrechte Bildlaufleiste abziehen; der Titel bekommt den Rest, mindestens 160 px.
        var available = Items.ActualWidth - SectionColumn.Width - StateColumn.Width - ChoiceColumn.Width - SystemParameters.VerticalScrollBarWidth - 12;
        TitleColumn.Width = Math.Max(160, available);
    }

    /// <summary>Während Prüfung oder Übernahme bricht Schließen nur ab; das Fenster bleibt offen, bis der Schritt beendet ist.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (running is { } cts)
        {
            cts.Cancel();
            e.Cancel = true;
        }
    }
}

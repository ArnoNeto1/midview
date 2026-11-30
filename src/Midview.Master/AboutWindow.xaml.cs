using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Midview.Master;

// "Sobre" (the title bar): this PC's version, the newest one published, the
// site, the newest setup to download, and what every version brought
// (ReleaseNotes), newest first. A teacher's suggestion: a way from the
// program to the site and the new installer, and a history of the versions.
public partial class AboutWindow : MidviewWindow
{
    private static readonly CultureInfo Brazil = CultureInfo.GetCultureInfo("pt-BR");

    private readonly Action _openTeacherUpdate;
    private readonly CancellationTokenSource _closing = new();

    // openTeacherUpdate: Máquinas da sala → Atualizações, which updates this PC.
    public AboutWindow(Action openTeacherUpdate)
    {
        InitializeComponent();
        _openTeacherUpdate = openTeacherUpdate;
        VersionTextBlock.Text = $"Versão deste computador: {TeacherUpdate.CurrentVersion}";
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<ReleaseNotes.Release> releases;
        try
        {
            using var client = TeacherUpdate.CreateClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            releases = await ReleaseNotes.FetchAsync(client, timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or OperationCanceledException)
        {
            if (_closing.IsCancellationRequested)
            {
                return;
            }
            LatestTextBlock.Text = "Não deu para ver a versão mais nova (este computador está sem internet?).";
            NotesStatusTextBlock.Text = "Não deu para buscar as novidades no GitHub. Elas também estão no site do Midview.";
            return;
        }
        if (_closing.IsCancellationRequested)
        {
            return;
        }
        ShowLatest(releases.FirstOrDefault());
        ShowNotes(releases);
    }

    private void OnClosed(object? sender, EventArgs e) => _closing.Cancel();

    private void ShowLatest(ReleaseNotes.Release? latest)
    {
        var current = TeacherUpdate.CurrentVersion;
        if (latest is null)
        {
            LatestTextBlock.Text = "Nenhuma versão publicada no GitHub.";
            return;
        }
        switch (TeacherUpdate.Compare(current, latest.Version))
        {
            case TeacherUpdate.Standing.Newer:
                LatestTextBlock.Text = $"Já saiu a versão {latest.Version}{On(latest.Published)}. "
                    + "Atualize por \"Atualizar professor\" ou baixe o instalador.";
                LatestTextBlock.Foreground = (Brush)FindResource("WarningBrush");
                UpdateButton.Content = $"Atualizar para a {latest.Version}...";
                UpdateButton.Style = (Style)FindResource("PrimaryButton");
                break;
            case TeacherUpdate.Standing.Same:
                LatestTextBlock.Text = $"É a versão mais nova{On(latest.Published, ", publicada em ")}.";
                break;
            default:
                LatestTextBlock.Text = $"Mais nova que a publicada no GitHub ({latest.Version}).";
                break;
        }
    }

    private void ShowNotes(IReadOnlyList<ReleaseNotes.Release> releases)
    {
        NotesPanel.Children.Clear();
        if (releases.Count == 0)
        {
            NotesPanel.Children.Add(new TextBlock { Text = "Nenhuma versão publicada ainda.", Style = (Style)FindResource("Hint") });
            return;
        }
        var current = TeacherUpdate.CurrentVersion;
        for (var i = 0; i < releases.Count; i++)
        {
            if (i > 0)
            {
                NotesPanel.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 14, 0, 14),
                    Background = (Brush)FindResource("LineBrush"),
                });
            }
            AddRelease(releases[i], releases[i].Version == current);
        }
    }

    private void AddRelease(ReleaseNotes.Release release, bool installed)
    {
        var title = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        title.Inlines.Add(new Run($"Versão {release.Version}") { FontSize = 15, FontWeight = FontWeights.SemiBold });
        if (release.Published is { } published)
        {
            title.Inlines.Add(new Run("  ·  " + published.ToLocalTime().ToString("d 'de' MMMM 'de' yyyy", Brazil))
            {
                Foreground = (Brush)FindResource("TextMutedBrush"),
            });
        }
        if (installed)
        {
            title.Inlines.Add(new Run("  ·  instalada neste computador") { Foreground = (Brush)FindResource("AccentTextBrush") });
        }
        NotesPanel.Children.Add(title);

        if (release.Blocks.Count == 0)
        {
            NotesPanel.Children.Add(new TextBlock { Text = "Sem notas para esta versão.", Style = (Style)FindResource("Hint") });
            return;
        }
        foreach (var block in release.Blocks)
        {
            NotesPanel.Children.Add(BlockView(block));
        }
    }

    private FrameworkElement BlockView(ReleaseNotes.Block block)
    {
        var text = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 19,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        foreach (var run in block.Runs)
        {
            text.Inlines.Add(new Run(run.Text) { FontWeight = run.Bold ? FontWeights.SemiBold : FontWeights.Normal });
        }
        switch (block.Kind)
        {
            case ReleaseNotes.BlockKind.Heading:
                text.FontWeight = FontWeights.SemiBold;
                text.Foreground = (Brush)FindResource("AccentTextBrush");
                text.Margin = new Thickness(0, 6, 0, 4);
                return text;
            case ReleaseNotes.BlockKind.Bullet:
            case ReleaseNotes.BlockKind.Numbered:
                var marker = new TextBlock
                {
                    Text = block.Kind == ReleaseNotes.BlockKind.Bullet ? "●" : block.Marker,
                    FontSize = block.Kind == ReleaseNotes.BlockKind.Bullet ? 7 : 12,
                    Foreground = (Brush)FindResource("ConfigurarBrush"),
                    Width = 18,
                    LineHeight = 19,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                };
                var item = new DockPanel { Margin = new Thickness(2, 0, 0, 6) };
                DockPanel.SetDock(marker, Dock.Left);
                item.Children.Add(marker);
                item.Children.Add(text);
                return item;
            default:
                text.Margin = new Thickness(0, 0, 0, 6);
                return text;
        }
    }

    // ", de 25/11/2026" (or with another lead-in); empty without a date.
    private static string On(DateTimeOffset? published, string before = ", de ") =>
        published is { } at ? before + at.ToLocalTime().ToString("dd/MM/yyyy", Brazil) : string.Empty;

    private void OnSiteClicked(object sender, RoutedEventArgs e) => Open(ReleaseNotes.SiteUrl);

    private void OnDownloadClicked(object sender, RoutedEventArgs e) => Open(ReleaseNotes.LatestSetupUrl);

    private void OnUpdateClicked(object sender, RoutedEventArgs e) => _openTeacherUpdate();

    // In the teacher's browser.
    private void Open(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
            ProblemTextBlock.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ProblemTextBlock.Text = $"O navegador não abriu. O endereço é {address}";
            ProblemTextBlock.Visibility = Visibility.Visible;
        }
    }
}

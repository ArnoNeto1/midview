using System.Windows;
using Midview.Protocol;

namespace Midview.Master;

// One line of "Downloads da aula".
public sealed record DownloadRow(
    string Machine, string FileName, string Size, string Site, bool SiteUnknown,
    string Folder, string FolderPath, string Time, bool IsProgram)
{
    public static DownloadRow Of(string machine, DownloadEvent e) => new(
        machine, e.FileName, ClassFolderText.Size(e.Size), DownloadText.Site(e), e.Site is null,
        e.FolderLabel is { Length: > 0 } label ? label : e.Folder, e.Folder,
        e.TimeUtc.ToLocalTime().ToString("HH:mm"), DownloadText.IsProgram(e.FileName));
}

// "Downloads da aula": every download the teacher heard of today (DownloadDay),
// the newest on top, whatever the notice setting. Opened from a notice or a
// tile's menu; MainWindow refreshes it as more arrive.
public partial class DownloadsWindow : MidviewWindow
{
    private readonly Func<IReadOnlyList<(string Machine, DownloadEvent Event)>> _all;
    private readonly Action<string> _viewScreen;

    public DownloadsWindow(Func<IReadOnlyList<(string Machine, DownloadEvent Event)>> all, Action<string> viewScreen)
    {
        InitializeComponent();
        _all = all;
        _viewScreen = viewScreen;
        Refresh();
    }

    public void Refresh() => ShowRows(_all()
        .Select((item, index) => (item, index))
        // The newest on top; the order heard in breaks a tie.
        .OrderByDescending(x => x.item.Event.TimeUtc).ThenByDescending(x => x.index)
        .Select(x => DownloadRow.Of(x.item.Machine, x.item.Event))
        .ToList());

    public void ShowRows(IReadOnlyList<DownloadRow> rows)
    {
        RowsList.ItemsSource = rows;
        EmptyTextBlock.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var programs = rows.Count(row => row.IsProgram);
        CountTextBlock.Text = rows.Count switch
        {
            0 => "Nenhum download hoje",
            1 => "1 download hoje",
            _ => $"{rows.Count} downloads hoje",
        } + programs switch
        {
            0 => "",
            1 => " · 1 programa ou compactado",
            _ => $" · {programs} programas ou compactados",
        };
    }

    private void OnViewScreenClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is DownloadRow row)
        {
            _viewScreen(row.Machine);
        }
    }
}

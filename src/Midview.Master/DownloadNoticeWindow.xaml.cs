using System.Windows;
using System.Windows.Input;

namespace Midview.Master;

// A corner notice of a student's download: over the other windows, without
// taking the focus, and not in the taskbar. It has no Owner, so it shows with
// the Midview minimized too. When it goes, and where, is MainWindow's
// (DownloadNotices); the window only says what happened and passes on clicks
// and the mouse over it (Hold).
public partial class DownloadNoticeWindow : MidviewWindow
{
    private readonly Action _viewScreen;
    private readonly Action _viewAll;
    private readonly Action<bool> _hold;
    private readonly Action _dismiss;

    public DownloadNoticeWindow(NoticeContent content, Action viewScreen, Action viewAll, Action<bool> hold, Action dismiss)
    {
        InitializeComponent();
        _viewScreen = viewScreen;
        _viewAll = viewAll;
        _hold = hold;
        _dismiss = dismiss;
        ShowContent(content);
    }

    public string Machine { get; private set; } = "";

    public void ShowContent(NoticeContent content)
    {
        Machine = content.Machine;
        TitleTextBlock.Text = content.Title;
        DetailTextBlock.Text = content.Detail;
    }

    // Its place: the corner of the work area, slot 0 at the bottom, the
    // others stacked above it.
    public void PlaceAt(Rect workArea, double bottom)
    {
        Left = workArea.Right - Width - Gap;
        Top = bottom - ActualHeightOrMeasured();
    }

    public const double Gap = 12;

    public double ActualHeightOrMeasured()
    {
        if (ActualHeight > 0)
        {
            return ActualHeight;
        }
        // Not shown yet: as tall as its content at its width.
        if (Content is UIElement content)
        {
            content.Measure(new Size(Width, double.PositiveInfinity));
            return content.DesiredSize.Height;
        }
        return 0;
    }

    private void OnMouseEnter(object sender, MouseEventArgs e) => _hold(true);

    private void OnMouseLeave(object sender, MouseEventArgs e) => _hold(false);

    private void OnViewScreenClicked(object sender, RoutedEventArgs e)
    {
        _viewScreen();
        _dismiss();
    }

    private void OnViewAllClicked(object sender, RoutedEventArgs e)
    {
        _viewAll();
        _dismiss();
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => _dismiss();
}

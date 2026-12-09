using System.Windows;
using System.Windows.Threading;
using Midview.Protocol;

namespace Midview.Master;

// "Avisar de downloads": each student PC tells the teacher of the files it
// downloads (DownloadWatchKeeper, one per tile, alongside its poller). Every
// one goes to the day's list (DownloadDay, "Downloads da aula"); those the
// setting lets through (DownloadText.Alerts) also raise a corner notice
// (DownloadNotices, DownloadNoticeWindow) and the tile's badge, until the
// teacher opens the list.
public partial class MainWindow
{
    // The tile menu's "Downloads..." (MainWindow.xaml).
    private const string DownloadsUid = "downloads";

    // Space between two notices stacked in the corner.
    private const double NoticeSpacing = 8;

    private readonly DownloadDay _downloadDay = new(DownloadDay.DefaultPath, () => DateTime.Now);
    private readonly Dictionary<MachineTile, DownloadWatchKeeper> _downloadWatches = new();
    // The corner's notices, the oldest (at the bottom) first.
    private readonly List<DownloadNoticeWindow> _noticeWindows = new();
    private DownloadAlerts _downloadAlerts;
    private DownloadNotices? _downloadNotices;
    private DispatcherTimer? _noticeTimer;
    private DownloadsWindow? _downloadsWindow;

    private DownloadNotices Notices => _downloadNotices ??= new DownloadNotices(
        ShowNotice, UpdateNotice, HideNotice, () => DateTime.UtcNow);

    // "Avisar de downloads" (Máquinas da sala → Avançado): from the next
    // download on, and the badges at once; kept in grid-view.json.
    public DownloadAlerts DownloadAlerts
    {
        get => _downloadAlerts;
        set
        {
            if (value == _downloadAlerts)
            {
                return;
            }
            _downloadAlerts = value;
            SaveGridView();
            foreach (var tile in _tiles)
            {
                ShowDownloadBadge(tile);
            }
        }
    }

    // Next to the tile's poller (InsertTile); the badge shows what is still
    // unseen from earlier today.
    private void StartDownloadWatch(MachineTile tile)
    {
        ShowDownloadBadge(tile);
        var machine = tile.Machine;
        if (!DownloadWatchKeeper.AppliesTo(machine) || machine.AgentThumbprint is not { } agentThumbprint)
        {
            return;
        }
        var keeper = new DownloadWatchKeeper(machine, agentThumbprint, _masterCertificate, () => _downloadDay.LastSeen(machine.Name));
        // On the keeper's thread: the day's file is written there, only the
        // screen's part goes to the UI thread. The first answer of each
        // connection is what the PC downloaded while this Master wasn't
        // listening (closed, or the PC not reachable yet, e.g. still waking
        // up): the list and the badge get it, the corner doesn't. Told by the
        // connection, not by the downloads' own times: a student PC's clock
        // may be off.
        keeper.Received += (events, firstAnswer) =>
        {
            var live = !firstAnswer;
            var added = _downloadDay.Add(machine.Name, events);
            if (added.Count > 0)
            {
                var heard = added.Select(item => item.Event).ToList();
                Dispatcher.InvokeAsync(() => OnDownloadsHeard(tile, heard, live));
            }
        };
        _downloadWatches[tile] = keeper;
        keeper.Start();
    }

    // With the tile's poller (RemoveTileAt, OnWindowClosed).
    private void StopDownloadWatch(MachineTile tile)
    {
        if (_downloadWatches.Remove(tile, out var keeper))
        {
            keeper.Dispose();
        }
    }

    private void StopDownloadWatches()
    {
        foreach (var keeper in _downloadWatches.Values)
        {
            keeper.Dispose();
        }
        _downloadWatches.Clear();
        _noticeTimer?.Stop();
        // Out of the list first: a notice closing then lets no other in.
        var windows = _noticeWindows.ToList();
        _noticeWindows.Clear();
        foreach (var window in windows)
        {
            window.Close();
        }
    }

    private void OnDownloadsHeard(MachineTile tile, IReadOnlyList<DownloadEvent> events, bool live)
    {
        _downloadsWindow?.Refresh();
        // A tile removed meanwhile, or the Master closing: the list has it,
        // nothing else to show.
        if (!_downloadWatches.ContainsKey(tile))
        {
            return;
        }
        ShowDownloadBadge(tile);
        Notices.Arrived(tile.Machine.Name, events.Where(e => DownloadText.Alerts(e, _downloadAlerts)).ToList(), live);
    }

    private void ShowDownloadBadge(MachineTile tile) =>
        tile.DownloadBadge = DownloadText.Badge(
            _downloadDay.Unseen(tile.Machine.Name, e => DownloadText.Alerts(e, _downloadAlerts)));

    // ---- The corner notices ----

    private void ShowNotice(NoticeContent content)
    {
        var machine = content.Machine;
        var window = new DownloadNoticeWindow(content,
            viewScreen: () => ViewScreenOf(machine),
            viewAll: OpenDownloadsWindow,
            hold: held => Notices.Hold(machine, held),
            dismiss: () => Notices.Dismiss(machine));
        _noticeWindows.Add(window);
        // Placed before it shows, again once its height is known.
        StackNotices();
        window.SizeChanged += (_, _) => StackNotices();
        // Closed some other way (Alt+F4): its place goes to the next. Out of
        // the list first, so the hide that Dismiss calls doesn't close it again
        // (closing a closed window throws).
        window.Closed += (_, _) =>
        {
            if (_noticeWindows.Remove(window))
            {
                StackNotices();
                Notices.Dismiss(machine);
            }
        };
        window.Show();
        if (_noticeTimer is null)
        {
            _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _noticeTimer.Tick += (_, _) => Notices.Tick();
        }
        _noticeTimer.Start();
    }

    private void UpdateNotice(NoticeContent content)
    {
        if (NoticeOf(content.Machine) is { } window)
        {
            window.ShowContent(content);
        }
    }

    private void HideNotice(NoticeContent content)
    {
        if (NoticeOf(content.Machine) is { } window)
        {
            _noticeWindows.Remove(window);
            window.Close();
            StackNotices();
        }
        if (_noticeWindows.Count == 0)
        {
            _noticeTimer?.Stop();
        }
    }

    private DownloadNoticeWindow? NoticeOf(string machine) =>
        _noticeWindows.FirstOrDefault(window => string.Equals(window.Machine, machine, StringComparison.OrdinalIgnoreCase));

    // In the bottom-right corner of the work area of the screen the Midview
    // is on, the oldest at the bottom.
    private void StackNotices()
    {
        var work = ViewWindowFit.WorkArea(this);
        var bottom = work.Bottom - DownloadNoticeWindow.Gap;
        foreach (var window in _noticeWindows)
        {
            window.PlaceAt(work, bottom);
            bottom -= window.ActualHeightOrMeasured() + NoticeSpacing;
        }
    }

    // ---- "Ver a tela" and "Downloads da aula" ----

    private void ViewScreenOf(string machine)
    {
        if (_tiles.FirstOrDefault(tile => string.Equals(tile.Machine.Name, machine, StringComparison.OrdinalIgnoreCase)) is { } tile)
        {
            BringBack(this);
            OpenScreen(tile, control: false);
        }
    }

    private void OnDownloadsMachineClicked(object sender, RoutedEventArgs e) => OpenDownloadsWindow();

    // Opening it is looking at them: the badges go.
    private void OpenDownloadsWindow()
    {
        BringBack(this);
        ShowOnce("downloads", Array.Empty<KnownMachine>(), () =>
        {
            var window = new DownloadsWindow(() => _downloadDay.All, ViewScreenOf) { Owner = this };
            window.Closed += (_, _) => _downloadsWindow = null;
            _downloadsWindow = window;
            return window;
        });
        _downloadDay.MarkSeen();
        foreach (var tile in _tiles)
        {
            tile.DownloadBadge = "";
        }
    }
}

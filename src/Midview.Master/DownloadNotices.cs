using Midview.Protocol;

namespace Midview.Master;

// What one corner notice says.
public sealed record NoticeContent(string Machine, string Title, string Detail);

// Which download notices are on screen, and when they go. Pure: the windows
// are the show/update/hide callbacks, and the clock is now (MainWindow ticks
// it). At most MaxShown at a time, one per machine: news from a machine whose
// notice is up updates it ("ALUNO-07 baixou 3 arquivos") and starts its time
// again. A notice goes after DisplayTime, never while the mouse is over it
// (Hold). Others wait for a free place, but one that waited its whole time
// away is dropped: the list still has it. A backlog (live false: downloads
// from while the Master wasn't listening) shows nothing. Not thread-safe:
// the UI thread only.
public sealed class DownloadNotices
{
    public static readonly TimeSpan DisplayTime = TimeSpan.FromSeconds(8);

    public const int MaxShown = 3;

    private sealed class Notice
    {
        public required string Machine { get; init; }
        public List<DownloadEvent> Events { get; } = new();
        public DateTime Since { get; set; }
        public bool Held { get; set; }

        public NoticeContent Content
        {
            get
            {
                var last = Events[^1];
                return new NoticeContent(Machine, DownloadText.Title(Machine, Events),
                    DownloadText.Detail(last, last.TimeUtc.ToLocalTime()));
            }
        }
    }

    private readonly Action<NoticeContent> _show;
    private readonly Action<NoticeContent> _update;
    private readonly Action<NoticeContent> _hide;
    private readonly Func<DateTime> _now;
    private readonly List<Notice> _shown = new();
    private readonly List<Notice> _waiting = new();

    public DownloadNotices(Action<NoticeContent> show, Action<NoticeContent> update, Action<NoticeContent> hide, Func<DateTime> now)
    {
        _show = show;
        _update = update;
        _hide = hide;
        _now = now;
    }

    // The downloads the setting lets raise a notice (DownloadText.Alerts).
    public void Arrived(string machine, IReadOnlyList<DownloadEvent> events, bool live)
    {
        if (!live || events.Count == 0)
        {
            return;
        }
        var now = _now();
        if (Find(_shown, machine) is { } shown)
        {
            shown.Events.AddRange(events);
            shown.Since = now;
            _update(shown.Content);
            return;
        }
        var waiting = Find(_waiting, machine);
        if (waiting is null)
        {
            waiting = new Notice { Machine = machine };
            _waiting.Add(waiting);
        }
        waiting.Events.AddRange(events);
        waiting.Since = now;
        Fill();
    }

    // Hides the notices whose time is up and lets the waiting ones in.
    public void Tick()
    {
        var now = _now();
        foreach (var notice in _shown.Where(n => !n.Held && now - n.Since >= DisplayTime).ToList())
        {
            Hide(notice);
        }
        Fill();
    }

    // The mouse is over the notice (held) or left it: a full time from then.
    public void Hold(string machine, bool held)
    {
        if (Find(_shown, machine) is { } notice)
        {
            notice.Held = held;
            notice.Since = _now();
        }
    }

    // The teacher closed it, or chose one of its buttons.
    public void Dismiss(string machine)
    {
        if (Find(_shown, machine) is { } notice)
        {
            Hide(notice);
            Fill();
        }
    }

    private void Hide(Notice notice)
    {
        _shown.Remove(notice);
        _hide(notice.Content);
    }

    private void Fill()
    {
        var now = _now();
        _waiting.RemoveAll(n => now - n.Since >= DisplayTime);
        while (_shown.Count < MaxShown && _waiting.Count > 0)
        {
            var next = _waiting[0];
            _waiting.RemoveAt(0);
            next.Since = now;
            _shown.Add(next);
            _show(next.Content);
        }
    }

    private static Notice? Find(List<Notice> notices, string machine) =>
        notices.FirstOrDefault(n => string.Equals(n.Machine, machine, StringComparison.OrdinalIgnoreCase));
}

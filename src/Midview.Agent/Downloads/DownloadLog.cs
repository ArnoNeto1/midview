using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Midview.Protocol;

namespace Midview.Agent;

// The day's browser downloads, numbered. Keeps only today's events (at most MaxEvents)
// on disk; the sequence number never goes back, across days or restarts. A new or
// lost file starts the numbers at the clock (seconds since year 1), so a teacher who
// heard larger numbers from this PC before (an older install) still hears the new ones.
public sealed class DownloadLog
{
    public const int MaxEvents = 500;

    private sealed class Entry
    {
        public long FileId { get; set; }
        public string Day { get; set; } = "";
        public string? HostUrl { get; set; }
        public DownloadEvent Event { get; set; } = null!;
    }

    private sealed class State
    {
        public long LastSeq { get; set; }
        public List<Entry> Entries { get; set; } = new();
    }

    private static readonly Regex LastSeqText = new("\"lastSeq\"\\s*:\\s*(\\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly string _path;
    private readonly Func<DateTime> _localNow;
    private readonly object _lock = new();
    private readonly Action<string>? _log;
    private bool _saveFailing;
    private State _state;

    public event Action<DownloadEvent>? Added;

    public DownloadLog(string path, Func<DateTime> localNow, Action<string>? log = null)
    {
        _path = path;
        _localNow = localNow;
        _log = log;
        _state = Load();
        lock (_lock) Prune();
    }

    // Returns the new event, or null when it was already logged (same file ID, or the
    // same file copied or saved again from the same source the same day: same name
    // or same size).
    public DownloadEvent? Add(DownloadCandidate c, long fileId, long size, string user)
    {
        DownloadEvent ev;
        lock (_lock)
        {
            Prune();
            var now = _localNow();
            var day = DayOf(now);
            foreach (var e in _state.Entries)
            {
                if (e.FileId == fileId) return null;
                if (c.HostUrl != null && e.Day == day && e.HostUrl == c.HostUrl
                    && (e.Event.Size == size
                        || string.Equals(e.Event.FileName, c.FileName, StringComparison.OrdinalIgnoreCase)))
                    return null;
            }

            ev = new DownloadEvent(++_state.LastSeq, c.FileName, c.Folder, c.FolderLabel, size,
                c.Site, now.ToUniversalTime(), user);
            _state.Entries.Add(new Entry { FileId = fileId, Day = day, HostUrl = c.HostUrl, Event = ev });
            if (_state.Entries.Count > MaxEvents)
                _state.Entries.RemoveRange(0, _state.Entries.Count - MaxEvents);
            Save();
        }
        // Raised outside the lock so a subscriber may call Since.
        Added?.Invoke(ev);
        return ev;
    }

    public IReadOnlyList<DownloadEvent> Since(long lastSeen)
    {
        lock (_lock)
        {
            Prune();
            return _state.Entries.Where(e => e.Event.Seq > lastSeen).Select(e => e.Event).ToList();
        }
    }

    // A teacher has heard numbers up to seen from this PC, more than this log ever
    // handed out (its file was lost, or the PC was reinstalled under the same name):
    // numbering goes on above seen, and today's events are numbered again above it
    // too, in order, so they still reach that teacher.
    public void CatchUpTo(long seen)
    {
        lock (_lock)
        {
            Prune();
            if (seen <= _state.LastSeq) return;
            _state.LastSeq = seen;
            foreach (var e in _state.Entries)
                e.Event = e.Event with { Seq = ++_state.LastSeq };
            Save();
        }
    }

    private static string DayOf(DateTime t) => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void Prune()
    {
        var day = DayOf(_localNow());
        if (_state.Entries.RemoveAll(e => e.Day != day) > 0) Save();
    }

    private State Load()
    {
        string text;
        try
        {
            if (!File.Exists(_path)) return new State { LastSeq = ClockFloor() };
            text = File.ReadAllText(_path);
        }
        catch (Exception e)
        {
            // Cannot read the file: it may hold a higher number than we know, so
            // never restart at 1.
            _log?.Invoke("downloads log unreadable: " + e.Message);
            return new State { LastSeq = ClockFloor() };
        }

        try
        {
            var s = JsonSerializer.Deserialize<State>(text);
            if (s != null && s.Entries.All(e => e.Event != null)) return s;
        }
        catch (JsonException) { }

        // Unreadable: start empty, but never hand out a number already used.
        var m = LastSeqText.Match(text);
        var floor = m.Success && long.TryParse(m.Groups[1].Value, out var v)
            ? v
            : ClockFloor();
        return new State { LastSeq = floor };
    }

    // Seconds since year 1: larger than any number an earlier install handed out,
    // unless it logged more downloads than seconds went by.
    private static long ClockFloor() => DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond;

    // Temp file + move, so a crash never leaves a half-written log.
    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_state));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e)
        {
            // Keep the in-memory state; report only the first failure after a success.
            if (!_saveFailing) _log?.Invoke("downloads log not saved: " + e.Message);
            _saveFailing = true;
            return;
        }
        _saveFailing = false;
    }
}

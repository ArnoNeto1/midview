using System.Globalization;
using System.IO;
using System.Text.Json;
using Midview.Protocol;

namespace Midview.Master;

// The downloads the teacher has heard of today, kept in downloads-hoje.json so
// closing and reopening the Master the same day loses nothing. A new (local)
// day starts the list empty, but the number each machine got to (LastSeen) is
// kept for good: it is what the Master asks the Agent to continue after, so it
// never goes back. Thread-safe: the keepers' threads Add, the window reads.
// A file that can't be read or written is not an error: the state in memory
// carries on.
public sealed class DownloadDay
{
    public static string DefaultPath => Path.Combine(MasterData.Folder, "downloads-hoje.json");

    private sealed record Entry(string Machine, DownloadEvent Event);

    private sealed class State
    {
        public string Day { get; set; } = "";
        public Dictionary<string, long> LastSeen { get; set; } = new();
        public Dictionary<string, long> Shown { get; set; } = new();
        public List<Entry> Events { get; set; } = new();
    }

    private readonly string _path;
    private readonly Func<DateTime> _localNow;
    private readonly object _gate = new();
    private State _state;

    public DownloadDay(string path, Func<DateTime> localNow)
    {
        _path = path;
        _localNow = localNow;
        _state = Load(path);
        lock (_gate)
        {
            RollOver();
        }
    }

    public long LastSeen(string machine)
    {
        lock (_gate)
        {
            RollOver();
            return _state.LastSeen.GetValueOrDefault(machine);
        }
    }

    // Keeps (and returns) only what is after the last number heard from that
    // machine: a reconnect can send the same events again.
    public IReadOnlyList<(string Machine, DownloadEvent Event)> Add(string machine, IReadOnlyList<DownloadEvent> events)
    {
        lock (_gate)
        {
            RollOver();
            var last = _state.LastSeen.GetValueOrDefault(machine);
            var added = new List<(string, DownloadEvent)>();
            foreach (var item in events)
            {
                if (item.Seq <= last)
                {
                    continue;
                }
                last = item.Seq;
                _state.Events.Add(new Entry(machine, item));
                added.Add((machine, item));
            }
            if (added.Count > 0)
            {
                _state.LastSeen[machine] = last;
                Save();
            }
            return added;
        }
    }

    public IReadOnlyList<(string Machine, DownloadEvent Event)> All
    {
        get
        {
            lock (_gate)
            {
                RollOver();
                return _state.Events.Select(e => (e.Machine, e.Event)).ToList();
            }
        }
    }

    // How many of that machine's downloads the teacher hasn't looked at yet.
    public int Unseen(string machine) => Unseen(machine, _ => true);

    // Only those that count (the badge counts those the setting alerts of).
    public int Unseen(string machine, Func<DownloadEvent, bool> counts)
    {
        lock (_gate)
        {
            RollOver();
            var shown = _state.Shown.GetValueOrDefault(machine);
            return _state.Events.Count(e => e.Machine == machine && e.Event.Seq > shown && counts(e.Event));
        }
    }

    // The teacher looked at the list: everything so far counts as seen.
    public void MarkSeen()
    {
        lock (_gate)
        {
            RollOver();
            foreach (var (machine, last) in _state.LastSeen)
            {
                _state.Shown[machine] = last;
            }
            Save();
        }
    }

    private void RollOver()
    {
        var today = _localNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (_state.Day == today)
        {
            return;
        }
        _state.Day = today;
        _state.Events.Clear();
        _state.Shown.Clear();
        Save();
    }

    private static State Load(string path)
    {
        try
        {
            if (JsonSerializer.Deserialize<State>(File.ReadAllText(path)) is not { } state
                || state.Events is null || state.LastSeen is null || state.Shown is null)
            {
                return new State();
            }
            // A hand-edited or damaged file may hold empty entries: the window
            // would trip on them.
            state.Events.RemoveAll(e => e?.Event is null || e.Machine is null);
            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new State();
        }
    }

    // Atomic (temp file, then move), like the Master's other files.
    private void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            var tempPath = _path + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(_state));
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kept in memory; the next change tries the file again.
        }
    }
}

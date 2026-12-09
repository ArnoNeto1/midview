using System.Collections.Concurrent;

namespace Midview.Agent;

// Notices files a browser brings from the internet, anywhere on the PC, and adds
// them to the day's downloads. Reads each fixed NTFS volume's change journal from
// where it was at Start (nothing from before); a volume whose journal can't be
// read leaves the student's profile folder watched instead, when the profile is
// on that volume. One background
// thread, the only one that adds to the log. Nothing while no student is logged on.
public sealed class DownloadWatcher : IDisposable
{
    // Opens a volume's journal (UsnJournal.TryOpen); a test can make it fail.
    internal delegate UsnVolume? VolumeOpener(string volume, out string? error);

    private static readonly TimeSpan Idle = TimeSpan.FromMilliseconds(500);
    // Fallback: a file is read once nothing has changed it for this long.
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan StudentRecheck = TimeSpan.FromSeconds(5);

    private readonly DownloadLog _downloads;
    private readonly Func<(string User, StudentFolders Folders)?> _student;
    private readonly string[] _volumes;
    private readonly Action<string> _log;
    private readonly VolumeOpener _openVolume;
    private readonly List<UsnVolume> _open = new();
    // Volumes ("C:") whose journal can't be read: a profile on one is watched instead.
    private readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly ManualResetEventSlim _stop = new();
    private Thread? _thread;
    private FileSystemWatcher? _fallback;
    private string? _fallbackRoot;
    private DateTime _studentCheckedAt = DateTime.MinValue;
    private string? _lastError;

    public DownloadWatcher(
        DownloadLog downloads, Func<(string User, StudentFolders Folders)?> student,
        IEnumerable<string> volumes, Action<string> log)
        : this(downloads, student, volumes, log, UsnJournal.TryOpen)
    {
    }

    internal DownloadWatcher(
        DownloadLog downloads, Func<(string User, StudentFolders Folders)?> student,
        IEnumerable<string> volumes, Action<string> log, VolumeOpener openVolume)
    {
        _openVolume = openVolume;
        _downloads = downloads;
        _student = student;
        _volumes = volumes.ToArray();
        _log = log;
    }

    // The fixed NTFS volumes ("C:\"), the ones a student can save to.
    public static IReadOnlyList<string> FixedNtfsVolumes()
    {
        var volumes = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType == DriveType.Fixed && drive.IsReady && drive.DriveFormat == "NTFS")
                    volumes.Add(drive.RootDirectory.FullName);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return volumes;
    }

    // Opens the journals here, so what happens after Start is what gets seen.
    public void Start()
    {
        if (_thread != null) return;
        foreach (var volume in _volumes)
        {
            var open = _openVolume(volume, out var error);
            if (open != null)
            {
                _open.Add(open);
                continue;
            }
            _log($"Download watcher: no change journal on {volume} ({error}); a student's profile there is watched instead");
            _failed.Add(RootOf(volume));
        }
        if (_failed.Count > 0) Guard(() => Retarget(CurrentStudent()));

        _thread = new Thread(Run) { IsBackground = true, Name = "Download watcher" };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop.Set();
        _thread?.Join(TimeSpan.FromSeconds(5));
        _fallback?.Dispose();
        foreach (var volume in _open) volume.Dispose();
        _open.Clear();
    }

    private void Run()
    {
        while (!_stop.IsSet)
        {
            var more = false;
            Guard(() => more = Pass());
            if (!more) _stop.Wait(Idle);
        }
    }

    // Never lets anything out of the loop; the same failure is logged once.
    private void Guard(Action step)
    {
        try
        {
            step();
        }
        catch (Exception e)
        {
            var message = $"Download watcher: {e.GetType().Name}: {e.Message}";
            if (message != _lastError) _log(message);
            _lastError = message;
        }
    }

    // One look at every journal and, if needed, the fallback. True when a
    // journal has more records waiting right away.
    private bool Pass()
    {
        (string User, StudentFolders Folders)? student = null;
        var studentRead = false;
        (string User, StudentFolders Folders)? Student()
        {
            if (!studentRead) student = CurrentStudent();
            studentRead = true;
            return student;
        }

        var more = false;
        foreach (var volume in _open.ToArray())
        {
            List<UsnRecord> records;
            try
            {
                // No student logged on: nothing to resolve paths for.
                records = UsnJournal.Read(volume, () => Student() is not null, out var volumeMore);
                more |= volumeMore;
            }
            catch (IOException e)
            {
                _log($"Download watcher: the change journal of {volume.Root} stopped ({e.Message}); a student's profile there is watched instead");
                _open.Remove(volume);
                volume.Dispose();
                _failed.Add(RootOf(volume.Root));
                _studentCheckedAt = DateTime.MinValue;
                continue;
            }
            if (volume.Resynced is { } why)
            {
                _log($"Download watcher: skipped ahead in the change journal of {volume.Root}: {why}");
                volume.Resynced = null;
            }

            foreach (var record in records)
            {
                if (record.Path is null) continue;
                if (Student() is not { } s) break;
                // One bad file doesn't cost the rest of the batch.
                Guard(() => Consider(record.Path, record.FileId, s));
            }
        }

        if (_failed.Count > 0) FallbackPass(Student);
        return more;
    }

    private void FallbackPass(Func<(string User, StudentFolders Folders)?> student)
    {
        var now = DateTime.UtcNow;
        if (now - _studentCheckedAt >= StudentRecheck)
        {
            Retarget(student());
            _studentCheckedAt = now;
        }

        foreach (var (path, changedAt) in _pending)
        {
            if (now - changedAt < Settle) continue;
            if (!_pending.TryRemove(new KeyValuePair<string, DateTime>(path, changedAt))) continue;
            if (!File.Exists(path) || student() is not { } s) continue;
            if (UsnJournal.FileIdOf(path) is not { } fileId) continue;
            Guard(() => Consider(path, fileId, s));
        }
    }

    // Watches the student's profile folder when its volume's journal can't be
    // read; nothing without a student, or with the profile on a journal read fine.
    private void Retarget((string User, StudentFolders Folders)? student)
    {
        var profile = student is { } s ? Path.GetDirectoryName(s.Folders.Downloads.TrimEnd('\\')) : null;
        if (profile != null && (!_failed.Contains(RootOf(profile)) || !Directory.Exists(profile))) profile = null;
        if (string.Equals(profile, _fallbackRoot, StringComparison.OrdinalIgnoreCase)) return;

        _fallback?.Dispose();
        _fallback = null;
        _fallbackRoot = null;
        _pending.Clear();
        if (profile is null) return;

        var watcher = new FileSystemWatcher(profile)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = 64 * 1024,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        watcher.Created += (_, e) => Touch(e.FullPath);
        watcher.Changed += (_, e) => Touch(e.FullPath);
        watcher.Renamed += (_, e) => Touch(e.FullPath);
        watcher.Error += (_, e) => _log($"Download watcher: watching {profile} missed changes ({e.GetException().Message})");
        watcher.EnableRaisingEvents = true;
        _fallback = watcher;
        _fallbackRoot = profile;
    }

    // From the watcher's own threads: only noted here, read on the loop's thread.
    private void Touch(string path)
    {
        // A change to a stream comes as "file:stream".
        var colon = path.IndexOf(':', 2);
        if (colon > 0) path = path[..colon];
        _pending[path] = DateTime.UtcNow;
    }

    private static string RootOf(string path) => (Path.GetPathRoot(path) ?? path).TrimEnd('\\');

    private void Consider(string path, long fileId, (string User, StudentFolders Folders) student)
    {
        // The path alone rules most files out, before their mark is read.
        if (!DownloadFilter.WorthReading(path)) return;
        var text = UsnJournal.ReadZoneIdentifier(path);
        if (text is null) return;
        var candidate = DownloadFilter.Decide(path, ZoneIdentifier.Parse(text), student.Folders);
        if (candidate is null) return;

        long size;
        try
        {
            size = new FileInfo(path).Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        _downloads.Add(candidate, fileId, size, student.User);
    }

    private (string User, StudentFolders Folders)? CurrentStudent()
    {
        try
        {
            return _student();
        }
        catch (Exception e)
        {
            var message = $"Download watcher: the student couldn't be found ({e.Message})";
            if (message != _lastError) _log(message);
            _lastError = message;
            return null;
        }
    }
}

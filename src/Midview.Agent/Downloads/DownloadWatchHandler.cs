using Midview.Protocol;

namespace Midview.Agent;

// Serves a teacher's WatchDownloads connection: everything the log holds after
// the number the Master last saw, at once (possibly an empty batch), then each
// new download as it is logged, and an empty batch every KeepAlive so the
// Master can tell a quiet Agent from a dead one. The Master's heartbeats keep
// the connection up; when they stop (the connection's receive timeout) or the
// socket closes, the hold ends and the subscription is dropped.
public sealed class DownloadWatchHandler
{
    private readonly DownloadLog _log;
    private readonly TimeSpan _keepAlive;
    private readonly Action? _afterSinceRead;

    public DownloadWatchHandler(DownloadLog log)
        : this(log, TimeSpan.FromSeconds(5), null)
    {
    }

    // For tests: a shorter keep-alive, and a hook run right after the first
    // batch is read from the log (while the hold still has it unsent).
    internal DownloadWatchHandler(DownloadLog log, TimeSpan keepAlive, Action? afterSinceRead)
    {
        _log = log;
        _keepAlive = keepAlive;
        _afterSinceRead = afterSinceRead;
    }

    public void Hold(long lastSeen, Action<Message> send, Func<Message> receiveNext)
    {
        // Added (the watcher's thread) and the keep-alive timer both send on the
        // same channel: one send at a time. sentSeq keeps an event that arrives
        // while the first batch is being read from going out twice.
        var gate = new object();
        var ended = false;
        var sentSeq = lastSeen;

        void Send(IReadOnlyList<DownloadEvent> batch)
        {
            lock (gate)
            {
                if (ended) return;
                try
                {
                    // A batch never exceeds DownloadLog.MaxEvents (500), well
                    // within Encode's uint16 count.
                    var fresh = batch.Where(e => e.Seq > sentSeq).ToList();
                    if (batch.Count > 0 && fresh.Count == 0) return;
                    send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(fresh)));
                    if (fresh.Count > 0) sentSeq = fresh[^1].Seq;
                }
                catch
                {
                    // The Master is gone: the receive loop ends on its own.
                    ended = true;
                }
            }
        }

        // Never throws: an exception out of an Added subscriber would
        // propagate into DownloadLog.Add on the watcher's thread.
        void OnAdded(DownloadEvent e)
        {
            try { Send(new[] { e }); }
            catch { }
        }

        _log.Added += OnAdded;
        using var timer = new Timer(_ => Send(Array.Empty<DownloadEvent>()), null, _keepAlive, _keepAlive);
        try
        {
            // Subscribed before reading, and read and sent under the gate, so
            // an event logged meanwhile waits behind the first batch instead
            // of overtaking it (which would drop that batch as already sent).
            // The Master heard more than this log ever numbered (the PC lost its
            // log): number on above it, or nothing would reach it for a while.
            _log.CatchUpTo(lastSeen);
            lock (gate)
            {
                var first = _log.Since(lastSeen);
                _afterSinceRead?.Invoke();
                Send(first);
            }
            while (true)
            {
                lock (gate)
                {
                    if (ended) break;
                }
                receiveNext();
            }
        }
        catch
        {
            // The connection closed or timed out: fall through to the cleanup.
        }
        finally
        {
            lock (gate) ended = true;
            _log.Added -= OnAdded;
        }
    }
}

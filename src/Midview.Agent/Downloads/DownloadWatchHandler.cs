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
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(5);

    private readonly DownloadLog _log;

    public DownloadWatchHandler(DownloadLog log)
    {
        _log = log;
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
        using var timer = new Timer(_ => Send(Array.Empty<DownloadEvent>()), null, KeepAlive, KeepAlive);
        try
        {
            // Subscribed before reading, so nothing logged in between is lost.
            Send(_log.Since(lastSeen));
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

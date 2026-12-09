using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Midview.Protocol;

namespace Midview.Master;

// Hears of each browser download on one student PC by holding a WatchDownloads
// connection to its Agent: the Agent answers with a batch of the events after
// the number the Master has, then sends each new one as it happens (an empty
// batch every few seconds is its keep-alive). Like SwitchUserBlockKeeper, a
// lost connection is opened again, and Dispose closes it at once. Received is
// raised on the keeper's own thread, never for a keep-alive. Best-effort and
// silent: a PC without an Agent thumbprint, or with an older Agent, is simply
// not covered.
public sealed class DownloadWatchKeeper : IDisposable
{
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan DefaultRetryInterval = TimeSpan.FromSeconds(3);

    // An older Agent won't learn about downloads by itself soon.
    private static readonly TimeSpan DefaultRefusedRetryInterval = TimeSpan.FromMinutes(5);

    // Three of the Agent's 5 s keep-alives.
    private const int DefaultReadTimeoutMs = 15_000;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    public static bool AppliesTo(KnownMachine machine) =>
        !machine.IsPhone && machine.AgentThumbprint is { Length: > 0 };

    private readonly KnownMachine _machine;
    private readonly string _agentThumbprint;
    private readonly X509Certificate2 _masterCertificate;
    private readonly Func<long> _lastSeen;
    private readonly int _port;
    private readonly TimeSpan _retryInterval;
    private readonly TimeSpan _refusedRetryInterval;
    private readonly TimeSpan _heartbeatInterval;
    private readonly int _readTimeoutMs;
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;
    private readonly object _gate = new();
    private TcpClient? _connection;

    // The batch, and whether it is the Agent's first answer on its
    // connection: the events after the number the Master had, i.e. what the
    // PC downloaded while this Master wasn't listening (MainWindow shows
    // those in the list, not as notices). Every later batch on that
    // connection happened as it was being held. An empty first answer is not
    // raised, but still counts as the first.
    public event Action<IReadOnlyList<DownloadEvent>, bool>? Received;

    public DownloadWatchKeeper(
        KnownMachine machine, string agentThumbprint, X509Certificate2 masterCertificate,
        Func<long> lastSeen, int port = ConnectionClient.AgentPort)
        : this(machine, agentThumbprint, masterCertificate, lastSeen, port,
            DefaultRetryInterval, DefaultRefusedRetryInterval, HeartbeatInterval, DefaultReadTimeoutMs)
    {
    }

    // The intervals are parameters so tests needn't wait for the real ones.
    internal DownloadWatchKeeper(
        KnownMachine machine, string agentThumbprint, X509Certificate2 masterCertificate,
        Func<long> lastSeen, int port, TimeSpan retryInterval, TimeSpan refusedRetryInterval,
        TimeSpan heartbeatInterval, int readTimeoutMs)
    {
        _machine = machine;
        _agentThumbprint = agentThumbprint;
        _masterCertificate = masterCertificate;
        _lastSeen = lastSeen;
        _port = port;
        _retryInterval = retryInterval;
        _refusedRetryInterval = refusedRetryInterval;
        _heartbeatInterval = heartbeatInterval;
        _readTimeoutMs = readTimeoutMs;
        _thread = new Thread(Run) { IsBackground = true, Name = $"Download watch {machine.Name}" };
    }

    public void Start() => _thread.Start();

    public void Dispose()
    {
        _stop.Cancel();
        lock (_gate)
        {
            _connection?.Dispose();
        }
    }

    private void Run()
    {
        while (!_stop.IsCancellationRequested)
        {
            var wait = _retryInterval;
            try
            {
                wait = Watch();
            }
            catch
            {
                if (_stop.IsCancellationRequested)
                {
                    return;
                }
            }
            _stop.Token.WaitHandle.WaitOne(wait);
        }
    }

    // Returns how long to wait before trying again.
    private TimeSpan Watch()
    {
        using var tcpClient = TcpConnect.WithTimeout(_machine.HostAddress, _port, ConnectTimeout, _stop.Token);
        lock (_gate)
        {
            if (_stop.IsCancellationRequested)
            {
                return TimeSpan.Zero;
            }
            _connection = tcpClient;
        }

        try
        {
            tcpClient.ReceiveTimeout = _readTimeoutMs;
            tcpClient.SendTimeout = _readTimeoutMs;
            using var channel = SecureChannel.AuthenticateAsClient(
                tcpClient, _machine.HostAddress, _masterCertificate, new TrustStore(new[] { _agentThumbprint }));
            channel.Send(new Message(MessageType.WatchDownloads, DownloadEvents.EncodeSince(_lastSeen())));

            // The Agent's answer is the first batch; an older Agent says CommandAck.
            var first = channel.Receive();
            if (first.Type == MessageType.CommandAck)
            {
                return _refusedRetryInterval;
            }

            using var heartbeats = new CancellationTokenSource();
            // Taken here: the thread may start after this block has disposed the source.
            var heartbeatToken = heartbeats.Token;
            var heartbeatThread = new Thread(() => SendHeartbeats(channel, heartbeatToken))
            {
                IsBackground = true,
                Name = $"Download watch heartbeat {_machine.Name}",
            };
            heartbeatThread.Start();
            try
            {
                var message = first;
                var firstAnswer = true;
                while (true)
                {
                    if (message.Type == MessageType.DownloadEvents)
                    {
                        if (!DownloadEvents.TryDecode(message.Payload, out var batch))
                        {
                            return _retryInterval;
                        }
                        Raise(batch, firstAnswer);
                        firstAnswer = false;
                    }
                    message = channel.Receive();
                }
            }
            finally
            {
                heartbeats.Cancel();
            }
        }
        finally
        {
            lock (_gate)
            {
                _connection = null;
            }
        }
    }

    private void SendHeartbeats(SecureChannel channel, CancellationToken stop)
    {
        try
        {
            using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, _stop.Token);
            while (!both.Token.WaitHandle.WaitOne(_heartbeatInterval))
            {
                channel.Send(new Message(MessageType.Heartbeat, Array.Empty<byte>()));
            }
        }
        catch
        {
            // The reading side sees the same broken connection.
        }
    }

    private void Raise(IReadOnlyList<DownloadEvent> batch, bool firstAnswer)
    {
        if (batch.Count == 0 || _stop.IsCancellationRequested)
        {
            return;
        }
        try
        {
            Received?.Invoke(batch, firstAnswer);
        }
        catch
        {
            // A listener's failure must not end the watch.
        }
    }
}

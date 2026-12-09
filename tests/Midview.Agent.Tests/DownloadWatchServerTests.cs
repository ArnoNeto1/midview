using System.Net;
using System.Net.Sockets;
using Midview.Agent;
using Midview.Protocol;
using Xunit;

// A teacher's WatchDownloads connection: what the Agent sends first, what it
// sends as downloads happen, and when it lets go -- through the real
// AgentServer over TLS (the stop cases go straight to the handler, since the
// server's own receive timeout is 10 s).
public sealed class DownloadWatchServerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "midview-dlwatch-" + Guid.NewGuid().ToString("N"));
    private readonly DownloadLog _log;

    public DownloadWatchServerTests()
    {
        _log = new DownloadLog(Path.Combine(_dir, "downloads.json"), () => new DateTime(2026, 12, 9, 10, 0, 0));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private long _nextFileId = 1;

    private DownloadEvent AddDownload(string name)
    {
        var candidate = new DownloadCandidate(name, @"C:\Users\aluno\Downloads", "Downloads", "example.com", "https://example.com/" + name);
        return _log.Add(candidate, _nextFileId++, 100, "aluno")!;
    }

    private sealed class Running : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _task;
        private readonly System.Security.Cryptography.X509Certificates.X509Certificate2 _agentCert = SelfSignedCertificate.Create("agent-under-test");
        private readonly System.Security.Cryptography.X509Certificates.X509Certificate2 _masterCert = SelfSignedCertificate.Create("master-under-test");
        private readonly int _port;
        private readonly List<TcpClient> _clients = new();

        public Running(DownloadWatchHandler? handler)
        {
            var siteBlock = new SiteBlockCommandHandler(new SiteBlockState(), "unused", "unused-hosts", new FakeFirewallController());
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            _port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var server = new AgentServer(
                listener, _agentCert, new TrustStore(new[] { _masterCert.Thumbprint }), siteBlock, downloads: handler);
            _task = Task.Run(() => server.Run(_stop.Token));
        }

        public SecureChannel Connect()
        {
            var tcp = new TcpClient();
            tcp.Connect(IPAddress.Loopback, _port);
            _clients.Add(tcp);
            return SecureChannel.AuthenticateAsClient(
                tcp, "agent-under-test", _masterCert, new TrustStore(new[] { _agentCert.Thumbprint }));
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var c in _clients) c.Dispose();
            _stop.Cancel();
            await _task.WaitAsync(TimeSpan.FromSeconds(5));
            _agentCert.Dispose();
            _masterCert.Dispose();
        }
    }

    private static async Task<IReadOnlyList<DownloadEvent>> ReceiveBatch(SecureChannel channel, int seconds = 10)
    {
        var message = await Task.Run(() => channel.Receive()).WaitAsync(TimeSpan.FromSeconds(seconds));
        Assert.Equal(MessageType.DownloadEvents, message.Type);
        Assert.True(DownloadEvents.TryDecode(message.Payload, out var batch));
        return batch;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.True(condition());
            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task SendsWhatCameAfterTheLastSeenAtOnce()
    {
        var first = AddDownload("a.zip");
        var second = AddDownload("b.zip");
        var third = AddDownload("c.zip");
        await using var agent = new Running(new DownloadWatchHandler(_log));

        var channel = agent.Connect();
        channel.Send(new Message(MessageType.WatchDownloads, DownloadEvents.EncodeSince(first.Seq)));

        var batch = await ReceiveBatch(channel);
        Assert.Equal(new[] { second.Seq, third.Seq }, batch.Select(e => e.Seq));
        Assert.Equal("b.zip", batch[0].FileName);
    }

    [Fact]
    public async Task AnswersAnEmptyBatchWhenThereIsNothingNew()
    {
        var only = AddDownload("a.zip");
        await using var agent = new Running(new DownloadWatchHandler(_log));

        var channel = agent.Connect();
        channel.Send(new Message(MessageType.WatchDownloads, DownloadEvents.EncodeSince(only.Seq)));

        Assert.Empty(await ReceiveBatch(channel));
    }

    [Fact]
    public async Task SendsANewDownloadWithin1Second()
    {
        await using var agent = new Running(new DownloadWatchHandler(_log));
        var channel = agent.Connect();
        channel.Send(new Message(MessageType.WatchDownloads, DownloadEvents.EncodeSince(0)));
        Assert.Empty(await ReceiveBatch(channel));

        var added = AddDownload("novo.pdf");

        var batch = await ReceiveBatch(channel, seconds: 1);
        Assert.Equal(added.Seq, Assert.Single(batch).Seq);
        Assert.Equal("novo.pdf", batch[0].FileName);
    }

    [Fact]
    public async Task TwoTeachersEachGetTheEvent()
    {
        await using var agent = new Running(new DownloadWatchHandler(_log));
        var one = agent.Connect();
        var two = agent.Connect();
        foreach (var c in new[] { one, two })
        {
            c.Send(new Message(MessageType.WatchDownloads, DownloadEvents.EncodeSince(0)));
            Assert.Empty(await ReceiveBatch(c));
        }

        var added = AddDownload("para-todos.docx");

        Assert.Equal(added.Seq, Assert.Single(await ReceiveBatch(one)).Seq);
        Assert.Equal(added.Seq, Assert.Single(await ReceiveBatch(two)).Seq);
    }

    [Fact]
    public async Task APayloadThatDoesNotDecodeIsAnsweredWithThePlainNo()
    {
        await using var agent = new Running(new DownloadWatchHandler(_log));
        var channel = agent.Connect();
        channel.Send(new Message(MessageType.WatchDownloads, new byte[] { 9, 9 }));

        var reply = await Task.Run(() => channel.Receive()).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MessageType.CommandAck, reply.Type);
        Assert.Equal(new byte[] { 0 }, reply.Payload);
    }

    [Fact]
    public async Task AnAgentWithoutTheHandlerAnswersThePlainNo()
    {
        await using var agent = new Running(handler: null);
        var channel = agent.Connect();
        channel.Send(new Message(MessageType.WatchDownloads, DownloadEvents.EncodeSince(0)));

        var reply = await Task.Run(() => channel.Receive()).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MessageType.CommandAck, reply.Type);
        Assert.Equal(new byte[] { 0 }, reply.Payload);
    }

    [Fact]
    public async Task StopsWhenHeartbeatsStop()
    {
        var handler = new DownloadWatchHandler(_log);
        var sent = new List<Message>();
        var heartbeats = 2;
        var held = Task.Run(() => handler.Hold(0, m => { lock (sent) sent.Add(m); }, () =>
        {
            if (heartbeats-- > 0) return new Message(MessageType.Heartbeat, Array.Empty<byte>());
            throw new IOException("receive timed out");
        }));
        await held.WaitAsync(TimeSpan.FromSeconds(10));

        AddDownload("depois.zip");

        // Nothing but the first (empty) batch went out, and the hold let go.
        lock (sent) Assert.Single(sent);
    }

    [Fact]
    public async Task AFailedSendEndsTheHoldAndDropsTheSubscription()
    {
        var handler = new DownloadWatchHandler(_log);
        var sends = 0;
        var release = new ManualResetEventSlim();
        var held = Task.Run(() => handler.Hold(0, _ =>
        {
            if (Interlocked.Increment(ref sends) > 1) throw new IOException("socket closed");
        }, () =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return new Message(MessageType.Heartbeat, Array.Empty<byte>());
        }));
        await WaitUntil(() => Volatile.Read(ref sends) == 1);

        AddDownload("falha.zip");   // the send that fails
        await WaitUntil(() => Volatile.Read(ref sends) == 2);
        AddDownload("outra.zip");   // must not be sent any more
        release.Set();              // the next heartbeat read finds the hold ended

        await held.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, sends);
    }

    [Fact]
    public void AnEventLoggedWhileTheFirstBatchIsBeingSentDoesNotDropIt()
    {
        var first = AddDownload("a.zip");
        AddDownload("b.zip");
        AddDownload("c.zip");
        Task? racing = null;
        // Right after the first batch is read, the watcher logs another one.
        var handler = new DownloadWatchHandler(_log, TimeSpan.FromMinutes(5), () =>
        {
            racing = Task.Run(() => AddDownload("d.zip"));
            Task.WhenAny(racing, Task.Delay(500)).Wait();   // generous: it runs at once unless held back
        });
        var sent = new List<IReadOnlyList<DownloadEvent>>();
        var heartbeats = 1;

        handler.Hold(first.Seq, m =>
        {
            Assert.True(DownloadEvents.TryDecode(m.Payload, out var batch));
            lock (sent) sent.Add(batch);
        }, () =>
        {
            // Let the racing event reach its send before the hold ends.
            racing!.Wait(TimeSpan.FromSeconds(10));
            if (heartbeats-- > 0) { Thread.Sleep(200); return new Message(MessageType.Heartbeat, Array.Empty<byte>()); }
            throw new IOException("receive timed out");
        });

        lock (sent)
        {
            var seqs = sent.SelectMany(b => b).Select(e => e.Seq).ToList();
            Assert.Equal(new[] { first.Seq + 1, first.Seq + 2, first.Seq + 3 }, seqs);
        }
    }

    [Fact]
    public async Task SendsAnEmptyKeepAliveBatchWhenNothingHappens()
    {
        var handler = new DownloadWatchHandler(_log, TimeSpan.FromMilliseconds(100), null);
        var sent = new List<int>();
        var stop = new ManualResetEventSlim();
        var held = Task.Run(() => handler.Hold(0, m =>
        {
            Assert.True(DownloadEvents.TryDecode(m.Payload, out var batch));
            lock (sent) sent.Add(batch.Count);
        }, () =>
        {
            stop.Wait(TimeSpan.FromSeconds(10));
            throw new IOException("done");
        }));

        // The first (empty) batch, then at least two keep-alives.
        await WaitUntil(() => { lock (sent) return sent.Count >= 3; });
        stop.Set();
        await held.WaitAsync(TimeSpan.FromSeconds(10));
        lock (sent) Assert.All(sent, n => Assert.Equal(0, n));
    }

    [Fact]
    public async Task ATeacherWhoHeardMoreThanTheLogStillGetsTodaysAndNewDownloads()
    {
        // The PC lost its log (reinstalled): it numbers from low again, while
        // the teacher's Master already heard numbers far above.
        var before = AddDownload("antes.zip");
        var heard = before.Seq + 1000;
        var handler = new DownloadWatchHandler(_log, TimeSpan.FromMinutes(5), null);
        var sent = new List<DownloadEvent>();
        var stop = new ManualResetEventSlim();
        var held = Task.Run(() => handler.Hold(heard, m =>
        {
            Assert.True(DownloadEvents.TryDecode(m.Payload, out var batch));
            lock (sent) sent.AddRange(batch);
        }, () =>
        {
            stop.Wait(TimeSpan.FromSeconds(10));
            throw new IOException("done");
        }));

        await WaitUntil(() => { lock (sent) return sent.Count == 1; });
        AddDownload("depois.zip");
        await WaitUntil(() => { lock (sent) return sent.Count == 2; });
        stop.Set();
        await held.WaitAsync(TimeSpan.FromSeconds(10));

        lock (sent)
        {
            Assert.Equal(new[] { "antes.zip", "depois.zip" }, sent.Select(e => e.FileName));
            Assert.Equal(new[] { heard + 1, heard + 2 }, sent.Select(e => e.Seq));
        }
    }
}

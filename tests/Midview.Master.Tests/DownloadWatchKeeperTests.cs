using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Midview.Master;
using Midview.Protocol;
using Xunit;

public class DownloadWatchKeeperTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(50);

    private readonly X509Certificate2 _masterCertificate = SelfSignedCertificate.Create("master-under-test");
    private readonly X509Certificate2 _agentCertificate = SelfSignedCertificate.Create("agent-under-test");

    public void Dispose()
    {
        _masterCertificate.Dispose();
        _agentCertificate.Dispose();
    }

    private KnownMachine Machine => new("Aluno-1", "127.0.0.1", "session-thumbprint", _agentCertificate.Thumbprint);

    private DownloadWatchKeeper NewKeeper(
        ScriptedAgent agent, Func<long> lastSeen, TimeSpan? refused = null, TimeSpan? retry = null) =>
        new(Machine, _agentCertificate.Thumbprint, _masterCertificate, lastSeen, agent.Port,
            retry ?? Quick, refused ?? Quick, TimeSpan.FromMilliseconds(200), 15_000);

    private static DownloadEvent Event(long seq) =>
        new(seq, $"f{seq}.pdf", @"C:\Users\aluno\Downloads", null, 10, null, new DateTime(2026, 12, 9, 13, 0, 0, DateTimeKind.Utc), "aluno");

    [Fact]
    public async Task AsksFromTheLastSeenNumber()
    {
        using var agent = new ScriptedAgent(_agentCertificate, _masterCertificate);
        long seen = 41;
        using var keeper = NewKeeper(agent, () => seen);

        keeper.Start();
        using var channel = await agent.Accept().WaitAsync(Timeout);
        var ask = await OnAThreadOfItsOwn(channel.Receive).WaitAsync(Timeout);

        Assert.Equal(MessageType.WatchDownloads, ask.Type);
        Assert.True(DownloadEvents.TryDecodeSince(ask.Payload, out var since));
        Assert.Equal(41, since);
    }

    [Fact]
    public async Task RaisesReceivedForEachBatchButNotForEmptyKeepAlives()
    {
        using var agent = new ScriptedAgent(_agentCertificate, _masterCertificate);
        using var keeper = NewKeeper(agent, () => 0);
        var batches = new System.Collections.Concurrent.BlockingCollection<IReadOnlyList<DownloadEvent>>();
        keeper.Received += (batch, _) => batches.Add(batch);

        keeper.Start();
        using var channel = await agent.Accept().WaitAsync(Timeout);
        await OnAThreadOfItsOwn(channel.Receive).WaitAsync(Timeout);
        channel.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(new[] { Event(1), Event(2) })));
        channel.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(Array.Empty<DownloadEvent>())));
        channel.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(new[] { Event(3) })));

        Assert.True(batches.TryTake(out var first, Timeout));
        Assert.True(batches.TryTake(out var second, Timeout));
        Assert.Equal(new long[] { 1, 2 }, first!.Select(e => e.Seq));
        Assert.Equal(new long[] { 3 }, second!.Select(e => e.Seq));
        Assert.Empty(batches);
    }

    // The first answer of each connection is what happened while nobody was
    // listening (a backlog); later batches on it are news. A reconnect starts
    // again with a first answer. An empty first answer still uses up "first".
    [Fact]
    public async Task FlagsTheFirstAnswerOfEachConnection()
    {
        using var agent = new ScriptedAgent(_agentCertificate, _masterCertificate);
        long seen = 0;
        using var keeper = NewKeeper(agent, () => seen);
        var got = new System.Collections.Concurrent.BlockingCollection<(long[] Seqs, bool First)>();
        keeper.Received += (batch, first) =>
        {
            seen = batch.Max(e => e.Seq);
            got.Add((batch.Select(e => e.Seq).ToArray(), first));
        };

        keeper.Start();
        using (var one = await agent.Accept().WaitAsync(Timeout))
        {
            await OnAThreadOfItsOwn(one.Receive).WaitAsync(Timeout);
            one.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(new[] { Event(1), Event(2) })));
            one.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(new[] { Event(3) })));
            Assert.True(got.TryTake(out var a, Timeout));
            Assert.True(got.TryTake(out var b, Timeout));
            Assert.Equal(new long[] { 1, 2 }, a.Seqs);
            Assert.True(a.First);
            Assert.Equal(new long[] { 3 }, b.Seqs);
            Assert.False(b.First);
        } // the Agent's end goes away

        using (var two = await agent.Accept().WaitAsync(Timeout))
        {
            await OnAThreadOfItsOwn(two.Receive).WaitAsync(Timeout);
            two.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(new[] { Event(4) })));
            two.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(new[] { Event(5) })));
            Assert.True(got.TryTake(out var c, Timeout));
            Assert.True(got.TryTake(out var d, Timeout));
            Assert.Equal(new long[] { 4 }, c.Seqs);
            Assert.True(c.First);
            Assert.Equal(new long[] { 5 }, d.Seqs);
            Assert.False(d.First);
        }

        using var three = await agent.Accept().WaitAsync(Timeout);
        await OnAThreadOfItsOwn(three.Receive).WaitAsync(Timeout);
        three.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(Array.Empty<DownloadEvent>())));
        three.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(new[] { Event(6) })));
        Assert.True(got.TryTake(out var e, Timeout));
        Assert.Equal(new long[] { 6 }, e.Seqs);
        Assert.False(e.First);
    }

    [Fact]
    public async Task SendsHeartbeatsWhileHolding()
    {
        using var agent = new ScriptedAgent(_agentCertificate, _masterCertificate);
        using var keeper = NewKeeper(agent, () => 0);

        keeper.Start();
        using var channel = await agent.Accept().WaitAsync(Timeout);
        await OnAThreadOfItsOwn(channel.Receive).WaitAsync(Timeout);
        channel.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(Array.Empty<DownloadEvent>())));

        var next = await OnAThreadOfItsOwn(channel.Receive).WaitAsync(Timeout);
        Assert.Equal(MessageType.Heartbeat, next.Type);
    }

    [Fact]
    public async Task ReconnectsAfterTheAgentRestarts()
    {
        using var agent = new ScriptedAgent(_agentCertificate, _masterCertificate);
        long seen = 0;
        using var keeper = NewKeeper(agent, () => seen);
        var got = new System.Collections.Concurrent.BlockingCollection<IReadOnlyList<DownloadEvent>>();
        keeper.Received += (batch, _) =>
        {
            seen = batch.Max(e => e.Seq);
            got.Add(batch);
        };

        keeper.Start();
        using (var first = await agent.Accept().WaitAsync(Timeout))
        {
            await OnAThreadOfItsOwn(first.Receive).WaitAsync(Timeout);
            first.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(new[] { Event(7) })));
            Assert.True(got.TryTake(out _, Timeout));
        } // the Agent's end goes away

        using var second = await agent.Accept().WaitAsync(Timeout);
        var ask = await OnAThreadOfItsOwn(second.Receive).WaitAsync(Timeout);
        Assert.True(DownloadEvents.TryDecodeSince(ask.Payload, out var since));
        Assert.Equal(7, since);
    }

    [Fact]
    public async Task OldAgentIsRetriedAfterMinutesNotSeconds()
    {
        using var agent = new ScriptedAgent(_agentCertificate, _masterCertificate);
        // Real refused wait would be 5 min; here it is long compared with the test's patience.
        using var keeper = NewKeeper(agent, () => 0, refused: TimeSpan.FromSeconds(30), retry: Quick);

        keeper.Start();
        using (var channel = await agent.Accept().WaitAsync(Timeout))
        {
            await OnAThreadOfItsOwn(channel.Receive).WaitAsync(Timeout);
            channel.Send(new Message(MessageType.CommandAck, CommandResult.Encode(false, "")));
        }

        // A plain retry interval (50 ms) would have come back by now.
        var again = agent.Accept();
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False(again.IsCompleted);
        // The default for an old Agent is minutes.
        var field = typeof(DownloadWatchKeeper).GetField(
            "DefaultRefusedRetryInterval", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        Assert.Equal(TimeSpan.FromMinutes(5), (TimeSpan)field.GetValue(null)!);
    }

    [Fact]
    public void AppliesToNeitherPhonesNorPcsWithoutAgent()
    {
        Assert.True(DownloadWatchKeeper.AppliesTo(new KnownMachine("PC", "10.0.0.1", "s", "agent")));
        Assert.False(DownloadWatchKeeper.AppliesTo(new KnownMachine("PC", "10.0.0.1", "s", null)));
        Assert.False(DownloadWatchKeeper.AppliesTo(new KnownMachine("PC", "10.0.0.1", "s", "")));
        Assert.False(DownloadWatchKeeper.AppliesTo(new KnownMachine("Phone", "10.0.0.2", "s", "agent", Kind: DeviceKind.Android)));
    }

    [Fact]
    public async Task DisposingEndsTheConnectionAtOnce()
    {
        using var agent = new ScriptedAgent(_agentCertificate, _masterCertificate);
        var keeper = NewKeeper(agent, () => 0);
        keeper.Start();
        using var channel = await agent.Accept().WaitAsync(Timeout);
        await OnAThreadOfItsOwn(channel.Receive).WaitAsync(Timeout);
        channel.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(Array.Empty<DownloadEvent>())));

        keeper.Dispose();

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            while (true)
            {
                await OnAThreadOfItsOwn(channel.Receive);
            }
        }).WaitAsync(TimeSpan.FromSeconds(2));
    }

    // A malformed batch right after the first makes the keeper leave its watch
    // while the heartbeat thread may not have started yet: that must not throw
    // on the thread (which would end the process), nor stop the retries.
    [Fact]
    public async Task ALeaveRightAfterStartingTheHeartbeatsDoesNotCrash()
    {
        using var agent = new ScriptedAgent(_agentCertificate, _masterCertificate);
        using var keeper = NewKeeper(agent, () => 0);
        var unhandled = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        UnhandledExceptionEventHandler handler = (_, e) => unhandled.Enqueue((Exception)e.ExceptionObject);
        AppDomain.CurrentDomain.UnhandledException += handler;
        try
        {
            keeper.Start();
            for (var round = 0; round < 40; round++)
            {
                using var channel = await agent.Accept().WaitAsync(Timeout);
                await OnAThreadOfItsOwn(channel.Receive).WaitAsync(Timeout);
                channel.Send(new Message(MessageType.DownloadEvents, DownloadEvents.Encode(Array.Empty<DownloadEvent>())));
                channel.Send(new Message(MessageType.DownloadEvents, new byte[] { 0xFF }));
            }
            await Task.Delay(300);
        }
        finally
        {
            AppDomain.CurrentDomain.UnhandledException -= handler;
        }
        Assert.Empty(unhandled);
    }

    private static Task<T> OnAThreadOfItsOwn<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private sealed class ScriptedAgent : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly X509Certificate2 _agentCertificate;
        private readonly string _masterThumbprint;

        public ScriptedAgent(X509Certificate2 agentCertificate, X509Certificate2 masterCertificate)
        {
            _agentCertificate = agentCertificate;
            _masterThumbprint = masterCertificate.Thumbprint;
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        public int Port { get; }

        public Task<SecureChannel> Accept() =>
            OnAThreadOfItsOwn(() =>
            {
                var client = _listener.AcceptTcpClient();
                try
                {
                    client.ReceiveTimeout = 20_000;
                    client.SendTimeout = 20_000;
                    return SecureChannel.AuthenticateAsServer(
                        client, _agentCertificate, new TrustStore(new[] { _masterThumbprint }));
                }
                catch
                {
                    client.Dispose();
                    throw;
                }
            });

        public void Dispose() => _listener.Stop();
    }
}

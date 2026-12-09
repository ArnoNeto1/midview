using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Midview.Protocol;

namespace Midview.Agent;

public sealed class AgentServerWorker : BackgroundService
{
    public const int AgentPort = 28900;
    public const int SessionPort = 5901;

    // Where the Desk helper listens; must match Midview.Desk's listener (its
    // Program.cs `Port`), which binds it exclusive-address-use so no other
    // process can share it.
    public const int DeskPort = 5902;

    private const string AgentInboundRuleName = "MidviewAgentInbound";
    private const string SessionInboundRuleName = "MidviewSessionInbound";
    private const string DiscoveryInboundRuleName = "MidviewAgentDiscovery";
    private const string DeskInboundRuleName = "MidviewDeskInbound";
    private const string SessionProgramRuleName = "MidviewSessionProgram";
    private const string DeskProgramRuleName = "MidviewDeskProgram";

    // What Windows names the rules it makes for Session when its "allow
    // access?" prompt is answered (the exe's description).
    private const string WindowsSessionRuleName = "Midview.Session";
    private const string WindowsDeskRuleName = "Midview.Desk";

    // The inbound openings added on every start; the uninstaller removes them.
    public static readonly IReadOnlyList<string> InboundRuleNames = new[]
    {
        AgentInboundRuleName, SessionInboundRuleName, DiscoveryInboundRuleName, DeskInboundRuleName,
        SessionProgramRuleName, DeskProgramRuleName,
    };

    // The teachers this machine trusts; pairing adds to it (see PairingService).
    public static string TrustedMastersPath => Path.Combine(AgentDataDirectory.DirectoryPath, "trusted-masters.json");

    public static string SiteBlockStatePath => Path.Combine(AgentDataDirectory.DirectoryPath, "site-block-state.json");

    public static string HostsFilePath => Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\drivers\etc\hosts");

    // A program holding port 28900 while the service was stopped (a
    // student's, during an update) mustn't lock the teacher out until the
    // next restart: the listener keeps trying.
    private static readonly TimeSpan ListenerRetryDelay = TimeSpan.FromSeconds(5);

    private readonly ScheduledShutdown _scheduledShutdown;
    private readonly PowerCommandHandler _powerHandler;
    private readonly UpdateReceiver _updateReceiver;
    private readonly AppBlockCommandHandler _appBlock;
    private readonly LabConfigCommandHandler _labConfig;
    private readonly ProgramUninstaller _uninstaller;
    private readonly PendingUninstalls _pendingUninstalls;
    private readonly TrustStore _masterTrustStore;
    private readonly PairingService _pairing;
    private readonly ClassLessonHandler _classLesson;
    private readonly ProgramInstaller _installer;
    private readonly StudentCtrlAltDelLockdown _ctrlAltDelLockdown;
    private readonly ScreenLockSignal _screenLockSignal;
    private readonly DownloadWatchHandler _downloads;

    public AgentServerWorker(
        ScheduledShutdown scheduledShutdown, PowerCommandHandler powerHandler, UpdateReceiver updateReceiver,
        AppBlockCommandHandler appBlock, LabConfigCommandHandler labConfig, ProgramUninstaller uninstaller,
        PendingUninstalls pendingUninstalls, TrustStore masterTrustStore, PairingService pairing,
        ClassLessonHandler classLesson, ProgramInstaller installer, StudentCtrlAltDelLockdown ctrlAltDelLockdown,
        ScreenLockSignal screenLockSignal, DownloadWatchHandler downloads)
    {
        _downloads = downloads;
        _ctrlAltDelLockdown = ctrlAltDelLockdown;
        _screenLockSignal = screenLockSignal;
        _classLesson = classLesson;
        _installer = installer;
        _masterTrustStore = masterTrustStore;
        _pairing = pairing;
        _appBlock = appBlock;
        _labConfig = labConfig;
        _uninstaller = uninstaller;
        _pendingUninstalls = pendingUninstalls;
        _scheduledShutdown = scheduledShutdown;
        _powerHandler = powerHandler;
        _updateReceiver = updateReceiver;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var certificate = AgentIdentity.LoadOrCreate(AgentIdentity.DefaultCertificatePath);

            EnsureInboundFirewallRuleExists(AgentInboundRuleName, AgentPort);
            // Session can't add its own rule: it runs as a standard user, and
            // Windows' "allow access?" prompt needs an administrator.
            EnsureInboundFirewallRuleExists(SessionInboundRuleName, SessionPort);
            // The Desk helper listens here: the Master controls through it
            // while a UAC prompt is up.
            EnsureInboundFirewallRuleExists(DeskInboundRuleName, DeskPort);
            EnsureInboundFirewallRuleExists(DiscoveryInboundRuleName, Discovery.Port, "UDP");

            var statePath = SiteBlockStatePath;
            var state = LoadStateOrStartEmpty(statePath);
            var hostsFilePath = HostsFilePath;
            var firewallController = new NetshFirewallController(AgentPort, SessionPort);
            var commandHandler = new SiteBlockCommandHandler(state, statePath, hostsFilePath, firewallController);

            // Isolated from the listener startup below: a hosts-file error here
            // (e.g. a locked file, antivirus scanning it at boot) must not stop
            // the Agent from listening at all -- that would lock the teacher out
            // of sending even an unblock command until the next restart.
            try
            {
                if (!commandHandler.ReconcileAtStartup())
                {
                    AgentLog.Warn("Failed to reapply the full-internet-block firewall rules at startup — the persisted state says it should be on, but the firewall reconcile failed.");
                }
            }
            catch (Exception ex)
            {
                AgentLog.Warn($"Failed to reconcile site-block state at startup: {ex.Message}");
            }

            // Reapply the lab configuration too, isolated the same way: a
            // registry error here must not keep the Agent from listening.
            try
            {
                _labConfig.ReconcileAtStartup();
            }
            catch (Exception ex)
            {
                AgentLog.Warn($"Failed to reconcile lab configuration at startup: {ex.Message}");
            }

            // And the class lesson (its own Reconcile never throws; isolated
            // all the same).
            try
            {
                _classLesson.ReconcileAtStartup();
            }
            catch (Exception ex)
            {
                AgentLog.Warn($"Failed to reconcile the class lesson at startup: {ex.Message}");
            }

            // Hides "Switch user" and turns off the student's Task Manager, sign
            // out, lock, change password and power while the Master holds the screen lock. Built once (its
            // stale-clear runs now); a registry failure here must not keep the
            // service from starting, so switch user falls back to no block and
            // the student's part goes on alone.
            var lockPolicies = new List<ISwitchUserPolicy>();
            try
            {
                lockPolicies.Add(RegistrySwitchUserPolicy.OpenMachine());
            }
            catch (Exception ex)
            {
                AgentLog.Warn($"Switch-user block unavailable: {ex.Message}");
            }
            lockPolicies.Add(_ctrlAltDelLockdown);
            // And tells the Desk helper, which closes the Ctrl+Alt+Del screen
            // a student opens while the lock is on.
            lockPolicies.Add(_screenLockSignal);
            var switchUserBlock = new SwitchUserBlockHandler(lockPolicies, AgentLog.Warn);

            return Task.Run(async () =>
            {
                var failing = false;
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        var server = new AgentServer(
                            new TcpListener(IPAddress.Any, AgentPort), certificate, _masterTrustStore, commandHandler,
                            _powerHandler, scheduledShutdown: _scheduledShutdown, updateReceiver: _updateReceiver,
                            appBlock: _appBlock, labConfig: _labConfig, uninstaller: _uninstaller, pairing: _pairing,
                            pendingUninstalls: _pendingUninstalls, classLesson: _classLesson, installer: _installer,
                            switchUserBlock: switchUserBlock, downloads: _downloads);
                        if (failing)
                        {
                            AgentLog.Warn("AgentServer: listening again.");
                            failing = false;
                        }
                        server.Run(stoppingToken);
                    }
                    catch (Exception ex)
                    {
                        if (!failing)
                        {
                            AgentLog.Warn($"AgentServer.Run failed, retrying every {ListenerRetryDelay.TotalSeconds} s: {ex.Message}");
                            failing = true;
                        }
                    }

                    try
                    {
                        await Task.Delay(ListenerRetryDelay, stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }, stoppingToken);
        }
        catch (Exception ex)
        {
            AgentLog.Warn($"Failed to start the site-blocking listener: {ex.Message}");
            return Task.CompletedTask;
        }
    }

    // Same reasoning as the reconcile isolation above: state that can't be
    // read (a corrupt file is already handled inside Load; this covers I/O
    // errors like a locked file) must not keep the listener from starting.
    // Nothing blocked is the direction the teacher can always fix remotely.
    private static SiteBlockState LoadStateOrStartEmpty(string statePath)
    {
        try
        {
            return SiteBlockState.Load(statePath);
        }
        catch (Exception ex)
        {
            AgentLog.Warn($"Failed to load site-block state, starting with nothing blocked: {ex.Message}");
            return new SiteBlockState();
        }
    }

    // Lets Session through the firewall by its exe, run at every Agent start
    // before the first Session is launched (Program.cs). The first time Session
    // listens without a rule of its own, Windows asks the student "allow
    // access?"; a standard account can't say yes, and cancelling leaves inbound
    // BLOCK rules for the exe, which beat SessionInboundRuleName's port rule:
    // the teacher saw the machine "Offline" until someone ticked it in the
    // firewall's allowed apps. A network update runs Session from a new folder
    // (Midview.update\<attempt>), so Windows asks again after every update and
    // a block can be for any of those folders. So Windows' own rules go first
    // (it names them after the exe, "Midview.Session", whatever the folder),
    // then any rule for this exe, then this exe is allowed, which also keeps
    // the prompt from coming back.
    public static void AllowSessionThroughFirewall(string sessionExecutablePath)
    {
        foreach (var command in SessionProgramRuleCommands(sessionExecutablePath))
        {
            RunNetsh(command);
        }
    }

    internal static IReadOnlyList<string[]> SessionProgramRuleCommands(string sessionExecutablePath) =>
        ProgramRuleCommands(sessionExecutablePath, WindowsSessionRuleName, SessionProgramRuleName);

    // The same for the Desk helper, which "Controlar" talks to so it can
    // follow the UAC prompt: listening, it raised the same prompt, and a
    // cancel's block beat DeskInboundRuleName's port rule. Every teacher then
    // fell back to "Controle em modo compatível", without "Preencher a senha
    // de administrador". Run at every Agent start, before the helper is
    // launched (Program.cs).
    public static void AllowDeskThroughFirewall(string deskExecutablePath)
    {
        foreach (var command in DeskProgramRuleCommands(deskExecutablePath))
        {
            RunNetsh(command);
        }
    }

    internal static IReadOnlyList<string[]> DeskProgramRuleCommands(string deskExecutablePath) =>
        ProgramRuleCommands(deskExecutablePath, WindowsDeskRuleName, DeskProgramRuleName);

    // Windows' own rules for the exe (named after its description, whatever
    // the folder) go, then any rule for this exe, then this exe is allowed.
    private static IReadOnlyList<string[]> ProgramRuleCommands(string executablePath, string windowsRuleName, string ruleName) => new[]
    {
        new[] { "advfirewall", "firewall", "delete", "rule", $"name={windowsRuleName}", "dir=in" },
        new[] { "advfirewall", "firewall", "delete", "rule", "name=all", "dir=in", $"program={executablePath}" },
        new[]
        {
            "advfirewall", "firewall", "add", "rule", $"name={ruleName}", "dir=in", "action=allow",
            $"program={executablePath}", "enable=yes", "profile=any",
        },
    };

    private static void EnsureInboundFirewallRuleExists(string ruleName, int port, string protocol = "TCP")
    {
        // "add rule" never replaces a rule with the same name, so it's deleted
        // first -- otherwise every Agent start would add one more copy.
        RunNetsh("advfirewall", "firewall", "delete", "rule", $"name={ruleName}");
        RunNetsh("advfirewall", "firewall", "add", "rule",
            $"name={ruleName}", "dir=in", "action=allow",
            $"protocol={protocol}", $"localport={port}");
    }

    internal static void RunNetsh(params string[] args)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo("netsh.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }
        using var process = System.Diagnostics.Process.Start(startInfo);
        process?.WaitForExit();
    }
}

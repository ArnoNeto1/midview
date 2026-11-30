using Microsoft.Win32;
using Midview.Agent;
using Midview.Protocol;
using Xunit;

public sealed class LabConfigCommandHandlerTests : IDisposable
{
    private const string ChromePath = @"Policies\Google\Chrome";

    private readonly string _rootPath = $@"Software\MidviewTest\{Guid.NewGuid():N}";
    private readonly RegistryKey _root;
    private readonly string _statePath = Path.Combine(Path.GetTempPath(), $"midview-labcfg-{Guid.NewGuid():N}.json");
    private readonly string _usersRoot = Path.Combine(Path.GetTempPath(), $"midview-users-{Guid.NewGuid():N}");
    private readonly string _layoutPath = Path.Combine(Path.GetTempPath(), $"midview-tb-{Guid.NewGuid():N}.xml");
    private readonly FakeInspector _inspector = new();

    public LabConfigCommandHandlerTests()
    {
        _root = Registry.CurrentUser.CreateSubKey(_rootPath, writable: true);
        Directory.CreateDirectory(_usersRoot);
    }

    public void Dispose()
    {
        _root.Dispose();
        try { Registry.CurrentUser.DeleteSubKeyTree(_rootPath, throwOnMissingSubKey: false); } catch { }
        try { File.Delete(_statePath); } catch { }
        try { File.Delete(_statePath + ".tmp"); } catch { }
        try { Directory.Delete(_usersRoot, recursive: true); } catch { }
        try { File.Delete(_layoutPath); } catch { }
        try { File.Delete(_taskbarStatePath); } catch { }
    }

    private AppBlockEnforcer _enforcer = null!;

    private LabConfigCommandHandler Create(
        StudentDesktopLockGuard? desktopLock = null, StudentTaskbarLock? taskbarLock = null)
    {
        _enforcer = new AppBlockEnforcer(_inspector);
        var writer = new LabPolicyWriter(Registry.CurrentUser.CreateSubKey(_rootPath, writable: true), _layoutPath,
            Path.Combine(Path.GetTempPath(), $"midview-sem-downloads-{Guid.NewGuid():N}"));
        return new LabConfigCommandHandler(_statePath, writer, _enforcer, _usersRoot, desktopLock, taskbarLock);
    }

    // The logged-on student's hive is a subtree of the test's own root.
    private const string Student = "S-1-5-21-1-2-3-1001";
    private readonly string _taskbarStatePath = Path.Combine(Path.GetTempPath(), $"midview-tb-lock-{Guid.NewGuid():N}.json");

    private StudentTaskbarLock TaskbarLock() =>
        new(() => Student, sid => _root.CreateSubKey($@"hives\{sid}", writable: true), _taskbarStatePath, _ => { });

    private object? StudentPinningBlock() =>
        Read($@"hives\{Student}\{StudentTaskbarLock.ExplorerPath}", StudentTaskbarLock.ValueName);

    private static readonly System.Security.Principal.SecurityIdentifier Me =
        System.Security.Principal.WindowsIdentity.GetCurrent().User!;

    // A student Desktop under %TEMP% the guard locks as the test's own
    // account (without guarding the permissions, so the test can clean up).
    private string StudentDesktop()
    {
        var desktop = Path.Combine(_usersRoot, "aluno", "Desktop");
        Directory.CreateDirectory(desktop);
        File.WriteAllText(Path.Combine(desktop, "trabalho.txt"), "x");
        return desktop;
    }

    private static StudentDesktopLockGuard GuardOn(string desktop) =>
        new(() => (desktop, Me), _ => { }, guardPermissions: false);

    private object? Read(string subPath, string name)
    {
        using var key = _root.OpenSubKey(subPath);
        return key?.GetValue(name);
    }

    [Fact]
    public void Handle_ANewerConfig_IsAppliedAndSaved()
    {
        var handler = Create();

        var (ok, _) = handler.Handle((LabConfig.Off(100) with { BlockDownloads = true }).Encode());

        Assert.True(ok);
        Assert.Equal(3, Read(ChromePath, "DownloadRestrictions"));
        Assert.True(File.Exists(_statePath));
        Assert.True(handler.Current.BlockDownloads);
    }

    [Fact]
    public void Handle_AnOlderConfig_IsKept()
    {
        var handler = Create();
        handler.Handle((LabConfig.Off(100) with { Lockdown = true }).Encode());

        var (ok, detail) = handler.Handle((LabConfig.Off(50) with { ForceGuest = true }).Encode());

        Assert.True(ok);
        Assert.Contains("mantida a configuração mais nova", detail);
        Assert.True(handler.Current.Lockdown);
        Assert.False(handler.Current.ForceGuest);
    }

    [Fact]
    public void BlockEdge_MakesTheEnforcerEndEdge()
    {
        var handler = Create();
        handler.Handle((LabConfig.Off(100) with { BlockEdge = true }).Encode());

        var edge = _inspector.Start("msedge.exe", "Microsoft Edge");
        _inspector.Start("winword.exe");
        _enforcer.EnforceOnce();

        Assert.Equal(new[] { edge }, _inspector.Ended);
    }

    [Fact]
    public void Reset_RemovesEverything_AndStopsEndingEdge()
    {
        var handler = Create();
        handler.Handle(new LabConfig(100, true, true, true, true, true, true, true).Encode());

        var (ok, _) = handler.Reset();

        Assert.True(ok);
        using (var chrome = _root.OpenSubKey(ChromePath))
        {
            Assert.Null(chrome);
        }
        Assert.False(handler.Current.IsAnyOn);

        _inspector.Start("msedge.exe");
        _enforcer.EnforceOnce();
        Assert.Empty(_inspector.Ended);
    }

    [Fact]
    public void ClearChromeProfiles_ClosesChrome_AndDeletesEveryUsersProfile()
    {
        var handler = Create();
        foreach (var user in new[] { "aluno", "professor" })
        {
            var userData = Path.Combine(_usersRoot, user, "AppData", "Local", "Google", "Chrome", "User Data");
            Directory.CreateDirectory(Path.Combine(userData, "Default"));
            File.WriteAllText(Path.Combine(userData, "Default", "Cookies"), "x");
        }
        var chrome = _inspector.Start("chrome.exe", "Google Chrome");

        var (ok, detail) = handler.ClearChromeProfiles();

        Assert.True(ok);
        Assert.Contains("2 conta(s)", detail);
        Assert.Equal(new[] { chrome }, _inspector.Ended);
        Assert.False(Directory.Exists(Path.Combine(_usersRoot, "aluno", "AppData", "Local", "Google", "Chrome", "User Data")));
        Assert.True(Directory.Exists(Path.Combine(_usersRoot, "aluno"))); // only the Chrome data went
    }

    [Fact]
    public void ClearChromeProfiles_WhenChromeFolderIsAJunction_RefusesAndLeavesTheTargetAlone()
    {
        var handler = Create();
        // A target outside the profile, with real contents that must survive.
        var outside = Path.Combine(Path.GetTempPath(), $"midview-outside-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(outside, "User Data", "Default"));
        File.WriteAllText(Path.Combine(outside, "User Data", "Default", "precious.txt"), "keep me");

        // The student's profile where ...\Google\Chrome is a junction to the target.
        var chromeParent = Path.Combine(_usersRoot, "aluno", "AppData", "Local", "Google");
        Directory.CreateDirectory(chromeParent);
        var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "cmd.exe", $"/c mklink /J \"{Path.Combine(chromeParent, "Chrome")}\" \"{outside}\"")
        { UseShellExecute = false, CreateNoWindow = true })!;
        mk.WaitForExit();
        Assert.Equal(0, mk.ExitCode); // junctions need no admin; if this ever fails, the test is moot

        try
        {
            var (ok, detail) = handler.ClearChromeProfiles();

            Assert.True(File.Exists(Path.Combine(outside, "User Data", "Default", "precious.txt")),
                "the delete followed the junction and destroyed the outside target");
            Assert.DoesNotContain("1 conta", detail); // it did not count the junctioned profile as cleared
            Assert.True(ok); // the action itself still succeeds (nothing real to clear)
        }
        finally
        {
            try { Directory.Delete(outside, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ClearDownloads_All_EmptiesEveryUsersDownloads()
    {
        var handler = Create();
        var downloads = Path.Combine(_usersRoot, "aluno", "Downloads");
        Directory.CreateDirectory(downloads);
        File.WriteAllText(Path.Combine(downloads, "jogo.exe"), "x");
        File.WriteAllText(Path.Combine(downloads, "foto.jpg"), "x");
        Directory.CreateDirectory(Path.Combine(downloads, "pasta"));

        var (ok, detail) = handler.ClearDownloads(DownloadsScope.All);

        Assert.True(ok);
        Assert.Contains("3 item", detail);
        Assert.Empty(Directory.GetFileSystemEntries(downloads));
        Assert.True(Directory.Exists(downloads)); // the folder stays, only its contents go
    }

    [Fact]
    public void ClearDownloads_Today_LeavesOlderFiles()
    {
        var handler = Create();
        var downloads = Path.Combine(_usersRoot, "aluno", "Downloads");
        Directory.CreateDirectory(downloads);
        var todayFile = Path.Combine(downloads, "hoje.pdf");
        var oldFile = Path.Combine(downloads, "antigo.pdf");
        File.WriteAllText(todayFile, "x");
        File.WriteAllText(oldFile, "x");
        File.SetLastWriteTime(oldFile, DateTime.Now.AddDays(-3));

        var (ok, _) = handler.ClearDownloads(DownloadsScope.Today);

        Assert.True(ok);
        Assert.False(File.Exists(todayFile));
        Assert.True(File.Exists(oldFile));
    }

    [Fact]
    public void ClearDownloads_Today_InASubfolder_DeletesOnlyTodaysFile_AndKeepsOlderOnes()
    {
        var handler = Create();
        var sub = Path.Combine(_usersRoot, "aluno", "Downloads", "projeto");
        Directory.CreateDirectory(sub);
        var todayFile = Path.Combine(sub, "hoje.txt");
        var oldFile = Path.Combine(sub, "antigo.txt");
        File.WriteAllText(todayFile, "x");
        File.WriteAllText(oldFile, "x");
        File.SetLastWriteTime(oldFile, DateTime.Now.AddDays(-5));
        // Even though the folder's own time is today (a file was just written),
        // the old file and the folder must stay.
        Directory.SetLastWriteTime(sub, DateTime.Now);

        handler.ClearDownloads(DownloadsScope.Today);

        Assert.False(File.Exists(todayFile));
        Assert.True(File.Exists(oldFile));
        Assert.True(Directory.Exists(sub));
    }

    [Fact]
    public void ClearDownloads_Today_RemovesASubfolderLeftEmpty()
    {
        var handler = Create();
        var sub = Path.Combine(_usersRoot, "aluno", "Downloads", "sopra_hoje");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "a.txt"), "x");

        handler.ClearDownloads(DownloadsScope.Today);

        Assert.False(Directory.Exists(sub));
    }

    [Fact]
    public void ClearDownloads_WhenDownloadsIsAJunction_RefusesAndLeavesTheTargetAlone()
    {
        var handler = Create();
        var outside = Path.Combine(Path.GetTempPath(), $"midview-dl-outside-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "keep");

        Directory.CreateDirectory(Path.Combine(_usersRoot, "aluno"));
        var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "cmd.exe", $"/c mklink /J \"{Path.Combine(_usersRoot, "aluno", "Downloads")}\" \"{outside}\"")
        { UseShellExecute = false, CreateNoWindow = true })!;
        mk.WaitForExit();
        Assert.Equal(0, mk.ExitCode);

        try
        {
            handler.ClearDownloads(DownloadsScope.All);
            Assert.True(File.Exists(Path.Combine(outside, "precious.txt")));
        }
        finally
        {
            try { Directory.Delete(outside, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ClearDownloads_NothingThere_SaysSo()
    {
        Assert.Equal("nenhum downloads para apagar", Create().ClearDownloads(DownloadsScope.All).Detail);
    }

    [Fact]
    public void ClearChromeProfiles_NothingToClear_SaysSo()
    {
        var handler = Create();

        var (ok, detail) = handler.ClearChromeProfiles();

        Assert.True(ok);
        Assert.Equal("nenhum perfil do Chrome para limpar", detail);
    }

    [Fact]
    public void ReconcileAtStartup_ReappliesTheSavedConfig()
    {
        Create().Handle((LabConfig.Off(100) with { Lockdown = true }).Encode());
        // A fresh handler (as if the Agent restarted) reads the saved state.
        var afterRestart = Create();
        using (var chrome = _root.OpenSubKey(ChromePath, writable: true))
        {
            chrome!.DeleteValue("IncognitoModeAvailability", throwOnMissingValue: false); // something cleared it meanwhile
        }

        afterRestart.ReconcileAtStartup();

        Assert.Equal(1, Read(ChromePath, "IncognitoModeAvailability"));
    }

    [Fact]
    public void LockDesktop_LocksTheStudentsDesktopRightAway_AndOffGivesItBack()
    {
        var desktop = StudentDesktop();
        var handler = Create(GuardOn(desktop));
        try
        {
            var (ok, detail) = handler.Handle((LabConfig.Off(100) with { LockDesktop = true }).Encode());

            Assert.True(ok);
            Assert.Equal("travar Área de Trabalho", detail);
            Assert.True(handler.Current.LockDesktop);
            Assert.True(StudentDesktopLock.IsAnyLocked(desktop, Me));

            Assert.True(handler.Handle(LabConfig.Off(200).Encode()).Succeeded);
            Assert.False(StudentDesktopLock.IsAnyLocked(desktop, Me));
        }
        finally
        {
            StudentDesktopLock.Unlock(desktop, Me);
        }
    }

    [Fact]
    public void Reset_GivesTheDesktopBack()
    {
        var desktop = StudentDesktop();
        var handler = Create(GuardOn(desktop));
        try
        {
            handler.Handle((LabConfig.Off(100) with { LockDesktop = true }).Encode());

            Assert.True(handler.Reset().Succeeded);

            Assert.False(StudentDesktopLock.IsAnyLocked(desktop, Me));
        }
        finally
        {
            StudentDesktopLock.Unlock(desktop, Me);
        }
    }

    // What the poll does (MidviewAgentWorker): the saved state kept on whoever
    // is logged on, the lock included, after a restart too.
    [Fact]
    public void KeepDesktopLock_LocksTheDesktopOfWhoeverIsLoggedOn()
    {
        Create().Handle((LabConfig.Off(100) with { LockDesktop = true }).Encode());
        var desktop = StudentDesktop();
        var afterRestart = Create(GuardOn(desktop));
        try
        {
            Assert.True(afterRestart.Current.LockDesktop);
            Assert.False(StudentDesktopLock.IsAnyLocked(desktop, Me));

            afterRestart.KeepDesktopLock();

            Assert.True(StudentDesktopLock.IsAnyLocked(desktop, Me));
        }
        finally
        {
            StudentDesktopLock.Unlock(desktop, Me);
        }
    }

    // "Travar a barra de tarefas": pinning is a per-user policy, so turning it
    // on blocks the student logged on right away, and off gives it back.
    [Fact]
    public void Handle_LockTaskbar_BlocksPinningForTheStudentRightAway()
    {
        var handler = Create(taskbarLock: TaskbarLock());

        handler.Handle((LabConfig.Off(100) with { LockTaskbar = true }).Encode());
        Assert.Equal(1, StudentPinningBlock());

        handler.Handle(LabConfig.Off(101).Encode());
        Assert.Null(StudentPinningBlock());
    }

    [Fact]
    public void Reset_GivesPinningBack()
    {
        var handler = Create(taskbarLock: TaskbarLock());
        handler.Handle((LabConfig.Off(100) with { LockTaskbar = true }).Encode());

        Assert.True(handler.Reset().Succeeded);

        Assert.Null(StudentPinningBlock());
    }

    // What the poll does: a student who logs on after it was turned on (or
    // after a restart) is blocked too.
    [Fact]
    public void KeepTaskbarLock_BlocksPinningForWhoeverIsLoggedOn()
    {
        Create().Handle((LabConfig.Off(100) with { LockTaskbar = true }).Encode());
        var afterRestart = Create(taskbarLock: TaskbarLock());
        Assert.Null(StudentPinningBlock());

        afterRestart.KeepTaskbarLock();

        Assert.Equal(1, StudentPinningBlock());
    }

    // "Modo anônimo" holds across a restart (an update restarts the Agent):
    // what undid the teacher's hand-made setting must not undo this one.
    [Fact]
    public void ForceIncognito_IsSaved_AndReappliedAfterARestart()
    {
        var (ok, detail) = Create().Handle((LabConfig.Off(100) with { Lockdown = true, ForceIncognito = true }).Encode());
        Assert.True(ok);
        Assert.Contains("modo anônimo", detail);
        using (var chrome = _root.OpenSubKey(ChromePath, writable: true))
        {
            chrome!.SetValue("IncognitoModeAvailability", 1, RegistryValueKind.DWord); // as the old lockdown left it
        }

        var afterRestart = Create();
        afterRestart.ReconcileAtStartup();

        Assert.True(afterRestart.Current.ForceIncognito);
        Assert.Equal(2, Read(ChromePath, "IncognitoModeAvailability"));
    }

    // The panel never sends both (LabConfigChange turns the other one off),
    // but a request with both must not leave Chrome with two conflicting
    // modes: "Modo anônimo" wins, and the panel is told so.
    [Fact]
    public void GuestAndIncognitoTogether_IncognitoWins()
    {
        var handler = Create();

        var (ok, detail) = handler.Handle((LabConfig.Off(100) with { ForceGuest = true, ForceIncognito = true }).Encode());

        Assert.True(ok);
        Assert.Contains("modo anônimo", detail);
        Assert.DoesNotContain("modo visitante", detail);
        Assert.False(handler.Current.ForceGuest);
        Assert.True(handler.Current.ForceIncognito);
        Assert.Null(Read(ChromePath, "BrowserGuestModeEnforced"));
        Assert.Equal(2, Read(ChromePath, "IncognitoModeAvailability"));
    }

    // The state an Agent from before the Desktop lock saved has no such field.
    [Fact]
    public void ASavedStateFromBefore_LoadsWithTheDesktopUnlocked()
    {
        File.WriteAllText(_statePath,
            """{"SavedAt":5,"CleanOnExit":true,"Lockdown":false,"BlockDownloads":false,"ForceGuest":false,"Adblock":false,"BlockEdge":false,"LockTaskbar":true}""");

        var handler = Create();

        Assert.Equal(5, handler.Current.SavedAt);
        Assert.True(handler.Current.CleanOnExit);
        Assert.True(handler.Current.LockTaskbar);
        Assert.False(handler.Current.LockDesktop);
    }

    private sealed class FakeInspector : IProcessInspector
    {
        private readonly Dictionary<RunningProcess, ProcessFacts?> _processes = new();
        private int _nextId = 100;

        public List<RunningProcess> Ended { get; } = new();
        public List<string> Notices { get; } = new();

        public RunningProcess Start(string imageName, string? displayName = null)
        {
            var process = new RunningProcess(_nextId++, _nextId, SessionId: 1);
            _processes[process] = new ProcessFacts(
                process.ProcessId, DateTime.UnixEpoch, 1, true, false, imageName, null, false, true,
                FileOwnerKind.Trusted, displayName ?? imageName);
            return process;
        }

        public IReadOnlyList<RunningProcess> ListInteractive() =>
            _processes.Keys.Where(process => !Ended.Contains(process)).ToList();

        public ProcessFacts? Inspect(RunningProcess process) => _processes[process];

        public bool End(RunningProcess process)
        {
            Ended.Add(process);
            return true;
        }

        public void Notify(int sessionId, string message) => Notices.Add(message);
    }
}

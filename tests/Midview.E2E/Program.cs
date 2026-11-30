using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Midview.Master;
using Midview.Protocol;

// Plays the teacher's MidviewMaster against the Agent installed on this
// machine, for the real-Windows checks of pairing, the network update and
// program blocking (installer/tests/Testar-Atualizacao.ps1 and
// Testar-Bloqueio.ps1, run by .github/workflows/atualizacao.yml and
// bloqueio.yml):
//
//   pair <teacher.pfx> <machine.json>
//       creates a teacher and pairs it with the machine, as "Parear" does,
//       checking that the code really shows on the student's screen;
//       writes the machine, as the classroom list keeps it
//   status <machine.json> <teacher.pfx> [<expected student folder>]
//       waits for the Agent to report its build (the expected folder's)
//   push <machine.json> <new student folder> <teacher.pfx> <committed|rolledBack>
//       updates over the network and follows the attempt to the end
//   block <machine.json> <teacher.pfx> <blocklist|allowonly|lift> [programs...]
//       applies a program block to the machine and reads it back
//   block-status <machine.json> <teacher.pfx>
//       prints the block the machine follows
//   lab <machine.json> <teacher.pfx> [clean] [lockdown] [downloads] [guest] [adblock] [edge] [taskbar] [desktop] [incognito]
//       applies the "Painel do laboratório" with just those functions on
//       (none: everything off) and prints the Agent's answer
//   lab-reset <machine.json> <teacher.pfx>
//       "RESET geral"
//   lab-status <machine.json> <teacher.pfx>
//       prints the functions the machine has on
//   facts
//       prints this process's session, the console session and whether it
//       is elevated (what program blocking looks at)
//   launch <exe> [arguments...]
//       starts a program with a limited (non-elevated) token of this user,
//       the way a student's program runs; prints pid=<id>
//   launch-raw <exe> [arguments...]
//       the same, but doesn't watch the program for the first seconds: for
//       one that a block is expected to end, which would look like a failure
//
// <machine.json> is what pair wrote; the machine is reached over loopback.
// Exit code 0 means the expected happened.
return args switch
{
    ["pair", var pfx, var machineFile] => Pair(pfx, machineFile),
    ["status", var machineFile, var pfx] => Status(machineFile, pfx, null),
    ["status", var machineFile, var pfx, var expected] => Status(machineFile, pfx, expected),
    ["push", var machineFile, var update, var pfx, var expected] => Push(machineFile, update, pfx, expected),
    ["block", var machineFile, var pfx, var mode, .. var programs] => Block(machineFile, pfx, mode, programs),
    ["block-status", var machineFile, var pfx] => BlockStatus(machineFile, pfx),
    ["lab", var machineFile, var pfx, .. var functions] => Lab(machineFile, pfx, functions),
    ["lab-reset", var machineFile, var pfx] => LabReset(machineFile, pfx),
    ["lab-status", var machineFile, var pfx] => LabStatus(machineFile, pfx),
    ["facts"] => Facts(),
    ["launch", var exe, .. var rest] => Launch(exe, rest, verify: true),
    ["launch-raw", var exe, .. var rest] => Launch(exe, rest, verify: false),
    _ => Usage(),
};

static int Block(string machineFile, string pfx, string mode, string[] programs)
{
    using var teacher = LoadTeacher(pfx);
    var machine = InstalledMachine(machineFile);
    var blockMode = mode switch
    {
        "blocklist" => AppBlockMode.BlockList,
        "allowonly" => AppBlockMode.AllowOnly,
        "lift" => AppBlockMode.None,
        _ => throw new ArgumentException($"unknown mode {mode}"),
    };

    // Newer than whatever the machine has (a second can pass between two
    // calls of this tool, or not).
    var current = AppBlockClient.GetStatus(machine, teacher).Policy;
    var savedAt = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), (current?.SavedAt ?? 0) + 1);
    var policy = new AppBlockPolicy(savedAt, blockMode, blockMode == AppBlockMode.None ? Array.Empty<string>() : programs);

    var (succeeded, detail) = AppBlockClient.Apply(machine, teacher, policy);
    Say($"block {mode} [{string.Join(", ", programs)}]: {(succeeded ? "ok" : "refused")} - {detail}");
    return succeeded ? 0 : 1;
}

static int Lab(string machineFile, string pfx, string[] functions)
{
    var known = new[] { "clean", "lockdown", "downloads", "guest", "adblock", "edge", "taskbar", "desktop", "incognito" };
    if (functions.FirstOrDefault(name => !known.Contains(name)) is { } unknown)
    {
        Say($"unknown function {unknown}");
        return 2;
    }
    using var teacher = LoadTeacher(pfx);
    var machine = InstalledMachine(machineFile);
    bool On(string name) => functions.Contains(name);
    // Newer than whatever the machine has, as the panel's saves are.
    var current = LabConfigClient.GetStatus(machine, teacher).Config;
    var savedAt = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), (current?.SavedAt ?? 0) + 1);
    var config = new LabConfig(savedAt, On("clean"), On("lockdown"), On("downloads"), On("guest"), On("adblock"), On("edge"),
        On("taskbar"), On("desktop"), On("incognito"));
    var (succeeded, detail) = LabConfigClient.Apply(machine, teacher, config);
    Say($"lab [{string.Join(", ", functions)}]: {(succeeded ? "ok" : "refused")} - {detail}");
    return succeeded ? 0 : 1;
}

static int LabReset(string machineFile, string pfx)
{
    using var teacher = LoadTeacher(pfx);
    var (succeeded, detail) = LabConfigClient.Reset(InstalledMachine(machineFile), teacher);
    Say($"lab reset: {(succeeded ? "ok" : "refused")} - {detail}");
    return succeeded ? 0 : 1;
}

static int LabStatus(string machineFile, string pfx)
{
    using var teacher = LoadTeacher(pfx);
    var status = LabConfigClient.GetStatus(InstalledMachine(machineFile), teacher);
    if (status.OldAgent || status.Config is not { } config)
    {
        Say("the Agent doesn't know the lab panel");
        return 1;
    }
    Say($"lab on: clean={config.CleanOnExit} lockdown={config.Lockdown} downloads={config.BlockDownloads} guest={config.ForceGuest} "
        + $"adblock={config.Adblock} edge={config.BlockEdge} taskbar={config.LockTaskbar} desktop={config.LockDesktop} "
        + $"incognito={config.ForceIncognito}");
    return 0;
}

static int BlockStatus(string machineFile, string pfx)
{
    using var teacher = LoadTeacher(pfx);
    var status = AppBlockClient.GetStatus(InstalledMachine(machineFile), teacher);
    if (status.OldAgent || status.Policy is null)
    {
        Say("the Agent doesn't know program blocking");
        return 1;
    }
    Say($"status: mode={status.Policy.Mode} savedAt={status.Policy.SavedAt} programs=[{string.Join(", ", status.Policy.Programs)}]");
    return 0;
}

static int Facts()
{
    var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
    Say($"session={session}");
    Say($"console={NativeMethods.WTSGetActiveConsoleSessionId()}");
    Say($"elevated={NativeMethods.IsElevated()}");
    Say($"this process's token: {NativeMethods.TokenSummary(NativeMethods.CurrentProcess)}");
    foreach (var explorer in System.Diagnostics.Process.GetProcessesByName("explorer").Take(2))
    {
        Say($"explorer {explorer.Id} (session {explorer.SessionId}) token: {NativeMethods.TokenSummary(explorer.Handle)}");
    }
    return 0;
}

static int Launch(string exe, string[] arguments, bool verify)
{
    // Several ways to get a same-user, non-elevated process; the first whose
    // program keeps running is used (a program that exits by itself within
    // moments of starting proves nothing about blocking).
    foreach (var attempt in verify ? NativeMethods.LimitedStarts : NativeMethods.LimitedStarts.Take(1))
    {
        var (pid, exitedWith, error, token) = NativeMethods.StartLimited(attempt, exe, arguments, verify);
        if (pid is null)
        {
            Say($"launch {attempt.Name}: could not start (error {error})");
            continue;
        }
        if (exitedWith is { } code)
        {
            Say($"launch {attempt.Name}: process {pid} ended with code {code} (0x{code:X}) (its token: {token}; one that holds administrator rights is ended on purpose)");
            continue;
        }
        Say($"launch {attempt.Name}: ok; the program's token: {token}");
        Say($"pid={pid}");
        return 0;
    }
    Say("launch failed with every method");
    return 3;
}

// Creates a test teacher and pairs it with the Agent installed here, as the
// Master's "Parear" does, checking on the way that the code really is on
// the student's screen (a Midview.Session.exe showing it) and goes away.
static int Pair(string pfx, string machineFile)
{
    using var teacher = SelfSignedCertificate.Create("midview-e2e-teacher");
    File.WriteAllBytes(pfx, teacher.Export(X509ContentType.Pfx));
    using var session = PairingSession.Start("127.0.0.1", teacher, "E2E");
    Say($"code {session.CodeText} (agent {session.AgentThumbprint})");

    var shown = $"{PairingCodeArguments.CodeFlag} {session.Code:000000}";
    if (!WaitFor(() => SessionCommandLines().Any(line => line.Contains(shown)), TimeSpan.FromSeconds(20)))
    {
        Say($"no Midview.Session.exe is showing {shown}");
        session.Cancel();
        return 1;
    }
    Say("the code is on the student's screen");

    var machine = session.Confirm();
    File.WriteAllText(machineFile, JsonSerializer.Serialize(machine));
    Say($"paired with {machine.Name}: session {machine.SessionThumbprint}, mac {machine.MacAddress ?? "none"}");

    if (!WaitFor(() => !SessionCommandLines().Any(line => line.Contains(PairingCodeArguments.CodeFlag)), TimeSpan.FromSeconds(20)))
    {
        Say("the code window is still open after the pairing ended");
        return 1;
    }
    return 0;
}

static bool WaitFor(Func<bool> condition, TimeSpan timeout)
{
    var deadline = DateTime.UtcNow + timeout;
    while (!condition())
    {
        if (DateTime.UtcNow >= deadline)
        {
            return false;
        }
        Thread.Sleep(500);
    }
    return true;
}

// The command lines of the Midview.Session.exe processes on this machine
// (.NET can't read another process's command line itself).
static IReadOnlyList<string> SessionCommandLines()
{
    var start = new System.Diagnostics.ProcessStartInfo("powershell.exe")
    {
        RedirectStandardOutput = true,
        UseShellExecute = false,
        CreateNoWindow = true,
    };
    start.ArgumentList.Add("-NoProfile");
    start.ArgumentList.Add("-Command");
    start.ArgumentList.Add("Get-CimInstance Win32_Process -Filter \"Name='Midview.Session.exe'\" | ForEach-Object { $_.CommandLine }");
    using var process = System.Diagnostics.Process.Start(start)!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

static int Status(string machineFile, string pfx, string? expectedFolder)
{
    using var teacher = LoadTeacher(pfx);
    var machine = InstalledMachine(machineFile);
    var expected = expectedFolder is null ? null : Convert.ToHexString(UpdatePackage.Identify(expectedFolder).Fingerprint);
    var report = WaitForBuild(machine, teacher, TimeSpan.FromMinutes(3),
        report => expected is null || string.Equals(report.Fingerprint, expected, StringComparison.OrdinalIgnoreCase));
    if (report is null)
    {
        Say(expected is null ? "the Agent never reported its build" : $"the Agent never reported build {expected}");
        return 1;
    }
    return 0;
}

static int Push(string machineFile, string updateFolder, string pfx, string expectedState)
{
    using var teacher = LoadTeacher(pfx);
    var machine = InstalledMachine(machineFile);
    using var update = UpdatePackage.Create(updateFolder, Path.GetTempPath());
    var fingerprint = Convert.ToHexString(update.Fingerprint);
    var attemptId = RandomNumberGenerator.GetBytes(NetworkUpdate.AttemptIdLength);
    var attemptHex = Convert.ToHexString(attemptId);
    Say($"pushing {update.Manifest.Build} ({fingerprint}, {update.ZipSize / (1024 * 1024)} MB zipped) as attempt {attemptHex}");

    var push = UpdateClient.Push(machine, teacher, update, attemptId);
    Say($"push: {push.Outcome} {push.Detail}");
    if (push.Outcome is not (PushOutcome.Received or PushOutcome.SentNoAnswer))
    {
        return 1;
    }

    // As UpdateWindow follows it: by the attempt's id (which is also what
    // lets the new build confirm itself).
    var deadline = DateTime.UtcNow + NetworkUpdate.MasterDeadline;
    string? last = null;
    UpdateAttemptReport? attempt = null;
    while (DateTime.UtcNow < deadline)
    {
        Thread.Sleep(NetworkUpdate.PollInterval);
        try
        {
            var status = UpdateClient.GetStatus(machine, teacher, attemptId);
            if (status.Report?.Attempt is { } current && current.Id == attemptHex)
            {
                attempt = current;
                var line = $"{current.State}: {current.Detail}";
                if (line != last)
                {
                    Say(line);
                    last = line;
                }
                if (UpdateStates.IsFinal(current.State) || current.State == UpdateStates.RollbackPending)
                {
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            Say($"(not answering: {ex.Message})");
        }
    }

    if (attempt is null || attempt.State != expectedState)
    {
        Say($"expected the attempt to end {expectedState}, it ended {attempt?.State ?? "without an answer"}");
        return 1;
    }

    // And the machine runs what that outcome means.
    var running = WaitForBuild(machine, teacher, TimeSpan.FromMinutes(3), report =>
        string.Equals(report.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase) == (expectedState == UpdateStates.Committed));
    if (running is null)
    {
        Say(expectedState == UpdateStates.Committed ? "the new build isn't the one running" : "the new build is still running");
        return 1;
    }
    return 0;
}

// Polls until the Agent reports a computed build that satisfies accept, or
// the timeout passes (null).
static UpdateStatusReport? WaitForBuild(KnownMachine machine, X509Certificate2 teacher, TimeSpan timeout, Func<UpdateStatusReport, bool> accept)
{
    var deadline = DateTime.UtcNow + timeout;
    string? last = null;
    while (true)
    {
        try
        {
            var status = UpdateClient.GetStatus(machine, teacher);
            if (status.OldAgent)
            {
                Say("the Agent doesn't know network updates");
                return null;
            }
            var report = status.Report!;
            var line = $"installed: {(report.Ready ? $"{report.Build} ({report.Fingerprint})" : "still computing")}";
            if (line != last)
            {
                Say(line);
                last = line;
            }
            if (report.Ready && accept(report))
            {
                return report;
            }
        }
        catch (Exception ex)
        {
            Say($"(not answering: {ex.Message})");
        }

        if (DateTime.UtcNow >= deadline)
        {
            return null;
        }
        Thread.Sleep(TimeSpan.FromSeconds(3));
    }
}

static X509Certificate2 LoadTeacher(string pfx) =>
    new(File.ReadAllBytes(pfx), (string?)null, X509KeyStorageFlags.Exportable);

// What pair wrote, over loopback: the machine is this one anyway.
static KnownMachine InstalledMachine(string machineFile) =>
    JsonSerializer.Deserialize<KnownMachine>(File.ReadAllText(machineFile))! with { HostAddress = "127.0.0.1" };

static void Say(string line) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {line}");

static int Usage()
{
    Console.WriteLine("usage: pair <pfx> <machine.json> | status <machine.json> <pfx> [<expected student folder>] | push <machine.json> <new student folder> <pfx> <committed|rolledBack> | block <machine.json> <pfx> <mode> [programs...] | block-status <machine.json> <pfx> | lab <machine.json> <pfx> [functions...] | lab-reset <machine.json> <pfx> | lab-status <machine.json> <pfx> | facts | launch <exe> [args...] | launch-raw <exe> [args...]");
    return 2;
}

// Win32 for the two things the test needs that .NET doesn't give: whether a
// token is elevated, and a process started with a limited token of the same
// user (an administrator's filtered token), which is how a student's
// programs run: the Agent never touches elevated ones.
internal static class NativeMethods
{
    private const uint TokenQuery = 0x0008;
    private const uint TokenDuplicate = 0x0002;
    private const uint TokenAssignPrimary = 0x0001;
    private const int TokenElevationClass = 20;
    private const uint LuaToken = 0x4;
    private const uint CreateNoWindow = 0x08000000;

    // SAFER ("Basic User"): what `runas /trustlevel:0x20000` uses.
    private const uint SaferScopeUser = 2;
    private const uint SaferLevelNormalUser = 0x20000;
    private const uint SaferLevelOpen = 1;

    public sealed record LimitedStart(string Name, bool Safer, bool ViaSecondaryLogon);

    // In the order tried.
    public static readonly LimitedStart[] LimitedStarts =
    {
        // The one that works on the runner (a restricted LUA token made the
        // program fail to initialize: STATUS_DLL_INIT_FAILED).
        new("basic user (SAFER), CreateProcessAsUser", Safer: true, ViaSecondaryLogon: false),
        new("basic user (SAFER), CreateProcessWithToken", Safer: true, ViaSecondaryLogon: true),
        new("restricted token, explicit desktop", Safer: false, ViaSecondaryLogon: false),
        new("restricted token, CreateProcessWithToken", Safer: false, ViaSecondaryLogon: true),
    };

    public static IntPtr CurrentProcess => GetCurrentProcess();

    // "user=S-1-5-..., elevated=False": the two things program blocking
    // looks at in a process's token.
    public static string TokenSummary(IntPtr process)
    {
        var (user, elevated, readable) = TokenFacts(process);
        return readable
            ? $"user={user}, elevated={elevated}"
            : $"could not be read (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})";
    }

    private static (string User, bool Elevated, bool Readable) TokenFacts(IntPtr process)
    {
        if (!OpenProcessToken(process, TokenQuery, out var token))
        {
            return (string.Empty, false, false);
        }
        try
        {
            var elevation = System.Runtime.InteropServices.Marshal.AllocHGlobal(sizeof(int));
            try
            {
                // Like the Agent: elevated means the elevation flag AND an enabled
                // Administrators group (a SAFER token made from an elevated one
                // keeps the flag, with that group turned to deny-only).
                var elevated = GetTokenInformation(token, TokenElevationClass, elevation, sizeof(int), out _)
                               && System.Runtime.InteropServices.Marshal.ReadInt32(elevation) != 0
                               && AdministratorsEnabled(token);
                GetTokenInformation(token, 1, IntPtr.Zero, 0, out var needed);
                var user = "?";
                if (needed > 0)
                {
                    var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(needed);
                    try
                    {
                        if (GetTokenInformation(token, 1, buffer, needed, out _))
                        {
                            user = new System.Security.Principal.SecurityIdentifier(
                                System.Runtime.InteropServices.Marshal.ReadIntPtr(buffer)).Value;
                        }
                    }
                    finally
                    {
                        System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
                    }
                }
                return (user, elevated, true);
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FreeHGlobal(elevation);
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private static bool AdministratorsEnabled(IntPtr token)
    {
        GetTokenInformation(token, 2, IntPtr.Zero, 0, out var needed);
        if (needed == 0)
        {
            return false;
        }
        var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(needed);
        try
        {
            if (!GetTokenInformation(token, 2, buffer, needed, out _))
            {
                return true;
            }
            var administrators = new System.Security.Principal.SecurityIdentifier("S-1-5-32-544");
            var count = System.Runtime.InteropServices.Marshal.ReadInt32(buffer);
            for (var i = 0; i < count; i++)
            {
                var entry = buffer + IntPtr.Size + i * IntPtr.Size * 2;
                var attributes = unchecked((uint)System.Runtime.InteropServices.Marshal.ReadInt32(entry + IntPtr.Size));
                if ((attributes & 0x4) != 0 && (attributes & 0x10) == 0
                    && new System.Security.Principal.SecurityIdentifier(System.Runtime.InteropServices.Marshal.ReadIntPtr(entry)) == administrators)
                {
                    return true;
                }
            }
            return false;
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
        }
    }

    public static bool IsElevated()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out var token))
        {
            return false;
        }
        try
        {
            var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(sizeof(int));
            try
            {
                return GetTokenInformation(token, TokenElevationClass, buffer, sizeof(int), out _)
                       && System.Runtime.InteropServices.Marshal.ReadInt32(buffer) != 0;
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }

    // Pid is null when the process couldn't be created (Error says why);
    // ExitedWith is set when it ended on its own within 3 seconds.
    public static (int? Pid, int? ExitedWith, int Error, string Token) StartLimited(LimitedStart how, string exe, string[] arguments, bool verify = true)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenQuery | TokenDuplicate | TokenAssignPrimary, out var token))
        {
            return (null, null, System.Runtime.InteropServices.Marshal.GetLastWin32Error(), string.Empty);
        }
        try
        {
            IntPtr limited;
            if (how.Safer)
            {
                if (!SaferCreateLevel(SaferScopeUser, SaferLevelNormalUser, SaferLevelOpen, out var level, IntPtr.Zero))
                {
                    return (null, null, System.Runtime.InteropServices.Marshal.GetLastWin32Error(), string.Empty);
                }
                try
                {
                    if (!SaferComputeTokenFromLevel(level, token, out limited, 0, IntPtr.Zero))
                    {
                        return (null, null, System.Runtime.InteropServices.Marshal.GetLastWin32Error(), string.Empty);
                    }
                }
                finally
                {
                    SaferCloseLevel(level);
                }
            }
            else if (!CreateRestrictedToken(token, LuaToken, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out limited))
            {
                return (null, null, System.Runtime.InteropServices.Marshal.GetLastWin32Error(), string.Empty);
            }

            try
            {
                var startup = new StartupInfo
                {
                    cb = System.Runtime.InteropServices.Marshal.SizeOf<StartupInfo>(),
                    lpDesktop = "WinSta0\\Default",
                };
                var commandLine = new System.Text.StringBuilder($"\"{exe}\"");
                foreach (var argument in arguments)
                {
                    commandLine.Append(' ').Append(argument);
                }

                var started = how.ViaSecondaryLogon
                    ? CreateProcessWithToken(limited, 0, null, commandLine, CreateNoWindow, IntPtr.Zero, null, ref startup, out var info)
                    : CreateProcessAsUser(limited, null, commandLine, IntPtr.Zero, IntPtr.Zero, false, CreateNoWindow,
                        IntPtr.Zero, null, ref startup, out info);
                if (!started)
                {
                    return (null, null, System.Runtime.InteropServices.Marshal.GetLastWin32Error(), string.Empty);
                }

                int? exitedWith = null;
                var (childUser, childElevated, childReadable) = TokenFacts(info.hProcess);
                var described = childReadable ? $"user={childUser}, elevated={childElevated}" : "could not be read";
                try
                {
                    if (verify)
                    {
                        if (childElevated)
                        {
                            // Not a student's kind of program: end it, try another way.
                            TerminateProcess(info.hProcess, 1);
                        }
                        if (WaitForSingleObject(info.hProcess, 3000) == 0 && GetExitCodeProcess(info.hProcess, out var code))
                        {
                            exitedWith = unchecked((int)code);
                        }
                    }
                }
                finally
                {
                    CloseHandle(info.hProcess);
                    CloseHandle(info.hThread);
                }
                return (info.dwProcessId, exitedWith, 0, described);
            }
            finally
            {
                CloseHandle(limited);
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    public static extern uint WTSGetActiveConsoleSessionId();

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int informationClass, IntPtr information, int length, out int returnLength);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CreateRestrictedToken(
        IntPtr existing, uint flags, uint disableSidCount, IntPtr sidsToDisable, uint deletePrivilegeCount,
        IntPtr privilegesToDelete, uint restrictedSidCount, IntPtr sidsToRestrict, out IntPtr newToken);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SaferCreateLevel(uint scope, uint level, uint openFlags, out IntPtr levelHandle, IntPtr reserved);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SaferComputeTokenFromLevel(IntPtr levelHandle, IntPtr inAccessToken, out IntPtr outAccessToken, uint flags, IntPtr reserved);

    [System.Runtime.InteropServices.DllImport("advapi32.dll")]
    private static extern bool SaferCloseLevel(IntPtr levelHandle);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "CreateProcessAsUserW")]
    private static extern bool CreateProcessAsUser(
        IntPtr token, string? applicationName, System.Text.StringBuilder commandLine, IntPtr processAttributes,
        IntPtr threadAttributes, bool inheritHandles, uint creationFlags, IntPtr environment, string? currentDirectory,
        ref StartupInfo startupInfo, out ProcessInformation processInformation);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "CreateProcessWithTokenW")]
    private static extern bool CreateProcessWithToken(
        IntPtr token, uint logonFlags, string? applicationName, System.Text.StringBuilder commandLine, uint creationFlags,
        IntPtr environment, string? currentDirectory, ref StartupInfo startupInfo, out ProcessInformation processInformation);
}

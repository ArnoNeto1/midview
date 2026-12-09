# Avisar downloads ao professor — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The Agent notices every file a student downloads with a browser, anywhere on the PC, and the teacher's Master shows it within seconds: a corner notice, a badge on the tile and a "Downloads da aula" list.

**Architecture:** Agent (SYSTEM) reads the NTFS USN journal of fixed volumes, keeps files whose `Zone.Identifier` says Internet, filters copies/extractions/temp files, and stores the day's events with a growing sequence number. The Master holds one `WatchDownloads` connection per PC to the Agent (port 28900, molde `SwitchUserBlockKeeper`), asking from its last seen number; the Agent sends what follows and each new event as it happens. The Master keeps the day's events, shows a WPF corner notice, a tile badge and a list window.

**Tech Stack:** C# .NET 8, WPF (Master), Windows service (Agent), xUnit; P/Invoke `DeviceIoControl(FSCTL_QUERY_USN_JOURNAL / FSCTL_READ_USN_JOURNAL)`, `OpenFileById`, `GetFinalPathNameByHandle`.

**Spec:** `docs/superpowers/specs/2026-12-09-avisar-downloads-design.md`

## Global Constraints

- Texts the teacher sees are Brazilian Portuguese, in the program's tone; code and comments in English. Never name Veyon.
- Only `ZoneId=3` or `4` counts as a download.
- Ignored: names ending `.crdownload`, `.part`, `.partial`, `.tmp`, `.download`; paths under browser caches (`\AppData\Local\` + `\Cache`, `INetCache`), `C:\Windows`, `C:\ProgramData\Midview`.
- Highlighted ("programas e compactados"): `.exe`, `.msi`, `.bat`, `.cmd`, `.zip`, `.rar`, `.7z`, `.apk`.
- No site known → the text is exactly `site desconhecido`.
- Agent keeps only today's events, at most 500, in `%ProgramData%\Midview\downloads.json`; the sequence number never goes back, not even across days or restarts.
- Corner notice: bottom-right of the work area of the Midview window's monitor, Topmost, never takes focus, hides after 8 s (stays while the mouse is over it), at most 3 on screen, several downloads of one machine in a row = one notice ("ALUNO-12 baixou 3 arquivos").
- Setting `Avisar de downloads`: `Todos os arquivos` (default), `Só programas e compactados`, `Não avisar` — changes notice and badge only; the list always shows everything.
- An Agent that doesn't know `WatchDownloads` answers the plain `CommandAck [0]`: the Master stays silent and retries after 5 minutes.
- Phones/tablets: no download watching (Android agent untouched).
- Build/test with the SDK at `C:\Users\Neto\AppData\Local\Microsoft\dotnet` (prepend to PATH).

## Review Focus

1. A zip of 300 files extracted, or a folder of downloads copied elsewhere: zero new events (Task 2 local-referrer rule, Task 3 same-site-name-size rule).
2. Chrome's `.crdownload` renamed to the final name: exactly one event, with the final name (Task 4 test).
3. Day rollover and Agent restart: sequence keeps growing, yesterday's events are gone, the Master asking with yesterday's last number gets today's events only (Task 3 tests).
4. Master closed during downloads, then opened the same day: events appear in the list and the badge, no corner notice; next day the list starts empty (Task 6 test).
5. Old Agent / no Agent thumbprint / phone: no error shown, no retry storm (Task 6 test).

---

## File Structure

Protocol (`src/Midview.Protocol/`):
- `MessageType.cs` — add `WatchDownloads = 113`, `DownloadEvents = 114`.
- `DownloadEvents.cs` (new) — `DownloadEvent` record + batch codec.

Agent (`src/Midview.Agent/`):
- `Downloads/ZoneIdentifier.cs` (new) — parse the stream text.
- `Downloads/DownloadFilter.cs` (new) — pure decision: is this a download, and its event fields.
- `Downloads/DownloadLog.cs` (new) — the day's events, numbering, dedupe, persistence, subscribers.
- `Downloads/UsnJournal.cs` (new) — P/Invoke reading of the journal and of a file by ID.
- `Downloads/DownloadWatcher.cs` (new) — loop: journal records → filter → log; fallback watcher on the student profile.
- `Downloads/DownloadWatchHandler.cs` (new) — the held connection's server side.
- `AgentServer.cs`, `Program.cs` — wiring.

Master (`src/Midview.Master/`):
- `DownloadWatchKeeper.cs` (new) — held connection per PC.
- `DownloadDay.cs` (new) — the teacher's day file, last number per machine, what is new.
- `DownloadText.cs` (new) — every text and the alert rules (pure).
- `DownloadNoticeWindow.xaml(.cs)` (new) — corner notice; `DownloadNotices.cs` (new) — stacking/grouping.
- `DownloadsWindow.xaml(.cs)` (new) — the list.
- `MachineTile.cs`, `MainWindow.xaml(.cs)`, `GridViewFile.cs`, `MachinesWindow.xaml(.cs)` — badge, menu item, wiring, setting.

---

### Task 1: Protocol — the download event on the wire

**Files:**
- Modify: `src/Midview.Protocol/MessageType.cs` (after `AddPhoneWifi = 112`)
- Create: `src/Midview.Protocol/DownloadEvents.cs`
- Test: `tests/Midview.Protocol.Tests/DownloadEventsTests.cs`

**Interfaces:**
- Produces:
  - `MessageType.WatchDownloads = 113` (Master→Agent, payload `DownloadEvents.EncodeSince(long lastSeen)`; then Master sends `Heartbeat` every 3 s) and `MessageType.DownloadEvents = 114` (Agent→Master, payload a batch; an empty batch is the Agent's keep-alive). Doc comments in the file's style, saying an older Agent answers `CommandAck [0]`.
  - `public sealed record DownloadEvent(long Seq, string FileName, string Folder, string? FolderLabel, long Size, string? Site, DateTime TimeUtc, string User)`
  - `public static class DownloadEvents { byte[] EncodeSince(long lastSeen); bool TryDecodeSince(byte[] payload, out long lastSeen); byte[] Encode(IReadOnlyList<DownloadEvent> batch); bool TryDecode(byte[] payload, out IReadOnlyList<DownloadEvent> batch); }` — format as `ClassHome.cs`: version byte 1, uint16 count, per event int64 seq, uint16-length UTF-8 strings (null = 0xFFFF), int64 size, int64 ticks.

- [ ] **Step 1: Write the failing tests** — `RoundTripsABatchWithNullSiteAndLabel` (two events, one with `Site = null`, `FolderLabel = null`, non-ASCII file name `relatório ção.pdf`, equal after decode); `EmptyBatchRoundTrips`; `TruncatedPayloadIsRefusedNotThrown` (every prefix of a valid payload → `TryDecode` false); `UnknownVersionIsRefused`; `SinceRoundTrips(0)` and `(long.MaxValue)`.
- [ ] **Step 2: Run** `dotnet test tests/Midview.Protocol.Tests --filter DownloadEventsTests` — Expected: FAIL (types missing).
- [ ] **Step 3: Implement** `MessageType` values and `DownloadEvents`.
- [ ] **Step 4: Run** the same command — Expected: PASS.
- [ ] **Step 5: Commit** `feat(protocol): the download event a teacher is told of`.

### Task 2: Agent — reading the mark and deciding

**Files:**
- Create: `src/Midview.Agent/Downloads/ZoneIdentifier.cs`, `src/Midview.Agent/Downloads/DownloadFilter.cs`
- Test: `tests/Midview.Agent.Tests/DownloadFilterTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record ZoneMark(int? ZoneId, string? HostUrl, string? ReferrerUrl)`; `public static class ZoneIdentifier { ZoneMark Parse(string streamText); }` — INI text, `[ZoneTransfer]` section, keys case-insensitive, CRLF or LF.
  - `public sealed record DownloadCandidate(string FileName, string Folder, string? FolderLabel, string? Site, string? HostUrl)`
  - `public static class DownloadFilter { DownloadCandidate? Decide(string fullPath, ZoneMark mark, StudentFolders folders); }`
  - `public sealed record StudentFolders(string Desktop, string Downloads, string Documents, string? ClassFolder)` — labels `Área de Trabalho`, `Downloads`, `Documentos`, `Pasta da turma` (the deepest match wins; anything else → `FolderLabel = null`).

- [ ] **Step 1: Write the failing tests** —
  - `ZoneIdentifier`: parses `[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://a.com/p\r\nHostUrl=https://cdn.a.com/x.exe`; missing keys → null; garbage → all null.
  - `Decide` returns null for: ZoneId null/0/1/2; each ignored extension (`x.crdownload`, `x.part`, `x.partial`, `x.tmp`, `x.download`); paths under `C:\Users\a\AppData\Local\Google\Chrome\User Data\Default\Cache\f`, `...\INetCache\f`, `C:\Windows\Temp\f`, `C:\ProgramData\Midview\f`; `HostUrl` or `ReferrerUrl` starting `file:` or matching `^[A-Za-z]:\\` (zip extraction).
  - `Decide` returns candidate with `Site = "cdn.a.com"` (host of `HostUrl`), with `Site = "a.com"` when only `ReferrerUrl`, with `Site = null` when neither (anonymous window), `FolderLabel = "Área de Trabalho"` for a file on the desktop and `"Pasta da turma"` for a file in the class folder under the desktop, and `null` for `D:\jogos\x.exe`.
- [ ] **Step 2: Run** `dotnet test tests/Midview.Agent.Tests --filter DownloadFilterTests` — Expected: FAIL.
- [ ] **Step 3: Implement** both classes (path compares ordinal-ignore-case, `Uri.TryCreate` for hosts).
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat(agent): tell a browser download from any other file`.

### Task 3: Agent — the day's download log

**Files:**
- Create: `src/Midview.Agent/Downloads/DownloadLog.cs`
- Test: `tests/Midview.Agent.Tests/DownloadLogTests.cs`

**Interfaces:**
- Consumes: `DownloadCandidate` (Task 2), `DownloadEvent` (Task 1).
- Produces: `public sealed class DownloadLog { DownloadLog(string path, Func<DateTime> localNow); DownloadEvent? Add(DownloadCandidate c, long fileId, long size, string user); IReadOnlyList<DownloadEvent> Since(long lastSeen); event Action<DownloadEvent>? Added; public const int MaxEvents = 500; }` — thread-safe; `Add` returns null when not added.

- [ ] **Step 1: Write the failing tests** —
  - `NumbersGrowFromOne` and `SinceReturnsOnlyLater`.
  - `SameFileIdIsAddedOnce` (rename of `.crdownload` → final keeps the ID).
  - `SameHostUrlNameAndSizeSameDayIsACopy` (different file ID, same `HostUrl`, name, size → null); same with `HostUrl == null` is NOT treated as a copy.
  - `KeepsOnlyTodayAndAtMost500` (501st drops the oldest; an event from yesterday is gone after the clock passes midnight).
  - `SequenceKeepsGrowingAcrossDaysAndRestarts` (new `DownloadLog` on the same file the next day: first `Add` gets `last + 1`; `Since(yesterdayLast)` returns only today's).
  - `CorruptFileStartsEmptyButNeverReusesNumbers` (unreadable JSON → empty log; numbering restarts above a value persisted separately in the same file or, if unreadable, from `DateTime.UtcNow.Ticks / 10_000_000`).
  - `AddedFiresOncePerNewEvent`.
- [ ] **Step 2: Run** `dotnet test tests/Midview.Agent.Tests --filter DownloadLogTests` — Expected: FAIL.
- [ ] **Step 3: Implement** with atomic write (temp + `File.Move` overwrite), as other Agent state files.
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat(agent): keep the day's downloads, numbered`.

### Task 4: Agent — watching the disks

**Files:**
- Create: `src/Midview.Agent/Downloads/UsnJournal.cs`, `src/Midview.Agent/Downloads/DownloadWatcher.cs`
- Modify: `src/Midview.Agent/Program.cs` (start the watcher in the service, with `%ProgramData%\Midview\downloads.json`)
- Test: `tests/Midview.Agent.Tests/DownloadWatcherTests.cs`

**Interfaces:**
- Consumes: Tasks 2–3; `UserSessionProcessLauncher.LoggedOnStudent()` and `StudentDesktopCheck.ProfileImagePathOf(sid)` for the student, user name and `StudentFolders`.
- Produces: `public sealed class DownloadWatcher : IDisposable { DownloadWatcher(DownloadLog log, Func<(string User, StudentFolders Folders)?> student, IEnumerable<string> volumes, Action<string> log); void Start(); }`; `internal static class UsnJournal` with `TryOpen(string volume)`, `Read(...)` returning `(long FileId, string? Path, uint Reason)` records, `ReadZoneIdentifier(string path) -> string?`.
- Reacts to records whose reason has `USN_REASON_NAMED_DATA_EXTEND | NAMED_DATA_OVERWRITE | STREAM_CHANGE | RENAME_NEW_NAME | CLOSE`; resolves the path by ID; reads `path:Zone.Identifier`; ignores while no student is logged on. Starts at the journal's current USN (no backlog). Journal missing/disabled on a volume → log once and fall back to a `FileSystemWatcher` (recursive) on the student's profile folder.

- [ ] **Step 1: Write the failing tests** (integration, real NTFS under `%TEMP%`, skipped with a message if the journal can't be opened without admin):
  - `AFileWithAnInternetMarkIsLoggedWithin5Seconds` — write `x.exe` + `x.exe:Zone.Identifier` (`ZoneId=3`, `HostUrl=https://s.test/x.exe`) → one event, `Site = "s.test"`.
  - `TheCrdownloadRenamedIsOneEventWithTheFinalName`.
  - `AFileWithoutMarkIsNotLogged`; `ACopyOfADownloadIsNotLoggedAgain`.
  - `FallbackWatcherLogsInTheProfileWhenTheJournalCantOpen` (inject a volume list that fails).
- [ ] **Step 2: Run** `dotnet test tests/Midview.Agent.Tests --filter DownloadWatcherTests` — Expected: FAIL.
- [ ] **Step 3: Implement** P/Invoke + loop on a background thread (`Thread.Sleep(500)` between reads when nothing new; never throws out of the loop).
- [ ] **Step 4: Run** — Expected: PASS (or SKIP with the reason when not elevated; then run once elevated and record it in the commit message).
- [ ] **Step 5: Commit** `feat(agent): notice browser downloads anywhere on the PC`.

### Task 5: Agent — serving `WatchDownloads`

**Files:**
- Create: `src/Midview.Agent/Downloads/DownloadWatchHandler.cs`
- Modify: `src/Midview.Agent/AgentServer.cs` (branch after `HoldSwitchUserBlock`, gated `&& _downloads is not null`; new optional ctor param `DownloadWatchHandler? downloads = null`), `src/Midview.Agent/Program.cs`
- Test: `tests/Midview.Agent.Tests/DownloadWatchServerTests.cs` (molde `SwitchUserBlockServerTests.cs`)

**Interfaces:**
- Consumes: `DownloadLog.Since`, `DownloadLog.Added`, `DownloadEvents` codec.
- Produces: `public sealed class DownloadWatchHandler { DownloadWatchHandler(DownloadLog log); void Hold(long lastSeen, Action<Message> send, Func<Message> receiveNext); }` — sends `Since(lastSeen)` at once (possibly empty), then each `Added` event, and an empty batch every 5 s; reading heartbeats on the connection's 10 s timeout ends the hold.

- [ ] **Step 1: Write the failing tests** — `SendsWhatCameAfterTheLastSeenAtOnce`; `SendsANewDownloadWithin1Second`; `TwoTeachersEachGetTheEvent`; `StopsWhenHeartbeatsStop`; `AnAgentWithoutTheHandlerAnswersThePlainNo` (CommandAck `[0]`).
- [ ] **Step 2: Run** `dotnet test tests/Midview.Agent.Tests --filter DownloadWatchServerTests` — Expected: FAIL.
- [ ] **Step 3: Implement** (sending serialized under a lock: the `Added` event and the keep-alive come from different threads).
- [ ] **Step 4: Run** — Expected: PASS; then the whole `Midview.Agent.Tests` (the 9 known local folder-permission failures from memory may stay).
- [ ] **Step 5: Commit** `feat(agent): tell a teacher of each download as it happens`.

### Task 6: Master — receiving and keeping the day

**Files:**
- Create: `src/Midview.Master/DownloadWatchKeeper.cs`, `src/Midview.Master/DownloadDay.cs`
- Test: `tests/Midview.Master.Tests/DownloadWatchKeeperTests.cs`, `tests/Midview.Master.Tests/DownloadDayTests.cs`

**Interfaces:**
- Consumes: Task 1 codec; `CommandClient`/`SecureChannel` as `SwitchUserBlockKeeper` uses them.
- Produces:
  - `public sealed class DownloadWatchKeeper : IDisposable { static bool AppliesTo(KnownMachine m); DownloadWatchKeeper(KnownMachine m, string agentThumbprint, X509Certificate2 cert, Func<long> lastSeen, int port = ConnectionClient.AgentPort); event Action<IReadOnlyList<DownloadEvent>>? Received; void Start(); }` — `AppliesTo` = PC with Agent thumbprint (as `SwitchUserBlockKeeper.AppliesTo`); reconnect every 3 s, after `CommandAck` every 5 min; heartbeat 3 s.
  - `public sealed class DownloadDay { DownloadDay(string path, Func<DateTime> localNow); long LastSeen(string machine); IReadOnlyList<(string Machine, DownloadEvent Event)> Add(string machine, IReadOnlyList<DownloadEvent> events); IReadOnlyList<(string Machine, DownloadEvent Event)> All { get; } int Unseen(string machine); void MarkSeen(); }` — file `MasterData.Folder\downloads-hoje.json`; `Add` returns only events with `Seq > LastSeen`; a new day clears events but keeps `LastSeen`.

- [ ] **Step 1: Write the failing tests** —
  - Keeper against a fake TLS server on loopback: `AsksFromTheLastSeenNumber`; `RaisesReceivedForEachBatchButNotForEmptyKeepAlives`; `ReconnectsAfterTheAgentRestarts`; `OldAgentIsRetriedAfterMinutesNotSeconds`; `AppliesToNeitherPhonesNorPcsWithoutAgent`.
  - Day: `AddReturnsOnlyNew`; `ReopenedTheSameDayKeepsEventsAndNumbers`; `NextDayStartsEmptyButKeepsNumbers`; `UnseenCountsUntilMarkSeen`.
- [ ] **Step 2: Run** `dotnet test tests/Midview.Master.Tests --filter "DownloadWatchKeeperTests|DownloadDayTests"` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat(master): hear of each student's downloads`.

### Task 7: Master — texts and rules (pure)

**Files:**
- Create: `src/Midview.Master/DownloadText.cs`
- Modify: `src/Midview.Master/GridViewFile.cs` (add `DownloadAlerts Alerts = DownloadAlerts.All` to `GridView`; `public enum DownloadAlerts { All, ProgramsOnly, Off }`)
- Test: `tests/Midview.Master.Tests/DownloadTextTests.cs`

**Interfaces:**
- Produces: `public static class DownloadText { bool IsProgram(string fileName); bool Alerts(DownloadEvent e, DownloadAlerts setting); string Title(string machine, IReadOnlyList<DownloadEvent> events); string Detail(DownloadEvent e, DateTime localTime); string Badge(int count); string Site(DownloadEvent e); }`

- [ ] **Step 1: Write the failing tests** — `Title("ALUNO-12", [one])` = `ALUNO-12 baixou jogo-online.exe`, with 3 = `ALUNO-12 baixou 3 arquivos`; `Detail` = `de site-de-jogos.com · na Área de Trabalho · 14:32`, without site = `site desconhecido · na Área de Trabalho · 14:32`, without label = folder path shortened to the last two parts (`D:\jogos`); `Badge(0)` = `""`, `Badge(2)` = `⬇ 2`; `IsProgram` true for each of the 8 extensions in any case, false for `.pdf`; `Alerts` per setting; `GridViewFile` loads an old file without `Alerts` as `All`.
- [ ] **Step 2: Run** `dotnet test tests/Midview.Master.Tests --filter DownloadTextTests` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat(master): the words of a download notice`.

### Task 8: Master — notice, badge, list and setting (UI)

**Files:**
- Create: `src/Midview.Master/DownloadNoticeWindow.xaml(.cs)`, `src/Midview.Master/DownloadNotices.cs`, `src/Midview.Master/DownloadsWindow.xaml(.cs)`
- Modify: `src/Midview.Master/MachineTile.cs` (`DownloadBadge` string, as `BlockBadge`), `src/Midview.Master/MainWindow.xaml` (badge beside `BlockBadge`; tile menu item `Downloads...` after `Recolher arquivos...`), `src/Midview.Master/MainWindow.xaml.cs` (start a `DownloadWatchKeeper` per tile next to the `ThumbnailPoller` at the poller's creation, dispose with it; route `Received` → `DownloadDay.Add` → badge + notices), `src/Midview.Master/MachinesWindow.xaml(.cs)` (card "Avisar de downloads" in Avançado, three radio buttons, as `RoomPlacesSetting`)
- Test: `tests/Midview.Master.Tests/DownloadNoticesTests.cs`

**Interfaces:**
- Consumes: Tasks 6–7.
- Produces: `public sealed class DownloadNotices { DownloadNotices(Action<NoticeContent> show, Action<NoticeContent> update, Action<NoticeContent> hide, Func<DateTime> now); void Arrived(string machine, IReadOnlyList<DownloadEvent> events, bool live); }` with `public sealed record NoticeContent(string Machine, string Title, string Detail)` — pure stacking: at most 3, a machine's notice already shown is updated (grouped), `live == false` (backlog on opening) shows nothing.

- [ ] **Step 1: Show a preview first.** Before writing XAML, render a mock of the notice and of the list in the Master's theme (as the earlier previews: harness photo off-screen) and get the user's OK. Only then continue.
- [ ] **Step 2: Write the failing tests** — `AFourthMachineWaitsUntilOneHides`; `TheSameMachineUpdatesItsNotice`; `BacklogShowsNoNotice`; `SettingOffShowsNothingButTheListGetsIt` (via `DownloadText.Alerts`).
- [ ] **Step 3: Run** `dotnet test tests/Midview.Master.Tests --filter DownloadNoticesTests` — Expected: FAIL.
- [ ] **Step 4: Implement** `DownloadNotices`, the windows (notice: `Topmost`, `ShowActivated=false`, `WindowStyle=None`, `ShowInTaskbar=false`, 8 s `DispatcherTimer` paused on `MouseEnter`; buttons `Ver a tela` → existing `OpenScreen(tile, control: false)`, `Ver todos os downloads` → `DownloadsWindow`), badge, menu item, setting card, wiring.
- [ ] **Step 5: Run** the full `Midview.Master.Tests` — Expected: PASS.
- [ ] **Step 6: Check on screen** with the capture harness (fake room + one fake Agent sending a `DownloadEvents` batch): notice in the corner, badge on the tile, list window. Send the pictures to the user.
- [ ] **Step 7: Commit** `feat(master): tell the teacher when a student downloads a file`.

### Task 9: Privacy text

**Files:**
- Modify: `site/index.html`, `site/en/index.html` (Privacidade list, item "Avise a turma"), `README.md` (same section)

- [ ] **Step 1:** Add one sentence: PT `O Midview também avisa o professor dos arquivos que o aluno baixa, com o nome, a pasta e o site de origem.` / EN `Midview also tells the teacher about the files a student downloads, with the name, folder and source website.` — and the feature in "Funções > Turma" or "E mais" as a short item.
- [ ] **Step 2:** Open the site locally (launch config `site`) and check both languages.
- [ ] **Step 3: Commit** `docs: the download notice in the site and README` — do not push until the version with the feature is published.

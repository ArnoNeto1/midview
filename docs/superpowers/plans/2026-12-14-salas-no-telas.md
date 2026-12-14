# Várias salas no Telas — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The teacher creates rooms ("salas") and picks one in the Telas menu; the grid and the toolbar then show and act only on that room's machines.

**Architecture:** Each `KnownMachine` gets an optional `Room` name; the list of rooms (so an empty one can exist) is its own small file. The Telas choice becomes "a device kind or a room": a room choice forces `DeviceFilter.All` and narrows by `Room`. Everything that already follows the Telas filter (grid, toolbar reach, badge, empty notice, saved grid view) learns the room.

**Tech Stack:** C# .NET 8, WPF (Midview.Master only), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-14-salas-no-telas-design.md`

## Global Constraints

- Only Midview.Master changes; Agent, Session, Protocol and Android are untouched.
- A classroom list or grid view from before rooms loads unchanged: every machine "sem sala", the choice `Todos`.
- With no room created, the Telas menu and everything else look exactly as today.
- A room choice and "Só os computadores / celulares / tablets" don't combine: picking one clears the other.
- Agendar stays one schedule for all rooms (no per-room schedule).
- Deleting a room never removes machines: they go back to "sem sala".
- Texts in Brazilian Portuguese, program tone; code/comments English; never name Veyon.
- Ruling: the existing first item keeps its label `Todos` (the spec sketch wrote "Todas"; changing a label teachers know isn't asked for).

## Review Focus

1. A room renamed or deleted while it is the current Telas choice: the grid switches to `Todos` (deleted) or keeps showing it under the new name (renamed) — Task 3/5 tests.
2. The saved grid view names a room that no longer exists (deleted on another run, file edited): opens on `Todos` — Task 3 test.
3. "Editar a máquina" and re-pairing a machine keep its room — Task 1 test (`KeepingRoomOf`) and Task 4 test.
4. Room names: blank, only spaces, duplicate in another case ("lab 2" vs "Lab 2"), over 40 characters — refused with a message — Task 1 tests.
5. A room with hidden machines ("Esconder da sala"): hidden ones stay out of the room's count and grid — Task 2 test.

---

## File Structure

- `src/Midview.Master/KnownMachine.cs` — `Room` field, `KeepingRoomOf`.
- `src/Midview.Master/Rooms.cs` (new) — room names: validation, rename/delete over a roster; `RoomsFile` load/save.
- `src/Midview.Master/DeviceSupport.cs`, `GridFilter.cs` — room-aware `Shows`, `ToolbarReach`, `EmptyNotice`.
- `src/Midview.Master/GridViewFile.cs` — `GridView.Room`.
- `src/Midview.Master/MainWindow.Screens.cs`, `MainWindow.xaml.cs` — current room state, Telas menu, badge, tooltip.
- `src/Midview.Master/MainWindow.Rooms.cs` (new) — "Mover para a sala ›", "+ Nova sala...", pairing into the room, rename/delete wiring.
- `src/Midview.Master/MachinesWindow.xaml(.cs)` — "Salas" card in Avançado.
- `src/Midview.Master/Roster.cs`, `MainWindow.xaml.cs:~1703` — keep the room when a machine is re-paired or edited.

---

### Task 1: Rooms in the model

**Files:**
- Modify: `src/Midview.Master/KnownMachine.cs`, `src/Midview.Master/Roster.cs` (where `KeepingMacAddressOf(roster[index])` is applied), `src/Midview.Master/MainWindow.xaml.cs` (~1703, `KeepingMacAddressOf(machine).KeepingKindOf(machine)`)
- Create: `src/Midview.Master/Rooms.cs`
- Test: `tests/Midview.Master.Tests/RoomsTests.cs`, add to `KnownMachineTests.cs`, `KnownMachinesFileTests.cs`, `RosterTests.cs`

**Interfaces:**
- Produces:
  - `KnownMachine` gets a last positional `[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? Room = null` (null = "sem sala"); `public KnownMachine KeepingRoomOf(KnownMachine previous)` — when `Room` is null and it's the same host (same rule as `KeepingKindOf`), takes `previous.Room`.
  - `public static class Rooms { public const int MaxLength = 40; string? Problem(string name, IReadOnlyList<string> existing); IReadOnlyList<KnownMachine> Renamed(IReadOnlyList<KnownMachine> roster, string from, string to); IReadOnlyList<KnownMachine> Removed(IReadOnlyList<KnownMachine> roster, string room); int CountIn(IEnumerable<KnownMachine> machines, string room); }` — names compared trimmed and case-insensitive.
  - `public static class RoomsFile { static string DefaultPath => Path.Combine(MasterData.Folder, "salas.json"); IReadOnlyList<string> Load(string path); void Save(string path, IReadOnlyList<string> rooms); }` — missing/unreadable → empty; atomic write like `GridViewFile`.
  - Problem texts (exact): blank → `Escreva o nome da sala.`; duplicate → `Já existe uma sala com esse nome.`; too long → `O nome da sala pode ter até 40 letras.`

- [ ] **Step 1: Write the failing tests** — `Problem("", …)`, `Problem("   ", …)` blank; `Problem("lab 2", ["Lab 2"])` duplicate; 41 chars too long; `"Laboratório 2"` ok (null). `Renamed` moves only that room's machines; `Removed` sets them to null and leaves others; `CountIn` counts case-insensitively. `RoomsFile` round-trips and returns empty on missing/garbage. `KnownMachinesFile`: a machine with `Room` round-trips; an old file without `Room` loads null and saving a roomless machine writes no `Room` key. `KeepingRoomOf` keeps the room for the same host, not for another host. Roster re-pair (`Roster.Place`) keeps the room.
- [ ] **Step 2: Run** `dotnet test tests/Midview.Master.Tests --filter "RoomsTests|KnownMachineTests|KnownMachinesFileTests|RosterTests"` — Expected: FAIL.
- [ ] **Step 3: Implement**, and apply `.KeepingRoomOf(...)` next to the two existing `KeepingMacAddressOf` uses.
- [ ] **Step 4: Run** the same — Expected: PASS.
- [ ] **Step 5: Commit** `feat(master): machines can belong to a room`.

### Task 2: The filter learns the room

**Files:**
- Modify: `src/Midview.Master/DeviceSupport.cs`, `src/Midview.Master/GridFilter.cs`
- Test: `tests/Midview.Master.Tests/DeviceSupportTests.cs`, `GridFilterTests.cs`

**Interfaces:**
- Consumes: `KnownMachine.Room` (Task 1).
- Produces: optional trailing `string? room = null` on `DeviceSupport.Shows(KnownMachine, DeviceFilter, string? room = null)`, both `ToolbarReach` overloads, `GridFilter.Shows(...)` and `GridFilter.EmptyNotice(...)`. With `room` non-null the device filter is ignored and a machine shows iff its `Room` equals `room` (trimmed, case-insensitive).
- Empty room notice (exact): `Nenhuma máquina na sala {room}. Em "Todos", clique com o botão direito numa máquina e escolha "Mover para a sala".`

- [ ] **Step 1: Write the failing tests** — `Shows` with a room: in-room PC and phone true, other room false, roomless false; `ToolbarReach` with a room reaches only that room (and phone-only actions keep only its Android devices); `EmptyNotice` for an empty room gives the exact text; for a room whose machines are all off gives the existing "Nenhuma máquina online agora..." (with Só online on); hidden machines are not in `_tiles` so they never count (assert `Rooms.CountIn` over the shown roster excludes them — the caller passes non-hidden machines; document it in a test with a roster lacking the hidden one).
- [ ] **Step 2: Run** `dotnet test tests/Midview.Master.Tests --filter "DeviceSupportTests|GridFilterTests"` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS (all existing tests in those files still pass unchanged).
- [ ] **Step 5: Commit** `feat(master): the grid and the toolbar can be narrowed to a room`.

### Task 3: Telas menu, current room, saved view

**Files:**
- Modify: `src/Midview.Master/MainWindow.Screens.cs`, `src/Midview.Master/MainWindow.xaml.cs` (`_devices` at ~111, `ShowDevices` ~367, `ToolbarTiles` ~1193, `ReachNotice` ~258, `EmptyNotice`/`_shownTiles.Filter` ~97), `src/Midview.Master/GridViewFile.cs`, `src/Midview.Master/MainWindow.TileLayout.cs` (~211 grid save)
- Test: `tests/Midview.Master.Tests/ScreensMenuTests.cs`, `GridViewFileTests.cs`

**Interfaces:**
- Consumes: Task 1 (`RoomsFile`, `Rooms.CountIn`), Task 2 (room-aware filter).
- Produces:
  - `GridView` gets trailing `string? Room = null`; carried by every save (incl. MainWindow.TileLayout.cs ~211).
  - MainWindow field `string? _room`; `private void ShowRoom(string? room)` (sets `_room`, sets `_devices = DeviceFilter.All`, refreshes like `ShowDevices`); `ShowDevices` sets `_room = null`. On load, a saved `Room` not in `RoomsFile.Load` → null.
  - `ScreensMenu(...)` gains parameters `IReadOnlyList<(string Name, int Count)> rooms, string? currentRoom, Action<string> showRoom, Action newRoom` (with defaults so existing callers/tests compile). Items: `Todos`, then one checkable item per room `"{Name} ({Count})"` (only if any room), separator, `Computadores`/`Celulares`/`Tablets` as today, separator, `+ Nova sala...`, `Escondidas (N)`. `Todos` is checked only when `_devices == All && currentRoom == null`.
  - `ScreensToolTip` for a room (exact): `Mostrando só a sala {room}: os botões valem só para ela. Escolha aqui as telas que aparecem.`; the filter badge shows while a room is chosen.
- [ ] **Step 1: Write the failing tests** — menu with no rooms equals today's item headers (regression); with rooms lists `Laboratório 1 (31)`, `Laboratório 2 (24)` in name order between `Todos` and the separator; the current room checked and `Todos` not; clicking a room calls `showRoom(name)`; `+ Nova sala...` calls `newRoom`; GridView with `Room` round-trips and an old file loads `Room = null`.
- [ ] **Step 2: Run** `dotnet test tests/Midview.Master.Tests --filter "ScreensMenuTests|GridViewFileTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** (`_shownTiles.Filter`, `ToolbarTiles`, `ReachNotice`, `EmptyNotice`, `ShowScreensBadge` all pass `_room`).
- [ ] **Step 4: Run** the focused tests, then the whole `tests/Midview.Master.Tests` — Expected: PASS.
- [ ] **Step 5: Commit** `feat(master): pick a room in Telas`.

### Task 4: Create rooms, move machines, pair into the room

**Files:**
- Create: `src/Midview.Master/MainWindow.Rooms.cs`
- Modify: `src/Midview.Master/MainWindow.xaml` (tile menu item `Mover para a sala` after `Esconder da sala`), `src/Midview.Master/MainWindow.xaml.cs` (`OnMachineMenuOpening` fills it; `AddMachines` ~1729)
- Test: `tests/Midview.Master.Tests/RoomMoveTests.cs`

**Interfaces:**
- Consumes: Tasks 1–3.
- Produces:
  - `+ Nova sala...` opens a small dialog in the program's style (`QuestionWindow` or a TextBox dialog following existing ones) with title `Nova sala`, field label `Nome da sala`, buttons `Criar` / `Cancelar`; `Rooms.Problem` shown inline; on Criar saves `RoomsFile` and `ShowRoom(name)`.
  - Tile submenu `Mover para a sala ›`: one item per room (checked when all targets are in it), separator, `Sem sala`; acts on `TargetsOf(tile)`, saves the classroom list once, refreshes grid/counts. Hidden when no room exists.
  - A pure helper `internal static IReadOnlyList<KnownMachine> MovedTo(IReadOnlyList<KnownMachine> roster, IReadOnlyCollection<string> names, string? room)` in `Rooms` (add to Task 1's class here).
  - `AddMachines`: a newly paired machine with `Room == null` gets `_room` when one is chosen.
- [ ] **Step 1: Write the failing tests** — `MovedTo` moves only the named machines and leaves the rest; `MovedTo(..., null)` clears; a paired machine joins the current room (test the pure decision: `Rooms.ForNewMachine(KnownMachine m, string? currentRoom)` returns `m with { Room = currentRoom }` only when `m.Room` is null); edit keeps room (already Task 1) — add an end-to-end check that re-pairing through `Roster.Place` keeps a moved machine's room.
- [ ] **Step 2: Run** `dotnet test tests/Midview.Master.Tests --filter "RoomMoveTests|RoomsTests"` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat(master): new rooms and moving machines into them`.

### Task 5: Rename and delete rooms (Avançado)

**Files:**
- Modify: `src/Midview.Master/MachinesWindow.xaml(.cs)` (Avançado section, after the "Telas da sala" card, following `RoomPlacesSetting`), `src/Midview.Master/MainWindow.Rooms.cs`, `MainWindow.xaml.cs` (where `MachinesWindow` is created ~1619)
- Test: `tests/Midview.Master.Tests/RoomsTests.cs`, `MachinesWindow` tests if a pattern exists for cards

**Interfaces:**
- Consumes: Tasks 1–4.
- Produces: `public sealed record RoomsSetting(Func<IReadOnlyList<(string Name, int Count)>> List, Func<string, string, string?> Rename, Action<string> Delete)` passed to `MachinesWindow`; card title `Salas`, hint `Escolha a sala em Telas. Apagar uma sala não tira as máquinas do Midview: elas ficam sem sala.`; one row per room `{Name} ({Count})` with `Renomear...` and `Apagar`; `Apagar` asks `Apagar a sala {Name}? As {Count} máquinas dela ficam sem sala.` (`Apagar` / `Cancelar`). `Rename` returns the problem text or null. MainWindow: rename updates `RoomsFile`, the classroom list (`Rooms.Renamed`) and `_room` if it was the current one; delete updates both and switches to `Todos` if it was current. With no room: the card says `Nenhuma sala criada. Crie uma em Telas › + Nova sala.`
- [ ] **Step 1: Write the failing tests** — rename to a duplicate returns the duplicate text and changes nothing; rename of the current room keeps it current under the new name; delete of the current room makes the choice `Todos` and its machines roomless (test through a small pure state helper `Rooms.AfterRename/AfterDelete(string? current, …)` returning the new current room).
- [ ] **Step 2: Run** `dotnet test tests/Midview.Master.Tests --filter RoomsTests` — Expected: FAIL.
- [ ] **Step 3: Implement**, then render the Avançado card and the Telas menu with rooms off-screen to PNG (as Task 8 of the downloads plan did) into the plan workspace and hand the paths to the controller.
- [ ] **Step 4: Run** the whole `tests/Midview.Master.Tests` — Expected: PASS.
- [ ] **Step 5: Commit** `feat(master): rename and delete rooms`.

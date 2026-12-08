# SideView UI host Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn SideView into a minimal Windows-only KSP mod that opens a borderless extra window at game start and lets other mods put uGUI on it through a copied source file.

**Architecture:** One `KSPAddon` (`Startup.Instantly`, kept alive) activates the extra display, applies `Display.SetParams`, and owns a clearing camera, one overlay canvas per requesting mod, a per-frame input lock and (if the probe shows it is needed) a pointer-position fix for display 1's canvases. Mods reach it through `SideViewClient.cs`, which finds the static `SideView.Api` class by reflection. A probe spike runs first and settles the four unverified points of the spec before the API is fixed.

**Tech Stack:** C# 8, net48, KSP 1.12.5 / Unity 2019.4.18f1, uGUI + TextMeshPro, KSP `PopupDialog`/`DialogGUI`, `ApplicationLauncher`, `InputLockManager`. Tests are in-game test mods in MechJeb2_UI, run through the dispatcher.

**Spec:** `docs/superpowers/specs/2026-12-07-sideview-ui-host-design.md` (this repo).

## Global Constraints

- Windows only: `Application.platform == RuntimePlatform.WindowsPlayer`, checked before any `Activate()`; elsewhere log once and stay inactive.
- No P/Invoke except user32 calls that read KSP's main window position and client rect (`EnumWindows`, `GetClientRect`, `ClientToScreen`, `IsWindow`, class and title lookups). Nothing writes to a window or sends input. `Display.SetParams` is the only other Windows-only API used.
- Borderless window only. SideView does not change KSP's main window. It corrects uGUI's pointer instead: an input override on the module (chained to whatever override is already there) adds the main window's client offset to a position outside the client area. Only if the main window or its client rect can't be read does it fall back to forcing the main window borderless fullscreen (`Screen.SetResolution`, at most 5 changes per scene), and the settings window (Task 6) must say so then. Code that reads `Input.mousePosition` directly gets the uncorrected value and must use the Api (`SideViewHost.CorrectPointer`, Task 4's `PointerPosition` and `ToWindowPosition`).
- No dependency on KodeKit, MechJeb or any other mod. SideView logs as `[SideView]`.
- The client file uses only .NET, Unity and KSP types, never a SideView type; every call returns null/false/default and never throws when SideView is missing, inactive or older than the client.
- Settings file: `GameData/SideView/PluginData/settings.cfg`, keys `enabled` (default true), `monitor` (default 1), `width`, `height`, `x`, `y` (relative to that monitor; defaults: the whole monitor, 0, 0), `clearColor`.
- **A SideView run takes both of the user's monitors**: the extra window covers the second, and KSP's main window stays as KSP set it on the first. Every KSP run of a test in this plan goes through the dispatcher with `-Machine pc -Foreground` (a background KSP draws inside a hidden launcher window; a second display there is untested), and **only after the user says yes to that run in chat**, saying it takes both screens. Runs therefore stay in the main session: a subagent can't ask. Simulated input uses Spike 194's `FakeInput`, never `SendInput`.
- **No Harmony in SideView.** If the only working pointer fix needs Harmony, stop and ask the user: it would be a dependency.
- **Screenshots:** TestKit's main-screen shot aborted once display 2 was active (Spike 127). Shots in this plan use the display-1 capture Task 1 proves, and the main-screen capture Task 1 proves still works.
- Build and repo rules of MechJeb2_UI's `CLAUDE.md` apply to the spikes: one folder each, a `RESULTS.md`, results and numbers committed and pushed there. In the SideView repo, commit on the branch `ui-host`; push nothing without the user's word. No attribution lines in commits.

## Review Focus

1. **A second copy of the client in another mod** (two assemblies each compile `SideViewClient.cs`): both must work, with no type clash. → Task 5 test `TwoClientsShareTheWindow`.
2. **A mod asking before SideView is ready** (its own `Startup.Instantly` addon runs first, or SideView is disabled): `GetCanvas` returns null, and works once `IsAvailable` turns true. → Task 5 test `EarlyRequestIsNull`.
3. **The lock left set** after the pointer leaves the window by a scene change, an alt-tab or KSP losing focus. → Task 4 test `LockReleasedOnSceneChange`.
4. **Bad settings** (monitor index past the monitor count, size 0, negative size, unreadable colour): SideView falls back to defaults or stays inactive with one log line, and never throws at startup. → Task 2 test `BadSettingsFallBack`.
5. **KSP's own UI on the main screen** with SideView active, especially with the pointer fix in place: stock buttons and KSP's drag (the staging stack, the part list) still work. → Task 3 test `MainScreenUiUnchanged`.

---

### Task 1: Probe spike: the four unverified points

A throwaway test mod in MechJeb2_UI that does what SideView will do (activate display 1, `SetParams`, clearing camera, an overlay canvas) and checks the spec's unverified items. Its results decide the `ControlTypes` mask, whether a pointer fix is needed and how it works, and the final client signatures.

**Files:**
- Create: `MechJeb2_UI/Spikes/Spike227-SideViewProbe/SideViewProbe.csproj` (like Spike 123's; links `..\..\TestKit\TestGuard.cs`, `Screenshot.cs` and `..\Spike194-UnityInputInject\src\FakeInput.cs`; adds the Harmony reference FakeInput needs, as Spike 194's csproj does)
- Create: `MechJeb2_UI/Spikes/Spike227-SideViewProbe/src/SideViewProbe.cs`
- Create: `MechJeb2_UI/Spikes/Spike227-SideViewProbe/RESULTS.md`

**Interfaces:**
- Produces (in RESULTS.md, read by Tasks 3 to 5): the `ControlTypes` mask that stops KSP's mouse reactions; "pointer fix needed: yes/no" and, if yes, which approach worked; whether `RelativeMouseAt` reports display 1 for a window moved onto another monitor; whether keys reach KSP and a `TMP_InputField` on display 1 after a click there.

- [ ] **Step 0: Read before writing the probe** (cheaper than a run): decompile `KSP_x64_Data\Managed\UnityEngine.UI.dll` with ilspycmd into the scratchpad and read how `Slider`, `ScrollRect`, `GraphicRaycaster` and `PointerInputModule` use `eventData.position` and `RelativeMouseAt`; read `StandaloneInputModuleCustom` in `D:\KSP\KSP-1.12.5.3190`, and how `FlightCamera` and `EditorCamera` read the wheel and mouse (`Input.GetAxis`? `GameSettings.AXIS_MOUSEWHEEL`? `Mouse`?) against Spike 194's table of what FakeInput reaches. Write the findings into RESULTS.md first; they may settle the drag question and show where a fix hooks.
- [ ] **Step 1: Write the checks** in `SideViewProbe.cs`, one PASS/FAIL line each. The probe activates display 1 from a `Startup.Instantly` addon, as SideView will (earlier spikes activated at the main menu). Checks in the main menu unless noted:
  - `FakeInputReachesDisplay1` (**first; a stop condition**): with FakeInput's pointer at a raw position on display 1, does `Display.RelativeMouseAt(Input.mousePosition)` report z = 1 and the expected position, or does it follow the real cursor? If it follows the real cursor, stop and report: every later test would need real input.
  - `Screenshots`: a capture of display 1 and a TestKit shot of the main screen both produce a non-black image with display 1 active.
  - `ClickOnDisplay1`: a `Button` on display 1 gets exactly one click from a FakeInput click at its centre (raw position = display-1 position mapped back to `Input.mousePosition` space; find the mapping from `RelativeMouseAt` of probe points first and log it).
  - `SliderDrag`: a horizontal `Slider` (0..1, 400 px wide) dragged from its left end by 200 display-1 pixels ends at 0.5 ± 0.05.
  - `ScrollRectDrag`: a `ScrollRect` content dragged up by 100 px moves by 100 ± 5 px.
  - `PanelDrag`: a panel with an `IDragHandler` that moves itself with `ScreenPointToLocalPointInRectangle(eventData.position)` follows a 150 px drag within ± 5 px.
  - `InputFieldTyping`: a `TMP_InputField` on display 1, clicked then fed "abc" through FakeInput's key queue, reads "abc".
  - `MovedWindow`: after `SetParams` puts the window on the main monitor, `RelativeMouseAt` of a point inside it reports z = 1.
  - `Isolation`: a button on display 0 at the same pixel position as the display-1 button gets nothing when display 1's is clicked, and the reverse (Spike 123's pairs).
  - In flight on the pad (`TestFlight.GoPad`), control first: a fake wheel scroll and right-drag **on the main screen** must change `FlightCamera.fetch.Distance` and the camera's heading, or the faked input doesn't reach the camera and the lock checks mean nothing (stop and find a way to fake it). Then, with the pointer faked on display 1: `ScrollZoomsMainCamera` (does `FlightCamera.fetch.Distance` change on a fake wheel scroll? expected yes without a lock), then the same with each candidate lock (`ControlTypes.CAMERACONTROLS`, then `| ControlTypes.UI`… as needed) until it no longer changes, plus a right-drag for camera rotation. Log the smallest mask that stops both. Repeat zoom in the VAB (`EditorCamera`) and KSC scene if time allows.
- [ ] **Step 2: Build** with `dotnet build -c Release` in the spike folder. Expected: no errors.
- [ ] **Step 3: Ask the user for the run** (it covers their second monitor), then submit: `pwsh -NoProfile -File Tools\dispatch\ksp-queue.ps1 submit -Owner <session> -Mod SideViewProbe -TestBin Spikes\Spike227-SideViewProbe\bin\Release -Machine pc -Foreground -LimitSeconds 600 -Jpeg -Quiet`, then `ksp-queue.ps1 wait -Id <job>` in the background. Expected: every check reports PASS or FAIL (none missing), no `[EXC]` lines.
- [ ] **Step 4: If any of `SliderDrag`, `ScrollRectDrag`, `PanelDrag` fails, try the central fix** in the probe and rerun (asking again): a `BaseInput` subclass set as `StandaloneInputModuleCustom.inputOverride` whose `mousePosition` returns the display-relative position only while the pointer is on display 1, keeping `GraphicRaycaster`'s per-display routing: raycasters run `RelativeMouseAt` again on the position they get, so a display-relative position may be routed to display 0. `ClickOnDisplay1`, `Isolation` and a click on a main-screen button must all still pass; if the override breaks `Isolation`, try a raycaster subclass on SideView's canvases instead. If FakeInput's own `inputOverride` gets in the way, chain them: SideView's override wraps whatever was there. Record which approach passed, or that none did.
- [ ] **Step 5: Keyboard focus check by hand**: FakeInput fakes focus, so the real case needs the user. Ask the user to run the probe with `-Foreground` and a `manual` options file: click the display-1 input field, type, then press a KSP key (e.g. `M` in flight) and say what happened. Record the answer.
- [ ] **Step 6: Write `RESULTS.md`** (question, setup, each check, the conclusions listed under Interfaces), update the spec's "Unverified" section with the answers, and commit and push MechJeb2_UI. The spec change waits for Task 2, which creates `ui-host`, and goes in its first commit.

**Stop here and report to the user** if the probe shows a blocker (clicks don't route with SideView's camera, no lock mask works, or no pointer fix works). The rest of the plan assumes it doesn't.

### Task 2: The branch, the settings and the window

**Files:**
- Branch: `ui-host` from `master` in a worktree (`SideView-worktrees\ui-host`, beside the repo). Copy in the main checkout's untracked `SideView.csproj` and `Directory.Build.props` (both needed to build; `Directory.Build.props.user` stays untracked). Remove the map view: `SideView.cs` and `SideView - Copy.cs` are not part of the branch (the map view stays on `claude/ksp-mod-sideview-code-485956`).
- Modify: `SideView.csproj` (`<Compile Include="src\**\*.cs" />`, add `Unity.TextMeshPro`, `UnityEngine.UI` references as needed; keep the copy target)
- Create: `src/Settings.cs`, `src/SideViewHost.cs`
- Create: `MechJeb2_UI/Spikes/Spike228-SideViewHost/` (csproj referencing `..\..\..\SideView-worktrees\ui-host\SideView.csproj` with its output copied into the test's bin, so `SideView.dll` deploys with the test; `src/SideViewHostTest.cs`; `RESULTS.md`)

**Interfaces:**
- Produces: `internal sealed class Settings { bool Enabled; int Monitor; int Width; int Height; int X; int Y; Color ClearColor; static Settings Load(); void Save(); }` (Width/Height 0 = whole monitor after load); `public sealed class SideViewHost : MonoBehaviour { static SideViewHost Instance; bool Active; int DisplayIndex; void ApplyWindow(int width, int height, int x, int y); Settings Settings; }`.

- [ ] **Step 1: Write the tests** in `SideViewHostTest.cs` (main menu): `WindowActive` (`Display.displays[1].active` and `SideViewHost.Instance.Active` by reflection), `WindowSize` (`renderingWidth/Height` equal the settings, or the monitor's size when 0), `ClearCamera` (a camera with `targetDisplay == 1`, `cullingMask == 0`, still there after loading the Space Center), `ApplyWindowLive` (`ApplyWindow(1280, 720, 100, 100)` → rendering 1280×720), `SettingsRoundTrip` (Save, edit nothing, Load → same values; file exists with the seven keys), `BadSettingsFallBack` (with an options file the test writes `settings.cfg` with `monitor = 9`, `width = -5`, `clearColor = nonsense` before SideView loads, from a `Startup.Instantly` addon in a separate small assembly named `000_SideViewHostTestPre` (KSP loads assemblies in folder/name order, so it runs before `SideView.dll`), the expected log line appears and SideView is inactive for monitor 9; a second run with only width/colour bad falls back to defaults and is active).
- [ ] **Step 2: Build both; run the tests** (asking the user first). Expected: FAIL, SideView has no host yet.
- [ ] **Step 3: Implement `Settings`** with `ConfigNode.Load/Save` at `KSPUtil.ApplicationRootPath + "GameData/SideView/PluginData/settings.cfg"`, creating the folder and the defaults on first run, and clamping: a bad number → default with one `[SideView]` warning.
- [ ] **Step 4: Implement `SideViewHost`**: `[KSPAddon(KSPAddon.Startup.Instantly, true)]`, `DontDestroyOnLoad`; platform guard; inactive (one log line saying why) if `!Enabled`, `Monitor < 1` or `Monitor >= Display.displays.Length`; else `Activate()`, `ApplyWindow`, then the clearing camera (`clearFlags = SolidColor`, `depth` below any canvas camera, `targetDisplay = Monitor`).
- [ ] **Step 5: Run the tests** (asking first). Expected: all PASS, no `[EXC]`.
- [ ] **Step 6: Commit** SideView (`ui-host`) and MechJeb2_UI (Spike 228 with its RESULTS.md); push MechJeb2_UI only.

### Task 3: A canvas per mod, and the pointer fix

**Files:**
- Create: `src/CanvasRegistry.cs`, `src/Api.cs`; create `src/PointerFix.cs` only if Task 1 says the fix is needed
- Modify: `src/SideViewHost.cs` (owns the registry and the fix); Spike 228 test

**Interfaces:**
- Consumes: `SideViewHost.Instance`, `Active`, `DisplayIndex`.
- Produces: `public static class SideView.Api { public const int InterfaceVersion = 1; public static bool IsAvailable(); public static RectTransform GetCanvas(string id, int priority); public static void ReleaseCanvas(string id); }` (more members in Task 4). Canvases: ScreenSpaceOverlay, `targetDisplay = DisplayIndex`, `CanvasScaler` ConstantPixelSize with `scaleFactor = GameSettings.UI_SCALE`, a `GraphicRaycaster`, under one `DontDestroyOnLoad` root. `sortingOrder` = base + priority × 10 + request index (base and step from Task 1's observation of KSP's UI sorting; the builder's call).

- [ ] **Step 1: Write the tests**: `Isolation` (as in Task 1, with the fix in place), `CanvasPerId` (two ids → two different canvases, both `targetDisplay == 1`; the same id twice → the same `RectTransform`), `CanvasOrder` (priority 1 sorts above priority 0), `CanvasSurvivesScenes` (still there after MainMenu → SpaceCenter), `ReleaseDestroys`, `NullWhenInactive` (run with `enabled = false`: `GetCanvas` returns null), `ClickRoutes`, `SliderDrag`, `ScrollRectDrag`, `PanelDrag` (Task 1's checks, now on a SideView canvas), and `MainScreenUiUnchanged` (a FakeInput click on a stock main-menu button still fires, and a drag on a main-screen test slider still lands within ± 0.05).
- [ ] **Step 2: Run** (asking first). Expected: the canvas tests FAIL (no API yet).
- [ ] **Step 3: Implement `CanvasRegistry` and `Api`**; if Task 1 needed it, `PointerFix` as Task 1 recorded (installed once when SideView becomes active, chained to any existing `inputOverride`, re-installed if KSP's input module is recreated on a scene change).
- [ ] **Step 4: Run** (asking first). Expected: all PASS.
- [ ] **Step 5: Commit** both repos; push MechJeb2_UI.

### Task 4: Mouse helper and the input lock

**Files:**
- Create: `src/PointerLock.cs`
- Modify: `src/Api.cs`, `src/SideViewHost.cs`; Spike 228 test

**Interfaces:**
- Produces in `Api`: `bool IsPointerOnWindow()`, `Vector2 PointerPosition()` (display-1 pixels, bottom-up; `Vector2.zero` when off the window), `Vector2 ToWindowPosition(Vector2 eventPosition)`, `void SetLockSkipped(string id, bool skip)`. Lock id `"SideView"`, mask from Task 1.

- [ ] **Step 1: Write the tests** (flight on the pad, FakeInput): `PointerOnWindow` (true with the pointer on display 1, false on display 0), `PointerPosition` (a known display-1 point comes back within 1 px), `LockWhileOnWindow` (`InputLockManager.lockStack` has `"SideView"` while on display 1, not after moving back; a fake wheel scroll on display 1 leaves `FlightCamera.fetch.Distance` unchanged), `LockSkipped` (`SetLockSkipped("test", true)` → no lock on display 1, and the same fake scroll there **does** move `FlightCamera.fetch.Distance`, proving the lock is what stops it; `false` → lock again), `LockReleasedOnSceneChange` (pointer on display 1, then revert to the Space Center: no `"SideView"` lock there once the pointer is faked on display 0, and none left after `OnApplicationFocus(false)`).
- [ ] **Step 2: Run** (asking first). Expected: FAIL.
- [ ] **Step 3: Implement `PointerLock`**: each `Update` (early script order), set or remove the lock from `IsPointerOnWindow` and the skip set; remove it on `GameEvents.onGameSceneLoadRequested`, `OnApplicationFocus(false)` and `OnDestroy`.
- [ ] **Step 4: Run** (asking first). Expected: all PASS.
- [ ] **Step 5: Commit** both repos; push MechJeb2_UI.

### Task 5: The client source file and USING.md

**Files:**
- Create: `Client/SideViewClient.cs` (not compiled into `SideView.dll`), `USING.md`
- Modify: Spike 228: a second small assembly `SideViewHostTestB` (its own csproj in the spike folder, also compiling the client file) for the two-copies case

**Interfaces:**
- Consumes: `SideView.Api` (by name only, through reflection).
- Produces: `internal static class SideViewClient` with no namespace (each mod may wrap it in its own): `const int ClientVersion = 1; static bool IsAvailable { get; } static RectTransform GetCanvas(string id, int priority = 0); static void ReleaseCanvas(string id); static bool IsPointerOnWindow { get; } static Vector2 PointerPosition { get; } static Vector2 ToWindowPosition(Vector2 raw); static void SetLockSkipped(string id, bool skip);`. Finds `SideView.Api` once in `AssemblyLoader.loadedAssemblies` (assembly name `SideView`), checks `InterfaceVersion >= ClientVersion`, binds delegates with `Delegate.CreateDelegate`; retries the lookup while SideView is not yet available.

- [ ] **Step 1: Write the tests**, using only `SideViewClient` (no reference to `SideView.dll`): `ClientFindsHost`, `ClientCanvas` (a `GetCanvas` from the client is the same canvas as `Api.GetCanvas` for that id), `TwoClientsShareTheWindow` (assembly B gets its own canvas, both visible; one screenshot of the extra window with two labelled panels, using the display-1 capture Task 1 proved), `EarlyRequestIsNull` (a `Startup.Instantly` addon in `000_SideViewHostTestPre`, which loads before SideView, gets null, then a canvas once `IsAvailable` is true), `MissingHost` (a run with `SideView.dll.off`: every client call returns null/false/zero, no exception).
- [ ] **Step 2: Run** (asking first). Expected: FAIL.
- [ ] **Step 3: Implement `SideViewClient.cs`**, then write `USING.md`: what SideView is, copy the file, the calls, a 15-line example (get a canvas in `Start`, add a panel, release it in `OnDestroy`), the null cases, and that the main window turns borderless.
- [ ] **Step 4: Run** (asking first). Expected: all PASS; show the user the screenshot.
- [ ] **Step 5: Commit** both repos; push MechJeb2_UI.

### Task 6: Settings window and buttons

**Files:**
- Create: `src/SettingsDialog.cs`
- Modify: `src/SideViewHost.cs`; Spike 228 test

**Interfaces:**
- Consumes: `Settings`, `SideViewHost.ApplyWindow`.
- Produces: `internal static class SettingsDialog { static void Open(); }`; a main-menu button and an `ApplicationLauncher` button (Space Center and flight) that call it.

- [ ] **Step 1: Write the tests**: `DialogOpens` (from the main menu button: a `PopupDialog` named `SideViewSettings` exists), `ApplyChangesWindow` (set 1600×900 in its fields, Apply → `renderingWidth/Height` 1600×900), `SaveWrites` (Save → `settings.cfg` holds 1600 and 900), `MonitorNeedsRestart` (changing the monitor shows the restart note and doesn't call `Activate`), `LauncherButton` (in the Space Center, the launcher button exists and opens the dialog); a screenshot of the dialog on the main screen, cropped to it.
- [ ] **Step 2: Run** (asking first). Expected: FAIL.
- [ ] **Step 3: Implement `SettingsDialog`** with `MultiOptionDialog` + `DialogGUI` (toggle Enabled, monitor list from `Display.displays` with their `systemWidth×systemHeight`, four integer fields, Apply, Save, Close; a line saying the monitor takes effect at the next start and that KSP's main window becomes borderless). The main-menu button's placement is the builder's call.
- [ ] **Step 4: Run** (asking first). Expected: all PASS; show the user the dialog shot.
- [ ] **Step 5: Commit** both repos; push MechJeb2_UI. Report to the user, who decides about pushing `ui-host` and the README.

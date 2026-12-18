# SideView as a UI host for other mods: design

Date: 2026-12-07. Status: draft for the user's approval.

## Intent

SideView becomes a small KSP 1.12.5 mod (Unity 2019.4.18f1) whose only job is to open an extra window on another monitor, and let other mods show their UI in it easily. It opens the window and keeps its settings, gives each mod a canvas on it, and tells mods where the mouse is on it. It draws nothing of its own in that window.

The 2017 SideView (a map view on the second monitor) is no longer part of the core.

## Goals

- At game start, open a borderless extra window on the monitor chosen in the settings. Its size and position come from the settings.
- Settings in a config file, and a settings window in game.
- Each mod that asks gets its own canvas on the extra window.
- A mouse helper: whether the pointer is on the extra window, and its position in that window's pixels.
- While the pointer is on the extra window, KSP's mouse controls are locked, so a scroll or drag there doesn't move KSP's camera.
- Mods reach SideView without a hard dependency: they work the same whether SideView is installed or not.

## Non-goals

- macOS and Linux (for now). On the Mac `Display.Activate()` crashed KSP (MechJeb2_UI Spike 123, Mac run 1); the retries were not run, by the user's choice.
- A framed window (title bar, OS resize). Borderless only.
- More than one extra window. Unity opens one display per monitor, so a PC with two monitors has one. (More monitors could come later.)
- Layout between mods: SideView doesn't arrange or tile mods' UI. Mods may overlap each other, as on the main screen.
- Changing KSP's main window. It stays as KSP set it; SideView corrects uGUI's pointer instead (see the constraints). Only in the fallback (the main window can't be read) does it force borderless fullscreen and not give that back.
- Closing the extra window while KSP runs: Unity can't deactivate a display.
- The map view, and any other content drawn by SideView itself.

## Anti-goals (a failure even if it works)

- Any OS-specific call except user32 reads, all in `src/Win32.cs`:
  - **Unity 2019:** `GetCursorPos` only. KSP's main window is located from the pointer, with no window lookup.
  - **Unity 6:** also `EnumWindows`, `GetWindowThreadProcessId` and `GetWindowText` to find the extra window, `GetClientRect` and `ClientToScreen` for its client rect, and `WindowFromPoint`.

  Nothing writes to a window or sends input. `Display.SetParams` is a Unity call, even though it only works on Windows.
- A mod that breaks or refuses to load when SideView is missing.
- A stuck input lock: KSP's camera locked after the pointer left the window or after a scene change (the 2017 code had this bug).
- SideView depending on KodeKit, MechJeb or any other mod.

## Constraints and known facts

From MechJeb2_UI Spikes 122 and 123 (PC, Windows, 2026-11-17):

- `Display.displays[i].Activate()` opens a borderless popup window covering monitor i. It can't be undone. It also turns KSP's main window into a borderless window covering its own monitor.
- **With the real mouse, clicks on display 1 reach the right place only after a pointer correction** (Spike 227 J1723, J1732, `fix=offset` J1741): Unity's real `Input.mousePosition` is measured from the main window's client corner, `RelativeMouseAt` (so uGUI's routing to display 1) from the primary monitor's corner. SideView learns the main window's client corner from the pointer (2026-12-12; until then it read the client rect with a window lookup):
  - **One sample:** `GetCursorPos` (desktop, top-down) and `Input.mousePosition` (client, bottom-up) give left = cursor.x - raw.x and top = cursor.y + raw.y - (height - 1).
  - **When a sample counts:** only while both readings rested for a frame and `Screen`'s size didn't change.
  - **The first corner:** one such sample while KSP has the focus.
  - **A new corner:** only when two samples at least 4 px apart agree on it. Unity's reading may be stale while KSP is in the background.
  - **Before the first sample:** the state is transient. No correction is applied, and there is no fallback.

  Spike 229 J2172 (fake input), and Spike 247 J2175 (real mouse, the window moved and back), passed with this. It sets a `BaseInput` as the uGUI module's `inputOverride` that returns the corrected position: with dx = client left and dy = `Display.displays[0].systemHeight` - client bottom (top-down desktop coordinates), `raw + (dx, dy)` when raw is outside `[0, clientW) x [0, clientH)` and the sum is on the extra display (`Display.RelativeMouseAt` of it answers that display), else raw: a drag that leaves the window over the main monitor, or a pointer over the desktop beside it, stays raw. The override chains: whatever override the module has (another mod's, a test's `FakeInput`) becomes its inner source, and SideView re-installs itself every frame, so scene changes that recreate the module and mods that replace the override are covered. `Input.mousePosition` itself stays uncorrected: code that reads it directly should use the Api (`PointerPosition`); `PointerEventData.position` is already corrected. A pointer on display 1 whose raw position falls inside the main client rect is read as on the main window (a limit of the approach). A minimised main window keeps the last good offset. **Fallback:** it applies only when one offset can't map the pointer: KSP fullscreen at a resolution other than `Display.displays[0]`'s, where the pointer is scaled. It also applies when `GetCursorPos` fails. Either must last at least 10 frames and 2 s in a row. Unity 6 has no such check.

When it applies, SideView keeps the main window at `Screen.SetResolution(Display.displays[0].systemWidth, Display.displays[0].systemHeight, FullScreenMode.FullScreenWindow)` instead: checked every frame, applied at most once per second, at most 5 changes per scene, each change and the reason logged once, and it never writes `settings.cfg` or `GameSettings`. With the offset path in use SideView never calls `Screen.SetResolution`. The settings window must say so when the fallback is in use. The window's DPI awareness is the player's: both the client rect and `systemHeight` are read in the same coordinates, which is untested under display scaling.
- `Display.displays[i].SetParams(w, h, x, y)` (Windows only) sets the rendering size and the window's outer size to w x h, at x, y **relative to monitor i's origin**, whatever monitor the window ends up on. For a borderless window outer = client, so the rendering size matches the window. `SetRenderingResolution` does nothing for display 1.
- `Input.mousePosition` is not per display. `Display.RelativeMouseAt(Input.mousePosition)` returns (x, y, display) with the position in that display's pixels (bottom-up), once the extra display is active. Before activation it returns display 0.
- uGUI's `GraphicRaycaster` uses `RelativeMouseAt` to send a click only to canvases of the display under the pointer (overlay: `canvas.targetDisplay`; camera mode: the event camera's `targetDisplay`). Clicks on display 1 reach only display 1's buttons.
- `PointerEventData.position` is the position SideView's override returns, already corrected (the raw `Input.mousePosition` is not). `ToWindowPosition` takes it and does not correct it again.
- A click on the extra window makes it the foreground window. KSP keeps running (`runInBackground`).
- Unity's development console (IMGUI) drew on display 1 in one run (Spike 127).

### Settled by MechJeb2_UI Spike 227 (PC, 2026-12-07, faked input), and what is left

1. **Drags, sliders, scroll views and text fields on display 1: no central pointer fix.** `eventData.position` is the corrected position (SideView's override on the module), not the raw `Input.mousePosition`. uGUI's `Slider`, `Scrollbar` and `InputField` already convert it with `MultipleDisplayUtilities`, and both fix candidates (a `BaseInput` that reports display-relative positions, and a raycaster that rewrites `eventData.position`) broke them (the slider never moved); the first also broke KSP's pointer-over-UI test, the second doubled the drag events. Clicks, isolation between the displays, sliders, scroll views, difference-based drags and TMP typing work unchanged. **The user's decision (2026-12-07): no fix.** Only code that places something at the absolute pointer position (a map click, a tooltip, a popup at the pointer) is off, by a constant; it converts with `ToWindowPosition` (in the client file), which maps the corrected event position to the extra window's pixels through `Display.RelativeMouseAt` (it does not correct it again).
2. **The lock mask is `CAMERACONTROLS`.** It stops the wheel and the right-drag camera in the Space Center, flight and the VAB, and removing it gives them back at once. KSP already ignores the wheel over a raycast target on display 1, but not the flight camera's right-drag, so the lock is still needed. Whether the lock is released on pointer exit, on a scene change and when KSP loses focus is for the lock's own tests.
3. **The window stays on its own monitor.** Moved onto another monitor with `SetParams`, it lost mouse routing (`RelativeMouseAt` never reported display 1) and Windows rescaled it between dpi settings. So `x`, `y` are offsets inside the chosen monitor, and SideView clamps the window into it: `width` and `height` 0 or larger than the monitor mean the monitor's size, `x` and `y` below 0 become 0, and `x + width` or `y + height` past the monitor's size moves the window back inside.
4. **Keyboard focus: still to check by hand** (Spike 227's `manual` mode): after a click on the extra window, do keys reach KSP and a uGUI input field on display 1? Typing into a TMP field on display 1 works with faked input; real focus is not covered.

## Approaches considered

**Window kind.** A framed window via Win32 (Spike 122 run 3, works on Windows) or borderless via Unity only. *Chosen: borderless only*, no OS calls.

**When it opens.** On the first mod request, at game start, or on a key. *Chosen: at game start* (when enabled), so the window is always there.

**Sharing the window between mods.** A canvas per mod (like a second main screen), SideView splitting the window into areas, or one mod owning the window. *Chosen: a canvas per mod*, which keeps SideView small.

**Mouse lock.** Lock while the pointer is anywhere on the window, only over a mod's UI, or leave it to mods. *Chosen: the whole window.*

**Settings.** Config file only, config plus a settings window, or config plus moving and resizing the window with the mouse. *Chosen: config file plus a settings window.*

**How mods reach SideView.** A hard reference to `SideView.dll`, a source file that each mod copies and that finds SideView at runtime, or KSP `GameEvents`. *Chosen: the source file* (soft dependency, like KodeKit's sharing as source).

## The design

### Order of work *(Claude's call)*

Spikes first: the window, the clearing camera and a test canvas, with the four unverified items checked on them (done in Spike 227, except the keyboard focus). The client API is fixed after that. The settings file and window can be built at the same time, since they don't depend on the spike results.

### Window

- SideView runs only on Windows (`Application.platform == RuntimePlatform.WindowsPlayer`). Elsewhere it logs once and stays inactive, before any `Activate()` call (on the Mac `Activate()` crashed KSP).
- On the main menu's first load (a `KSPAddon` at `Startup.Instantly` or `MainMenu`, `once = true`, `DontDestroyOnLoad`), if `enabled` is true, `Display.displays.Length > monitor` and `monitor > 0`: `Display.displays[monitor].Activate()`, then `SetParams(width, height, x, y)`.
- Otherwise (disabled, one monitor, bad index) SideView logs why and stays inactive: every request gets null.
- A camera targets the extra display, clears it to a solid colour (setting), culling mask 0, and survives scene loads. Without it the empty window shows garbage. It only clears: the mods' canvases are overlay canvases and need no camera. Spike 123 had a camera on display 1 too and clicks routed correctly; the spike rechecks this with SideView's own camera. *(Claude's call.)*
- The window is clamped into its monitor (see "Settled by Spike 227", item 3) at start and on every later change.
- Size and position can change while the game runs (`SetParams` again). The monitor change takes effect at the next start.

### Settings

- `GameData/SideView/PluginData/settings.cfg`: `enabled`, `monitor` (Unity display index, default 1), `width`, `height`, `x`, `y` (relative to that monitor; defaults to the full monitor), `clearColor`, `screenScale`. SideView writes the defaults on the first run.
- A settings window built with KSP's `PopupDialog` / `DialogGUI`: enabled, monitor (lists the monitors Unity sees, with their sizes), size, position, screen scale, Apply, Save. It notes that a monitor change needs a restart and, when the pointer-offset path can't read the main window, that SideView then keeps KSP's main window borderless fullscreen on the primary monitor. *(Builder's call, proposed by Claude.)*
- Opened from a button on the main menu and an `ApplicationLauncher` button in the Space Center and flight. *(Claude's proposal; the exact scenes are the builder's call.)*

### Canvas per mod

- A mod asks for a canvas with an id (its name). SideView creates a `Canvas` (ScreenSpaceOverlay, `targetDisplay` = the extra display), a `CanvasScaler`, a `GraphicRaycaster`, under a `DontDestroyOnLoad` root. It returns the canvas's `RectTransform`. The same id returns the same canvas.
- Sorting order: SideView sets each canvas's order (in request order, or a priority the mod passes). The base value sits in KSP's UI range so mods' tooltips and popups behave as on the main screen. *(Range to settle by the builder.)*
- Scale: the scaler follows KSP's UI scale (`GameSettings.UI_SCALE`) times SideView's screen scale (`screenScale`, 0.5 to 4, default 1: the extra monitor's own size and density), unless the mod sets it. A saved change applies to the live canvases without a restart. *(Proposed by Claude; the screen scale decided with the user.)*
- A mod can release its canvas, which destroys it.
- Canvases are overlay canvases: Spike 227 showed events reach them on display 1 without any change to uGUI.

### Mouse helper and lock

- `IsPointerOnWindow`: true when `Display.RelativeMouseAt(Input.mousePosition).z` is the extra display.
- `PointerPosition`: the position in the extra window's pixels, bottom-up like `Input.mousePosition`.
- A converter from an event position (`PointerEventData.position`, already corrected) to the extra window's pixels, for code that places something at the absolute pointer position. uGUI's own widgets and drags that move by differences need none.
- Each frame (early `Update`), SideView sets an `InputLockManager` lock (id `SideView`) while the pointer is on the window, and removes it when it leaves, on scene change and when SideView is destroyed. The `ControlTypes` mask is `CAMERACONTROLS` (Spike 227).
- A mod that wants KSP's controls while the pointer is on the window (a map view) can ask SideView to skip the lock while its own flag is set.

### Unity 6 (KSP Retooled), added 2026-12-12

- **Same window:** `Display.Activate` + `SetParams`, as on Unity 2019.
- **The problem:** on Unity 6, `Display.RelativeMouseAt` answers (0, 0, 0) for a pointer on an activated extra display, so uGUI reaches none of its canvases (MechJeb2_UI Spike 247, J2134). The offset override then does nothing.
- **The fix:** when uGUI has `MultipleDisplayUtilities.RelativeMouseAtScaled` (Unity 2020 and later), `src/Unity6Pointer.cs` patches it and `Display.RelativeMouseAt` with Harmony prefixes. They turn a raw `Input.mousePosition` whose desktop point is on the extra window's client, with that window on top there, into (x, y, display).
- **What the host skips there:** no offset override and no main-window fallback.
- **Harmony** is a dependency on Unity 6 only, and is checked before `Activate()`.
- **Unity 2019 is unchanged:** Spike 229's automatic set, J2139, passed 64 with 0 failures.
- **Real mouse, both versions:** J2143 (Retooled) passed 16/16 and J2144 (KSP 1.12.5) 15/15, with one check skipped where another app covered KSP's window.
- A `GameWindow` backend (closable, any monitor) is a possible later option on Unity 6; see `docs/Second window on KSP Retooled (Unity 6.7).md` on master.

### The client source file

- SideView publishes `SideViewClient.cs`. A mod copies it into its source, under its own namespace.
- It finds SideView at runtime by reflection on the loaded assemblies (`AssemblyLoader.loadedAssemblies`, assembly `SideView`), or through a known `GameObject` name, and caches what it finds. With SideView missing, inactive or of an unknown interface version, every call returns null or false and nothing throws.
- Its calls use Unity and .NET types only (`RectTransform`, `Vector2`, `bool`, `string`, `int`, and `PointerEventData`, which is Unity's), never a SideView type, so copies compiled against nothing but KSP's and Unity's DLLs still work.
- Overrides: a mod's own `inputOverride` on the uGUI module, once SideView has wrapped it, stays SideView's inner source until that mod sets the module's override again. A mod that clears it only `if (module.inputOverride == mine)` won't see its own there, and should not rely on that test. Overrides that wrap each other are safe: SideView's override answers a reentrant call from the default input.
- Proposed members *(Claude's call; final signatures after the spike)*: `bool IsAvailable`, `int InterfaceVersion`, `RectTransform GetCanvas(string id, int priority = 0)`, `void ReleaseCanvas(string id)`, `bool IsPointerOnWindow`, `Vector2 PointerPosition`, `Vector2 ToWindowPosition(Vector2 eventPosition)`, `void SetLockSkipped(string id, bool skip)` (the lock is skipped while any id has asked).
- It carries an interface version number. SideView keeps old versions working; a client of a newer version than SideView's gets null.
- `SideView\USING.md` explains how to use it, with a minimal example.

### Map view

Not in the core. The 2017 map view stays on its branch (`claude/ksp-mod-sideview-code-485956`) and may become a separate small mod using the client file, as the first example. *(Claude's proposal.)*

## Testing

- Each unverified item got an in-game test first (Spike 227 in MechJeb2_UI, through the dispatcher, `-Machine pc`: it needs the PC's second monitor). Spike 194's `FakeInput` reaches display 1, so tests need no real mouse input; only the keyboard focus needs the user and `-Foreground`.
- Then: settings round trip, null results with SideView disabled or missing (a test mod using the client file), canvas per mod with two test mods, the lock released on exit and on scene change.

## Packaging *(Claude's call)*

Code in the SideView repo: assembly and namespace `SideView`, `GameData/SideView/Plugins/SideView.dll`, built like now (`Directory.Build.props`). Spikes in MechJeb2_UI. No CKAN or AVC metadata until a release.

## Left to the builder

- The sorting order range and scaler settings.
- The reflection mechanism of the client file.
- The settings window's layout.
- Logging and error messages.

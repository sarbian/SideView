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
- Restoring KSP's main window: `Activate()` turns a framed main window borderless over its monitor; SideView accepts that.
- Closing the extra window while KSP runs: Unity can't deactivate a display.
- The map view, and any other content drawn by SideView itself.

## Anti-goals (a failure even if it works)

- Any OS-specific call (P/Invoke, Win32). Borderless-only plus accepting the main window change means none is needed: `Display.SetParams` is a Unity call, even though it only works on Windows.
- A mod that breaks or refuses to load when SideView is missing.
- A stuck input lock: KSP's camera locked after the pointer left the window or after a scene change (the 2017 code had this bug).
- SideView depending on KodeKit, MechJeb or any other mod.

## Constraints and known facts

From MechJeb2_UI Spikes 122 and 123 (PC, Windows, 2026-11-17):

- `Display.displays[i].Activate()` opens a borderless popup window covering monitor i. It can't be undone. It also turns KSP's main window into a borderless window covering its own monitor.
- `Display.displays[i].SetParams(w, h, x, y)` (Windows only) sets the rendering size and the window's outer size to w x h, at x, y **relative to monitor i's origin**, whatever monitor the window ends up on. For a borderless window outer = client, so the rendering size matches the window. `SetRenderingResolution` does nothing for display 1.
- `Input.mousePosition` is not per display. `Display.RelativeMouseAt(Input.mousePosition)` returns (x, y, display) with the position in that display's pixels (bottom-up), once the extra display is active. Before activation it returns display 0.
- uGUI's `GraphicRaycaster` uses `RelativeMouseAt` to send a click only to canvases of the display under the pointer (overlay: `canvas.targetDisplay`; camera mode: the event camera's `targetDisplay`). Clicks on display 1 reach only display 1's buttons.
- `PointerEventData.position` stays the raw `Input.mousePosition`. Code that turns it into a local position must convert it first.
- A click on the extra window makes it the foreground window. KSP keeps running (`runInBackground`).
- Unity's development console (IMGUI) drew on display 1 in one run (Spike 127).

### Unverified: to check in a spike before the client API is fixed

1. **Drags, sliders, scroll views and text fields on display 1.** Only clicks were tested. If uGUI 2019.4's `Slider`, `ScrollRect` or KodeKit's window drag use the raw `eventData.position`, they will misbehave on display 1. **The user's decision (2026-12-07): if they do, SideView corrects the pointer positions centrally**, so that mods' UI works unchanged on the extra window (for example its own input module or a raycaster that rewrites positions for display 1's canvases). It must not break KSP's own UI on the main screen. `ToWindowPosition` stays in the client file for mods' own non-uGUI code.
2. **The whole-window lock.** Which `ControlTypes` stop KSP's camera, zoom and part hover reacting to the pointer on display 1, in flight, map view, the editors, the Space Center and the tracking station. Also whether the lock is released on pointer exit, on a scene change, and when KSP loses focus.
3. **Keyboard focus.** After a click on the extra window it is the foreground window: does KSP still get key presses, and do uGUI input fields on display 1 get them?
4. **A window moved off its own monitor** (SetParams with an offset onto another monitor): does `RelativeMouseAt` still report display 1, and does the borderless main window cover it or hide it when clicked?

## Approaches considered

**Window kind.** A framed window via Win32 (Spike 122 run 3, works on Windows) or borderless via Unity only. *Chosen: borderless only*, no OS calls.

**When it opens.** On the first mod request, at game start, or on a key. *Chosen: at game start* (when enabled), so the window is always there and the main window change happens once, at load.

**Sharing the window between mods.** A canvas per mod (like a second main screen), SideView splitting the window into areas, or one mod owning the window. *Chosen: a canvas per mod*, which keeps SideView small.

**Mouse lock.** Lock while the pointer is anywhere on the window, only over a mod's UI, or leave it to mods. *Chosen: the whole window.*

**Settings.** Config file only, config plus a settings window, or config plus moving and resizing the window with the mouse. *Chosen: config file plus a settings window.*

**How mods reach SideView.** A hard reference to `SideView.dll`, a source file that each mod copies and that finds SideView at runtime, or KSP `GameEvents`. *Chosen: the source file* (soft dependency, like KodeKit's sharing as source).

## The design

### Order of work *(Claude's call)*

Spikes first: the window, the clearing camera and a test canvas, with the four unverified items checked on them. The client API is fixed only after that. The settings file and window can be built at the same time, since they don't depend on the spike results.

### Window

- SideView runs only on Windows (`Application.platform == RuntimePlatform.WindowsPlayer`). Elsewhere it logs once and stays inactive, before any `Activate()` call (on the Mac `Activate()` crashed KSP).
- On the main menu's first load (a `KSPAddon` at `Startup.Instantly` or `MainMenu`, `once = true`, `DontDestroyOnLoad`), if `enabled` is true, `Display.displays.Length > monitor` and `monitor > 0`: `Display.displays[monitor].Activate()`, then `SetParams(width, height, x, y)`.
- Otherwise (disabled, one monitor, bad index) SideView logs why and stays inactive: every request gets null.
- A camera targets the extra display, clears it to a solid colour (setting), culling mask 0, and survives scene loads. Without it the empty window shows garbage. It only clears: the mods' canvases are overlay canvases and need no camera. Spike 123 had a camera on display 1 too and clicks routed correctly; the spike rechecks this with SideView's own camera. *(Claude's call.)*
- Size and position can change while the game runs (`SetParams` again). The monitor change takes effect at the next start.

### Settings

- `GameData/SideView/PluginData/settings.cfg`: `enabled`, `monitor` (Unity display index, default 1), `width`, `height`, `x`, `y` (relative to that monitor; defaults to the full monitor), `clearColor`. SideView writes the defaults on the first run.
- A settings window built with KSP's `PopupDialog` / `DialogGUI`: enabled, monitor (lists the monitors Unity sees, with their sizes), size, position, Apply, Save. It notes that a monitor change needs a restart and that KSP's main window becomes borderless when SideView is enabled. *(Builder's call, proposed by Claude.)*
- Opened from a button on the main menu and an `ApplicationLauncher` button in the Space Center and flight. *(Claude's proposal; the exact scenes are the builder's call.)*

### Canvas per mod

- A mod asks for a canvas with an id (its name). SideView creates a `Canvas` (ScreenSpaceOverlay, `targetDisplay` = the extra display), a `CanvasScaler`, a `GraphicRaycaster`, under a `DontDestroyOnLoad` root. It returns the canvas's `RectTransform`. The same id returns the same canvas.
- Sorting order: SideView sets each canvas's order (in request order, or a priority the mod passes). The base value sits in KSP's UI range so mods' tooltips and popups behave as on the main screen. *(Range to settle by the builder.)*
- Scale: the scaler follows KSP's UI scale (`GameSettings.UI_SCALE`) unless the mod sets it. *(Proposed by Claude.)*
- A mod can release its canvas, which destroys it.
- Whether a canvas is overlay or camera mode, and how events reach it, may change with the result of unverified item 1.

### Mouse helper and lock

- `IsPointerOnWindow`: true when `Display.RelativeMouseAt(Input.mousePosition).z` is the extra display.
- `PointerPosition`: the position in the extra window's pixels, bottom-up like `Input.mousePosition`.
- A converter from a `PointerEventData` (or a raw position) to the extra window's pixels, for mods' drag code. Its shape depends on unverified item 1.
- Each frame (early `Update`), SideView sets an `InputLockManager` lock (id `SideView`) while the pointer is on the window, and removes it when it leaves, on scene change and when SideView is destroyed. The `ControlTypes` mask comes from unverified item 2.
- A mod that wants KSP's controls while the pointer is on the window (a map view) can ask SideView to skip the lock while its own flag is set.

### The client source file

- SideView publishes `SideViewClient.cs`. A mod copies it into its source, under its own namespace.
- It finds SideView at runtime by reflection on the loaded assemblies (`AssemblyLoader.loadedAssemblies`, assembly `SideView`), or through a known `GameObject` name, and caches what it finds. With SideView missing, inactive or of an unknown interface version, every call returns null or false and nothing throws.
- Its calls use Unity and .NET types only (`RectTransform`, `Vector2`, `bool`, `string`, `int`, and `PointerEventData`, which is Unity's), never a SideView type, so copies compiled against nothing but KSP's and Unity's DLLs still work.
- Proposed members *(Claude's call; final signatures after the spike)*: `bool IsAvailable`, `int InterfaceVersion`, `RectTransform GetCanvas(string id, int priority = 0)`, `void ReleaseCanvas(string id)`, `bool IsPointerOnWindow`, `Vector2 PointerPosition`, `Vector2 ToWindowPosition(Vector2 rawScreenPosition)`, `void SetLockSkipped(string id, bool skip)` (the lock is skipped while any id has asked).
- It carries an interface version number. SideView keeps old versions working; a client of a newer version than SideView's gets null.
- `SideView\USING.md` explains how to use it, with a minimal example.

### Map view

Not in the core. The 2017 map view stays on its branch (`claude/ksp-mod-sideview-code-485956`) and may become a separate small mod using the client file, as the first example. *(Claude's proposal.)*

## Testing

- Each unverified item gets an in-game test first (a spike in MechJeb2_UI, through the dispatcher, `-Machine pc`: it needs the PC's second monitor). Real mouse input needs the user's OK and `-Foreground`; check first whether Spike 194's `FakeInput` can reach display 1 at all.
- Then: settings round trip, null results with SideView disabled or missing (a test mod using the client file), canvas per mod with two test mods, the lock released on exit and on scene change.

## Packaging *(Claude's call)*

Code in the SideView repo: assembly and namespace `SideView`, `GameData/SideView/Plugins/SideView.dll`, built like now (`Directory.Build.props`). Spikes in MechJeb2_UI. No CKAN or AVC metadata until a release.

## Left to the builder

- The exact `ControlTypes` mask, sorting order range and scaler settings (from the spike).
- The reflection mechanism of the client file.
- The settings window's layout.
- Logging and error messages.

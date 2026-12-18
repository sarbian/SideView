# Using SideView from your mod

SideView opens a borderless window on a second monitor and gives each mod a uGUI canvas on it. Your mod builds its uGUI under that canvas as it would under any other, and the player sees it on the extra screen. Windows only; without a second monitor (or with SideView missing, disabled or too old) the calls below answer null, false or zero and your mod carries on without it.

## Copy one file

Copy [`Client/SideViewClient.cs`](Client/SideViewClient.cs) into your mod's sources. It has no namespace (wrap it in yours if you like), needs no reference to `SideView.dll`, and finds SideView through reflection, so your mod loads and runs whether SideView is installed or not. Do not ship `SideView.dll` yourself: the player installs SideView on its own, and every mod's copy of the file talks to the same one. It never throws, whatever SideView's state.

## The calls

| Call | Meaning |
|---|---|
| `SideViewClient.IsAvailable` | True while SideView has its extra window open. |
| `GetCanvas(string id, int priority = 0)` | Your canvas's root `RectTransform`, made on the first call for this `id` (use your mod's name), the same one after. Overlay, on the extra display, scaled by KSP's UI scale times SideView's screen scale. Higher `priority` draws above and gets clicks first. |
| `ReleaseCanvas(string id)` | Destroys the canvas and everything under it. |
| `IsPointerOnWindow` | True while the real mouse pointer is over SideView's window. |
| `PointerPosition` | The real pointer in the window's pixels, from its bottom-left corner; zero when it is not on the window. |
| `ToWindowPosition(Vector2 eventPosition)` | Turns a uGUI event position (`PointerEventData.position`) into the window's pixels, from the bottom-left corner. Zero when it is not on SideView's window. |
| `SetLockSkipped(string id, bool skip)` | Stops SideView locking KSP's camera controls while the pointer is on the window (see Pointer). Always pair `true` with a later `false`. |

## Example

Get the canvas when it exists, add a panel, release it when your behaviour goes away:

```csharp
using UnityEngine;
using UnityEngine.UI;

[KSPAddon(KSPAddon.Startup.MainMenu, false)]
public class MyPanel : MonoBehaviour
{
    const string Id = "MyMod";
    RectTransform canvas;

    void Update()
    {
        if (canvas != null) return;
        canvas = SideViewClient.GetCanvas(Id); // null until SideView's window is up
        if (canvas == null) return;
        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        panel.SetParent(canvas, false);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0, 1);
        panel.anchoredPosition = new Vector2(40, -40);
        panel.sizeDelta = new Vector2(300, 120);
    }

    void OnDestroy() => SideViewClient.ReleaseCanvas(Id);
}
```

## When you get null

`GetCanvas` answers null when SideView is not installed, is older than the client file, is disabled in its `settings.cfg`, has no second monitor or is on another platform, or when the id is null or empty. SideView starts with the game, so a request made very early (in a `Startup.Instantly` addon, before SideView's own addon has run) is null too: ask again later, for instance from `Update` as above, or when `IsAvailable` turns true. Treat null as "no extra window" and build nothing. A canvas stays until you release it, across scene changes, so keep the `RectTransform` and your panels under it between scenes (as long as your own objects survive them).

The client looks for SideView at most once a second while it is not found, and stops looking for good once KSP has finished loading and SideView is not there, so polling `IsAvailable` or `GetCanvas` every frame costs a field read.

## The pointer

SideView leaves KSP's main window as KSP set it (windowed, borderless or fullscreen). The real `Input.mousePosition` is measured from the main window's client corner, while Unity's routing of input to the other displays assumes the primary monitor's corner, so a pointer over SideView's window would hit the wrong place. SideView installs a chained uGUI `inputOverride` that corrects the position.

- Clicks, drags, sliders, scroll rects and input fields on your SideView canvas just work, with the stock uGUI components.
- `PointerEventData.position` is already corrected. Pass it to `ToWindowPosition` to get the window-relative pixel position wherever you place something at the pointer: tooltips, popups, a click on a map.
- `Input.mousePosition` itself is not corrected, so do not read it for the extra window. Use `PointerPosition` and `IsPointerOnWindow`.
- While the pointer is on the window SideView locks KSP's camera controls (`ControlTypes.CAMERACONTROLS`), so the wheel and the right-drag over your panels don't move the flight camera behind them. If your window needs the wheel or the drag for itself (a 3D view, say), call `SetLockSkipped(id, true)` while it does and `SetLockSkipped(id, false)` when done, always in pairs; the lock stays off while any id asks.
- If your mod sets its own `inputOverride` on the uGUI input module, SideView wraps it: both keep working. One caveat: a mod that clears its override only `if (module.inputOverride == mine)` never sees its own override there, because SideView's sits on the module: yours stays as SideView's inner source until your mod sets the module's override again.
- Your canvas's `CanvasScaler.scaleFactor` is KSP's UI scale times SideView's screen scale, a setting of the player's for the extra monitor (0.5 to 4, default 1, in SideView's settings window), and SideView keeps it there when either changes. If your mod sets its own `scaleFactor`, SideView notices that the value is no longer the one it set and leaves that canvas alone.

Leave the window on its own monitor: do not move it over KSP's main window.

### On Unity 6 (KSP Retooled)

The same `SideView.dll` and the same client calls work on KSP Retooled (Unity 6.7, Windows), but the pointer gets there another way:
- **Two Harmony patches instead of the override:** Unity 6 no longer routes the pointer to an extra display by itself, so SideView patches `Display.RelativeMouseAt` and uGUI's `MultipleDisplayUtilities.RelativeMouseAtScaled`. It sets no `inputOverride` there.
- **Harmony is needed on Unity 6 only.** Without it, SideView stays inactive and says so in the log.
- **`PointerEventData.position` stays raw there.** `ToWindowPosition`, `PointerPosition` and `IsPointerOnWindow` give the same answers on both Unity versions, so code that goes through them needs no change. Never read `Input.mousePosition` or `eventData.position` directly as a window position.

The real-mouse checks (MechJeb2_UI Spike 247, J2143 on Retooled and J2144 on KSP 1.12.5) passed on both:
- the pointer helpers;
- a button click;
- a slider click and drag;
- the camera lock, with no camera move from a right drag, middle drag or wheel on the window.

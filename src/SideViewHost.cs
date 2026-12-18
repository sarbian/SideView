using System;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace SideView
{
    /// <summary>
    ///     Opens SideView's borderless extra window at game start: <c>Display.displays[monitor].Activate()</c>, sized and placed
    ///     from the settings, and a camera that clears it. Windows only (on the Mac <c>Activate()</c> crashed KSP), checked
    ///     before any <c>Activate()</c>. When it can't or shouldn't open the window it stays inactive and says why once, in
    ///     <see cref="InactiveReason" /> and the log.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class SideViewHost : MonoBehaviour
    {
        Camera clearCamera;

        public static SideViewHost Instance { get; private set; }

        /// <summary>True once the extra display is activated.</summary>
        public bool Active { get; private set; }

        /// <summary>The Unity display index of the extra window, -1 while inactive.</summary>
        public int DisplayIndex { get; private set; } = -1;

        /// <summary>Why the window is not open, null while it is.</summary>
        public string InactiveReason { get; private set; }

        /// <summary><c>Stopwatch.GetTimestamp()</c> taken just before settings.cfg was read (0 if it was not).</summary>
        public long SettingsReadTimestamp { get; private set; }

        internal Settings Settings { get; private set; } = new Settings();

        /// <summary>Enabled and the monitor as the file said at the start: what this run uses, whatever the settings window saves.</summary>
        internal bool StartEnabled { get; private set; } = true;

        internal int StartMonitor { get; private set; } = 1;

        /// <summary>The mods' canvases, null while inactive.</summary>
        internal CanvasRegistry Canvases { get; private set; }

        void Awake()
        {
            if (Instance != null)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            // before any Activate(): on the Mac it crashed KSP
            if (Application.platform != RuntimePlatform.WindowsPlayer)
            {
                Deactivate($"the platform is {Application.platform}, SideView only runs on Windows");
                return;
            }

            SettingsReadTimestamp = Stopwatch.GetTimestamp();
            Settings = Settings.Load();
            StartEnabled = Settings.Enabled;
            StartMonitor = Settings.Monitor;
            Debug.Log($"[SideView] settings read at frame {Time.frameCount}");
            if (!Settings.Enabled)
            {
                Deactivate("disabled in settings.cfg (enabled = false)");
                return;
            }

            int monitor = Settings.Monitor;
            if (monitor < 1 || monitor >= Display.displays.Length)
            {
                Deactivate($"monitor {monitor} is not an extra display (Unity sees {Display.displays.Length} display(s), the extra ones are 1 to {Display.displays.Length - 1})");
                return;
            }

            // Unity 6 (KSP Retooled) routes no pointer to an extra display by itself: SideView patches it with Harmony, so it
            // needs Harmony there, and checks before any Activate() (a window nobody can click is worse than none)
            Unity6 = Unity6Pointer.Needed;
            if (Unity6 && !Unity6Pointer.HarmonyLoaded)
            {
                Deactivate("this Unity (6 or later) needs Harmony to route the pointer to the extra window, and Harmony is not installed");
                return;
            }

            // never throws at startup: whatever Unity does with the display, the game goes on without the window
            try
            {
                Display display = Display.displays[monitor];
                pointer.ExtraDisplay = monitor;
                pointer.CheckScaling = !Unity6;
                display.Activate();
                DisplayIndex = monitor;
                Active = true;
                ApplyWindow(Settings.Width, Settings.Height, Settings.X, Settings.Y);
                AddClearCamera(monitor);
                Canvases = new CanvasRegistry(monitor, () => Settings.ScreenScale);
                // after Activate(): the patches find the extra window. If they fail the window stays open (it can't be closed)
                // and says why in the log and Unity6PointerStatus.
                if (Unity6 && !Unity6Pointer.Install(monitor, pointer))
                    Debug.LogWarning("[SideView] the extra window is open but the pointer can't reach it: " + Unity6Pointer.Status);
                gameObject.AddComponent<PointerLock>();
                Debug.Log($"[SideView] window open on display {monitor} ({display.systemWidth}x{display.systemHeight}){(Unity6 ? ", Unity 6 pointer patches" : "")}");
            }
            catch (Exception e)
            {
                Active = false;
                DisplayIndex = -1;
                Canvases = null;
                Deactivate($"the window could not be opened: {e.Message}");
            }
        }

        // With the real mouse, Input.mousePosition counts from the main window's client corner and RelativeMouseAt (uGUI's
        // routing to the extra window) from the primary monitor's corner (Spike 227). The normal path corrects uGUI's pointer
        // (MainWindowPointer, an input override chained to any other) and leaves the main window alone. Only when KSP is
        // fullscreen at a scaled resolution (or the cursor can't be read) does it fall back to forcing the main window
        // borderless fullscreen at the monitor's size: KSP
        // applies its own saved resolution after startup, so that compares every frame and changes the window at most once a
        // second, and gives up after MaxMainWindowTries changes in a scene (DPI scaling, KSP applying its own resolution again)
        // so it can't flicker for ever: it tries again after the next scene change. Display 0 is the main window's display.
        // It never touches settings.cfg or GameSettings, and never calls Screen.SetResolution while the offset path is in use.
        void Update()
        {
            if (!Active) return;
            if (Unity6)
            {
                // the patches read Input.mousePosition in the main window's frame directly: no input override and no
                // main-window fallback (it would not help them). They take the main window's place from the same pointer sampling.
                pointer.Refresh();
                Canvases?.RefreshScale();
                return;
            }

            pointer.Refresh();
            OffsetBaseInput.EnsureInstalled(pointer);
            Canvases?.RefreshScale(); // after the pointer work: a canvas that misbehaves must not keep the pointer from being corrected
            if (!pointer.NeedsFallback) return; // the offset path, or a transient failure of it (minimised): the main window is left alone
            int scene = SceneManager.GetActiveScene().handle;
            if (scene != mainWindowScene)
            {
                mainWindowScene = scene;
                mainWindowTries = 0;
                mainWindowGaveUp = false;
            }

            if (mainWindowGaveUp || Time.realtimeSinceStartup < nextWindowCheck) return;
            Display main = Display.displays[0];
            int w = main.systemWidth, h = main.systemHeight;
            if (w <= 0 || h <= 0) return;
            if (Screen.fullScreenMode == FullScreenMode.FullScreenWindow && Screen.width == w && Screen.height == h) return;
            string before = $"{Screen.width}x{Screen.height} {Screen.fullScreenMode}";
            if (mainWindowTries >= MaxMainWindowTries)
            {
                mainWindowGaveUp = true;
                Debug.LogWarning($"[SideView] main window: fullscreen not taking effect ({before}, wanted {w}x{h} {FullScreenMode.FullScreenWindow}) after {mainWindowTries} tries, not retrying until the scene changes");
                return;
            }

            mainWindowTries++;
            MainWindowChanges++;
            LastMainWindowChange = $"{before} -> {w}x{h} {FullScreenMode.FullScreenWindow}";
            if (before != lastLoggedChange)
            {
                Debug.Log("[SideView] main window " + LastMainWindowChange);
                lastLoggedChange = before;
            }

            Screen.SetResolution(w, h, FullScreenMode.FullScreenWindow);
            nextWindowCheck = Time.realtimeSinceStartup + 1f;
        }

        // a module recreated by a scene change gets the override before its first Process
        void LateUpdate()
        {
            if (Active && !Unity6) OffsetBaseInput.EnsureInstalled(pointer);
        }

        readonly MainWindowPointer pointer = new MainWindowPointer();

        /// <summary>
        ///     True on Unity 6 or later (KSP Retooled), where SideView routes the pointer with Harmony patches
        ///     (<see cref="Unity6Pointer" />) instead of the offset override of Unity 2019. Set before the window opens.
        /// </summary>
        public bool Unity6 { get; private set; }

        /// <summary>True while the Unity 6 pointer patches are in place.</summary>
        public bool Unity6PointerActive => Active && Unity6 && Unity6Pointer.Installed;

        /// <summary>What the Unity 6 pointer patches did (null on Unity 2019 or before the window opens).</summary>
        public string Unity6PointerStatus => Unity6 ? Unity6Pointer.Status : null;

        /// <summary>How many raw positions the Unity 6 patches turned into positions on the extra window (0 on Unity 2019).</summary>
        public int Unity6PointerConversions => Unity6Pointer.Conversions;

        /// <summary>
        ///     True while uGUI's pointer is corrected from the main window's client rect (the normal path). False while inactive,
        ///     and in the fallback, where SideView changes the main window instead.
        /// </summary>
        public bool OffsetPathActive => Active && !Unity6 && pointer.Ok;

        /// <summary>
        ///     True when the pointer could not be mapped for a persistent time (KSP fullscreen at a scaled resolution, or the cursor
        ///     can't be read: 10 frames and 2 s) and SideView keeps it borderless fullscreen instead. Waiting for the first resting
        ///     pointer is not one.
        /// </summary>
        public bool MainWindowFallbackActive => Active && !Unity6 && pointer.NeedsFallback;

        /// <summary>Why the offset path is not in use (null while it is, or while inactive, or on Unity 6, which doesn't use it).</summary>
        public string OffsetFailReason => Active && !Unity6 ? pointer.FailReason : null;

        /// <summary>The offset added to a raw pointer position outside the main window's client rect (zero if not read).</summary>
        public Vector2 PointerOffset
        {
            get
            {
                if (!Active || Unity6) return Vector2.zero;
                pointer.Refresh();
                return pointer.Offset;
            }
        }

        /// <summary>
        ///     The corrected position for a raw <c>Input.mousePosition</c> (the raw one while inactive, in the fallback, and on
        ///     Unity 6, where the patched <c>Display.RelativeMouseAt</c> takes the raw position).
        /// </summary>
        public Vector2 CorrectPointer(Vector2 raw) => Active && !Unity6 ? pointer.Correct(raw) : raw;

        /// <summary>True when <paramref name="input" /> is SideView's input override of the uGUI module.</summary>
        public bool IsPointerOverride(BaseInput input) => input is OffsetBaseInput;

        /// <summary>The input source SideView's override wraps (another mod's override), null for uGUI's default.</summary>
        public BaseInput PointerInputInner(BaseInput input) => (input as OffsetBaseInput)?.Inner;

        const int MaxMainWindowTries = 5;
        float nextWindowCheck;
        string lastLoggedChange;
        int mainWindowScene = -1, mainWindowTries;
        bool mainWindowGaveUp;

        /// <summary>How many times SideView changed the main window's resolution or mode (0 if KSP already had it right).</summary>
        public int MainWindowChanges { get; private set; }

        /// <summary>The last change, "before -> after", or null.</summary>
        public string LastMainWindowChange { get; private set; }

        void Deactivate(string reason)
        {
            InactiveReason = reason;
            Debug.Log("[SideView] inactive: " + reason);
        }

        /// <summary>
        ///     Sets the window's size and position (pixels, from its monitor's origin). The window is clamped into its monitor,
        ///     and the settings keep the clamped values. Does nothing while inactive or when the display reports no size: true
        ///     when the window was set.
        /// </summary>
        public bool ApplyWindow(int width, int height, int x, int y)
        {
            if (!Active) return false;
            Display display = Display.displays[DisplayIndex];
            if (display.systemWidth <= 0 || display.systemHeight <= 0)
            {
                Debug.LogWarning($"[SideView] display {DisplayIndex} reports a size of {display.systemWidth}x{display.systemHeight}: the window is left as it is");
                return false;
            }

            Settings.Clamp(ref width, ref height, ref x, ref y, display.systemWidth, display.systemHeight);
            display.SetParams(width, height, x, y);
            Settings.Width = width;
            Settings.Height = height;
            Settings.X = x;
            Settings.Y = y;
            return true;
        }

        // Without a camera the empty window shows garbage. It only clears: mods' canvases are overlay canvases.
        void AddClearCamera(int monitor)
        {
            var go = new GameObject("SideView.ClearCamera");
            DontDestroyOnLoad(go);
            clearCamera = go.AddComponent<Camera>();
            clearCamera.targetDisplay = monitor;
            clearCamera.clearFlags = CameraClearFlags.SolidColor;
            clearCamera.backgroundColor = Settings.ClearColor;
            clearCamera.cullingMask = 0;
            clearCamera.depth = -100f;
        }
    }
}

using System;
using System.Diagnostics;
using UnityEngine;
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

            // never throws at startup: whatever Unity does with the display, the game goes on without the window
            try
            {
                Display display = Display.displays[monitor];
                display.Activate();
                DisplayIndex = monitor;
                Active = true;
                ApplyWindow(Settings.Width, Settings.Height, Settings.X, Settings.Y);
                AddClearCamera(monitor);
                Debug.Log($"[SideView] window open on display {monitor} ({display.systemWidth}x{display.systemHeight})");
            }
            catch (Exception e)
            {
                Active = false;
                Deactivate($"the window could not be opened: {e.Message}");
            }
        }

        // With the real mouse, clicks on the extra window land right only while KSP's main window is borderless fullscreen over
        // the primary monitor (Spike 227): Input.mousePosition counts from the main window's client corner, RelativeMouseAt from
        // the monitor's. KSP applies its own saved resolution after startup, so this compares every frame and changes the
        // window at most once a second. It never touches settings.cfg or GameSettings.
        void Update()
        {
            if (!Active || Time.realtimeSinceStartup < nextWindowCheck) return;
            Display main = Display.displays[0];
            int w = main.systemWidth, h = main.systemHeight;
            if (w <= 0 || h <= 0) return;
            if (Screen.fullScreenMode == FullScreenMode.FullScreenWindow && Screen.width == w && Screen.height == h) return;
            string before = $"{Screen.width}x{Screen.height} {Screen.fullScreenMode}";
            if (before != lastLoggedChange)
            {
                Debug.Log($"[SideView] main window {before} -> {w}x{h} {FullScreenMode.FullScreenWindow}");
                lastLoggedChange = before;
            }

            Screen.SetResolution(w, h, FullScreenMode.FullScreenWindow);
            nextWindowCheck = Time.realtimeSinceStartup + 1f;
        }

        float nextWindowCheck;
        string lastLoggedChange;

        void Deactivate(string reason)
        {
            InactiveReason = reason;
            Debug.Log("[SideView] inactive: " + reason);
        }

        /// <summary>
        ///     Sets the window's size and position (pixels, from its monitor's origin). The window is clamped into its monitor,
        ///     and the settings keep the clamped values. Does nothing while inactive.
        /// </summary>
        public void ApplyWindow(int width, int height, int x, int y)
        {
            if (!Active) return;
            Display display = Display.displays[DisplayIndex];
            if (display.systemWidth <= 0 || display.systemHeight <= 0)
            {
                Debug.LogWarning($"[SideView] display {DisplayIndex} reports a size of {display.systemWidth}x{display.systemHeight}: the window is left as it is");
                return;
            }

            Settings.Clamp(ref width, ref height, ref x, ref y, display.systemWidth, display.systemHeight);
            display.SetParams(width, height, x, y);
            Settings.Width = width;
            Settings.Height = height;
            Settings.X = x;
            Settings.Y = y;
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

using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using Debug = UnityEngine.Debug;

namespace SideView
{
    /// <summary>
    ///     The real <c>Input.mousePosition</c> is measured from the main window's client bottom-left, while
    ///     <c>Display.RelativeMouseAt</c> (so uGUI's routing to display 1) assumes the primary monitor's bottom-left (Spike 227
    ///     J1723). This reads the main window's client rect each frame (user32 reads only: nothing writes to a window or sends
    ///     input) and gives the offset between the two frames: dx = client left, dy = primary monitor height - client bottom
    ///     (top-down desktop coordinates). A position outside the client rect gets the offset added; one inside is left alone.
    /// </summary>
    internal sealed class MainWindowPointer
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT
        {
            public int X, Y;
        }

        delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT p);

        const float FindRetrySeconds = 1f;

        IntPtr hwnd;
        float nextFind;
        int frame = -1;
        string lastReason;

        /// <summary>True while the client rect was read this frame: the offset path is in use.</summary>
        public bool Ok { get; private set; }

        /// <summary>The offset to add to a raw position that is outside the main client rect; zero while not <see cref="Ok" />.</summary>
        public Vector2 Offset { get; private set; }

        /// <summary>The main window's client size in pixels (0 while not <see cref="Ok" />).</summary>
        public Vector2 ClientSize { get; private set; }

        /// <summary>Why the client rect can't be read (null while it can).</summary>
        public string FailReason { get; private set; } = "not read yet";

        /// <summary>Finds the main window: the process's visible UnityWndClass window that isn't a secondary display's.</summary>
        public void FindWindow()
        {
            hwnd = IntPtr.Zero;
            try
            {
                uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
                EnumWindows((h, _) =>
                {
                    GetWindowThreadProcessId(h, out uint pid);
                    if (pid != me || !IsWindowVisible(h) || hwnd != IntPtr.Zero) return true;
                    var cls = new StringBuilder(256);
                    GetClassName(h, cls, cls.Capacity);
                    if (cls.ToString() != "UnityWndClass") return true;
                    var title = new StringBuilder(256);
                    GetWindowText(h, title, title.Capacity);
                    if (title.ToString().Contains("Secondary Display")) return true;
                    hwnd = h;
                    return true;
                }, IntPtr.Zero);
            }
            catch (Exception e)
            {
                Fail($"the window lookup failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Reads the client rect once per frame.</summary>
        public void Refresh()
        {
            if (Time.frameCount == frame) return;
            frame = Time.frameCount;
            try
            {
                if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
                {
                    if (Time.realtimeSinceStartup >= nextFind)
                    {
                        nextFind = Time.realtimeSinceStartup + FindRetrySeconds;
                        FindWindow();
                    }

                    if (hwnd == IntPtr.Zero)
                    {
                        Fail("KSP's main window was not found");
                        return;
                    }
                }

                int primaryHeight = Display.displays[0].systemHeight;
                var p = new POINT();
                if (!GetClientRect(hwnd, out RECT c) || !ClientToScreen(hwnd, ref p))
                {
                    Fail("GetClientRect or ClientToScreen failed");
                    return;
                }

                int w = c.Right - c.Left, h = c.Bottom - c.Top;
                if (w <= 0 || h <= 0 || primaryHeight <= 0)
                {
                    Fail($"the client rect is {w}x{h} (minimised?), the primary monitor is {primaryHeight} high");
                    return;
                }

                Offset = new Vector2(p.X, primaryHeight - (p.Y + h));
                ClientSize = new Vector2(w, h);
                Ok = true;
                FailReason = null;
            }
            catch (Exception e)
            {
                Fail($"{e.GetType().Name}: {e.Message}");
            }
        }

        void Fail(string reason)
        {
            Ok = false;
            Offset = Vector2.zero;
            ClientSize = Vector2.zero;
            FailReason = reason;
            if (reason != lastReason)
            {
                lastReason = reason;
                Debug.LogWarning("[SideView] pointer offset: " + reason);
            }
        }

        /// <summary>The corrected position for a raw <c>Input.mousePosition</c>.</summary>
        public Vector2 Correct(Vector2 raw)
        {
            Refresh();
            if (!Ok) return raw;
            bool onMain = raw.x >= 0 && raw.x < ClientSize.x && raw.y >= 0 && raw.y < ClientSize.y;
            return onMain ? raw : raw + Offset;
        }
    }

    /// <summary>
    ///     uGUI's input source while SideView is active: the wrapped source's position, corrected by
    ///     <see cref="MainWindowPointer" />. It chains: whatever <c>inputOverride</c> the module had (another mod's, a test's
    ///     fake input) is its inner source, and every other member goes to it (or to the default <c>BaseInput</c> when there is
    ///     none). <see cref="EnsureInstalled" /> runs every frame and puts it back when the override was replaced or the
    ///     module was recreated.
    /// </summary>
    internal sealed class OffsetBaseInput : BaseInput
    {
        MainWindowPointer source;

        /// <summary>The source this one reads from, null for uGUI's default input.</summary>
        public BaseInput Inner { get; private set; }

        BaseInput In => Inner != null && Inner != this ? Inner : null;

        public static OffsetBaseInput EnsureInstalled(MainWindowPointer pointer)
        {
            EventSystem es = EventSystem.current;
            if (es == null) return null;
            BaseInputModule module = es.currentInputModule != null ? es.currentInputModule : es.GetComponent<BaseInputModule>();
            if (module == null) return null;
            var ours = module.GetComponent<OffsetBaseInput>();
            if (ours == null) ours = module.gameObject.AddComponent<OffsetBaseInput>();
            ours.source = pointer;
            BaseInput current = module.inputOverride;
            if (current == ours) return ours;
            ours.Inner = current is OffsetBaseInput ? null : current;
            module.inputOverride = ours;
            return ours;
        }

        public override Vector2 mousePosition => source != null ? source.Correct(In != null ? In.mousePosition : base.mousePosition) : (In != null ? In.mousePosition : base.mousePosition);
        public override string compositionString => In != null ? In.compositionString : base.compositionString;

        public override IMECompositionMode imeCompositionMode
        {
            get => In != null ? In.imeCompositionMode : base.imeCompositionMode;
            set
            {
                if (In != null) In.imeCompositionMode = value;
                else base.imeCompositionMode = value;
            }
        }

        public override Vector2 compositionCursorPos
        {
            get => In != null ? In.compositionCursorPos : base.compositionCursorPos;
            set
            {
                if (In != null) In.compositionCursorPos = value;
                else base.compositionCursorPos = value;
            }
        }

        public override bool mousePresent => In != null ? In.mousePresent : base.mousePresent;
        public override Vector2 mouseScrollDelta => In != null ? In.mouseScrollDelta : base.mouseScrollDelta;
        public override bool touchSupported => In != null ? In.touchSupported : base.touchSupported;
        public override int touchCount => In != null ? In.touchCount : base.touchCount;
        public override Touch GetTouch(int index) => In != null ? In.GetTouch(index) : base.GetTouch(index);
        public override bool GetMouseButtonDown(int button) => In != null ? In.GetMouseButtonDown(button) : base.GetMouseButtonDown(button);
        public override bool GetMouseButtonUp(int button) => In != null ? In.GetMouseButtonUp(button) : base.GetMouseButtonUp(button);
        public override bool GetMouseButton(int button) => In != null ? In.GetMouseButton(button) : base.GetMouseButton(button);
        public override float GetAxisRaw(string axisName) => In != null ? In.GetAxisRaw(axisName) : base.GetAxisRaw(axisName);
        public override bool GetButtonDown(string buttonName) => In != null ? In.GetButtonDown(buttonName) : base.GetButtonDown(buttonName);
    }
}

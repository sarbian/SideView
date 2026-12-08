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

        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);

        const float FindRetrySeconds = 1f;

        /// <summary>
        ///     A hard failure (window not found, the reads fail, or a window that isn't the main one) must last this many frames and
        ///     this many seconds before the fallback is wanted: a resize, a window switch or a lookup that needs a retry is not one.
        /// </summary>
        const int FallbackFrames = 10;

        const float FallbackSeconds = 2f;

        IntPtr hwnd;
        float nextFind;
        int frame = -1;
        string lastReason;
        int failFrames;
        float failSince;

        /// <summary>
        ///     True while there is a good offset: the one read this frame, or the last good one kept through a transient failure
        ///     (the window minimised, a zero-sized client rect) or a short hard one. The offset path is in use.
        /// </summary>
        public bool Ok { get; private set; }

        /// <summary>
        ///     True when hard failures have lasted <see cref="FallbackFrames" /> frames and <see cref="FallbackSeconds" /> seconds:
        ///     the window was never found, or the reads or the window check keep failing. Only then does SideView fall back to
        ///     forcing the main window fullscreen. A minimised window never causes it.
        /// </summary>
        public bool NeedsFallback { get; private set; }

        /// <summary>The offset to add to a raw position that is outside the main client rect; zero while not <see cref="Ok" />.</summary>
        public Vector2 Offset { get; private set; }

        /// <summary>The main window's client size in pixels (0 while not <see cref="Ok" />).</summary>
        public Vector2 ClientSize { get; private set; }

        /// <summary>Why the client rect can't be read now (null while it can).</summary>
        public string FailReason { get; private set; } = "not read yet";

        /// <summary>Finds the main window: the process's visible UnityWndClass window that isn't a secondary display's.</summary>
        public void FindWindow()
        {
            hwnd = IntPtr.Zero;
            lookupError = null;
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
                lookupError = $"the window lookup failed: {e.GetType().Name}: {e.Message}";
            }
        }

        string lookupError;

        enum Read
        {
            Good,
            Transient,
            Hard
        }

        // one look at the window: its client rect, or why not. Transient: minimised, or no client area (alt-tab from exclusive
        // fullscreen); the last good offset stays. Hard: no window, a failing call, or a window that isn't the main one.
        Read ReadWindow(out Vector2 offset, out Vector2 size, out string reason)
        {
            offset = size = Vector2.zero;
            if (ForceReadFailure)
            {
                reason = "the window read is forced to fail (test hook)";
                return Read.Hard;
            }

            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            {
                reason = lookupError ?? "KSP's main window was not found";
                return Read.Hard;
            }

            if (IsIconic(hwnd))
            {
                reason = "the main window is minimised";
                return Read.Transient;
            }

            int primaryHeight = Display.displays[0].systemHeight;
            var p = new POINT();
            if (!GetClientRect(hwnd, out RECT c) || !ClientToScreen(hwnd, ref p))
            {
                reason = "GetClientRect or ClientToScreen failed";
                return Read.Hard;
            }

            int w = c.Right - c.Left, h = c.Bottom - c.Top;
            if (w <= 0 || h <= 0)
            {
                reason = $"the main window's client rect is {w}x{h}";
                return Read.Transient;
            }

            if (primaryHeight <= 0)
            {
                reason = $"the primary monitor is {primaryHeight} high";
                return Read.Hard;
            }

            // the client area is the game's screen: another window (or a resize that hasn't reached Unity yet) is not the main one
            if (w != Screen.width || h != Screen.height)
            {
                reason = $"the window's client area is {w}x{h} but Screen is {Screen.width}x{Screen.height}: not the main window, or the window is being resized";
                return Read.Hard;
            }

            offset = new Vector2(p.X, primaryHeight - (p.Y + h));
            size = new Vector2(w, h);
            reason = null;
            return Read.Good;
        }

        /// <summary>Reads the client rect once per frame.</summary>
        public void Refresh()
        {
            if (Time.frameCount == frame) return;
            frame = Time.frameCount;
            Read result;
            Vector2 offset = Vector2.zero, size = Vector2.zero;
            string reason;
            try
            {
                result = ReadWindow(out offset, out size, out reason);
                // a window that is gone, or one that isn't the main window: look again (at most once a second), then read again
                if (result == Read.Hard && Time.realtimeSinceStartup >= nextFind)
                {
                    nextFind = Time.realtimeSinceStartup + FindRetrySeconds;
                    FindWindow();
                    result = ReadWindow(out offset, out size, out reason);
                }
            }
            catch (Exception e)
            {
                result = Read.Hard;
                reason = $"{e.GetType().Name}: {e.Message}";
            }

            switch (result)
            {
                case Read.Good:
                    Offset = offset;
                    ClientSize = size;
                    Ok = true;
                    NeedsFallback = false;
                    failFrames = 0;
                    FailReason = null;
                    lastReason = null;
                    break;
                case Read.Transient:
                    // keep the last good offset; never counts toward the fallback, and a minimise in the middle of hard failures
                    // restarts their count (hard, long minimise, hard must not fall back at once)
                    failFrames = 0;
                    failSince = Time.realtimeSinceStartup;
                    FailReason = reason;
                    Report(reason, false);
                    break;
                default:
                    if (failFrames == 0) failSince = Time.realtimeSinceStartup;
                    failFrames++;
                    FailReason = reason;
                    Report(reason, true);
                    if (failFrames >= FallbackFrames && Time.realtimeSinceStartup - failSince >= FallbackSeconds)
                    {
                        // persistent: the offset is no longer trustworthy, and SideView falls back
                        NeedsFallback = true;
                        Ok = false;
                        Offset = Vector2.zero;
                        ClientSize = Vector2.zero;
                    }

                    break;
            }
        }

        void Report(string reason, bool warning)
        {
            if (reason == lastReason) return;
            lastReason = reason;
            if (warning) Debug.LogWarning("[SideView] pointer offset: " + reason);
            else Debug.Log("[SideView] pointer offset: " + reason + " (the last offset is kept)");
        }

        /// <summary>The corrected position for a raw <c>Input.mousePosition</c>.</summary>
        public Vector2 Correct(Vector2 raw)
        {
            Refresh();
            if (!Ok) return raw;
            bool onMain = raw.x >= 0 && raw.x < ClientSize.x && raw.y >= 0 && raw.y < ClientSize.y;
            if (onMain) return raw;
            // outside the main window: the corrected position only when it is on the extra display. A drag that leaves the window
            // over the main monitor, or a pointer over the desktop beside it, stays raw (adding the offset would jump the drag by
            // the whole offset, or map the pointer back inside the main screen).
            Vector2 c = raw + Offset;
            return (int)Display.RelativeMouseAt(new Vector3(c.x, c.y, 0)).z == ExtraDisplay ? c : raw;
        }

        /// <summary>The Unity display index of SideView's window (-1 until it is set: no correction).</summary>
        public int ExtraDisplay { get; set; } = -1;

        /// <summary>Test hook: makes every window read fail (a hard failure), so the fallback can be tested. Never set by SideView.</summary>
        internal static bool ForceReadFailure;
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

        // Reentrancy: if another override wraps this one while this one wraps it, a call would go round for ever (and a stack
        // overflow kills the game). A call that arrives while one is running answers from the default BaseInput.
        bool busy;

        /// <summary>The source this one reads from, null for uGUI's default input.</summary>
        public BaseInput Inner { get; private set; }

        // the inner source to use now, or null (the default input) when there is none or a call is already running
        bool Enter(out BaseInput inner)
        {
            if (busy)
            {
                inner = null;
                return false;
            }

            busy = true;
            inner = Inner != null && Inner != this ? Inner : null;
            return true;
        }

        void Leave(bool entered)
        {
            if (entered) busy = false;
        }

        // true when walking the overrides we can see (ours expose Inner) from start gets to target
        static bool Reaches(BaseInput start, OffsetBaseInput target)
        {
            BaseInput b = start;
            for (int depth = 0; depth < 8 && b is OffsetBaseInput o; depth++)
            {
                if (o == target) return true;
                b = o.Inner;
            }

            return false;
        }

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
            // an override whose visible chain already leads to ours (another copy of SideView wrapping us): don't wrap it back
            if (Reaches(current, ours)) return ours;
            ours.Inner = current is OffsetBaseInput ? null : current;
            module.inputOverride = ours;
            return ours;
        }

        public override Vector2 mousePosition
        {
            get
            {
                bool e = Enter(out BaseInput i);
                try
                {
                    Vector2 raw = i != null ? i.mousePosition : base.mousePosition;
                    return e && source != null ? source.Correct(raw) : raw;
                }
                finally { Leave(e); }
            }
        }

        public override string compositionString
        {
            get
            {
                bool e = Enter(out BaseInput i);
                try { return i != null ? i.compositionString : base.compositionString; }
                finally { Leave(e); }
            }
        }

        public override IMECompositionMode imeCompositionMode
        {
            get
            {
                bool e = Enter(out BaseInput i);
                try { return i != null ? i.imeCompositionMode : base.imeCompositionMode; }
                finally { Leave(e); }
            }
            set
            {
                bool e = Enter(out BaseInput i);
                try
                {
                    if (i != null) i.imeCompositionMode = value;
                    else base.imeCompositionMode = value;
                }
                finally { Leave(e); }
            }
        }

        public override Vector2 compositionCursorPos
        {
            get
            {
                bool e = Enter(out BaseInput i);
                try { return i != null ? i.compositionCursorPos : base.compositionCursorPos; }
                finally { Leave(e); }
            }
            set
            {
                bool e = Enter(out BaseInput i);
                try
                {
                    if (i != null) i.compositionCursorPos = value;
                    else base.compositionCursorPos = value;
                }
                finally { Leave(e); }
            }
        }

        public override bool mousePresent
        {
            get
            {
                bool e = Enter(out BaseInput i);
                try { return i != null ? i.mousePresent : base.mousePresent; }
                finally { Leave(e); }
            }
        }

        public override Vector2 mouseScrollDelta
        {
            get
            {
                bool e = Enter(out BaseInput i);
                try { return i != null ? i.mouseScrollDelta : base.mouseScrollDelta; }
                finally { Leave(e); }
            }
        }

        public override bool touchSupported
        {
            get
            {
                bool e = Enter(out BaseInput i);
                try { return i != null ? i.touchSupported : base.touchSupported; }
                finally { Leave(e); }
            }
        }

        public override int touchCount
        {
            get
            {
                bool e = Enter(out BaseInput i);
                try { return i != null ? i.touchCount : base.touchCount; }
                finally { Leave(e); }
            }
        }

        public override Touch GetTouch(int index)
        {
            bool e = Enter(out BaseInput i);
            try { return i != null ? i.GetTouch(index) : base.GetTouch(index); }
            finally { Leave(e); }
        }

        public override bool GetMouseButtonDown(int button)
        {
            bool e = Enter(out BaseInput i);
            try { return i != null ? i.GetMouseButtonDown(button) : base.GetMouseButtonDown(button); }
            finally { Leave(e); }
        }

        public override bool GetMouseButtonUp(int button)
        {
            bool e = Enter(out BaseInput i);
            try { return i != null ? i.GetMouseButtonUp(button) : base.GetMouseButtonUp(button); }
            finally { Leave(e); }
        }

        public override bool GetMouseButton(int button)
        {
            bool e = Enter(out BaseInput i);
            try { return i != null ? i.GetMouseButton(button) : base.GetMouseButton(button); }
            finally { Leave(e); }
        }

        public override float GetAxisRaw(string axisName)
        {
            bool e = Enter(out BaseInput i);
            try { return i != null ? i.GetAxisRaw(axisName) : base.GetAxisRaw(axisName); }
            finally { Leave(e); }
        }

        public override bool GetButtonDown(string buttonName)
        {
            bool e = Enter(out BaseInput i);
            try { return i != null ? i.GetButtonDown(buttonName) : base.GetButtonDown(buttonName); }
            finally { Leave(e); }
        }
    }
}

using System;
using UnityEngine;
using UnityEngine.EventSystems;
using Debug = UnityEngine.Debug;

namespace SideView
{
    /// <summary>
    ///     The real <c>Input.mousePosition</c> is measured from the main window's client bottom-left, while
    ///     <c>Display.RelativeMouseAt</c> (so uGUI's routing to display 1) assumes the primary monitor's bottom-left (Spike 227
    ///     J1723). This learns where the main window's client area is on the desktop from the pointer itself: the same pointer
    ///     read by Unity (<c>Input.mousePosition</c>, client frame, bottom-up) and by Windows (<c>GetCursorPos</c>, desktop,
    ///     top-down) gives the client's top-left corner, with no window lookup. It gives the offset between the two frames:
    ///     dx = client left, dy = primary monitor height - client bottom. A position outside the client rect gets the offset
    ///     added; one inside is left alone.
    ///     The two reads are only comparable while the pointer rests (Unity reads it at the frame's start), and Unity's may be
    ///     stale while KSP is in the background, so a sample counts only when both have rested for a frame, and a new corner
    ///     replaces a known one only when two samples at different pointer places agree on it. The first corner is taken from
    ///     one resting sample while KSP has the focus.
    /// </summary>
    internal sealed class MainWindowPointer
    {
        /// <summary>
        ///     A hard failure (a scaled fullscreen main window, or the cursor can't be read) must last this many frames and this
        ///     many seconds before the fallback is wanted.
        /// </summary>
        const int FallbackFrames = 10;

        const float FallbackSeconds = 2f;

        // two samples must be at least this far apart (pixels, x + y) to confirm a new corner
        const int ConfirmDistance = 4;

        int frame = -1;
        string lastReason;
        int failFrames;
        float failSince;

        // the previous frame's reads, to tell a resting pointer
        bool havePrevious;
        Vector2 previousRaw;
        Win32.POINT previousCursor;
        int previousW, previousH;

        // the known corner, and a candidate waiting for a second sample
        bool haveCorner;
        Vector2Int corner;
        bool pending;
        Vector2Int pendingCorner;
        Win32.POINT pendingCursor;

        /// <summary>False on Unity 6, whose display sizes don't describe the main window: no scaled-fullscreen check there.</summary>
        public bool CheckScaling { get; set; } = true;

        /// <summary>The main window's client top-left on the desktop (pixels, top-down); valid while <see cref="Ok" />.</summary>
        public Vector2Int ClientTopLeft => corner;

        /// <summary>
        ///     True while there is a good offset: the main window's corner is known (learnt once the pointer rested) and no hard
        ///     failure has lasted long enough for the fallback. The offset path is in use.
        /// </summary>
        public bool Ok { get; private set; }

        /// <summary>
        ///     True when hard failures have lasted <see cref="FallbackFrames" /> frames and <see cref="FallbackSeconds" /> seconds:
        ///     KSP is fullscreen at a resolution other than its monitor's (one offset can't map a scaled pointer), or the cursor
        ///     can't be read. Only then does SideView fall back to forcing the main window borderless fullscreen at the monitor's
        ///     size. Waiting for the first resting pointer never causes it.
        /// </summary>
        public bool NeedsFallback { get; private set; }

        /// <summary>The offset to add to a raw position that is outside the main client rect; zero while not <see cref="Ok" />.</summary>
        public Vector2 Offset { get; private set; }

        /// <summary>The main window's client size in pixels (0 while not <see cref="Ok" />).</summary>
        public Vector2 ClientSize { get; private set; }

        /// <summary>Why the client rect can't be read now (null while it can).</summary>
        public string FailReason { get; private set; } = "not read yet";

        enum Read
        {
            Good,
            Transient,
            Hard
        }

        // one sample of the pointer. Good: a corner is known (this frame's or the last one). Transient: none yet (the pointer
        // hasn't rested since the start). Hard: the fullscreen main window is scaled (one offset can't map it), or the cursor
        // can't be read.
        Read Sample(out Vector2 offset, out Vector2 size, out string reason)
        {
            offset = size = Vector2.zero;
            if (ForceReadFailure)
            {
                reason = "the window read is forced to fail (test hook)";
                return Read.Hard;
            }

            int w = Screen.width, h = Screen.height;
            int primaryHeight = Display.displays[0].systemHeight;
            if (CheckScaling)
            {
                if (primaryHeight <= 0)
                {
                    reason = $"the primary monitor is {primaryHeight} high";
                    return Read.Hard;
                }

                Display main = Display.displays[0];
                if (Screen.fullScreen && main.systemWidth > 0 && (w != main.systemWidth || h != main.systemHeight))
                {
                    reason = $"KSP is fullscreen at {w}x{h} on a {main.systemWidth}x{main.systemHeight} monitor: its pointer is scaled";
                    return Read.Hard;
                }
            }

            if (!Win32.GetCursorPos(out Win32.POINT cursor))
            {
                reason = "GetCursorPos failed";
                return Read.Hard;
            }

            Vector2 raw = Input.mousePosition;
            bool resting = havePrevious && raw == previousRaw && cursor.X == previousCursor.X && cursor.Y == previousCursor.Y && w == previousW && h == previousH;
            havePrevious = true;
            previousRaw = raw;
            previousCursor = cursor;
            previousW = w;
            previousH = h;
            if (resting) Consider(cursor, raw, h);

            if (!haveCorner)
            {
                reason = "waiting for the pointer to rest once (the main window's place is learnt from it)";
                return Read.Transient;
            }

            offset = new Vector2(corner.x, primaryHeight - (corner.y + h));
            size = new Vector2(w, h);
            reason = null;
            return Read.Good;
        }

        void Consider(Win32.POINT cursor, Vector2 raw, int h)
        {
            // the desktop point of a raw position is (left + x, top + h - 1 - y)
            var c = new Vector2Int(cursor.X - Mathf.RoundToInt(raw.x), cursor.Y + Mathf.RoundToInt(raw.y) - (h - 1));
            if (haveCorner && c == corner)
            {
                pending = false;
                return;
            }

            if (!haveCorner && Application.isFocused)
            {
                Take(c);
                return;
            }

            if (pending && c == pendingCorner)
            {
                if (Math.Abs(cursor.X - pendingCursor.X) + Math.Abs(cursor.Y - pendingCursor.Y) >= ConfirmDistance) Take(c);
                return;
            }

            pending = true;
            pendingCorner = c;
            pendingCursor = cursor;
        }

        void Take(Vector2Int c)
        {
            if (haveCorner) Debug.Log($"[SideView] pointer offset: the main window's client corner moved from {corner} to {c}");
            corner = c;
            haveCorner = true;
            pending = false;
        }

        /// <summary>Samples the pointer once per frame.</summary>
        public void Refresh()
        {
            if (Time.frameCount == frame) return;
            frame = Time.frameCount;
            Read result;
            Vector2 offset = Vector2.zero, size = Vector2.zero;
            string reason;
            try
            {
                result = Sample(out offset, out size, out reason);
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

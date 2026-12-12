using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace SideView
{
    /// <summary>
    ///     Unity 6 (KSP Retooled) lost the old multi-display mouse routing: <c>Display.RelativeMouseAt</c> answers (0, 0, 0) for a
    ///     pointer on an activated extra display, so uGUI's raycaster never reaches its canvases (MechJeb2_UI Spike 247, J2134).
    ///     Two Harmony prefixes put it back: <c>Display.RelativeMouseAt</c> (direct callers: SideView's own Api, KodeKit) and uGUI's
    ///     internal <c>MultipleDisplayUtilities.RelativeMouseAtScaled</c>, which rescales the position before it calls
    ///     <c>RelativeMouseAt</c> whenever the main display's rendering and system sizes differ, so the first patch alone misses
    ///     uGUI (J2126 to J2129). Both turn a raw <c>Input.mousePosition</c> (the main window's client frame, bottom-up) that lands
    ///     on SideView's window into (x, y, display) in that window's client pixels, bottom-up; everything else goes to Unity.
    ///     <c>Input.mousePosition</c> stays raw, so KSP sees a point off its screen. With both, a KodeKit window on the extra
    ///     display passed every real-mouse check (J2136). Unity 2019 needs none of this: <see cref="Needed" /> is false there.
    ///     Harmony types are only used inside <see cref="Patch" />, so stock KSP without Harmony never loads them.
    /// </summary>
    internal static class Unity6Pointer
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
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT p);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);

        const string HarmonyId = "SideView.Unity6Pointer";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        static int extraDisplay = -1;
        static IntPtr mainHwnd, extraHwnd;
        static float nextMainFind, nextExtraFind;

        // the two client rects in desktop pixels (top-down), read once per frame
        static int rectFrame = -1;
        static bool rectsOk;
        static RECT mainRect, extraRect;

        /// <summary>uGUI's scaled entry point, present from Unity 2020 on; null on Unity 2019.</summary>
        static MethodInfo ScaledMethod =>
            typeof(GraphicRaycaster).Assembly.GetType("UnityEngine.UI.MultipleDisplayUtilities")?.GetMethod("RelativeMouseAtScaled", Any);

        /// <summary>True on a Unity whose uGUI has <c>RelativeMouseAtScaled</c> (Unity 6, KSP Retooled): the patches are needed.</summary>
        public static bool Needed => ScaledMethod != null;

        /// <summary>True when Harmony is loaded (it is a dependency on Unity 6 only).</summary>
        public static bool HarmonyLoaded
        {
            get
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetName().Name == "0Harmony")
                        return true;
                return false;
            }
        }

        /// <summary>What was patched, or why not; null before <see cref="Install" />.</summary>
        public static string Status { get; private set; }

        /// <summary>True once both methods are patched.</summary>
        public static bool Installed { get; private set; }

        /// <summary>How many raw positions the patches turned into a position on the extra display (for tests).</summary>
        public static int Conversions { get; private set; }

        /// <summary>
        ///     Patches the two methods for the extra display <paramref name="display" />. The main and extra windows are found
        ///     here, on first use and again whenever one is gone or no longer matches.
        /// </summary>
        public static bool Install(int display)
        {
            extraDisplay = display;
            try
            {
                Patch();
                Installed = true;
                Status = "Display.RelativeMouseAt and MultipleDisplayUtilities.RelativeMouseAtScaled patched";
            }
            catch (Exception e)
            {
                Installed = false;
                Status = $"the patches failed: {e.GetType().Name}: {e.Message}";
            }

            Debug.Log("[SideView] Unity 6 pointer: " + Status);
            return Installed;
        }

        // the only method that touches Harmony's types: not inlined, so Install's caller never makes the JIT load them
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Patch()
        {
            var harmony = new HarmonyLib.Harmony(HarmonyId);
            MethodInfo relative = typeof(Display).GetMethod(nameof(Display.RelativeMouseAt), new[] { typeof(Vector3) });
            MethodInfo scaled = ScaledMethod;
            if (relative == null || scaled == null) throw new MissingMethodException("Display.RelativeMouseAt or MultipleDisplayUtilities.RelativeMouseAtScaled not found");
            harmony.Patch(relative, new HarmonyLib.HarmonyMethod(typeof(Unity6Pointer).GetMethod(nameof(RelativeMouseAtPrefix), Any)));
            harmony.Patch(scaled, new HarmonyLib.HarmonyMethod(typeof(Unity6Pointer).GetMethod(nameof(RelativeMouseAtScaledPrefix), Any)));
        }

        static bool RelativeMouseAtPrefix(Vector3 inputMouseCoordinates, ref Vector3 __result)
        {
            if (!ToExtra(inputMouseCoordinates, out Vector2 p)) return true;
            __result = new Vector3(p.x, p.y, extraDisplay);
            return false;
        }

        static bool RelativeMouseAtScaledPrefix(Vector2 position, ref Vector3 __result)
        {
            if (!ToExtra(position, out Vector2 p)) return true;
            __result = new Vector3(p.x, p.y, extraDisplay);
            return false;
        }

        /// <summary>
        ///     A raw position (main window's client frame, bottom-up) to the extra window's client pixels (bottom-up), when the
        ///     desktop point it stands for is in the extra window's client rect and that window is the one there (not covered).
        /// </summary>
        static bool ToExtra(Vector2 raw, out Vector2 p)
        {
            p = Vector2.zero;
            try
            {
                if (!ReadRects()) return false;
                int mainH = mainRect.Bottom - mainRect.Top;
                var os = new POINT { X = mainRect.Left + Mathf.RoundToInt(raw.x), Y = mainRect.Top + mainH - 1 - Mathf.RoundToInt(raw.y) };
                if (os.X < extraRect.Left || os.X >= extraRect.Right || os.Y < extraRect.Top || os.Y >= extraRect.Bottom) return false;
                if (WindowFromPoint(os) != extraHwnd) return false;
                int extraH = extraRect.Bottom - extraRect.Top;
                p = new Vector2(os.X - extraRect.Left, extraH - (os.Y - extraRect.Top));
                Conversions++;
                return true;
            }
            catch (Exception)
            {
                // never break Unity's own answer: on any failure the original method runs
                return false;
            }
        }

        static bool ReadRects()
        {
            if (Time.frameCount == rectFrame) return rectsOk;
            rectFrame = Time.frameCount;
            rectsOk = false;
            // the main window: its client area is the game's screen (Screen.width x height); looked up again when that stops being so
            if (!IsMain(mainHwnd, out _) && Time.realtimeSinceStartup >= nextMainFind)
            {
                nextMainFind = Time.realtimeSinceStartup + 1f;
                mainHwnd = Find(false);
            }

            if (!IsMain(mainHwnd, out mainRect)) return false;
            if ((extraHwnd == IntPtr.Zero || !IsWindow(extraHwnd)) && Time.realtimeSinceStartup >= nextExtraFind)
            {
                nextExtraFind = Time.realtimeSinceStartup + 1f;
                extraHwnd = Find(true);
            }

            if (extraHwnd == IntPtr.Zero || !ClientRect(extraHwnd, out extraRect)) return false;
            rectsOk = true;
            return true;
        }

        static bool IsMain(IntPtr h, out RECT r)
        {
            r = default;
            return h != IntPtr.Zero && IsWindow(h) && ClientRect(h, out r) && r.Right - r.Left == Screen.width && r.Bottom - r.Top == Screen.height;
        }

        static bool ClientRect(IntPtr h, out RECT r)
        {
            r = default;
            var origin = new POINT();
            if (!GetClientRect(h, out RECT c) || !ClientToScreen(h, ref origin)) return false;
            if (c.Right - c.Left <= 0 || c.Bottom - c.Top <= 0) return false;
            r = new RECT { Left = origin.X, Top = origin.Y, Right = origin.X + c.Right - c.Left, Bottom = origin.Y + c.Bottom - c.Top };
            return true;
        }

        // the process's visible windows: the extra one is Display.Activate's "Unity Secondary Display"; the main one is any other
        // whose client area is the game's screen
        static IntPtr Find(bool extra)
        {
            IntPtr found = IntPtr.Zero;
            uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (pid != me || !IsWindowVisible(h) || found != IntPtr.Zero) return true;
                var title = new System.Text.StringBuilder(256);
                GetWindowText(h, title, title.Capacity);
                bool secondary = title.ToString().Contains("Secondary Display");
                if (extra ? secondary : !secondary && IsMain(h, out RECT _)) found = h;
                return true;
            }, IntPtr.Zero);
            return found;
        }
    }
}

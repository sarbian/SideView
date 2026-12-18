using System;
using System.Reflection;
using System.Runtime.CompilerServices;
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
        const string HarmonyId = "SideView.Unity6Pointer";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        static int extraDisplay = -1;
        static MainWindowPointer main;
        static IntPtr extraHwnd;
        static float nextExtraFind;

        // the main window's client top-left (from the pointer sampling) and the extra window's client rect, in desktop pixels
        // (top-down), read once per frame
        static int rectFrame = -1;
        static bool rectsOk;
        static int mainLeft, mainTop;
        static Win32.RECT extraRect;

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
        public static bool Install(int display, MainWindowPointer mainWindow)
        {
            extraDisplay = display;
            main = mainWindow;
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
                var os = new Win32.POINT { X = mainLeft + Mathf.RoundToInt(raw.x), Y = mainTop + Screen.height - 1 - Mathf.RoundToInt(raw.y) };
                if (os.X < extraRect.Left || os.X >= extraRect.Right || os.Y < extraRect.Top || os.Y >= extraRect.Bottom) return false;
                if (Win32.WindowFromPoint(os) != extraHwnd) return false;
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
            // the main window's client corner: learnt from the pointer by the host's MainWindowPointer (no window lookup)
            if (main == null) return false;
            main.Refresh();
            if (!main.Ok) return false;
            mainLeft = main.ClientTopLeft.x;
            mainTop = main.ClientTopLeft.y;
            // the extra window is Display.Activate's "Unity Secondary Display": looked up again (at most once a second) when its
            // client rect can't be read (a window that is gone reads nothing)
            if (Win32.ClientRect(extraHwnd, out extraRect))
            {
                rectsOk = true;
                return true;
            }

            if (Time.realtimeSinceStartup < nextExtraFind) return false;
            nextExtraFind = Time.realtimeSinceStartup + 1f;
            extraHwnd = Win32.FindOwnWindow("Secondary Display");
            rectsOk = Win32.ClientRect(extraHwnd, out extraRect);
            return rectsOk;
        }
    }
}

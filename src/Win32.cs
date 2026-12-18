using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SideView
{
    /// <summary>
    ///     The user32 calls SideView uses, all reads: nothing here moves, sizes or focuses a window or sends input.
    ///     Unity 2019 needs only <see cref="GetCursorPos" /> (<see cref="MainWindowPointer" />); Unity 6 also finds the extra
    ///     window and reads its client rect (<see cref="Unity6Pointer" />).
    /// </summary>
    internal static class Win32
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X, Y;
        }

        public delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hwnd, ref POINT p);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);

        /// <summary>A window's client area in desktop pixels (top-down); false when it can't be read or is empty (a window that is gone, or minimised).</summary>
        public static bool ClientRect(IntPtr h, out RECT r)
        {
            r = default;
            if (h == IntPtr.Zero) return false;
            var origin = new POINT();
            if (!GetClientRect(h, out RECT c) || !ClientToScreen(h, ref origin)) return false;
            if (c.Right - c.Left <= 0 || c.Bottom - c.Top <= 0) return false;
            r = new RECT { Left = origin.X, Top = origin.Y, Right = origin.X + c.Right - c.Left, Bottom = origin.Y + c.Bottom - c.Top };
            return true;
        }

        /// <summary>The first window of this process whose title contains <paramref name="title" />; zero when there is none.</summary>
        public static IntPtr FindOwnWindow(string title)
        {
            IntPtr found = IntPtr.Zero;
            uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            EnumWindows((h, _) =>
            {
                if (found != IntPtr.Zero) return true;
                GetWindowThreadProcessId(h, out uint pid);
                if (pid != me) return true;
                var s = new StringBuilder(256);
                GetWindowText(h, s, s.Capacity);
                if (s.ToString().Contains(title)) found = h;
                return true;
            }, IntPtr.Zero);
            return found;
        }
    }
}

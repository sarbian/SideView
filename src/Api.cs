using System;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SideView
{
    /// <summary>
    ///     What other mods call (directly, or through the client file). Nothing here throws: without a running extra window
    ///     <see cref="GetCanvas" /> answers null.
    /// </summary>
    public static class Api
    {
        public const int InterfaceVersion = 1;

        static bool badIdLogged;

        /// <summary>True while SideView has its extra window open and can make canvases on it.</summary>
        public static bool IsAvailable()
        {
            SideViewHost host = SideViewHost.Instance;
            return host != null && host.Active && host.Canvases != null;
        }

        /// <summary>
        ///     The root RectTransform of the canvas for <paramref name="id" /> (a mod's name), made on first request: overlay,
        ///     on the extra display, scaled by KSP's UI scale times the screen scale. The same id gives the same canvas (a later priority is ignored).
        ///     Higher <paramref name="priority" /> draws above and gets clicks first. Null when SideView is inactive or the id is
        ///     null or empty.
        /// </summary>
        public static RectTransform GetCanvas(string id, int priority)
        {
            if (!IsAvailable()) return null;
            if (string.IsNullOrEmpty(id))
            {
                if (!badIdLogged)
                {
                    badIdLogged = true;
                    Debug.LogWarning("[SideView] GetCanvas: the id is null or empty, no canvas");
                }

                return null;
            }

            return SideViewHost.Instance.Canvases.Get(id, priority);
        }

        /// <summary>Destroys the canvas of <paramref name="id" /> and everything under it. An unknown id does nothing.</summary>
        public static void ReleaseCanvas(string id)
        {
            if (!IsAvailable() || string.IsNullOrEmpty(id)) return;
            SideViewHost.Instance.Canvases.Release(id);
        }

        /// <summary>
        ///     True while the real mouse pointer is over SideView's window. False while SideView is inactive. While it is true
        ///     SideView holds an input lock (id "SideView", <c>ControlTypes.CAMERACONTROLS</c>) so the wheel and the right-drag
        ///     don't move KSP's cameras.
        /// </summary>
        public static bool IsPointerOnWindow()
        {
            if (!IsAvailable()) return false;
            try { return PointerLock.IsOnWindow(SideViewHost.Instance); }
            catch (Exception) { return false; }
        }

        /// <summary>
        ///     The real mouse pointer in the window's pixels, from its bottom-left corner. <c>Vector2.zero</c> when the pointer
        ///     is not over the window (or while SideView is inactive).
        /// </summary>
        public static Vector2 PointerPosition()
        {
            if (!IsAvailable()) return Vector2.zero;
            try { return PointerLock.PointerPosition(SideViewHost.Instance); }
            catch (Exception) { return Vector2.zero; }
        }

        /// <summary>
        ///     Converts a uGUI event position (for example <c>PointerEventData.position</c>; uGUI's positions already come
        ///     through SideView's pointer correction, so this does not correct again) to the window's pixels, from its
        ///     bottom-left corner. <c>Vector2.zero</c> when the position is not on SideView's window (or while SideView is
        ///     inactive). Not for <c>Input.mousePosition</c>: use <see cref="PointerPosition" /> for the real pointer.
        /// </summary>
        /// <param name="uguiEventPosition">A uGUI event position, e.g. <c>PointerEventData.position</c>.</param>
        public static Vector2 ToWindowPosition(Vector2 uguiEventPosition)
        {
            if (!IsAvailable()) return Vector2.zero;
            try { return PointerLock.ToWindowPosition(SideViewHost.Instance, uguiEventPosition); }
            catch (Exception) { return Vector2.zero; }
        }

        /// <summary>
        ///     While any id has asked to skip the pointer lock, SideView sets none (and removes the one it holds). Use it while a
        ///     mod needs the camera controls even over the window, e.g. a window that draws a 3D view. Ask again with
        ///     <c>skip = false</c> to release your id: always pair every <c>true</c> with a <c>false</c>. A null or empty id is
        ///     ignored. An id skipped while SideView is inactive is dropped, so call it once <see cref="IsAvailable" /> is true.
        /// </summary>
        public static void SetLockSkipped(string id, bool skip)
        {
            if (!IsAvailable()) return;
            PointerLock.SetSkipped(id, skip);
        }
    }
}

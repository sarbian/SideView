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
        ///     on the extra display, scaled by the UI scale. The same id gives the same canvas (a later priority is ignored).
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
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SideView
{
    /// <summary>
    ///     While the pointer is over SideView's window KSP's camera controls are locked (<see cref="LockMask" /> under
    ///     <see cref="LockId" />): otherwise the wheel and the right-drag over the extra window would move the main window's
    ///     camera (Spike 227). The lock is recomputed every <c>Update</c> from the pointer and the skip set; it is removed on
    ///     a scene change request, when the game loses the focus, and when this component is destroyed. Early in the script
    ///     order, so the lock is set before KSP's cameras read their input in <c>LateUpdate</c>.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    internal sealed class PointerLock : MonoBehaviour
    {
        /// <summary>The id of the input lock.</summary>
        public const string LockId = "SideView";

        /// <summary>What the lock stops: the cameras' wheel and right-drag (Spike 227, in the Space Center, flight and the VAB).</summary>
        public const ControlTypes LockMask = ControlTypes.CAMERACONTROLS;

        // a scene change that never reports back must not hold the lock off for ever
        const float SuppressSeconds = 30f;

        static readonly HashSet<string> skipped = new HashSet<string>();
        float suppressedUntil;
        bool errorLogged;

        // ---- the pointer, for the Api ----
        // Input.mousePosition is what KSP and the OS give: relative to the main window's client corner. It is corrected into the
        // primary monitor's frame (the one Display.RelativeMouseAt assumes) before it is mapped to a display.

        /// <summary>True when the real pointer is over SideView's window.</summary>
        public static bool IsOnWindow(SideViewHost host)
        {
            Vector3 v = Display.RelativeMouseAt(Corrected(host));
            return (int)v.z == host.DisplayIndex;
        }

        /// <summary>The real pointer in the window's pixels, bottom-up; zero when it is not over the window.</summary>
        public static Vector2 PointerPosition(SideViewHost host)
        {
            Vector3 v = Display.RelativeMouseAt(Corrected(host));
            return (int)v.z == host.DisplayIndex ? new Vector2(v.x, v.y) : Vector2.zero;
        }

        /// <summary>
        ///     A position in uGUI's event frame (already corrected: the input override of the uGUI module did it) in the window's
        ///     pixels, bottom-up; zero when it is not over the window. It is not corrected again.
        /// </summary>
        public static Vector2 ToWindowPosition(SideViewHost host, Vector2 eventPosition)
        {
            Vector3 v = Display.RelativeMouseAt(new Vector3(eventPosition.x, eventPosition.y, 0f));
            return (int)v.z == host.DisplayIndex ? new Vector2(v.x, v.y) : Vector2.zero;
        }

        static Vector3 Corrected(SideViewHost host)
        {
            Vector2 c = host.CorrectPointer(Input.mousePosition);
            return new Vector3(c.x, c.y, 0f);
        }

        // ---- the skip set ----

        /// <summary>While any id is in the set no lock is set, and an existing one is removed at the next <c>Update</c>.</summary>
        public static void SetSkipped(string id, bool skip)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (skip) skipped.Add(id);
            else skipped.Remove(id);
        }

        // ---- the lock ----
        void Awake()
        {
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnSceneReady);
        }

        void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnSceneReady);
            RemoveLock();
        }

        // the pointer is still over the window while the next scene loads: the lock stays off until KSP reports it ready (or 30 s)
        void OnSceneLoadRequested(GameScenes scene)
        {
            suppressedUntil = Time.realtimeSinceStartup + SuppressSeconds;
            RemoveLock();
        }

        // KSP fires it once, when the requested scene is ready (Unity's sceneLoaded also fires for intermediate scenes)
        void OnSceneReady(GameScenes scene) => suppressedUntil = 0f;

        // The lock is removed at the focus-loss event and recomputed from the pointer on the next frame, so it can come back
        // while the stale pointer is still over the window. It is deliberately not gated on the focus: clicking SideView's own
        // window makes it the foreground window, and it is not known whether Unity then reports the application as unfocused,
        // so a gate could drop the lock exactly when the pointer is on the window. A lock held while KSP is in the background
        // is harmless (KSP gets no input then), and the next real mouse move corrects it.
        void OnApplicationFocus(bool focus)
        {
            if (!focus) RemoveLock();
        }

        void OnDisable() => RemoveLock();

        void Update()
        {
            SideViewHost host = SideViewHost.Instance;
            bool want = false;
            try
            {
                want = host != null && host.Active && skipped.Count == 0 && Time.realtimeSinceStartup >= suppressedUntil && IsOnWindow(host);
            }
            catch (Exception e)
            {
                if (!errorLogged)
                {
                    errorLogged = true;
                    Debug.LogWarning("[SideView] pointer lock: " + e.Message);
                }
            }

            bool held = InputLockManager.lockStack.ContainsKey(LockId);
            if (want && !held) InputLockManager.SetControlLock(LockMask, LockId);
            else if (!want && held) RemoveLock();
        }

        static void RemoveLock()
        {
            if (InputLockManager.lockStack.ContainsKey(LockId)) InputLockManager.RemoveControlLock(LockId);
        }
    }
}

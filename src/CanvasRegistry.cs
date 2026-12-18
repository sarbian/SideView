using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace SideView
{
    /// <summary>
    ///     One overlay canvas per mod id on the extra display, all under one <c>DontDestroyOnLoad</c> root. Every canvas is a
    ///     root canvas (the root object has no Canvas), ScreenSpaceOverlay with <c>targetDisplay</c> = the extra display, a
    ///     ConstantPixelSize <see cref="CanvasScaler" /> at <c>GameSettings.UI_SCALE</c> times SideView's screen scale
    ///     (<see cref="Settings.ScreenScale" />), and a <see cref="GraphicRaycaster" />. Main thread only (it is called from
    ///     mods' Unity code).
    /// </summary>
    internal sealed class CanvasRegistry
    {
        /// <summary>
        ///     Sorting orders: <c>BaseOrder + priority * PriorityStep + tie</c>. The tie-break is one more than the highest one of
        ///     the live canvases of the same priority (0 when there is none), capped below <see cref="PriorityStep" />: equal
        ///     priorities sort in request order, and releasing and requesting again never pushes a canvas into the next priority's
        ///     range. Overlay canvases of display 1 only compete with each other, so the base just keeps clear of 0 and of KSP's own
        ///     overlay canvases that the main screen's tooltips and dialogs use.
        /// </summary>
        internal const int BaseOrder = 1000;

        internal const int PriorityStep = 10;

        class Entry
        {
            public Canvas Canvas;
            public int Priority;
            public int Tie;
            public float Scale; // the factor SideView last set on this canvas's scaler
        }

        readonly int display;
        readonly System.Func<float> screenScale;
        readonly GameObject root;
        readonly Dictionary<string, Entry> canvases = new Dictionary<string, Entry>();
        float appliedScale = -1f;

        /// <param name="screenScale">The screen scale, read each frame (the live setting, so a saved change applies at once).</param>
        internal CanvasRegistry(int display, System.Func<float> screenScale)
        {
            this.display = display;
            this.screenScale = screenScale;
            root = new GameObject("SideView.Canvases");
            Object.DontDestroyOnLoad(root);
        }

        internal int Count => canvases.Count;

        internal RectTransform Get(string id, int priority)
        {
            if (canvases.TryGetValue(id, out Entry existing))
            {
                if (existing.Canvas != null) return (RectTransform)existing.Canvas.transform;
                canvases.Remove(id); // destroyed behind our back
            }

            int tie = 0;
            foreach (Entry e in canvases.Values)
                if (e.Canvas != null && e.Priority == priority && e.Tie + 1 > tie) tie = e.Tie + 1;
            tie = Mathf.Min(tie, PriorityStep - 1);

            var go = new GameObject("SideView.Canvas." + id);
            go.layer = 5; // UI
            go.transform.SetParent(root.transform, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.targetDisplay = display;
            canvas.sortingOrder = Mathf.Clamp(BaseOrder + priority * PriorityStep + tie, short.MinValue, short.MaxValue);
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            float scale = Scale();
            scaler.scaleFactor = scale;
            go.AddComponent<GraphicRaycaster>();
            canvases[id] = new Entry { Canvas = canvas, Priority = priority, Tie = tie, Scale = scale };
            Debug.Log($"[SideView] canvas '{id}' created on display {display}, priority {priority}, sorting order {canvas.sortingOrder}");
            return (RectTransform)go.transform;
        }

        internal void Release(string id)
        {
            if (!canvases.TryGetValue(id, out Entry entry)) return;
            canvases.Remove(id);
            if (entry.Canvas != null) Object.Destroy(entry.Canvas.gameObject);
            Debug.Log($"[SideView] canvas '{id}' released");
        }

        /// <summary>
        ///     Follows <c>GameSettings.UI_SCALE</c> and the screen scale when the player changes either. A canvas whose scaler
        ///     is gone, or whose scale factor is no longer the one SideView set (the mod chose its own), is left alone.
        /// </summary>
        internal void RefreshScale()
        {
            float scale = Scale();
            if (Mathf.Approximately(scale, appliedScale)) return;
            foreach (Entry entry in canvases.Values)
            {
                if (entry.Canvas == null) continue;
                var scaler = entry.Canvas.GetComponent<CanvasScaler>();
                if (scaler == null || !Mathf.Approximately(scaler.scaleFactor, entry.Scale)) continue;
                scaler.scaleFactor = scale;
                entry.Scale = scale;
            }

            appliedScale = scale;
        }

        float Scale()
        {
            float s = GameSettings.UI_SCALE;
            if (!(s > 0.01f)) s = 1f; // not loaded yet, or nonsense
            return s * Settings.Clamp(screenScale != null ? screenScale() : 1f);
        }
    }
}

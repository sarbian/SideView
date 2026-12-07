using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace SideView
{
    /// <summary>
    ///     One overlay canvas per mod id on the extra display, all under one <c>DontDestroyOnLoad</c> root. Every canvas is a
    ///     root canvas (the root object has no Canvas), ScreenSpaceOverlay with <c>targetDisplay</c> = the extra display, a
    ///     ConstantPixelSize <see cref="CanvasScaler" /> following <c>GameSettings.UI_SCALE</c>, and a
    ///     <see cref="GraphicRaycaster" />. Main thread only (it is called from mods' Unity code).
    /// </summary>
    internal sealed class CanvasRegistry
    {
        /// <summary>
        ///     Sorting orders: <c>BaseOrder + priority * PriorityStep + request index</c> (the index counts every canvas made
        ///     since start, so equal priorities sort in request order and a mod can use up to 9 later requests before it reaches
        ///     the next priority's range). Overlay canvases of display 1 only compete with each other, so the base just keeps
        ///     clear of 0 and of KSP's own overlay canvases that the main screen's tooltips and dialogs use.
        /// </summary>
        internal const int BaseOrder = 1000;

        internal const int PriorityStep = 10;

        readonly int display;
        readonly GameObject root;
        readonly Dictionary<string, Canvas> canvases = new Dictionary<string, Canvas>();
        int requests;
        float appliedScale = -1f;

        internal CanvasRegistry(int display)
        {
            this.display = display;
            root = new GameObject("SideView.Canvases");
            Object.DontDestroyOnLoad(root);
        }

        internal int Count => canvases.Count;

        internal RectTransform Get(string id, int priority)
        {
            if (canvases.TryGetValue(id, out Canvas existing))
            {
                if (existing != null) return (RectTransform)existing.transform;
                canvases.Remove(id); // destroyed behind our back
            }

            var go = new GameObject("SideView.Canvas." + id);
            go.layer = 5; // UI
            go.transform.SetParent(root.transform, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.targetDisplay = display;
            canvas.sortingOrder = Mathf.Clamp(BaseOrder + priority * PriorityStep + requests, short.MinValue, short.MaxValue);
            requests++;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = Scale();
            go.AddComponent<GraphicRaycaster>();
            canvases[id] = canvas;
            Debug.Log($"[SideView] canvas '{id}' created on display {display}, priority {priority}, sorting order {canvas.sortingOrder}");
            return (RectTransform)go.transform;
        }

        internal void Release(string id)
        {
            if (!canvases.TryGetValue(id, out Canvas canvas)) return;
            canvases.Remove(id);
            if (canvas != null) Object.Destroy(canvas.gameObject);
            Debug.Log($"[SideView] canvas '{id}' released");
        }

        /// <summary>Follows <c>GameSettings.UI_SCALE</c> when the player changes it.</summary>
        internal void RefreshScale()
        {
            float scale = Scale();
            if (Mathf.Approximately(scale, appliedScale)) return;
            foreach (Canvas canvas in canvases.Values)
                if (canvas != null)
                    canvas.GetComponent<CanvasScaler>().scaleFactor = scale;
            appliedScale = scale;
        }

        float Scale()
        {
            float s = GameSettings.UI_SCALE;
            if (!(s > 0.01f)) s = 1f; // not loaded yet, or nonsense
            appliedScale = s;
            return s;
        }
    }
}

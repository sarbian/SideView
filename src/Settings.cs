using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SideView
{
    /// <summary>
    ///     SideView's settings, kept in <c>GameData/SideView/PluginData/settings.cfg</c>: a <c>SideView</c> node with
    ///     <c>enabled</c>, <c>monitor</c> (Unity display index), <c>width</c>, <c>height</c>, <c>x</c>, <c>y</c> (pixels, x and y
    ///     from that monitor's origin), <c>clearColor</c> (<c>r,g,b</c> or <c>r,g,b,a</c>, 0 to 1) and <c>screenScale</c> (the
    ///     multiplier on KSP's UI scale for the mods' canvases, <see cref="MinScreenScale" /> to <see cref="MaxScreenScale" />).
    ///     A file with the keys at its top level is read too. A missing key keeps its default; a bad value falls back to the
    ///     default, and a screen scale out of range is clamped into it, each with one <c>[SideView]</c> warning (also kept in
    ///     <see cref="Warnings" />).
    /// </summary>
    internal sealed class Settings
    {
        const string NodeName = "SideView";

        public const float MinScreenScale = 0.5f, MaxScreenScale = 4f;

        /// <summary>Whether SideView opens its window at all.</summary>
        public bool Enabled = true;

        /// <summary>Unity display index of the monitor to use: 1 is the first extra one.</summary>
        public int Monitor = 1;

        /// <summary>Window size in pixels. 0 means the whole monitor: <see cref="ClampToMonitor" /> resolves it.</summary>
        public int Width, Height;

        /// <summary>Window position in pixels, from the chosen monitor's origin.</summary>
        public int X, Y;

        public Color ClearColor = Color.black;

        /// <summary>
        ///     The scale of this monitor, on top of KSP's: every canvas SideView lends gets <c>GameSettings.UI_SCALE</c> times
        ///     this. Read live by <see cref="CanvasRegistry" />, so a change takes effect without a restart.
        /// </summary>
        public float ScreenScale = 1f;

        /// <summary>What was wrong in the file, one entry per bad value.</summary>
        public readonly List<string> Warnings = new List<string>();

        public static string FilePath => Path.Combine(KSPUtil.ApplicationRootPath, "GameData/SideView/PluginData/settings.cfg");

        /// <summary>Reads the file. On the first run (no file) writes the defaults.</summary>
        public static Settings Load()
        {
            var s = new Settings();
            string path = FilePath;
            if (!File.Exists(path))
            {
                s.Save();
                return s;
            }

            ConfigNode root = null;
            try { root = ConfigNode.Load(path); }
            catch (Exception e) { s.Warn($"{path} can't be read ({e.Message}), using the defaults"); }

            if (root == null)
            {
                if (s.Warnings.Count == 0) s.Warn($"{path} can't be read, using the defaults");
                return s;
            }

            ConfigNode node = root.HasNode(NodeName) ? root.GetNode(NodeName) : root;
            s.Enabled = s.ReadBool(node, "enabled", s.Enabled);
            s.Monitor = s.ReadInt(node, "monitor", s.Monitor, int.MinValue);
            s.Width = s.ReadInt(node, "width", s.Width, 0);
            s.Height = s.ReadInt(node, "height", s.Height, 0);
            s.X = s.ReadInt(node, "x", s.X, 0);
            s.Y = s.ReadInt(node, "y", s.Y, 0);
            s.ClearColor = s.ReadColor(node, "clearColor", s.ClearColor);
            s.ScreenScale = s.ReadScale(node, "screenScale", s.ScreenScale);
            return s;
        }

        /// <summary>Writes the current values, creating the folder.</summary>
        public void Save()
        {
            try
            {
                var root = new ConfigNode();
                ConfigNode n = root.AddNode(NodeName);
                n.AddValue("enabled", Enabled ? "true" : "false");
                n.AddValue("monitor", Monitor.ToString(CultureInfo.InvariantCulture));
                n.AddValue("width", Width.ToString(CultureInfo.InvariantCulture));
                n.AddValue("height", Height.ToString(CultureInfo.InvariantCulture));
                n.AddValue("x", X.ToString(CultureInfo.InvariantCulture));
                n.AddValue("y", Y.ToString(CultureInfo.InvariantCulture));
                n.AddValue("clearColor", ColorText(ClearColor));
                n.AddValue("screenScale", ScaleText(ScreenScale));
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                root.Save(FilePath, "SideView settings: width and height 0 mean the whole monitor; x and y are from the monitor's origin; clearColor is r,g,b,a (0 to 1); screenScale multiplies KSP's UI scale on this monitor (0.5 to 4)");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SideView] settings can't be saved: {e.Message}");
            }
        }

        /// <summary>
        ///     Puts the window inside a monitor of the given size: a size of 0 or larger than the monitor becomes the monitor's
        ///     size, a position below 0 becomes 0, and a window running past the far edge moves back inside. (A window moved onto
        ///     another monitor loses its mouse routing, Spike 227.)
        /// </summary>
        public void ClampToMonitor(int monitorWidth, int monitorHeight)
        {
            Clamp(ref Width, ref Height, ref X, ref Y, monitorWidth, monitorHeight);
        }

        /// <summary>
        ///     The part of the clamp that needs no monitor: size and position never below 0, the lowest value <see cref="Load" />
        ///     accepts (a size of 0 means the whole monitor).
        /// </summary>
        public void NonNegative()
        {
            Width = Math.Max(0, Width);
            Height = Math.Max(0, Height);
            X = Math.Max(0, X);
            Y = Math.Max(0, Y);
        }

        public static void Clamp(ref int width, ref int height, ref int x, ref int y, int monitorWidth, int monitorHeight)
        {
            if (width <= 0 || width > monitorWidth) width = monitorWidth;
            if (height <= 0 || height > monitorHeight) height = monitorHeight;
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (x + width > monitorWidth) x = monitorWidth - width;
            if (y + height > monitorHeight) y = monitorHeight - height;
        }

        /// <summary>The screen scale kept within <see cref="MinScreenScale" /> to <see cref="MaxScreenScale" /> (NaN gives 1).</summary>
        public static float Clamp(float screenScale) =>
            float.IsNaN(screenScale) ? 1f : Mathf.Clamp(screenScale, MinScreenScale, MaxScreenScale);

        public static string ScaleText(float scale) => scale.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>
        ///     The screen scale clamped and rounded to 3 decimals, as <see cref="ScaleText" /> writes it: the value used live is the
        ///     one the file gives back after a restart.
        /// </summary>
        public static float StoredScale(float screenScale) => (float)Math.Round(Clamp(screenScale), 3, MidpointRounding.AwayFromZero);

        static string ColorText(Color c) =>
            string.Join(",", new[] { c.r, c.g, c.b, c.a }.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)));

        void Warn(string message)
        {
            Warnings.Add(message);
            Debug.LogWarning("[SideView] " + message);
        }

        void BadValue(string key, string text, string fallback) =>
            Warn($"settings.cfg: bad value '{text}' for '{key}', using {fallback}");

        bool ReadBool(ConfigNode node, string key, bool def)
        {
            string text = node.GetValue(key);
            if (text == null) return def;
            if (bool.TryParse(text.Trim(), out bool v)) return v;
            BadValue(key, text, def ? "true" : "false");
            return def;
        }

        int ReadInt(ConfigNode node, string key, int def, int min)
        {
            string text = node.GetValue(key);
            if (text == null) return def;
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= min) return v;
            BadValue(key, text, def.ToString(CultureInfo.InvariantCulture));
            return def;
        }

        // a number out of range is clamped into it (with a warning), anything else keeps the default
        float ReadScale(ConfigNode node, string key, float def)
        {
            string text = node.GetValue(key);
            if (text == null) return def;
            if (float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && !float.IsNaN(v) && !float.IsInfinity(v))
            {
                float clamped = StoredScale(v);
                if (Clamp(v) != v) Warn($"settings.cfg: '{key}' {text} is out of range, using {ScaleText(clamped)} ({ScaleText(MinScreenScale)} to {ScaleText(MaxScreenScale)})");
                return clamped;
            }

            BadValue(key, text, ScaleText(def));
            return def;
        }

        Color ReadColor(ConfigNode node, string key, Color def)
        {
            string text = node.GetValue(key);
            if (text == null) return def;
            string[] parts = text.Split(',');
            if (parts.Length == 3 || parts.Length == 4)
            {
                var v = new float[] { 0, 0, 0, 1 };
                bool ok = true;
                for (int i = 0; i < parts.Length && ok; i++)
                    ok = float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) && v[i] >= 0f && v[i] <= 1f;
                if (ok) return new Color(v[0], v[1], v[2], v[3]);
            }

            BadValue(key, text, ColorText(def));
            return def;
        }
    }
}

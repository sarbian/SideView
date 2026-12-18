using System;
using System.Globalization;
using TMPro;
using UnityEngine;

namespace SideView
{
    /// <summary>
    ///     SideView's settings window: a stock <c>PopupDialog</c> (<c>MultiOptionDialog</c> + <c>DialogGUI</c>) named
    ///     <c>SideViewSettings</c>, opened by <see cref="SideViewButtons" />. It edits a draft: Enabled and the monitor only
    ///     change the saved settings (Save) and take effect at the next start, since <c>Display.Activate()</c> can't be undone.
    ///     Apply moves and sizes the open window through <see cref="SideViewHost.ApplyWindow" /> (which clamps it into its
    ///     monitor with <see cref="Settings.Clamp" />) and shows the clamped values back. Apply also sets the screen scale
    ///     (clamped to 0.5 to 4), which the mods' canvases follow at once. Save applies the fields first, then writes
    ///     <c>settings.cfg</c>.
    /// </summary>
    internal static class SettingsDialog
    {
        public const string DialogName = "SideViewSettings";

        static PopupDialog dialog;
        static bool enabled;
        static int monitor;
        static string status = "";
        static readonly DialogGUITextInput[] inputs = new DialogGUITextInput[4]; // width, height, x, y
        static readonly string[] inputNames = { "SideViewWidth", "SideViewHeight", "SideViewX", "SideViewY" };
        static DialogGUITextInput scaleInput; // SideViewScreenScale

        /// <summary>The open dialog, null while closed.</summary>
        public static PopupDialog Dialog => dialog;

        /// <summary>Called when the dialog goes away (Close, or a scene change).</summary>
        public static event Action Dismissed;

        /// <summary>
        ///     Empty while the draft's Enabled and monitor are what is running, else the line that says the change waits for the
        ///     next start.
        /// </summary>
        public static string RestartNote
        {
            get
            {
                SideViewHost host = SideViewHost.Instance;
                if (host == null || (enabled == host.StartEnabled && monitor == host.StartMonitor)) return "";
                return $"Changed: takes effect at the next start (now: {(host.StartEnabled ? "enabled" : "disabled")}, display {host.StartMonitor}).";
            }
        }

        /// <summary>
        ///     Empty while the pointer is corrected from the main window's client rect (the normal path); while SideView can't read
        ///     that window and keeps it borderless fullscreen instead, the line that says so and why.
        /// </summary>
        public static string FallbackNote
        {
            get
            {
                SideViewHost host = SideViewHost.Instance;
                if (host == null || !host.MainWindowFallbackActive) return "";
                return $"SideView can't map the pointer on KSP's main window ({host.OffsetFailReason ?? "unknown"}): SideView keeps it borderless fullscreen on display 0.";
            }
        }

        /// <summary>The monitor in the draft (what Save would write).</summary>
        public static int DraftMonitor => monitor;

        /// <summary>Picks the monitor for the next start. Only the draft changes: nothing is activated or moved.</summary>
        public static void SelectMonitor(int index)
        {
            if (index >= 1) monitor = index;
        }

        public static void Open()
        {
            SideViewHost host = SideViewHost.Instance;
            if (host == null)
            {
                Debug.LogWarning("[SideView] settings window: SideView's host is not running");
                SideViewButtons.LauncherButton?.SetFalse(false); // no dialog: the launcher button must not stay pressed
                return;
            }

            if (dialog != null && dialog.gameObject.activeInHierarchy) return;
            Settings s = host.Settings;
            enabled = s.Enabled;
            monitor = s.Monitor;
            status = "";

            // the fallback line is only there while the fallback is in use (SideView then keeps KSP's main window borderless fullscreen)
            var fallbackRow = new DialogGUILabel(() => FallbackNote, 380f, 48f);
            fallbackRow.OptionEnabledCondition = () => !string.IsNullOrEmpty(FallbackNote);
            var enabledRow = new DialogGUIToggle(() => enabled, "Enabled", b => enabled = b, 380f, 24f);
            var rows = new System.Collections.Generic.List<DialogGUIBase>
            {
                new DialogGUILabel(() => host.Active ? $"Window open on display {host.DisplayIndex}." : $"Not open: {host.InactiveReason ?? "-"}", 380f, 36f),
                fallbackRow,
                enabledRow,
                new DialogGUILabel("Monitor (Unity display):", 380f, 22f)
            };
            monitorToggles.Clear();
            monitorIndexes.Clear();
            Display[] displays = Display.displays;
            if (displays.Length > 0)
                rows.Add(new DialogGUILabel($"Display 0: {displays[0].systemWidth}x{displays[0].systemHeight} (KSP's own window)", 380f, 22f));
            for (int i = 1; i < displays.Length; i++)
                rows.Add(MonitorToggle(i, $"Display {i}: {displays[i].systemWidth}x{displays[i].systemHeight}"));
            if (monitor < 1 || monitor >= displays.Length) rows.Add(MonitorToggle(monitor, $"Display {monitor}: not connected"));

            inputs[0] = Input(s.Width);
            inputs[1] = Input(s.Height);
            inputs[2] = Input(s.X);
            inputs[3] = Input(s.Y);
            rows.Add(new DialogGUIHorizontalLayout(TextAnchor.MiddleLeft, new DialogGUILabel("Width x height (0 = monitor)", 200f, 24f), inputs[0], inputs[1]));
            rows.Add(new DialogGUIHorizontalLayout(TextAnchor.MiddleLeft, new DialogGUILabel("Position x, y (from the corner)", 200f, 24f), inputs[2], inputs[3]));
            scaleInput = new DialogGUITextInput(Settings.ScaleText(s.ScreenScale), false, 6, text => text, 90f, 24f);
            rows.Add(new DialogGUIHorizontalLayout(TextAnchor.MiddleLeft, new DialogGUILabel("Screen scale (x KSP's UI scale)", 200f, 24f), scaleInput));
            rows.Add(new DialogGUILabel("The monitor and Enabled take effect at the next start. The window is kept inside the chosen monitor (its position is relative to it). The screen scale (0.5 to 4) applies at once to every mod's window here.", 380f, 64f));
            rows.Add(new DialogGUILabel(() => RestartNote, 380f, 36f));
            rows.Add(new DialogGUILabel(() => status, 380f, 48f));

            var apply = new DialogGUIButton("Apply", Apply, false);
            var save = new DialogGUIButton("Save", Save, false);
            var close = new DialogGUIButton("Close", () => { }, true);
            rows.Add(new DialogGUIHorizontalLayout(TextAnchor.MiddleCenter, apply, save, close));

            var multi = new MultiOptionDialog(DialogName, "", "SideView", UISkinManager.defaultSkin, 400f, new DialogGUIVerticalLayout(rows.ToArray()));
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), multi, false, UISkinManager.defaultSkin, false);
            PopupDialog spawned = dialog;
            // Escape and the scene change dismiss it too: PopupDialog.OnDismiss only runs for Escape, onDestroy for all of them
            dialog.onDestroy.AddListener(() =>
            {
                if (dialog == spawned) dialog = null;
                Dismissed?.Invoke();
            });
            for (int i = 0; i < monitorToggles.Count; i++)
                Name(monitorToggles[i], "SideViewMonitor" + monitorIndexes[i]);

            for (int i = 0; i < inputs.Length; i++)
                if (inputs[i].uiItem != null) inputs[i].uiItem.name = inputNames[i];
            Name(scaleInput, "SideViewScreenScale");
            Name(apply, "SideViewApply");
            Name(save, "SideViewSave");
            Name(close, "SideViewClose");
            Name(enabledRow, "SideViewEnabled");
            Name(fallbackRow, "SideViewFallbackNote");
            Name(rows[rows.Count - 3], "SideViewRestartNote");
            Name(rows[rows.Count - 4], "SideViewNote");
        }

        public static void Close()
        {
            if (dialog == null) return;
            PopupDialog closing = dialog;
            dialog = null;
            closing.Dismiss();
        }

        static void Name(DialogGUIBase item, string name)
        {
            if (item.uiItem != null) item.uiItem.name = name;
        }

        static readonly System.Collections.Generic.List<DialogGUIToggleButton> monitorToggles = new System.Collections.Generic.List<DialogGUIToggleButton>();
        static readonly System.Collections.Generic.List<int> monitorIndexes = new System.Collections.Generic.List<int>();

        static DialogGUIBase MonitorToggle(int index, string label)
        {
            var toggle = new DialogGUIToggleButton(() => monitor == index, label, b => { if (b) monitor = index; }, 380f, 24f);
            monitorToggles.Add(toggle);
            monitorIndexes.Add(index);
            return toggle;
        }

        static DialogGUITextInput Input(int value) => new DialogGUITextInput(value.ToString(CultureInfo.InvariantCulture), false, 7, text => text, 90f, 24f);

        static string FieldText(int i) => inputs[i]?.uiItem != null ? inputs[i].uiItem.GetComponent<TMP_InputField>()?.text : null;

        static void SetField(int i, int value)
        {
            TMP_InputField field = inputs[i]?.uiItem != null ? inputs[i].uiItem.GetComponent<TMP_InputField>() : null;
            if (field != null) field.text = value.ToString(CultureInfo.InvariantCulture);
        }

        // an empty or bad field keeps the current value, and the status line says so
        static int ReadField(int i, int current, string name, ref string problem)
        {
            string text = FieldText(i);
            if (text != null && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) return v;
            problem += $"{name} '{text}' is not a number, kept {current}. ";
            return current;
        }

        /// <summary>Moves and sizes the open window from the fields, clamped into its monitor, and shows the clamped values.</summary>
        public static void Apply()
        {
            SideViewHost host = SideViewHost.Instance;
            if (host == null) return;
            Settings s = host.Settings;
            string problem = "";
            int w = ReadField(0, s.Width, "Width", ref problem);
            int h = ReadField(1, s.Height, "Height", ref problem);
            int x = ReadField(2, s.X, "X", ref problem);
            int y = ReadField(3, s.Y, "Y", ref problem);

            bool applied = true;
            if (host.Active)
                applied = host.ApplyWindow(w, h, x, y);
            else
            {
                // no window to move: the settings get the same clamp, against the chosen monitor if it exists
                s.Width = w;
                s.Height = h;
                s.X = x;
                s.Y = y;
                if (monitor >= 1 && monitor < Display.displays.Length && Display.displays[monitor].systemWidth > 0 && Display.displays[monitor].systemHeight > 0)
                    s.ClampToMonitor(Display.displays[monitor].systemWidth, Display.displays[monitor].systemHeight);
                else
                    s.NonNegative(); // no monitor size to clamp to: still never write what Settings.Load rejects
            }

            SetField(0, s.Width);
            SetField(1, s.Height);
            SetField(2, s.X);
            SetField(3, s.Y);

            // the screen scale: CanvasRegistry reads it every frame, so the mods' canvases follow it from the next frame
            s.ScreenScale = ReadScale(s.ScreenScale, ref problem);
            TMP_InputField scaleField = ScaleField();
            if (scaleField != null) scaleField.text = Settings.ScaleText(s.ScreenScale);

            status = problem + (host.Active && !applied ? "Nothing changed: the display reports no size." : host.Active ? $"Applied: {s.Width}x{s.Height} at {s.X},{s.Y}." : $"Window not open: {s.Width}x{s.Height} at {s.X},{s.Y} kept for the next start.")
                     + $" Screen scale {Settings.ScaleText(s.ScreenScale)}.";
        }

        static TMP_InputField ScaleField() => scaleInput?.uiItem != null ? scaleInput.uiItem.GetComponent<TMP_InputField>() : null;

        // like ReadField: an empty or bad field keeps the current scale; a number is clamped into 0.5 to 4 and rounded to 3 decimals
        static float ReadScale(float current, ref string problem)
        {
            string text = ScaleField()?.text;
            if (text != null && float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && !float.IsNaN(v) && !float.IsInfinity(v))
                return Settings.StoredScale(v);
            problem += $"Screen scale '{text}' is not a number, kept {Settings.ScaleText(current)}. ";
            return current;
        }

        /// <summary>Applies the fields, then writes Enabled, the monitor, the window and the screen scale to <c>settings.cfg</c>.</summary>
        public static void Save()
        {
            SideViewHost host = SideViewHost.Instance;
            if (host == null) return;
            if (host.SettingsReadTimestamp == 0)
            {
                // the settings were never read (not Windows): saving would replace the user's file with defaults
                status = "Settings were not loaded on this platform: not saved, settings.cfg is left as it is.";
                return;
            }

            Apply();
            Settings s = host.Settings;
            s.Enabled = enabled;
            s.Monitor = monitor;
            s.Save();
            status += " Saved.";
        }
    }
}

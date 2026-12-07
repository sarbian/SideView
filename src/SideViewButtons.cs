using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.UI;

namespace SideView
{
    /// <summary>
    ///     The buttons that open <see cref="SettingsDialog" />: a small "SideView" button in the main menu's top-right corner (the
    ///     stock menu keeps its buttons on the left and the bottom, and has no Application Launcher), and an Application Launcher
    ///     button in the Space Center and in flight. Both exist whether or not the extra window is open, so a disabled SideView
    ///     can be switched back on.
    /// </summary>
    internal static class SideViewButtons
    {
        /// <summary>The launcher button of the current scene, null in the main menu and between scenes.</summary>
        public static ApplicationLauncherButton LauncherButton { get; internal set; }

        /// <summary>The main menu's button, null outside the main menu.</summary>
        public static Button MenuButton { get; internal set; }

        /// <summary>A 38x38 icon made in code: a monitor with a stand on a dark tile.</summary>
        public static Texture2D MakeIcon()
        {
            const int n = 38;
            var pixels = new Color32[n * n];
            var back = new Color32(40, 44, 52, 255);
            var frame = new Color32(220, 225, 235, 255);
            var screen = new Color32(70, 130, 200, 255);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = back;
            for (int y = 11; y <= 29; y++)
                for (int x = 6; x <= 31; x++)
                    pixels[y * n + x] = x < 8 || x > 29 || y < 13 || y > 27 ? frame : screen;
            for (int y = 7; y <= 10; y++)
                for (int x = 15; x <= 22; x++)
                    pixels[y * n + x] = frame; // stand
            for (int x = 11; x <= 26; x++) pixels[6 * n + x] = frame; // foot
            var tex = new Texture2D(n, n, TextureFormat.ARGB32, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }
    }

    /// <summary>The main menu's button, a screen-space overlay canvas of its own on the main display.</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, false)]
    public sealed class SideViewMenuButton : MonoBehaviour
    {
        GameObject canvasObject;

        void Start()
        {
            canvasObject = new GameObject("SideViewMenuButtonCanvas");
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            canvasObject.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            canvasObject.AddComponent<GraphicRaycaster>();

            var buttonObject = new GameObject("SideViewSettingsButton", typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = (RectTransform)buttonObject.transform;
            rt.SetParent(canvasObject.transform, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1, 1);
            rt.anchoredPosition = new Vector2(-12, -12);
            rt.sizeDelta = new Vector2(110, 28);
            var image = buttonObject.GetComponent<Image>();
            image.color = new Color(0.16f, 0.17f, 0.2f, 0.92f);
            var button = buttonObject.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(SettingsDialog.Open);

            var labelObject = new GameObject("Label", typeof(RectTransform), typeof(Text));
            var lrt = (RectTransform)labelObject.transform;
            lrt.SetParent(rt, false);
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = lrt.offsetMax = Vector2.zero;
            var text = labelObject.GetComponent<Text>();
            text.text = "SideView";
            text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            text.fontSize = 15;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(0.9f, 0.92f, 0.96f);
            text.raycastTarget = false;
            SideViewButtons.MenuButton = button;
        }

        void OnDestroy()
        {
            SideViewButtons.MenuButton = null;
            if (canvasObject != null) Destroy(canvasObject);
        }
    }

    /// <summary>The Application Launcher button: added when the launcher is ready, removed when it goes or the scene changes.</summary>
    public abstract class SideViewLauncherButton : MonoBehaviour
    {
        ApplicationLauncherButton button;
        Texture2D icon;

        void Start()
        {
            GameEvents.onGUIApplicationLauncherReady.Add(OnReady);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(Remove);
            if (ApplicationLauncher.Ready) OnReady();
        }

        void OnReady()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            if (icon == null) icon = SideViewButtons.MakeIcon();
            button = ApplicationLauncher.Instance.AddModApplication(SettingsDialog.Open, SettingsDialog.Close, Nothing, Nothing, Nothing, Nothing,
                ApplicationLauncher.AppScenes.SPACECENTER | ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW, icon);
            SideViewButtons.LauncherButton = button;
            SettingsDialog.Dismissed += OnDialogGone;
        }

        static void Nothing() { }

        // the dialog was closed from its own Close button or by Escape: the launcher button pops back up
        void OnDialogGone()
        {
            if (button != null) button.SetFalse(false);
        }

        void Remove()
        {
            SettingsDialog.Dismissed -= OnDialogGone;
            if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
            if (SideViewButtons.LauncherButton == button) SideViewButtons.LauncherButton = null;
            button = null;
        }

        void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(OnReady);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(Remove);
            Remove();
            if (icon != null) Destroy(icon);
        }
    }

    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public sealed class SideViewSpaceCenterButton : SideViewLauncherButton { }

    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class SideViewFlightButton : SideViewLauncherButton { }
}

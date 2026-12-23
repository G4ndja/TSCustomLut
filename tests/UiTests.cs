using System;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using TSCustomLut;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Runs IMGUI without a window: sends events to a picture and saves what it draws.</summary>
internal sealed class UiRig : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Assembly Gui = typeof(GUI).Assembly;
    private static readonly MethodInfo Begin = typeof(GUIUtility).GetMethod("BeginContainer", Hidden), End = typeof(GUIUtility).GetMethod("EndContainer", Hidden),
        ResetState = typeof(GUIUtility).GetMethod("ResetGlobalState", Hidden),
        BeginLayout = typeof(GUILayoutUtility).GetMethod("BeginContainer", Hidden),
        PushClip = Gui.GetType("UnityEngine.GUIClip").GetMethod("Internal_Push", Hidden),
        PopClip = Gui.GetType("UnityEngine.GUIClip").GetMethod("Internal_Pop", Hidden),
        BeginWindows = typeof(GUI).GetMethod("BeginWindows", Hidden), EndWindows = typeof(GUI).GetMethod("EndWindows", Hidden);

    private readonly object _state = Activator.CreateInstance(Gui.GetType("UnityEngine.ObjectGUIState"), true);
    private readonly object _layout = Activator.CreateInstance(Gui.GetType("UnityEngine.GUILayoutUtility+LayoutCache"),
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new object[] { -1 }, null);
    private readonly RenderTexture _target;
    private readonly Action _draw;
    private Vector2 _delta;
    public readonly int Width, Height;
    public Texture Backdrop;
    public Vector2 Mouse = new Vector2(-50, -50);
    public bool RealWindows;        // for code that calls GUI.Window

    public UiRig(int width, int height, Action draw)
    {
        Width = width;
        Height = height;
        _draw = draw;
        _target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        _target.Create();
    }

    public void Send(EventType type, int button = 0, int clicks = 1, float wheel = 0f, bool shift = false, KeyCode key = KeyCode.None)
    {
        var active = RenderTexture.active;
        RenderTexture.active = _target;
        GL.PushMatrix();
        GL.LoadPixelMatrix(0, Width, Height, 0);
        bool srgb = GL.sRGBWrite;
        GL.sRGBWrite = false;       // like the screen of the game
        var input = new Event
        {
                type = type, mousePosition = Mouse, button = button, clickCount = clicks, delta = wheel != 0f ? new Vector2(0, wheel) : _delta, keyCode = key,
                modifiers = shift ? EventModifiers.Shift : EventModifiers.None
        };
        Begin.Invoke(null, new[] { _state });
        try
        {
            Event.current = input;
            BeginLayout.Invoke(null, new[] { _layout });
            ResetState.Invoke(null, null);
            // Without a real window IMGUI takes the mouse to be at 0, 0. So the coordinates move, and drawing moves back.
            PushClip.Invoke(null, new object[] { new Rect(-Mouse.x, -Mouse.y, Width, Height), Vector2.zero, -Mouse, false });
            if (type == EventType.Repaint)
            {
                GL.Clear(true, true, new Color(0.25f, 0.27f, 0.22f));
                if (Backdrop != null) GUI.DrawTexture(new Rect(0, 0, Width, Height), Backdrop, ScaleMode.ScaleAndCrop);
            }
            if (RealWindows) BeginWindows.Invoke(null, new object[] { 0, 4711 });
            _draw();
            if (RealWindows) EndWindows.Invoke(null, null);
            PopClip.Invoke(null, null);
        }
        finally
        {
            End.Invoke(null, null);
            GL.sRGBWrite = srgb;
            GL.PopMatrix();
            RenderTexture.active = active;
        }
    }

    public void Frames(int count)
    {
        for (int i = 0; i < count; ++i)
        {
            Send(EventType.Layout);
            Send(EventType.Repaint);
        }
    }

    public void Move(float x, float y) => Mouse = new Vector2(x, y);
    public void Down(float x, float y, int button = 0, int clicks = 1) { Move(x, y); Frames(1); Send(EventType.MouseDown, button, clicks); Frames(1); }
    public void Drag(float x, float y, bool shift = false)
    {
        _delta = new Vector2(x, y) - Mouse;
        Move(x, y);
        Send(EventType.MouseDrag, shift: shift);
        _delta = Vector2.zero;
        Frames(1);
    }

    public void Up() { Send(EventType.MouseUp); Frames(1); }
    public void Click(float x, float y) { Down(x, y); Up(); Frames(25); }

    public Color32[] Read()
    {
        var active = RenderTexture.active;
        RenderTexture.active = _target;
        var copy = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
        copy.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
        var pixels = copy.GetPixels32();
        RenderTexture.active = active;
        Object.DestroyImmediate(copy);
        return pixels;
    }

    public void Save(string name)
    {
        var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
        image.SetPixels32(Read());
        Directory.CreateDirectory("Out");
        File.WriteAllBytes("Out/" + name + ".png", image.EncodeToPNG());
        Object.DestroyImmediate(image);
    }

    public void Dispose() => Object.DestroyImmediate(_target);
}

/// <summary>Clicks through the window and saves pictures of it to Out.</summary>
public static class UiTests
{
    private static int _checks;

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
        _checks++;
    }

    /// <summary>Throws when something is wrong. LutTests.All calls this in the build.</summary>
    public static void Run()
    {
        TsUi.FixedDelta = 1f / 60f;
        string dir = Path.GetFullPath("UiLuts");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        foreach (string name in new[] { "Bleach Bypass", "Film Stock 5219 with a very long name that does not fit", "Moonlight", "Sepia", "Technicolor" })
            File.WriteAllText($"{dir}/{name}.cube", "LUT_3D_SIZE 2\n0 0 0\n1 0 0\n0 1 0\n1 1 0\n0 0 1\n1 0 1\n0 1 1\n1 1 1\n");
        File.WriteAllText($"{dir}/Not a LUT.cube", "hello");
        using (var loader = new LutLoader(dir, null, new ManualLogSource("ui")))
        {
            Pictures(loader);
            Clicks(loader);
            Window(loader);
        }
        Debug.Log($"LUTTEST window: {_checks} checks");
    }

    private static LutState Playing(bool russian) => new LutState { Russian = russian, Path = GradingPath.Hdr, CurrentIndoorFactor = 0.8f };

    // Places in the window at scale 1
    private const float Left = 16 + 7, Length = 312 - 14, More = 16 + 312 - 14;
    private static float Cap(int slider) => 146 + slider * 46 + 30;
    private static float Feature(int n) => 296 + n * 34 + 17;
    private const float ColorRow = 444 + 16, LutRow = 476 + 16, FooterRow = 526 + 16;

    private static void Clicks(LutLoader loader)
    {
        TsUi.FixedScreen = new Vector2Int(2560, 1440);
        var state = Playing(false);
        int changes = 0, folder = 0;
        using (var window = new LutWindow(state, loader, () => changes++, loader.Reload, () => folder++) { IsOpen = true })
        using (var rig = new UiRig(360, 900, () => window.DrawAt(Vector2.zero, 1440)))
        {
            rig.Frames(30);
            rig.Click(40, 71);
            Check(!state.Enabled && changes == 1, "The main switch");
            rig.Click(40, 71);
            Check(state.Enabled, "The main switch does not switch back");

            rig.Down(280, 71);
            Check(state.HoldBefore, "Hold: Before does nothing");
            rig.Drag(350, 700);
            Check(state.HoldBefore, "Hold: Before ends while the button is down");
            rig.Up();
            Check(!state.HoldBefore, "Hold: Before sticks");

            var modes = new[] { TonemapperMode.ACESFilmic, TonemapperMode.AgXBase, TonemapperMode.AgXPunchy, TonemapperMode.Vanilla };
            for (int i = 3; i >= 0; --i)
            {
                rig.Click(16 + 312 * (i + 0.5f) / 4f, 118);
                Check(state.Tonemapper == modes[i], $"Tonemapper {i} gives {state.Tonemapper}");
            }

            rig.Down(Left + Length * 0.5f, Cap(0));
            Check(state.Exposure == 0f, "Touching a cap moves it");
            rig.Drag(Left + Length * 0.74f, Cap(0));
            Check(Mathf.Abs(state.Exposure - 1.2f) < 0.06f && Mathf.Abs(state.Exposure * 20f - Mathf.Round(state.Exposure * 20f)) < 1e-3f, $"Exposure {state.Exposure}");
            rig.Drag(Left + Length * 0.505f, Cap(0));
            Check(state.Exposure == 0f, $"No snap to zero: {state.Exposure}");
            rig.Drag(Left + Length * 3f, Cap(0));
            Check(state.Exposure == 2.5f, "Exposure leaves its range");
            rig.Up();
            rig.Down(Left + 200, Cap(0), 1);
            rig.Up();
            Check(state.Exposure == 0f, "A right click does not reset");
            rig.Move(Left + 40, Cap(1));
            rig.Send(EventType.ScrollWheel, wheel: -3f);
            Check(Mathf.Abs(state.Contrast - 1.01f) < 1e-3f, $"One step of the wheel: {state.Contrast}");

            // Switches and their fine settings
            for (int i = 0; i < 4; ++i) rig.Click(100, Feature(i));
            Check(!state.AutoExposureEnabled && !state.LocalExposureEnabled && !state.IndoorDarkeningEnabled && !state.ShadowTintEnabled, "The four switches");
            for (int i = 0; i < 4; ++i) rig.Click(100, Feature(i));
            rig.Click(More, Feature(0));
            Check(state.AutoExposureEnabled, "The key for fine settings also switches");
            rig.Click(Left, 330 + 4 + 46 * 2 + 30);
            Check(state.AutoExposureMaxEv == 0f, $"Limit of auto exposure: {state.AutoExposureMaxEv}");
            rig.Click(Left + Length, 330 + 4 + 46 + 30);
            Check(state.AutoExposureMinEv == -3f, $"The other limit: {state.AutoExposureMinEv}");
            rig.Click(More, Feature(1) + 238);
            rig.Click(Left + Length, 364 + 4 + 30);
            Check(state.LocalShadowLift == 1f, $"Lift shadows: {state.LocalShadowLift}. The first fold did not close?");
            rig.Click(More, Feature(1));

            rig.Click(100, ColorRow);
            rig.Click(Left + Length, 476 + 4 + 46 * 3 + 30);
            Check(state.Glow == 3f, $"Glow {state.Glow}");
            rig.Click(100, ColorRow);

            // The list of LUTs: 0 is "No LUT", then 4 of the mod, then the files.
            rig.Click(100, LutRow);
            float list = 508 + 4;
            rig.Click(100, list + 2 + 26 * 2.5f);
            Check(state.SelectedLutName == "[Built-in] Golden Hour", $"The third row selects {state.SelectedLutName}");
            rig.Move(100, list + 60);
            for (int i = 0; i < 3; ++i) rig.Send(EventType.ScrollWheel, wheel: 3f);
            rig.Frames(30);
            rig.Click(100, list + 2 + 26 * 3.5f);
            Check(state.SelectedLutName.StartsWith("Film Stock"), $"After scrolling three rows: {state.SelectedLutName}");
            rig.Down(16 + 312 - 7, list + 20);
            rig.Drag(16 + 312 - 7, list + 300);
            rig.Up();
            rig.Frames(30);
            rig.Click(100, list + 132 - 13);
            Check(state.SelectedLutName == "Technicolor", $"The last row: {state.SelectedLutName}");
            rig.Send(EventType.ScrollWheel, wheel: 3f);
            rig.Click(100, list + 132 - 13 - 26 * 2);
            Check(state.SelectedLutName == "Not a LUT", $"The third row from the end: {state.SelectedLutName}");
            loader.Select(state.SelectedLutName);
            rig.Frames(30);
            float buttons = list + 134 + 8 + 38 + 46 + 4 + 16;      // 38: the warning about the file
            rig.Click(80, buttons);
            Check(folder == 1, "Open folder");
            int version = loader.Version;
            rig.Click(260, buttons);
            Check(loader.Version == version + 1, "Find new files");
            rig.Click(100, LutRow);

            rig.Click(270, FooterRow);
            Check(state.SelectedLutName == "None" && state.Glow == 1f && state.LocalShadowLift == 0.45f && state.AutoExposureMaxEv == 0.65f && state.Contrast == 1f && state.ResetHistory, "Reset all");
            rig.Click(270, 26);
            Check(state.Russian, "The language key");
            rig.Click(16 + 312 - 14, 26);
            Check(!window.IsOpen, "The cross does not close the window");
        }
    }

    /// <summary>The same through GUI.Window, as in the game: a click, dragging the window by its header, a low screen, Esc.</summary>
    private static void Window(LutLoader loader)
    {
        var state = Playing(false);
        state.WindowX = 40f;
        state.WindowY = 30f;
        TsUi.FixedScreen = new Vector2Int(1000, 720);
        int saved = 0;
        using (var window = new LutWindow(state, loader, () => saved++, () => { }, () => { }) { IsOpen = true })
        using (var rig = new UiRig(1000, 720, window.Draw) { RealWindows = true })
        {
            rig.Frames(30);
            rig.Click(80, 101);
            Check(!state.Enabled && saved == 1, "A click inside GUI.Window is lost");
            rig.Click(80, 101);
            rig.Down(200, 55);
            rig.Drag(300, 85);
            rig.Drag(320, 95);
            rig.Up();
            Check(Mathf.Abs(state.WindowX - 160f) < 1.5f && Mathf.Abs(state.WindowY - 70f) < 1.5f, $"The window went to {state.WindowX}, {state.WindowY}");
            rig.Click(260, 70 + LutRow);
            rig.Save("ui_low_screen");
            rig.Send(EventType.KeyDown, key: KeyCode.Escape);
            Check(!window.IsOpen, "Esc does not close the window");
        }
    }

    private static void Pictures(LutLoader loader)
    {
        TsUi.FixedScreen = new Vector2Int(2560, 1440);
        var backdrop = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/backdrop.png");
        foreach (bool russian in new[] { false, true })
        {
            string language = russian ? "ru" : "en";
            var state = Playing(russian);
            using (var window = new LutWindow(state, loader, () => { }, () => { }, () => { }) { IsOpen = true })
            using (var rig = new UiRig(400, 860, () => window.DrawAt(new Vector2(28, 20), 1440)) { Backdrop = backdrop })
            {
                void Shoot(string name)
                {
                    rig.Move(-9, -9);
                    rig.Frames(40);
                    rig.Save($"ui_{language}_{name}");
                }

                Shoot("1_calm");
                state.Tonemapper = TonemapperMode.AgXPunchy;
                state.Exposure = 0.6f;
                rig.Click(28 + More, 20 + Feature(0));
                Shoot("2_auto");
                state.ShadowTintEnabled = false;
                rig.Click(28 + More, 20 + Feature(2) + 238);
                Shoot("3_rooms");
                state.RoomsDarkenedByGi = true;
                Shoot("4_rooms_gi");
                rig.Click(28 + More, 20 + Feature(2));
                state.Glow = 1.5f;
                rig.Click(128, 20 + ColorRow);
                Shoot("5_color");
                state.SelectedLutName = "Film Stock 5219 with a very long name that does not fit";
                rig.Click(128, 20 + 476 + 192 + 16);
                Shoot("6_lut");
                state.SelectedLutName = "Not a LUT";
                loader.Select("Not a LUT");
                Shoot("7_lut_failed");
                rig.Click(128, 20 + LutRow);
                state.Enabled = false;
                Shoot("8_off");
            }
        }
        var large = Playing(true);
        using (var window = new LutWindow(large, loader, () => { }, () => { }, () => { }) { IsOpen = true })
        using (var rig = new UiRig(600, 940, () => window.DrawAt(new Vector2(42, 30), 2160)) { Backdrop = backdrop })
        {
            rig.Frames(40);
            rig.Save("ui_4k");
            // Something was really drawn: the accent and the light caps.
            var pixels = rig.Read();
            Check(pixels.Count(p => p.r > 170 && p.r < 205 && p.g > 130 && p.g < 165 && p.b > 225) > 1500, "No accent color in the picture");
            Check(pixels.Count(p => p.r > 210 && p.g > 205 && p.b > 190) > 1000, "No caps in the picture");
        }
    }
}

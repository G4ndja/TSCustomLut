using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx.Logging;
using TSCustomLut;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;
using Object = UnityEngine.Object;

/// <summary>
/// Runs the real shaders and the real renderer of the mod on test scenes, with the post processing package of the game
/// and the bloom settings of its boards. Started by build.ps1 in Unity batch mode.
/// </summary>
public static class LutTests
{
    private static int _checks;

    internal static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
        _checks++;
    }

    public static void All()
    {
        try
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            BuildLutShader.Build();
            using (var rig = new Rig())
            {
                LitRoomInTheDark(rig);
                LocalExposureStillWorks(rig);
                Curves(rig);
                FireGlow(rig);
                Rooms(rig);
                NothingLeftBehind(rig);
                Luts(rig);
            }
            Debug.Log($"LUTTEST picture: {_checks} checks");
            UiTests.Run();
            Debug.Log("LUTTEST PASSED");
        }
        catch (Exception ex)
        {
            ex = ex.InnerException ?? ex;
            Debug.Log("LUTTEST FAILED " + ex.Message + "\n" + ex.StackTrace);
            EditorApplication.Exit(1);
        }
    }

    /// <summary>A camera with the mod on it. Scenes are flat quads in screen coordinates from 0 to 1.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly Camera _camera;
        private readonly RenderTexture _target;
        private readonly List<GameObject> _quads = new List<GameObject>();
        public readonly PostProcessLayer Layer;
        public readonly LutRenderer Renderer;
        public readonly List<string> Warnings = new List<string>();
        public LutState State;
        public LutEntry Lut;

        public Rig()
        {
            _camera = new GameObject("Board camera").AddComponent<Camera>();
            _camera.orthographic = true;
            _camera.orthographicSize = 0.5f;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.allowHDR = true;
            _camera.allowMSAA = false;
            _camera.transform.position = Vector3.back;
            _camera.renderingPath = RenderingPath.DeferredShading;
            _target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB64, RenderTextureReadWrite.Linear);  // like the game
            _target.Create();
            _camera.targetTexture = _target;

            var log = new ManualLogSource("test");
            log.LogEvent += (_, e) => { if ((e.Level & (LogLevel.Warning | LogLevel.Error)) != 0) Warnings.Add(e.Data.ToString()); };
            Renderer = new LutRenderer(log, AssetBundle.LoadFromFile("Build/tslut.bundle"));
            Layer = _camera.gameObject.AddComponent<PostProcessLayer>();
            Layer.Init(AssetDatabase.LoadAssetAtPath<PostProcessResources>("Packages/com.unity.postprocessing/PostProcessing/PostProcessResources.asset"));
            Layer.volumeLayer = 1;
            Layer.volumeTrigger = _camera.transform;
            Layer.finalBlitToCameraTarget = false;

            var grading = ScriptableObject.CreateInstance<ColorGrading>();
            grading.enabled.Override(true);
            grading.gradingMode.Override(GradingMode.HighDefinitionRange);
            grading.postExposure.Override(1f);
            var bloom = ScriptableObject.CreateInstance<Bloom>();
            bloom.enabled.Override(true);
            bloom.intensity.Override(6f);
            PostProcessManager.instance.QuickVolume(0, 1f, grading, bloom);
            Plain();
        }

        /// <summary>Everything off except the tonemapper.</summary>
        public LutState Plain(TonemapperMode mode = TonemapperMode.ACESFilmic) => State = new LutState
        {
            Tonemapper = mode, AutoExposureEnabled = false, LocalExposureEnabled = false, IndoorDarkeningEnabled = false, ShadowTintEnabled = false
        };

        public void Clear(float background)
        {
            foreach (var quad in _quads) Object.DestroyImmediate(quad);
            _quads.Clear();
            Quad(0f, 0f, 1f, 1f, Vector3.one * background, 1f);
        }

        public void Quad(float x, float y, float w, float h, Vector3 color, float z = 0f)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.transform.position = new Vector3((x + w / 2 - 0.5f) * _camera.aspect, y + h / 2 - 0.5f, z);
            quad.transform.localScale = new Vector3(w * _camera.aspect, h, 1f);
            var material = new Material(Shader.Find("Test/Flat"));
            material.SetVector("_Color", color);
            quad.GetComponent<Renderer>().sharedMaterial = material;
            _quads.Add(quad);
        }

        public Color[] Render()
        {
            for (int i = 0; i < 3; ++i)
            {
                State.ResetHistory = true;
                Renderer.Sync(_camera, State, Lut);
                _camera.Render();
            }
            RenderTexture.active = _target;
            var copy = new Texture2D(_target.width, _target.height, TextureFormat.RGBAFloat, false, true);
            copy.ReadPixels(new Rect(0, 0, copy.width, copy.height), 0, 0);
            var pixels = copy.GetPixels();
            Object.DestroyImmediate(copy);
            return pixels;
        }

        /// <summary>What the screen shows at a place, 0 to 255.</summary>
        public Vector3 At(Color[] pixels, float x, float y)
        {
            Color c = pixels[(int)(y * _target.height) * _target.width + (int)(x * _target.width)];
            return new Vector3(Mathf.LinearToGammaSpace(c.r), Mathf.LinearToGammaSpace(c.g), Mathf.LinearToGammaSpace(c.b)) * 255f;
        }

        public void Dispose()
        {
            Clear(0f);
            Renderer.Dispose();
        }
    }

    private static readonly TonemapperMode[] HdrModes = { TonemapperMode.ACESFilmic, TonemapperMode.AgXBase, TonemapperMode.AgXPunchy };

    /// <summary>A lit room used to get a dark spot in the middle when most of the screen was dark.</summary>
    private static void LitRoomInTheDark(Rig rig)
    {
        foreach (var mode in new[] { TonemapperMode.ACESFilmic, TonemapperMode.AgXPunchy, TonemapperMode.Vanilla })
            foreach (bool auto in new[] { true, false })
                foreach (float dark in new[] { 0f, 0.5f, 0.7f, 0.85f, 0.95f })
                {
                    float size = Mathf.Sqrt(1f - dark), corner = 0.5f - size * 0.5f;
                    rig.Clear(0.002f);
                    rig.Quad(corner, corner, size, size, Vector3.one * 0.12f);
                    var state = rig.Plain(mode);
                    state.AutoExposureEnabled = auto;
                    state.LocalExposureEnabled = true;
                    var pixels = rig.Render();
                    float middle = rig.At(pixels, 0.5f, 0.5f).y, edge = rig.At(pixels, corner + 0.01f, 0.5f).y;
                    Check(Mathf.Abs(middle - edge) < 4f, $"{mode}, auto exposure {auto}, {dark:P0} dark: the room has {middle:F0} in the middle and {edge:F0} at the edge");
                }
    }

    /// <summary>The fix above must not switch off what local exposure is for.</summary>
    private static void LocalExposureStillWorks(Rig rig)
    {
        foreach (var mode in HdrModes)
        {
            rig.Clear(0.12f);
            rig.Quad(0f, 0f, 0.4f, 1f, Vector3.one * 6f);
            rig.Quad(0.7f, 0f, 0.3f, 1f, Vector3.one * 0.02f);
            var state = rig.Plain(mode);
            state.AutoExposureEnabled = true;
            var off = rig.Render();
            state.LocalExposureEnabled = true;
            var on = rig.Render();
            float snow = rig.At(on, 0.2f, 0.5f).y - rig.At(off, 0.2f, 0.5f).y, shadow = rig.At(on, 0.85f, 0.5f).y - rig.At(off, 0.85f, 0.5f).y;
            Debug.Log($"LUTTEST local exposure with {mode}: snow {snow:F0}, shadow +{shadow:F0}");
            Check(snow < -3f, $"{mode}: local exposure does not soften snow ({snow:F1})");
            Check(shadow > 3f, $"{mode}: local exposure does not lift shadows ({shadow:F1})");
        }
    }

    /// <summary>Brightness of a grey scale from 8 stops below to 6 stops above middle grey.</summary>
    private static void Curves(Rig rig)
    {
        const int Steps = 57;       // 4 per stop
        var steepest = new Dictionary<TonemapperMode, float>();
        var grey = new Dictionary<TonemapperMode, float>();
        rig.Clear(0f);
        for (int i = 0; i < Steps; ++i) rig.Quad(i / (float)Steps, 0f, 1f / Steps, 1f, Vector3.one * 0.18f * Mathf.Pow(2f, i * 0.25f - 8f));
        foreach (var mode in HdrModes)
        {
            rig.Plain(mode).Glow = 0f;
            var pixels = rig.Render();
            // The game adds a little noise against banding, so take the mean of a column.
            var curve = Enumerable.Range(0, Steps).Select(i => Enumerable.Range(10, 80).Aggregate(Vector3.zero, (sum, y) => sum + rig.At(pixels, (i + 0.5f) / Steps, y * 0.01f)) / 80f).ToArray();
            foreach (var c in curve) Check(Mathf.Abs(c.x - c.y) < 1.5f && Mathf.Abs(c.z - c.y) < 1.5f, $"{mode} colors grey: {c}");
            for (int i = 1; i < Steps; ++i) Check(curve[i].y >= curve[i - 1].y - 0.3f, $"{mode} is not monotonic at step {i}");
            Check(curve[0].y < 3f && curve[Steps - 1].y > 250f, $"{mode} goes from {curve[0].y:F0} to {curve[Steps - 1].y:F0}");
            steepest[mode] = Enumerable.Range(2, Steps - 4).Max(i => curve[i + 2].y - curve[i - 2].y);
            grey[mode] = curve[32].y;
            Debug.Log($"LUTTEST {mode}: middle grey {grey[mode]:F0}, steepest {steepest[mode]:F0} per stop");
        }
        Check(steepest[TonemapperMode.AgXBase] > 38f, "AgX is flat");
        Check(steepest[TonemapperMode.AgXPunchy] > steepest[TonemapperMode.AgXBase] + 5f, "AgX Punchy has no more contrast than AgX");
        foreach (var mode in HdrModes) Check(Mathf.Abs(grey[mode] - grey[TonemapperMode.ACESFilmic]) < 15f, $"{mode} has another brightness than ACES");
    }

    private static float Hue(Vector3 c)
    {
        Color.RGBToHSV(new Color(c.x / 255f, c.y / 255f, c.z / 255f), out float h, out _, out _);
        return h * 360f;
    }

    /// <summary>In HDR the glow of a torch was red instead of yellow.</summary>
    private static void FireGlow(Rig rig)
    {
        foreach (float power in new[] { 4f, 6f, 20f })
        {
            rig.Clear(0.004f);
            rig.Quad(0.49f, 0.46f, 0.02f, 0.08f, new Vector3(1f, 0.27f, 0.01f) * power);
            foreach (var mode in HdrModes)
            {
                var state = rig.Plain(mode);
                var normal = rig.At(rig.Render(), 0.52f, 0.5f);
                state.Glow = 0f;
                var none = rig.At(rig.Render(), 0.52f, 0.5f);
                state.Glow = 2f;
                var strong = rig.At(rig.Render(), 0.52f, 0.5f);
                Debug.Log($"LUTTEST glow of fire {power} with {mode}: {normal.x:F0} {normal.y:F0} {normal.z:F0}, hue {Hue(normal):F0}");
                Check(Hue(normal) > 26f && Hue(normal) < 62f, $"{mode}: the glow of fire {power} has hue {Hue(normal):F0}");
                Check(normal.x > none.x + 10f && strong.x > normal.x + 5f, $"{mode}: glow {none.x:F0}, {normal.x:F0}, {strong.x:F0}");
                Check(none.x - none.z < 3f, $"{mode}: fire glows although the glow is off");
            }
        }
        var bloom = rig.Layer.GetSettings<Bloom>();
        Check(bloom.clamp.value == 65472f && bloom.intensity.value == 6f, "The bloom settings of the game stay changed");
        Check(Mathf.Abs(HdrPipeline.ScaleIntensity(6f, 1f) - 6f) < 1e-4f && HdrPipeline.ScaleIntensity(6f, 0f) == 0f, "Glow of 1 is not the strength of the game");
    }

    private static void Rooms(Rig rig)
    {
        rig.Clear(0.05f);
        var state = rig.Plain();
        float open = rig.At(rig.Render(), 0.5f, 0.5f).y;
        IndoorDetector.Indoors = 1f;
        state.IndoorDarkeningEnabled = true;
        float room = rig.At(rig.Render(), 0.5f, 0.5f).y;
        Check(room < open - 5f, $"Indoor darkening does nothing: {open:F0}, {room:F0}");
        state.RoomsDarkenedByGi = true;
        Check(Mathf.Abs(rig.At(rig.Render(), 0.5f, 0.5f).y - open) < 0.5f, "Rooms get dark twice with TSVoxelGI");
        Check(!IndoorDetector.Asked, "The room detector still works although nobody needs it");

        RenderSettings.reflectionIntensity = 1f;
        state.ShadowTintEnabled = true;
        rig.Render();
        Check(RenderSettings.reflectionIntensity == 1f, "Reflections are cut although TSVoxelGI does that");
        state.RoomsDarkenedByGi = false;
        rig.Render();
        Check(RenderSettings.reflectionIntensity < 0.7f, "Reflections in rooms are not cut");
        rig.Renderer.RestoreEnvironmentBeforeUpdate();
        Check(RenderSettings.reflectionIntensity == 1f, "Reflections are not restored");
        IndoorDetector.Indoors = 0f;
    }

    /// <summary>Off, "Hold: Before" and the colors of the game give exactly the picture without the mod.</summary>
    private static void NothingLeftBehind(Rig rig)
    {
        rig.Clear(0.03f);
        rig.Quad(0.1f, 0.2f, 0.3f, 0.3f, new Vector3(0.6f, 0.2f, 0.05f));
        rig.Quad(0.6f, 0.5f, 0.1f, 0.2f, new Vector3(9f, 3f, 0.2f));
        var state = rig.Plain();
        state.Enabled = false;
        var native = rig.Render();
        state.Enabled = true;
        Check(Difference(native, rig.Render()) > 5f, "The mod does nothing");
        state.HoldBefore = true;
        float before = Difference(native, rig.Render());
        Check(before < 1f, $"Hold: Before differs from the game by {before:F2}");
        state.HoldBefore = false;
        state.Tonemapper = TonemapperMode.Vanilla;
        float vanilla = Difference(native, rig.Render());
        Check(vanilla < 1.5f, $"The colors of the game are changed by {vanilla:F2}");

        // Means of small areas, because the game adds noise against banding.
        float Difference(Color[] a, Color[] b)
        {
            float most = 0f;
            for (float y = 0.05f; y < 0.95f; y += 0.05f)
                for (float x = 0.05f; x < 0.95f; x += 0.05f)
                {
                    Vector3 d = Vector3.zero;
                    for (int i = 0; i < 100; ++i) d += rig.At(a, x + i % 10 * 0.001f, y + i / 10 * 0.002f) - rig.At(b, x + i % 10 * 0.001f, y + i / 10 * 0.002f);
                    most = Mathf.Max(most, Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y), Mathf.Abs(d.z)) * 0.01f);
                }
            return most;
        }
    }

    // ---------------------------------------------------------------------------------------
    // LUT files
    // ---------------------------------------------------------------------------------------

    private static readonly (string Name, Func<Vector3, Vector3> Color)[] Looks =
    {
        ("same", c => c),
        ("dark", c => new Vector3(Mathf.Pow(c.x, 4f), Mathf.Pow(c.y, 4f), Mathf.Pow(c.z, 4f)) * 0.5f),
        ("noir", c => Vector3.one * (c.x * 0.3f + c.y * 0.6f + c.z * 0.1f)),
        ("negative", c => Vector3.one - c),
        ("swap", c => new Vector3(c.z, c.y, c.x))
    };

    private static void Luts(Rig rig)
    {
        string dir = Path.GetFullPath("Luts");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        foreach (var (name, color) in Looks)
        {
            foreach (int size in new[] { 2, 17, 33 }) File.WriteAllText($"{dir}/{name}_{size}.cube", Cube(size, color));
            foreach (int size in new[] { 16, 64 })
            {
                int level = size == 16 ? 4 : 8, square = level * size;
                Png($"{name}_strip{size}", size * size, size, size, color, (r, g, b) => (b * size + r, g));
                Png($"{name}_column{size}", size, size * size, size, color, (r, g, b) => (r, b * size + g));
                Png($"{name}_tiles{size}", square, square, size, color, (r, g, b) => (b % level * size + r, b / level * size + g));
                Png($"{name}_hald{size}", square, square, size, color, (r, g, b) => { int i = (b * size + g) * size + r; return (i % square, i / square); });
            }
        }
        File.WriteAllText($"{dir}/short.cube", Cube(17, c => c).Substring(0, 9000));
        File.WriteAllText($"{dir}/twin.cube", Cube(2, c => c));
        Png("twin", 256, 16, 16, c => c, (r, g, b) => (b * 16 + r, g));
        Png("photo", 300, 200, 0, null, null);
        File.WriteAllBytes($"{dir}/broken.png", new byte[] { 1, 2, 3 });

        using (var loader = new LutLoader(dir, null, new ManualLogSource("luts")))
        {
            Check(loader.Entries.Count == 6 + Looks.Length * 11 + 5, $"{loader.Entries.Count} LUTs in the list");
            Check(loader.Entries.All(e => e.Texture == null), "Files are read before somebody selects them");
            foreach (var entry in loader.Entries.ToArray())
            {
                var loaded = loader.Select(entry.Name);
                Check(loaded == entry, $"{entry.Name} selects {loaded.Name}");
                var (_, color) = Looks.FirstOrDefault(l => entry.Name.StartsWith(l.Name + "_"));
                if (color != null) Compare(entry, color);
            }
            Check(loader.Entries.Where(e => e.Failed).Select(e => e.Name).OrderBy(n => n).SequenceEqual(new[] { "broken", "photo", "short" }), "Wrong files fail");
            Check(loader.Select("twin").Texture != null && loader.Select("twin (.png)").Texture != null, "Files with the same name");
            Check(loader.Select("no such file") == loader.Entries[0] && loader.Select(null) == loader.Entries[0], "An unknown name is not the entry without a LUT");

            rig.Clear(0.03f);
            rig.Quad(0.3f, 0.3f, 0.4f, 0.4f, new Vector3(0.4f, 0.05f, 0.02f));
            rig.Plain();
            var before = rig.At(rig.Render(), 0.5f, 0.5f);
            rig.Lut = loader.Select("swap_33");
            var after = rig.At(rig.Render(), 0.5f, 0.5f);
            Check(Mathf.Abs(before.x - after.z) < 3f && Mathf.Abs(before.z - after.x) < 3f, $"A LUT that swaps red and blue turns {before} into {after}");
            rig.State.LutIntensity = 0f;
            Check((rig.At(rig.Render(), 0.5f, 0.5f) - before).magnitude < 1.5f, "A LUT of strength 0 changes the picture");
            rig.Lut = null;

            int version = loader.Version;
            loader.Reload();
            Check(loader.Version == version + 1 && loader.Entries.All(e => e.Texture == null), "Reading the list again keeps old LUTs");
        }

        void Png(string name, int width, int height, int size, Func<Vector3, Vector3> color, Func<int, int, int, (int X, int Y)> place)
        {
            var image = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            if (color != null)
            {
                var pixels = new Color[width * height];
                for (int b = 0; b < size; ++b)
                    for (int g = 0; g < size; ++g)
                        for (int r = 0; r < size; ++r)
                        {
                            Vector3 c = color(new Vector3(r, g, b) / (size - 1f));
                            var (x, y) = place(r, g, b);
                            pixels[(height - 1 - y) * width + x] = new Color(c.x, c.y, c.z);
                        }
                image.SetPixels(pixels);
            }
            File.WriteAllBytes($"{dir}/{name}.png", image.EncodeToPNG());
            Object.DestroyImmediate(image);
        }
    }

    private static string Cube(int size, Func<Vector3, Vector3> color)
    {
        var text = new StringBuilder($"TITLE \"test\"\n# comment\nLUT_3D_SIZE {size}\n");
        for (int b = 0; b < size; ++b)
            for (int g = 0; g < size; ++g)
                for (int r = 0; r < size; ++r)
                {
                    Vector3 c = color(new Vector3(r, g, b) / (size - 1f));
                    text.Append(string.Format(CultureInfo.InvariantCulture, "{0:F6} {1:F6} {2:F6}\n", c.x, c.y, c.z));
                }
        return text.ToString();
    }

    private static void Compare(LutEntry entry, Func<Vector3, Vector3> color)
    {
        var request = AsyncGPUReadback.Request(entry.Texture, 0, TextureFormat.RGBAFloat);
        request.WaitForCompletion();
        int size = entry.Size;
        float worst = 0f;
        for (int b = 0; b < size; ++b)
        {
            var slice = request.GetData<Color>(b);
            for (int g = 0; g < size; ++g)
                for (int r = 0; r < size; ++r)
                {
                    Color got = slice[g * size + r];
                    worst = Mathf.Max(worst, (new Vector3(got.r, got.g, got.b) - color(new Vector3(r, g, b) / (size - 1f))).magnitude);
                }
        }
        Check(worst < 0.005f, $"{entry.Name} is off by {worst:F3}");
    }
}

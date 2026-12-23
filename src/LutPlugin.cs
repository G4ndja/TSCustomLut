using System;
using System.Diagnostics;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using TaleSpire.Ui;
using UnityEngine;

namespace TSCustomLut
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [DefaultExecutionOrder(500)]
    public sealed class LutPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.g4ndja.tscustomlut";
        public const string PluginName = "TSCustomLut";
        public const string PluginVersion = "1.1.0";

        private const float SaveDelay = 0.4f;

        private readonly LutState _state = new LutState();
        private readonly GiLink _gi = new GiLink();
        private ConfigEntry<KeyCode> _toggleKey;
        private Action _readConfig, _writeConfig;
        private bool _writing;
        private float _saveAt = -1f;
        private int _lutVersion;

        private LutLoader _loader;
        private LutEntry _activeLut;
        private string _selectedLut;
        private BoardPresentation _shownBoard;
        private LutRenderer _renderer;
        private LutWindow _window;
        private MenuEscapeGuard _escapeGuard;
        private LoginModBadge _loginBadge;
        private AmbientRestoreHook _restoreHook;

        private void Awake()
        {
            AppStateManager.UsingCodeInjection = true;
            _loginBadge = new LoginModBadge(PluginName, PluginVersion, Logger);

            Config.SaveOnConfigSet = false;     // a slider would write the file every frame
            BindConfig();
            _readConfig();
            _writeConfig();
            Config.Save();
            Config.SettingChanged += OnSettingChanged;

            string pluginDir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
            _loader = new LutLoader(Path.Combine(Paths.ConfigPath, PluginName, "LUTs"), Path.Combine(pluginDir, "LUTs"), Logger);
            SelectLut();
            _renderer = new LutRenderer(Logger, ShaderBundle.Load(Logger));
            _restoreHook = gameObject.AddComponent<AmbientRestoreHook>();
            _restoreHook.Init(_renderer.RestoreEnvironmentBeforeUpdate);
            _window = new LutWindow(_state, _loader, SaveState, _loader.Reload, OpenFolder);
            _escapeGuard = new MenuEscapeGuard(() => _window.IsOpen, Logger);

            useGUILayout = false;
            Logger.LogInfo($"{PluginName} v{PluginVersion} initialized (hotkey: {_toggleKey.Value}).");
        }

        private void BindConfig()
        {
            _toggleKey = Config.Bind("General", "ToggleKey", KeyCode.F4, "Opens and closes the window.");
            var language = Config.Bind("General", "Language", "EN", "Window language (EN or RU).");
            _readConfig += () => _state.Russian = string.Equals(language.Value, "RU", StringComparison.OrdinalIgnoreCase);
            _writeConfig += () => language.Value = _state.Russian ? "RU" : "EN";
            Float("UI", "WindowX", "Window position. -1: default.", -1f, 10000f, () => _state.WindowX, v => _state.WindowX = v);
            Float("UI", "WindowY", "Window position. -1: default.", -1f, 10000f, () => _state.WindowY, v => _state.WindowY = v);

            Bool("Grading", "Enabled", "Color grading on or off.", () => _state.Enabled, v => _state.Enabled = v);
            Setting(Config.Bind("Grading", "Tonemapper", _state.Tonemapper, "ACESFilmic, AgXBase, AgXPunchy or Vanilla (the colors of the game)."),
                () => _state.Tonemapper, v => _state.Tonemapper = Enum.IsDefined(typeof(TonemapperMode), v) ? v : LutState.Defaults.Tonemapper);
            Setting(Config.Bind("Grading", "SelectedLut", _state.SelectedLutName, "Name of the 3D LUT. None: no LUT."),
                () => _state.SelectedLutName, v => _state.SelectedLutName = v ?? LutState.NoLut);
            Float("Grading", "LutIntensity", "Strength of the 3D LUT.", 0f, 1f, () => _state.LutIntensity, v => _state.LutIntensity = v);
            Float("Grading", "Exposure", "Exposure in stops.", -2.5f, 2.5f, () => _state.Exposure, v => _state.Exposure = v);
            Float("Grading", "Temperature", "White balance, cold to warm.", -1f, 1f, () => _state.Temperature, v => _state.Temperature = v);
            Float("Grading", "Tint", "White balance, green to magenta.", -1f, 1f, () => _state.Tint, v => _state.Tint = v);
            Float("Grading", "Contrast", "Contrast.", 0.5f, 1.8f, () => _state.Contrast, v => _state.Contrast = v);
            Float("Grading", "Saturation", "Saturation.", 0f, 2f, () => _state.Saturation, v => _state.Saturation = v);
            Float("Grading", "Gamma", "Gamma.", 0.5f, 1.8f, () => _state.Gamma, v => _state.Gamma = v);
            Float("Grading", "Glow", "Glow around fire and other bright things with ACES and AgX.", 0f, 3f, () => _state.Glow, v => _state.Glow = v);

            Bool("Exposure", "AutoExposure", "Adapts to dark and bright places like the eye.", () => _state.AutoExposureEnabled, v => _state.AutoExposureEnabled = v);
            Float("Exposure", "AutoExposureSpeedBright", "Speed of adapting to bright places.", 0.3f, 8f, () => _state.AutoExposureSpeedBright, v => _state.AutoExposureSpeedBright = v);
            Float("Exposure", "AutoExposureSpeedDark", "Speed of adapting to dark places.", 0.2f, 6f, () => _state.AutoExposureSpeedDark, v => _state.AutoExposureSpeedDark = v);
            Float("Exposure", "AutoExposureLowPercentile", "Share of the darkest pixels that the meter ignores.", 0f, 0.85f, () => _state.AutoExposureLowPct, v => _state.AutoExposureLowPct = v);
            Float("Exposure", "AutoExposureHighPercentile", "Pixels brighter than this share are ignored by the meter.", 0.15f, 1f, () => _state.AutoExposureHighPct,
                v => _state.AutoExposureHighPct = Mathf.Clamp(v, _state.AutoExposureLowPct + 0.05f, 1f));
            Float("Exposure", "AutoExposureBias", "Offset of auto exposure in stops, inside the limits.", -1.5f, 1.5f, () => _state.AutoExposureBias, v => _state.AutoExposureBias = v);
            Float("Exposure", "AutoExposureMinEv", "Most that auto exposure darkens, in stops.", -3f, 0f, () => _state.AutoExposureMinEv, v => _state.AutoExposureMinEv = v);
            Float("Exposure", "AutoExposureMaxEv", "Most that auto exposure brightens, in stops.", 0f, 2f, () => _state.AutoExposureMaxEv, v => _state.AutoExposureMaxEv = v);
            Bool("Exposure", "LocalExposure", "Lifts shadows and softens large bright areas.", () => _state.LocalExposureEnabled, v => _state.LocalExposureEnabled = v);
            Float("Exposure", "LocalShadowLift", "How much local exposure lifts shadows.", 0f, 1f, () => _state.LocalShadowLift, v => _state.LocalShadowLift = v);
            Float("Exposure", "LocalHighlightCompress", "How much local exposure softens bright areas.", 0f, 1f, () => _state.LocalHighlightCompress, v => _state.LocalHighlightCompress = v);
            Float("Exposure", "LocalDetail", "Fine detail. 1: unchanged.", 0.5f, 1.5f, () => _state.LocalDetail, v => _state.LocalDetail = v);
            Bool("Exposure", "IndoorDarkening", "Darkens rooms under a roof. Does nothing while TSVoxelGI darkens them.", () => _state.IndoorDarkeningEnabled, v => _state.IndoorDarkeningEnabled = v);
            Float("Exposure", "IndoorDarkenEv", "How much rooms are darkened, in stops.", 0f, 2f, () => _state.IndoorDarkenEv, v => _state.IndoorDarkenEv = v);
            Float("Exposure", "IndoorTorchPreserve", "How well torches and fireplaces keep their brightness in rooms.", 0f, 1f, () => _state.IndoorTorchPreserve, v => _state.IndoorTorchPreserve = v);
            Bool("Exposure", "NeutralShadows", "Removes the blue-green tint from shadows.", () => _state.ShadowTintEnabled, v => _state.ShadowTintEnabled = v);
            Float("Exposure", "AmbientNeutralizeStrength", "Neutral shadows: strength on the light of the sky and the fog.", 0f, 1f, () => _state.AmbientNeutralizeStrength, v => _state.AmbientNeutralizeStrength = v);
            Float("Exposure", "ShadowTintStrength", "Neutral shadows: strength in the darkest places.", 0f, 1f, () => _state.ShadowTintStrength, v => _state.ShadowTintStrength = v);
        }

        // Up to 1.0.1 sliders had no steps and saved values like 5.97E-08.
        private void Float(string section, string key, string text, float min, float max, Func<float> get, Action<float> set) =>
            Setting(Config.Bind(section, key, get(), new ConfigDescription(text, new AcceptableValueRange<float>(min, max))),
                get, v => set(Mathf.Round(v * 1000f) / 1000f));

        private void Bool(string section, string key, string text, Func<bool> get, Action<bool> set) =>
            Setting(Config.Bind(section, key, get(), text), get, set);

        private void Setting<T>(ConfigEntry<T> entry, Func<T> get, Action<T> set)
        {
            _readConfig += () => set(entry.Value);
            _writeConfig += () => entry.Value = get();
        }

        private void SaveState()
        {
            _writing = true;
            try { _writeConfig(); }
            finally { _writing = false; }
            _saveAt = Time.unscaledTime + SaveDelay;
        }

        private void OnSettingChanged(object sender, SettingChangedEventArgs args)
        {
            if (_writing) return;
            _readConfig();
            _window?.SyncWindowPosFromState();
            _saveAt = Time.unscaledTime + SaveDelay;
        }

        private void SaveConfig()
        {
            if (_saveAt < 0f) return;
            _saveAt = -1f;
            try { Config.Save(); }
            catch (Exception ex) { Logger.LogWarning($"Settings were not saved. {ex.Message}"); }
        }

        // Reads the file, so only when the choice or the list changed.
        private void SelectLut()
        {
            _lutVersion = _loader.Version;
            _selectedLut = _state.SelectedLutName;
            _activeLut = _loader.Select(_selectedLut);
        }

        private void OpenFolder()
        {
            _loader.EnsureDirectory();
            try { using var _ = Process.Start("explorer.exe", $"\"{_loader.LutDirectory}\""); }
            catch (Exception ex) { Logger.LogWarning($"Could not open {_loader.LutDirectory}. {ex.Message}"); }
        }

        private void LateUpdate()
        {
            if (Input.GetKeyDown(_toggleKey.Value) && !ModifierHeld() && !Typing()) _window.IsOpen = !_window.IsOpen;
            useGUILayout = _window.IsOpen;
            if (_saveAt >= 0f && Time.unscaledTime >= _saveAt) SaveConfig();

            if (_lutVersion != _loader.Version || _selectedLut != _state.SelectedLutName) SelectLut();
            _state.RoomsDarkenedByGi = _gi.DarkensRooms;
            _renderer.Sync(BoardCamera(), _state, _activeLut);
        }

        private static bool ModifierHeld() =>
            Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) || Input.GetKey(KeyCode.LeftControl) ||
            Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        private static bool Typing() => GUIUtility.keyboardControl != 0 || InputFieldManager.IsInputFieldActive();

        /// <summary>
        /// Null outside a board. BoardSessionManager.InBoard is also false while the game reconnects, but the board stays
        /// on the screen then and must keep its colors. So a board counts from the end of its loading until it is gone.
        /// </summary>
        private Camera BoardCamera()
        {
            var board = BoardSessionManager.BoardPresentation;
            if (BoardSessionManager.InBoard) _shownBoard = board;
            if (board == null || board != _shownBoard || !CameraController.HasInstance)
            {
                _shownBoard = null;
                return null;
            }
            Camera camera = CameraController.GetCamera();
            return camera != null && camera.isActiveAndEnabled ? camera : null;
        }

        private void OnGUI()
        {
            if (_window.IsOpen) _window.Draw();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) _window?.Release();
        }

        private void OnDisable()
        {
            if (_window != null) _window.IsOpen = false;
            _renderer?.Suspend();
        }

        private void OnDestroy()
        {
            Config.SettingChanged -= OnSettingChanged;
            SaveConfig();
            if (_restoreHook != null) Destroy(_restoreHook);
            _escapeGuard?.Dispose();
            _renderer?.Dispose();
            _loader?.Dispose();
            _window?.Dispose();
            _loginBadge?.Dispose();
        }
    }
}

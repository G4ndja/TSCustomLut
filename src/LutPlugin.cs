using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace TSCustomLut
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class LutPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.g4ndja.tscustomlut";
        public const string PluginName = "TSCustomLut";
        public const string PluginVersion = "0.3.0";

        private const float ConfigSaveDebounceSeconds = 0.4f;

        private ConfigEntry<KeyCode> _toggleKey;
        private ConfigEntry<bool> _cfgEnabled;
        private ConfigEntry<bool> _cfgOverrideVanilla;
        private ConfigEntry<TonemapperMode> _cfgTonemapper;
        private ConfigEntry<string> _cfgLutName;
        private ConfigEntry<float> _cfgLutIntensity;
        private ConfigEntry<float> _cfgExposure;
        private ConfigEntry<float> _cfgTemperature;
        private ConfigEntry<float> _cfgTint;
        private ConfigEntry<float> _cfgContrast;
        private ConfigEntry<float> _cfgSaturation;
        private ConfigEntry<float> _cfgGamma;
        private ConfigEntry<bool> _cfgAutoExp;
        private ConfigEntry<float> _cfgAutoExpSpeed;
        private ConfigEntry<float> _cfgAutoExpMinEv;
        private ConfigEntry<float> _cfgAutoExpMaxEv;
        private ConfigEntry<bool> _cfgLocalExp;
        private ConfigEntry<float> _cfgLocalShadowLift;
        private ConfigEntry<float> _cfgLocalHighlightCompress;
        private ConfigEntry<string> _cfgLanguage;

        private LutState _state;
        private LutLoader _loader;
        private LutRenderer _renderer;
        private LutWindow _window;
        private LoginModBadge _loginBadge;
        private LutEntry _activeLut;

        private bool _configDirty;
        private float _nextConfigSaveTime;

        private void Awake()
        {
            AppStateManager.UsingCodeInjection = true;
            _loginBadge = new LoginModBadge(PluginName, PluginVersion, Logger);

            // Prevent per-frame disk writes while dragging sliders; we flush via debounce
            Config.SaveOnConfigSet = false;
            BindConfig();
            Config.Save();
            _state = LoadStateFromConfig();

            string pluginDir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
            _loader = new LutLoader(pluginDir, Logger);
            _activeLut = _loader.FindByName(_state.SelectedLutName);
            _renderer = new LutRenderer(Logger);
            _window = new LutWindow(_state, _loader, SaveStateToConfig, ReloadLuts);

            useGUILayout = false;
            Logger.LogInfo($"{PluginName} v{PluginVersion} initialized (hotkey: {_toggleKey.Value}).");
        }

        private void BindConfig()
        {
            _toggleKey = Config.Bind("General", "ToggleKey", KeyCode.F4, "Hotkey to open/close the TSCustomLut window.");
            _cfgLanguage = Config.Bind("General", "Language", "EN", "UI language (EN or RU).");
            _cfgEnabled = Config.Bind("Grading", "Enabled", true, "Enable custom tonemapping and 3D LUT color grading.");
            _cfgOverrideVanilla = Config.Bind("Grading", "OverrideVanillaGrading", true, "Disable TaleSpire's built-in ColorGrading when using a custom HDR tonemapper.");
            _cfgTonemapper = Config.Bind("Grading", "Tonemapper", TonemapperMode.AgXBase, "HDR tonemapper (Vanilla, AgXBase, AgXPunchy, ACESFilmic).");
            _cfgLutName = Config.Bind("Grading", "SelectedLut", "None", "Name of the active 3D LUT.");
            _cfgLutIntensity = Config.Bind("Grading", "LutIntensity", 1.0f, "3D LUT blend strength (0..1).");
            _cfgExposure = Config.Bind("Grading", "Exposure", 0.0f, "Exposure adjustment in EV stops.");
            _cfgTemperature = Config.Bind("Grading", "Temperature", 0.0f, "White balance temperature (-1..1).");
            _cfgTint = Config.Bind("Grading", "Tint", 0.0f, "White balance tint (-1..1).");
            _cfgContrast = Config.Bind("Grading", "Contrast", 1.0f, "Contrast multiplier.");
            _cfgSaturation = Config.Bind("Grading", "Saturation", 1.0f, "Saturation multiplier.");
            _cfgGamma = Config.Bind("Grading", "Gamma", 1.0f, "Gamma correction.");
            _cfgAutoExp = Config.Bind("Exposure", "AutoExposure", false, "Enable GPU eye adaptation (auto exposure).");
            _cfgAutoExpSpeed = Config.Bind("Exposure", "AutoExposureSpeed", 2.0f, "Eye adaptation speed.");
            _cfgAutoExpMinEv = Config.Bind("Exposure", "AutoExposureMinEv", -1.2f, "Minimum auto exposure EV offset.");
            _cfgAutoExpMaxEv = Config.Bind("Exposure", "AutoExposureMaxEv", 1.5f, "Maximum auto exposure EV offset.");
            _cfgLocalExp = Config.Bind("Exposure", "LocalExposure", false, "Enable local exposure (shadow lift / highlight compression).");
            _cfgLocalShadowLift = Config.Bind("Exposure", "LocalShadowLift", 0.45f, "Local shadow lift strength (0..1).");
            _cfgLocalHighlightCompress = Config.Bind("Exposure", "LocalHighlightCompress", 0.35f, "Local highlight compression strength (0..1).");
        }

        private LutState LoadStateFromConfig() => new LutState
        {
            Enabled = _cfgEnabled.Value,
            OverrideVanillaGrading = _cfgOverrideVanilla.Value,
            Tonemapper = Enum.IsDefined(typeof(TonemapperMode), _cfgTonemapper.Value) ? _cfgTonemapper.Value : TonemapperMode.AgXBase,
            SelectedLutName = _cfgLutName.Value ?? "None",
            LutIntensity = Mathf.Clamp01(_cfgLutIntensity.Value),
            Exposure = Mathf.Clamp(_cfgExposure.Value, -2.5f, 2.5f),
            Temperature = Mathf.Clamp(_cfgTemperature.Value, -1f, 1f),
            Tint = Mathf.Clamp(_cfgTint.Value, -1f, 1f),
            Contrast = Mathf.Clamp(_cfgContrast.Value, 0.5f, 1.8f),
            Saturation = Mathf.Clamp(_cfgSaturation.Value, 0f, 2f),
            Gamma = Mathf.Clamp(_cfgGamma.Value, 0.5f, 1.8f),
            AutoExposureEnabled = _cfgAutoExp.Value,
            AutoExposureSpeed = Mathf.Clamp(_cfgAutoExpSpeed.Value, 0.3f, 6f),
            AutoExposureMinEv = Mathf.Clamp(_cfgAutoExpMinEv.Value, -3f, 0f),
            AutoExposureMaxEv = Mathf.Clamp(_cfgAutoExpMaxEv.Value, 0f, 3f),
            LocalExposureEnabled = _cfgLocalExp.Value,
            LocalShadowLift = Mathf.Clamp01(_cfgLocalShadowLift.Value),
            LocalHighlightCompress = Mathf.Clamp01(_cfgLocalHighlightCompress.Value),
            Language = string.Equals(_cfgLanguage.Value, "RU", StringComparison.OrdinalIgnoreCase) ? "RU" : "EN"
        };

        private void SaveStateToConfig()
        {
            _activeLut = _loader.FindByName(_state.SelectedLutName);
            _cfgEnabled.Value = _state.Enabled;
            _cfgOverrideVanilla.Value = _state.OverrideVanillaGrading;
            _cfgTonemapper.Value = _state.Tonemapper;
            _cfgLutName.Value = _state.SelectedLutName;
            _cfgLutIntensity.Value = _state.LutIntensity;
            _cfgExposure.Value = _state.Exposure;
            _cfgTemperature.Value = _state.Temperature;
            _cfgTint.Value = _state.Tint;
            _cfgContrast.Value = _state.Contrast;
            _cfgSaturation.Value = _state.Saturation;
            _cfgGamma.Value = _state.Gamma;
            _cfgAutoExp.Value = _state.AutoExposureEnabled;
            _cfgAutoExpSpeed.Value = _state.AutoExposureSpeed;
            _cfgAutoExpMinEv.Value = _state.AutoExposureMinEv;
            _cfgAutoExpMaxEv.Value = _state.AutoExposureMaxEv;
            _cfgLocalExp.Value = _state.LocalExposureEnabled;
            _cfgLocalShadowLift.Value = _state.LocalShadowLift;
            _cfgLocalHighlightCompress.Value = _state.LocalHighlightCompress;
            _cfgLanguage.Value = _state.Language;

            _configDirty = true;
            _nextConfigSaveTime = Time.unscaledTime + ConfigSaveDebounceSeconds;
        }

        private void FlushConfigIfNeeded(bool force)
        {
            if (!_configDirty) return;
            if (!force && Time.unscaledTime < _nextConfigSaveTime) return;
            _configDirty = false;
            try { Config.Save(); } catch { }
        }

        private void ReloadLuts()
        {
            _loader.Reload();
            _activeLut = _loader.FindByName(_state.SelectedLutName);
        }

        private void Update()
        {
            if (Input.GetKeyDown(_toggleKey.Value))
            {
                _window.IsOpen = !_window.IsOpen;
                useGUILayout = _window.IsOpen;
            }
        }

        private void LateUpdate()
        {
            if (!_window.IsOpen)
            {
                _state.BeforeHold = false;
                if (useGUILayout) useGUILayout = false;
            }

            Camera cam = TryGetBoardCamera();
            _renderer.Sync(cam, _state, _activeLut);
            FlushConfigIfNeeded(false);
        }

        private void OnGUI()
        {
            if (!_window.IsOpen) return;
            _window.Draw();
            if (!_window.IsOpen)
                useGUILayout = false;
        }

        private static Camera TryGetBoardCamera()
        {
            if (BoardSessionManager.HasInstance && BoardSessionManager.InBoard && CameraController.HasInstance)
            {
                var cam = CameraController.GetCamera();
                if (cam != null) return cam;
            }
            return Camera.main;
        }

        private void OnDestroy()
        {
            FlushConfigIfNeeded(true);
            _renderer?.Dispose();
            _loader?.Dispose();
            _window?.Dispose();
            _loginBadge?.Dispose();
        }
    }
}

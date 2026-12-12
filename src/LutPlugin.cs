using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TSCustomLut
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [DefaultExecutionOrder(500)]
    public sealed class LutPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.g4ndja.tscustomlut";
        public const string PluginName = "TSCustomLut";
        public const string PluginVersion = "1.0.1";

        private const float ConfigSaveDebounceSeconds = 0.4f;

        private ConfigEntry<KeyCode> _toggleKey;
        private ConfigEntry<bool> _cfgEnabled;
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
        private ConfigEntry<float> _cfgAutoExpSpeedBright;
        private ConfigEntry<float> _cfgAutoExpSpeedDark;
        private ConfigEntry<float> _cfgAutoExpLowPct;
        private ConfigEntry<float> _cfgAutoExpHighPct;
        private ConfigEntry<float> _cfgAutoExpBias;
        private ConfigEntry<float> _cfgAutoExpMinEv;
        private ConfigEntry<float> _cfgAutoExpMaxEv;
        private ConfigEntry<bool> _cfgLocalExp;
        private ConfigEntry<float> _cfgLocalShadowLift;
        private ConfigEntry<float> _cfgLocalHighlightCompress;
        private ConfigEntry<float> _cfgLocalDetail;
        private ConfigEntry<bool> _cfgIndoorEnabled;
        private ConfigEntry<float> _cfgIndoorDarkenEv;
        private ConfigEntry<float> _cfgIndoorTorchPreserve;
        private ConfigEntry<bool> _cfgShadowTintEnabled;
        private ConfigEntry<float> _cfgAmbientNeutralizeStrength;
        private ConfigEntry<float> _cfgShadowTintStrength;
        private ConfigEntry<string> _cfgLanguage;
        private ConfigEntry<float> _cfgWindowX;
        private ConfigEntry<float> _cfgWindowY;

        private LutState _state;
        private LutLoader _loader;
        private LutRenderer _renderer;
        private LutWindow _window;
        private LoginModBadge _loginBadge;
        private AmbientRestoreHook _restoreHook;
        private LutEntry _activeLut;

        private bool _configDirty;
        private bool _suppressConfigEvent;
        private float _nextConfigSaveTime;

        private void Awake()
        {
            AppStateManager.UsingCodeInjection = true;
            _loginBadge = new LoginModBadge(PluginName, PluginVersion, Logger);

            // Prevent per-frame disk writes while dragging sliders; we flush via debounce
            Config.SaveOnConfigSet = false;
            BindConfig();
            Config.Save();
            _state = new LutState();
            ApplyConfigToState();
            Config.SettingChanged += OnConfigSettingChanged;

            string pluginDir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
            string configLutDir = Path.Combine(Paths.ConfigPath, PluginName, "LUTs");
            string legacyLutDir = Path.Combine(pluginDir, "LUTs");
            _loader = new LutLoader(configLutDir, legacyLutDir, Logger);
            _activeLut = _loader.FindByName(_state.SelectedLutName);
            _renderer = new LutRenderer(Logger);
            _restoreHook = gameObject.AddComponent<AmbientRestoreHook>();
            _restoreHook.Init(_renderer.RestoreEnvironmentBeforeUpdate);
            _window = new LutWindow(_state, _loader, SaveStateToConfig, ReloadLuts);

            useGUILayout = false;
            Logger.LogInfo($"{PluginName} v{PluginVersion} initialized (hotkey: {_toggleKey.Value}).");
        }

        private void BindConfig()
        {
            _toggleKey = Config.Bind("General", "ToggleKey", KeyCode.F4, "Hotkey to open/close the TSCustomLut window.");
            _cfgLanguage = Config.Bind("General", "Language", "EN", "UI language (EN or RU).");
            _cfgWindowX = Config.Bind("UI", "WindowX", -1f, "Saved window X position (-1 = default left-center).");
            _cfgWindowY = Config.Bind("UI", "WindowY", -1f, "Saved window Y position (-1 = default left-center).");
            _cfgEnabled = Config.Bind("Grading", "Enabled", true, "Enable custom tonemapping and 3D LUT color grading.");
            _cfgTonemapper = Config.Bind("Grading", "Tonemapper", TonemapperMode.ACESFilmic, "HDR tonemapper (ACESFilmic, AgXBase, AgXPunchy, Vanilla).");
            _cfgLutName = Config.Bind("Grading", "SelectedLut", "None", "Name of the active 3D LUT.");
            _cfgLutIntensity = Config.Bind("Grading", "LutIntensity", 1.0f, new ConfigDescription("3D LUT blend strength.", new AcceptableValueRange<float>(0f, 1f)));
            _cfgExposure = Config.Bind("Grading", "Exposure", 0.0f, new ConfigDescription("Exposure adjustment in EV stops.", new AcceptableValueRange<float>(-2.5f, 2.5f)));
            _cfgTemperature = Config.Bind("Grading", "Temperature", 0.0f, new ConfigDescription("White balance temperature.", new AcceptableValueRange<float>(-1f, 1f)));
            _cfgTint = Config.Bind("Grading", "Tint", 0.0f, new ConfigDescription("White balance tint.", new AcceptableValueRange<float>(-1f, 1f)));
            _cfgContrast = Config.Bind("Grading", "Contrast", 1.0f, new ConfigDescription("Contrast multiplier.", new AcceptableValueRange<float>(0.5f, 1.8f)));
            _cfgSaturation = Config.Bind("Grading", "Saturation", 1.0f, new ConfigDescription("Saturation multiplier.", new AcceptableValueRange<float>(0f, 2f)));
            _cfgGamma = Config.Bind("Grading", "Gamma", 1.0f, new ConfigDescription("Gamma correction.", new AcceptableValueRange<float>(0.5f, 1.8f)));
            _cfgAutoExp = Config.Bind("Exposure", "AutoExposure", true, "Enable 64-bin GPU log-luminance histogram eye adaptation (auto exposure).");
            _cfgAutoExpSpeedBright = Config.Bind("Exposure", "AutoExposureSpeedBright", 3.0f, new ConfigDescription("Shared auto/local adaptation speed when moving dark -> bright.", new AcceptableValueRange<float>(0.3f, 8f)));
            _cfgAutoExpSpeedDark = Config.Bind("Exposure", "AutoExposureSpeedDark", 1.2f, new ConfigDescription("Shared auto/local adaptation speed when moving bright -> dark.", new AcceptableValueRange<float>(0.2f, 6f)));
            _cfgAutoExpLowPct = Config.Bind("Exposure", "AutoExposureLowPercentile", 0.15f, new ConfigDescription("Shared auto/local histogram lower percentile cutoff (ignores darkest pixels).", new AcceptableValueRange<float>(0f, 0.85f)));
            _cfgAutoExpHighPct = Config.Bind("Exposure", "AutoExposureHighPercentile", 0.85f, new ConfigDescription("Shared auto/local histogram upper percentile cutoff (ignores brightest highlights).", new AcceptableValueRange<float>(0.15f, 1f)));
            _cfgAutoExpBias = Config.Bind("Exposure", "AutoExposureBias", 0.0f, new ConfigDescription("Auto exposure compensation in EV, applied before the min/max limits.", new AcceptableValueRange<float>(-1.5f, 1.5f)));
            _cfgAutoExpMinEv = Config.Bind("Exposure", "AutoExposureMinEv", -1.2f, new ConfigDescription("Minimum auto exposure EV offset.", new AcceptableValueRange<float>(-3f, 0f)));
            _cfgAutoExpMaxEv = Config.Bind("Exposure", "AutoExposureMaxEv", 0.65f, new ConfigDescription("Maximum auto exposure EV offset.", new AcceptableValueRange<float>(0f, 2f)));
            _cfgLocalExp = Config.Bind("Exposure", "LocalExposure", true, "Enable 3D Bilateral Grid local exposure (shadow lift / highlight compression).");
            _cfgLocalShadowLift = Config.Bind("Exposure", "LocalShadowLift", 0.45f, new ConfigDescription("Local shadow lift strength.", new AcceptableValueRange<float>(0f, 1f)));
            _cfgLocalHighlightCompress = Config.Bind("Exposure", "LocalHighlightCompress", 0.40f, new ConfigDescription("Local highlight compression strength.", new AcceptableValueRange<float>(0f, 1f)));
            _cfgLocalDetail = Config.Bind("Exposure", "LocalDetail", 1.0f, new ConfigDescription("Bilateral Grid micro-detail clarity (1.0 = neutral).", new AcceptableValueRange<float>(0.5f, 1.5f)));
            _cfgIndoorEnabled = Config.Bind("Exposure", "IndoorDarkening", true, "Darken ambient light inside roofed buildings and dungeons while preserving torches/fireplaces.");
            _cfgIndoorDarkenEv = Config.Bind("Exposure", "IndoorDarkenEv", 0.75f, new ConfigDescription("Indoor ambient darkening strength in EV.", new AcceptableValueRange<float>(0f, 2f)));
            _cfgIndoorTorchPreserve = Config.Bind("Exposure", "IndoorTorchPreserve", 0.75f, new ConfigDescription("How strongly bright torches/fireplaces resist indoor darkening.", new AcceptableValueRange<float>(0f, 1f)));
            _cfgShadowTintEnabled = Config.Bind("Exposure", "NeutralShadows", true, "Neutralize TaleSpire's cool cyan/blue-swamp cast in shadows while preserving warm skies and torches.");
            _cfgAmbientNeutralizeStrength = Config.Bind("Exposure", "AmbientNeutralizeStrength", 0.75f, new ConfigDescription("Strength of cool-tint neutralization on RenderSettings ambient/fog/indoor reflections (set 0 for shader-only mode).", new AcceptableValueRange<float>(0f, 1f)));
            _cfgShadowTintStrength = Config.Bind("Exposure", "ShadowTintStrength", 0.45f, new ConfigDescription("Strength of shader-level cool-tint cleanup in dark shadows (sky specular & residual fog).", new AcceptableValueRange<float>(0f, 1f)));
        }

        private void ApplyConfigToState()
        {
            float lowPct = Mathf.Clamp(_cfgAutoExpLowPct.Value, 0f, 0.85f);
            float highPct = Mathf.Clamp(_cfgAutoExpHighPct.Value, lowPct + 0.05f, 1f);

            _state.Enabled = _cfgEnabled.Value;
            _state.Tonemapper = Enum.IsDefined(typeof(TonemapperMode), _cfgTonemapper.Value) ? _cfgTonemapper.Value : TonemapperMode.ACESFilmic;
            _state.SelectedLutName = _cfgLutName.Value ?? "None";
            _state.LutIntensity = Mathf.Clamp01(_cfgLutIntensity.Value);
            _state.Exposure = Mathf.Clamp(_cfgExposure.Value, -2.5f, 2.5f);
            _state.Temperature = Mathf.Clamp(_cfgTemperature.Value, -1f, 1f);
            _state.Tint = Mathf.Clamp(_cfgTint.Value, -1f, 1f);
            _state.Contrast = Mathf.Clamp(_cfgContrast.Value, 0.5f, 1.8f);
            _state.Saturation = Mathf.Clamp(_cfgSaturation.Value, 0f, 2f);
            _state.Gamma = Mathf.Clamp(_cfgGamma.Value, 0.5f, 1.8f);
            _state.AutoExposureEnabled = _cfgAutoExp.Value;
            _state.AutoExposureSpeedBright = Mathf.Clamp(_cfgAutoExpSpeedBright.Value, 0.3f, 8f);
            _state.AutoExposureSpeedDark = Mathf.Clamp(_cfgAutoExpSpeedDark.Value, 0.2f, 6f);
            _state.AutoExposureLowPct = lowPct;
            _state.AutoExposureHighPct = highPct;
            _state.AutoExposureBias = Mathf.Clamp(_cfgAutoExpBias.Value, -1.5f, 1.5f);
            _state.AutoExposureMinEv = Mathf.Clamp(_cfgAutoExpMinEv.Value, -3f, 0f);
            _state.AutoExposureMaxEv = Mathf.Clamp(_cfgAutoExpMaxEv.Value, 0f, 2f);
            _state.LocalExposureEnabled = _cfgLocalExp.Value;
            _state.LocalShadowLift = Mathf.Clamp01(_cfgLocalShadowLift.Value);
            _state.LocalHighlightCompress = Mathf.Clamp01(_cfgLocalHighlightCompress.Value);
            _state.LocalDetail = Mathf.Clamp(_cfgLocalDetail.Value, 0.5f, 1.5f);
            _state.IndoorDarkeningEnabled = _cfgIndoorEnabled.Value;
            _state.IndoorDarkenEv = Mathf.Clamp(_cfgIndoorDarkenEv.Value, 0f, 2f);
            _state.IndoorTorchPreserve = Mathf.Clamp01(_cfgIndoorTorchPreserve.Value);
            _state.ShadowTintEnabled = _cfgShadowTintEnabled.Value;
            _state.AmbientNeutralizeStrength = Mathf.Clamp01(_cfgAmbientNeutralizeStrength.Value);
            _state.ShadowTintStrength = Mathf.Clamp01(_cfgShadowTintStrength.Value);
            _state.Language = string.Equals(_cfgLanguage.Value, "RU", StringComparison.OrdinalIgnoreCase) ? "RU" : "EN";
            _state.WindowX = _cfgWindowX.Value;
            _state.WindowY = _cfgWindowY.Value;

            if (_loader != null)
                _activeLut = _loader.FindByName(_state.SelectedLutName);
        }

        private void OnConfigSettingChanged(object sender, SettingChangedEventArgs e)
        {
            if (_suppressConfigEvent) return;
            ApplyConfigToState();
            if (e?.ChangedSetting == _cfgWindowX || e?.ChangedSetting == _cfgWindowY)
                _window?.ReloadPositionFromState();
            _configDirty = true;
            _nextConfigSaveTime = Time.unscaledTime + ConfigSaveDebounceSeconds;
        }

        private void SaveStateToConfig()
        {
            _activeLut = _loader.FindByName(_state.SelectedLutName);
            _suppressConfigEvent = true;
            try
            {
                _cfgEnabled.Value = _state.Enabled;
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
                _cfgAutoExpSpeedBright.Value = _state.AutoExposureSpeedBright;
                _cfgAutoExpSpeedDark.Value = _state.AutoExposureSpeedDark;
                _cfgAutoExpLowPct.Value = _state.AutoExposureLowPct;
                _cfgAutoExpHighPct.Value = _state.AutoExposureHighPct;
                _cfgAutoExpBias.Value = _state.AutoExposureBias;
                _cfgAutoExpMinEv.Value = _state.AutoExposureMinEv;
                _cfgAutoExpMaxEv.Value = _state.AutoExposureMaxEv;
                _cfgLocalExp.Value = _state.LocalExposureEnabled;
                _cfgLocalShadowLift.Value = _state.LocalShadowLift;
                _cfgLocalHighlightCompress.Value = _state.LocalHighlightCompress;
                _cfgLocalDetail.Value = _state.LocalDetail;
                _cfgIndoorEnabled.Value = _state.IndoorDarkeningEnabled;
                _cfgIndoorDarkenEv.Value = _state.IndoorDarkenEv;
                _cfgIndoorTorchPreserve.Value = _state.IndoorTorchPreserve;
                _cfgShadowTintEnabled.Value = _state.ShadowTintEnabled;
                _cfgAmbientNeutralizeStrength.Value = _state.AmbientNeutralizeStrength;
                _cfgShadowTintStrength.Value = _state.ShadowTintStrength;
                _cfgLanguage.Value = _state.Language;
                _cfgWindowX.Value = _state.WindowX;
                _cfgWindowY.Value = _state.WindowY;
            }
            finally
            {
                _suppressConfigEvent = false;
            }

            _configDirty = true;
            _nextConfigSaveTime = Time.unscaledTime + ConfigSaveDebounceSeconds;
        }

        private void FlushConfigIfNeeded(bool force)
        {
            if (!_configDirty) return;
            if (!force && Time.unscaledTime < _nextConfigSaveTime) return;
            _configDirty = false;
            try
            {
                Config.Save();
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to save TSCustomLut config: {ex.Message}");
            }
        }

        private void ReloadLuts()
        {
            _loader.Reload();
            _activeLut = _loader.FindByName(_state.SelectedLutName);
            if (!string.Equals(_state.SelectedLutName, _activeLut.Name, StringComparison.OrdinalIgnoreCase))
            {
                _state.SelectedLutName = _activeLut.Name;
                SaveStateToConfig();
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(_toggleKey.Value) && !IsModifierHeld() && GUIUtility.keyboardControl == 0 && !IsTypingInUi())
            {
                _window.IsOpen = !_window.IsOpen;
                useGUILayout = _window.IsOpen;
            }
        }

        private static bool IsModifierHeld()
        {
            return Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
                   Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                   Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        }

        private static bool IsTypingInUi()
        {
            var es = EventSystem.current;
            if (es == null) return false;
            var go = es.currentSelectedGameObject;
            if (go == null) return false;
            var tmp = go.GetComponent<TMP_InputField>();
            if (tmp != null && tmp.isFocused) return true;
            var ui = go.GetComponent<InputField>();
            return ui != null && ui.isFocused;
        }

        private void LateUpdate()
        {
            if (!_window.IsOpen)
            {
                _state.BeforeHold = false;
                if (useGUILayout) useGUILayout = false;
            }
            _window.SyncBlocker();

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
            // Never hook Login / Main Menu LDR cameras outside an active board
            if (!BoardSessionManager.HasInstance || !BoardSessionManager.InBoard ||
                BoardSessionManager.BoardPresentation == null || !BoardSessionManager.CurrentBoardInfo.IsValid)
                return null;

            if (CameraController.HasInstance)
            {
                var cam = CameraController.GetCamera();
                if (cam != null && cam.isActiveAndEnabled) return cam;
            }

            var mainCam = Camera.main;
            return (mainCam != null && mainCam.isActiveAndEnabled && mainCam.allowHDR) ? mainCam : null;
        }

        private void OnDisable()
        {
            if (_window != null) _window.IsOpen = false;
            _renderer?.Suspend();
        }

        private void OnDestroy()
        {
            Config.SettingChanged -= OnConfigSettingChanged;
            FlushConfigIfNeeded(true);
            if (_restoreHook != null)
            {
                Destroy(_restoreHook);
                _restoreHook = null;
            }
            _renderer?.Dispose();
            _loader?.Dispose();
            _window?.Dispose();
            _loginBadge?.Dispose();
        }
    }
}

using System;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TSCustomLut
{
    internal sealed class LutWindow : IDisposable
    {
        private const int WindowId = 48192;
        private const int MaxCachedSliders = 24;
        private static readonly string VersionLabel = "v" + LutPlugin.PluginVersion;
        private static readonly GUIContent HoldBeforeEn = new GUIContent("Hold: Before");
        private static readonly GUIContent HoldBeforeRu = new GUIContent("Удерж.: До");
        private static readonly GUIContent SliderMeasureContent = new GUIContent("mmmm");

        // Pre-allocated GUILayoutOption arrays (zero per-frame OnGUI array allocations)
        private static readonly GUILayoutOption[] OptEmpty = Array.Empty<GUILayoutOption>();
        private static readonly GUILayoutOption[] OptH18 = { GUILayout.Height(18f) };
        private static readonly GUILayoutOption[] OptH20 = { GUILayout.Height(20f) };
        private static readonly GUILayoutOption[] OptH23 = { GUILayout.Height(23f) };
        private static readonly GUILayoutOption[] OptH24 = { GUILayout.Height(24f) };
        private static readonly GUILayoutOption[] OptEqualBtn24 = { GUILayout.Height(24f), GUILayout.MinWidth(120f) };
        private static readonly GUILayoutOption[] OptEqualBtn28 = { GUILayout.Height(28f), GUILayout.MinWidth(120f) };
        private static readonly GUILayoutOption[] OptDivider = { GUILayout.Height(1f), GUILayout.ExpandWidth(true) };
        private static readonly GUILayoutOption[] OptLangBtn = { GUILayout.Width(36f), GUILayout.Height(22f) };
        private static readonly GUILayoutOption[] OptCloseBtn = { GUILayout.Width(26f), GUILayout.Height(22f) };
        private static readonly GUILayoutOption[] OptAdvBtn = { GUILayout.Width(62f), GUILayout.Height(24f) };
        private static readonly GUILayoutOption[] OptAdvSmallBtn = { GUILayout.Width(62f), GUILayout.Height(20f) };
        private static readonly GUILayoutOption[] OptLutScroll = { GUILayout.Height(118f) };
        private static readonly GUILayoutOption[] OptSliderLabel = { GUILayout.Width(122f), GUILayout.Height(18f) };
        private static readonly GUILayoutOption[] OptSliderValue = { GUILayout.Width(46f), GUILayout.Height(18f) };
        private static readonly GUILayoutOption[] OptIndoorStatus = { GUILayout.Width(58f), GUILayout.Height(24f) };

        private struct CachedValueString
        {
            public float Value;
            public string Text;
            public bool Valid;
        }

        private readonly LutState _state;
        private readonly LutLoader _loader;
        private readonly Action _onChanged;
        private readonly Action _onReloadLuts;
        private readonly CachedValueString[] _sliderCache = new CachedValueString[MaxCachedSliders];
        private readonly WindowInputBlocker _inputBlocker = new WindowInputBlocker();

        private Rect _windowRect = new Rect(24f, 180f, 392f, 566f);
        private bool _positionInitialized;
        private Vector2 _mainScroll;
        private Vector2 _lutScroll;
        private bool _stylesReady;
        private bool _isOpen;
        private int _holdControlId;

        // Smart collapsible Advanced drawers (collapsed by default so main panel stays sleek & compact)
        private bool _advTonemapper;
        private bool _advAutoExp;
        private bool _advLocalExp;
        private bool _advIndoor;
        private bool _advShadowTint;

        // UI textures (created once, destroyed in Dispose)
        private Texture2D _texWindow;
        private Texture2D _texCard;
        private Texture2D _texSubCard;
        private Texture2D _texBtn;
        private Texture2D _texBtnHover;
        private Texture2D _texAccent;
        private Texture2D _texAccentHover;
        private Texture2D _texAdvActive;
        private Texture2D _texDivider;
        private Texture2D _texSliderTrack;
        private Texture2D _texSliderThumb;
        private Texture2D _texSliderThumbActive;
        private Font _font;

        private GUIStyle _winStyle;
        private GUIStyle _cardStyle;
        private GUIStyle _subCardStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _versionStyle;
        private GUIStyle _sectionTitleStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _valueStyle;
        private GUIStyle _statusOnStyle;
        private GUIStyle _statusMutedStyle;
        private GUIStyle _btnStyle;
        private GUIStyle _btnSelectedStyle;
        private GUIStyle _advBtnStyle;
        private GUIStyle _advBtnOpenStyle;
        private GUIStyle _smallBtnStyle;
        private GUIStyle _dividerStyle;
        private GUIStyle _sliderStyle;
        private GUIStyle _sliderThumbStyle;

        public bool IsOpen
        {
            get => _isOpen;
            set
            {
                bool wasOpen = _isOpen;
                _isOpen = value;
                if (!_isOpen)
                {
                    if (wasOpen && GUIUtility.hotControl != 0)
                        GUIUtility.hotControl = 0;
                    _state.BeforeHold = false;
                    _inputBlocker.Sync(false, _windowRect);
                }
                else
                {
                    EnsureWindowPosition();
                    _inputBlocker.Sync(true, _windowRect);
                }
            }
        }

        public void ReloadPositionFromState()
        {
            _positionInitialized = false;
            EnsureWindowPosition();
            _inputBlocker.Sync(_isOpen, _windowRect);
        }

        public void SyncBlocker()
        {
            if (_isOpen)
                EnsureWindowPosition();
            _inputBlocker.Sync(_isOpen, _windowRect);
        }

        private float ComputeDesiredHeight()
        {
            float desiredHeight = 566f;
            if (_advTonemapper) desiredHeight += 122f;
            if (_advAutoExp) desiredHeight += _state.HistogramAvailable ? 184f : 144f;
            if (_advLocalExp) desiredHeight += 100f;
            if (_advIndoor) desiredHeight += 60f;
            if (_advShadowTint) desiredHeight += 60f;
            float maxHeight = Mathf.Max(320f, Screen.height - 60f);
            return Mathf.Min(desiredHeight, maxHeight);
        }

        private void EnsureWindowPosition()
        {
            _windowRect.height = ComputeDesiredHeight();
            if (!_positionInitialized)
            {
                _positionInitialized = true;
                if (_state.WindowX >= 0f && _state.WindowY >= 0f)
                {
                    _windowRect.x = _state.WindowX;
                    _windowRect.y = _state.WindowY;
                }
                else
                {
                    // First launch: place cleanly on the left side, vertically centered
                    _windowRect.x = 24f;
                    _windowRect.y = Mathf.Max(20f, Mathf.Round((Screen.height - _windowRect.height) * 0.5f));
                }
            }

            _windowRect.x = Mathf.Clamp(_windowRect.x, 0f, Mathf.Max(0f, Screen.width - _windowRect.width));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 0f, Mathf.Max(0f, Screen.height - _windowRect.height));
        }

        public LutWindow(LutState state, LutLoader loader, Action onChanged, Action onReloadLuts)
        {
            _state = state;
            _loader = loader;
            _onChanged = onChanged;
            _onReloadLuts = onReloadLuts;
        }

        private bool IsRu => string.Equals(_state.Language, "RU", StringComparison.OrdinalIgnoreCase);
        private string T(string en, string ru) => IsRu ? ru : en;

        public void Draw()
        {
            if (!_isOpen)
            {
                _state.BeforeHold = false;
                return;
            }

            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            {
                IsOpen = false;
                Event.current.Use();
                return;
            }

            EnsureStyles();
            EnsureWindowPosition();

            float prevX = _windowRect.x;
            float prevY = _windowRect.y;

            _windowRect = GUI.Window(WindowId, _windowRect, DrawContents, string.Empty, _winStyle);
            EnsureWindowPosition();

            if (Mathf.Abs(_windowRect.x - prevX) > 0.1f || Mathf.Abs(_windowRect.y - prevY) > 0.1f)
            {
                _state.WindowX = _windowRect.x;
                _state.WindowY = _windowRect.y;
                _onChanged?.Invoke();
            }

            _inputBlocker.Sync(_isOpen, _windowRect);
        }

        private void DrawContents(int id)
        {
            bool changed = false;

            // Header bar (pinned outside scroll view so dragging & closing always work)
            GUILayout.BeginHorizontal();
            GUILayout.Label("TSCustomLut", _headerStyle);
            GUILayout.Space(4f);
            GUILayout.Label(VersionLabel, _versionStyle, OptH20);
            GUILayout.FlexibleSpace();

            if (GUILayout.Button(_state.Language, _smallBtnStyle, OptLangBtn))
            {
                _state.Language = IsRu ? "EN" : "RU";
                changed = true;
            }
            GUILayout.Space(3f);
            if (GUILayout.Button("×", _smallBtnStyle, OptCloseBtn))
            {
                IsOpen = false;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(5f);
            GUILayout.Box(GUIContent.none, _dividerStyle, OptDivider);
            GUILayout.Space(7f);

            _mainScroll = GUILayout.BeginScrollView(_mainScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUI.skin.scrollView);

            // Card 1: Master Effect Toggle + Hold: Before
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                _state.Enabled ? T("Effect: ON", "Эффект: ВКЛ") : T("Effect: OFF", "Эффект: ВЫКЛ"),
                _state.Enabled ? _btnSelectedStyle : _btnStyle, OptEqualBtn28))
            {
                _state.Enabled = !_state.Enabled;
                changed = true;
            }
            GUILayout.Space(4f);
            DrawHoldBeforeButton();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(7f);

            // Card 2: HDR Tonemapper + Exposure + Collapsible Advanced Color Grading
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.BeginHorizontal();
            string title = _state.Path switch
            {
                GradingPath.Hdr => T("HDR Tonemapper", "HDR Тонемаппер"),
                GradingPath.Vanilla => T("Vanilla grading", "Цвет игры"),
                GradingPath.Display => T("LDR fallback", "Резервный LDR"),
                _ => T("Tonemapper", "Тонемаппер")
            };
            GUILayout.Label(title, _sectionTitleStyle, OptH20);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(T("Reset All", "Сброс всех"), _smallBtnStyle, OptH20))
            {
                _state.ResetGrading();
                _lutScroll = Vector2.zero;
                changed = true;
            }
            GUILayout.Space(3f);
            DrawAdvToggle(ref _advTonemapper, OptAdvSmallBtn);
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            changed |= DrawTonemapButton("ACES Filmic", TonemapperMode.ACESFilmic);
            GUILayout.Space(3f);
            changed |= DrawTonemapButton("AgX", TonemapperMode.AgXBase);
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            GUILayout.BeginHorizontal();
            changed |= DrawTonemapButton("AgX Punchy", TonemapperMode.AgXPunchy);
            GUILayout.Space(3f);
            changed |= DrawTonemapButton("Vanilla", TonemapperMode.Vanilla);
            GUILayout.EndHorizontal();

            GUILayout.Space(5f);
            changed |= DrawSlider(0, T("Exposure (EV)", "Экспозиция (EV)"), ref _state.Exposure, -2.5f, 2.5f, 0.0f, "+0.00;-0.00;0.00");

            if (_advTonemapper)
            {
                GUILayout.Space(4f);
                GUILayout.BeginVertical(_subCardStyle);
                changed |= DrawSlider(1, T("Temperature", "Температура"), ref _state.Temperature, -1f, 1f, 0.0f, "+0.00;-0.00;0.00");
                changed |= DrawSlider(2, T("Tint", "Оттенок"), ref _state.Tint, -1f, 1f, 0.0f, "+0.00;-0.00;0.00");
                changed |= DrawSlider(3, T("Contrast", "Контраст"), ref _state.Contrast, 0.5f, 1.8f, 1.0f, "0.00");
                changed |= DrawSlider(4, T("Saturation", "Насыщенность"), ref _state.Saturation, 0f, 2f, 1.0f, "0.00");
                changed |= DrawSlider(5, T("Gamma", "Гамма"), ref _state.Gamma, 0.5f, 1.8f, 1.0f, "0.00");
                GUILayout.EndVertical();
            }
            GUILayout.EndVertical();

            GUILayout.Space(7f);

            // Card 3: Exposure Pipeline (Auto / Local / Indoor) — each with its own Advanced drawer right next to it
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.Label(_state.MeterAvailable ? T("Smart Exposure", "Умная экспозиция")
                : T("Meter unavailable • Manual EV", "Замер недоступен • Ручной EV"), _sectionTitleStyle, OptH18);
            bool controlsEnabled = GUI.enabled;
            GUI.enabled = controlsEnabled && _state.MeterAvailable;
            GUILayout.Space(4f);

            // Row 1: Auto Exposure + Adv
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                _state.AutoExposureEnabled ? T("Auto Exposure: ON", "Автоэкспозиция: ВКЛ") : T("Auto Exposure: OFF", "Автоэкспозиция: ВЫКЛ"),
                _state.AutoExposureEnabled ? _btnSelectedStyle : _btnStyle, OptH24))
            {
                _state.AutoExposureEnabled = !_state.AutoExposureEnabled;
                changed = true;
            }
            GUILayout.Space(4f);
            DrawAdvToggle(ref _advAutoExp, OptAdvBtn);
            GUILayout.EndHorizontal();

            if (_advAutoExp)
            {
                GUILayout.Space(3f);
                GUILayout.BeginVertical(_subCardStyle);
                changed |= DrawSlider(6, T("Auto Bias (EV)", "Смещение авто"), ref _state.AutoExposureBias, -1.5f, 1.5f, 0.0f, "+0.0;-0.0;0.0");
                changed |= DrawSlider(11, T("Min EV", "Мин. EV"), ref _state.AutoExposureMinEv, -3f, 0f, -1.2f, "+0.0;-0.0;0.0");
                changed |= DrawSlider(12, T("Max EV", "Макс. EV"), ref _state.AutoExposureMaxEv, 0f, 2f, 0.65f, "+0.0;-0.0;0.0");
                GUILayout.Label(_state.HistogramAvailable
                    ? T("Auto + Local metering · Histogram", "Замер авто и локальной · Гистограмма")
                    : T("Auto + Local metering · 16 samples", "Замер авто и локальной · 16 проб"), _statusMutedStyle, OptH18);
                changed |= DrawSlider(7, T("Speed Bright", "Скор. на свет"), ref _state.AutoExposureSpeedBright, 0.3f, 8f, 3.0f, "0.0");
                changed |= DrawSlider(8, T("Speed Dark", "Скор. в тень"), ref _state.AutoExposureSpeedDark, 0.2f, 6f, 1.2f, "0.0");
                if (_state.HistogramAvailable)
                {
                    if (DrawSlider(9, T("Hist Low %", "Нижн. отсечка"), ref _state.AutoExposureLowPct, 0f, 0.85f, 0.15f, "P0"))
                    {
                        if (_state.AutoExposureHighPct < _state.AutoExposureLowPct + 0.05f)
                            _state.AutoExposureHighPct = Mathf.Min(1f, _state.AutoExposureLowPct + 0.05f);
                        changed = true;
                    }
                    if (DrawSlider(10, T("Hist High %", "Верхн. отсечка"), ref _state.AutoExposureHighPct, 0.15f, 1f, 0.85f, "P0"))
                    {
                        if (_state.AutoExposureLowPct > _state.AutoExposureHighPct - 0.05f)
                            _state.AutoExposureLowPct = Mathf.Max(0f, _state.AutoExposureHighPct - 0.05f);
                        changed = true;
                    }
                }
                GUILayout.EndVertical();
            }

            GUILayout.Space(4f);

            // Row 2: Local Exposure (3D Bilateral Grid) + Adv
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                _state.LocalExposureEnabled ? T("Local Exposure: ON", "Лок. экспозиция: ВКЛ") : T("Local Exposure: OFF", "Лок. экспозиция: ВЫКЛ"),
                _state.LocalExposureEnabled ? _btnSelectedStyle : _btnStyle, OptH24))
            {
                _state.LocalExposureEnabled = !_state.LocalExposureEnabled;
                changed = true;
            }
            GUILayout.Space(4f);
            DrawAdvToggle(ref _advLocalExp, OptAdvBtn);
            GUILayout.EndHorizontal();

            if (_advLocalExp)
            {
                GUILayout.Space(3f);
                GUILayout.BeginVertical(_subCardStyle);
                GUILayout.Label(_state.LocalGridAvailable ? T("Bilateral grid", "Билатеральная сетка")
                    : T("2D blur", "Двумерное размытие"), _statusMutedStyle, OptH18);
                changed |= DrawSlider(13, T("Shadow Lift", "Подъём теней"), ref _state.LocalShadowLift, 0f, 1f, 0.45f, "P0");
                changed |= DrawSlider(14, T("Highlight Comp.", "Сжатие светов"), ref _state.LocalHighlightCompress, 0f, 1f, 0.40f, "P0");
                if (_state.LocalGridAvailable)
                    changed |= DrawSlider(15, T("Detail Clarity", "Чёткость деталей"), ref _state.LocalDetail, 0.5f, 1.5f, 1.0f, "0.00");
                GUILayout.EndVertical();
            }

            GUILayout.Space(4f);

            GUI.enabled = controlsEnabled;

            // Row 3: Indoor Darkening + live status + Adv
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                _state.IndoorDarkeningEnabled ? T("Indoor Darkening: ON", "Затемнение комнат: ВКЛ") : T("Indoor Darkening: OFF", "Затемнение комнат: ВЫКЛ"),
                _state.IndoorDarkeningEnabled ? _btnSelectedStyle : _btnStyle, OptH24))
            {
                _state.IndoorDarkeningEnabled = !_state.IndoorDarkeningEnabled;
                changed = true;
            }
            if (_state.IndoorDarkeningEnabled)
            {
                bool isIndoors = _state.CurrentIndoorFactor >= 0.15f;
                string status = _state.CurrentIndoorFactor >= 0.65f
                    ? T("Indoors", "Внутри")
                    : (isIndoors ? T("Partial", "Навес") : T("Outdoors", "Улица"));
                GUILayout.Label(status, isIndoors ? _statusOnStyle : _statusMutedStyle, OptIndoorStatus);
            }
            GUILayout.Space(4f);
            DrawAdvToggle(ref _advIndoor, OptAdvBtn);
            GUILayout.EndHorizontal();

            if (_advIndoor)
            {
                GUILayout.Space(3f);
                GUILayout.BeginVertical(_subCardStyle);
                changed |= DrawSlider(16, T("Indoor Darken", "Затемнение (EV)"), ref _state.IndoorDarkenEv, 0f, 2f, 0.75f, "0.00");
                changed |= DrawSlider(17, T("Torch Preserve", "Сохранение огней"), ref _state.IndoorTorchPreserve, 0f, 1f, 0.75f, "P0");
                GUILayout.EndVertical();
            }

            GUILayout.Space(4f);

            // Row 4: Neutral Shadows (ambient + shadow cool-tint cleanup) + Adv
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                _state.ShadowTintEnabled ? T("Neutral Shadows: ON", "Нейтр. тени: ВКЛ") : T("Neutral Shadows: OFF", "Нейтр. тени: ВЫКЛ"),
                _state.ShadowTintEnabled ? _btnSelectedStyle : _btnStyle, OptH24))
            {
                _state.ShadowTintEnabled = !_state.ShadowTintEnabled;
                changed = true;
            }
            GUILayout.Space(4f);
            DrawAdvToggle(ref _advShadowTint, OptAdvBtn);
            GUILayout.EndHorizontal();

            if (_advShadowTint)
            {
                GUILayout.Space(3f);
                GUILayout.BeginVertical(_subCardStyle);
                changed |= DrawSlider(19, T("Ambient Fix", "Фикс ambient"), ref _state.AmbientNeutralizeStrength, 0f, 1f, 0.75f, "P0");
                changed |= DrawSlider(20, T("Shadow Tint", "Тинт в тенях"), ref _state.ShadowTintStrength, 0f, 1f, 0.45f, "P0");
                GUILayout.EndVertical();
            }
            GUILayout.EndVertical();

            GUILayout.Space(7f);

            // Card 4: Custom 3D LUTs
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("3D LUT (.cube / .png)", "3D LUT (.cube / .png)"), _sectionTitleStyle, OptH20);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(T("Reload", "Обновить"), _smallBtnStyle, OptH20))
            {
                _onReloadLuts?.Invoke();
            }
            GUILayout.Space(3f);
            if (GUILayout.Button(T("Folder", "Папка"), _smallBtnStyle, OptH20))
            {
                _loader.EnsureDirectory();
                try
                {
                    using var _ = Process.Start("explorer.exe", $"\"{_loader.LutDirectory}\"");
                }
                catch { }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            _lutScroll = GUILayout.BeginScrollView(_lutScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUI.skin.scrollView, OptLutScroll);
            var entries = _loader.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                bool selected = string.Equals(_state.SelectedLutName, entry.Name, StringComparison.OrdinalIgnoreCase);
                string label = entry.Size > 0 ? entry.DisplayLabel : T("None (No LUT)", "Нет (без LUT)");
                if (GUILayout.Button(label, selected ? _btnSelectedStyle : _btnStyle, OptH23))
                {
                    _state.SelectedLutName = entry.Name;
                    changed = true;
                }
            }
            GUILayout.EndScrollView();

            GUILayout.Space(4f);
            changed |= DrawSlider(18, T("LUT Intensity", "Сила LUT"), ref _state.LutIntensity, 0f, 1f, 1.0f, "P0");
            GUILayout.EndVertical();

            GUILayout.EndScrollView();

            if (changed)
                _onChanged?.Invoke();

            GUI.DragWindow(new Rect(0f, 0f, _windowRect.width, 32f));
        }

        private void DrawAdvToggle(ref bool expanded, GUILayoutOption[] opts)
        {
            string text = expanded ? T("Adv ▴", "Доп ▴") : T("Adv ▾", "Доп ▾");
            if (GUILayout.Button(text, expanded ? _advBtnOpenStyle : _advBtnStyle, opts))
                expanded = !expanded;
        }

        private void DrawHoldBeforeButton()
        {
            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            _holdControlId = controlId;
            GUIContent content = IsRu ? HoldBeforeRu : HoldBeforeEn;
            Rect rect = GUILayoutUtility.GetRect(content, _btnStyle, OptEqualBtn28);
            Event ev = Event.current;

            switch (ev.type)
            {
                case EventType.MouseDown:
                    if (ev.button == 0 && GUIUtility.hotControl == 0 && rect.Contains(ev.mousePosition))
                    {
                        GUIUtility.hotControl = controlId;
                        _state.BeforeHold = true;
                        ev.Use();
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == controlId)
                    {
                        ev.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        _state.BeforeHold = false;
                        ev.Use();
                    }
                    break;

                case EventType.Repaint:
                    if (GUIUtility.hotControl == controlId && !Input.GetMouseButton(0))
                    {
                        GUIUtility.hotControl = 0;
                        _state.BeforeHold = false;
                    }
                    bool activeHold = GUIUtility.hotControl == controlId;
                    _state.BeforeHold = activeHold;
                    GUIStyle style = activeHold ? _btnSelectedStyle : _btnStyle;
                    style.Draw(rect, content, rect.Contains(ev.mousePosition), activeHold, false, false);
                    break;
            }
        }

        private bool DrawTonemapButton(string label, TonemapperMode mode)
        {
            bool selected = _state.Tonemapper == mode;
            if (GUILayout.Button(label, selected ? _btnSelectedStyle : _btnStyle, OptEqualBtn24))
            {
                _state.Tonemapper = mode;
                return true;
            }
            return false;
        }

        private bool DrawSlider(int slot, string label, ref float value, float min, float max, float defaultValue, string fmt)
        {
            GUILayout.BeginHorizontal(OptEmpty);
            GUILayout.Label(label, _labelStyle, OptSliderLabel);
            Rect labelRect = GUILayoutUtility.GetLastRect();
            Rect sliderRect = GUILayoutUtility.GetRect(SliderMeasureContent, _sliderStyle);

            // Intercept RMB over slider track/thumb BEFORE GUI.HorizontalSlider (Unity's SliderHandler consumes RMB!)
            Event ev = Event.current;
            bool resetRequested = false;
            if (ev.type == EventType.MouseDown && ev.button == 1 && sliderRect.Contains(ev.mousePosition))
            {
                ev.Use();
                resetRequested = true;
            }

            float next = GUI.HorizontalSlider(sliderRect, value, min, max, _sliderStyle, _sliderThumbStyle);
            string formatted = FormatCached(slot, resetRequested ? defaultValue : next, fmt);
            GUILayout.Label(formatted, _valueStyle, OptSliderValue);
            Rect valRect = GUILayoutUtility.GetLastRect();
            GUILayout.EndHorizontal();

            // Also support RMB on the label or numeric value readout
            if (!resetRequested && ev.type == EventType.MouseDown && ev.button == 1)
            {
                float yMin = Mathf.Min(labelRect.yMin, sliderRect.yMin);
                float yMax = Mathf.Max(labelRect.yMax, sliderRect.yMax);
                var rowRect = new Rect(labelRect.xMin, yMin, valRect.xMax - labelRect.xMin, yMax - yMin);
                if (rowRect.Contains(ev.mousePosition))
                {
                    ev.Use();
                    resetRequested = true;
                }
            }

            if (resetRequested)
            {
                if (!Mathf.Approximately(value, defaultValue))
                {
                    value = defaultValue;
                    return true;
                }
                return false;
            }

            if (!Mathf.Approximately(next, value))
            {
                value = next;
                return true;
            }
            return false;
        }

        private string FormatCached(int slot, float val, string fmt)
        {
            if (slot < 0 || slot >= _sliderCache.Length)
                return FormatValue(val, fmt);
            ref CachedValueString entry = ref _sliderCache[slot];
            if (!entry.Valid || !Mathf.Approximately(entry.Value, val))
            {
                entry.Value = val;
                entry.Text = FormatValue(val, fmt);
                entry.Valid = true;
            }
            return entry.Text;
        }

        private static string FormatValue(float val, string fmt)
        {
            float clean = Mathf.Abs(val) < 0.0005f ? 0f : val;
            string text = clean.ToString(fmt, CultureInfo.InvariantCulture);
            if (text == "-0.00") return "0.00";
            if (text == "-0.0") return "0.0";
            return text;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _texWindow = MakeBorderedTex(new Color32(17, 22, 31, 248), new Color32(58, 76, 102, 255));
            _texCard = MakeBorderedTex(new Color32(26, 34, 46, 255), new Color32(44, 58, 78, 255));
            _texSubCard = MakeBorderedTex(new Color32(20, 27, 37, 255), new Color32(40, 52, 70, 255));
            _texBtn = MakeBorderedTex(new Color32(34, 45, 60, 255), new Color32(52, 68, 90, 255));
            _texBtnHover = MakeBorderedTex(new Color32(44, 58, 77, 255), new Color32(72, 95, 125, 255));
            _texAccent = MakeBorderedTex(new Color32(44, 96, 144, 255), new Color32(82, 146, 202, 255));
            _texAccentHover = MakeBorderedTex(new Color32(54, 112, 166, 255), new Color32(98, 164, 220, 255));
            _texAdvActive = MakeBorderedTex(new Color32(39, 64, 92, 255), new Color32(72, 112, 152, 255));
            _texDivider = MakeSolidTex(new Color32(52, 68, 90, 180));
            _texSliderTrack = MakeSliderTrackTex();
            _texSliderThumb = MakeSliderThumbTex(new Color32(110, 174, 228, 255), new Color32(190, 224, 252, 255));
            _texSliderThumbActive = MakeSliderThumbTex(new Color32(146, 202, 248, 255), new Color32(235, 246, 255, 255));
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 13);

            var border1 = new RectOffset(1, 1, 1, 1);

            _winStyle = new GUIStyle(GUI.skin.window)
            {
                font = _font,
                border = border1,
                padding = new RectOffset(11, 11, 10, 11)
            };
            _winStyle.normal.background = _texWindow;
            _winStyle.onNormal.background = _texWindow;
            _winStyle.focused.background = _texWindow;
            _winStyle.onFocused.background = _texWindow;

            _cardStyle = new GUIStyle(GUI.skin.box)
            {
                border = border1,
                padding = new RectOffset(9, 9, 7, 7),
                margin = new RectOffset(0, 0, 0, 0)
            };
            _cardStyle.normal.background = _texCard;
            _cardStyle.focused.background = null;

            _subCardStyle = new GUIStyle(GUI.skin.box)
            {
                border = border1,
                padding = new RectOffset(8, 8, 6, 6),
                margin = new RectOffset(0, 0, 0, 0)
            };
            _subCardStyle.normal.background = _texSubCard;
            _subCardStyle.focused.background = null;

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };
            _headerStyle.normal.textColor = new Color32(242, 247, 254, 255);

            _versionStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft,
                margin = new RectOffset(0, 0, 1, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };
            _versionStyle.normal.textColor = new Color32(130, 152, 178, 255);

            _sectionTitleStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };
            _sectionTitleStyle.normal.textColor = new Color32(188, 208, 232, 255);

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                margin = new RectOffset(0, 0, 1, 1),
                padding = new RectOffset(0, 0, 0, 0)
            };
            _labelStyle.normal.textColor = new Color32(226, 235, 245, 255);

            _valueStyle = new GUIStyle(_labelStyle)
            {
                alignment = TextAnchor.MiddleRight
            };
            _valueStyle.normal.textColor = new Color32(166, 188, 212, 255);

            _statusOnStyle = new GUIStyle(_labelStyle)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                margin = new RectOffset(0, 0, 0, 0)
            };
            _statusOnStyle.normal.textColor = new Color32(132, 204, 255, 255);

            _statusMutedStyle = new GUIStyle(_labelStyle)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter,
                margin = new RectOffset(0, 0, 0, 0)
            };
            _statusMutedStyle.normal.textColor = new Color32(132, 150, 172, 255);

            _btnStyle = new GUIStyle(GUI.skin.button)
            {
                font = _font,
                fontSize = 12,
                border = border1,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Clip,
                padding = new RectOffset(6, 6, 2, 2),
                margin = new RectOffset(0, 0, 0, 0)
            };
            _btnStyle.normal.background = _texBtn;
            _btnStyle.normal.textColor = new Color32(224, 234, 245, 255);
            _btnStyle.hover.background = _texBtnHover;
            _btnStyle.hover.textColor = Color.white;
            _btnStyle.active.background = _texAccent;
            _btnStyle.active.textColor = Color.white;
            _btnStyle.focused.background = null;
            _btnStyle.onNormal.background = null;
            _btnStyle.onHover.background = null;
            _btnStyle.onActive.background = null;
            _btnStyle.onFocused.background = null;

            _btnSelectedStyle = new GUIStyle(_btnStyle);
            _btnSelectedStyle.normal.background = _texAccent;
            _btnSelectedStyle.normal.textColor = Color.white;
            _btnSelectedStyle.hover.background = _texAccentHover;
            _btnSelectedStyle.hover.textColor = Color.white;

            _advBtnStyle = new GUIStyle(_btnStyle)
            {
                fontSize = 11,
                padding = new RectOffset(4, 4, 2, 2)
            };
            _advBtnStyle.normal.textColor = new Color32(178, 198, 220, 255);

            _advBtnOpenStyle = new GUIStyle(_advBtnStyle);
            _advBtnOpenStyle.normal.background = _texAdvActive;
            _advBtnOpenStyle.normal.textColor = new Color32(225, 240, 255, 255);
            _advBtnOpenStyle.hover.background = _texAccent;

            _smallBtnStyle = new GUIStyle(_btnStyle)
            {
                fontSize = 11,
                padding = new RectOffset(6, 6, 2, 2)
            };

            _dividerStyle = new GUIStyle
            {
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };
            _dividerStyle.normal.background = _texDivider;

            _sliderStyle = new GUIStyle(GUI.skin.horizontalSlider)
            {
                fixedHeight = 14f,
                margin = new RectOffset(4, 4, 3, 3),
                padding = new RectOffset(0, 0, 0, 0),
                border = new RectOffset(1, 1, 0, 0),
                overflow = new RectOffset(0, 0, 0, 0)
            };
            _sliderStyle.normal.background = _texSliderTrack;
            _sliderStyle.focused.background = null;

            _sliderThumbStyle = new GUIStyle(GUI.skin.horizontalSliderThumb)
            {
                fixedWidth = 12f,
                fixedHeight = 14f,
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                border = new RectOffset(0, 0, 0, 0),
                overflow = new RectOffset(0, 0, 0, 0)
            };
            _sliderThumbStyle.normal.background = _texSliderThumb;
            _sliderThumbStyle.hover.background = _texSliderThumbActive;
            _sliderThumbStyle.active.background = _texSliderThumbActive;
            _sliderThumbStyle.focused.background = null;
        }

        private static Texture2D MakeSolidTex(Color32 color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeBorderedTex(Color32 fill, Color32 border)
        {
            var tex = new Texture2D(3, 3, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            for (int y = 0; y < 3; y++)
            {
                for (int x = 0; x < 3; x++)
                    tex.SetPixel(x, y, (x == 1 && y == 1) ? fill : border);
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeSliderTrackTex()
        {
            var tex = new Texture2D(4, 14, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            var clear = new Color32(0, 0, 0, 0);
            var border = new Color32(52, 68, 90, 255);
            var fill = new Color32(15, 20, 28, 255);
            for (int y = 0; y < 14; y++)
            {
                Color32 c = (y == 5 || y == 8) ? border : ((y == 6 || y == 7) ? fill : clear);
                for (int x = 0; x < 4; x++)
                    tex.SetPixel(x, y, c);
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeSliderThumbTex(Color32 fill, Color32 rim)
        {
            var tex = new Texture2D(12, 14, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            var clear = new Color32(0, 0, 0, 0);
            for (int y = 0; y < 14; y++)
            {
                for (int x = 0; x < 12; x++)
                {
                    float dx = (x - 5.5f) / 4.8f;
                    float dy = (y - 6.5f) / 5.4f;
                    float d2 = dx * dx + dy * dy;
                    if (d2 > 1.0f) tex.SetPixel(x, y, clear);
                    else if (d2 > 0.65f) tex.SetPixel(x, y, rim);
                    else tex.SetPixel(x, y, fill);
                }
            }
            tex.Apply();
            return tex;
        }

        public void Dispose()
        {
            _inputBlocker.Dispose();
            if (_texWindow != null) Object.Destroy(_texWindow);
            if (_texCard != null) Object.Destroy(_texCard);
            if (_texSubCard != null) Object.Destroy(_texSubCard);
            if (_texBtn != null) Object.Destroy(_texBtn);
            if (_texBtnHover != null) Object.Destroy(_texBtnHover);
            if (_texAccent != null) Object.Destroy(_texAccent);
            if (_texAccentHover != null) Object.Destroy(_texAccentHover);
            if (_texAdvActive != null) Object.Destroy(_texAdvActive);
            if (_texDivider != null) Object.Destroy(_texDivider);
            if (_texSliderTrack != null) Object.Destroy(_texSliderTrack);
            if (_texSliderThumb != null) Object.Destroy(_texSliderThumb);
            if (_texSliderThumbActive != null) Object.Destroy(_texSliderThumbActive);
            if (_font != null) Object.Destroy(_font);
        }
    }
}

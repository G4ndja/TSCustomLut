using System;
using System.Diagnostics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TSCustomLut
{
    internal sealed class LutWindow : IDisposable
    {
        private const int WindowId = 48192;

        private readonly LutState _state;
        private readonly LutLoader _loader;
        private readonly Action _onChanged;
        private readonly Action _onReloadLuts;

        private Rect _windowRect = new Rect(40f, 50f, 385f, 640f);
        private Vector2 _mainScroll;
        private Vector2 _lutScroll;
        private bool _stylesReady;
        private bool _isOpen;

        private Texture2D _texBg;
        private Texture2D _texCard;
        private Texture2D _texBtn;
        private Texture2D _texBtnHover;
        private Texture2D _texAccent;
        private Font _font;

        private GUIStyle _winStyle;
        private GUIStyle _cardStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _valueStyle;
        private GUIStyle _btnStyle;
        private GUIStyle _btnSelectedStyle;
        private GUIStyle _smallBtnStyle;

        public bool IsOpen
        {
            get => _isOpen;
            set
            {
                _isOpen = value;
                if (!_isOpen)
                    _state.BeforeHold = false;
            }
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

            // Dynamically adapt window height to expanded sections, capped to viewport height
            float desiredHeight = 682f;
            if (_state.SplitScreen) desiredHeight += 28f;
            if (_state.AutoExposureEnabled) desiredHeight += 178f;
            if (_state.LocalExposureEnabled) desiredHeight += 82f;
            if (_state.IndoorDarkeningEnabled) desiredHeight += 58f;
            float maxHeight = Mathf.Max(320f, Screen.height - 60f);
            _windowRect.height = Mathf.Min(desiredHeight, maxHeight);

            _windowRect.x = Mathf.Clamp(_windowRect.x, 0f, Mathf.Max(0f, Screen.width - _windowRect.width));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 0f, Mathf.Max(0f, Screen.height - _windowRect.height));

            _windowRect = GUI.Window(WindowId, _windowRect, DrawContents, string.Empty, _winStyle);
        }

        private void DrawContents(int id)
        {
            bool changed = false;

            // Header bar (pinned outside scroll view so drag & close always work)
            GUILayout.BeginHorizontal();
            GUILayout.Label("TSCustomLut", _headerStyle);
            GUILayout.FlexibleSpace();

            if (GUILayout.Button(_state.Language, _smallBtnStyle, GUILayout.Width(36f), GUILayout.Height(22f)))
            {
                _state.Language = IsRu ? "EN" : "RU";
                changed = true;
            }
            if (GUILayout.Button("×", _smallBtnStyle, GUILayout.Width(26f), GUILayout.Height(22f)))
            {
                IsOpen = false;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            _mainScroll = GUILayout.BeginScrollView(_mainScroll);

            // Master toggle + Before/After + Split-Screen
            GUILayout.BeginVertical(_cardStyle);
            if (GUILayout.Button(
                _state.Enabled ? T("Effect: ON", "Эффект: ВКЛ") : T("Effect: OFF", "Эффект: ВЫКЛ"),
                _state.Enabled ? _btnSelectedStyle : _btnStyle, GUILayout.Height(26f)))
            {
                _state.Enabled = !_state.Enabled;
                changed = true;
            }

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUILayout.Button(T("Hold: Before", "Удерж.: До"), _btnStyle, GUILayout.Height(24f));
            Rect holdRect = GUILayoutUtility.GetLastRect();
            bool holding = Event.current.type != EventType.Layout &&
                           Input.GetMouseButton(0) &&
                           holdRect.Contains(Event.current.mousePosition);
            if (Event.current.type == EventType.Repaint)
                _state.BeforeHold = holding;

            if (GUILayout.Button(
                _state.SplitScreen ? T("Split-Screen: ON", "Сравнение: ВКЛ") : T("Split-Screen: OFF", "Сравнение: ВЫКЛ"),
                _state.SplitScreen ? _btnSelectedStyle : _btnStyle, GUILayout.Height(24f)))
            {
                _state.SplitScreen = !_state.SplitScreen;
                changed = true;
            }
            GUILayout.EndHorizontal();

            if (_state.SplitScreen)
            {
                changed |= DrawSlider(T("Split Line", "Линия раздела"), ref _state.SplitPosition, 0.05f, 0.95f, "P0");
            }
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Tonemapper section
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.Label(T("HDR Tonemapper", "HDR Тонемаппер"), _labelStyle);
            GUILayout.Space(3f);

            GUILayout.BeginHorizontal();
            changed |= DrawTonemapButton("Vanilla", TonemapperMode.Vanilla);
            changed |= DrawTonemapButton("AgX", TonemapperMode.AgXBase);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            changed |= DrawTonemapButton("AgX Punchy", TonemapperMode.AgXPunchy);
            changed |= DrawTonemapButton("ACES Filmic", TonemapperMode.ACESFilmic);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Auto & Local Exposure section
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                _state.AutoExposureEnabled ? T("Auto Exposure: ON", "Автоэкспозиция: ВКЛ") : T("Auto Exposure: OFF", "Автоэкспозиция: ВЫКЛ"),
                _state.AutoExposureEnabled ? _btnSelectedStyle : _btnStyle, GUILayout.Height(24f)))
            {
                _state.AutoExposureEnabled = !_state.AutoExposureEnabled;
                changed = true;
            }
            if (GUILayout.Button(
                _state.LocalExposureEnabled ? T("Local Exposure: ON", "Лок. экспозиция: ВКЛ") : T("Local Exposure: OFF", "Лок. экспозиция: ВЫКЛ"),
                _state.LocalExposureEnabled ? _btnSelectedStyle : _btnStyle, GUILayout.Height(24f)))
            {
                _state.LocalExposureEnabled = !_state.LocalExposureEnabled;
                changed = true;
            }
            GUILayout.EndHorizontal();

            if (_state.AutoExposureEnabled)
            {
                GUILayout.Space(3f);
                changed |= DrawSlider(T("Speed Bright", "Скор. на свет"), ref _state.AutoExposureSpeedBright, 0.3f, 8f, "0.0");
                changed |= DrawSlider(T("Speed Dark", "Скор. в тень"), ref _state.AutoExposureSpeedDark, 0.2f, 6f, "0.0");
                if (DrawSlider(T("Hist Low %", "Нижн. отсечка"), ref _state.AutoExposureLowPct, 0f, 0.85f, "P0"))
                {
                    if (_state.AutoExposureHighPct < _state.AutoExposureLowPct + 0.05f)
                        _state.AutoExposureHighPct = Mathf.Min(1f, _state.AutoExposureLowPct + 0.05f);
                    changed = true;
                }
                if (DrawSlider(T("Hist High %", "Верхн. отсечка"), ref _state.AutoExposureHighPct, 0.15f, 1f, "P0"))
                {
                    if (_state.AutoExposureLowPct > _state.AutoExposureHighPct - 0.05f)
                        _state.AutoExposureLowPct = Mathf.Max(0f, _state.AutoExposureHighPct - 0.05f);
                    changed = true;
                }
                changed |= DrawSlider(T("Auto Bias (EV)", "Смещение авто"), ref _state.AutoExposureBias, -1.5f, 1.5f, "+0.0;-0.0;0.0");
                changed |= DrawSlider(T("Min EV", "Мин. EV"), ref _state.AutoExposureMinEv, -3f, 0f, "+0.0;-0.0;0.0");
                changed |= DrawSlider(T("Max EV", "Макс. EV"), ref _state.AutoExposureMaxEv, 0f, 2f, "+0.0;-0.0;0.0");
            }
            if (_state.LocalExposureEnabled)
            {
                GUILayout.Space(3f);
                changed |= DrawSlider(T("Shadow Lift", "Подъём теней"), ref _state.LocalShadowLift, 0f, 1f, "P0");
                changed |= DrawSlider(T("Highlight Comp.", "Сжатие светов"), ref _state.LocalHighlightCompress, 0f, 1f, "P0");
                changed |= DrawSlider(T("Detail Clarity", "Чёткость деталей"), ref _state.LocalDetail, 0.5f, 1.5f, "0.00");
            }

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                _state.IndoorDarkeningEnabled ? T("Indoor Darkening: ON", "Затемнение комнат: ВКЛ") : T("Indoor Darkening: OFF", "Затемнение комнат: ВЫКЛ"),
                _state.IndoorDarkeningEnabled ? _btnSelectedStyle : _btnStyle, GUILayout.Height(24f)))
            {
                _state.IndoorDarkeningEnabled = !_state.IndoorDarkeningEnabled;
                changed = true;
            }
            if (_state.IndoorDarkeningEnabled)
            {
                string status = _state.CurrentIndoorFactor >= 0.65f
                    ? T("Indoors", "Внутри")
                    : (_state.CurrentIndoorFactor >= 0.15f ? T("Partial", "Навес") : T("Outdoors", "Улица"));
                GUILayout.Label(status, _valueStyle, GUILayout.Width(64f), GUILayout.Height(24f));
            }
            GUILayout.EndHorizontal();

            if (_state.IndoorDarkeningEnabled)
            {
                GUILayout.Space(3f);
                changed |= DrawSlider(T("Indoor Darken", "Затемнение (EV)"), ref _state.IndoorDarkenEv, 0f, 2f, "0.00");
                changed |= DrawSlider(T("Torch Preserve", "Сохранение огней"), ref _state.IndoorTorchPreserve, 0f, 1f, "P0");
            }
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // LUT list section
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("3D LUT (.cube / .png)", "3D LUT (.cube / .png)"), _labelStyle, GUILayout.Height(20f));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(T("Reload", "Обновить"), _smallBtnStyle, GUILayout.Height(20f)))
            {
                _onReloadLuts?.Invoke();
            }
            if (GUILayout.Button(T("Folder", "Папка"), _smallBtnStyle, GUILayout.Height(20f)))
            {
                try { Process.Start("explorer.exe", $"\"{_loader.LutDirectory}\""); } catch { }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            _lutScroll = GUILayout.BeginScrollView(_lutScroll, GUILayout.Height(124f));
            var entries = _loader.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                bool selected = string.Equals(_state.SelectedLutName, entry.Name, StringComparison.OrdinalIgnoreCase);
                string label = entry.Size > 0 ? entry.DisplayLabel : T("None (No LUT)", "Нет (без LUT)");
                if (GUILayout.Button(label, selected ? _btnSelectedStyle : _btnStyle, GUILayout.Height(23f)))
                {
                    _state.SelectedLutName = entry.Name;
                    changed = true;
                }
            }
            GUILayout.EndScrollView();

            GUILayout.Space(4f);
            changed |= DrawSlider(T("LUT Intensity", "Сила LUT"), ref _state.LutIntensity, 0f, 1f, "P0");
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // Fine-tuning sliders
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("Color Grading", "Цветокоррекция"), _labelStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(T("Reset", "Сброс"), _smallBtnStyle, GUILayout.Height(20f)))
            {
                _state.ResetGrading();
                changed = true;
            }
            GUILayout.EndHorizontal();

            changed |= DrawSlider(T("Exposure (EV)", "Экспозиция (EV)"), ref _state.Exposure, -2.5f, 2.5f, "+0.00;-0.00;0.00");
            changed |= DrawSlider(T("Temperature", "Температура"), ref _state.Temperature, -1f, 1f, "+0.00;-0.00;0.00");
            changed |= DrawSlider(T("Tint", "Оттенок"), ref _state.Tint, -1f, 1f, "+0.00;-0.00;0.00");
            changed |= DrawSlider(T("Contrast", "Контраст"), ref _state.Contrast, 0.5f, 1.8f, "0.00");
            changed |= DrawSlider(T("Saturation", "Насыщенность"), ref _state.Saturation, 0f, 2f, "0.00");
            changed |= DrawSlider(T("Gamma", "Гамма"), ref _state.Gamma, 0.5f, 1.8f, "0.00");
            GUILayout.EndVertical();

            GUILayout.EndScrollView();

            if (changed)
                _onChanged?.Invoke();

            GUI.DragWindow(new Rect(0f, 0f, _windowRect.width, 28f));
        }

        private bool DrawTonemapButton(string label, TonemapperMode mode)
        {
            bool selected = _state.Tonemapper == mode;
            if (GUILayout.Button(label, selected ? _btnSelectedStyle : _btnStyle, GUILayout.Height(24f)))
            {
                _state.Tonemapper = mode;
                return true;
            }
            return false;
        }

        private bool DrawSlider(string label, ref float value, float min, float max, string fmt)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _labelStyle, GUILayout.Width(126f));
            float next = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.Label(next.ToString(fmt), _valueStyle, GUILayout.Width(48f));
            GUILayout.EndHorizontal();
            if (!Mathf.Approximately(next, value))
            {
                value = next;
                return true;
            }
            return false;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _texBg = MakeTex(new Color32(19, 25, 35, 248));
            _texCard = MakeTex(new Color32(29, 38, 51, 255));
            _texBtn = MakeTex(new Color32(36, 47, 63, 255));
            _texBtnHover = MakeTex(new Color32(43, 56, 74, 255));
            _texAccent = MakeTex(new Color32(47, 99, 146, 255));
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 13);

            _winStyle = new GUIStyle(GUI.skin.window)
            {
                font = _font,
                padding = new RectOffset(10, 10, 10, 10)
            };
            _winStyle.normal.background = _texBg;
            _winStyle.onNormal.background = _texBg;

            _cardStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(8, 8, 6, 6),
                margin = new RectOffset(0, 0, 0, 0)
            };
            _cardStyle.normal.background = _texCard;

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 15,
                fontStyle = FontStyle.Bold
            };
            _headerStyle.normal.textColor = Color.white;

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 12
            };
            _labelStyle.normal.textColor = new Color32(230, 238, 248, 255);

            _valueStyle = new GUIStyle(_labelStyle)
            {
                alignment = TextAnchor.MiddleRight
            };
            _valueStyle.normal.textColor = new Color32(170, 188, 208, 255);

            _btnStyle = new GUIStyle(GUI.skin.button)
            {
                font = _font,
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter
            };
            _btnStyle.normal.background = _texBtn;
            _btnStyle.normal.textColor = new Color32(226, 234, 244, 255);
            _btnStyle.hover.background = _texBtnHover;
            _btnStyle.hover.textColor = Color.white;
            _btnStyle.active.background = _texAccent;
            _btnStyle.active.textColor = Color.white;

            _btnSelectedStyle = new GUIStyle(_btnStyle);
            _btnSelectedStyle.normal.background = _texAccent;
            _btnSelectedStyle.normal.textColor = Color.white;
            _btnSelectedStyle.hover.background = _texAccent;

            _smallBtnStyle = new GUIStyle(_btnStyle)
            {
                fontSize = 11,
                padding = new RectOffset(6, 6, 2, 2)
            };
        }

        private static Texture2D MakeTex(Color32 color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        public void Dispose()
        {
            if (_texBg != null) Object.Destroy(_texBg);
            if (_texCard != null) Object.Destroy(_texCard);
            if (_texBtn != null) Object.Destroy(_texBtn);
            if (_texBtnHover != null) Object.Destroy(_texBtnHover);
            if (_texAccent != null) Object.Destroy(_texAccent);
            if (_font != null) Object.Destroy(_font);
        }
    }
}

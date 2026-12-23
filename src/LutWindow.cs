using System;
using System.Collections.Generic;
using UnityEngine;

namespace TSCustomLut
{
    /// <summary>The settings window. What a player needs is always visible, fine settings are in folds, one open at a time.</summary>
    internal sealed class LutWindow : IDisposable
    {
        private const int WindowId = 48192;
        private const int Width = 344, Margin = 16;

        // Ids of the controls in TsUi, 0 to 63
        private const int IdLanguage = 0, IdClose = 1, IdEnabled = 2, IdHold = 3, IdReset = 4, IdMove = 5, IdTonemapper = 6, IdReload = 7,
            IdFolder = 8, IdLuts = 9, IdColor = 10, IdLutFold = 11, IdFeature = 12, IdMore = 16, IdSliders = 20;

        private enum Fold { None, Auto, Local, Rooms, Shadows, Color, Lut }

        private static readonly TonemapperMode[] Tonemappers =
            { TonemapperMode.ACESFilmic, TonemapperMode.AgXBase, TonemapperMode.AgXPunchy, TonemapperMode.Vanilla };
        private static readonly string[] TonemappersEn = { "ACES", "AgX", "Punchy", "Game" }, TonemappersRu = { "ACES", "AgX", "Punchy", "Игра" };
        private const string Signed = "+0.00;-0.00;0.00", Plain = "0.00", Percent = "0 %";

        private readonly LutState _state;
        private readonly LutLoader _loader;
        private readonly Action _onChanged, _onReload, _onOpenFolder;
        private readonly TsUi _ui = new TsUi(new Color32(186, 148, 244, 255));
        private readonly WindowInputBlocker _inputBlocker = new WindowInputBlocker();
        private readonly GUI.WindowFunction _draw;

        private Rect _rect = new Rect(0f, 0f, Width, 600f);
        private bool _placed, _isOpen, _changed;
        private Fold _open;
        private float _x, _y, _w;       // where the next control goes

        private readonly List<string> _luts = new List<string>();
        private string _lutNote, _lutNoteOf;
        private bool _listedRussian;
        private int _listedVersion = -1, _selectedLut;
        private float _lutScroll = float.NaN, _listedScale;

        public LutWindow(LutState state, LutLoader loader, Action onChanged, Action onReload, Action onOpenFolder)
        {
            _state = state;
            _loader = loader;
            _onChanged = onChanged;
            _onReload = onReload;
            _onOpenFolder = onOpenFolder;
            _draw = _ =>
            {
                Contents();
                Vector2 move = _ui.Handle(IdMove, new Rect(0f, 0f, _rect.width, _ui.Px(46)));
                if (move == Vector2.zero) return;
                _rect.position += move;
                KeepOnScreen();
                _state.WindowX = _rect.x;
                _state.WindowY = _rect.y;
                _onChanged?.Invoke();
            };
        }

        public bool IsOpen
        {
            get => _isOpen;
            set
            {
                if (_isOpen == value) return;
                _isOpen = value;
                if (!value) Release();
            }
        }

        /// <summary>Lets go of everything that is held, also when the game loses the focus.</summary>
        public void Release()
        {
            _state.HoldBefore = false;
            TsUi.Release();
            if (!_isOpen) _inputBlocker.Sync(false, _rect);
        }

        public void SyncWindowPosFromState() => _placed = false;

        public void Draw()
        {
            if (!_isOpen) return;
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            {
                Event.current.Use();
                IsOpen = false;
                return;
            }
            Vector2Int screen = TsUi.ScreenSize;
            _ui.Begin(screen.y);
            _rect.width = _ui.Px(Width);
            if (!_placed)
            {
                _placed = true;
                _rect.x = _state.WindowX >= 0f ? _state.WindowX : 24f;
                _rect.y = _state.WindowY >= 0f ? _state.WindowY : (screen.y - _rect.height) * 0.5f;
            }
            KeepOnScreen();
            _ui.Shadow(_rect);
            GUI.Window(WindowId, _rect, _draw, string.Empty, GUIStyle.none);
            _inputBlocker.Sync(_isOpen, _rect);
        }

        private void KeepOnScreen()
        {
            Vector2Int screen = TsUi.ScreenSize;
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, screen.x - _rect.width));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, screen.y - _rect.height));
        }

        /// <summary>Draws the contents at a fixed place without a Unity window. For tests and pictures.</summary>
        internal void DrawAt(Vector2 position, int screenHeight)
        {
            if (!_isOpen) return;
            _ui.Begin(screenHeight);
            _rect.width = _ui.Px(Width);
            _ui.Shadow(new Rect(position, _rect.size));
            GUI.BeginGroup(new Rect(position, _rect.size));
            Contents();
            GUI.EndGroup();
        }

        private string T(string english, string russian) => _state.Russian ? russian : english;

        /// <summary>Everything inside the window, in window coordinates.</summary>
        private void Contents()
        {
            _changed = false;
            _x = _ui.Px(Margin);
            _w = _ui.Px(Width) - _x * 2;
            _y = _ui.Px(12);
            _ui.Body(new Rect(0f, 0f, _ui.Px(Width), _rect.height));

            Header();
            Master();
            float on = _state.Enabled ? 1f : 0.45f;
            _ui.Strength = on;
            Tonemapper();
            Exposure();
            Divider();
            AutoExposure(on);
            LocalExposure(on);
            Rooms(on);
            Shadows(on);
            Divider();
            ColorFold();
            Lut();
            _ui.Strength = 1f;
            Divider();
            Footer();

            if (Event.current.type == EventType.Repaint) _rect.height = _y;
            if (_changed) _onChanged?.Invoke();
        }

        private void Divider()
        {
            _y += _ui.Px(6);
            _ui.Divider(new Rect(_x, _y, _w, 1f));
            _y += _ui.Px(6);
        }

        private void Header()
        {
            _ui.Title(new Rect(_x, _y, _w, _ui.Px(28)), LutPlugin.PluginName);
            _ui.Note(new Rect(_x + _ui.TitleWidth(LutPlugin.PluginName) + _ui.Px(8), _y + _ui.Px(8), _ui.Px(60), _ui.Px(18)), LutPlugin.PluginVersion);
            if (_ui.Button(IdLanguage, new Rect(_x + _w - _ui.Px(74), _y, _ui.Px(40), _ui.Px(28)), T("EN", "RU")))
            {
                _state.Russian = !_state.Russian;
                _changed = true;
            }
            if (_ui.Button(IdClose, new Rect(_x + _w - _ui.Px(28), _y, _ui.Px(28), _ui.Px(28)), TsIcon.Close)) IsOpen = false;
            _y += _ui.Px(28 + 14);
        }

        private void Master()
        {
            float hold = _ui.Px(132), h = _ui.Px(34);
            _changed |= _ui.Toggle(IdEnabled, new Rect(_x, _y, _w - hold - _ui.Px(8), h), T("Color grading", "Цветокоррекция"), ref _state.Enabled);
            _state.HoldBefore = _ui.Hold(IdHold, new Rect(_x + _w - hold, _y, hold, h), TsIcon.Eye, T("Hold: Before", "Держать: до")) && _isOpen;
            _y += h + _ui.Px(14);
        }

        private void Tonemapper()
        {
            int mode = Mathf.Max(0, Array.IndexOf(Tonemappers, _state.Tonemapper));
            if (_ui.Choice(IdTonemapper, new Rect(_x, _y, _w, _ui.Px(32)), _state.Russian ? TonemappersRu : TonemappersEn, ref mode))
            {
                _state.Tonemapper = Tonemappers[mode];
                _changed = true;
            }
            _y += _ui.Px(32 + 12);
        }

        private void Exposure()
        {
            LutState d = LutState.Defaults;
            Slider(0, T("Exposure", "Экспозиция"), ref _state.Exposure, -2.5f, 2.5f, 0.05f, d.Exposure, Signed);
            Slider(1, T("Contrast", "Контраст"), ref _state.Contrast, 0.5f, 1.8f, 0.01f, d.Contrast, Plain);
            Slider(2, T("Saturation", "Насыщенность"), ref _state.Saturation, 0f, 2f, 0.05f, d.Saturation, Plain);
        }

        private void AutoExposure(float on)
        {
            Feature(0, Fold.Auto, T("Auto exposure", "Автоэкспозиция"), ref _state.AutoExposureEnabled, on, _state.MeterAvailable);
            if (Open(IdMore, Fold.Auto, SliderRows(5), out float below))
            {
                LutState d = LutState.Defaults;
                Slider(3, T("Offset", "Поправка"), ref _state.AutoExposureBias, -1.5f, 1.5f, 0.05f, d.AutoExposureBias, Signed);
                float darkens = -_state.AutoExposureMinEv;      // saved as a negative number
                Slider(4, T("Darkens by up to", "Затемняет не больше чем на"), ref darkens, 0f, 3f, 0.05f, -d.AutoExposureMinEv, Plain);
                _state.AutoExposureMinEv = -darkens;
                Slider(5, T("Brightens by up to", "Осветляет не больше чем на"), ref _state.AutoExposureMaxEv, 0f, 2f, 0.05f, d.AutoExposureMaxEv, Plain);
                Slider(6, T("Getting used to light", "Привыкание к свету"), ref _state.AutoExposureSpeedBright, 0.3f, 8f, 0.1f, d.AutoExposureSpeedBright, "0.0");
                Slider(7, T("Getting used to dark", "Привыкание к темноте"), ref _state.AutoExposureSpeedDark, 0.2f, 6f, 0.1f, d.AutoExposureSpeedDark, "0.0");
            }
            Close(below, on);
        }

        private void LocalExposure(float on)
        {
            Feature(1, Fold.Local, T("Local exposure", "Локальная экспозиция"), ref _state.LocalExposureEnabled, on, _state.MeterAvailable);
            if (Open(IdMore + 1, Fold.Local, SliderRows(_state.LocalGridAvailable ? 3 : 2), out float below))
            {
                LutState d = LutState.Defaults;
                Slider(8, T("Lift shadows", "Осветлять тени"), ref _state.LocalShadowLift, 0f, 1f, 0.01f, d.LocalShadowLift, Percent);
                Slider(9, T("Soften highlights", "Приглушать светлое"), ref _state.LocalHighlightCompress, 0f, 1f, 0.01f, d.LocalHighlightCompress, Percent);
                if (_state.LocalGridAvailable)
                    Slider(10, T("Detail", "Детали"), ref _state.LocalDetail, 0.5f, 1.5f, 0.01f, d.LocalDetail, Plain);
            }
            Close(below, on);
        }

        private void Rooms(float on)
        {
            bool gi = _state.RoomsDarkenedByGi;
            Feature(2, Fold.Rooms, T("Indoor darkening", "Затемнение помещений"), ref _state.IndoorDarkeningEnabled, on, !gi);
            if (Open(IdMore + 2, Fold.Rooms, SliderRows(2) + _ui.Px(gi ? 38 : 22), out float below))
            {
                LutState d = LutState.Defaults;
                string note = gi ? T("Switched off here: TSVoxelGI already darkens rooms. Its slider is Indoor Darkness.",
                        "Здесь выключено: комнаты уже затемняет TSVoxelGI. Там это ползунок «Темнота помещений».")
                    : !_state.IndoorDarkeningEnabled ? T("Darkens rooms under a roof.", "Затемняет комнаты под крышей.")
                    : _state.CurrentIndoorFactor >= 0.65f ? T("The camera looks into a room.", "Камера смотрит в помещение.")
                    : _state.CurrentIndoorFactor >= 0.15f ? T("The camera looks under a canopy.", "Камера смотрит под навес.")
                    : T("The camera looks at an open place.", "Камера смотрит на открытое место.");
                float strength = _ui.Strength;
                _ui.Strength = on;
                _ui.Note(new Rect(_x, _y - _ui.Px(2), _w, _ui.Px(36)), note);
                _ui.Strength = strength;
                _y += _ui.Px(gi ? 38 : 22);
                Slider(11, T("Darken by", "Затемнять на"), ref _state.IndoorDarkenEv, 0f, 2f, 0.05f, d.IndoorDarkenEv, Plain);
                Slider(12, T("Keep lights bright", "Беречь яркость огней"), ref _state.IndoorTorchPreserve, 0f, 1f, 0.01f, d.IndoorTorchPreserve, Percent);
            }
            Close(below, on);
        }

        private void Shadows(float on)
        {
            Feature(3, Fold.Shadows, T("Neutral shadows", "Нейтральные тени"), ref _state.ShadowTintEnabled, on, true);
            if (Open(IdMore + 3, Fold.Shadows, SliderRows(2), out float below))
            {
                LutState d = LutState.Defaults;
                Slider(13, T("Light of the sky", "Свет неба"), ref _state.AmbientNeutralizeStrength, 0f, 1f, 0.01f, d.AmbientNeutralizeStrength, Percent);
                Slider(14, T("Darkest places", "Самые тёмные места"), ref _state.ShadowTintStrength, 0f, 1f, 0.01f, d.ShadowTintStrength, Percent);
            }
            Close(below, on);
        }

        private void ColorFold()
        {
            LutState d = LutState.Defaults;
            bool changed = _state.Temperature != d.Temperature || _state.Tint != d.Tint || _state.Gamma != d.Gamma || _state.Glow != d.Glow;
            FoldRow(IdColor, Fold.Color, T("Color and glow", "Цвет и свечение"), changed ? T("changed", "изменено") : string.Empty, changed);
            float strength = _ui.Strength;
            if (Open(IdColor, Fold.Color, SliderRows(4), out float below))
            {
                Slider(15, T("Temperature", "Температура"), ref _state.Temperature, -1f, 1f, 0.05f, d.Temperature, Signed);
                Slider(16, T("Tint", "Оттенок"), ref _state.Tint, -1f, 1f, 0.05f, d.Tint, Signed);
                Slider(17, T("Gamma", "Гамма"), ref _state.Gamma, 0.5f, 1.8f, 0.01f, d.Gamma, Plain);
                if (_state.Tonemapper == TonemapperMode.Vanilla) _ui.Strength *= 0.45f;     // the game makes the glow itself
                Slider(18, T("Glow around lights", "Свечение огней"), ref _state.Glow, 0f, 3f, 0.05f, d.Glow, Percent);
            }
            Close(below, strength);
        }

        private void Lut()
        {
            ListLuts();
            int selected = _selectedLut;
            FoldRow(IdLutFold, Fold.Lut, "3D LUT", _lutNote, selected > 0);
            // A small screen gets a shorter list, so that the buttons below it stay visible.
            float list = _ui.Px(26 * (TsUi.ScreenSize.y < 800 ? 3 : 5) + 4);
            bool failed = _loader.Entries[selected].Failed;
            float strength = _ui.Strength;
            if (Open(IdLutFold, Fold.Lut, list + _ui.Px(8 + 32 + 10) + SliderRows(1) + (failed ? _ui.Px(38) : 0f), out float below))
            {
                if (_ui.List(IdLuts, new Rect(_x, _y, _w, list), _luts, ref selected, ref _lutScroll))
                {
                    _state.SelectedLutName = _loader.Entries[selected].Name;
                    _changed = true;
                }
                _y += list + _ui.Px(8);
                if (failed)
                {
                    _ui.Note(new Rect(_x, _y, _w, _ui.Px(36)), T("This file is not a LUT the mod can read. The log says why.",
                        "Мод не может прочитать этот файл как LUT. Причина в журнале."), TsUi.Warning);
                    _y += _ui.Px(38);
                }
                if (selected == 0 || failed) _ui.Strength *= 0.45f;
                Slider(19, T("Strength", "Сила"), ref _state.LutIntensity, 0f, 1f, 0.01f, LutState.Defaults.LutIntensity, Percent);
                _ui.Strength = strength;
                _y += _ui.Px(4);
                float half = (_w - _ui.Px(8)) * 0.5f;
                if (_ui.Button(IdFolder, new Rect(_x, _y, half, _ui.Px(32)), T("Open folder", "Открыть папку"))) _onOpenFolder?.Invoke();
                if (_ui.Button(IdReload, new Rect(_x + half + _ui.Px(8), _y, half, _ui.Px(32)), T("Find new files", "Найти новые")))
                {
                    _onReload?.Invoke();
                    _lutScroll = float.NaN;
                }
            }
            Close(below, strength);
        }

        // Texts for the list and the closed fold, only when something changed.
        private void ListLuts()
        {
            if (_listedVersion != _loader.Version || _listedRussian != _state.Russian || _listedScale != _ui.Scale)
            {
                _listedVersion = _loader.Version;
                _luts.Clear();
                foreach (var entry in _loader.Entries) _luts.Add(entry.Label == null ? T("No LUT", "Без LUT") : T(entry.Label, entry.LabelRussian));
                _listedRussian = _state.Russian;
                _listedScale = _ui.Scale;
                _lutNoteOf = null;
            }
            if (_lutNoteOf == _state.SelectedLutName) return;
            _lutNoteOf = _state.SelectedLutName;
            _selectedLut = Mathf.Max(0, _loader.Entries.FindIndex(e => string.Equals(e.Name, _lutNoteOf, StringComparison.OrdinalIgnoreCase)));
            _lutNote = _selectedLut == 0 ? T("none", "нет") : _ui.Shorten(_luts[_selectedLut], _w - _ui.Px(90));
        }

        // ---------------------------------------------------------------------------------------
        // Building blocks
        // ---------------------------------------------------------------------------------------

        private float SliderRows(int count) => (_ui.SliderHeight + _ui.Px(2)) * count;

        private void Slider(int n, string label, ref float value, float min, float max, float step, float standard, string format)
        {
            _changed |= _ui.Slider(IdSliders + n, new Rect(_x, _y, _w, _ui.SliderHeight), label, ref value, min, max, step, standard, format);
            _y += _ui.SliderHeight + _ui.Px(2);
        }

        // A switch with a key on the right that opens its fine settings.
        private void Feature(int n, Fold fold, string label, ref bool value, float on, bool available)
        {
            _ui.Strength = available ? on : on * 0.45f;
            float h = _ui.Px(28);
            _changed |= _ui.Toggle(IdFeature + n, new Rect(_x, _y + _ui.Px(3), _w - _ui.Px(36), h), label, ref value);
            _ui.Strength = on;
            if (_ui.Button(IdMore + n, new Rect(_x + _w - h, _y + _ui.Px(4), h, _ui.Px(26)), _open == fold ? TsIcon.Open : TsIcon.Closed)) Switch(fold);
            _ui.Strength = value && available ? on : on * 0.45f;
            _y += _ui.Px(34);
        }

        private void FoldRow(int id, Fold fold, string label, string note, bool notable)
        {
            if (_ui.Fold(id, new Rect(_x, _y, _w, _ui.Px(32)), label, note, _open == fold, notable)) Switch(fold);
            _y += _ui.Px(32);
        }

        private void Switch(Fold fold)
        {
            _open = _open == fold ? Fold.None : fold;
            _lutScroll = float.NaN;
        }

        // Starts the settings of a fold. The cursor moves into it, Close brings it back below.
        private bool Open(int id, Fold fold, float height, out float below)
        {
            float shown = _ui.BeginFold(id, new Rect(0f, _y, _ui.Px(Width), height + _ui.Px(8)), _open == fold);
            below = _y + shown;
            _y = _ui.Px(4);
            return shown > 0f;
        }

        private void Close(float below, float strength)
        {
            TsUi.EndFold();
            _y = below;
            _ui.Strength = strength;
        }

        private void Footer()
        {
            _y += _ui.Px(6);
            string status = T("Waiting for a board", "Ожидание доски");
            Color lamp = TsUi.Muted;
            bool problem = false;
            if (!_state.Enabled) status = T("Off", "Выключено");
            else if (_state.HoldBefore) status = T("Without the mod", "Без мода");
            else if (_state.Path != GradingPath.Inactive)
            {
                problem = _state.Path == GradingPath.Display || !_state.MeterAvailable;
                lamp = problem ? TsUi.Warning : _ui.Accent;
                status = _state.Path == GradingPath.Display ? T("Limited, HDR is off", "Ограничено, HDR выключен")
                    : !_state.MeterAvailable ? T("No auto exposure", "Нет автоэкспозиции")
                    : _state.Path == GradingPath.Vanilla ? T("Active, colors of the game", "Работает, цвета игры") : T("Active in HDR", "Работает в HDR");
            }
            float reset = _ui.Px(122), h = _ui.Px(32);
            _ui.Lamp(new Vector2(_x + _ui.Px(5), _y + h * 0.5f), lamp);
            _ui.Note(new Rect(_x + _ui.Px(16), _y + (h - _ui.Px(17)) * 0.5f, _w - reset - _ui.Px(20), _ui.Px(18)), status, problem ? TsUi.Warning : TsUi.Muted);
            if (_ui.Button(IdReset, new Rect(_x + _w - reset, _y, reset, h), T("Reset all", "Сбросить всё")))
            {
                _state.ResetGrading();
                _lutScroll = float.NaN;
                _changed = true;
            }
            _y += h + _ui.Px(14);
        }

        public void Dispose()
        {
            _inputBlocker.Dispose();
            _ui.Dispose();
        }
    }
}

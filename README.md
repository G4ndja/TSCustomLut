# TSCustomLut

> ⚠️ **Vibecoded Mod** — Built with AI in Google Antigravity. Open-source under the MIT License.  
> ⚠️ **Vibecoded мод** — навайбкожен с помощью ИИ в Google Antigravity. Открытый исходный код под лицензией MIT.

Client-side HDR tonemapping (**AgX**, **AgX Punchy**, **ACES Filmic**), GPU **Auto/Local Exposure**, and custom **3D LUT** (`.cube` / `.png`) color grading for TaleSpire (BepInEx 5).  
Клиентский мод для честного HDR-тонемаппинга (**AgX**, **AgX Punchy**, **ACES Filmic**), GPU-адаптации / локальной экспозиции и кастомных **3D LUT** (`.cube` / `.png`) в TaleSpire (BepInEx 5).

---

## English

### Features
- **True HDR Tonemappers**: Switch between **AgX**, **AgX Punchy**, **ACES Filmic**, or **Vanilla** — runs directly inside TaleSpire's linear HDR post-processing pipeline while automatically preserving TaleSpire's **Atmosphere Settings → Exposure** slider for dark nights and pitch-black dungeons.
- **Custom 3D LUTs (`.cube` & `.png`)**: Drop standard `.cube` (17³–64³) or 2D `.png` LUTs (horizontal/vertical strips and `64×64` / `512×512` square grids/HaldCLUTs) into the `LUTs/` folder and click **Reload** without restarting the game.
- **Built-in Looks**: Includes 5 ready-to-use presets (*Dark Fantasy*, *Warm Candlelight*, *Cold North*, *Cinematic Teal & Orange*, *Noir*).
- **GPU Auto & Local Exposure**: Mood-preserving eye adaptation (with **Auto Bias**, **Min/Max EV**, and **Adapt Speed**) plus local shadow lift and highlight compression with zero CPU stalls.
- **Fine-Tuning, Comparison & EN/RU UI**: Exposure, luminance-preserving Temperature & Tint, Contrast, Saturation, Gamma, LUT Intensity, **Hold: Before**, **Split-Screen**, and a live **EN / RU** toggle right in the header (English by default).

### Controls
- **`F4`** — Open / close the `TSCustomLut` window (`Esc` closes the window). You can rebind the hotkey in your mod manager's **Config editor**.

### Installation
- Install via **Gale** or **r2modman** directly from Thunderstore (or import the `.zip` from [GitHub Releases](https://github.com/G4ndja/TSCustomLut/releases) as a local mod).

### Credits & License
Built-in modding flag (`AppStateManager.UsingCodeInjection`) and `"Installed Mods:"` login screen registration are adapted from [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (`Barry Coding`, `HolloFox`, MIT). Full notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).  
Licensed under the [MIT License](LICENSE).

---

## Русский

### Возможности
- **Честные HDR-тонемапперы**: переключение между **AgX**, **AgX Punchy**, **ACES Filmic** и **Vanilla** — шейдер работает напрямую в линейном HDR-стеке TaleSpire и сохраняет работу игрового ползунка **Atmosphere Settings → Exposure** для тёмных ночей и подземелий.
- **Кастомные 3D LUT (`.cube` и `.png`)**: просто закиньте `.cube` (17³–64³) или 2D `.png` LUT-файлы (горизонтальные/вертикальные полосы и квадратные `64×64` / `512×512` сетки/HaldCLUT) в папку `LUTs/` и нажмите **Обновить** без перезапуска игры.
- **Встроенные пресеты**: 5 готовых профилей из коробки (*Dark Fantasy*, *Warm Candlelight*, *Cold North*, *Cinematic Teal & Orange*, *Noir*).
- **GPU-автоэкспозиция и локальная экспозиция**: бережная адаптация яркости с сохранением атмосферы (**Смещение авто**, **Мин/Макс EV**, **Скорость адаптации**) и локальное вытягивание глубоких теней / сжатие пересветов без нагрузки на CPU.
- **Тонкая настройка, сравнение и языки `EN / RU`**: экспозиция, баланс белого без сдвига яркости, контраст, насыщенность, гамма, сила LUT, кнопка **Удерж.: До**, режим **Сравнение (Split-Screen)** и переключатель **EN / RU** прямо в шапке окна (по умолчанию английский).

### Управление
- **`F4`** — открыть / закрыть окно `TSCustomLut` (`Esc` закрывает окно). Клавишу можно переназначить во вкладке **Config editor** менеджера модов.

### Установка
- Установите мод через **Gale** или **r2modman** из Thunderstore (либо импортируйте `.zip` из [GitHub Releases](https://github.com/G4ndja/TSCustomLut/releases) как локальный мод).

### Благодарности и лицензия
Встроенная установка флага моддинга (`AppStateManager.UsingCodeInjection`) и отображение в списке `"Installed Mods:"` на экране входа реализованы по мотивам плагина [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (`Barry Coding`, `HolloFox`, MIT). Подробности: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).  
Проект распространяется под лицензией [MIT](LICENSE).

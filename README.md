# TSCustomLut

> ⚠️ **Vibecoded Mod** — Built with AI in Google Antigravity. Open-source under the MIT License.  
> ⚠️ **Vibecoded мод** — навайбкожен с помощью ИИ в Google Antigravity. Открытый исходный код под лицензией MIT.

Client-side HDR tonemapping (**AgX**, **AgX Punchy**, **ACES Filmic**), GPU **Histogram Auto Exposure**, **3D Bilateral Grid Local Exposure**, **Indoor Darkening**, and custom **3D LUT** (`.cube` / `.png`) color grading for TaleSpire (BepInEx 5).  
Клиентский мод для честного HDR-тонемаппинга (**AgX**, **AgX Punchy**, **ACES Filmic**), гистограммной **GPU-автоэкспозиции**, **3D Bilateral Grid локальной экспозиции**, **затемнения помещений** и кастомных **3D LUT** (`.cube` / `.png`) в TaleSpire (BepInEx 5).

---

## English

### Features
- **True HDR Tonemappers**: Switch between **AgX**, **AgX Punchy**, **ACES Filmic**, or **Vanilla** — runs directly inside TaleSpire's linear HDR post-processing pipeline (including Photo Mode & cutscenes) while preserving TaleSpire's **Atmosphere Settings → Exposure** slider for dark nights and pitch-black dungeons.
- **GPU Histogram Auto Exposure**: Smooth eye adaptation with percentile trimming (ignores pitch-black cut edges and bright specular spikes) and separate **Bright / Dark** adaptation speeds.
- **3D Bilateral Grid Local Exposure**: Edge-preserving shadow lift, highlight compression (while keeping torches, fireplaces, and magic glowing brightly), and **Detail Clarity** with zero halos.
- **Indoor Darkening & Neutral Shadows**: Lightweight roof/ceiling detection that dims leaking ambient light inside roofed rooms and dungeons at any camera height while keeping torches bright, plus zero-cost cool cyan/swamp shadow neutralization compatible with TaleSpire atmospheres and weather mods.
- **Custom 3D LUTs (`.cube` & `.png`)**: Drop `.cube` (including hybrid 1D+3D shaper LUTs) or `.png` LUTs (horizontal/vertical strips and `64×64` / `512×512` square grids/HaldCLUTs) into `LUTs/` and click **Reload** without restarting the game. Includes 5 built-in presets (*Dark Fantasy*, *Warm Candlelight*, *Cold North*, *Cinematic Teal & Orange*, *Noir*).
- **Fine-Tuning & EN/RU UI**: Ready out of the box (**ACES Filmic**, Auto Exposure, Local Exposure, and Indoor Darkening enabled by default) with a compact dark panel, collapsible **Adv** drawers next to every feature, instant **Hold: Before** comparison, and a live **EN / RU** toggle right in the header (English by default).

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
- **Честные HDR-тонемапперы**: переключение между **AgX**, **AgX Punchy**, **ACES Filmic** и **Vanilla** — работает напрямую в линейном HDR-стеке TaleSpire (включая фоторежим и катсцены) и сохраняет работу игрового ползунка **Atmosphere Settings → Exposure** для тёмных ночей и подземелий.
- **Гистограммная GPU-автоэкспозиция**: плавная адаптация яркости с отсечением процентилей (игнорирует чёрные края среза и резкие блики) и раздельной скоростью адаптации **на свет / в тень**.
- **3D Bilateral Grid локальная экспозиция**: подъём глубоких теней и сжатие широких пересветов без ореолов вокруг факелов и крыш (с защитой яркого свечения огня и магии) + ползунок **Чёткость деталей**.
- **Затемнение помещений и нейтральные тени**: лёгкое определение крыш и перекрытий на любой высоте камеры, приглушающее ambient в комнатах и данжах при сохранении ярких факелов, а также бесплатная по FPS нейтрализация сине-болотного тинта в тенях с полной совместимостью с атмосферами игры и погодными модами.
- **Кастомные 3D LUT (`.cube` и `.png`)**: закиньте `.cube` (включая гибридные 1D+3D) или `.png` LUT (горизонтальные/вертикальные полосы и квадратные `64×64` / `512×512` сетки/HaldCLUT) в папку `LUTs/` и нажмите **Обновить** без перезапуска игры. Встроено 5 готовых пресетов (*Dark Fantasy*, *Warm Candlelight*, *Cold North*, *Cinematic Teal & Orange*, *Noir*).
- **Тонкая настройка и языки `EN / RU`**: работает «из коробки» (**ACES Filmic**, автоэкспозиция, локальная экспозиция и затемнение помещений включены по умолчанию), компактное тёмное меню со сворачиваемыми вкладками **Доп** рядом с каждой функцией, мгновенная кнопка **Удерж.: До** и переключатель **EN / RU** в шапке окна (по умолчанию английский).

### Управление
- **`F4`** — открыть / закрыть окно `TSCustomLut` (`Esc` закрывает окно). Клавишу можно переназначить во вкладке **Config editor** менеджера модов.

### Установка
- Установите мод через **Gale** или **r2modman** из Thunderstore (либо импортируйте `.zip` из [GitHub Releases](https://github.com/G4ndja/TSCustomLut/releases) как локальный мод).

### Благодарности и лицензия
Встроенная установка флага моддинга (`AppStateManager.UsingCodeInjection`) и отображение в списке `"Installed Mods:"` на экране входа реализованы по мотивам плагина [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (`Barry Coding`, `HolloFox`, MIT). Подробности: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).  
Проект распространяется под лицензией [MIT](LICENSE).

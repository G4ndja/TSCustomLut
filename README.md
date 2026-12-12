# TSCustomLut

> ⚠️ **Vibecoded Mod** — Built with AI in Google Antigravity (MIT).  
> ⚠️ **Vibecoded мод** — создан с ИИ в Google Antigravity (MIT).

| Before (Vanilla TaleSpire) | After (TSCustomLut) |
| :---: | :---: |
| ![Before — Tavern Interior](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/before_tavern.jpg) | ![After — Tavern Interior](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/after_tavern.jpg) |
| ![Before — Sunny Street](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/before_street.jpg) | ![After — Sunny Street](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/after_street.jpg) |

---

## English

Client-side color grading, HDR tonemapping, and custom 3D LUT mod for **TaleSpire**.  
The **HDR Tonemapper** heading confirms that the board camera is using the HDR path. **Vanilla** keeps the game's own grading. If you see **LDR fallback**, the mod can adjust the displayed image, but it cannot recover clipped highlights.

### Features
- **Neutral Shadows**: Cleans up the harsh cyan/swamp cast in dark stone, wood, and dungeons while keeping torches, foliage, water, and warm sunsets natural.
- **HDR Tonemappers**: Choose between **ACES Filmic** (default), **AgX**, **AgX Punchy**, or **Vanilla** for softer highlights and richer shadows without losing TaleSpire's atmosphere exposure slider.
- **Auto & Local Exposure**: Smoothly adapts brightness between sunlit outdoor maps and dark dungeons, lifting unreadable shadows while keeping firelight and spells glowing brightly.
- **Indoor Darkening**: Detects roofed rooms and dungeons at any camera height and gently dims leaking outdoor light inside, while preserving warm torches and fireplaces.
- **Custom 3D LUTs**: Includes 5 built-in looks (*Dark Fantasy*, *Warm Candlelight*, *Cold North*, *Cinematic Teal & Orange*, *Noir*) and supports your own `.cube` / `.png` LUT files stored safely in `BepInEx/config/TSCustomLut/LUTs/` (survives mod updates).
- **Clean EN / RU Menu**: Compact dark UI with collapsible **Adv** panels, instant **Hold: Before** comparison, saved window position, and live **EN / RU** switching.

### Controls
- **`F4`** — Open / close the `TSCustomLut` menu (`Esc` closes the menu). Rebindable via your mod manager's **Config editor**.
- **Reset All** restores the default image settings and deselects the LUT. Your LUT files stay in place.
- **Right-Click on any slider** — Reset that slider back to its default value.

### Installation
- Install via **Gale** or **r2modman** directly from Thunderstore, or import the `.zip` from [GitHub Releases](https://github.com/G4ndja/TSCustomLut/releases) as a local mod.

---

## Русский

Клиентский мод для цветокоррекции, HDR-тонемаппинга и кастомных 3D LUT в **TaleSpire**.  
Заголовок **HDR Тонемаппер** означает, что мод обрабатывает изображение камеры доски в HDR. В режиме **Vanilla** сохраняется цветокоррекция игры. При надписи **Резервный LDR** мод корректирует готовое изображение и не может восстановить уже потерянные детали в светах.

### Возможности
- **Нейтральные тени**: убирает холодный болотно-голубой налёт с тёмного камня, дерева и подземелий, не затрагивая факелы, зелень, воду и тёплые закаты.
- **HDR-тонемапперы**: выбор между **ACES Filmic** (по умолчанию), **AgX**, **AgX Punchy** и **Vanilla** — мягкие яркие света и глубокие тени с сохранением игрового ползунка экспозиции атмосферы.
- **Авто и локальная экспозиция**: плавно подстраивает яркость между яркой улицей и тёмными данжами, вытягивая детали в тенях без приглушения факелов и магии.
- **Затемнение помещений**: определяет комнаты под крышей и подземелья на любой высоте камеры, приглушая лишний уличный свет внутри и оставляя яркий свет от огня.
- **Кастомные 3D LUT**: 5 встроенных пресетов (*Dark Fantasy*, *Warm Candlelight*, *Cold North*, *Cinematic Teal & Orange*, *Noir*) и поддержка ваших `.cube` / `.png` файлов в папке `BepInEx/config/TSCustomLut/LUTs/` (не удаляются при обновлении мода).
- **Удобный интерфейс `EN / RU`**: компактное тёмное окно со скрытыми вкладками **Доп**, кнопкой мгновенного сравнения **Удерж.: До**, сохранением позиции и переключением языка в шапке.

### Управление
- **`F4`** — открыть / закрыть меню `TSCustomLut` (`Esc` закрывает меню). Клавишу можно переназначить в **Config editor** менеджера модов.
- **Сброс всех** возвращает исходные настройки изображения и снимает выбор LUT. Файлы LUT остаются на диске.
- **ПКМ по любому ползунку** — сбросить конкретный параметр к значению по умолчанию.

### Установка
- Установите через **Gale** или **r2modman** из Thunderstore либо импортируйте `.zip` из [GitHub Releases](https://github.com/G4ndja/TSCustomLut/releases) как локальный мод.

---

### Credits, Open-Source Algorithms & License
- **Modding Flag & Login Badge**: Adapted from [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (`Barry Coding`, `HolloFox`, MIT).
- **AgX Tonemapper**: Based on Troy Sobotka's open-source [AgX](https://github.com/sobotka/AgX) / Blender 4.0 color transform.
- **ACES Filmic**: Based on Stephen Hill's open [ACES RRT+ODT analytical fit](https://github.com/TheRealMJP/BakingLab/blob/master/BakingLab/ACES.hlsl) (MIT).
- **Local Exposure**: Inspired by real-time [Bilateral Grid](https://groups.csail.mit.edu/graphics/bilagrid/) local tone mapping (Chen, Paris & Durand, MIT CSAIL).
- **Auto Exposure**: Standard real-time log-luminance histogram eye adaptation with percentile trimming.

Full legal notices: [THIRD-PARTY-NOTICES.md](https://github.com/G4ndja/TSCustomLut/blob/main/THIRD-PARTY-NOTICES.md) · Licensed under the **[MIT License](https://github.com/G4ndja/TSCustomLut/blob/main/LICENSE)**.

# TSCustomLut

> ⚠️ **Vibecoded Mod** — Built with AI in Google Antigravity (MIT).  
> ⚠️ **Vibecoded мод** — создан с ИИ в Google Antigravity (MIT).

| Before / До · TaleSpire | After / После · TSCustomLut |
| :---: | :---: |
| ![Lanterns along the market street — vanilla TaleSpire](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/before_lanterns.jpg) | ![Lanterns along the market street — TSCustomLut](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/after_lanterns.jpg) |
| ![Sunlight on the waterfront — vanilla TaleSpire](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/before_waterfront.jpg) | ![Sunlight on the waterfront — TSCustomLut](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/after_waterfront.jpg) |
| ![Harbor house in the shade — vanilla TaleSpire](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/before_harbor_house.jpg) | ![Harbor house in the shade — TSCustomLut](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/after_harbor_house.jpg) |
| ![Snowy harbor at night — vanilla TaleSpire](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/before_winter_harbor.jpg) | ![Snowy harbor at night — TSCustomLut](https://raw.githubusercontent.com/G4ndja/TSCustomLut/main/docs/after_winter_harbor.jpg) |

**I recommend using this mod with my other mods!**

**Рекомендую использовать с другими моими модами!**

[TSDynamicWeatherEffects](https://thunderstore.io/c/talespire/p/TSModding/TSDynamicWeatherEffects/)

### Controls / Управление

- **F4** opens or closes the menu. **Esc** closes it. You can rebind F4 in your mod manager’s **Config editor**.
- **F4** открывает и закрывает меню. **Esc** закрывает его. Переназначить F4 можно в **Config editor** менеджера модов.
- **Hold: Before** shows the original image while you hold the button. Right-click a slider to reset it. **Reset All** restores the default image settings and deselects the LUT. Your LUT files stay on disk.
- **Удерж.: До** показывает исходное изображение, пока вы держите кнопку. ПКМ по ползунку сбрасывает его значение. **Сброс всех** возвращает исходные настройки изображения и снимает выбор LUT. Файлы LUT остаются на диске.

### Installation / Установка

Install from Thunderstore with **Gale** or **r2modman**, or import the ZIP from [GitHub Releases](https://github.com/G4ndja/TSCustomLut/releases) as a local mod.

Установите мод из Thunderstore через **Gale** или **r2modman** либо импортируйте ZIP из [GitHub Releases](https://github.com/G4ndja/TSCustomLut/releases) как локальный мод.

## English

TSCustomLut adjusts lighting and color on your own screen in **TaleSpire**.

- **HDR tonemapping** preserves detail in bright snow and sunlit streets. Choose **ACES Filmic** (default), **AgX** or **AgX Punchy**. The atmosphere exposure slider still works. **Vanilla** keeps the game’s own color grading.
- **Auto and Local Exposure** adapt to changes in light as you move indoors or outdoors. Local exposure softens broad highlights and lifts shadows while keeping small flames bright.
- **Indoor Darkening** reduces stray daylight in roofed rooms and dungeons.
- **Neutral Shadows** reduces the blue-green tint on stone and wood in the shade.
- Choose from five built-in **3D LUTs** (*Dark Fantasy*, *Warm Candlelight*, *Cold North*, *Cinematic Teal & Orange* and *Noir*). Add your own `.cube` and `.png` files to `BepInEx/config/TSCustomLut/LUTs/`. They stay in place when you update the mod.
- **EN / RU** switches the menu language. The mod remembers your language and window position.

The **HDR Tonemapper** heading confirms that HDR is active. **LDR fallback** means the mod can adjust the displayed image but cannot recover clipped highlights.

## Русский

TSCustomLut меняет освещение и цвет в **TaleSpire** только на вашем экране.

- **HDR-тонемаппинг** сохраняет фактуру снега и освещённых солнцем улиц. На выбор доступны **ACES Filmic** (по умолчанию), **AgX** и **AgX Punchy**. Ползунок экспозиции в настройках атмосферы продолжает работать. **Vanilla** сохраняет цветокоррекцию игры.
- **Автоэкспозиция и локальная экспозиция** подстраивают яркость при переходе с улицы в помещение и обратно. Локальная экспозиция приглушает большие светлые поверхности и осветляет тени, сохраняя яркость огня.
- **Затемнение помещений** приглушает лишний дневной свет в комнатах под крышей и подземельях.
- **Нейтральные тени** ослабляют сине-зелёный оттенок камня и дерева в тени.
- Выберите одну из пяти встроенных **3D LUT** (*Dark Fantasy*, *Warm Candlelight*, *Cold North*, *Cinematic Teal & Orange* и *Noir*). Добавьте свои файлы `.cube` и `.png` в `BepInEx/config/TSCustomLut/LUTs/`. Они сохранятся при обновлении мода.
- **EN / RU** переключает язык меню. Мод запоминает язык и положение окна.

Заголовок **HDR Тонемаппер** означает, что HDR активен. В режиме **Резервный LDR** мод корректирует готовое изображение и не может восстановить потерянные детали в светах.

---

### Credits, Open-Source Algorithms & License
- **Modding Flag & Login Badge**: Adapted from [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (`Barry Coding`, `HolloFox`, MIT).
- **AgX Tonemapper**: Based on Troy Sobotka's open-source [AgX](https://github.com/sobotka/AgX) / Blender 4.0 color transform.
- **ACES Filmic**: Based on Stephen Hill's open [ACES RRT+ODT analytical fit](https://github.com/TheRealMJP/BakingLab/blob/master/BakingLab/ACES.hlsl) (MIT).
- **Local Exposure**: Inspired by real-time [Bilateral Grid](https://groups.csail.mit.edu/graphics/bilagrid/) local tone mapping (Chen, Paris & Durand, MIT CSAIL).
- **Auto Exposure**: Standard real-time log-luminance histogram eye adaptation with percentile trimming.

Full legal notices: [THIRD-PARTY-NOTICES.md](https://github.com/G4ndja/TSCustomLut/blob/main/THIRD-PARTY-NOTICES.md) · Licensed under the **[MIT License](https://github.com/G4ndja/TSCustomLut/blob/main/LICENSE)**.

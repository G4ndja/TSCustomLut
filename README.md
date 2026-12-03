# TSCustomLut

Client-side true HDR tonemapping (**AgX**, **AgX Punchy**, **ACES Filmic**), GPU **Auto/Local Exposure**, and custom **3D LUT** (`.cube` / `.png`) color grading for TaleSpire.

Клиентский мод для честного HDR-тонемаппинга (**AgX**, **AgX Punchy**, **ACES Filmic**), GPU-адаптации / локальной экспозиции и кастомных **3D LUT** (`.cube` / `.png`) в TaleSpire.

## Features / Возможности
- **True HDR Tonemappers**: AgX, AgX Punchy, ACES Filmic, or Vanilla — runs inside Post-Processing Stack v2 (`AfterStack`) directly on TaleSpire's linear HDR buffer.
- **GPU Auto & Local Exposure**: Smooth eye adaptation and local shadow lift / highlight compression with zero CPU stalls.
- **Custom 3D LUTs**: Drop `.cube` (17³–64³) or 2D strip `.png` LUTs into the `LUTs/` folder and click **Reload** without restarting the game.
- **Built-in Looks**: Dark Fantasy, Warm Candlelight, Cold North, Cinematic Teal & Orange, Noir.
- **Fine-Tuning & Comparison**: Exposure, Temperature, Tint, Contrast, Saturation, Gamma, LUT Intensity, **Hold: Before**, and **Split-Screen** comparison.
- **Bilingual UI**: English / Русский toggle right in the window header.

## Controls / Управление
- Press **`F4`** to open or close the `TSCustomLut` window (rebindable via your mod manager's **Config editor**).
- Press **`Esc`** to close the window.

## Installation / Установка
Install via **Gale** or **r2modman** from Thunderstore, or import the `.zip` from Releases.

## Credits & License
- Uses standalone `"Installed Mods:"` login registration compatible with [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (MIT). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and [LICENSE](LICENSE).

# Third-Party Notices

## SetInjectionFlag

- **Project**: [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag)
- **Authors**: Barry Coding, HolloFox
- **Usage**: Standalone `AppStateManager.UsingCodeInjection = true` and registration of the active mod entry under `"Installed Mods:"` on TaleSpire's Login screen (`"Copyright Text"`).
- **License**: MIT License

```text
MIT License

Copyright (c) 2020 Barry Coding, 2023 HolloFox

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## Open-Source Shader & Color-Grading References

TSCustomLut implements its own HLSL/Compute shaders inspired by the following open color-science and real-time graphics algorithms:

- **AgX**: Troy Sobotka — [AgX](https://github.com/sobotka/AgX) / Blender 4.0 inset/outset display transform and polynomial contrast curve.
- **ACES Filmic**: Stephen Hill / MJP — [BakingLab ACES.hlsl](https://github.com/TheRealMJP/BakingLab/blob/master/BakingLab/ACES.hlsl) (MIT License), analytical fit of the Academy Color Encoding System RRT + sRGB ODT.
- **Bilateral Grid Local Tone Mapping**: Jiawen Chen, Sylvain Paris, Frédo Durand (MIT CSAIL) — *Real-Time Edge-Aware Image Processing with the Bilateral Grid* (SIGGRAPH 2007).
- **Log-Luminance Histogram Auto Exposure**: Standard real-time GPU log2-luminance histogram eye adaptation with percentile trimming.

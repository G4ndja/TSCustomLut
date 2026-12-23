using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TSCustomLut
{
    internal sealed class LutEntry
    {
        public string Name;             // saved in the settings
        public string Label;            // shown in the window, null for "no LUT"
        public string FilePath;
        public Func<float, float, float, Color> Colors;     // built-in LUTs
        public bool Failed;
        public int Size;
        public Vector3 DomainMin = Vector3.zero;
        public Vector3 DomainMax = Vector3.one;
        public Texture3D Texture;
    }

    internal sealed class LutLoader : IDisposable
    {
        private readonly string _lutDir;
        private readonly string _legacyLutDir;
        private readonly ManualLogSource _log;
        private readonly List<LutEntry> _entries = new List<LutEntry>();

        public List<LutEntry> Entries => _entries;
        public string LutDirectory => _lutDir;

        /// <summary>Goes up when the list was read again. All entries from before are gone then.</summary>
        public int Version { get; private set; }

        public LutLoader(string configLutDir, string legacyPluginLutDir, ManualLogSource log)
        {
            _lutDir = configLutDir;
            _legacyLutDir = legacyPluginLutDir;
            _log = log;
            EnsureDirectory();
            MigrateLegacyLuts();
            Reload();
        }

        internal void EnsureDirectory()
        {
            try
            {
                Directory.CreateDirectory(_lutDir);
                string readme = Path.Combine(_lutDir, "README.txt");
                if (!File.Exists(readme))
                {
                    File.WriteAllText(readme,
                        "Drop custom 3D LUT files (.cube) or 2D LUT PNGs (256x16, 1024x32, 64x64, 512x512) here.\r\n" +
                        "This folder lives under BepInEx\\config\\TSCustomLut\\LUTs so your LUTs survive mod updates.\r\n" +
                        "Then press 'Reload' in the TSCustomLut menu (F4).\r\n");
                }
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Could not create LUTs directory: {ex.Message}");
            }
        }

        private void MigrateLegacyLuts()
        {
            if (string.IsNullOrEmpty(_legacyLutDir) ||
                string.Equals(Path.GetFullPath(_legacyLutDir), Path.GetFullPath(_lutDir), StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(_legacyLutDir))
                return;

            try
            {
                int migrated = 0;
                foreach (string pattern in new[] { "*.cube", "*.png" })
                {
                    foreach (string src in Directory.GetFiles(_legacyLutDir, pattern, SearchOption.TopDirectoryOnly))
                    {
                        string fileName = Path.GetFileName(src);
                        string dst = Path.Combine(_lutDir, fileName);
                        if (!File.Exists(dst))
                        {
                            File.Copy(src, dst, false);
                            migrated++;
                        }
                    }
                }
                if (migrated > 0)
                    _log?.LogInfo($"Migrated {migrated} custom LUT file(s) from legacy plugins/LUTs to {_lutDir}.");
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Could not migrate legacy LUTs: {ex.Message}");
            }
        }

        /// <summary>
        /// Lists the built-in LUTs and the files in the folder. A file is read only when it is selected: a large .cube
        /// takes a quarter of a second, and a full folder used to delay the start of the game by that much per file.
        /// </summary>
        public void Reload()
        {
            EnsureDirectory();
            ClearTextures();
            Version++;
            _entries.Add(new LutEntry { Name = LutState.NoLut });

            AddBuiltIn("Dark Fantasy", (r, g, b) =>
            {
                float l = r * 0.2126f + g * 0.7152f + b * 0.0722f;
                r = Mathf.Lerp(l, r, 0.85f);
                g = Mathf.Lerp(l, g, 0.85f);
                b = Mathf.Lerp(l, b, 0.90f);
                r = Mathf.Pow(Mathf.Clamp01(r), 1.08f) * 1.02f;
                g = Mathf.Pow(Mathf.Clamp01(g), 1.10f) * 0.99f;
                b = Mathf.Pow(Mathf.Clamp01(b), 1.04f) * 1.04f + 0.015f * (1f - l);
                return new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b), 1f);
            });

            AddBuiltIn("Warm Candlelight", (r, g, b) =>
            {
                r = Mathf.Clamp01(Mathf.Pow(r, 0.94f) * 1.07f);
                g = Mathf.Clamp01(Mathf.Pow(g, 1.00f) * 1.01f);
                b = Mathf.Clamp01(Mathf.Pow(b, 1.12f) * 0.88f);
                return new Color(r, g, b, 1f);
            });

            AddBuiltIn("Cold North", (r, g, b) =>
            {
                float l = r * 0.2126f + g * 0.7152f + b * 0.0722f;
                r = Mathf.Clamp01(Mathf.Lerp(l, r, 0.82f) * 0.91f);
                g = Mathf.Clamp01(Mathf.Lerp(l, g, 0.88f) * 0.99f);
                b = Mathf.Clamp01(Mathf.Lerp(l, b, 0.96f) * 1.09f + 0.02f * (1f - l));
                return new Color(r, g, b, 1f);
            });

            AddBuiltIn("Cinematic Teal & Orange", (r, g, b) =>
            {
                float l = r * 0.2126f + g * 0.7152f + b * 0.0722f;
                float shadow = Mathf.Clamp01(1f - l * 1.6f);
                float high = Mathf.Clamp01((l - 0.35f) * 1.5f);
                r = Mathf.Clamp01(r - 0.05f * shadow + 0.08f * high);
                g = Mathf.Clamp01(g + 0.02f * shadow + 0.02f * high);
                b = Mathf.Clamp01(b + 0.08f * shadow - 0.07f * high);
                return new Color(r, g, b, 1f);
            });

            AddBuiltIn("Noir", (r, g, b) =>
            {
                float l = r * 0.299f + g * 0.587f + b * 0.114f;
                l = Mathf.Clamp01((l - 0.5f) * 1.25f + 0.5f);
                return new Color(l, l, l, 1f);
            });

            var files = new List<string>();
            try
            {
                files.AddRange(Directory.GetFiles(_lutDir, "*.cube", SearchOption.TopDirectoryOnly));
                files.AddRange(Directory.GetFiles(_lutDir, "*.png", SearchOption.TopDirectoryOnly));
            }
            catch (Exception ex) { _log?.LogWarning($"Could not read the LUT folder: {ex.Message}"); }
            files.Sort(StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                string baseName = Path.GetFileNameWithoutExtension(file), name = baseName;
                for (int n = 1; _entries.Exists(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)); n++)
                    name = n == 1 ? $"{baseName} ({ext})" : $"{baseName} ({ext} #{n})";
                _entries.Add(new LutEntry { Name = name, Label = name, FilePath = file });
            }
        }

        /// <summary>The LUT with this name, read from its file if needed. "None" when there is no such LUT.</summary>
        public LutEntry Select(string name)
        {
            LutEntry entry = _entries.Find(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) ?? _entries[0];
            if (entry.Texture != null || entry.Failed || entry == _entries[0]) return entry;
            try
            {
                if (entry.Colors != null)
                    entry.Texture = BuildProceduralLut(entry.Size = 16, entry.Colors);
                else if (entry.FilePath.EndsWith(".cube", StringComparison.OrdinalIgnoreCase))
                    entry.Texture = LoadCube(entry.FilePath, _log, out entry.Size, out entry.DomainMin, out entry.DomainMax);
                else
                    entry.Texture = LoadPngLut(entry.FilePath, out entry.Size);
                _log?.LogInfo($"Loaded LUT '{entry.Name}' ({entry.Size}x{entry.Size}x{entry.Size}).");
            }
            catch (Exception ex)
            {
                entry.Failed = true;
                _log?.LogWarning($"Failed to load LUT '{entry.Name}': {ex.Message}");
            }
            return entry;
        }

        // The prefix is part of the saved setting, so it stays in the name.
        private void AddBuiltIn(string label, Func<float, float, float, Color> colors) =>
            _entries.Add(new LutEntry { Name = "[Built-in] " + label, Label = label, Colors = colors });

        private static Texture3D BuildProceduralLut(int size, Func<float, float, float, Color> fn)
        {
            var colors = new Color[size * size * size];
            float inv = 1f / (size - 1);
            int idx = 0;
            for (int b = 0; b < size; b++)
            {
                float bf = b * inv;
                for (int g = 0; g < size; g++)
                {
                    float gf = g * inv;
                    for (int r = 0; r < size; r++)
                        colors[idx++] = fn(r * inv, gf, bf);
                }
            }

            var tex = new Texture3D(size, size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 0,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels(colors);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture3D LoadCube(string path, ManualLogSource log, out int size, out Vector3 domainMin, out Vector3 domainMax)
        {
            size = 0;
            int shaper1DSize = 0;
            domainMin = Vector3.zero;
            domainMax = Vector3.one;
            Vector3 fileDomainMin = Vector3.zero;
            Vector3 fileDomainMax = Vector3.one;
            bool hasFileDomain = false;
            Vector3 input3DMin = Vector3.zero;
            Vector3 input3DMax = Vector3.one;
            bool has3DInputRange = false;
            Vector3 shaperMin = Vector3.zero;
            Vector3 shaperMax = Vector3.one;
            bool hasShaperRange = false;
            Color[] shaper1D = null;
            Color[] colors = null;
            int idx1D = 0;
            int idx3D = 0;

            using (var sr = new StreamReader(path))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    int hash = line.IndexOf('#');
                    if (hash >= 0) line = line.Substring(0, hash);
                    line = line.Trim();
                    if (line.Length == 0) continue;

                    if (line.StartsWith("LUT_1D_SIZE", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out shaper1DSize) && shaper1DSize >= 2 && shaper1DSize <= 65536)
                            shaper1D = new Color[shaper1DSize];
                        continue;
                    }

                    if (line.StartsWith("LUT_3D_SIZE", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out size) && size >= 2 && size <= 128)
                            colors = new Color[size * size * size];
                        continue;
                    }

                    if (line.StartsWith("DOMAIN_MIN", StringComparison.OrdinalIgnoreCase))
                    {
                        var p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length >= 4 && TryParseF(p[1], out float x) && TryParseF(p[2], out float y) && TryParseF(p[3], out float z))
                        {
                            fileDomainMin = new Vector3(x, y, z);
                            hasFileDomain = true;
                        }
                        continue;
                    }

                    if (line.StartsWith("DOMAIN_MAX", StringComparison.OrdinalIgnoreCase))
                    {
                        var p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length >= 4 && TryParseF(p[1], out float x) && TryParseF(p[2], out float y) && TryParseF(p[3], out float z))
                        {
                            fileDomainMax = new Vector3(x, y, z);
                            hasFileDomain = true;
                        }
                        continue;
                    }

                    if (line.StartsWith("LUT_3D_INPUT_RANGE", StringComparison.OrdinalIgnoreCase))
                    {
                        var p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length >= 3 && TryParseF(p[1], out float lo) && TryParseF(p[2], out float hi))
                        {
                            input3DMin = new Vector3(lo, lo, lo);
                            input3DMax = new Vector3(hi, hi, hi);
                            has3DInputRange = true;
                        }
                        continue;
                    }

                    if (line.StartsWith("LUT_1D_INPUT_RANGE", StringComparison.OrdinalIgnoreCase))
                    {
                        var p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length >= 3 && TryParseF(p[1], out float lo) && TryParseF(p[2], out float hi))
                        {
                            shaperMin = new Vector3(lo, lo, lo);
                            shaperMax = new Vector3(hi, hi, hi);
                            hasShaperRange = true;
                        }
                        continue;
                    }

                    // Strict numeric parsing: ignore metadata/non-numeric lines without corrupting the 3D table
                    var tokens = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length < 3 ||
                        !TryParseF(tokens[0], out float r) ||
                        !TryParseF(tokens[1], out float g) ||
                        !TryParseF(tokens[2], out float b))
                        continue;

                    if (shaper1D != null && idx1D < shaper1D.Length)
                    {
                        shaper1D[idx1D++] = new Color(r, g, b, 1f);
                        continue;
                    }

                    if (colors == null || idx3D >= colors.Length) continue;
                    colors[idx3D++] = new Color(r, g, b, 1f);
                }
            }

            if (colors == null || size < 2)
            {
                if (shaper1DSize > 0)
                    throw new InvalidDataException("1D .cube LUTs without a 3D table are not supported.");
                throw new InvalidDataException("Missing or invalid LUT_3D_SIZE header.");
            }

            if (idx3D < colors.Length)
                throw new InvalidDataException($"Incomplete .cube LUT (size={size}, read={idx3D}/{colors.Length}).");

            // If hybrid 1D+3D .cube includes a 1D shaper table, bake lut3D(shaper1D(x)) on CPU at load time
            if (shaper1D != null && idx1D == shaper1D.Length)
            {
                Vector3 bake3DMin = has3DInputRange ? input3DMin : (hasShaperRange ? fileDomainMin : Vector3.zero);
                Vector3 bake3DMax = has3DInputRange ? input3DMax : (hasShaperRange ? fileDomainMax : Vector3.one);
                colors = BakeShaperInto3DLut(shaper1D, colors, size, bake3DMin, bake3DMax);
                if (hasShaperRange)
                {
                    domainMin = shaperMin;
                    domainMax = shaperMax;
                }
                else if (hasFileDomain)
                {
                    domainMin = fileDomainMin;
                    domainMax = fileDomainMax;
                }
                else
                {
                    domainMin = Vector3.zero;
                    domainMax = Vector3.one;
                }
                log?.LogInfo($"Baked {idx1D}-entry 1D shaper into {size}³ 3D LUT '{Path.GetFileName(path)}'.");
            }
            else
            {
                domainMin = has3DInputRange ? input3DMin : fileDomainMin;
                domainMax = has3DInputRange ? input3DMax : fileDomainMax;
            }

            TextureFormat texFmt = SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf)
                ? TextureFormat.RGBAHalf
                : TextureFormat.RGBA32;
            var tex = new Texture3D(size, size, size, texFmt, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 0,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels(colors);
            tex.Apply(false, true);
            return tex;
        }

        private static Color[] BakeShaperInto3DLut(Color[] shaper1D, Color[] lut3D, int size, Vector3 domMin3D, Vector3 domMax3D)
        {
            var baked = new Color[size * size * size];
            float inv = 1f / (size - 1);
            int idx = 0;

            for (int b = 0; b < size; b++)
            {
                float sb = SampleShaperChannel(shaper1D, b * inv, 2);
                float nb = Mathf.Clamp01(Mathf.InverseLerp(domMin3D.z, domMax3D.z, sb));
                for (int g = 0; g < size; g++)
                {
                    float sg = SampleShaperChannel(shaper1D, g * inv, 1);
                    float ng = Mathf.Clamp01(Mathf.InverseLerp(domMin3D.y, domMax3D.y, sg));
                    for (int r = 0; r < size; r++)
                    {
                        float sr = SampleShaperChannel(shaper1D, r * inv, 0);
                        float nr = Mathf.Clamp01(Mathf.InverseLerp(domMin3D.x, domMax3D.x, sr));
                        baked[idx++] = Sample3DTrilinear(lut3D, size, nr, ng, nb);
                    }
                }
            }
            return baked;
        }

        private static float SampleShaperChannel(Color[] shaper, float t, int ch)
        {
            float pos = Mathf.Clamp01(t) * (shaper.Length - 1);
            int i0 = Mathf.Min(shaper.Length - 1, (int)pos);
            int i1 = Mathf.Min(shaper.Length - 1, i0 + 1);
            float f = pos - i0;
            float v0 = ch == 0 ? shaper[i0].r : (ch == 1 ? shaper[i0].g : shaper[i0].b);
            float v1 = ch == 0 ? shaper[i1].r : (ch == 1 ? shaper[i1].g : shaper[i1].b);
            return Mathf.Lerp(v0, v1, f);
        }

        private static Color Sample3DTrilinear(Color[] lut, int size, float r, float g, float b)
        {
            float rx = Mathf.Clamp01(r) * (size - 1);
            float gy = Mathf.Clamp01(g) * (size - 1);
            float bz = Mathf.Clamp01(b) * (size - 1);

            int x0 = (int)rx, y0 = (int)gy, z0 = (int)bz;
            int x1 = Mathf.Min(size - 1, x0 + 1);
            int y1 = Mathf.Min(size - 1, y0 + 1);
            int z1 = Mathf.Min(size - 1, z0 + 1);
            float fx = rx - x0, fy = gy - y0, fz = bz - z0;

            Color c000 = lut[(z0 * size + y0) * size + x0];
            Color c100 = lut[(z0 * size + y0) * size + x1];
            Color c010 = lut[(z0 * size + y1) * size + x0];
            Color c110 = lut[(z0 * size + y1) * size + x1];
            Color c001 = lut[(z1 * size + y0) * size + x0];
            Color c101 = lut[(z1 * size + y0) * size + x1];
            Color c011 = lut[(z1 * size + y1) * size + x0];
            Color c111 = lut[(z1 * size + y1) * size + x1];

            Color c00 = Color.Lerp(c000, c100, fx);
            Color c10 = Color.Lerp(c010, c110, fx);
            Color c01 = Color.Lerp(c001, c101, fx);
            Color c11 = Color.Lerp(c011, c111, fx);
            Color c0 = Color.Lerp(c00, c10, fy);
            Color c1 = Color.Lerp(c01, c11, fy);
            return Color.Lerp(c0, c1, fz);
        }

        private static Texture3D LoadPngLut(string path, out int size)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var tex2d = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!tex2d.LoadImage(bytes, false))
                    throw new InvalidDataException("PNG decode failed.");

                int w = tex2d.width;
                int h = tex2d.height;
                Color[] src = tex2d.GetPixels();
                Color[] dst;

                if (w == h * h && h >= 2 && h <= 64)
                {
                    size = h;
                    dst = new Color[size * size * size];
                    for (int b = 0; b < size; b++)
                    {
                        int xOffset = b * size;
                        for (int g = 0; g < size; g++)
                        {
                            int y = (size - 1) - g;
                            int rowStart = y * w + xOffset;
                            int dstStart = (b * size + g) * size;
                            for (int r = 0; r < size; r++)
                                dst[dstStart + r] = src[rowStart + r];
                        }
                    }
                }
                else if (h == w * w && w >= 2 && w <= 64)
                {
                    size = w;
                    dst = new Color[size * size * size];
                    for (int b = 0; b < size; b++)
                    {
                        int sliceTop = b * size;
                        for (int g = 0; g < size; g++)
                        {
                            int y = (h - 1) - (sliceTop + g);
                            int rowStart = y * w;
                            int dstStart = (b * size + g) * size;
                            for (int r = 0; r < size; r++)
                                dst[dstStart + r] = src[rowStart + r];
                        }
                    }
                }
                else if (w == h && (w == 64 || w == 512))
                {
                    // Two layouts have the same size: Hald CLUT, where the pixels simply follow each other, and a grid of
                    // tiles. Neighbours in a LUT have similar colors, so the right layout is the smoother one.
                    int level = w == 64 ? 4 : 8;
                    size = level * level;
                    var hald = new Color[size * size * size];
                    var tiles = new Color[hald.Length];
                    for (int i = 0; i < hald.Length; i++)
                    {
                        hald[i] = src[(h - 1 - i / w) * w + i % w];
                        int r = i % size, g = i / size % size, b = i / (size * size);
                        tiles[i] = src[(h - 1 - (b / level * size + g)) * w + b % level * size + r];
                    }
                    dst = Roughness(hald, size) <= Roughness(tiles, size) ? hald : tiles;
                }
                else
                {
                    throw new InvalidDataException($"Unsupported 2D LUT dimensions {w}x{h} (supported: 256x16, 1024x32, 4096x64 strips or 64x64 / 512x512 square LUTs).");
                }

                var tex3d = new Texture3D(size, size, size, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 0,
                    hideFlags = HideFlags.HideAndDontSave
                };
                tex3d.SetPixels(dst);
                tex3d.Apply(false, true);
                return tex3d;
            }
            finally
            {
                Object.Destroy(tex2d);
            }
        }

        /// <summary>Sum of the squared steps between neighbours along red, green and blue.</summary>
        private static float Roughness(Color[] lut, int size)
        {
            float sum = 0f;
            for (int i = 0; i < lut.Length; i++)
            {
                if (i % size > 0) sum += Step(lut[i], lut[i - 1]);
                if (i / size % size > 0) sum += Step(lut[i], lut[i - size]);
                if (i >= size * size) sum += Step(lut[i], lut[i - size * size]);
            }
            return sum;

            static float Step(Color a, Color b) => ((Vector4)(a - b)).sqrMagnitude;
        }

        private static bool TryParseF(string s, out float value)
        {
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !float.IsNaN(value) && !float.IsInfinity(value))
                return true;
            value = 0f;
            return false;
        }

        private void ClearTextures()
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Texture != null)
                    Object.Destroy(_entries[i].Texture);
            }
            _entries.Clear();
        }

        public void Dispose() => ClearTextures();
    }
}

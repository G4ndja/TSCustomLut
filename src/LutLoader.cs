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
        public string Name;
        public string DisplayLabel;
        public string FilePath;
        public bool IsBuiltIn;
        public int Size;
        public Vector3 DomainMin = Vector3.zero;
        public Vector3 DomainMax = Vector3.one;
        public Texture3D Texture;
    }

    internal sealed class LutLoader : IDisposable
    {
        private readonly string _lutDir;
        private readonly ManualLogSource _log;
        private readonly List<LutEntry> _entries = new List<LutEntry>();

        public IReadOnlyList<LutEntry> Entries => _entries;
        public string LutDirectory => _lutDir;

        public LutLoader(string pluginDir, ManualLogSource log)
        {
            _lutDir = Path.Combine(pluginDir, "LUTs");
            _log = log;
            EnsureDirectory();
            Reload();
        }

        private void EnsureDirectory()
        {
            try
            {
                Directory.CreateDirectory(_lutDir);
                string readme = Path.Combine(_lutDir, "README.txt");
                if (!File.Exists(readme))
                {
                    File.WriteAllText(readme,
                        "Drop custom 3D LUT files (.cube, 17/32/33/64) or 2D LUT strip PNGs (e.g. 256x16, 1024x32) here.\r\n" +
                        "Then press 'Reload' in the TSCustomLut menu (F4).\r\n");
                }
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Could not create LUTs directory: {ex.Message}");
            }
        }

        public void Reload()
        {
            ClearTextures();
            _entries.Add(new LutEntry { Name = "None", IsBuiltIn = true, Size = 0, Texture = null });

            AddBuiltIn("[Built-in] Dark Fantasy", BuildProceduralLut(16, (r, g, b) =>
            {
                float l = r * 0.2126f + g * 0.7152f + b * 0.0722f;
                r = Mathf.Lerp(l, r, 0.85f);
                g = Mathf.Lerp(l, g, 0.85f);
                b = Mathf.Lerp(l, b, 0.90f);
                r = Mathf.Pow(Mathf.Clamp01(r), 1.08f) * 1.02f;
                g = Mathf.Pow(Mathf.Clamp01(g), 1.10f) * 0.99f;
                b = Mathf.Pow(Mathf.Clamp01(b), 1.04f) * 1.04f + 0.015f * (1f - l);
                return new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b), 1f);
            }));

            AddBuiltIn("[Built-in] Warm Candlelight", BuildProceduralLut(16, (r, g, b) =>
            {
                r = Mathf.Clamp01(Mathf.Pow(r, 0.94f) * 1.07f);
                g = Mathf.Clamp01(Mathf.Pow(g, 1.00f) * 1.01f);
                b = Mathf.Clamp01(Mathf.Pow(b, 1.12f) * 0.88f);
                return new Color(r, g, b, 1f);
            }));

            AddBuiltIn("[Built-in] Cold North", BuildProceduralLut(16, (r, g, b) =>
            {
                float l = r * 0.2126f + g * 0.7152f + b * 0.0722f;
                r = Mathf.Clamp01(Mathf.Lerp(l, r, 0.82f) * 0.91f);
                g = Mathf.Clamp01(Mathf.Lerp(l, g, 0.88f) * 0.99f);
                b = Mathf.Clamp01(Mathf.Lerp(l, b, 0.96f) * 1.09f + 0.02f * (1f - l));
                return new Color(r, g, b, 1f);
            }));

            AddBuiltIn("[Built-in] Cinematic Teal & Orange", BuildProceduralLut(16, (r, g, b) =>
            {
                float l = r * 0.2126f + g * 0.7152f + b * 0.0722f;
                float shadow = Mathf.Clamp01(1f - l * 1.6f);
                float high = Mathf.Clamp01((l - 0.35f) * 1.5f);
                r = Mathf.Clamp01(r - 0.05f * shadow + 0.08f * high);
                g = Mathf.Clamp01(g + 0.02f * shadow + 0.02f * high);
                b = Mathf.Clamp01(b + 0.08f * shadow - 0.07f * high);
                return new Color(r, g, b, 1f);
            }));

            AddBuiltIn("[Built-in] Noir", BuildProceduralLut(16, (r, g, b) =>
            {
                float l = r * 0.299f + g * 0.587f + b * 0.114f;
                l = Mathf.Clamp01((l - 0.5f) * 1.25f + 0.5f);
                return new Color(l, l, l, 1f);
            }));

            if (!Directory.Exists(_lutDir)) return;

            var files = new List<string>();
            files.AddRange(Directory.GetFiles(_lutDir, "*.cube", SearchOption.TopDirectoryOnly));
            files.AddRange(Directory.GetFiles(_lutDir, "*.png", SearchOption.TopDirectoryOnly));
            files.Sort(StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                try
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    string name = Path.GetFileNameWithoutExtension(file);
                    Vector3 domMin = Vector3.zero;
                    Vector3 domMax = Vector3.one;
                    Texture3D tex = ext == ".cube"
                        ? LoadCube(file, _log, out int size, out domMin, out domMax)
                        : LoadPngStrip(file, out size);

                    if (tex != null && size > 1)
                    {
                        _entries.Add(new LutEntry
                        {
                            Name = name,
                            DisplayLabel = $"{name}  ({size}³)",
                            FilePath = file,
                            IsBuiltIn = false,
                            Size = size,
                            DomainMin = domMin,
                            DomainMax = domMax,
                            Texture = tex
                        });
                        _log?.LogInfo($"Loaded LUT '{name}' ({size}x{size}x{size}) from {Path.GetFileName(file)}");
                    }
                }
                catch (Exception ex)
                {
                    _log?.LogWarning($"Failed to load LUT '{Path.GetFileName(file)}': {ex.Message}");
                }
            }
        }

        public LutEntry FindByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return _entries[0];
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return _entries[i];
            }
            return _entries[0];
        }

        private void AddBuiltIn(string name, Texture3D tex)
        {
            _entries.Add(new LutEntry
            {
                Name = name,
                DisplayLabel = $"{name}  ({tex.width}³)",
                IsBuiltIn = true,
                Size = tex.width,
                Texture = tex
            });
        }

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
                    {
                        colors[idx++] = fn(r * inv, gf, bf);
                    }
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
            Color[] colors = null;
            int skipped1D = 0;
            int idx = 0;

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
                        if (parts.Length >= 2)
                            int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out shaper1DSize);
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
                        if (p.Length >= 4)
                            domainMin = new Vector3(ParseF(p[1]), ParseF(p[2]), ParseF(p[3]));
                        continue;
                    }

                    if (line.StartsWith("DOMAIN_MAX", StringComparison.OrdinalIgnoreCase))
                    {
                        var p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length >= 4)
                            domainMax = new Vector3(ParseF(p[1]), ParseF(p[2]), ParseF(p[3]));
                        continue;
                    }

                    if (char.IsLetter(line[0])) continue; // TITLE, LUT_1D_INPUT_RANGE, etc.

                    var tokens = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length < 3) continue;

                    // If a hybrid 1D+3D .cube has a leading 1D shaper table, skip those entries cleanly
                    if (shaper1DSize > 0 && skipped1D < shaper1DSize)
                    {
                        skipped1D++;
                        continue;
                    }

                    if (colors == null || idx >= colors.Length) continue;

                    // Per Adobe Cube LUT 1.0 spec, entries are output RGB values directly;
                    // DOMAIN_MIN / DOMAIN_MAX define the INPUT coordinate range (applied in shader).
                    colors[idx++] = new Color(ParseF(tokens[0]), ParseF(tokens[1]), ParseF(tokens[2]), 1f);
                }
            }

            if (colors == null || size < 2)
            {
                if (shaper1DSize > 0)
                    throw new InvalidDataException("1D .cube LUTs without a 3D table are not supported.");
                throw new InvalidDataException("Missing or invalid LUT_3D_SIZE header.");
            }

            if (idx < colors.Length)
                throw new InvalidDataException($"Incomplete .cube LUT (size={size}, read={idx}/{colors.Length}).");
            if (skipped1D > 0)
                log?.LogInfo($"Skipped leading {skipped1D}-entry 1D shaper table in '{Path.GetFileName(path)}'.");

            var tex = new Texture3D(size, size, size, TextureFormat.RGBAHalf, false)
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

        private static Texture3D LoadPngStrip(string path, out int size)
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
                    // Standard horizontal 2D LUT strip (e.g. 256x16, 1024x32, 4096x64)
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
                    // Vertical 2D LUT strip (e.g. 16x256, 32x1024)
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
                    int level = w == 64 ? 4 : 8;
                    size = level * level; // 16 or 64
                    dst = new Color[size * size * size];

                    // Auto-detect Classic HaldCLUT (row-major blocks) vs 8x8/4x4 Tile Grid (OBS/ReShade)
                    // At (x = w - size, yTop = level - 1): Classic HaldCLUT has (R=0, G=1, B=0) bright green,
                    // whereas Tile Grid has (R=0, G=(level-1)/(size-1), B=(level-1)/(size-1)) dark gray.
                    Color probe = src[((h - 1) - (level - 1)) * w + (w - size)];
                    bool isClassicHald = probe.g > 0.45f && probe.g > probe.b + 0.15f;

                    if (isClassicHald)
                    {
                        int idx = 0;
                        for (int yTop = 0; yTop < h; yTop++)
                        {
                            int rowStart = ((h - 1) - yTop) * w;
                            for (int x = 0; x < w; x++)
                                dst[idx++] = src[rowStart + x];
                        }
                    }
                    else
                    {
                        // Tile grid: level x level tiles of size x size slices
                        for (int b = 0; b < size; b++)
                        {
                            int tileX = (b % level) * size;
                            int tileYTop = (b / level) * size;
                            for (int g = 0; g < size; g++)
                            {
                                int y = (h - 1) - (tileYTop + g);
                                int rowStart = y * w + tileX;
                                int dstStart = (b * size + g) * size;
                                for (int r = 0; r < size; r++)
                                    dst[dstStart + r] = src[rowStart + r];
                            }
                        }
                    }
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

        private static float ParseF(string s) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;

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

using UnityEngine;

namespace TSCustomLut
{
    /// <summary>
    /// The LUTs that come with the mod. They change color in Oklab, where lightness, saturation and hue are separate:
    /// black, white and the order of brightness stay, light of fire can be spared, and a color that does not fit the
    /// screen loses saturation instead of being cut off.
    /// </summary>
    internal sealed class LutLook
    {
        public const int Size = 33;

        public string Name, Russian;
        public float Contrast = 1f;             // around middle grey
        public float Brightness = 1f;           // above 1: brighter mid-tones
        public float Saturation = 1f;
        public float Fire = 1f;                 // saturation of orange and yellow instead of the one above
        public float Red = 1f;                  // the same for red
        public float Green = 1f;                // times the saturation above
        public float GreenTurn;                 // degrees, negative: towards yellow
        public Vector2 Shadows, Highlights;     // tint, x: green to red, y: blue to yellow. Not on black, white, fire and strong colors

        public static readonly LutLook[] All =
        {
            // Everyday look. Calms the acid greens of the game, a trace of cold in the shade and of warmth in the light.
            new LutLook
            {
                Name = "Film", Russian = "Плёнка", Contrast = 1.08f, Brightness = 1.04f, Saturation = 0.94f, Green = 0.78f, GreenTurn = -8f,
                Shadows = new Vector2(-0.006f, -0.012f), Highlights = new Vector2(0.003f, 0.012f)
            },
            // Late sun and taverns.
            new LutLook
            {
                Name = "Golden Hour", Russian = "Золотой час", Contrast = 1.05f, Brightness = 1.06f, Saturation = 0.95f, Fire = 1.08f, Red = 1.05f, Green = 0.78f, GreenTurn = -11f,
                Shadows = new Vector2(0.010f, 0.004f), Highlights = new Vector2(0.012f, 0.034f)
            },
            // Night. Everything goes blue and pale except fire.
            new LutLook
            {
                Name = "Moonlight", Russian = "Лунная ночь", Contrast = 0.98f, Brightness = 1.02f, Saturation = 0.55f, Red = 0.85f, Green = 0.7f,
                Shadows = new Vector2(-0.010f, -0.042f), Highlights = new Vector2(-0.012f, -0.030f)
            },
            // Dungeons, plague, war. Bleak, but blood stays red.
            new LutLook
            {
                Name = "Grim", Russian = "Мрачные земли", Contrast = 1.14f, Brightness = 1.03f, Saturation = 0.42f, Fire = 0.7f, Red = 0.9f, Green = 0.75f,
                Shadows = new Vector2(-0.010f, 0.002f), Highlights = new Vector2(-0.006f, 0.014f)
            }
        };

        /// <summary>One color of the picture, sRGB from 0 to 1.</summary>
        public Color Apply(float red, float green, float blue)
        {
            Vector3 lab = ToOklab(new Vector3(Mathf.GammaToLinearSpace(red), Mathf.GammaToLinearSpace(green), Mathf.GammaToLinearSpace(blue)));
            float light = Mathf.Clamp01(lab.x), chroma = new Vector2(lab.y, lab.z).magnitude, hue = Mathf.Atan2(lab.z, lab.y) * Mathf.Rad2Deg;
            float colored = Mathf.SmoothStep(0f, 1f, chroma / 0.08f), bright = Mathf.SmoothStep(0f, 1f, (chroma - 0.05f) / 0.07f);    // sand and skin are pale orange, but not fire
            float fire = Near(hue, 68f, 42f) * bright, blood = Near(hue, 25f, 28f) * colored, grass = Near(hue, 128f, 45f) * colored;

            float up = Mathf.Pow(light, Contrast), down = Mathf.Pow(1f - light, Contrast);
            float changed = Mathf.Pow(up / Mathf.Max(up + down, 1e-6f), 1f / Brightness);
            chroma *= changed / Mathf.Max(light, 1e-3f);     // like more or less light on the same surface
            light = changed;

            float saturation = Saturation;
            saturation = Mathf.Lerp(saturation, Red, blood);
            saturation = Mathf.Lerp(saturation, Fire, fire);
            chroma *= saturation * Mathf.Lerp(1f, Green, grass);
            hue = (hue + GreenTurn * grass) * Mathf.Deg2Rad;
            float tint = 4f * light * (1f - light) * (1f - 0.8f * Mathf.Max(fire, blood)) * (1f - Mathf.SmoothStep(0f, 1f, chroma / 0.2f));
            Vector2 color = new Vector2(Mathf.Cos(hue), Mathf.Sin(hue)) * chroma +
                Vector2.Lerp(Shadows, Highlights, Mathf.SmoothStep(0f, 1f, (light - 0.25f) * 2f)) * tint;

            // A color the screen cannot show loses saturation if it is too strong, and a little light if it is too bright.
            float keep = 1f;
            if (!Fits(light, color))
            {
                keep = 0f;
                for (float step = 0.5f; step > 0.001f; step *= 0.5f)
                    if (Fits(light, color * (keep + step))) keep += step;
            }
            Vector3 rgb = ToLinear(new Vector3(light, color.x * keep, color.y * keep));
            rgb /= Mathf.Max(1f, Mathf.Max(rgb.x, Mathf.Max(rgb.y, rgb.z)));
            return new Color(Mathf.LinearToGammaSpace(Mathf.Clamp01(rgb.x)), Mathf.LinearToGammaSpace(Mathf.Clamp01(rgb.y)), Mathf.LinearToGammaSpace(Mathf.Clamp01(rgb.z)), 1f);
        }

        private static float Near(float hue, float center, float width) =>
            Mathf.SmoothStep(1f, 0f, Mathf.Abs(Mathf.DeltaAngle(hue, center)) / width);

        private static bool Fits(float light, Vector2 color)
        {
            Vector3 c = ToLinear(new Vector3(light, color.x, color.y));
            return Mathf.Min(c.x, Mathf.Min(c.y, c.z)) >= -1e-4f;
        }

        // Oklab by Björn Ottosson, public domain
        private static Vector3 ToOklab(Vector3 c)
        {
            float l = Root(0.4122214708f * c.x + 0.5363325363f * c.y + 0.0514459929f * c.z);
            float m = Root(0.2119034982f * c.x + 0.6806995451f * c.y + 0.1073969566f * c.z);
            float s = Root(0.0883024619f * c.x + 0.2817188376f * c.y + 0.6299787005f * c.z);
            return new Vector3(
                0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
        }

        private static Vector3 ToLinear(Vector3 lab)
        {
            float l = lab.x + 0.3963377774f * lab.y + 0.2158037573f * lab.z;
            float m = lab.x - 0.1055613458f * lab.y - 0.0638541728f * lab.z;
            float s = lab.x - 0.0894841775f * lab.y - 1.2914855480f * lab.z;
            l *= l * l;
            m *= m * m;
            s *= s * s;
            return new Vector3(
                4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s,
                -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s,
                -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s);
        }

        private static float Root(float x) => Mathf.Pow(Mathf.Max(0f, x), 1f / 3f);
    }
}

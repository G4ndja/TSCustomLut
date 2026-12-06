using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace TSCustomLut
{
    /// <summary>
    /// Runs before TSDynamicWeather-Effects (-1000) and TaleSpire's AtmosphereApplier (0)
    /// so RenderSettings are cleanly restored prior to weather/atmosphere updates every frame.
    /// </summary>
    [DefaultExecutionOrder(-2000)]
    internal sealed class AmbientRestoreHook : MonoBehaviour
    {
        private Action _onBeforeFrame;

        public void Init(Action onBeforeFrame) => _onBeforeFrame = onBeforeFrame;

        private void Update() => _onBeforeFrame?.Invoke();
    }

    /// <summary>
    /// Zero-GPU-cost neutralizer for TaleSpire's cyan/blue-swamp shadow cast from RenderSettings
    /// (ambientSkyColor / Trilight equator & ground, deferred fogColor, and indoor reflectionIntensity).
    /// Designed for maximum compatibility with AtmosphereApplier, TSDynamicWeather-Effects, and other mods:
    /// - Only neutralizes cool cyan/blue-green excess (warm sunsets, golden dawns, and red atmospheres stay untouched).
    /// - Composes on top of AtmosphereApplier (0) and WeatherPlugin (-1000) in LateUpdate (+500).
    /// - Restores exact pre-mod values at Update (-2000), on Hold: Before, Effect: OFF, board exit, or Dispose(),
    ///   and never overwrites values subsequently changed by third-party mods.
    /// </summary>
    internal sealed class AmbientNeutralizer
    {
        private const float ColorTolerance = 0.001f;
        private const float FloatTolerance = 0.001f;

        private bool _modifiedSky;
        private bool _modifiedEquator;
        private bool _modifiedGround;
        private bool _modifiedFog;
        private bool _modifiedRefl;

        private Color _origSky, _appliedSky;
        private Color _origEquator, _appliedEquator;
        private Color _origGround, _appliedGround;
        private Color _origFog, _appliedFog;
        private float _origRefl, _appliedRefl;

        public void Apply(bool active, float ambientStrength, float indoorFactor)
        {
            float strength = Mathf.Clamp01(ambientStrength);
            if (!active || strength <= 0.001f)
            {
                Restore();
                return;
            }

            // Ensure any stale state from a skipped restore is cleared before sampling current frame values
            Restore();

            float indoor = Mathf.Clamp01(indoorFactor);
            // Slightly stronger ambient neutralization indoors where sky light should not leak in
            float skyStrength = Mathf.Clamp01(strength * (0.85f + 0.15f * indoor));

            AmbientMode mode = RenderSettings.ambientMode;
            if (mode == AmbientMode.Flat || mode == AmbientMode.Trilight)
            {
                Color curSky = RenderSettings.ambientSkyColor;
                Color nextSky = NeutralizeCoolColor(curSky, skyStrength);
                if (!NearColor(curSky, nextSky))
                {
                    _origSky = curSky;
                    RenderSettings.ambientSkyColor = nextSky;
                    _appliedSky = RenderSettings.ambientSkyColor;
                    _modifiedSky = true;
                }

                if (mode == AmbientMode.Trilight)
                {
                    Color curEq = RenderSettings.ambientEquatorColor;
                    Color nextEq = NeutralizeCoolColor(curEq, skyStrength);
                    if (!NearColor(curEq, nextEq))
                    {
                        _origEquator = curEq;
                        RenderSettings.ambientEquatorColor = nextEq;
                        _appliedEquator = RenderSettings.ambientEquatorColor;
                        _modifiedEquator = true;
                    }

                    Color curGnd = RenderSettings.ambientGroundColor;
                    Color nextGnd = NeutralizeCoolColor(curGnd, skyStrength);
                    if (!NearColor(curGnd, nextGnd))
                    {
                        _origGround = curGnd;
                        RenderSettings.ambientGroundColor = nextGnd;
                        _appliedGround = RenderSettings.ambientGroundColor;
                        _modifiedGround = true;
                    }
                }
            }

            // Gently neutralize cool cyan fog haze that lifts distant dark shadows into blue
            if (RenderSettings.fog)
            {
                Color curFog = RenderSettings.fogColor;
                Color nextFog = NeutralizeCoolColor(curFog, strength * 0.45f);
                if (!NearColor(curFog, nextFog))
                {
                    _origFog = curFog;
                    RenderSettings.fogColor = nextFog;
                    _appliedFog = RenderSettings.fogColor;
                    _modifiedFog = true;
                }
            }

            // Attenuate sky-cubemap deferred reflections indoors so dark bricks/floors don't glow cyan
            if (indoor > 0.02f)
            {
                float curRefl = RenderSettings.reflectionIntensity;
                float nextRefl = curRefl * (1f - 0.55f * indoor * strength);
                if (Mathf.Abs(curRefl - nextRefl) > FloatTolerance)
                {
                    _origRefl = curRefl;
                    RenderSettings.reflectionIntensity = nextRefl;
                    _appliedRefl = RenderSettings.reflectionIntensity;
                    _modifiedRefl = true;
                }
            }
        }

        public void Restore()
        {
            if (_modifiedSky)
            {
                if (NearColor(RenderSettings.ambientSkyColor, _appliedSky))
                    RenderSettings.ambientSkyColor = _origSky;
                _modifiedSky = false;
            }
            if (_modifiedEquator)
            {
                if (NearColor(RenderSettings.ambientEquatorColor, _appliedEquator))
                    RenderSettings.ambientEquatorColor = _origEquator;
                _modifiedEquator = false;
            }
            if (_modifiedGround)
            {
                if (NearColor(RenderSettings.ambientGroundColor, _appliedGround))
                    RenderSettings.ambientGroundColor = _origGround;
                _modifiedGround = false;
            }
            if (_modifiedFog)
            {
                if (NearColor(RenderSettings.fogColor, _appliedFog))
                    RenderSettings.fogColor = _origFog;
                _modifiedFog = false;
            }
            if (_modifiedRefl)
            {
                if (Mathf.Abs(RenderSettings.reflectionIntensity - _appliedRefl) <= FloatTolerance)
                    RenderSettings.reflectionIntensity = _origRefl;
                _modifiedRefl = false;
            }
        }

        /// <summary>
        /// Removes excess cool cyan/blue shadow chromaticity while preserving physical linear luminance
        /// and leaving warm/red/golden, pure green (foliage/moss), and already-neutral colors untouched.
        /// </summary>
        private static Color NeutralizeCoolColor(Color c, float amount)
        {
            if (amount <= 0.001f) return c;

            // Clamp negative channels from DayCycleData.LerpGradient (Color.LerpUnclamped)
            float r = Mathf.Max(0f, c.r);
            float g = Mathf.Max(0f, c.g);
            float b = Mathf.Max(0f, c.b);

            float maxCh = Mathf.Max(r, Mathf.Max(g, b));
            if (maxCh <= 0.001f) return c;

            // Gate by actual blue-over-red excess so pure green (B <= R) is never misclassified as cool cyan
            float blueExcess = Mathf.Max(0f, b - r);
            float coolExcess = Mathf.Min((g * 0.35f + b * 0.65f) - r, blueExcess * 1.25f);
            if (coolExcess <= 0f) return c;

            float coolRatio = coolExcess / Mathf.Max(maxCh, 0.05f);
            float coolMask = SmoothStep01(0.05f, 0.35f, coolRatio);
            float blend = Mathf.Clamp01(amount * coolMask);
            if (blend <= 0.001f) return c;

            // Lerp in linear space (preserves exact luminance with zero gamma-lerp sag) and encode with continuous IEC sRGB
            float lr = SrgbToLinear(r);
            float lg = SrgbToLinear(g);
            float lb = SrgbToLinear(b);
            float linLuma = Mathf.Max(0f, lr * 0.2126f + lg * 0.7152f + lb * 0.0722f);

            return new Color(
                LinearToSrgb(Mathf.Lerp(lr, linLuma, blend)),
                LinearToSrgb(Mathf.Lerp(lg, linLuma, blend)),
                LinearToSrgb(Mathf.Lerp(lb, linLuma, blend)),
                c.a);
        }

        private static float SrgbToLinear(float c)
        {
            if (c <= 0.04045f) return c / 12.92f;
            return Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        private static float LinearToSrgb(float v)
        {
            if (v <= 0f) return 0f;
            if (v <= 0.0031308f) return v * 12.92f;
            return 1.055f * Mathf.Pow(v, 1f / 2.4f) - 0.055f;
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static bool NearColor(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) <= ColorTolerance &&
                   Mathf.Abs(a.g - b.g) <= ColorTolerance &&
                   Mathf.Abs(a.b - b.b) <= ColorTolerance &&
                   Mathf.Abs(a.a - b.a) <= ColorTolerance;
        }
    }
}

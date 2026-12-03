using System;
using System.IO;
using System.Reflection;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;
using Object = UnityEngine.Object;

namespace TSCustomLut
{
    internal sealed class LutRenderer : IDisposable
    {
        private const string BundleResource = "TSCustomLut.Shader";
        private const string ShaderName = "Hidden/TSCustomLut/ColorGrading";
        private const CameraEvent HookEvent = CameraEvent.AfterImageEffects;

        private static readonly int IdTonemapper = Shader.PropertyToID("_Tonemapper");
        private static readonly int IdExposure = Shader.PropertyToID("_Exposure");
        private static readonly int IdTemperature = Shader.PropertyToID("_Temperature");
        private static readonly int IdTint = Shader.PropertyToID("_Tint");
        private static readonly int IdContrast = Shader.PropertyToID("_Contrast");
        private static readonly int IdSaturation = Shader.PropertyToID("_Saturation");
        private static readonly int IdGamma = Shader.PropertyToID("_Gamma");
        private static readonly int IdLutTex = Shader.PropertyToID("_LutTex");
        private static readonly int IdLutSize = Shader.PropertyToID("_LutSize");
        private static readonly int IdLutIntensity = Shader.PropertyToID("_LutIntensity");
        private static readonly int IdSplitPos = Shader.PropertyToID("_SplitPos");

        private static readonly int IdAutoExpEnabled = Shader.PropertyToID("_AutoExposureEnabled");
        private static readonly int IdAutoExpMinEv = Shader.PropertyToID("_AutoExposureMinEv");
        private static readonly int IdAutoExpMaxEv = Shader.PropertyToID("_AutoExposureMaxEv");
        private static readonly int IdLocalExpEnabled = Shader.PropertyToID("_LocalExposureEnabled");
        private static readonly int IdLocalShadowLift = Shader.PropertyToID("_LocalShadowLift");
        private static readonly int IdLocalHighlightCompress = Shader.PropertyToID("_LocalHighlightCompress");

        private static readonly int IdBlurDir = Shader.PropertyToID("_BlurDir");
        private static readonly int IdPrevAdaptedTex = Shader.PropertyToID("_PrevAdaptedTex");
        private static readonly int IdAdaptFactor = Shader.PropertyToID("_AdaptFactor");
        private static readonly int IdLocalLumaTex = Shader.PropertyToID("_LocalLumaTex");
        private static readonly int IdAdaptedLumaTex = Shader.PropertyToID("_AdaptedLumaTex");

        private static readonly int IdTempRT = Shader.PropertyToID("_TSCustomLutTempRT");
        private static readonly int IdLumaA = Shader.PropertyToID("_TSCustomLutLumaA");
        private static readonly int IdLumaB = Shader.PropertyToID("_TSCustomLutLumaB");

        private readonly ManualLogSource _log;
        private AssetBundle _bundle;
        private Material _material;
        private CommandBuffer _cmd;
        private Camera _attachedCamera;

        private RenderTexture _adaptedPrev;
        private RenderTexture _adaptedCur;
        private bool _adaptationSeeded;

        private GameObject _volumeGo;
        private PostProcessVolume _overrideVolume;
        private PostProcessProfile _overrideProfile;

        public bool IsShaderReady => _material != null;

        public LutRenderer(ManualLogSource log)
        {
            _log = log;
            LoadShader();
            CreateOverrideVolume();
        }

        private void LoadShader()
        {
            try
            {
                using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(BundleResource);
                if (stream == null)
                {
                    _log?.LogError($"Embedded shader bundle '{BundleResource}' not found.");
                    return;
                }

                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                _bundle = AssetBundle.LoadFromMemory(ms.ToArray());
                if (_bundle == null)
                {
                    _log?.LogError("Failed to load shader AssetBundle from memory.");
                    return;
                }

                var shader = _bundle.LoadAsset<Shader>("Assets/TSCustomLut.shader") ?? Shader.Find(ShaderName);
                if (shader == null || !shader.isSupported)
                {
                    _log?.LogError("TSCustomLut shader is null or not supported on this GPU.");
                    return;
                }

                _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };

                _adaptedPrev = new RenderTexture(1, 1, 0, RenderTextureFormat.RHalf)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                _adaptedPrev.Create();

                _adaptedCur = new RenderTexture(1, 1, 0, RenderTextureFormat.RHalf)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                _adaptedCur.Create();

                _cmd = new CommandBuffer { name = "TSCustomLut.ColorGrading" };
                _cmd.GetTemporaryRT(IdTempRT, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.DefaultHDR);
                _cmd.Blit(BuiltinRenderTextureType.CameraTarget, IdTempRT);

                // Downsampled blurred log-luminance for Local Exposure & Auto Exposure (128x72)
                _cmd.GetTemporaryRT(IdLumaA, 128, 72, 0, FilterMode.Bilinear, RenderTextureFormat.RHalf);
                _cmd.GetTemporaryRT(IdLumaB, 128, 72, 0, FilterMode.Bilinear, RenderTextureFormat.RHalf);

                // Pass 1: Log2 Luminance
                _cmd.Blit(IdTempRT, IdLumaA, _material, 1);

                // Pass 2: Two wide separable Gaussian blur passes for smooth local neighborhood
                _cmd.SetGlobalVector(IdBlurDir, new Vector4(1.5f, 0f, 0f, 0f));
                _cmd.Blit(IdLumaA, IdLumaB, _material, 2);
                _cmd.SetGlobalVector(IdBlurDir, new Vector4(0f, 1.5f, 0f, 0f));
                _cmd.Blit(IdLumaB, IdLumaA, _material, 2);
                _cmd.SetGlobalVector(IdBlurDir, new Vector4(3.0f, 0f, 0f, 0f));
                _cmd.Blit(IdLumaA, IdLumaB, _material, 2);
                _cmd.SetGlobalVector(IdBlurDir, new Vector4(0f, 3.0f, 0f, 0f));
                _cmd.Blit(IdLumaB, IdLumaA, _material, 2);

                // Pass 3: 1x1 temporal adaptation
                _cmd.SetGlobalTexture(IdPrevAdaptedTex, _adaptedPrev);
                _cmd.Blit(IdLumaA, _adaptedCur, _material, 3);
                _cmd.Blit(_adaptedCur, _adaptedPrev);

                // Pass 0: Main grading pass
                _cmd.SetGlobalTexture(IdLocalLumaTex, IdLumaA);
                _cmd.SetGlobalTexture(IdAdaptedLumaTex, _adaptedCur);
                _cmd.Blit(IdTempRT, BuiltinRenderTextureType.CameraTarget, _material, 0);

                _cmd.ReleaseTemporaryRT(IdLumaB);
                _cmd.ReleaseTemporaryRT(IdLumaA);
                _cmd.ReleaseTemporaryRT(IdTempRT);
            }
            catch (Exception ex)
            {
                _log?.LogError($"Failed to initialize TSCustomLut shader: {ex}");
            }
        }

        private void CreateOverrideVolume()
        {
            try
            {
                _volumeGo = new GameObject("TSCustomLut_OverrideVolume") { hideFlags = HideFlags.HideAndDontSave };
                Object.DontDestroyOnLoad(_volumeGo);

                _overrideProfile = ScriptableObject.CreateInstance<PostProcessProfile>();
                _overrideProfile.hideFlags = HideFlags.HideAndDontSave;

                var cg = _overrideProfile.AddSettings<ColorGrading>();
                cg.enabled.Override(true);
                cg.gradingMode.Override(GradingMode.HighDefinitionRange);
                cg.tonemapper.Override(Tonemapper.None);
                cg.postExposure.Override(0f);
                cg.temperature.Override(0f);
                cg.tint.Override(0f);
                cg.saturation.Override(0f);
                cg.contrast.Override(0f);

                _overrideVolume = _volumeGo.AddComponent<PostProcessVolume>();
                _overrideVolume.isGlobal = true;
                _overrideVolume.priority = 9999f;
                _overrideVolume.weight = 0f;
                _overrideVolume.sharedProfile = _overrideProfile;
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Could not create PPv2 override volume: {ex.Message}");
            }
        }

        public void Sync(Camera cam, LutState state, LutEntry activeLut)
        {
            bool active = IsShaderReady && cam != null && state.Enabled && !state.BeforeHold;

            if (_overrideVolume != null)
            {
                bool overrideVanilla = active && state.OverrideVanillaGrading && state.Tonemapper != TonemapperMode.Vanilla;
                if (cam != null && overrideVanilla)
                {
                    var ppLayer = cam.GetComponent<PostProcessLayer>();
                    if (ppLayer != null)
                    {
                        int mask = ppLayer.volumeLayer.value;
                        if (mask != 0)
                        {
                            int layer = FirstLayerInMask(mask);
                            if (_volumeGo.layer != layer) _volumeGo.layer = layer;
                        }
                    }
                }
                _overrideVolume.weight = overrideVanilla ? 1f : 0f;
            }

            if (!active)
            {
                Detach();
                return;
            }

            if (_attachedCamera != cam)
            {
                Detach();
                _attachedCamera = cam;
                _attachedCamera.AddCommandBuffer(HookEvent, _cmd);
                _adaptationSeeded = false;
            }

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.25f);
            float adaptFactor = _adaptationSeeded ? (1f - Mathf.Exp(-dt * state.AutoExposureSpeed)) : 1f;
            _adaptationSeeded = true;

            _material.SetInt(IdTonemapper, (int)state.Tonemapper);
            _material.SetFloat(IdExposure, state.Exposure);
            _material.SetFloat(IdTemperature, state.Temperature);
            _material.SetFloat(IdTint, state.Tint);
            _material.SetFloat(IdContrast, state.Contrast);
            _material.SetFloat(IdSaturation, state.Saturation);
            _material.SetFloat(IdGamma, state.Gamma);
            _material.SetFloat(IdSplitPos, state.SplitScreen ? state.SplitPosition : -1f);

            _material.SetFloat(IdAutoExpEnabled, state.AutoExposureEnabled ? 1f : 0f);
            _material.SetFloat(IdAutoExpMinEv, state.AutoExposureMinEv);
            _material.SetFloat(IdAutoExpMaxEv, state.AutoExposureMaxEv);
            _material.SetFloat(IdLocalExpEnabled, state.LocalExposureEnabled ? 1f : 0f);
            _material.SetFloat(IdLocalShadowLift, state.LocalShadowLift);
            _material.SetFloat(IdLocalHighlightCompress, state.LocalHighlightCompress);
            _material.SetFloat(IdAdaptFactor, adaptFactor);

            if (activeLut != null && activeLut.Texture != null && activeLut.Size > 1)
            {
                _material.SetTexture(IdLutTex, activeLut.Texture);
                _material.SetFloat(IdLutSize, activeLut.Size);
                _material.SetFloat(IdLutIntensity, state.LutIntensity);
            }
            else
            {
                _material.SetFloat(IdLutSize, 0f);
                _material.SetFloat(IdLutIntensity, 0f);
            }
        }

        private static int FirstLayerInMask(int mask)
        {
            for (int i = 0; i < 32; i++)
            {
                if ((mask & (1 << i)) != 0) return i;
            }
            return 0;
        }

        public void Detach()
        {
            if (_attachedCamera != null && _cmd != null)
            {
                try { _attachedCamera.RemoveCommandBuffer(HookEvent, _cmd); } catch { }
            }
            _attachedCamera = null;
        }

        public void Dispose()
        {
            Detach();
            if (_cmd != null) { _cmd.Dispose(); _cmd = null; }
            if (_adaptedPrev != null) { _adaptedPrev.Release(); Object.Destroy(_adaptedPrev); _adaptedPrev = null; }
            if (_adaptedCur != null) { _adaptedCur.Release(); Object.Destroy(_adaptedCur); _adaptedCur = null; }
            if (_material != null) { Object.Destroy(_material); _material = null; }
            if (_bundle != null) { _bundle.Unload(true); _bundle = null; }
            if (_overrideProfile != null) { Object.Destroy(_overrideProfile); _overrideProfile = null; }
            if (_volumeGo != null) { Object.Destroy(_volumeGo); _volumeGo = null; }
            _overrideVolume = null;
        }
    }
}

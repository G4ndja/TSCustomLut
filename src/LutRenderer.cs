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
        private static readonly int IdTempRT = Shader.PropertyToID("_TSCustomLutTempRT");

        private readonly ManualLogSource _log;
        private AssetBundle _bundle;
        private Material _material;
        private CommandBuffer _cmd;
        private Camera _attachedCamera;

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
                _cmd = new CommandBuffer { name = "TSCustomLut.ColorGrading" };
                _cmd.GetTemporaryRT(IdTempRT, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.DefaultHDR);
                _cmd.Blit(BuiltinRenderTextureType.CameraTarget, IdTempRT);
                _cmd.Blit(IdTempRT, BuiltinRenderTextureType.CameraTarget, _material, 0);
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

            // Keep override volume layer aligned with camera's PostProcessLayer mask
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
            }

            _material.SetInt(IdTonemapper, (int)state.Tonemapper);
            _material.SetFloat(IdExposure, state.Exposure);
            _material.SetFloat(IdTemperature, state.Temperature);
            _material.SetFloat(IdTint, state.Tint);
            _material.SetFloat(IdContrast, state.Contrast);
            _material.SetFloat(IdSaturation, state.Saturation);
            _material.SetFloat(IdGamma, state.Gamma);
            _material.SetFloat(IdSplitPos, state.SplitScreen ? state.SplitPosition : -1f);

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
            if (_material != null) { Object.Destroy(_material); _material = null; }
            if (_bundle != null) { _bundle.Unload(true); _bundle = null; }
            if (_overrideProfile != null) { Object.Destroy(_overrideProfile); _overrideProfile = null; }
            if (_volumeGo != null) { Object.Destroy(_volumeGo); _volumeGo = null; }
            _overrideVolume = null;
        }
    }
}

using System;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;
using Object = UnityEngine.Object;

namespace TSCustomLut
{
    /// <summary>
    /// Post-Processing Stack v2 AfterStack effect so TSCustomLut executes directly on
    /// TaleSpire's unclamped Linear HDR buffer (after Bloom/TAA/AO/DoF, before FinalPass).
    /// </summary>
    [Serializable]
    [PostProcess(typeof(TSCustomLutEffectRenderer), PostProcessEvent.AfterStack, "TSCustomLut/ColorGrading", false)]
    public sealed class TSCustomLutEffect : PostProcessEffectSettings
    {
        public override bool IsEnabledAndSupported(PostProcessRenderContext context)
        {
            var r = LutRenderer.ActiveInstance;
            return enabled.value && r != null && r.IsReadyForPPv2 && context.camera == r.TargetCamera;
        }
    }

    public sealed class TSCustomLutEffectRenderer : PostProcessEffectRenderer<TSCustomLutEffect>
    {
        public override void Render(PostProcessRenderContext context)
        {
            var renderer = LutRenderer.ActiveInstance;
            if (renderer == null || !renderer.IsReadyForPPv2 || context.camera != renderer.TargetCamera)
            {
                context.command.Blit(context.source, context.destination);
                return;
            }
            renderer.RenderIntoCommandBuffer(context.command, context.source, context.destination, context.width, context.height);
        }
    }

    internal sealed class LutRenderer : IDisposable
    {
        private const string BundleResource = "TSCustomLut.Shader";
        private const string ShaderName = "Hidden/TSCustomLut/ColorGrading";
        private const CameraEvent FallbackEvent = CameraEvent.AfterImageEffects;

        private static readonly int IdTonemapper = Shader.PropertyToID("_Tonemapper");
        private static readonly int IdExposure = Shader.PropertyToID("_Exposure");
        private static readonly int IdAtmosphereExposure = Shader.PropertyToID("_AtmosphereExposure");
        private static readonly int IdTemperature = Shader.PropertyToID("_Temperature");
        private static readonly int IdTint = Shader.PropertyToID("_Tint");
        private static readonly int IdContrast = Shader.PropertyToID("_Contrast");
        private static readonly int IdSaturation = Shader.PropertyToID("_Saturation");
        private static readonly int IdGamma = Shader.PropertyToID("_Gamma");
        private static readonly int IdLutTex = Shader.PropertyToID("_LutTex");
        private static readonly int IdLutSize = Shader.PropertyToID("_LutSize");
        private static readonly int IdLutIntensity = Shader.PropertyToID("_LutIntensity");
        private static readonly int IdLutDomainMin = Shader.PropertyToID("_LutDomainMin");
        private static readonly int IdLutDomainMax = Shader.PropertyToID("_LutDomainMax");
        private static readonly int IdSplitPos = Shader.PropertyToID("_SplitPos");

        private static readonly int IdAutoExpEnabled = Shader.PropertyToID("_AutoExposureEnabled");
        private static readonly int IdAutoExpMinEv = Shader.PropertyToID("_AutoExposureMinEv");
        private static readonly int IdAutoExpMaxEv = Shader.PropertyToID("_AutoExposureMaxEv");
        private static readonly int IdAutoExpBias = Shader.PropertyToID("_AutoExposureBias");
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

        private static readonly Vector4 BlurH1 = new Vector4(1.5f, 0f, 0f, 0f);
        private static readonly Vector4 BlurV1 = new Vector4(0f, 1.5f, 0f, 0f);
        private static readonly Vector4 BlurH2 = new Vector4(3.0f, 0f, 0f, 0f);
        private static readonly Vector4 BlurV2 = new Vector4(0f, 3.0f, 0f, 0f);

        private static readonly MethodInfo ReloadBaseTypesMethod =
            typeof(PostProcessManager).GetMethod("ReloadBaseTypes", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo HaveBundlesInitedField =
            typeof(PostProcessLayer).GetField("<haveBundlesBeenInited>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Func<AtmosphereManager, AtmosphereApplier> GetApplier = BuildFieldGetter<AtmosphereManager, AtmosphereApplier>("_applier");
        private static readonly Func<AtmosphereApplier, float> GetCurrentExposure = BuildFieldGetter<AtmosphereApplier, float>("_currentExposure");

        private static Func<TOwner, TField> BuildFieldGetter<TOwner, TField>(string fieldName)
        {
            var field = typeof(TOwner).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (field == null) return null;
            var param = Expression.Parameter(typeof(TOwner), "x");
            return Expression.Lambda<Func<TOwner, TField>>(Expression.Field(param, field), param).Compile();
        }

        internal static LutRenderer ActiveInstance { get; private set; }

        private readonly ManualLogSource _log;
        private AssetBundle _bundle;
        private Material _material;

        // Two zero-alloc fallback CommandBuffers (used only if a camera has no active PPv2 layer)
        private CommandBuffer _fallbackCmdSimple;
        private CommandBuffer _fallbackCmdExposure;
        private CommandBuffer _attachedFallbackCmd;
        private Camera _attachedFallbackCamera;

        // Cached camera -> PostProcessLayer lookup (zero per-frame GetComponent)
        private Camera _cachedCamera;
        private PostProcessLayer _cachedPpLayer;
        private bool _usingPPv2;

        private RenderTexture _adaptedPrev;
        private RenderTexture _adaptedCur;
        private bool _adaptationSeeded;
        private bool _needExposurePasses;

        private GameObject _volumeGo;
        private PostProcessVolume _lutVolume;
        private PostProcessProfile _lutProfile;
        private PostProcessVolume _vanillaKillVolume;
        private PostProcessProfile _vanillaKillProfile;

        public bool IsShaderReady => _material != null;
        internal bool IsReadyForPPv2 => _material != null && _usingPPv2;
        internal Camera TargetCamera => _cachedCamera;

        public LutRenderer(ManualLogSource log)
        {
            _log = log;
            ActiveInstance = this;
            RegisterWithPPv2Manager();
            LoadShader();
            CreateVolumes();
        }

        private void RegisterWithPPv2Manager()
        {
            try
            {
                ReloadBaseTypesMethod?.Invoke(PostProcessManager.instance, null);
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"PostProcessManager.ReloadBaseTypes failed (will fall back if needed): {ex.Message}");
            }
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
                _adaptedPrev = CreateClearedAdaptationRT();
                _adaptedCur = CreateClearedAdaptationRT();

                _fallbackCmdSimple = new CommandBuffer { name = "TSCustomLut.FallbackSimple" };
                _fallbackCmdSimple.GetTemporaryRT(IdTempRT, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.DefaultHDR);
                _fallbackCmdSimple.Blit(BuiltinRenderTextureType.CameraTarget, IdTempRT);
                _fallbackCmdSimple.Blit(IdTempRT, BuiltinRenderTextureType.CameraTarget, _material, 0);
                _fallbackCmdSimple.ReleaseTemporaryRT(IdTempRT);

                _fallbackCmdExposure = new CommandBuffer { name = "TSCustomLut.FallbackExposure" };
                _fallbackCmdExposure.GetTemporaryRT(IdTempRT, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.DefaultHDR);
                _fallbackCmdExposure.Blit(BuiltinRenderTextureType.CameraTarget, IdTempRT);
                AppendExposurePasses(_fallbackCmdExposure, IdTempRT, 128, 72);
                _fallbackCmdExposure.Blit(IdTempRT, BuiltinRenderTextureType.CameraTarget, _material, 0);
                _fallbackCmdExposure.ReleaseTemporaryRT(IdLumaB);
                _fallbackCmdExposure.ReleaseTemporaryRT(IdLumaA);
                _fallbackCmdExposure.ReleaseTemporaryRT(IdTempRT);
            }
            catch (Exception ex)
            {
                _log?.LogError($"Failed to initialize TSCustomLut shader: {ex}");
            }
        }

        private static RenderTexture CreateClearedAdaptationRT()
        {
            var rt = new RenderTexture(1, 1, 0, RenderTextureFormat.RHalf)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            rt.Create();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(false, true, new Color(-2.95f, -2.95f, -2.95f, 1f));
            RenderTexture.active = prev;
            return rt;
        }

        private void EnsureAdaptationRTs()
        {
            bool needsCreate = _adaptedPrev == null || !_adaptedPrev.IsCreated() ||
                               _adaptedCur == null || !_adaptedCur.IsCreated();
            if (!needsCreate) return;

            if (_adaptedPrev != null) { _adaptedPrev.Release(); Object.Destroy(_adaptedPrev); }
            if (_adaptedCur != null) { _adaptedCur.Release(); Object.Destroy(_adaptedCur); }
            _adaptedPrev = CreateClearedAdaptationRT();
            _adaptedCur = CreateClearedAdaptationRT();
            _adaptationSeeded = false;
        }

        private void AppendExposurePasses(CommandBuffer cmd, RenderTargetIdentifier source, int lumaW, int lumaH)
        {
            cmd.GetTemporaryRT(IdLumaA, lumaW, lumaH, 0, FilterMode.Bilinear, RenderTextureFormat.RHalf);
            cmd.GetTemporaryRT(IdLumaB, lumaW, lumaH, 0, FilterMode.Bilinear, RenderTextureFormat.RHalf);

            // Pass 1: Log2 Luminance directly from Linear HDR source
            cmd.Blit(source, IdLumaA, _material, 1);

            // Pass 2: Two wide separable Gaussian blur passes for smooth local neighborhood
            cmd.SetGlobalVector(IdBlurDir, BlurH1);
            cmd.Blit(IdLumaA, IdLumaB, _material, 2);
            cmd.SetGlobalVector(IdBlurDir, BlurV1);
            cmd.Blit(IdLumaB, IdLumaA, _material, 2);
            cmd.SetGlobalVector(IdBlurDir, BlurH2);
            cmd.Blit(IdLumaA, IdLumaB, _material, 2);
            cmd.SetGlobalVector(IdBlurDir, BlurV2);
            cmd.Blit(IdLumaB, IdLumaA, _material, 2);

            // Pass 3: 1x1 temporal adaptation (NaN/Inf guarded in shader)
            cmd.SetGlobalTexture(IdPrevAdaptedTex, _adaptedPrev);
            cmd.Blit(IdLumaA, _adaptedCur, _material, 3);
            cmd.Blit(_adaptedCur, _adaptedPrev);

            cmd.SetGlobalTexture(IdLocalLumaTex, IdLumaA);
            cmd.SetGlobalTexture(IdAdaptedLumaTex, _adaptedCur);
        }

        internal void RenderIntoCommandBuffer(CommandBuffer cmd, RenderTargetIdentifier source, RenderTargetIdentifier destination, int width, int height)
        {
            if (_needExposurePasses)
            {
                int lumaW = 128;
                int lumaH = width > 0 ? Mathf.Clamp(Mathf.RoundToInt(128f * height / width), 36, 128) : 72;
                AppendExposurePasses(cmd, source, lumaW, lumaH);
                cmd.Blit(source, destination, _material, 0);
                cmd.ReleaseTemporaryRT(IdLumaB);
                cmd.ReleaseTemporaryRT(IdLumaA);
            }
            else
            {
                cmd.Blit(source, destination, _material, 0);
            }
        }

        private void CreateVolumes()
        {
            try
            {
                _volumeGo = new GameObject("TSCustomLut_PostProcessVolumes") { hideFlags = HideFlags.HideAndDontSave };
                Object.DontDestroyOnLoad(_volumeGo);

                // Volume 1: Triggers TSCustomLutEffect in PPv2 AfterStack (true HDR)
                _lutProfile = ScriptableObject.CreateInstance<PostProcessProfile>();
                _lutProfile.hideFlags = HideFlags.HideAndDontSave;
                var lutFx = _lutProfile.AddSettings<TSCustomLutEffect>();
                lutFx.enabled.Override(true);

                _lutVolume = _volumeGo.AddComponent<PostProcessVolume>();
                _lutVolume.isGlobal = true;
                _lutVolume.priority = 9998f;
                _lutVolume.weight = 0f;
                _lutVolume.sharedProfile = _lutProfile;

                // Volume 2: Completely disables TaleSpire's vanilla ColorGrading (all 30 fields + BakeLut)
                _vanillaKillProfile = ScriptableObject.CreateInstance<PostProcessProfile>();
                _vanillaKillProfile.hideFlags = HideFlags.HideAndDontSave;
                var cg = _vanillaKillProfile.AddSettings<ColorGrading>();
                cg.enabled.Override(false);

                _vanillaKillVolume = _volumeGo.AddComponent<PostProcessVolume>();
                _vanillaKillVolume.isGlobal = true;
                _vanillaKillVolume.priority = 9999f;
                _vanillaKillVolume.weight = 0f;
                _vanillaKillVolume.sharedProfile = _vanillaKillProfile;
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Could not create PPv2 volumes: {ex.Message}");
            }
        }

        private bool EnsureCameraPPv2Ready(Camera cam)
        {
            if (cam != _cachedCamera)
            {
                _cachedCamera = cam;
                _cachedPpLayer = cam != null ? cam.GetComponent<PostProcessLayer>() : null;
                _adaptationSeeded = false;

                if (_cachedPpLayer != null)
                {
                    EnsureBundleRegistered(_cachedPpLayer);
                    SyncVolumeLayer(_cachedPpLayer);
                }
            }

            if (_cachedPpLayer == null || !_cachedPpLayer.isActiveAndEnabled)
                return false;

            return _cachedPpLayer.GetBundle<TSCustomLutEffect>() != null;
        }

        private void EnsureBundleRegistered(PostProcessLayer layer)
        {
            try
            {
                if (layer.GetBundle<TSCustomLutEffect>() != null) return;
                ReloadBaseTypesMethod?.Invoke(PostProcessManager.instance, null);
                HaveBundlesInitedField?.SetValue(layer, false);
                layer.InitBundles();
                if (layer.GetBundle<TSCustomLutEffect>() != null)
                    _log?.LogInfo("Registered TSCustomLut HDR AfterStack effect on PostProcessLayer.");
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Could not register AfterStack bundle on PostProcessLayer: {ex.Message}");
            }
        }

        private void SyncVolumeLayer(PostProcessLayer layer)
        {
            if (_volumeGo == null) return;
            int mask = layer.volumeLayer.value;
            if (mask == 0) return;
            for (int i = 0; i < 32; i++)
            {
                if ((mask & (1 << i)) != 0)
                {
                    if (_volumeGo.layer != i) _volumeGo.layer = i;
                    return;
                }
            }
        }

        public void Sync(Camera cam, LutState state, LutEntry activeLut)
        {
            bool active = IsShaderReady && cam != null && state.Enabled && !state.BeforeHold;
            bool ppv2Ready = active && EnsureCameraPPv2Ready(cam);
            _usingPPv2 = ppv2Ready;

            // Automatically disable TaleSpire's built-in ColorGrading whenever a custom HDR tonemapper is used
            bool killVanilla = active && state.Tonemapper != TonemapperMode.Vanilla;
            if (_vanillaKillVolume != null)
                _vanillaKillVolume.weight = killVanilla ? 1f : 0f;

            if (_lutVolume != null)
                _lutVolume.weight = ppv2Ready ? 1f : 0f;

            if (!active)
            {
                _adaptationSeeded = false;
                DetachFallback();
                return;
            }

            _needExposurePasses = state.AutoExposureEnabled || state.LocalExposureEnabled;
            if (_needExposurePasses)
                EnsureAdaptationRTs();

            if (ppv2Ready)
            {
                DetachFallback();
            }
            else
            {
                CommandBuffer desired = _needExposurePasses ? _fallbackCmdExposure : _fallbackCmdSimple;
                if (_attachedFallbackCamera != cam || _attachedFallbackCmd != desired)
                {
                    DetachFallback();
                    _attachedFallbackCamera = cam;
                    _attachedFallbackCmd = desired;
                    _attachedFallbackCamera.AddCommandBuffer(FallbackEvent, desired);
                    _adaptationSeeded = false;
                }
            }

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.25f);
            float adaptFactor = _adaptationSeeded ? (1f - Mathf.Exp(-dt * state.AutoExposureSpeed)) : 1f;
            if (_needExposurePasses)
                _adaptationSeeded = true;
            else
                _adaptationSeeded = false;

            // When vanilla ColorGrading is disabled, forward TaleSpire's Atmosphere Exposure slider into our shader
            // (shader subtracts TaleSpire's 1.0 default baseline so default = 0 EV, while < 1.0 darkens nights/dungeons).
            // When Vanilla tonemapper is selected, PPv2 already applies it, so pass 1.0 (0 EV delta).
            float atmoEv = killVanilla ? ReadAtmosphereExposure() : 1f;

            _material.SetInt(IdTonemapper, (int)state.Tonemapper);
            _material.SetFloat(IdExposure, state.Exposure);
            _material.SetFloat(IdAtmosphereExposure, atmoEv);
            _material.SetFloat(IdTemperature, state.Temperature);
            _material.SetFloat(IdTint, state.Tint);
            _material.SetFloat(IdContrast, state.Contrast);
            _material.SetFloat(IdSaturation, state.Saturation);
            _material.SetFloat(IdGamma, state.Gamma);
            _material.SetFloat(IdSplitPos, state.SplitScreen ? state.SplitPosition : -1f);

            _material.SetFloat(IdAutoExpEnabled, state.AutoExposureEnabled ? 1f : 0f);
            _material.SetFloat(IdAutoExpMinEv, state.AutoExposureMinEv);
            _material.SetFloat(IdAutoExpMaxEv, state.AutoExposureMaxEv);
            _material.SetFloat(IdAutoExpBias, state.AutoExposureBias);
            _material.SetFloat(IdLocalExpEnabled, state.LocalExposureEnabled ? 1f : 0f);
            _material.SetFloat(IdLocalShadowLift, state.LocalShadowLift);
            _material.SetFloat(IdLocalHighlightCompress, state.LocalHighlightCompress);
            _material.SetFloat(IdAdaptFactor, adaptFactor);

            if (activeLut != null && activeLut.Texture != null && activeLut.Size > 1)
            {
                _material.SetTexture(IdLutTex, activeLut.Texture);
                _material.SetFloat(IdLutSize, activeLut.Size);
                _material.SetFloat(IdLutIntensity, state.LutIntensity);
                _material.SetVector(IdLutDomainMin, new Vector4(activeLut.DomainMin.x, activeLut.DomainMin.y, activeLut.DomainMin.z, 0f));
                _material.SetVector(IdLutDomainMax, new Vector4(activeLut.DomainMax.x, activeLut.DomainMax.y, activeLut.DomainMax.z, 1f));
            }
            else
            {
                _material.SetFloat(IdLutSize, 0f);
                _material.SetFloat(IdLutIntensity, 0f);
            }
        }

        private static float ReadAtmosphereExposure()
        {
            if (!AtmosphereManager.HasInstance || GetApplier == null || GetCurrentExposure == null)
                return 1f;
            var applier = GetApplier(AtmosphereManager.Instance);
            return applier != null ? GetCurrentExposure(applier) : 1f;
        }

        private void DetachFallback()
        {
            if (_attachedFallbackCamera != null && _attachedFallbackCmd != null)
            {
                try { _attachedFallbackCamera.RemoveCommandBuffer(FallbackEvent, _attachedFallbackCmd); } catch { }
            }
            _attachedFallbackCamera = null;
            _attachedFallbackCmd = null;
        }

        public void Dispose()
        {
            if (ActiveInstance == this) ActiveInstance = null;
            _usingPPv2 = false;
            DetachFallback();
            if (_fallbackCmdSimple != null) { _fallbackCmdSimple.Dispose(); _fallbackCmdSimple = null; }
            if (_fallbackCmdExposure != null) { _fallbackCmdExposure.Dispose(); _fallbackCmdExposure = null; }
            if (_adaptedPrev != null) { _adaptedPrev.Release(); Object.Destroy(_adaptedPrev); _adaptedPrev = null; }
            if (_adaptedCur != null) { _adaptedCur.Release(); Object.Destroy(_adaptedCur); _adaptedCur = null; }
            if (_material != null) { Object.Destroy(_material); _material = null; }
            if (_bundle != null) { _bundle.Unload(true); _bundle = null; }
            if (_lutProfile != null) { Object.Destroy(_lutProfile); _lutProfile = null; }
            if (_vanillaKillProfile != null) { Object.Destroy(_vanillaKillProfile); _vanillaKillProfile = null; }
            if (_volumeGo != null) { Object.Destroy(_volumeGo); _volumeGo = null; }
            _lutVolume = null;
            _vanillaKillVolume = null;
        }
    }
}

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
    /// Runs on all active PPv2 cameras (including Photo Mode / cutscenes) so secondary cameras
    /// never receive raw untonemapped HDR while only TargetCamera updates temporal adaptation state.
    /// </summary>
    [Serializable]
    [PostProcess(typeof(TSCustomLutEffectRenderer), PostProcessEvent.AfterStack, "TSCustomLut/ColorGrading", false)]
    public sealed class TSCustomLutEffect : PostProcessEffectSettings
    {
        public override bool IsEnabledAndSupported(PostProcessRenderContext context)
        {
            var r = LutRenderer.ActiveInstance;
            return enabled.value && r != null && r.IsReadyForPPv2 && !context.isSceneView;
        }
    }

    public sealed class TSCustomLutEffectRenderer : PostProcessEffectRenderer<TSCustomLutEffect>
    {
        public override void Render(PostProcessRenderContext context)
        {
            var renderer = LutRenderer.ActiveInstance;
            if (renderer == null || !renderer.IsReadyForPPv2)
            {
                context.command.Blit(context.source, context.destination);
                return;
            }
            bool isPrimary = context.camera == renderer.TargetCamera;
            bool writeLumaAlpha = renderer.ShouldWriteFxaaLumaInAlpha(context);
            renderer.RenderIntoCommandBuffer(context.command, context.source, context.destination, context.width, context.height, isPrimary, writeLumaAlpha);
        }
    }

    internal sealed class LutRenderer : IDisposable
    {
        private const string BundleResource = "TSCustomLut.Shader";
        private const string ShaderName = "Hidden/TSCustomLut/ColorGrading";
        private const CameraEvent FallbackEvent = CameraEvent.AfterImageEffects;
        private const int HistogramBins = 64;
        private const int BilateralW = 32;
        private const int BilateralH = 18;
        private const int BilateralD = 16;
        private const int BilateralTotal = BilateralW * BilateralH * BilateralD;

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

        private static readonly int IdAutoExpEnabled = Shader.PropertyToID("_AutoExposureEnabled");
        private static readonly int IdAutoExpMinEv = Shader.PropertyToID("_AutoExposureMinEv");
        private static readonly int IdAutoExpMaxEv = Shader.PropertyToID("_AutoExposureMaxEv");
        private static readonly int IdAutoExpBias = Shader.PropertyToID("_AutoExposureBias");
        private static readonly int IdLocalExpEnabled = Shader.PropertyToID("_TSCustomLut_LocalExposureEnabled");
        private static readonly int IdUseBilateralGrid = Shader.PropertyToID("_UseBilateralGrid");
        private static readonly int IdLocalShadowLift = Shader.PropertyToID("_LocalShadowLift");
        private static readonly int IdLocalHighlightCompress = Shader.PropertyToID("_LocalHighlightCompress");
        private static readonly int IdLocalDetail = Shader.PropertyToID("_LocalDetail");
        private static readonly int IdIndoorDarken = Shader.PropertyToID("_IndoorDarken");
        private static readonly int IdIndoorTorchPreserve = Shader.PropertyToID("_IndoorTorchPreserve");
        private static readonly int IdShadowTintNeutralize = Shader.PropertyToID("_ShadowTintNeutralize");
        private static readonly int IdWriteLumaInAlpha = Shader.PropertyToID("_TSCustomLut_WriteLumaInAlpha");

        // Namespaced global shader IDs to avoid any collision with sibling graphics mods
        private static readonly int IdBilateralGridTex = Shader.PropertyToID("_TSCustomLut_BilateralGridTex");
        private static readonly int IdBlurDir = Shader.PropertyToID("_TSCustomLut_BlurDir");
        private static readonly int IdLumaStep = Shader.PropertyToID("_TSCustomLut_LumaStep");
        private static readonly int IdPrevAdaptedTex = Shader.PropertyToID("_TSCustomLut_PrevAdaptedTex");
        private static readonly int IdLocalLumaTex = Shader.PropertyToID("_TSCustomLut_LocalLumaTex");
        private static readonly int IdAdaptedLumaTex = Shader.PropertyToID("_TSCustomLut_AdaptedLumaTex");

        // Compute Histogram & Bilateral Grid property IDs
        private static readonly int IdLogLumaTex = Shader.PropertyToID("_LogLumaTex");
        private static readonly int IdHistogramBuffer = Shader.PropertyToID("_HistogramBuffer");
        private static readonly int IdAdaptedStateBuffer = Shader.PropertyToID("_AdaptedStateBuffer");
        private static readonly int IdAdaptedLumaUAV = Shader.PropertyToID("_AdaptedLumaUAV");
        private static readonly int IdLogLumaSize = Shader.PropertyToID("_LogLumaSize");
        private static readonly int IdLowPercentile = Shader.PropertyToID("_LowPercentile");
        private static readonly int IdHighPercentile = Shader.PropertyToID("_HighPercentile");
        private static readonly int IdAdaptFactorBright = Shader.PropertyToID("_AdaptFactorBright");
        private static readonly int IdAdaptFactorDark = Shader.PropertyToID("_AdaptFactorDark");
        private static readonly int IdForceSnap = Shader.PropertyToID("_ForceSnap");
        private static readonly int IdGridRawBuffer = Shader.PropertyToID("_GridRawBuffer");
        private static readonly int IdGridPingBuffer = Shader.PropertyToID("_GridPingBuffer");
        private static readonly int IdGridPongBuffer = Shader.PropertyToID("_GridPongBuffer");
        private static readonly int IdBilateralGridUAV = Shader.PropertyToID("_BilateralGridUAV");

        private static readonly int IdTempRT = Shader.PropertyToID("_TSCustomLutTempRT");
        private static readonly int IdLumaA = Shader.PropertyToID("_TSCustomLutLumaA");
        private static readonly int IdLumaB = Shader.PropertyToID("_TSCustomLutLumaB");

        private static readonly Vector4 BlurH1 = new Vector4(1.5f, 0f, 0f, 0f);
        private static readonly Vector4 BlurV1 = new Vector4(0f, 1.5f, 0f, 0f);
        private static readonly Vector4 BlurH2 = new Vector4(3.0f, 0f, 0f, 0f);
        private static readonly Vector4 BlurV2 = new Vector4(0f, 3.0f, 0f, 0f);
        private static readonly float[] InitialAdaptedState = { -2.35f };

        private static readonly MethodInfo ReloadBaseTypesMethod =
            typeof(PostProcessManager).GetMethod("ReloadBaseTypes", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo HaveBundlesInitedField =
            typeof(PostProcessLayer).GetField("<haveBundlesBeenInited>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo LayerBundlesField =
            typeof(PostProcessLayer).GetField("m_Bundles", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo BundleReleaseMethod =
            typeof(PostProcessBundle).GetMethod("Release", BindingFlags.Instance | BindingFlags.NonPublic);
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
        private readonly int[] _lumaSizeParam = new int[2];
        private readonly IndoorDetector _indoorDetector = new IndoorDetector();
        private readonly AmbientNeutralizer _ambientNeutralizer = new AmbientNeutralizer();
        private AssetBundle _bundle;
        private Material _material;

        // 64-bin Log-Luminance Compute Histogram resources
        private ComputeShader _histogramCs;
        private int _kernelClear = -1;
        private int _kernelBuild = -1;
        private int _kernelAdapt = -1;
        private bool _useComputeHistogram;
        private ComputeBuffer _histogramBuffer;
        private ComputeBuffer _adaptedStateBuffer;
        private RenderTexture _adaptedUavRT;

        // 3D Bilateral Grid Compute resources (32 x 18 x 16 RGFloat)
        private ComputeShader _bilateralCs;
        private int _kernelGridClear = -1;
        private int _kernelGridSplat = -1;
        private int _kernelGridBlurX = -1;
        private int _kernelGridBlurY = -1;
        private int _kernelGridBlurZ = -1;
        private bool _useBilateralGrid;
        private bool _bilateralPopulated;
        private ComputeBuffer _gridRawBuffer;
        private ComputeBuffer _gridPingBuffer;
        private ComputeBuffer _gridPongBuffer;
        private RenderTexture _bilateralGridRT;

        // Fragment fallback resources (only used if compute shaders are unsupported or camera has no PPv2)
        private CommandBuffer _fallbackCmdSimple;
        private CommandBuffer _fallbackCmdExposure;
        private CommandBuffer _attachedFallbackCmd;
        private Camera _attachedFallbackCamera;
        private RenderTexture _adaptedPrev;
        private RenderTexture _adaptedCur;

        // Cached camera & board state (zero per-frame GetComponent / reflection)
        private Camera _cachedCamera;
        private PostProcessLayer _cachedPpLayer;
        private bool _cachedLayerHasBundle;
        private bool _cachedLayerWasEnabled;
        private int _lastVolumeMask;
        private int _lastAllCamerasCount;
        private Camera[] _allCamerasBuf = new Camera[16];
        private Guid _lastBoardId;
        private bool _usingPPv2;

        // Per-frame cached exposure parameters (zero allocations in Render)
        private bool _needsInitialSnap = true;
        private bool _lastWasVanilla;
        private bool _hasTonemapHistory;
        private bool _needHistogram;
        private bool _needLocalBlur;
        private float _lowPct;
        private float _highPct;
        private float _adaptFactorBright;
        private float _adaptFactorDark;

        private GameObject _volumeGo;
        private PostProcessVolume _lutVolume;
        private PostProcessProfile _lutProfile;
        private PostProcessVolume _vanillaKillVolume;
        private PostProcessProfile _vanillaKillProfile;

        public bool IsShaderReady => _material != null;
        internal bool IsReadyForPPv2 => _material != null && _usingPPv2;
        internal Camera TargetCamera => _cachedCamera;

        public void RestoreEnvironmentBeforeUpdate() => _ambientNeutralizer.Restore();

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

                byte[] bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int n = stream.Read(bytes, read, bytes.Length - read);
                    if (n <= 0) break;
                    read += n;
                }

                _bundle = AssetBundle.LoadFromMemory(bytes);
                if (_bundle == null)
                {
                    _log?.LogError("Failed to load shader AssetBundle from memory.");
                    return;
                }

                var shader = _bundle.LoadAsset<Shader>("Assets/TSCustomLut.shader") ?? Shader.Find(ShaderName);
                if (shader == null || !shader.isSupported)
                {
                    _log?.LogError("TSCustomLut shader is null or not supported on this GPU.");
                    _bundle.Unload(true);
                    _bundle = null;
                    return;
                }

                _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                TryInitComputeHistogram();
                TryInitBilateralGrid();
                InitFallbackBuffers();
            }
            catch (Exception ex)
            {
                _log?.LogError($"Failed to initialize TSCustomLut shader: {ex}");
            }
        }

        private void TryInitComputeHistogram()
        {
            if (!SystemInfo.supportsComputeShaders)
            {
                _log?.LogInfo("Compute shaders unsupported; using fragment fallback for Auto Exposure.");
                return;
            }

            try
            {
                _histogramCs = _bundle.LoadAsset<ComputeShader>("Assets/TSCustomLutHistogram.compute");
                if (_histogramCs == null) return;

                if (!_histogramCs.HasKernel("CSClearHistogram") ||
                    !_histogramCs.HasKernel("CSBuildHistogram") ||
                    !_histogramCs.HasKernel("CSAdaptHistogram"))
                    return;

                _kernelClear = _histogramCs.FindKernel("CSClearHistogram");
                _kernelBuild = _histogramCs.FindKernel("CSBuildHistogram");
                _kernelAdapt = _histogramCs.FindKernel("CSAdaptHistogram");

                _histogramBuffer = new ComputeBuffer(HistogramBins, sizeof(uint));
                _adaptedStateBuffer = new ComputeBuffer(1, sizeof(float));
                _adaptedStateBuffer.SetData(InitialAdaptedState);
                _adaptedUavRT = CreateClearedAdaptationRT(RenderTextureFormat.RFloat, true);
                _useComputeHistogram = true;
                _log?.LogInfo("Initialized 64-bin GPU Log-Luminance Histogram Compute Shader.");
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Compute histogram init failed, falling back to fragment adaptation: {ex.Message}");
                ReleaseComputeResources();
            }
        }

        private void TryInitBilateralGrid()
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supports3DTextures)
                return;

            try
            {
                _bilateralCs = _bundle.LoadAsset<ComputeShader>("Assets/TSCustomLutBilateral.compute");
                if (_bilateralCs == null) return;

                if (!_bilateralCs.HasKernel("CSClearGrid") ||
                    !_bilateralCs.HasKernel("CSSplatGrid") ||
                    !_bilateralCs.HasKernel("CSBlurX") ||
                    !_bilateralCs.HasKernel("CSBlurY") ||
                    !_bilateralCs.HasKernel("CSBlurZAndWrite"))
                    return;

                _kernelGridClear = _bilateralCs.FindKernel("CSClearGrid");
                _kernelGridSplat = _bilateralCs.FindKernel("CSSplatGrid");
                _kernelGridBlurX = _bilateralCs.FindKernel("CSBlurX");
                _kernelGridBlurY = _bilateralCs.FindKernel("CSBlurY");
                _kernelGridBlurZ = _bilateralCs.FindKernel("CSBlurZAndWrite");

                _gridRawBuffer = new ComputeBuffer(BilateralTotal * 2, sizeof(uint));
                _gridPingBuffer = new ComputeBuffer(BilateralTotal, sizeof(float) * 2);
                _gridPongBuffer = new ComputeBuffer(BilateralTotal, sizeof(float) * 2);
                _bilateralGridRT = CreateBilateralGridRT();
                _useBilateralGrid = true;
                _log?.LogInfo($"Initialized 3D Bilateral Grid Local Exposure ({BilateralW}x{BilateralH}x{BilateralD}).");
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Bilateral Grid init failed, falling back to 2D blur Local Exposure: {ex.Message}");
                ReleaseBilateralResources();
            }
        }

        private static RenderTexture CreateBilateralGridRT()
        {
            var rt = new RenderTexture(BilateralW, BilateralH, 0, RenderTextureFormat.RGFloat)
            {
                dimension = TextureDimension.Tex3D,
                volumeDepth = BilateralD,
                enableRandomWrite = true,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            rt.Create();
            return rt;
        }

        private void InitFallbackBuffers()
        {
            _adaptedPrev = CreateClearedAdaptationRT(RenderTextureFormat.RHalf, false);
            _adaptedCur = CreateClearedAdaptationRT(RenderTextureFormat.RHalf, false);

            _fallbackCmdSimple = new CommandBuffer { name = "TSCustomLut.FallbackSimple" };
            _fallbackCmdSimple.SetGlobalFloat(IdWriteLumaInAlpha, 0f);
            _fallbackCmdSimple.SetGlobalFloat(IdLocalExpEnabled, 0f);
            _fallbackCmdSimple.GetTemporaryRT(IdTempRT, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.DefaultHDR);
            _fallbackCmdSimple.Blit(BuiltinRenderTextureType.CameraTarget, IdTempRT);
            _fallbackCmdSimple.Blit(IdTempRT, BuiltinRenderTextureType.CameraTarget, _material, 0);
            _fallbackCmdSimple.ReleaseTemporaryRT(IdTempRT);

            RebuildFallbackExposureCmd();
        }

        private void RebuildFallbackExposureCmd()
        {
            bool wasAttached = _attachedFallbackCamera != null && _attachedFallbackCmd == _fallbackCmdExposure;
            Camera prevCam = _attachedFallbackCamera;
            if (wasAttached) DetachFallback();

            _fallbackCmdExposure?.Dispose();
            _fallbackCmdExposure = new CommandBuffer { name = "TSCustomLut.FallbackExposure" };
            _fallbackCmdExposure.SetGlobalFloat(IdWriteLumaInAlpha, 0f);
            _fallbackCmdExposure.GetTemporaryRT(IdTempRT, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.DefaultHDR);
            _fallbackCmdExposure.Blit(BuiltinRenderTextureType.CameraTarget, IdTempRT);
            AppendFragmentExposurePasses(_fallbackCmdExposure, IdTempRT, 128, 72);
            _fallbackCmdExposure.Blit(IdTempRT, BuiltinRenderTextureType.CameraTarget, _material, 0);
            _fallbackCmdExposure.ReleaseTemporaryRT(IdLumaB);
            _fallbackCmdExposure.ReleaseTemporaryRT(IdLumaA);
            _fallbackCmdExposure.ReleaseTemporaryRT(IdTempRT);

            if (wasAttached && prevCam != null)
            {
                _attachedFallbackCamera = prevCam;
                _attachedFallbackCmd = _fallbackCmdExposure;
                _attachedFallbackCamera.AddCommandBuffer(FallbackEvent, _fallbackCmdExposure);
            }
        }

        private static RenderTexture CreateClearedAdaptationRT(RenderTextureFormat format, bool randomWrite)
        {
            var rt = new RenderTexture(1, 1, 0, format)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                enableRandomWrite = randomWrite,
                hideFlags = HideFlags.HideAndDontSave
            };
            rt.Create();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(false, true, new Color(-2.35f, -2.35f, -2.35f, 1f));
            RenderTexture.active = prev;
            return rt;
        }

        private void EnsureAdaptationResources(bool ppv2Ready)
        {
            if (_useComputeHistogram && ppv2Ready)
            {
                if (_adaptedUavRT == null || !_adaptedUavRT.IsCreated())
                {
                    if (_adaptedUavRT != null) { _adaptedUavRT.Release(); Object.Destroy(_adaptedUavRT); }
                    _adaptedUavRT = CreateClearedAdaptationRT(RenderTextureFormat.RFloat, true);
                    _adaptedStateBuffer?.SetData(InitialAdaptedState);
                    _needsInitialSnap = true;
                }
            }
            else
            {
                if (_adaptedPrev == null || !_adaptedPrev.IsCreated() ||
                    _adaptedCur == null || !_adaptedCur.IsCreated())
                {
                    if (_adaptedPrev != null) { _adaptedPrev.Release(); Object.Destroy(_adaptedPrev); }
                    if (_adaptedCur != null) { _adaptedCur.Release(); Object.Destroy(_adaptedCur); }
                    _adaptedPrev = CreateClearedAdaptationRT(RenderTextureFormat.RHalf, false);
                    _adaptedCur = CreateClearedAdaptationRT(RenderTextureFormat.RHalf, false);
                    RebuildFallbackExposureCmd();
                    _needsInitialSnap = true;
                }
            }

            if (_needLocalBlur && _useBilateralGrid && ppv2Ready)
            {
                if (_bilateralGridRT == null || !_bilateralGridRT.IsCreated())
                {
                    if (_bilateralGridRT != null) { _bilateralGridRT.Release(); Object.Destroy(_bilateralGridRT); }
                    _bilateralGridRT = CreateBilateralGridRT();
                    _bilateralPopulated = false;
                }
            }
        }

        private void DispatchBilateralGrid(CommandBuffer cmd, int lumaW, int lumaH)
        {
            cmd.SetComputeBufferParam(_bilateralCs, _kernelGridClear, IdGridRawBuffer, _gridRawBuffer);
            cmd.DispatchCompute(_bilateralCs, _kernelGridClear, (BilateralTotal + 63) / 64, 1, 1);

            _lumaSizeParam[0] = lumaW;
            _lumaSizeParam[1] = lumaH;
            cmd.SetComputeTextureParam(_bilateralCs, _kernelGridSplat, IdLogLumaTex, IdLumaA);
            cmd.SetComputeBufferParam(_bilateralCs, _kernelGridSplat, IdGridRawBuffer, _gridRawBuffer);
            cmd.SetComputeIntParams(_bilateralCs, IdLogLumaSize, _lumaSizeParam);
            cmd.DispatchCompute(_bilateralCs, _kernelGridSplat, (lumaW + 7) / 8, (lumaH + 7) / 8, 1);

            int gx = (BilateralW + 7) / 8;
            int gy = (BilateralH + 3) / 4;
            int gz = (BilateralD + 1) / 2;

            cmd.SetComputeBufferParam(_bilateralCs, _kernelGridBlurX, IdGridRawBuffer, _gridRawBuffer);
            cmd.SetComputeBufferParam(_bilateralCs, _kernelGridBlurX, IdGridPingBuffer, _gridPingBuffer);
            cmd.DispatchCompute(_bilateralCs, _kernelGridBlurX, gx, gy, gz);

            cmd.SetComputeBufferParam(_bilateralCs, _kernelGridBlurY, IdGridPingBuffer, _gridPingBuffer);
            cmd.SetComputeBufferParam(_bilateralCs, _kernelGridBlurY, IdGridPongBuffer, _gridPongBuffer);
            cmd.DispatchCompute(_bilateralCs, _kernelGridBlurY, gx, gy, gz);

            cmd.SetComputeBufferParam(_bilateralCs, _kernelGridBlurZ, IdGridPongBuffer, _gridPongBuffer);
            cmd.SetComputeTextureParam(_bilateralCs, _kernelGridBlurZ, IdBilateralGridUAV, _bilateralGridRT);
            cmd.DispatchCompute(_bilateralCs, _kernelGridBlurZ, gx, gy, 1);

            _bilateralPopulated = true;
            cmd.SetGlobalTexture(IdBilateralGridTex, _bilateralGridRT);
        }

        private void AppendBlurPasses(CommandBuffer cmd, int lumaW, int lumaH)
        {
            cmd.GetTemporaryRT(IdLumaB, lumaW, lumaH, 0, FilterMode.Bilinear, RenderTextureFormat.RHalf);
            cmd.SetGlobalVector(IdBlurDir, BlurH1);
            cmd.Blit(IdLumaA, IdLumaB, _material, 2);
            cmd.SetGlobalVector(IdBlurDir, BlurV1);
            cmd.Blit(IdLumaB, IdLumaA, _material, 2);
            cmd.SetGlobalVector(IdBlurDir, BlurH2);
            cmd.Blit(IdLumaA, IdLumaB, _material, 2);
            cmd.SetGlobalVector(IdBlurDir, BlurV2);
            cmd.Blit(IdLumaB, IdLumaA, _material, 2);
        }

        private void AppendFragmentExposurePasses(CommandBuffer cmd, RenderTargetIdentifier source, int lumaW, int lumaH)
        {
            cmd.GetTemporaryRT(IdLumaA, lumaW, lumaH, 0, FilterMode.Bilinear, RenderTextureFormat.RHalf);
            cmd.SetGlobalVector(IdLumaStep, new Vector4(0.33f / lumaW, 0.33f / lumaH, 0f, 0f));
            cmd.Blit(source, IdLumaA, _material, 1);
            AppendBlurPasses(cmd, lumaW, lumaH);

            cmd.SetGlobalTexture(IdPrevAdaptedTex, _adaptedPrev);
            cmd.Blit(IdLumaA, _adaptedCur, _material, 3);
            cmd.Blit(_adaptedCur, _adaptedPrev);

            cmd.SetGlobalTexture(IdLocalLumaTex, IdLumaA);
            cmd.SetGlobalTexture(IdAdaptedLumaTex, _adaptedCur);
        }

        internal bool ShouldWriteFxaaLumaInAlpha(PostProcessRenderContext context)
        {
            if (context.antialiasing != PostProcessLayer.Antialiasing.FastApproximateAntialiasing)
                return false;
            var layer = (context.camera == _cachedCamera) ? _cachedPpLayer : context.camera?.GetComponent<PostProcessLayer>();
            return layer == null || !layer.fastApproximateAntialiasing.keepAlpha;
        }

        internal void RenderIntoCommandBuffer(CommandBuffer cmd, RenderTargetIdentifier source, RenderTargetIdentifier destination, int width, int height, bool isPrimaryCamera, bool writeLumaInAlpha)
        {
            cmd.SetGlobalFloat(IdWriteLumaInAlpha, writeLumaInAlpha ? 1f : 0f);

            // Secondary PPv2 cameras (Photo Mode, cutscenes, previews): apply Pass 0 grading using current
            // adapted state without overwriting the main board camera's temporal adaptation buffers.
            if (!isPrimaryCamera || !_needHistogram)
            {
                if (_useComputeHistogram && _adaptedUavRT != null)
                    cmd.SetGlobalTexture(IdAdaptedLumaTex, _adaptedUavRT);
                else if (_adaptedCur != null)
                    cmd.SetGlobalTexture(IdAdaptedLumaTex, _adaptedCur);

                bool canUseGrid = _needLocalBlur && _useBilateralGrid && _bilateralPopulated && _bilateralGridRT != null;
                if (canUseGrid)
                    cmd.SetGlobalTexture(IdBilateralGridTex, _bilateralGridRT);

                // Strictly global uniform (never set on _material) so secondary cameras cleanly override it
                cmd.SetGlobalFloat(IdLocalExpEnabled, canUseGrid ? 1f : 0f);
                cmd.Blit(source, destination, _material, 0);
                return;
            }

            cmd.SetGlobalFloat(IdLocalExpEnabled, _needLocalBlur ? 1f : 0f);

            int lumaW = 128;
            int lumaH = width > 0 ? Mathf.Clamp(Mathf.RoundToInt(128f * height / width), 36, 128) : 72;
            int forceSnapInt = _needsInitialSnap ? 1 : 0;
            _needsInitialSnap = false;

            if (_useComputeHistogram)
            {
                // 1. Anti-aliased 9-tap log2 luminance (128 x lumaH)
                cmd.GetTemporaryRT(IdLumaA, lumaW, lumaH, 0, FilterMode.Bilinear, RenderTextureFormat.RHalf);
                cmd.SetGlobalVector(IdLumaStep, new Vector4(0.33f / lumaW, 0.33f / lumaH, 0f, 0f));
                cmd.Blit(source, IdLumaA, _material, 1);

                // 2. 64-bin Log-Luminance Histogram + Percentile Trimming + Asymmetric Adaptation
                cmd.SetComputeBufferParam(_histogramCs, _kernelClear, IdHistogramBuffer, _histogramBuffer);
                cmd.DispatchCompute(_histogramCs, _kernelClear, 1, 1, 1);

                _lumaSizeParam[0] = lumaW;
                _lumaSizeParam[1] = lumaH;
                cmd.SetComputeTextureParam(_histogramCs, _kernelBuild, IdLogLumaTex, IdLumaA);
                cmd.SetComputeBufferParam(_histogramCs, _kernelBuild, IdHistogramBuffer, _histogramBuffer);
                cmd.SetComputeIntParams(_histogramCs, IdLogLumaSize, _lumaSizeParam);
                cmd.DispatchCompute(_histogramCs, _kernelBuild, (lumaW + 7) / 8, (lumaH + 7) / 8, 1);

                cmd.SetComputeBufferParam(_histogramCs, _kernelAdapt, IdHistogramBuffer, _histogramBuffer);
                cmd.SetComputeBufferParam(_histogramCs, _kernelAdapt, IdAdaptedStateBuffer, _adaptedStateBuffer);
                cmd.SetComputeTextureParam(_histogramCs, _kernelAdapt, IdAdaptedLumaUAV, _adaptedUavRT);
                cmd.SetComputeFloatParam(_histogramCs, IdLowPercentile, _lowPct);
                cmd.SetComputeFloatParam(_histogramCs, IdHighPercentile, _highPct);
                cmd.SetComputeFloatParam(_histogramCs, IdAdaptFactorBright, _adaptFactorBright);
                cmd.SetComputeFloatParam(_histogramCs, IdAdaptFactorDark, _adaptFactorDark);
                cmd.SetComputeIntParam(_histogramCs, IdForceSnap, forceSnapInt);
                cmd.DispatchCompute(_histogramCs, _kernelAdapt, 1, 1, 1);

                // 3. Local Exposure: 3D Bilateral Grid (zero halos) or 2D Gaussian fallback
                bool used2DBlur = false;
                if (_needLocalBlur)
                {
                    if (_useBilateralGrid)
                    {
                        DispatchBilateralGrid(cmd, lumaW, lumaH);
                    }
                    else
                    {
                        AppendBlurPasses(cmd, lumaW, lumaH);
                        cmd.SetGlobalTexture(IdLocalLumaTex, IdLumaA);
                        used2DBlur = true;
                    }
                }

                // 4. Main HDR color grading pass
                cmd.SetGlobalTexture(IdAdaptedLumaTex, _adaptedUavRT);
                cmd.Blit(source, destination, _material, 0);

                if (used2DBlur)
                    cmd.ReleaseTemporaryRT(IdLumaB);
                cmd.ReleaseTemporaryRT(IdLumaA);
            }
            else
            {
                _material.SetInt(IdForceSnap, forceSnapInt);
                AppendFragmentExposurePasses(cmd, source, lumaW, lumaH);
                cmd.Blit(source, destination, _material, 0);
                cmd.ReleaseTemporaryRT(IdLumaB);
                cmd.ReleaseTemporaryRT(IdLumaA);
            }
        }

        private void CreateVolumes()
        {
            try
            {
                _volumeGo = new GameObject("TSCustomLut_PostProcessVolumes") { hideFlags = HideFlags.HideAndDontSave };
                Object.DontDestroyOnLoad(_volumeGo);

                _lutProfile = ScriptableObject.CreateInstance<PostProcessProfile>();
                _lutProfile.hideFlags = HideFlags.HideAndDontSave;
                var lutFx = _lutProfile.AddSettings<TSCustomLutEffect>();
                lutFx.enabled.Override(true);

                _lutVolume = _volumeGo.AddComponent<PostProcessVolume>();
                _lutVolume.isGlobal = true;
                _lutVolume.priority = 9998f;
                _lutVolume.weight = 0f;
                _lutVolume.sharedProfile = _lutProfile;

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
                _cachedLayerHasBundle = false;
                _cachedLayerWasEnabled = false;
                _lastVolumeMask = 0;
                _lastAllCamerasCount = -1;
                _needsInitialSnap = true;
            }

            if (_cachedPpLayer == null || !_cachedPpLayer.isActiveAndEnabled)
            {
                _cachedLayerWasEnabled = false;
                return false;
            }

            if (!_cachedLayerWasEnabled || !_cachedLayerHasBundle)
            {
                _cachedLayerWasEnabled = true;
                EnsureBundleRegistered(_cachedPpLayer);
                _cachedLayerHasBundle = HasBundle(_cachedPpLayer);
                SyncVolumeLayer(_cachedPpLayer);
            }
            else if (_cachedPpLayer.volumeLayer.value != _lastVolumeMask)
            {
                SyncVolumeLayer(_cachedPpLayer);
            }

            // Ensure active secondary PPv2 cameras (Photo Mode, cutscenes) also have TSCustomLutEffect registered
            // so _vanillaKillVolume never strips their vanilla ColorGrading without replacing it.
            int camCount = Camera.allCamerasCount;
            if (camCount != _lastAllCamerasCount)
            {
                _lastAllCamerasCount = camCount;
                RegisterOnOtherPPv2Cameras(camCount);
            }

            return _cachedLayerHasBundle;
        }

        private static bool HasBundle(PostProcessLayer layer)
        {
            if (layer == null) return false;
            if (LayerBundlesField?.GetValue(layer) is System.Collections.Generic.Dictionary<Type, PostProcessBundle> bundles)
                return bundles.ContainsKey(typeof(TSCustomLutEffect));
            return false;
        }

        private void RegisterOnOtherPPv2Cameras(int camCount)
        {
            if (camCount <= 0) return;
            if (_allCamerasBuf.Length < camCount)
                _allCamerasBuf = new Camera[camCount];
            int filled = Camera.GetAllCameras(_allCamerasBuf);
            for (int i = 0; i < filled; i++)
            {
                Camera c = _allCamerasBuf[i];
                _allCamerasBuf[i] = null;
                if (c == null || c == _cachedCamera || !c.isActiveAndEnabled) continue;
                var layer = c.GetComponent<PostProcessLayer>();
                if (layer != null && layer.isActiveAndEnabled && !HasBundle(layer))
                    EnsureBundleRegistered(layer);
            }
        }

        private void EnsureBundleRegistered(PostProcessLayer layer)
        {
            try
            {
                if (layer == null || !layer.isActiveAndEnabled || HasBundle(layer)) return;

                // Only reload PostProcessManager base types if TSCustomLutEffect isn't already registered
                if (!PostProcessManager.instance.settingsTypes.ContainsKey(typeof(TSCustomLutEffect)))
                    ReloadBaseTypesMethod?.Invoke(PostProcessManager.instance, null);

                // Release previous bundles cleanly before re-initializing so renderers don't leak
                if (BundleReleaseMethod != null && LayerBundlesField?.GetValue(layer) is System.Collections.Generic.Dictionary<Type, PostProcessBundle> oldBundles)
                {
                    foreach (var kv in oldBundles)
                    {
                        if (kv.Value != null)
                            BundleReleaseMethod.Invoke(kv.Value, null);
                    }
                }

                HaveBundlesInitedField?.SetValue(layer, false);
                layer.InitBundles();
                if (HasBundle(layer))
                    _log?.LogInfo($"Registered TSCustomLut HDR AfterStack effect on PostProcessLayer ({layer.gameObject.name}).");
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
            _lastVolumeMask = mask;
            if (mask == 0) return;

            // Prefer TaleSpire's PostProcess layer (30) when included in the camera's volumeLayer mask
            int chosenLayer = -1;
            if ((mask & (1 << 30)) != 0)
            {
                chosenLayer = 30;
            }
            else
            {
                for (int i = 0; i < 32; i++)
                {
                    if ((mask & (1 << i)) != 0)
                    {
                        chosenLayer = i;
                        break;
                    }
                }
            }

            if (chosenLayer >= 0 && _volumeGo.layer != chosenLayer)
            {
                _volumeGo.layer = chosenLayer;
                // Synchronously re-register volumes on the new layer in PostProcessManager (prevents 1-frame vanilla flash)
                ReRegisterVolume(_lutVolume);
                ReRegisterVolume(_vanillaKillVolume);
            }
        }

        private static void ReRegisterVolume(PostProcessVolume vol)
        {
            if (vol == null || !vol.enabled) return;
            vol.enabled = false;
            vol.enabled = true;
        }

        private void CheckBoardChanged()
        {
            Guid currentBoard = Guid.Empty;
            if (BoardSessionManager.HasInstance && BoardSessionManager.InBoard && BoardSessionManager.CurrentBoardInfo.IsValid)
                currentBoard = (Guid)BoardSessionManager.CurrentBoardInfo.Id.Value;

            if (currentBoard != _lastBoardId)
            {
                _lastBoardId = currentBoard;
                _needsInitialSnap = true;
                _bilateralPopulated = false;
                _indoorDetector.Reset();
            }
        }

        public void Sync(Camera cam, LutState state, LutEntry activeLut)
        {
            CheckBoardChanged();

            bool modOn = IsShaderReady && cam != null && cam.isActiveAndEnabled && state.Enabled;
            bool active = modOn && !state.BeforeHold;
            bool ppv2Ready = active && EnsureCameraPPv2Ready(cam);
            _usingPPv2 = ppv2Ready;

            bool isVanilla = state.Tonemapper == TonemapperMode.Vanilla;
            if (!_hasTonemapHistory || isVanilla != _lastWasVanilla)
            {
                _hasTonemapHistory = true;
                _lastWasVanilla = isVanilla;
                _needsInitialSnap = true;
            }

            bool killVanilla = active && !isVanilla;
            if (_vanillaKillVolume != null)
                _vanillaKillVolume.weight = killVanilla ? 1f : 0f;

            if (_lutVolume != null)
                _lutVolume.weight = ppv2Ready ? 1f : 0f;

            if (!modOn)
            {
                // Full disable / missing camera: reset state cleanly
                _needsInitialSnap = true;
                _indoorDetector.Reset();
                _ambientNeutralizer.Restore();
                state.CurrentIndoorFactor = 0f;
                DetachFallback();
                return;
            }

            if (!active)
            {
                // Hold: Before -> temporarily bypass grading & ambient neutralize WITHOUT resetting adaptation or indoor smoothing
                _indoorDetector.CancelPendingCycle();
                _ambientNeutralizer.Restore();
                DetachFallback();
                return;
            }

            bool needIndoor = state.IndoorDarkeningEnabled ||
                (state.ShadowTintEnabled && (state.AmbientNeutralizeStrength > 0.001f || state.ShadowTintStrength > 0.001f));
            float indoorFactor = _indoorDetector.Update(cam, needIndoor);
            state.CurrentIndoorFactor = indoorFactor;
            _ambientNeutralizer.Apply(state.ShadowTintEnabled, state.AmbientNeutralizeStrength, indoorFactor);

            bool prevNeedHistogram = _needHistogram;
            _needHistogram = state.AutoExposureEnabled || state.LocalExposureEnabled;
            _needLocalBlur = state.LocalExposureEnabled;
            if (_needHistogram && !prevNeedHistogram)
                _needsInitialSnap = true;
            if (_needHistogram)
                EnsureAdaptationResources(ppv2Ready);

            if (ppv2Ready)
            {
                DetachFallback();
            }
            else
            {
                CommandBuffer desired = _needHistogram ? _fallbackCmdExposure : _fallbackCmdSimple;
                if (_attachedFallbackCamera != cam || _attachedFallbackCmd != desired)
                {
                    DetachFallback();
                    _attachedFallbackCamera = cam;
                    _attachedFallbackCmd = desired;
                    _attachedFallbackCamera.AddCommandBuffer(FallbackEvent, desired);
                    _needsInitialSnap = true;
                }
            }

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.25f);
            _lowPct = Mathf.Clamp(state.AutoExposureLowPct, 0f, 0.90f);
            _highPct = Mathf.Clamp(state.AutoExposureHighPct, _lowPct + 0.05f, 1f);
            _adaptFactorBright = 1f - Mathf.Exp(-dt * state.AutoExposureSpeedBright);
            _adaptFactorDark = 1f - Mathf.Exp(-dt * state.AutoExposureSpeedDark);

            float atmoEv = killVanilla ? ReadAtmosphereExposure() : 1f;

            _material.SetInt(IdTonemapper, (int)state.Tonemapper);
            _material.SetFloat(IdExposure, state.Exposure);
            _material.SetFloat(IdAtmosphereExposure, atmoEv);
            _material.SetFloat(IdTemperature, state.Temperature);
            _material.SetFloat(IdTint, state.Tint);
            _material.SetFloat(IdContrast, state.Contrast);
            _material.SetFloat(IdSaturation, state.Saturation);
            _material.SetFloat(IdGamma, state.Gamma);

            _material.SetFloat(IdAutoExpEnabled, state.AutoExposureEnabled ? 1f : 0f);
            _material.SetFloat(IdAutoExpMinEv, state.AutoExposureMinEv);
            _material.SetFloat(IdAutoExpMaxEv, state.AutoExposureMaxEv);
            _material.SetFloat(IdAutoExpBias, state.AutoExposureBias);
            _material.SetFloat(IdUseBilateralGrid, (ppv2Ready && _useComputeHistogram && _useBilateralGrid) ? 1f : 0f);
            _material.SetFloat(IdLocalShadowLift, state.LocalShadowLift);
            _material.SetFloat(IdLocalHighlightCompress, state.LocalHighlightCompress);
            _material.SetFloat(IdLocalDetail, state.LocalDetail);
            _material.SetFloat(IdIndoorDarken, state.IndoorDarkeningEnabled ? indoorFactor * state.IndoorDarkenEv : 0f);
            _material.SetFloat(IdIndoorTorchPreserve, state.IndoorTorchPreserve);
            float shaderNeutralize = state.ShadowTintEnabled
                ? Mathf.Clamp01(state.ShadowTintStrength * (0.85f + 0.30f * indoorFactor))
                : 0f;
            _material.SetFloat(IdShadowTintNeutralize, shaderNeutralize);

            // Set per-camera-varying toggles strictly as shader globals (never on _material, which overrides globals)
            Shader.SetGlobalFloat(IdLocalExpEnabled, state.LocalExposureEnabled ? 1f : 0f);
            Shader.SetGlobalFloat(IdWriteLumaInAlpha, 0f);

            // Fallback fragment Pass 3 parameters
            _material.SetFloat(IdAdaptFactorBright, _adaptFactorBright);
            _material.SetFloat(IdAdaptFactorDark, _adaptFactorDark);
            if (!ppv2Ready && _needHistogram)
            {
                _material.SetInt(IdForceSnap, _needsInitialSnap ? 1 : 0);
                _needsInitialSnap = false;
            }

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

        private void ReleaseComputeResources()
        {
            _useComputeHistogram = false;
            _histogramCs = null;
            if (_histogramBuffer != null) { _histogramBuffer.Release(); _histogramBuffer = null; }
            if (_adaptedStateBuffer != null) { _adaptedStateBuffer.Release(); _adaptedStateBuffer = null; }
            if (_adaptedUavRT != null) { _adaptedUavRT.Release(); Object.Destroy(_adaptedUavRT); _adaptedUavRT = null; }
        }

        private void ReleaseBilateralResources()
        {
            _useBilateralGrid = false;
            _bilateralPopulated = false;
            _bilateralCs = null;
            if (_gridRawBuffer != null) { _gridRawBuffer.Release(); _gridRawBuffer = null; }
            if (_gridPingBuffer != null) { _gridPingBuffer.Release(); _gridPingBuffer = null; }
            if (_gridPongBuffer != null) { _gridPongBuffer.Release(); _gridPongBuffer = null; }
            if (_bilateralGridRT != null) { _bilateralGridRT.Release(); Object.Destroy(_bilateralGridRT); _bilateralGridRT = null; }
        }

        public void Dispose()
        {
            if (ActiveInstance == this) ActiveInstance = null;
            _usingPPv2 = false;
            _ambientNeutralizer.Restore();
            _indoorDetector.Dispose();
            DetachFallback();
            ReleaseComputeResources();
            ReleaseBilateralResources();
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

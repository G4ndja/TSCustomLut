using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine.Experimental.Rendering;
using System.Linq.Expressions;
using System.Reflection;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;
using Object = UnityEngine.Object;

namespace TSCustomLut
{
    // A single board camera owns the grade and its adaptation history. Photo capture
    // reads the same scene texture. Unrelated cameras keep their native PPv2 stack.
    [Serializable]
    [PostProcess(typeof(TSCustomLutEffectRenderer), PostProcessEvent.AfterStack, "TSCustomLut/ColorGrading", false)]
    public sealed class TSCustomLutEffect : PostProcessEffectSettings
    {
        public override bool IsEnabledAndSupported(PostProcessRenderContext context)
        {
            var r = LutRenderer.ActiveInstance;
            return r != null && r.CanRender(context);
        }
    }

    public sealed class TSCustomLutEffectRenderer : PostProcessEffectRenderer<TSCustomLutEffect>
    {
        public override void Render(PostProcessRenderContext context)
        {
            var renderer = LutRenderer.ActiveInstance;
            if (renderer != null && renderer.CanRender(context))
                renderer.RenderGrade(context);
            else
                context.command.Blit(context.source, context.destination);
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

        private static readonly FieldInfo LayerBundlesField =
            typeof(PostProcessLayer).GetField("m_Bundles", BindingFlags.Instance | BindingFlags.NonPublic);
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
        private readonly HdrPipeline _pipeline;
        private readonly bool _halfSupported;
        private readonly bool _lumaSupported;
        private bool _fragmentUnavailable;
        private LutState _state;
        private float _nextProbe;
        private bool _registrationWarning;
        private bool _prepared;
        private bool _reported;
        private GradingPath _lastPath;
        private RenderTextureFormat _lastSource;
        private bool _lastExposure, _lastGrading, _lastOwnsExposure;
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

        public bool IsShaderReady => _material != null;

        public void RestoreEnvironmentBeforeUpdate() => _ambientNeutralizer.Restore();

        public LutRenderer(ManualLogSource log)
        {
            _log = log;
            _halfSupported = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) &&
                QualitySettings.activeColorSpace == ColorSpace.Linear;
            _lumaSupported = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf);
            _pipeline = new HdrPipeline(log);
            LoadShader();
            ActiveInstance = this;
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
                if (_lumaSupported) TryInitComputeHistogram();
                if (_useComputeHistogram) TryInitBilateralGrid();
                InitFallbackBuffers();
            }
            catch (Exception ex)
            {
                if (_material != null) Object.Destroy(_material);
                _material = null;
                _log?.LogError($"Failed to initialize TSCustomLut shader: {ex}");
            }
        }

        private void TryInitComputeHistogram()
        {
            if (!SystemInfo.supportsComputeShaders ||
                !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat) ||
                !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.RFloat))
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
            if (!SystemInfo.supports3DTextures || !SystemInfo.supports3DRenderTextures ||
                !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGFloat) ||
                !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.RGFloat))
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
            return CreateChecked(rt);
        }

        private void InitFallbackBuffers()
        {
            _fallbackCmdSimple = new CommandBuffer { name = "TSCustomLut.FallbackSimple" };
            _fallbackCmdSimple.SetGlobalFloat(IdWriteLumaInAlpha, 0f);
            _fallbackCmdSimple.SetGlobalFloat(IdLocalExpEnabled, 0f);
            _fallbackCmdSimple.GetTemporaryRT(IdTempRT, -1, -1, 0, FilterMode.Bilinear, _halfSupported ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.Default);
            _fallbackCmdSimple.Blit(BuiltinRenderTextureType.CameraTarget, IdTempRT);
            _fallbackCmdSimple.Blit(IdTempRT, BuiltinRenderTextureType.CameraTarget, _material, 0);
            _fallbackCmdSimple.ReleaseTemporaryRT(IdTempRT);
        }

        private void RebuildFallbackExposureCmd()
        {
            bool wasAttached = _attachedFallbackCamera != null && _attachedFallbackCmd == _fallbackCmdExposure;
            Camera prevCam = _attachedFallbackCamera;
            if (wasAttached) DetachFallback();

            _fallbackCmdExposure?.Dispose();
            _fallbackCmdExposure = new CommandBuffer { name = "TSCustomLut.FallbackExposure" };
            _fallbackCmdExposure.SetGlobalFloat(IdWriteLumaInAlpha, 0f);
            _fallbackCmdExposure.GetTemporaryRT(IdTempRT, -1, -1, 0, FilterMode.Bilinear, _halfSupported ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.Default);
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

        private static RenderTexture CreateChecked(RenderTexture rt)
        {
            try
            {
                if (!rt.Create() || !rt.IsCreated())
                    throw new InvalidOperationException($"Cannot create {rt.dimension} {rt.format} render target.");
                return rt;
            }
            catch
            {
                rt.Release();
                Object.Destroy(rt);
                throw;
            }
        }

        private static RenderTexture CreateClearedAdaptationRT(RenderTextureFormat format, bool randomWrite)
        {
            var rt = CreateChecked(new RenderTexture(1, 1, 0, format)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                enableRandomWrite = randomWrite,
                hideFlags = HideFlags.HideAndDontSave
            });
            var prev = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                GL.Clear(false, true, new Color(-2.35f, -2.35f, -2.35f, 1f));
                return rt;
            }
            catch
            {
                Object.Destroy(rt);
                throw;
            }
            finally { RenderTexture.active = prev; }
        }

        private bool EnsureAdaptationResources(bool ppv2Ready)
        {
            if (!_lumaSupported) return false;
            if (_useComputeHistogram && ppv2Ready && (_adaptedUavRT == null || !_adaptedUavRT.IsCreated()))
            {
                try
                {
                    if (_adaptedUavRT != null) Object.Destroy(_adaptedUavRT);
                    _adaptedUavRT = null;
                    _adaptedUavRT = CreateClearedAdaptationRT(RenderTextureFormat.RFloat, true);
                    _adaptedStateBuffer.SetData(InitialAdaptedState);
                    _needsInitialSnap = true;
                }
                catch (Exception ex)
                {
                    _log?.LogWarning($"Histogram unavailable. Using fragment metering. {ex.Message}");
                    ReleaseComputeResources();
                    ReleaseBilateralResources();
                }
            }

            if (!_useComputeHistogram || !ppv2Ready)
            {
                if (_fragmentUnavailable) return false;
                if (_adaptedPrev != null && _adaptedPrev.IsCreated() && _adaptedCur != null && _adaptedCur.IsCreated())
                    return true;
                try
                {
                    if (_adaptedPrev != null) Object.Destroy(_adaptedPrev);
                    if (_adaptedCur != null) Object.Destroy(_adaptedCur);
                    _adaptedPrev = _adaptedCur = null;
                    _adaptedPrev = CreateClearedAdaptationRT(RenderTextureFormat.RHalf, false);
                    _adaptedCur = CreateClearedAdaptationRT(RenderTextureFormat.RHalf, false);
                    RebuildFallbackExposureCmd();
                    _needsInitialSnap = true;
                }
                catch (Exception ex)
                {
                    _log?.LogWarning($"Fragment metering unavailable. Using manual exposure. {ex.Message}");
                    _fragmentUnavailable = true;
                    return false;
                }
                return true;
            }

            if (_needLocalBlur && _useBilateralGrid && (_bilateralGridRT == null || !_bilateralGridRT.IsCreated()))
            {
                try
                {
                    if (_bilateralGridRT != null) Object.Destroy(_bilateralGridRT);
                    _bilateralGridRT = null;
                    _bilateralGridRT = CreateBilateralGridRT();
                }
                catch (Exception ex)
                {
                    _log?.LogWarning($"Bilateral grid unavailable. Using 2D local exposure. {ex.Message}");
                    ReleaseBilateralResources();
                }
            }
            return true;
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
            return !_cachedPpLayer.fastApproximateAntialiasing.keepAlpha &&
                GraphicsFormatUtility.HasAlphaChannel(GraphicsFormatUtility.GetGraphicsFormat(context.sourceFormat, RenderTextureReadWrite.Default));
        }

        private void RenderIntoCommandBuffer(CommandBuffer cmd, RenderTargetIdentifier source, RenderTargetIdentifier destination,
            int width, int height, bool writeLumaInAlpha)
        {
            cmd.SetGlobalFloat(IdWriteLumaInAlpha, writeLumaInAlpha ? 1f : 0f);
            if (!_needHistogram)
            {
                cmd.SetGlobalFloat(IdLocalExpEnabled, 0f);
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

        // PPv2 discovers the effect by its attribute. Older layers that predate the
        // plugin get only our own bundle; never release/reinitialize other effects.
        private bool EnsureCameraPPv2Ready(Camera cam)
        {
            if (cam != _cachedCamera)
            {
                _cachedCamera = cam;
                _cachedPpLayer = null;
                _nextProbe = 0f;
                _needsInitialSnap = true;
                _reported = false;
            }

            if (_cachedPpLayer == null)
            {
                if (Time.unscaledTime < _nextProbe) return false;
                _cachedPpLayer = cam.GetComponent<PostProcessLayer>();
                if (_cachedPpLayer == null)
                {
                    _nextProbe = Time.unscaledTime + 0.5f;
                    return false;
                }
            }
            var layer = _cachedPpLayer;
            if (!LayerUsable(layer)) return false;
            if (HasEffect(layer)) return true;
            if (Time.unscaledTime < _nextProbe) return false;
            _nextProbe = Time.unscaledTime + 5f;
            try
            {
                if (LayerBundlesField?.GetValue(layer) is not Dictionary<Type, PostProcessBundle> bundles ||
                    !layer.sortedBundles.TryGetValue(PostProcessEvent.AfterStack, out var list)) return false;
                var type = typeof(TSCustomLutEffect);
                if (!bundles.TryGetValue(type, out var bundle))
                {
                    var ctor = typeof(PostProcessBundle).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
                        null, new[] { typeof(PostProcessEffectSettings) }, null);
                    if (ctor == null) throw new MissingMethodException("PostProcessBundle constructor");
                    var effect = ScriptableObject.CreateInstance<TSCustomLutEffect>();
                    try
                    {
                        bundle = (PostProcessBundle)ctor.Invoke(new object[] { effect });
                        bundles.Add(type, bundle);
                    }
                    catch
                    {
                        Object.Destroy(effect);
                        throw;
                    }
                }
                list.Add(new PostProcessLayer.SerializedBundleRef { assemblyQualifiedName = type.AssemblyQualifiedName, bundle = bundle });
                return true;
            }
            catch (Exception ex)
            {
                if (!_registrationWarning) _log?.LogWarning($"Cannot register PPv2 AfterStack effect: {ex.Message}");
                _registrationWarning = true;
                return false;
            }
        }

        private static bool LayerUsable(PostProcessLayer layer) =>
            layer != null && layer.isActiveAndEnabled && layer.haveBundlesBeenInited &&
            !layer.breakBeforeColorGrading && layer.volumeLayer.value != 0 && layer.sortedBundles != null;

        private static bool HasEffect(PostProcessLayer layer)
        {
            if (!layer.sortedBundles.TryGetValue(PostProcessEvent.AfterStack, out var list)) return false;
            for (int i = 0; i < list.Count; i++)
                if (list[i]?.bundle?.settings is TSCustomLutEffect) return true;
            return false;
        }

        internal bool CanRender(PostProcessRenderContext context) =>
            _usingPPv2 && IsShaderReady && !context.isSceneView && context.camera == _cachedCamera &&
            LayerUsable(_cachedPpLayer);

        internal bool CanGrade(PostProcessLayer layer, PostProcessRenderContext context) =>
            layer == _cachedPpLayer && CanRender(context) && HasEffect(layer);

        internal bool WantsHdr(PostProcessLayer layer) =>
            _usingPPv2 && _pipeline.Installed && _halfSupported && layer == _cachedPpLayer &&
            _state.Tonemapper != TonemapperMode.Vanilla && _cachedCamera != null && _cachedCamera.allowHDR &&
            LayerUsable(layer) && HasEffect(layer);

        internal bool OwnsExposure => _needHistogram && _state.AutoExposureEnabled;

        internal void BeginGrade(PostProcessRenderContext context, bool hdr, bool nativeGrading, bool nativeExposure,
            bool canOverrideExposure = true)
        {
            _prepared = true;
            bool customExposure = OwnsExposure && (canOverrideExposure || !nativeExposure);
            _material.SetFloat(IdAutoExpEnabled, customExposure ? 1f : 0f);
            bool vanilla = !hdr;
            if (!_hasTonemapHistory || vanilla != _lastWasVanilla)
            {
                _hasTonemapHistory = true;
                _lastWasVanilla = vanilla;
                _needsInitialSnap = true;
            }
            _material.SetInt(IdTonemapper, hdr ? (int)_state.Tonemapper : 0);
            _material.SetFloat(IdAtmosphereExposure, hdr ? ReadAtmosphereExposure() : 1f);
            _state.Path = hdr ? GradingPath.Hdr : _state.Tonemapper == TonemapperMode.Vanilla
                ? GradingPath.Vanilla : GradingPath.Display;
            if (!_reported || _lastPath != _state.Path || _lastSource != context.sourceFormat ||
                _lastExposure != nativeExposure || _lastGrading != nativeGrading || _lastOwnsExposure != customExposure)
            {
                var rt = _cachedCamera.targetTexture;
                _log?.LogInfo($"Camera={_cachedCamera.name}, allowHDR={_cachedCamera.allowHDR}, target={(rt ? rt.graphicsFormat.ToString() : "screen")}, PPv2={context.sourceFormat}, path={_state.Path}, native grading={nativeGrading && !hdr}, native AE={nativeExposure && !customExposure}, custom AE={customExposure}.");
                _lastPath = _state.Path;
                _lastSource = context.sourceFormat;
                _lastExposure = nativeExposure;
                _lastGrading = nativeGrading;
                _lastOwnsExposure = customExposure;
                _reported = true;
            }
        }

        internal void RenderGrade(PostProcessRenderContext context)
        {
            if (!_prepared)
            {
                // Hook missing or another mod bypassed RenderBuiltins. Native grading still owns the image.
                BeginGrade(context, false, _cachedPpLayer.GetSettings<ColorGrading>().enabled.value,
                    _cachedPpLayer.GetSettings<AutoExposure>().enabled.value, canOverrideExposure: false);
            }
            _prepared = false;
            RenderIntoCommandBuffer(context.command, context.source, context.destination, context.width, context.height,
                ShouldWriteFxaaLumaInAlpha(context));
        }

        internal void Suspend()
        {
            _usingPPv2 = false;
            _prepared = false;
            _needsInitialSnap = true;
            _hasTonemapHistory = false;
            _reported = false;
            _indoorDetector.Reset();
            _ambientNeutralizer.Restore();
            DetachFallback();
            if (_state != null)
            {
                _state.CurrentIndoorFactor = 0f;
                _state.Path = GradingPath.Inactive;
            }
        }

        private void CheckBoardChanged(Camera cam)
        {
            Guid currentBoard = Guid.Empty;
            if (cam != null && BoardSessionManager.HasInstance && BoardSessionManager.InBoard && BoardSessionManager.CurrentBoardInfo.IsValid)
                currentBoard = (Guid)BoardSessionManager.CurrentBoardInfo.Id.Value;

            if (currentBoard != _lastBoardId)
            {
                _lastBoardId = currentBoard;
                _needsInitialSnap = true;
                _indoorDetector.Reset();
            }
        }

        public void Sync(Camera cam, LutState state, LutEntry activeLut)
        {
            CheckBoardChanged(cam);

            _state = state;
            _prepared = false;
            if (state.ResetHistory)
            {
                state.ResetHistory = false;
                _needsInitialSnap = true;
                _indoorDetector.Reset();
            }
            if (!IsShaderReady || cam == null || !cam.isActiveAndEnabled || !state.Enabled)
            {
                Suspend();
                return;
            }
            if (state.BeforeHold)
            {
                _usingPPv2 = false;
                state.Path = GradingPath.Inactive;
                _indoorDetector.CancelPendingCycle();
                _ambientNeutralizer.Restore();
                DetachFallback();
                return;
            }

            bool ppv2Ready = EnsureCameraPPv2Ready(cam);
            if (ppv2Ready != _usingPPv2)
            {
                _needsInitialSnap = true;
                _reported = false;
                state.Path = GradingPath.Inactive;
            }
            _usingPPv2 = ppv2Ready;
            if (!ppv2Ready)
            {
                state.Path = GradingPath.Display;
                if (!_reported) _log?.LogWarning("PPv2 unavailable on board camera. Keeping native grading and applying display corrections only.");
                _reported = true;
            }

            bool needIndoor = state.IndoorDarkeningEnabled ||
                (state.ShadowTintEnabled && (state.AmbientNeutralizeStrength > 0.001f || state.ShadowTintStrength > 0.001f));
            float indoorFactor = _indoorDetector.Update(cam, needIndoor);
            state.CurrentIndoorFactor = indoorFactor;
            _ambientNeutralizer.Apply(state.ShadowTintEnabled, state.AmbientNeutralizeStrength, indoorFactor);

            bool prevNeedHistogram = _needHistogram;
            _needLocalBlur = state.LocalExposureEnabled;
            _needHistogram = (state.AutoExposureEnabled || _needLocalBlur) && EnsureAdaptationResources(ppv2Ready);
            _needLocalBlur &= _needHistogram;
            if (_needHistogram && !prevNeedHistogram) _needsInitialSnap = true;
            state.HistogramAvailable = ppv2Ready && _useComputeHistogram;
            state.LocalGridAvailable = state.HistogramAvailable && _useBilateralGrid;
            state.MeterAvailable = _lumaSupported && (state.HistogramAvailable || !_fragmentUnavailable);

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

            // Default to display grading. Only the paired PPv2 hook can select an HDR curve.
            _material.SetInt(IdTonemapper, 0);
            _material.SetFloat(IdExposure, state.Exposure);
            _material.SetFloat(IdAtmosphereExposure, 1f);
            _material.SetFloat(IdTemperature, state.Temperature);
            _material.SetFloat(IdTint, state.Tint);
            _material.SetFloat(IdContrast, state.Contrast);
            _material.SetFloat(IdSaturation, state.Saturation);
            _material.SetFloat(IdGamma, state.Gamma);

            if (!ppv2Ready)
            {
                bool nativeMeter = _cachedPpLayer != null && _cachedPpLayer.isActiveAndEnabled &&
                    _cachedPpLayer.haveBundlesBeenInited && _cachedPpLayer.GetSettings<AutoExposure>().enabled.value;
                _material.SetFloat(IdAutoExpEnabled, OwnsExposure && !nativeMeter ? 1f : 0f);
            }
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
            Shader.SetGlobalFloat(IdLocalExpEnabled, _needLocalBlur ? 1f : 0f);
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
            _bilateralCs = null;
            if (_gridRawBuffer != null) { _gridRawBuffer.Release(); _gridRawBuffer = null; }
            if (_gridPingBuffer != null) { _gridPingBuffer.Release(); _gridPingBuffer = null; }
            if (_gridPongBuffer != null) { _gridPongBuffer.Release(); _gridPongBuffer = null; }
            if (_bilateralGridRT != null) { _bilateralGridRT.Release(); Object.Destroy(_bilateralGridRT); _bilateralGridRT = null; }
        }

        public void Dispose()
        {
            if (ActiveInstance == this) ActiveInstance = null;
            Suspend();
            _pipeline.Dispose();
            _indoorDetector.Dispose();
            ReleaseComputeResources();
            ReleaseBilateralResources();
            if (_fallbackCmdSimple != null) { _fallbackCmdSimple.Dispose(); _fallbackCmdSimple = null; }
            if (_fallbackCmdExposure != null) { _fallbackCmdExposure.Dispose(); _fallbackCmdExposure = null; }
            if (_adaptedPrev != null) { _adaptedPrev.Release(); Object.Destroy(_adaptedPrev); _adaptedPrev = null; }
            if (_adaptedCur != null) { _adaptedCur.Release(); Object.Destroy(_adaptedCur); _adaptedCur = null; }
            if (_material != null) { Object.Destroy(_material); _material = null; }
            if (_bundle != null) { _bundle.Unload(true); _bundle = null; }
        }
    }
}

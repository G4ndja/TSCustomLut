Shader "Hidden/TSCustomLut/ColorGrading"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _LutTex ("3D LUT", 3D) = "" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    struct appdata
    {
        float4 vertex : POSITION;
        float2 uv : TEXCOORD0;
    };

    struct v2f
    {
        float4 vertex : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    v2f vert(appdata v)
    {
        v2f o;
        o.vertex = UnityObjectToClipPos(v.vertex);
        o.uv = v.uv;
        return o;
    }

    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        // Pass 0: Main Color Grading + Local Exposure (3D Bilateral Grid) + Auto Exposure + Indoor Darkening + HDR Tonemapping + 3D LUT
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            sampler3D _LutTex;
            sampler3D _TSCustomLut_BilateralGridTex;
            sampler2D _TSCustomLut_LocalLumaTex;
            sampler2D _TSCustomLut_AdaptedLumaTex;

            int _Tonemapper;           // 0=Vanilla, 1=AgX Base, 2=AgX Punchy, 3=ACES Filmic
            float _Exposure;           // User EV offset
            float _AtmosphereExposure; // TaleSpire Atmosphere Settings Exposure (default 1.0 EV)
            float _Temperature;        // -1..1
            float _Tint;               // -1..1
            float _Contrast;           // 0.5..2.0
            float _Saturation;         // 0.0..2.0
            float _Gamma;              // 0.5..2.0
            float _LutSize;            // 0 = disabled
            float _LutIntensity;       // 0..1
            float4 _LutDomainMin;
            float4 _LutDomainMax;

            float _AutoExposureEnabled;
            float _AutoExposureMinEv;
            float _AutoExposureMaxEv;
            float _AutoExposureBias;
            float _TSCustomLut_LocalExposureEnabled;
            float _UseBilateralGrid;
            float _LocalShadowLift;
            float _LocalHighlightCompress;
            float _LocalDetail;
            float _IndoorDarken;
            float _IndoorTorchPreserve;
            float _ShadowTintNeutralize;
            float _TSCustomLut_WriteLumaInAlpha;   // 1 when PPv2 FXAA (keepAlpha=false) expects luma in .a

            // How much of the difference to middle grey auto exposure corrects
            #define AUTO_RESPONSE 0.55
            #define AGX_SCALE 0.65
            #define AGX_BASE 1.35
            #define AGX_PUNCHY 1.65
            #define AGX_BASE_SAT 1.05
            #define AGX_PUNCHY_SAT 1.15

            float3 LinearToSRGBCustom(float3 c)
            {
                c = max(c, 0.0);
                float3 lo = c * 12.92;
                float3 hi = 1.055 * pow(max(c, 1e-6), 1.0 / 2.4) - 0.055;
                return lerp(lo, hi, step(0.0031308, c));
            }

            float3 SRGBToLinearCustom(float3 c)
            {
                c = max(c, 0.0);
                float3 lo = c / 12.92;
                float3 hi = pow((c + 0.055) / 1.055, 2.4);
                return lerp(lo, hi, step(0.04045, c));
            }

            // --- AgX ---
            // Transform by Troy Sobotka. Matrices and curve fit by Benjamin Wrensch (MIT, see THIRD-PARTY-NOTICES.md).
            float3 AgXDefaultContrastApprox(float3 x)
            {
                float3 x2 = x * x;
                float3 x4 = x2 * x2;
                return + 15.5     * x4 * x2
                       - 40.14    * x4 * x
                       + 31.96    * x4
                       - 6.868    * x2 * x
                       + 0.4298   * x2
                       + 0.1191   * x
                       - 0.00232;
            }

            float3 TonemapAgXEncoded(float3 val, bool punchy)
            {
                const float3x3 agxMat = float3x3(
                    0.842479062253094,  0.0784335999999992, 0.0792237451477643,
                    0.0423282422610123, 0.878468636469772,  0.0791661274605434,
                    0.0423756549057051, 0.0784336,          0.879142973793104
                );
                const float3x3 agxMatInv = float3x3(
                     1.19687900512017,   -0.0980208811401368, -0.0990297440797205,
                    -0.0528968517574562,  1.15190312990417,   -0.0989611768448433,
                    -0.0529716355144438, -0.0980434501171241,  1.15107367264116
                );
                const float minEv = -12.47393;
                const float maxEv = 4.026069;
                const float grey = 0.60606;     // 0.18 on the log scale of the curve

                // The scale puts the average of a scene at the same brightness as ACES does.
                val = mul(agxMat, max(val, 0.0) * AGX_SCALE);
                val = (log2(max(val, 1e-6)) - minEv) / (maxEv - minEv);

                // Contrast turns the log scale around middle grey, before the curve. A power after the curve would
                // only darken the picture: its slope in the mid-tones stays the same.
                val = saturate(grey + (val - grey) * (punchy ? AGX_PUNCHY : AGX_BASE));
                val = saturate(AgXDefaultContrastApprox(val));
                val = saturate(mul(agxMatInv, val));

                float luma = dot(val, float3(0.2126, 0.7152, 0.0722));
                return saturate(luma + (punchy ? AGX_PUNCHY_SAT : AGX_BASE_SAT) * (val - luma));
            }

            // --- ACES Filmic (Stephen Hill fitted) ---
            float3 RRTAndODTFit(float3 v)
            {
                float3 a = v * (v + 0.0245786) - 0.000090537;
                float3 b = v * (0.983729 * v + 0.4329510) + 0.238081;
                return a / b;
            }

            float3 TonemapACES(float3 color)
            {
                color = clamp(color, 0.0, 65504.0);
                const float3x3 acesInput = float3x3(
                    0.59719, 0.35458, 0.04823,
                    0.07600, 0.90834, 0.01566,
                    0.02840, 0.13383, 0.83777
                );
                const float3x3 acesOutput = float3x3(
                     1.60475, -0.53108, -0.07367,
                    -0.10208,  1.10813, -0.00605,
                    -0.00327, -0.07276,  1.07602
                );
                color = mul(acesInput, color);
                color = RRTAndODTFit(color);
                color = mul(acesOutput, color);
                return saturate(color);
            }

            // An S-curve around middle grey as the tonemappers show it. A straight line would cut off dark and bright
            // colors: at 1.2 half of a dark tavern turned pure black.
            float3 ApplyContrast(float3 srgb, float contrast)
            {
                const float pivot = 0.38, k = pivot / (1.0 - pivot);
                srgb = saturate(srgb);
                float3 up = pow(max(srgb, 1e-6), contrast);
                float3 down = pow(max((1.0 - srgb) * k, 1e-6), contrast) / k;
                return up / (up + down);
            }

            float3 ApplyWhiteBalance(float3 c, float temp, float tint)
            {
                float3 wb = max(float3(
                    1.0 + temp * 0.20 + tint * 0.08,
                    1.0 - tint * 0.14,
                    1.0 - temp * 0.20 + tint * 0.08
                ), 0.1);
                float wbLuma = dot(wb, float3(0.2126, 0.7152, 0.0722));
                wb /= max(wbLuma, 0.1);
                return max(c * wb, 0.0);
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 src = tex2D(_MainTex, i.uv);
                // Guard against both NaN and +Inf (prevents +Inf/+Inf = NaN in RRTAndODTFit)
                float3 col = clamp(src.rgb, 0.0, 65504.0);
                if (!(col.r >= 0.0 && col.r <= 65504.0)) col.r = 0.0;
                if (!(col.g >= 0.0 && col.g <= 65504.0)) col.g = 0.0;
                if (!(col.b >= 0.0 && col.b <= 65504.0)) col.b = 0.0;

                bool isVanilla = (_Tonemapper == 0);
                float atmoDelta = _AtmosphereExposure - 1.0;
                float totalEv = _Exposure + atmoDelta;

                float baseKey = isVanilla ? -1.85 : -2.35;
                float adaptedLogLuma = baseKey;
                float autoMinEv = 0.0, autoMaxEv = 0.0;
                if (_AutoExposureEnabled > 0.5 || _TSCustomLut_LocalExposureEnabled > 0.5)
                {
                    adaptedLogLuma = tex2D(_TSCustomLut_AdaptedLumaTex, float2(0.5, 0.5)).r;
                    if (!(adaptedLogLuma >= -12.0 && adaptedLogLuma <= 8.0))
                        adaptedLogLuma = baseKey;
                }

                if (_AutoExposureEnabled > 0.5)
                {
                    // The response curve damps the meter, not the user compensation in stops.
                    autoMinEv = _AutoExposureMinEv;
                    autoMaxEv = _AutoExposureMaxEv;
                    totalEv += clamp((baseKey - adaptedLogLuma) * AUTO_RESPONSE + _AutoExposureBias, autoMinEv, autoMaxEv);
                }

                if (_TSCustomLut_LocalExposureEnabled > 0.5)
                {
                    // Auto exposure has limits, so a dark scene stays dark and a bright one bright. Without these
                    // references local exposure would work against the part that nobody corrected: a lit room
                    // surrounded by darkness turned grey in the middle.
                    float highReference = max(adaptedLogLuma, baseKey - autoMaxEv / AUTO_RESPONSE);
                    float shadowReference = min(adaptedLogLuma, baseKey - autoMinEv / AUTO_RESPONSE);

                    if (_UseBilateralGrid > 0.5)
                    {
                        float pixLuma = dot(col, float3(0.2126, 0.7152, 0.0722));
                        float pixLogLuma = clamp(log2(max(pixLuma, 1e-4)), -10.0, 6.0);
                        float normZ = saturate((pixLogLuma + 10.0) * 0.0625);
                        float3 gridUv = float3(i.uv.x, i.uv.y, normZ * (15.0 / 16.0) + (0.5 / 16.0));
                        float2 gridSample = tex3D(_TSCustomLut_BilateralGridTex, gridUv).rg;
                        float baseLogLuma = (gridSample.r >= -12.0 && gridSample.r <= 8.0) ? gridSample.r : pixLogLuma;
                        float spatialLogLuma = (gridSample.g >= -12.0 && gridSample.g <= 8.0) ? gridSample.g : baseLogLuma;

                        float detailLogLuma = pixLogLuma - baseLogLuma;
                        float baseAdjust = 0.0;

                        if (baseLogLuma < shadowReference)
                        {
                            float shadowExcess = max(0.0, shadowReference - baseLogLuma - 0.35);
                            float blackProtect = smoothstep(-9.5, -5.2, baseLogLuma);
                            baseAdjust = clamp(shadowExcess * _LocalShadowLift * 0.65 * blackProtect, 0.0, 1.5);
                        }
                        else if (baseLogLuma > highReference)
                        {
                            // Protect small lights by contrast against their neighborhood.
                            // A broad snow field can be brighter than a torch in absolute units.
                            float spike = max(baseLogLuma, pixLogLuma) - spatialLogLuma;
                            float diffuse = 1.0 - smoothstep(0.55, 1.80, spike);
                            float highExcess = max(0.0, baseLogLuma - highReference - 0.90);
                            baseAdjust = -min(highExcess * _LocalHighlightCompress * 0.55, 1.1) * diffuse;
                        }

                        float detailAdjust = clamp(detailLogLuma * (_LocalDetail - 1.0), -0.8, 0.8);
                        totalEv += clamp(baseAdjust + detailAdjust, -1.5, 1.8);
                    }
                    else
                    {
                        float localLogLuma = tex2D(_TSCustomLut_LocalLumaTex, i.uv).r;
                        float pixLogLuma = clamp(log2(max(dot(col, float3(0.2126, 0.7152, 0.0722)), 1e-4)), -10.0, 6.0);
                        float diffuse = 1.0 - smoothstep(0.55, 1.80, pixLogLuma - localLogLuma);
                        if (localLogLuma < shadowReference)
                        {
                            float shadowExcess = max(0.0, shadowReference - localLogLuma - 0.35);
                            float blackProtect = smoothstep(-9.0, -4.8, localLogLuma);
                            totalEv += min(shadowExcess * _LocalShadowLift * 0.50 * blackProtect, 1.15) * diffuse;
                        }
                        else if (localLogLuma > highReference)
                        {
                            float highExcess = max(0.0, localLogLuma - highReference - 0.90);
                            totalEv -= min(highExcess * _LocalHighlightCompress * 0.50, 1.1) * diffuse;
                        }
                    }
                }

                if (_IndoorDarken > 0.001)
                {
                    float curLuma = dot(col * exp2(totalEv), float3(0.2126, 0.7152, 0.0722));
                    // Higher HDR threshold (0.18..0.75) ensures sunlit rooms with cut-away roofs still darken
                    // cleanly while genuine warm torch/fireplace pools stay bright and vivid.
                    float brightMask = isVanilla
                        ? smoothstep(0.22, 0.78, curLuma)
                        : smoothstep(0.18, 0.75, curLuma);
                    float darkenWeight = 1.0 - brightMask * saturate(_IndoorTorchPreserve);
                    totalEv -= _IndoorDarken * darkenWeight;
                }

                if (abs(totalEv) > 0.0001)
                    col *= exp2(totalEv);
                if (abs(_Temperature) > 0.0001 || abs(_Tint) > 0.0001)
                    col = ApplyWhiteBalance(col, _Temperature, _Tint);

                // Clean up residual cool cyan/blue tint strictly in deep shadows (e.g. _SkyTexture Fresnel sheen & fog)
                // without affecting pure green foliage, blue water/armor/spells, dusk skies, or warm torchlight.
                if (_ShadowTintNeutralize > 0.001)
                {
                    float sLuma = dot(col, float3(0.2126, 0.7152, 0.0722));
                    float shadowMask = isVanilla
                        ? (1.0 - smoothstep(0.015, 0.12, sLuma))
                        : (1.0 - smoothstep(0.008, 0.09, sLuma));
                    float blueExcess = max(0.0, col.b - col.r);
                    float coolExcess = min((col.g * 0.35 + col.b * 0.65) - col.r, blueExcess * 1.25);
                    float maxCh = max(col.r, max(col.g, col.b));
                    float coolRatio = saturate(coolExcess / max(maxCh, 1e-4));
                    float coolMask = smoothstep(0.06, 0.38, coolRatio);
                    float neutralize = saturate(_ShadowTintNeutralize * shadowMask * coolMask);
                    col = lerp(col, sLuma.xxx, neutralize);
                }

                // 2. HDR Tonemapping + Display-Space Grading (IEC sRGB consistent for both AgX & ACES)
                bool needPostGrade = (abs(_Contrast - 1.0) > 0.001) ||
                                     (abs(_Saturation - 1.0) > 0.001) ||
                                     (abs(_Gamma - 1.0) > 0.001) ||
                                     (_LutSize > 1.5 && _LutIntensity > 0.001);

                if (_Tonemapper == 1 || _Tonemapper == 2)
                {
                    float3 srgb = TonemapAgXEncoded(col, _Tonemapper == 2);
                    if (needPostGrade)
                    {
                        if (abs(_Contrast - 1.0) > 0.001)
                            srgb = ApplyContrast(srgb, _Contrast);
                        if (abs(_Saturation - 1.0) > 0.001)
                        {
                            float luma = dot(srgb, float3(0.2126, 0.7152, 0.0722));
                            srgb = saturate(lerp(luma.xxx, srgb, _Saturation));
                        }
                        if (abs(_Gamma - 1.0) > 0.001)
                            srgb = pow(max(srgb, 1e-6), 1.0 / max(_Gamma, 0.05));
                        if (_LutSize > 1.5 && _LutIntensity > 0.001)
                        {
                            float scale = (_LutSize - 1.0) / _LutSize;
                            float offset = 0.5 / _LutSize;
                            float3 domRange = max(_LutDomainMax.xyz - _LutDomainMin.xyz, 1e-5);
                            float3 lutIn = saturate((srgb - _LutDomainMin.xyz) / domRange);
                            float3 lutCol = tex3D(_LutTex, lutIn * scale + offset).rgb;
                            srgb = lerp(srgb, lutCol, _LutIntensity);
                        }
                    }
                    // Use exact IEC sRGB decode so near-blacks & 3D LUTs match FinalPass / sRGB backbuffer 1:1
                    col = SRGBToLinearCustom(srgb);
                }
                else
                {
                    if (_Tonemapper == 3)
                        col = TonemapACES(col);

                    if (needPostGrade)
                    {
                        float3 srgb = LinearToSRGBCustom(col);
                        if (abs(_Contrast - 1.0) > 0.001)
                            srgb = ApplyContrast(srgb, _Contrast);
                        if (abs(_Saturation - 1.0) > 0.001)
                        {
                            float luma = dot(srgb, float3(0.2126, 0.7152, 0.0722));
                            srgb = saturate(lerp(luma.xxx, srgb, _Saturation));
                        }
                        if (abs(_Gamma - 1.0) > 0.001)
                            srgb = pow(max(srgb, 1e-6), 1.0 / max(_Gamma, 0.05));
                        if (_LutSize > 1.5 && _LutIntensity > 0.001)
                        {
                            float scale = (_LutSize - 1.0) / _LutSize;
                            float offset = 0.5 / _LutSize;
                            float3 domRange = max(_LutDomainMax.xyz - _LutDomainMin.xyz, 1e-5);
                            float3 lutIn = saturate((srgb - _LutDomainMin.xyz) / domRange);
                            float3 lutCol = tex3D(_LutTex, lutIn * scale + offset).rgb;
                            srgb = lerp(srgb, lutCol, _LutIntensity);
                        }
                        col = SRGBToLinearCustom(srgb);
                    }
                }

                // Match the linear project's PPv2 Uber shader for FXAA (keepAlpha=false).
                float outAlpha = src.a;
                if (_TSCustomLut_WriteLumaInAlpha > 0.5)
                    outAlpha = dot(saturate(col), float3(0.2126729, 0.7151522, 0.0721750));

                return float4(col, outAlpha);
            }
            ENDCG
        }

        // Pass 1: Anti-aliased 9-tap Box Downsample to Log2 Luminance (eliminates 1440p/4K torch shimmer)
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragLogLuma
            #pragma target 3.0

            float4 _TSCustomLut_LumaStep;

            float4 fragLogLuma(v2f i) : SV_Target
            {
                float2 stepUv = _TSCustomLut_LumaStep.xy;
                float sumLuma = 0.0;
                [unroll]
                for (int y = -1; y <= 1; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 1; x++)
                    {
                        float3 c = clamp(tex2D(_MainTex, i.uv + float2(x, y) * stepUv).rgb, 0.0, 65504.0);
                        float l = dot(c, float3(0.2126, 0.7152, 0.0722));
                        if (l >= 0.0 && l <= 65504.0)
                            sumLuma += l;
                    }
                }
                float luma = sumLuma * (1.0 / 9.0);
                float logLuma = clamp(log2(max(luma, 1e-4)), -10.0, 6.0);
                return float4(logLuma, logLuma, logLuma, 1.0);
            }
            ENDCG
        }

        // Pass 2: Separable 9-tap Gaussian Blur (2D fallback when Compute is unavailable)
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragBlur
            #pragma target 3.0

            float4 _TSCustomLut_BlurDir;

            float4 fragBlur(v2f i) : SV_Target
            {
                float2 stepUv = _TSCustomLut_BlurDir.xy * _MainTex_TexelSize.xy;
                float sum = tex2D(_MainTex, i.uv).r * 0.227027;
                sum += (tex2D(_MainTex, i.uv + stepUv * 1.384615).r + tex2D(_MainTex, i.uv - stepUv * 1.384615).r) * 0.316216;
                sum += (tex2D(_MainTex, i.uv + stepUv * 3.230769).r + tex2D(_MainTex, i.uv - stepUv * 3.230769).r) * 0.070270;
                return float4(sum, sum, sum, 1.0);
            }
            ENDCG
        }

        // Pass 3: 1x1 Temporal Eye Adaptation Fallback (per-tap NaN guard + asymmetric Bright/Dark)
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragAdapt
            #pragma target 3.0

            sampler2D _TSCustomLut_PrevAdaptedTex;
            float _AdaptFactorBright;
            float _AdaptFactorDark;
            int _ForceSnap;

            float4 fragAdapt(v2f i) : SV_Target
            {
                float weightedSum = 0.0;
                float weightTotal = 0.0;
                float peakLuma = -10.0;

                for (int y = 0; y < 4; y++)
                {
                    for (int x = 0; x < 4; x++)
                    {
                        float2 uv = float2((x + 0.5) * 0.25, (y + 0.5) * 0.25);
                        float sampleVal = tex2D(_MainTex, uv).r;
                        if (!(sampleVal >= -12.0 && sampleVal <= 8.0))
                            continue;
                        float2 d = uv - 0.5;
                        float centerW = 1.0 - 0.65 * dot(d, d);
                        weightedSum += sampleVal * centerW;
                        weightTotal += centerW;
                        peakLuma = max(peakLuma, sampleVal);
                    }
                }
                float avg = (weightTotal > 1e-4)
                    ? lerp(weightedSum / weightTotal, peakLuma, 0.15)
                    : -2.35;
                if (!(avg >= -12.0 && avg <= 8.0))
                    avg = -2.35;

                float prev = tex2D(_TSCustomLut_PrevAdaptedTex, float2(0.5, 0.5)).r;
                bool prevValid = (prev >= -12.0 && prev <= 8.0);
                float adapted;
                if (_ForceSnap != 0 || !prevValid)
                {
                    adapted = avg;
                }
                else
                {
                    float factor = (avg > prev) ? _AdaptFactorBright : _AdaptFactorDark;
                    adapted = lerp(prev, avg, saturate(factor));
                }
                return float4(adapted, adapted, adapted, 1.0);
            }
            ENDCG
        }
    }
}

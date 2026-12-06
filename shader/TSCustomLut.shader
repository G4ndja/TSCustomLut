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

        // Pass 0: Main Color Grading + Local Exposure + Auto Exposure + HDR Tonemapping + 3D LUT
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            sampler3D _LutTex;
            sampler3D _BilateralGridTex;
            sampler2D _LocalLumaTex;
            sampler2D _AdaptedLumaTex;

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
            float _SplitPos;           // <0 = disabled, 0..1 = split X

            float _AutoExposureEnabled;
            float _AutoExposureMinEv;
            float _AutoExposureMaxEv;
            float _AutoExposureBias;
            float _LocalExposureEnabled;
            float _UseBilateralGrid;
            float _LocalShadowLift;
            float _LocalHighlightCompress;
            float _LocalDetail;
            float _IndoorDarken;
            float _IndoorTorchPreserve;

            float3 LinearToSRGBCustom(float3 c)
            {
                c = max(c, 0.0);
                float3 lo = c * 12.92;
                float3 hi = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
                return lerp(lo, hi, step(0.0031308, c));
            }

            float3 SRGBToLinearCustom(float3 c)
            {
                c = max(c, 0.0);
                float3 lo = c / 12.92;
                float3 hi = pow((c + 0.055) / 1.055, 2.4);
                return lerp(lo, hi, step(0.04045, c));
            }

            // --- AgX (Troy Sobotka / Blender 4.0) ---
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

            float3 TonemapAgX(float3 val, bool punchy)
            {
                val = max(val, 0.0);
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

                val = mul(agxMat, val);
                val = clamp(log2(max(val, 1e-6)), minEv, maxEv);
                val = (val - minEv) / (maxEv - minEv);
                val = AgXDefaultContrastApprox(val);

                if (punchy)
                {
                    // Apply power curve first, then compute luma for saturation boost
                    val = pow(max(val, 0.0), float3(1.35, 1.35, 1.35));
                    float luma = dot(val, float3(0.2126, 0.7152, 0.0722));
                    val = luma + 1.4 * (val - luma);
                }

                val = mul(agxMatInv, val);
                val = saturate(val);
                return pow(val, 2.2);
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
                color = max(color, 0.0);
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

            float3 ApplyWhiteBalance(float3 c, float temp, float tint)
            {
                float3 wb = max(float3(
                    1.0 + temp * 0.20 + tint * 0.08,
                    1.0 - tint * 0.14,
                    1.0 - temp * 0.20 + tint * 0.08
                ), 0.1);
                // Normalize by Rec.709 luminance so Temperature/Tint never shift exposure
                float wbLuma = dot(wb, float3(0.2126, 0.7152, 0.0722));
                wb /= max(wbLuma, 0.1);
                return max(c * wb, 0.0);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float4 src = tex2D(_MainTex, i.uv);
                float atmoDelta = _AtmosphereExposure - 1.0;

                if (_SplitPos >= 0.0)
                {
                    if (abs(i.uv.x - _SplitPos) < _MainTex_TexelSize.x * 1.25)
                        return float4(0.92, 0.96, 1.0, 1.0);
                    if (i.uv.x < _SplitPos)
                        return float4(max(src.rgb, 0.0) * exp2(atmoDelta), src.a);
                }

                float3 col = max(src.rgb, 0.0);

                // 1. Auto Exposure (Mood-Preserving Eye Adaptation) + Atmosphere Exposure + Local Exposure in Linear HDR
                // TaleSpire's Atmosphere Exposure defaults to 1.0; use (atmo - 1.0) so default 1.0 is neutral 0 EV
                // while lowering it below 1.0 still gives dark nights and pitch-black dungeons.
                float totalEv = _Exposure + atmoDelta;

                float adaptedLogLuma = -2.35;
                if (_AutoExposureEnabled > 0.5 || _LocalExposureEnabled > 0.5)
                {
                    adaptedLogLuma = tex2D(_AdaptedLumaTex, float2(0.5, 0.5)).r;
                    if (!(adaptedLogLuma >= -12.0 && adaptedLogLuma <= 8.0))
                        adaptedLogLuma = -2.35;
                }

                if (_AutoExposureEnabled > 0.5)
                {
                    // Calibrated photographic key (~0.195 linear => log2 = -2.35) for AgX / ACES Filmic
                    // with symmetric percentile histogram and 55% mood-preserving adaptation.
                    float targetKey = -2.35 + _AutoExposureBias;
                    float autoEv = clamp((targetKey - adaptedLogLuma) * 0.55, _AutoExposureMinEv, _AutoExposureMaxEv);
                    totalEv += autoEv;
                }

                if (_LocalExposureEnabled > 0.5)
                {
                    if (_UseBilateralGrid > 0.5)
                    {
                        // True 3D Bilateral Grid Local Exposure (UE5 Base/Detail decomposition — zero halos):
                        // .r = edge-preserving baseLogLuma, .g = wide spatialLogLuma around (uv.x, uv.y).
                        float pixLuma = dot(col, float3(0.2126, 0.7152, 0.0722));
                        float pixLogLuma = clamp(log2(max(pixLuma, 1e-4)), -10.0, 6.0);
                        float normZ = saturate((pixLogLuma + 10.0) * 0.0625);
                        float3 gridUv = float3(i.uv.x, i.uv.y, normZ * (15.0 / 16.0) + (0.5 / 16.0));
                        float2 gridSample = tex3D(_BilateralGridTex, gridUv).rg;
                        float baseLogLuma = (gridSample.r >= -12.0 && gridSample.r <= 8.0) ? gridSample.r : pixLogLuma;
                        float spatialLogLuma = (gridSample.g >= -12.0 && gridSample.g <= 8.0) ? gridSample.g : baseLogLuma;

                        float detailLogLuma = pixLogLuma - baseLogLuma;
                        float baseDiff = baseLogLuma - adaptedLogLuma;
                        float baseAdjust = 0.0;

                        if (baseDiff < 0.0)
                        {
                            // Lift crushed deep shadows using edge-preserving baseLogLuma (zero halos near torches)
                            float shadowExcess = max(0.0, -baseDiff - 0.35);
                            float blackProtect = smoothstep(-9.5, -5.2, baseLogLuma);
                            baseAdjust = clamp(shadowExcess * _LocalShadowLift * 0.65 * blackProtect, 0.0, 1.5);
                        }
                        else
                        {
                            // Highlight compression ONLY targets broad sunlit/overbright regions (high spatialLogLuma
                            // above +0.90 EV over scene median), while completely sparing localized bright sources
                            // like torches, fireplaces, lanterns, and magic (where baseLogLuma >> spatialLogLuma)!
                            float broadHighExcess = max(0.0, (spatialLogLuma - adaptedLogLuma) - 0.90);
                            float localLightSpike = max(0.0, baseLogLuma - spatialLogLuma);
                            float torchProtect = 1.0 - smoothstep(0.35, 1.40, localLightSpike);
                            float emissiveProtect = 1.0 - smoothstep(0.50, 2.20, pixLogLuma);
                            baseAdjust = -clamp(broadHighExcess * _LocalHighlightCompress * 0.55 * torchProtect * emissiveProtect, 0.0, 1.1);
                        }

                        // Apply contrast compression strictly to base layer; preserve or enhance high-frequency detail
                        float detailAdjust = clamp(detailLogLuma * (_LocalDetail - 1.0), -0.8, 0.8);
                        totalEv += clamp(baseAdjust + detailAdjust, -1.5, 1.8);
                    }
                    else
                    {
                        // 2D Gaussian fallback (when Compute Shaders are unavailable)
                        float localLogLuma = tex2D(_LocalLumaTex, i.uv).r;
                        float diff = localLogLuma - adaptedLogLuma;
                        if (diff < 0.0)
                        {
                            float shadowExcess = max(0.0, -diff - 0.35);
                            float blackProtect = smoothstep(-9.0, -4.8, localLogLuma);
                            totalEv += clamp(shadowExcess * _LocalShadowLift * 0.50 * blackProtect, 0.0, 1.15);
                        }
                        else
                        {
                            float highExcess = max(0.0, diff - 0.90);
                            totalEv -= clamp(highExcess * _LocalHighlightCompress * 0.50, 0.0, 1.1);
                        }
                    }
                }

                if (_IndoorDarken > 0.001)
                {
                    // Light-preserving ambient indoor darkening: cuts leaking sky ambient on unlit floors/walls
                    // while preserving warm fireplace/torch light pools and bright flames.
                    float curLuma = dot(col * exp2(totalEv), float3(0.2126, 0.7152, 0.0722));
                    float brightMask = smoothstep(0.05, 0.45, curLuma);
                    float darkenWeight = 1.0 - brightMask * saturate(_IndoorTorchPreserve);
                    totalEv -= _IndoorDarken * darkenWeight;
                }

                col *= exp2(totalEv);
                col = ApplyWhiteBalance(col, _Temperature, _Tint);

                // 2. HDR Tonemapping
                if (_Tonemapper == 1)
                    col = TonemapAgX(col, false);
                else if (_Tonemapper == 2)
                    col = TonemapAgX(col, true);
                else if (_Tonemapper == 3)
                    col = TonemapACES(col);

                // 3. Contrast, Saturation, Gamma
                float3 srgb = LinearToSRGBCustom(col);
                srgb = saturate((srgb - 0.5) * _Contrast + 0.5);
                float luma = dot(srgb, float3(0.2126, 0.7152, 0.0722));
                srgb = saturate(lerp(luma.xxx, srgb, _Saturation));
                srgb = pow(max(srgb, 0.0), 1.0 / max(_Gamma, 0.05));

                // 4. 3D LUT in sRGB space with Adobe .cube input DOMAIN_MIN/MAX mapping
                if (_LutSize > 1.5 && _LutIntensity > 0.001)
                {
                    float scale = (_LutSize - 1.0) / _LutSize;
                    float offset = 0.5 / _LutSize;
                    float3 domRange = max(_LutDomainMax.xyz - _LutDomainMin.xyz, 1e-5);
                    float3 lutIn = saturate((srgb - _LutDomainMin.xyz) / domRange);
                    float3 lutCoord = lutIn * scale + offset;
                    float3 lutCol = tex3D(_LutTex, lutCoord).rgb;
                    srgb = lerp(srgb, lutCol, _LutIntensity);
                }

                col = SRGBToLinearCustom(srgb);
                return float4(col, src.a);
            }
            ENDCG
        }

        // Pass 1: Downsample to Log2 Luminance
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragLogLuma
            #pragma target 3.0

            float4 fragLogLuma(v2f i) : SV_Target
            {
                float3 c = max(tex2D(_MainTex, i.uv).rgb, 0.0);
                float luma = dot(c, float3(0.2126, 0.7152, 0.0722));
                float logLuma = clamp(log2(max(luma, 1e-4)), -10.0, 6.0);
                return float4(logLuma, logLuma, logLuma, 1.0);
            }
            ENDCG
        }

        // Pass 2: Separable 9-tap Gaussian Blur
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragBlur
            #pragma target 3.0

            float4 _BlurDir;

            float4 fragBlur(v2f i) : SV_Target
            {
                float2 stepUv = _BlurDir.xy * _MainTex_TexelSize.xy;
                float sum = tex2D(_MainTex, i.uv).r * 0.227027;
                sum += (tex2D(_MainTex, i.uv + stepUv * 1.384615).r + tex2D(_MainTex, i.uv - stepUv * 1.384615).r) * 0.316216;
                sum += (tex2D(_MainTex, i.uv + stepUv * 3.230769).r + tex2D(_MainTex, i.uv - stepUv * 3.230769).r) * 0.070270;
                return float4(sum, sum, sum, 1.0);
            }
            ENDCG
        }

        // Pass 3: 1x1 Temporal Eye Adaptation (NaN/Inf safe)
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragAdapt
            #pragma target 3.0

            sampler2D _PrevAdaptedTex;
            float _AdaptFactor;

            float4 fragAdapt(v2f i) : SV_Target
            {
                // Center-weighted + slightly highlight-aware metering so fireplaces/torches in
                // cozy interiors keep Auto Exposure from over-brightening dark wood & rain.
                float weightedSum = 0.0;
                float weightTotal = 0.0;
                float peakLuma = -10.0;

                for (int y = 0; y < 4; y++)
                {
                    for (int x = 0; x < 4; x++)
                    {
                        float2 uv = float2((x + 0.5) * 0.25, (y + 0.5) * 0.25);
                        float sampleVal = tex2D(_MainTex, uv).r;
                        float2 d = uv - 0.5;
                        float centerW = 1.0 - 0.65 * dot(d, d);
                        weightedSum += sampleVal * centerW;
                        weightTotal += centerW;
                        peakLuma = max(peakLuma, sampleVal);
                    }
                }
                float avg = lerp(weightedSum / max(weightTotal, 1e-4), peakLuma, 0.15);
                if (!(avg >= -12.0 && avg <= 8.0))
                    avg = -2.35;

                float prev = tex2D(_PrevAdaptedTex, float2(0.5, 0.5)).r;
                bool prevValid = (prev >= -12.0 && prev <= 8.0);
                float adapted = (_AdaptFactor >= 0.999 || !prevValid)
                    ? avg
                    : lerp(prev, avg, saturate(_AdaptFactor));
                return float4(adapted, adapted, adapted, 1.0);
            }
            ENDCG
        }
    }
}

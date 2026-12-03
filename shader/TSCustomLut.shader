Shader "Hidden/TSCustomLut/ColorGrading"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _LutTex ("3D LUT", 3D) = "" {}
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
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

            sampler2D _MainTex;
            sampler3D _LutTex;

            int _Tonemapper;      // 0=None, 1=AgX Base, 2=AgX Punchy, 3=ACES Filmic, 4=Khronos PBR Neutral
            float _Exposure;      // EV stops
            float _Temperature;   // -1..1
            float _Tint;          // -1..1
            float _Contrast;      // 0.5..2.0
            float _Saturation;    // 0.0..2.0
            float _Gamma;         // 0.5..2.0
            float _LutSize;       // 0 = disabled, else e.g. 17, 32, 33, 64
            float _LutIntensity;  // 0..1
            float _SplitPos;      // <0 = disabled, 0..1 = split X

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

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
                    float luma = dot(val, float3(0.2126, 0.7152, 0.0722));
                    val = pow(max(val, 0.0), float3(1.35, 1.35, 1.35));
                    val = luma + 1.4 * (val - luma);
                }

                val = mul(agxMatInv, val);
                val = saturate(val);
                // AgX outputs encoded ~gamma 2.2; convert to linear for pipeline consistency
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

            // --- Khronos PBR Neutral ---
            float3 TonemapPBRNeutral(float3 color)
            {
                color = max(color, 0.0);
                const float startCompression = 0.8 - 0.04;
                const float desaturation = 0.15;

                float x = min(color.r, min(color.g, color.b));
                float offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
                color -= offset;

                float peak = max(color.r, max(color.g, color.b));
                if (peak < startCompression) return color;

                const float d = 1.0 - startCompression;
                float newPeak = 1.0 - d * d / (peak + d - startCompression);
                color *= newPeak / peak;

                float g = 1.0 - 1.0 / (desaturation * (peak - newPeak) + 1.0);
                return lerp(color, newPeak.xxx, g);
            }

            float3 ApplyWhiteBalance(float3 c, float temp, float tint)
            {
                float3 wb = float3(
                    1.0 + temp * 0.20 + tint * 0.08,
                    1.0 - tint * 0.14,
                    1.0 - temp * 0.20 + tint * 0.08
                );
                return max(c * max(wb, 0.1), 0.0);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float4 src = tex2D(_MainTex, i.uv);
                float3 raw = src.rgb;

                if (_SplitPos >= 0.0)
                {
                    if (abs(i.uv.x - _SplitPos) < 0.0012)
                        return float4(0.92, 0.96, 1.0, 1.0);
                    if (i.uv.x < _SplitPos)
                        return src;
                }

                float3 col = raw;

                // 1. Exposure & White Balance in Linear space
                col *= exp2(_Exposure);
                col = ApplyWhiteBalance(col, _Temperature, _Tint);

                // 2. HDR Tonemapping
                if (_Tonemapper == 1)
                    col = TonemapAgX(col, false);
                else if (_Tonemapper == 2)
                    col = TonemapAgX(col, true);
                else if (_Tonemapper == 3)
                    col = TonemapACES(col);
                else if (_Tonemapper == 4)
                    col = TonemapPBRNeutral(col);

                // 3. Contrast, Saturation, Gamma
                float3 srgb = LinearToSRGBCustom(col);
                srgb = saturate((srgb - 0.5) * _Contrast + 0.5);
                float luma = dot(srgb, float3(0.2126, 0.7152, 0.0722));
                srgb = saturate(lerp(luma.xxx, srgb, _Saturation));
                srgb = pow(max(srgb, 0.0), 1.0 / max(_Gamma, 0.05));

                // 4. 3D LUT in sRGB space
                if (_LutSize > 1.5 && _LutIntensity > 0.001)
                {
                    float scale = (_LutSize - 1.0) / _LutSize;
                    float offset = 0.5 / _LutSize;
                    float3 lutCoord = saturate(srgb) * scale + offset;
                    float3 lutCol = tex3D(_LutTex, lutCoord).rgb;
                    srgb = lerp(srgb, lutCol, _LutIntensity);
                }

                col = SRGBToLinearCustom(srgb);
                return float4(col, src.a);
            }
            ENDCG
        }
    }
}

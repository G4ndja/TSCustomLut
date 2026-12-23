Shader "Test/Flat"
{
    Properties { _Color ("Color", Vector) = (1, 1, 1, 1) }
    SubShader
    {
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Color;
            float4 vert(float4 p : POSITION) : SV_POSITION { return UnityObjectToClipPos(p); }
            float4 frag() : SV_Target { return float4(_Color.rgb, 1); }
            ENDCG
        }
    }
}

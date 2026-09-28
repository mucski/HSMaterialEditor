Shader "Custom/HS1Example/Matcap Rim"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _MatCap ("MatCap", 2D) = "gray" {}
        _MatCapStrength ("MatCap Strength", Range(0,2)) = 1
        _RimColor ("Rim Color", Color) = (1,1,1,1)
        _RimPower ("Rim Power", Range(0.5,8)) = 3
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile __ _RIM_ON
            #include "UnityCG.cginc"

            sampler2D _MainTex; float4 _MainTex_ST;
            sampler2D _MatCap;
            fixed4 _Color, _RimColor;
            half _MatCapStrength, _RimPower;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 capUV : TEXCOORD1;
                float3 viewNormal : TEXCOORD2;
                float3 viewDir : TEXCOORD3;
                UNITY_FOG_COORDS(4)
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = mul(UNITY_MATRIX_MVP, v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                float3 n = normalize(mul((float3x3)UNITY_MATRIX_IT_MV, v.normal));
                o.viewNormal = n;
                o.capUV = n.xy * 0.5 + 0.5;
                o.viewDir = normalize(-mul(UNITY_MATRIX_MV, v.vertex).xyz);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv) * _Color;
                fixed3 cap = tex2D(_MatCap, i.capUV).rgb;
                c.rgb *= lerp(fixed3(1,1,1), cap * 2, _MatCapStrength * 0.5);
            #ifdef _RIM_ON
                half rim = pow(1 - saturate(dot(normalize(i.viewNormal), normalize(i.viewDir))), _RimPower);
                c.rgb += _RimColor.rgb * rim;
            #endif
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
    FallBack "Diffuse"
}

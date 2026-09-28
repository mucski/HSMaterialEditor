Shader "Custom/HS1Example/Toon Ramp"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Ramp ("Ramp", 2D) = "white" {}
        _ShadowColor ("Shadow Tint", Color) = (0.72,0.68,0.8,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf ToonRamp fullforwardshadows
        #pragma target 3.0

        sampler2D _MainTex, _Ramp;
        fixed4 _Color, _ShadowColor;

        struct Input { float2 uv_MainTex; };

        half4 LightingToonRamp (SurfaceOutput s, half3 lightDir, half atten)
        {
            half d = (dot(s.Normal, lightDir) * 0.5 + 0.5) * atten;
            half ramp = tex2D(_Ramp, float2(d, 0.5)).r;
            half3 shade = lerp(_ShadowColor.rgb, half3(1,1,1), ramp);
            half4 c;
            c.rgb = s.Albedo * _LightColor0.rgb * shade;
            c.a = s.Alpha;
            return c;
        }

        void surf (Input IN, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Alpha = c.a;
        }
        ENDCG
    }
    FallBack "Diffuse"
}

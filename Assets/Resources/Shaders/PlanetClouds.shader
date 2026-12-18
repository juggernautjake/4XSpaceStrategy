// A world's cloud deck, LIT BY ITS STAR (2026-12-18), for PlanetAppearance.AddClouds.
//
// The deck used to be Sprites/Default: unlit, so the night side carried bright white cloud and the ball
// never had a real terminator. Here cloud is lit like ground: bright on the day side, warmed where the
// sun is low (the terminator), and nearly black at night. Thick cloud (high texture alpha) is a little
// brighter on top and its thin edges a little greyer, so the deck has body instead of being a decal.
//
// _Color: tint and overall opacity. SurfaceCamera fades the deck through _Color.a when landing, so it
// stays the property that controls opacity. _SunPos as in Planet/Atmosphere (w = 1 to use; w = 0 lights
// from a fixed angle for preview stages).
Shader "Planet/Clouds"
{
    Properties
    {
        _MainTex ("Cloud Map (alpha = cover)", 2D) = "white" {}
        _Color ("Tint & Opacity", Color) = (1, 1, 1, 1)
        _SunPos ("Sun Position (w = 1 to use)", Vector) = (0, 0, 0, 0)
        _Ambient ("Ambient", Range(0, 0.5)) = 0.04
        _TermColor ("Sunset Tint", Color) = (1, 0.55, 0.3, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-20" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "PlanetClouds"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                float4 _SunPos;
                float _Ambient;
                half4 _TermColor;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionHCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                float3 n = normalize(i.normalWS);
                float3 centre = TransformObjectToWorld(float3(0, 0, 0));
                float3 L = _SunPos.w > 0.5 ? normalize(_SunPos.xyz - centre) : normalize(float3(0.4, 0.5, -0.75));
                float nl = dot(n, L);
                // Cloud tops scatter a little past the terminator.
                float day = smoothstep(-0.12, 0.35, nl);
                float low = exp(-nl * nl * 22.0) * step(-0.12, nl);
                half3 tint = lerp(half3(1, 1, 1), _TermColor.rgb, saturate(low * 0.8));
                float body = lerp(0.72, 1.05, saturate(c.a * 1.4));          // thick decks brighter on top
                half3 col = _Color.rgb * c.rgb * tint * (body * day * 1.05 + _Ambient);
                // Facing the camera edge-on, a deck thickens (more cloud along the line of sight).
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                float grazing = 1 + pow(1 - saturate(dot(n, V)), 3) * 0.6;
                return half4(col, saturate(c.a * grazing) * _Color.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

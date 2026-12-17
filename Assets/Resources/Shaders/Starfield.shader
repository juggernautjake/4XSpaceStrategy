// The background star field as ONE MESH per layer (2026-12-17, stage 12 — SpaceBackground).
//
// The sky used to be 90 separate twinkling quads, each with its own material and its own Update writing
// a colour every frame. This draws hundreds of stars in one draw call: the mesh holds one small quad per
// star (corners already laid out in the layer's own plane, which faces the camera), and the twinkle is
// done here from per-star data instead of on the CPU.
//
//   vertex colour     the star's tint, alpha = its brightness
//   TEXCOORD0 (uv)    the quad corner, -1..1, for a soft round dot
//   TEXCOORD1 (xy)    x = twinkle phase, y = twinkle speed
//
// _Twinkle 0 = steady (cheap look), 1 = full pulse. _Dim = the backdrop dimming as the galaxy views fade
// in (SpaceBackground.ApplyDim). Additive. Time is _SpaceTime (unscaled, set by GraphicsRuntime).
Shader "Space/Starfield"
{
    Properties
    {
        [HideInInspector] _MainTex ("Unused", 2D) = "white" {}
        _Dim ("Dim", Range(0, 1)) = 1
        _Twinkle ("Twinkle", Range(0, 1)) = 1
        _Gain ("Brightness", Range(0, 4)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Starfield"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 tw : TEXCOORD1;
                half4 color : COLOR;
            };
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _Dim;
                float _Twinkle;
                float _Gain;
            CBUFFER_END
            float _SpaceTime;

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionHCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                float pulse = 0.5 + 0.5 * sin(_SpaceTime * v.tw.y + v.tw.x);
                float k = lerp(1.0, 0.55 + 0.45 * pulse, _Twinkle);
                o.color = v.color;
                o.color.a *= k * _Dim * _Gain;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r = length(i.uv);
                float a = saturate(1.0 - r);
                a *= a;
                return half4(i.color.rgb, saturate(a * i.color.a));
            }
            ENDHLSL
        }
    }
    Fallback Off
}

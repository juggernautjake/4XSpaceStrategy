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
// _Twinkle 0 = steady (cheap look), 1 = full (gentle, irregular) twinkle. Each star is a crisp core
// with a short soft halo; its blackbody tint lives mostly in the halo (2026-12-18).
// _Dim = the backdrop dimming as the galaxy views fade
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
                // Twinkle (2026-12-18): two incommensurate slow waves multiplied, so a star mostly sits
                // steady and only now and then dips — no regular pulsing, and a shallow depth (at most
                // ~30%) so the sky never shimmers. Bright stars twinkle less than faint ones.
                float ph = v.tw.x, sp = v.tw.y * 0.6;   // the mesh stores 1..3.4 rad/s; slower reads calmer
                float w1 = 0.5 + 0.5 * sin(_SpaceTime * sp + ph);
                float w2 = 0.5 + 0.5 * sin(_SpaceTime * sp * 0.37 + ph * 2.3 + 1.7);
                float dip = w1 * w2;
                float depth = lerp(0.32, 0.14, saturate(v.color.a));
                float k = lerp(1.0, 1.0 - depth * dip, _Twinkle);
                o.color = v.color;
                o.color.a *= k * _Dim * _Gain;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // A crisp core plus a short soft halo: reads as a point of light, not a fuzzy disc.
                // The core runs a little whiter than the halo (a hot point seen through its own glow),
                // so the temperature colour lives in the halo and the sky keeps its subtle tints.
                float r2 = dot(i.uv, i.uv);
                if (r2 >= 1.0) return half4(0, 0, 0, 0);
                float core = exp(-r2 * 14.0);
                float halo = (1.0 - sqrt(r2));
                halo = halo * halo * halo * 0.45;
                float a = core + halo;
                half3 tint = i.color.rgb;
                half lum = dot(tint, half3(0.2126, 0.7152, 0.0722));
                tint = max(0.0, lerp(lum.xxx, tint, 1.2));
                half3 rgb = lerp(tint, max(tint, (half3)0.92), (half)(core * 0.35));
                return half4(rgb, saturate(a * i.color.a));
            }
            ENDHLSL
        }
    }
    Fallback Off
}

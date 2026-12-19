// BATTLEFIELD UNDERWATER EFFECTS (2026-12-18, docs/battle-theatres.md §5, stage A3).
//
// Jacob: "...and maybe even under water battles". Design §5: "god rays from the surface; drifting
// particles (marine snow); bubbles from units and vents ... vents with shimmering plumes". One small
// additive shader for all four, chosen by _Mode (a material constant, so the branch is uniform):
//   0  LIGHT SHAFT  a crossed quad hanging from the sea level (uv.y 0 at the top, 1 at the bottom),
//                   slanted along the refracted sun in the vertex shader (_RayDir.xz metres sideways per
//                   metre down), fading downward, at its edges, when seen edge-on, and with horizontal
//                   distance from the camera (_RayDir.w), flickering slowly (vertex alpha = its phase).
//   1  SPECK        a soft round dot (particles: marine snow).
//   2  BUBBLE       a bright rim and a highlight (particles).
//   3  PLUME        vent shimmer: noise streaming upward, fading with height (uv.y 0 at the mouth).
// Fog fades everything to black (it is light added on top of the murk). Colour = _Color * vertex colour.
Shader "Battlefield/UnderwaterFx"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1, 1, 1, 1)
        _Mode ("Mode (0 ray, 1 speck, 2 bubble, 3 plume)", Float) = 0
        _RayDir ("Ray shear xz, fade distance w", Vector) = (0, 0, 0, 70)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "UnderwaterFx"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Mode;
                float4 _RayDir;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float fog : TEXCOORD3;
            };

            float Hash2(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash2(i), b = Hash2(i + float2(1, 0)), c = Hash2(i + float2(0, 1)), d = Hash2(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wpos = TransformObjectToWorld(v.positionOS.xyz);
                if (_Mode < 0.5)
                    wpos.xz += _RayDir.xz * max(-v.positionOS.y, 0.0);
                o.positionWS = wpos;
                o.positionCS = TransformWorldToHClip(wpos);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                o.color = v.color;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _Time.y;
                float a = 0.0;
                float3 tint = 1.0;
                if (_Mode < 0.5)
                {
                    float edge = sin(saturate(i.uv.x) * 3.14159);
                    float down = pow(saturate(1.0 - i.uv.y), 1.6);
                    float3 vdir = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                    float face = abs(dot(normalize(i.normalWS), vdir));
                    float2 dxz = i.positionWS.xz - _WorldSpaceCameraPos.xz;
                    float far = saturate(1.0 - length(dxz) / max(_RayDir.w, 1.0));
                    float flick = 0.55 + 0.45 * sin(t * 0.6 + i.color.a * 40.0) * sin(t * 0.37 + i.color.a * 17.0);
                    float streak = 0.7 + 0.3 * ValueNoise(float2(i.uv.x * 6.0 + i.color.a * 13.0, t * 0.2));
                    a = edge * edge * down * face * far * far * flick * streak;
                    tint = 1.0;
                }
                else if (_Mode < 1.5)
                {
                    float r = length(i.uv - 0.5) * 2.0;
                    a = saturate(1.0 - r);
                    a *= a;
                }
                else if (_Mode < 2.5)
                {
                    float r = length(i.uv - 0.5) * 2.0;
                    float rim = smoothstep(0.55, 0.85, r) * (1.0 - smoothstep(0.85, 1.0, r));
                    float hi = saturate(1.0 - length(i.uv - float2(0.36, 0.64)) * 7.0);
                    a = rim * 0.8 + hi + 0.08 * (1.0 - smoothstep(0.8, 1.0, r));
                }
                else
                {
                    float edge = sin(saturate(i.uv.x) * 3.14159);
                    float n = ValueNoise(float2(i.uv.x * 3.0, i.uv.y * 5.0 - t * 1.6)) * 0.6
                            + ValueNoise(float2(i.uv.x * 7.0 + 3.0, i.uv.y * 11.0 - t * 2.9)) * 0.4;
                    a = edge * edge * pow(saturate(1.0 - i.uv.y), 1.3) * smoothstep(0.35, 0.85, n);
                    tint = lerp(float3(1.0, 0.75, 0.5), float3(0.7, 0.7, 0.7), saturate(i.uv.y * 1.5));
                }
                float3 c = _Color.rgb * i.color.rgb * tint;
                float alpha = saturate(a * _Color.a * (_Mode < 0.5 ? 1.0 : i.color.a));
                c = MixFogColor(c, half3(0, 0, 0), i.fog);
                return half4(c, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}

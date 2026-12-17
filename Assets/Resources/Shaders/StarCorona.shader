// A camera-facing glow QUAD with a living edge (2026-12-17, stage 4 — StarLod / BlackHoleLod).
//
// The quad's UV is mapped to a disc: r = 0 at the centre, 1 at the quad's edge. _Limb is the radius of
// the body inside it (the star's surface, or a black hole's photon ring) in the same units.
//
//   Corona mode (_Ring = 0): nothing inside the limb (the star covers it), and outside a falloff whose
//   brightness varies with ANGLE — coronal streamers — slowly turning and flickering. _Streamers 0 gives
//   a smooth glow (shaderComplexity Simple), 1 the full streamers.
//   Ring mode (_Ring = 1): a black hole's lensed glow — a thin hot band at the limb with a swirl moving
//   round it, and a wide dim skirt; nothing inside (the horizon is black there).
//
// Additive (SrcAlpha One) like FX/Additive, HDR so it blooms. _Fade is the LOD cross-fade.
// Time is _SpaceTime (unscaled, set globally by GraphicsRuntime).
Shader "Space/Corona"
{
    Properties
    {
        [HideInInspector] _MainTex ("Unused", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1, 0.85, 0.6, 1)
        _Limb ("Limb Radius (0..1 of the quad)", Range(0.01, 0.95)) = 0.42
        _Falloff ("Falloff Power", Range(0.5, 6)) = 2.2
        _Streamers ("Streamers", Range(0, 1)) = 1
        _Speed ("Speed", Range(0, 2)) = 0.08
        _Ring ("Ring Mode", Range(0, 1)) = 0
        _Fade ("LOD Fade", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "SpaceCorona"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionHCS : SV_POSITION; float2 uv : TEXCOORD0; };

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                float _Limb;
                float _Falloff;
                float _Streamers;
                float _Speed;
                float _Ring;
                float _Fade;
            CBUFFER_END
            float _SpaceTime;

            float Hash3(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float Noise3(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash3(i + float3(0, 0, 0)), Hash3(i + float3(1, 0, 0)), f.x),
                                 lerp(Hash3(i + float3(0, 1, 0)), Hash3(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(Hash3(i + float3(0, 0, 1)), Hash3(i + float3(1, 0, 1)), f.x),
                                 lerp(Hash3(i + float3(0, 1, 1)), Hash3(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionHCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = (i.uv - 0.5) * 2.0;
                float r = length(p);
                if (r >= 1.0) return half4(0, 0, 0, 0);

                float t = _SpaceTime * _Speed;
                float2 dir = r > 1e-4 ? p / r : float2(1, 0);
                float span = max(1e-3, 1.0 - _Limb);
                float x = saturate((r - _Limb) / span);          // 0 at the limb, 1 at the quad edge
                float outside = step(_Limb, r);
                float a;

                if (_Ring < 0.5)
                {
                    // Smooth glow, fading to exactly nothing at the quad's edge.
                    float glow = pow(1.0 - x, _Falloff) * (1.0 - smoothstep(0.85, 1.0, r));
                    // Streamers: noise sampled round a circle, so it varies with angle only (plus time).
                    float s1 = Noise3(float3(dir * 3.0, t));
                    float s2 = Noise3(float3(dir * 7.0 + 11.0, t * 1.7));
                    float streak = 0.35 + 1.3 * (s1 * 0.65 + s2 * 0.35);
                    // Streamers reach further out than the base glow: stretch them by angle strength.
                    float reach = pow(1.0 - x, _Falloff * lerp(1.0, 0.55, saturate(streak - 0.6)));
                    glow = lerp(glow, reach * streak, _Streamers) * (1.0 - smoothstep(0.85, 1.0, r));
                    a = glow * outside;
                }
                else
                {
                    // Photon band at the limb, a swirl travelling round it, and a wide dim skirt.
                    float d = (r - _Limb) / max(1e-3, _Limb * 0.18);
                    float band = exp(-d * d);
                    float ang = atan2(p.y, p.x);
                    float swirl = Noise3(float3(cos(ang + t * 3.0) * 2.5, sin(ang + t * 3.0) * 2.5, t));
                    float skirt = pow(1.0 - x, _Falloff) * 0.35 * outside * (1.0 - smoothstep(0.85, 1.0, r));
                    a = band * lerp(1.0, 0.55 + 0.9 * swirl, _Streamers) + skirt;
                    a *= smoothstep(_Limb * 0.8, _Limb, r);      // dark inside: the horizon
                }

                return half4(_Color.rgb, saturate(a * _Color.a * _Fade));
            }
            ENDHLSL
        }
    }
    Fallback Off
}

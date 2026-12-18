// ASTEROID ROCK (2026-12-18) — the lit rock material of ring and belt debris (DebrisRenderer).
//
// Drawn GPU-instanced (Graphics.RenderMeshInstanced, one draw per mesh variant per zone), so every
// per-rock difference comes from what an instance already has: its matrix. The rock's centre is taken
// back into its ZONE's frame (_ZoneInv, set per zone through the property block) where rocks never
// move, and hashed there: a stable per-rock colour, type and pattern, even while the ring turns and the
// rock tumbles.
//
// LOOK
//   palette   dark carbonaceous / basalt greys, rusty iron-brown, pale silicate, and pale ICE for rocks
//             past the frost line or in icy rings (_Ice 0..1, from DebrisRenderer), tinted by the
//             zone's colour (_BaseColor) so the rocks match the ring texture seen from afar.
//   detail    object-space value-noise fBm (sticks to the rock as it tumbles): mottling, a rusty
//             second hue, dark crater speckle, and a derivative bump (no normal map, no UVs).
//   mesh      vertex colour from AsteroidMesh: r = crater cavity (darker), g = rims (fresh, brighter),
//             b = low-frequency mottling.
//   light     the system's star (_SunPos, w = 1; the same convention as Planet/Surface and the ring),
//             URP's main light as fill (or as the key when there is no star), ambient, and a rim light so
//             a rock on its night side still reads against black space.
//
// Passes: UniversalForward (+ DepthOnly so depth-prepass effects see the rocks). No shadow caster:
// DebrisRenderer draws with shadows off.
Shader "Debris/AsteroidRock"
{
    Properties
    {
        [MainColor] _BaseColor ("Zone Tint", Color) = (0.55, 0.51, 0.47, 1)
        _Ice ("Ice (0 rock .. 1 icy)", Range(0, 1)) = 0
        _SunPos ("Sun Position (w = 1 to use)", Vector) = (0, 0, 0, 0)
        _SunStrength ("Sun Strength", Range(0, 3)) = 1.35
        _Ambient ("Ambient", Range(0, 1)) = 0.07
        _RimStrength ("Rim Light", Range(0, 2)) = 0.45
        _DetailScale ("Detail Scale", Float) = 2.6
        _Bump ("Bump", Range(0, 2)) = 0.7
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float _Ice;
            float4 _SunPos;
            float _SunStrength;
            float _Ambient;
            float _RimStrength;
            float _DetailScale;
            float _Bump;
            float4x4 _ZoneInv;   // world -> zone-local (property block, per zone draw)
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "AsteroidRock"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 posOS : TEXCOORD2;
                float4 vcol : TEXCOORD3;
                float4 rnd : TEXCOORD4;      // xyz = per-rock randoms 0..1, w = rock scale (world units)
            };

            float Hash13(float3 p3)
            {
                p3 = frac(p3 * 0.1031);
                p3 += dot(p3, p3.zyx + 31.32);
                return frac((p3.x + p3.y) * p3.z);
            }

            float VNoise(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash13(i);
                float b = Hash13(i + float3(1, 0, 0));
                float c = Hash13(i + float3(0, 1, 0));
                float d = Hash13(i + float3(1, 1, 0));
                float e = Hash13(i + float3(0, 0, 1));
                float g = Hash13(i + float3(1, 0, 1));
                float h = Hash13(i + float3(0, 1, 1));
                float k = Hash13(i + float3(1, 1, 1));
                return lerp(lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y),
                            lerp(lerp(e, g, f.x), lerp(h, k, f.x), f.y), f.z);
            }

            float Fbm(float3 p)
            {
                float s = 0.0, amp = 0.5;
                [unroll] for (int o = 0; o < 4; o++)
                {
                    s += amp * VNoise(p);
                    p = p * 2.03 + float3(1.7, 9.2, 4.3);
                    amp *= 0.5;
                }
                return s / 0.9375;
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                float4x4 m = GetObjectToWorldMatrix();
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionHCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.posOS = v.positionOS.xyz;
                o.vcol = v.color;

                // Per-rock randoms: the instance centre in its zone's frame (still there while the zone
                // turns and the rock tumbles), folded through three skewed planes. Rocks sit ~0.5+ units
                // apart, so neighbours land many cycles apart; float error at a few hundred units moves a
                // value by ~1e-4, which nobody can see.
                float3 cWS = float3(m._m03, m._m13, m._m23);
                float3 lp = mul(_ZoneInv, float4(cWS, 1.0)).xyz;
                o.rnd.x = frac(dot(lp, float3(3.713, 5.931, 2.297)) + 0.13);
                o.rnd.y = frac(dot(lp, float3(4.977, 1.833, 6.613)) + 0.41);
                o.rnd.z = frac(dot(lp, float3(2.171, 6.437, 5.119)) + 0.77);
                o.rnd.w = length(float3(m._m00, m._m10, m._m20));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 rnd = i.rnd.xyz;
                float scale = max(i.rnd.w, 1e-4);

                // ---- detail fields, in the rock's own space (they tumble with it) ----
                float3 p = i.posOS * _DetailScale + rnd * 37.0;
                float f = Fbm(p);
                float f2 = Fbm(p * 0.6 + 11.0);
                float spk = VNoise(p * 4.5);
                // Speckle only where a pit is several pixels: fade it as it shrinks below the pixel.
                float fw = length(fwidth(p * 4.5));
                float spkAA = saturate(1.6 - fw);
                float pits = smoothstep(0.7, 0.86, spk) * spkAA;

                // ---- derivative bump (Mikkelsen surface gradient), height in world units ----
                float3 n = normalize(i.normalWS);
                float hgt = (f * 0.8 - pits * 0.5) * scale * 0.06 * _Bump;
                float3 dpdx = ddx(i.positionWS), dpdy = ddy(i.positionWS);
                float dhdx = ddx(hgt), dhdy = ddy(hgt);
                float3 r1 = cross(dpdy, n), r2 = cross(n, dpdx);
                float det = dot(dpdx, r1);
                if (abs(det) > 1e-12)
                {
                    float3 surfGrad = sign(det) * (dhdx * r1 + dhdy * r2);
                    n = normalize(abs(det) * n - surfGrad);
                }

                // ---- palette ----
                const float3 carbon   = float3(0.085, 0.080, 0.075);
                const float3 basalt   = float3(0.205, 0.195, 0.185);
                const float3 iron     = float3(0.345, 0.215, 0.130);
                const float3 silicate = float3(0.430, 0.385, 0.330);
                const float3 ice      = float3(0.780, 0.830, 0.900);
                float3 col = lerp(carbon, basalt, smoothstep(0.08, 0.6, rnd.x));
                col = lerp(col, iron, step(0.74, rnd.y) * 0.85);
                col = lerp(col, silicate, step(0.9, rnd.x) * 0.7);
                float iceAmt = saturate(_Ice * 1.35 - rnd.z * 0.45);
                col = lerp(col, ice * (0.85 + 0.15 * f), iceAmt);
                // The zone's colour (the ring as seen from afar), half strength, around neutral.
                col *= lerp(float3(1, 1, 1), _BaseColor.rgb * 1.8, 0.45);
                col *= 0.8 + 0.4 * rnd.z;

                // ---- surface detail ----
                col *= 0.72 + 0.56 * f;                                   // mottling
                col *= 0.85 + 0.3 * i.vcol.b;                             // big patches (mesh)
                col = lerp(col, col * float3(1.3, 0.95, 0.72), smoothstep(0.55, 0.78, f2) * 0.55 * (1.0 - iceAmt));
                col *= 1.0 - 0.45 * i.vcol.r;                             // crater floors
                col *= 1.0 + 0.3 * i.vcol.g;                              // fresh rims
                col *= 1.0 - 0.4 * pits;                                  // speckle

                // ---- light ----
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                Light ml = GetMainLight();
                float3 L = ml.direction;
                float key;
                if (_SunPos.w > 0.5)
                {
                    L = normalize(_SunPos.xyz - i.positionWS);
                    key = _SunStrength;
                }
                else key = 0.95;
                float ndl = dot(n, L);
                float diff = saturate(ndl) * key;
                float3 H = normalize(L + V);
                float spec = pow(saturate(dot(n, H)), lerp(18.0, 60.0, iceAmt)) * lerp(0.035, 0.45, iceAmt) * key * step(0.0, ndl);
                float fill = (_SunPos.w > 0.5) ? saturate(dot(n, ml.direction)) * 0.16 * dot(ml.color, float3(0.3, 0.5, 0.2)) : 0.0;

                float fres = pow(1.0 - saturate(dot(n, V)), 3.0);
                float sunSide = saturate(ndl * 0.5 + 0.5);
                float3 rimCol = lerp(float3(0.30, 0.36, 0.48), float3(0.85, 0.78, 0.68), sunSide);
                float3 rim = rimCol * fres * _RimStrength * (0.35 + 0.65 * sunSide);

                float3 lit = col * (_Ambient + diff + fill) + spec + rim * (0.4 + col * 1.5);
                return half4(lit, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            #pragma multi_compile_instancing

            struct AttributesD
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct VaryingsD { float4 positionHCS : SV_POSITION; };

            VaryingsD vertDepth(AttributesD v)
            {
                VaryingsD o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.positionHCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half fragDepth(VaryingsD i) : SV_Target { return i.positionHCS.z; }
            ENDHLSL
        }
    }
    FallBack Off
}

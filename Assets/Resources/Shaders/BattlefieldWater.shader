// BATTLEFIELD WATER (2026-12-18, docs/ground-warfare-design.md §3.2, stage G3; reworked the same day,
// Jacob: "Please really work on how water is rendered at every level of play").
//
// MOVING OCEAN (2026-12-18, docs/battle-theatres.md §5, A3; Jacob: "Work on under water plans and the
// movement of the waves and the ocean"). The sea is no longer a flat sheet with waves painted into its
// normals: it is ONE camera-following grid (BattlefieldOcean: dense under the camera, coarser with
// distance, clipped to the water by the ocean texture) whose vertices really move: eight Gerstner waves
// (swell from the world's prevailing wind, wind chop) plus a shore swell that shoals, steepens and breaks,
// and a swash that runs up the beach and drains back. The wave maths is BattlefieldOcean.hlsl, shared
// with the terrain (wet sand) and mirrored in C# (BattlefieldOcean.HeightAt) for things that float.
//   NORMALS   the analytic Gerstner normal per vertex, plus the old drifting gradient-noise detail per
//             pixel (fading with distance: 1 / (1 + d / 140), so far water stays a calm sheen).
//   COLOUR    absorption by depth: clear turquoise over the bed in the shallows, deep navy far out.
//   SKY       Fresnel reflection of the fog/sky colour (black on an airless world).
//   SUN       a GGX-like glint that sparkles on the facets; light glowing through thin crests toward the
//             sun (subsurface).
//   FOAM      whitecaps where the surface folds (Jacobian, only in rough seas), streaks drawn out along
//             the wind on the crests of a storm sea, breaker lines that run in with the shore swell and
//             leave a fading wash behind, and lace on the thin leading edge of the swash.
// Transparent, no shadow casting; receives the main light's shadow on the glint.
//
// FROM BELOW (2026-12-18, docs/battle-theatres.md §5, A3; Jacob: "...and maybe even under water
// battles"). A second pass ("Underside", Cull Front) draws the same moving sheet's back faces, which only
// a camera under the water sees: the ceiling heaves with the same waves. Rays from the eye are refracted
// out through the surface (Snell, n = 1.333): inside SNELL'S WINDOW (about 49° round straight up) they
// reach the sky, brightest toward the sun's blurred disc and at the window's rim; outside it they are
// totally reflected and show the dark water below. Fog (the sea colour, set by BattlefieldUnderwater)
// closes it off with distance.
Shader "Battlefield/Water"
{
    Properties
    {
        _ShallowColor ("Shallow", Color) = (0.20, 0.62, 0.62, 0.35)
        _DeepColor ("Deep", Color) = (0.02, 0.10, 0.22, 0.95)
        _Glint ("Sun glint", Range(0, 8)) = 3.0
        _WaveScale ("Detail wave scale (1/m)", Float) = 0.09
        _WaveStrength ("Detail wave strength", Range(0, 1)) = 0.22
        _WaveSpeed ("Detail wave speed", Float) = 1.0
        _Foam ("Foam", Range(0, 1)) = 0.6
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "BattlefieldOcean.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                float _Glint;
                float _WaveScale;
                float _WaveStrength;
                float _WaveSpeed;
                float _Foam;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float fog : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float4 wave : TEXCOORD3;     // jacobian, crest (m), breaker, shore phase
                float2 still : TEXCOORD4;    // the still point's xz (foam and detail stay put on the water)
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wp = TransformObjectToWorld(v.positionOS.xyz);
                float2 rel = wp.xz - _OceanGrid.xy;
                float spacing = _OceanGrid.z + _OceanGrid.w * max(abs(rel.x), abs(rel.y));
                OceanSurf s = OceanEvaluate(wp.xz, _OceanTime, spacing);
                o.positionWS = float3(wp.x + s.disp.x, _OceanShore.w + s.baseY + s.disp.y, wp.z + s.disp.z);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = s.normal;
                o.wave = float4(s.jacobian, s.crest, s.breaker, s.phase);
                o.still = wp.xz;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // Gradient noise with its analytic derivative (value in x, d/dx d/dy in yz).
            float2 Hash2(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return -1.0 + 2.0 * frac(sin(p) * 43758.5453);
            }
            float3 GradNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
                float2 du = 30.0 * f * f * (f * (f - 2.0) + 1.0);
                float2 ga = Hash2(i), gb = Hash2(i + float2(1, 0)), gc = Hash2(i + float2(0, 1)), gd = Hash2(i + float2(1, 1));
                float va = dot(ga, f), vb = dot(gb, f - float2(1, 0)), vc = dot(gc, f - float2(0, 1)), vd = dot(gd, f - float2(1, 1));
                float v = va + u.x * (vb - va) + u.y * (vc - va) + u.x * u.y * (va - vb - vc + vd);
                float2 d = ga + u.x * (gb - ga) + u.y * (gc - ga) + u.x * u.y * (ga - gb - gc + gd)
                         + du * (u.yx * (va - vb - vc + vd) + float2(vb, vc) - va);
                return float3(v, d);
            }

            // Fine wave slope detail: four octaves, each drifting its own way and turned so no axis lines up.
            float2 WaveSlope(float2 p, float t)
            {
                float2 s = 0;
                float amp = 1.0, freq = _WaveScale;
                float2 dir = float2(0.8, 0.6);
                [unroll] for (int k = 0; k < 4; k++)
                {
                    float2x2 rot = float2x2(dir.x, -dir.y, dir.y, dir.x);
                    float2 q = mul(rot, p) * freq + dir * t * _WaveSpeed * (0.35 + 0.25 * k);
                    float3 n = GradNoise(q);
                    s += mul(n.yz, rot) * amp;          // back to world axes
                    amp *= 0.55; freq *= 2.1;
                    dir = float2(dir.x * 0.6 - dir.y * 0.8, dir.x * 0.8 + dir.y * 0.6);
                }
                return s;
            }

            // The per-pixel normal: the moving surface's own, tilted by the fine detail.
            float3 SurfaceNormal(Varyings i, float calm, float nearK, out float2 slope)
            {
                float camDist = distance(_WorldSpaceCameraPos.xyz, i.positionWS);
                float near = 1.0 / (1.0 + camDist / nearK);
                float storm = lerp(0.6, 1.3, _OceanState.x);
                slope = WaveSlope(i.still, _OceanTime) * _WaveStrength * calm * near * storm;
                float3 n = normalize(i.normalWS);
                return normalize(n + float3(-slope.x, 0.0, -slope.y));
            }

        ENDHLSL

        Pass
        {
            Name "Water"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            half4 frag(Varyings i) : SV_Target
            {
                float t = _OceanTime;
                float4 s = OceanSample(i.still);
                clip(s.a - 0.05);                                  // only over water
                float open = saturate((s.a - 0.1) / 0.9);
                float depth = saturate(s.g / 7.0);
                float calm = lerp(0.35, 1.0, smoothstep(0.0, 0.35, depth));   // shallows are calmer
                float2 slope;
                float3 n = SurfaceNormal(i, calm, 140.0, slope);

                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                float4 sc = TransformWorldToShadowCoord(i.positionWS);
                Light light = GetMainLight(sc);
                float shadow = light.shadowAttenuation;
                float3 L = light.direction;
                float sunUp = saturate(L.y * 4.0 + 0.2);

                // Body colour by depth (absorption), lit by the sun and sky.
                float3 ambient = SampleSH(float3(0, 1, 0));
                float3 body = lerp(_ShallowColor.rgb, _DeepColor.rgb, depth);
                float ndl = saturate(dot(n, L));
                float3 lit = body * (light.color * (0.25 + 0.5 * ndl) * shadow * sunUp + ambient * 1.1);

                // Subsurface: light glowing through thin crests when looking toward the sun.
                float crest = saturate(i.wave.y / (_OceanShore.y * 2.0 + 0.25) * 0.5 + 0.35);
                float toward = pow(saturate(dot(-v, L) * 0.7 + 0.3), 4.0);
                float thin = saturate(1.0 - n.y * 0.85 + 0.25);
                lit += _ShallowColor.rgb * light.color * toward * crest * thin * 0.9 * sunUp * lerp(0.6, 1.0, shadow);

                // Sky reflection, Fresnel (Schlick, water F0 = 0.02).
                float nv = saturate(dot(n, v));
                float fres = 0.02 + 0.98 * pow(1.0 - nv, 5.0);
                float3 R = reflect(-v, n);
                R.y = abs(R.y);                                    // never reflect the ground below the horizon
                // The sky it reflects: the scene's fog/sky colour (black on an airless world), brighter
                // toward the zenith; the reflection probe is the space backdrop here, so it isn't used.
                float3 sky = lerp(unity_FogColor.rgb, ambient * 1.3, saturate(R.y * 1.5)) * 0.9;

                // Sun glint: tight specular that sparkles on facets.
                float3 h = normalize(L + v);
                float nh = saturate(dot(n, h));
                float spec = (pow(nh, 600.0) * 6.0 + pow(nh, 90.0) * 0.5) * _Glint * shadow * sunUp;

                // ---- foam ----
                float fn = GradNoise(i.still * 0.35 + float2(t * 0.15, -t * 0.11)).x * 0.5 + 0.5;
                float fn2 = GradNoise(i.still * 1.3 - float2(t * 0.3, t * 0.2)).x * 0.5 + 0.5;
                float broken = smoothstep(0.35, 0.75, fn * 0.6 + fn2 * 0.6);
                // Whitecaps: where the waves fold over (rough seas only).
                float whitecap = saturate((_OceanState.y - i.wave.x) * 5.0) * smoothstep(0.25, 0.55, fn * 0.5 + fn2 * 0.7);
                // Streaks along the wind on the crests of a storm sea.
                float wa = _OceanState.w;
                float2 wdir = float2(cos(wa), sin(wa));
                float2 q = float2(dot(i.still, wdir), dot(i.still, float2(-wdir.y, wdir.x)));
                float streak = smoothstep(0.55, 0.9, GradNoise(q * float2(0.035, 0.45) + float2(-t * 0.25, 0)).x * 0.5 + 0.5);
                streak *= smoothstep(0.45, 0.95, _OceanState.x) * saturate(i.wave.y * 0.6 + 0.2) * open;
                // Breakers: the shore swell's crest turns white as it breaks and leaves a fading wash behind.
                float u = frac((i.wave.w - 1.5707963) * 0.15915494);   // 0 as a crest passes
                float breakLine = i.wave.z * (exp(-u * 7.0) * 0.9 + exp(-(1.0 - u) * 30.0) * 0.6) * smoothstep(0.2, 0.6, fn * 0.5 + fn2 * 0.6);
                // Lace on the thin leading edge of the swash, and the old shore band where it is shallow.
                float ground = _OceanShore.w + s.r - s.g;
                float thick = i.positionWS.y - ground;
                float lace = (1.0 - smoothstep(0.0, 0.22, thick)) * smoothstep(0.3, 0.6, fn2 * 0.7 + fn * 0.5);
                float band = 1.0 - smoothstep(0.02, 0.16 + 0.06 * sin(t * 0.8 + fn * 6.0), depth);
                float shoreFoam = band * broken * (1.0 - open * 0.5);
                float foam = saturate(max(max(whitecap * 0.9, streak * 0.6), max(breakLine, max(lace, shoreFoam)))) * _Foam;

                float3 c = lerp(lit, sky, fres) + light.color * spec * (1.0 - foam);
                c = lerp(c, (light.color * shadow * sunUp * 0.8 + ambient) * 0.95, foam);
                float a = saturate(lerp(_ShallowColor.a, _DeepColor.a, depth) + fres * 0.5 + spec + foam);
                a *= saturate(thick * 6.0 + 0.25);                 // the swash thins to nothing at its edge
                c = MixFog(c, i.fog);
                return half4(c, a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Underside"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Front

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragUnder
            #pragma multi_compile_fog

            float4 _BattlefieldSeaColor;

            half4 fragUnder(Varyings i) : SV_Target
            {
                float t = _OceanTime;
                float4 s = OceanSample(i.still);
                clip(s.a - 0.05);
                float2 slope;
                float3 n = SurfaceNormal(i, 1.6, 90.0, slope);                  // the surface's up normal
                float3 vdir = normalize(i.positionWS - _WorldSpaceCameraPos.xyz);   // eye -> surface (upward)
                Light light = GetMainLight();
                float3 L = light.direction;
                float sunUp = saturate(L.y * 4.0 + 0.2);

                // Out through the surface, water (1.333) to air: refract() returns 0 on total reflection.
                float3 r = refract(vdir, -n, 1.333);
                float inside = dot(r, r) > 1e-4 ? 1.0 : 0.0;

                float3 ambient = SampleSH(float3(0, 1, 0));
                float3 deep = _BattlefieldSeaColor.rgb;
                if (dot(deep, deep) < 1e-6) deep = _DeepColor.rgb;
                // Inside the window: the sky, brightest toward the sun and at the window's rim.
                float rim = inside * (1.0 - saturate(r.y * 1.6));
                float sd = saturate(dot(r, L));
                float sunDisc = (pow(sd, 300.0) * 6.0 + pow(sd, 24.0) * 0.9 + pow(sd, 4.0) * 0.25) * sunUp;
                float3 sky = ambient * 1.6 + light.color * 0.12 * sunUp;
                float3 win = sky * (0.75 + 0.9 * rim) + light.color * sunDisc;
                // Outside: total internal reflection of the water below, with glints on the wave faces.
                float tilt = 1.0 - n.y;
                float glint = pow(saturate(tilt * 6.0 + abs(slope.x) + abs(slope.y)), 2.0) * 0.6;
                float3 tir = deep * (0.55 + glint) + light.color * glint * 0.08 * sunUp;
                float3 c = lerp(tir, win, inside);
                // Breakers and whitecaps seen from below: churned, bright patches.
                float churn = saturate(max(i.wave.z * 0.7, (_OceanState.y - i.wave.x) * 4.0));
                c = lerp(c, sky * 1.2, churn * 0.5);
                // A soft rippling brightness across the sheet.
                c *= 0.85 + 0.3 * (GradNoise(i.still * 0.12 + float2(t * 0.17, -t * 0.13)).x * 0.5 + 0.5);
                c = MixFog(c, i.fog);
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}

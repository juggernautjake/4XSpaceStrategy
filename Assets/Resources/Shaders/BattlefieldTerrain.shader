// BATTLEFIELD TERRAIN (2026-12-18, docs/ground-warfare-design.md §3, stage G3).
//
// The ground of a battle region (BattlefieldBuilder). Everything that varies over the field is baked
// into the mesh's VERTEX COLOURS by the builder: rgb = the ground colour (terrain, blended across cell
// edges, roads and plazas painted on, snow on cold cells, rock on steep slopes), a = emission (lava).
// The shader only lights it: URP main light with shadows (cast and received), ambient from the
// spherical harmonics (BattlefieldAtmosphere sets them from the world's sky), fog, and a little
// world-space value noise so a 2 m tile isn't a flat patch close up.
// Passes: UniversalForward, ShadowCaster, DepthOnly.
//
// UNDER THE WATER (2026-12-18, docs/battle-theatres.md §5, A3; Jacob: "...and maybe even under water
// battles"). Where the ground is below the sea (globals from BattlefieldSeabed: _BattlefieldSea on,
// _BattlefieldWaterY the sea level in world y), the sunlight reaching it is filtered by the water above:
// CAUSTICS, a moving web of focused light (two pairs of drifting value-noise fields; bright where they
// cross), strongest in the shallows and gone by ~60 m; and ABSORPTION, the direct light fading into the
// sea's colour with the water between the surface and the pixel. Under water the viewer already dims the
// sun for the camera's own depth (_BattlefieldCamDepth), so only the rest of the path is applied here.
//
// SURFACE DETAIL (2026-12-18, stage G3 look pass; Jacob: "really work on ... grass and different terrains",
// "Different kinds of ... terrain"). BattlefieldGround bakes twelve surface weights per vertex into UV0..2
// (blurred, so biomes grade into each other). Each adds procedural world-space detail, no textures, faded
// out with distance so it never shimmers:
//   uv0  grass: colour drift, blade streaks, worn patches and winding dirt paths / sand: wind ripples and
//        grain glints / cracked earth: polygon cracks / snow: brighter, sparkling
//   uv1  leaf litter: coloured leaf flecks and moss patches / mud: darker, wet puddle sheen / rock: scree
//        pebbles; on ANY steep slope, strata bands / dust: regolith and ash speckle with small craters
//   uv2  crystal: faceted plates with glowing seams and glints / ice: glossy, white fracture lines / salt:
//        raised polygon crust / ember: glowing, pulsing cracks on volcanic ground
// WET SAND (2026-12-18, the moving ocean; Jacob: "Work on under water plans and the movement of the waves
// and the ocean"). The only ocean code here: OceanWetSand (BattlefieldOcean.hlsl) darkens the beach where
// the swash has just run up and lets it dry as the water drains; the caustics now run on the ocean's
// clock (_OceanCausticTime: faster in a rough sea). Both are 0 / still when no ocean is up.
Shader "Battlefield/Terrain"
{
    Properties
    {
        _Emission ("Emission strength", Float) = 3
        _Grain ("Close-up grain", Range(0, 0.5)) = 0.16
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float _Emission;
            float _Grain;
        CBUFFER_END
        // Globals (BattlefieldSeabed / BattlefieldUnderwater); 0 when no sea battlefield is open.
        float _BattlefieldSea;
        float _BattlefieldWaterY;
        float _BattlefieldCamDepth;
        float _BattlefieldAbsorb;
        float4 _BattlefieldSeaColor;
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "BattlefieldOcean.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                float4 uvA : TEXCOORD0;
                float4 uvB : TEXCOORD1;
                float4 uvC : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 color : COLOR;
                float fog : TEXCOORD2;
                float4 uvA : TEXCOORD3;
                float4 uvB : TEXCOORD4;
                float4 uvC : TEXCOORD5;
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

            float2 Hash22(float2 p)
            {
                float3 q = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.xx + q.yz) * q.zy);
            }

            // Cellular noise: x = distance to the nearest point, y = distance to the edge (F2 - F1), z = a random
            // per nearest cell.
            float3 Voronoi(float2 p)
            {
                float2 n = floor(p), f = frac(p);
                float d1 = 8.0, d2 = 8.0, id = 0.0;
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        float2 g = float2(i, j);
                        float2 o = Hash22(n + g);
                        float2 r = g + o - f;
                        float d = dot(r, r);
                        if (d < d1) { d2 = d1; d1 = d; id = Hash2(n + g + 0.37); }
                        else if (d < d2) d2 = d;
                    }
                d1 = sqrt(d1); d2 = sqrt(d2);
                return float3(d1, d2 - d1, id);
            }

            // Procedural surface detail (see the header). Changes albedo; adds glow, gloss and sparkle.
            float3 SurfaceDetail(float3 albedo, float3 pws, float3 n, float4 a, float4 b, float4 c, float dist,
                                 inout float3 emit, inout float gloss, inout float sparkle)
            {
                float2 xz = pws.xz;
                float fNear = saturate(1.0 - dist / 90.0);
                float fMid = saturate(1.0 - dist / 160.0);
                float fFar = saturate(1.0 - dist / 450.0);

                // grass
                if (a.x > 0.01)
                {
                    float w = a.x;
                    float drift = ValueNoise(xz * 0.035);
                    float3 g = albedo * lerp(float3(1.08, 1.04, 0.84), float3(0.88, 1.06, 1.0), drift);
                    float streak = ValueNoise(float2(xz.x * 0.9 + xz.y * 0.3, xz.y * 5.0 - xz.x * 1.3));
                    g *= 1.0 + (streak - 0.5) * 0.35 * fNear;
                    float worn = smoothstep(0.68, 0.82, ValueNoise(xz * 0.045 + 13.7));
                    float pathN = ValueNoise(xz * 0.011 + 3.1);
                    float path = (1.0 - smoothstep(0.012, 0.03, abs(pathN - 0.5))) * smoothstep(0.45, 0.6, ValueNoise(xz * 0.004 + 7.0));
                    float dirt = saturate(worn * 0.75 + path * 0.9);
                    float3 dirtC = float3(0.42, 0.34, 0.24) * (0.85 + 0.3 * ValueNoise(xz * 1.7));
                    g = lerp(g, dirtC, dirt * fFar);
                    albedo = lerp(albedo, g, w);
                }
                // sand
                if (a.y > 0.01)
                {
                    float w = a.y;
                    float rip = sin(dot(xz, float2(0.8, 0.6)) * 2.6 + ValueNoise(xz * 0.15) * 5.0);
                    albedo *= 1.0 + w * (rip * 0.07 * fMid + (ValueNoise(xz * 6.0) - 0.5) * 0.08 * fNear);
                    albedo *= 1.0 + w * (ValueNoise(xz * 0.06) - 0.5) * 0.12;
                    sparkle += w * 0.25;
                }
                // cracked earth
                if (a.z > 0.01)
                {
                    float w = a.z;
                    float3 v = Voronoi(xz * 1.1);
                    float crack = 1.0 - smoothstep(0.0, 0.07, v.y);
                    albedo *= 1.0 - w * fMid * (crack * 0.5 - (v.z - 0.5) * 0.12);
                }
                // snow
                if (a.w > 0.01)
                {
                    albedo = lerp(albedo, albedo * 1.04 + 0.03, a.w);
                    albedo *= 1.0 + a.w * (ValueNoise(xz * 0.08) - 0.5) * 0.06;
                    sparkle += a.w;
                }
                // leaf litter (forest floor)
                if (b.x > 0.01)
                {
                    float w = b.x;
                    float2 lp = float2(xz.x * 0.866 - xz.y * 0.5, xz.x * 0.5 + xz.y * 0.866) * 3.5;
                    float2 ci = floor(lp);
                    float2 h = Hash22(ci);
                    float2 cf = frac(lp) - 0.5 - (h - 0.5) * 0.45;
                    float fleck = (1.0 - smoothstep(0.16, 0.28, length(cf * float2(1.0, 1.9)))) * step(0.35, h.x);
                    float3 fc = h.y < 0.3 ? float3(0.40, 0.26, 0.12) : h.y < 0.55 ? float3(0.58, 0.34, 0.12) : h.y < 0.8 ? float3(0.17, 0.14, 0.10) : float3(0.62, 0.52, 0.22);
                    float3 l = lerp(albedo, fc, fleck * 0.65 * saturate(1.0 - dist / 70.0));
                    float moss = smoothstep(0.58, 0.72, ValueNoise(xz * 0.07 + 5.3));
                    l = lerp(l, float3(0.20, 0.30, 0.11) * (0.8 + 0.4 * ValueNoise(xz * 2.0)), moss * 0.7);
                    albedo = lerp(albedo, l, w);
                }
                // mud
                if (b.y > 0.01)
                {
                    float w = b.y;
                    float puddle = smoothstep(0.6, 0.68, ValueNoise(xz * 0.12 + 2.2)) * w;
                    albedo *= lerp(1.0, 0.78, w) * lerp(1.0, 0.72, puddle);
                    albedo *= 1.0 + (ValueNoise(xz * 3.0) - 0.5) * 0.15 * w * fNear;
                    gloss = max(gloss, puddle * 0.9 + w * 0.2);
                }
                // rock: scree on the rock channel, strata on any steep slope
                float steep = saturate((1.0 - n.y - 0.22) * 3.0);
                if (b.z > 0.01 || steep > 0.01)
                {
                    float w = saturate(b.z);
                    float3 v = Voronoi(xz * 2.2);
                    float pebble = smoothstep(0.0, 0.1, v.y);
                    albedo *= lerp(1.0, (0.72 + 0.28 * pebble) * (0.9 + 0.2 * v.z), w * fNear * (1.0 - steep));
                    albedo *= 1.0 + w * (ValueNoise(xz * 0.3) - 0.5) * 0.2 * fFar;
                    float band = sin(pws.y * 2.1 + ValueNoise(xz * 0.05) * 6.0 + ValueNoise(xz * 0.6) * 0.8) * 0.5 + 0.5;
                    float3 strata = lerp(float3(1.07, 0.98, 0.9), float3(0.9, 0.95, 1.02), band) * (0.8 + 0.3 * band);
                    albedo *= lerp(float3(1, 1, 1), strata, steep * fFar);
                }
                // dust: regolith, ash
                if (b.w > 0.01)
                {
                    float w = b.w;
                    albedo *= 1.0 + w * (Hash2(floor(xz * 9.0)) - 0.5) * 0.2 * fNear;
                    float3 v = Voronoi(xz * 0.22);
                    float on = step(0.55, v.z);
                    float bowl = 1.0 - smoothstep(0.0, 0.32, v.x);
                    float rim = smoothstep(0.28, 0.33, v.x) - smoothstep(0.36, 0.44, v.x);
                    albedo *= 1.0 + w * on * fMid * (rim * 0.16 - bowl * 0.12);
                }
                // crystal
                if (c.x > 0.01)
                {
                    float w = c.x;
                    float3 v = Voronoi(xz * 0.9);
                    albedo *= lerp(1.0, 0.78 + 0.44 * v.z, w);
                    float seam = 1.0 - smoothstep(0.0, 0.05, v.y);
                    emit += albedo * seam * w * 0.9 * fMid;
                    sparkle += w * 1.5;
                }
                // ice
                if (c.y > 0.01)
                {
                    float w = c.y;
                    float3 v = Voronoi(xz * 0.35);
                    float crack = 1.0 - smoothstep(0.0, 0.03, v.y);
                    albedo = lerp(albedo, albedo * 1.2 + 0.06, crack * w * fMid);
                    albedo *= lerp(float3(1, 1, 1), float3(0.92, 0.97, 1.04), w);
                    gloss = max(gloss, w * 0.75);
                }
                // salt crust
                if (c.z > 0.01)
                {
                    float w = c.z;
                    float3 v = Voronoi(xz * 0.45);
                    float ridge = 1.0 - smoothstep(0.0, 0.08, v.y);
                    albedo = lerp(albedo, min(albedo * 1.1 + 0.05, 1.0), ridge * w * fMid);
                    albedo *= lerp(1.0, 0.93 + 0.07 * smoothstep(0.0, 0.5, v.x), w);
                }
                // embers: glowing cracks
                if (c.w > 0.01)
                {
                    float w = c.w;
                    float3 v = Voronoi(xz * 0.5);
                    float crack = (1.0 - smoothstep(0.0, 0.05, v.y)) * step(0.35, v.z);
                    float pulse = 0.65 + 0.35 * sin(_Time.y * 1.3 + v.z * 6.28);
                    albedo *= 1.0 - crack * 0.5 * w;
                    emit += float3(1.0, 0.36, 0.06) * crack * w * pulse * 1.3 * fFar;
                }
                return albedo;
            }

            // Caustics: 0..~1.2, a web of bright lines drifting over the floor.
            float Caustics(float2 p, float t)
            {
                float2 q = p * 0.21;
                float a = ValueNoise(q + float2(t * 0.31, t * 0.19));
                float b = ValueNoise(q * 1.37 + float2(-t * 0.23, t * 0.29) + 7.1);
                float c1 = saturate(1.0 - abs(a - b) * 3.2);
                float a2 = ValueNoise(q * 2.3 + float2(t * 0.47, -t * 0.37) + 3.3);
                float b2 = ValueNoise(q * 2.9 + float2(-t * 0.41, -t * 0.27) + 9.7);
                float c2 = saturate(1.0 - abs(a2 - b2) * 3.2);
                c1 *= c1; c1 *= c1; c1 *= c1;   // ^8
                c2 *= c2; c2 *= c2; c2 *= c2;
                return c1 * 0.8 + c2 * 0.5;
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.color = v.color;
                o.fog = ComputeFogFactor(o.positionCS.z);
                o.uvA = v.uvA; o.uvB = v.uvB; o.uvC = v.uvC;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light light = GetMainLight(shadowCoord);
                float ndl = saturate(dot(n, light.direction));
                float3 direct = light.color * ndl * light.shadowAttenuation * light.distanceAttenuation;
                float3 ambient = SampleSH(n);

                float2 xz = i.positionWS.xz;
                float grain = ValueNoise(xz * 0.9) * 0.6 + ValueNoise(xz * 3.1) * 0.4;
                float3 albedo = i.color.rgb * (1.0 + (grain - 0.5) * 2.0 * _Grain);
                float dist = distance(_WorldSpaceCameraPos.xyz, i.positionWS);
                float3 detailEmit = 0;
                float gloss = 0.0, sparkle = 0.0;
                albedo = SurfaceDetail(albedo, i.positionWS, n, i.uvA, i.uvB, i.uvC, dist, detailEmit, gloss, sparkle);
                albedo *= 1.0 - 0.42 * OceanWetSand(i.positionWS);   // the swash's wet band (moving ocean)

                if (_BattlefieldSea > 0.5)
                {
                    float depth = _BattlefieldWaterY - i.positionWS.y;
                    if (depth > 0.02)
                    {
                        float k = max(_BattlefieldAbsorb, 5.0);
                        float path = max(depth - _BattlefieldCamDepth, 0.0);
                        float att = exp(-path / k);
                        float3 hue = _BattlefieldSeaColor.rgb / max(max(_BattlefieldSeaColor.r, _BattlefieldSeaColor.g), max(_BattlefieldSeaColor.b, 0.001));
                        float caus = Caustics(xz, _OceanCausticTime) * exp(-depth / 16.0) * saturate(depth * 1.5);
                        direct *= att * lerp(hue, 1.0, 0.3 + 0.7 * att) * (1.0 + caus * 1.8);
                        ambient *= lerp(0.35, 1.0, att);
                    }
                }
                float3 c = albedo * (direct + ambient);
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                if (gloss > 0.01)
                {
                    float3 hv = normalize(light.direction + V);
                    c += direct * pow(saturate(dot(n, hv)), 64.0) * gloss * 1.6;
                }
                if (sparkle > 0.01)
                {
                    // glints: a few cells per square metre catch the light, depending on the view direction
                    float2 cell = floor(i.positionWS.xz * 14.0) + floor(V.xz * 6.0);
                    float glint = step(0.993, Hash2(cell)) * saturate(1.0 - dist / 60.0);
                    c += direct * glint * sparkle * 2.5;
                }
                c += detailEmit * _Emission * 0.5;
                // Lava: emission, flickering slightly with the grain so the crust breaks the glow up.
                c += i.color.rgb * i.color.a * _Emission * (0.75 + 0.5 * grain);
                c = MixFog(c, i.fog);
                return half4(c, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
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
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }
    }
    FallBack Off
}

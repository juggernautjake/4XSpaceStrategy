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
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 color : COLOR;
                float fog : TEXCOORD2;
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

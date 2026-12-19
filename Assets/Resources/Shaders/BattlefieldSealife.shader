// BATTLEFIELD SEA LIFE (2026-12-18, docs/battle-theatres.md §5, stage A3).
//
// Jacob: "...and maybe even under water battles". Design §5 asks for "kelp (sways with the current)" and
// "fish schools". One instanced, two-sided, lit shader for everything that lives in the water of a battle
// region (BattlefieldSeabed's plants, BattlefieldUnderwater's fish and the creature in the murk):
//   _Sway    plants: the top bends with the current (_Current, xz) and a slower cross-swing; the base stays
//            put (object-space y 0..1 is root..tip). Each instance gets its own phase from its position.
//   _Wiggle  fish: the tail half swings side to side (object-space z < 0 is the tail), _WiggleSpeed fast.
//   Light    main light (two-sided), spherical-harmonics ambient, fog; under the sea level the same
//            caustics and absorption as Battlefield/Terrain (globals from BattlefieldSeabed/Underwater).
//   _Emission  glowing alien fronds and fish.
// Instanced with Graphics.RenderMeshInstanced (multi_compile_instancing); no shadow or depth passes (the
// sway would not match them).
//   _VertexColor (2026-12-18, Jacob: "Work on under water plants…"): 1 = multiply by the mesh's vertex
//            colours (VegetationLibrary's kelp, corals, fans, anemones, sponges carry their own colours and
//            shading); 0 = the old flat _BaseColor (fish, creatures).
Shader "Battlefield/Sealife"
{
    Properties
    {
        _BaseColor ("Colour", Color) = (0.3, 0.35, 0.12, 1)
        _Sway ("Sway (plants)", Float) = 1
        _Wiggle ("Tail wiggle (fish)", Float) = 0
        _WiggleSpeed ("Wiggle speed", Float) = 9
        _Emission ("Emission", Float) = 0
        _Current ("Current (xz)", Vector) = (1, 0, 0, 0)
        _VertexColor ("Use vertex colours", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _Sway;
                float _Wiggle;
                float _WiggleSpeed;
                float _Emission;
                float4 _Current;
                float _VertexColor;
            CBUFFER_END
            float _BattlefieldSea;
            float _BattlefieldWaterY;
            float _BattlefieldCamDepth;
            float _BattlefieldAbsorb;
            float _OceanCausticTime;      // the ocean's caustic clock (BattlefieldOcean, 2026-12-18)
            float4 _BattlefieldSeaColor;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float fog : TEXCOORD2;
                float tip : TEXCOORD3;
                float3 vcol : TEXCOORD4;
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

            float Caustics(float2 p, float t)
            {
                float2 q = p * 0.21;
                float a = ValueNoise(q + float2(t * 0.31, t * 0.19));
                float b = ValueNoise(q * 1.37 + float2(-t * 0.23, t * 0.29) + 7.1);
                float c1 = saturate(1.0 - abs(a - b) * 3.2);
                c1 *= c1; c1 *= c1; c1 *= c1;
                return c1;
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                float3 p = v.positionOS.xyz;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m._m03, m._m13, m._m23);
                float phase = dot(origin.xz, float2(0.137, 0.173));
                float t = _Time.y;

                // Fish: the tail swings (object space, before scaling).
                float tail = saturate(-p.z * 2.0);
                p.x += sin(t * _WiggleSpeed + phase * 7.0 + p.z * 5.0) * 0.12 * tail * _Wiggle;

                float3 wpos = TransformObjectToWorld(p);
                // Plants: bend toward the current, more at the tip; a slow cross-swing on top.
                float h01 = saturate(v.positionOS.y);
                float scaleY = length(float3(m._m01, m._m11, m._m21));
                float2 cur = _Current.xy;
                float2 perp = float2(-cur.y, cur.x);
                float bend = h01 * h01 * scaleY * 0.16 * _Sway;
                float2 off = cur * (0.6 + 0.4 * sin(t * 0.45 + phase)) + perp * sin(t * 1.1 + phase * 3.0 + h01 * 2.5) * 0.55;
                wpos.xz += off * bend;
                wpos.y -= bend * 0.25 * abs(sin(t * 0.45 + phase));   // bending shortens it a little

                o.positionWS = wpos;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(wpos);
                o.fog = ComputeFogFactor(o.positionCS.z);
                o.tip = h01;
                o.vcol = lerp(float3(1, 1, 1), v.color.rgb, _VertexColor);
                return o;
            }

            half4 frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                n = IS_FRONT_VFACE(face, n, -n);
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light light = GetMainLight(shadowCoord);
                float ndl = saturate(dot(n, light.direction)) * 0.8 + 0.2 * abs(dot(n, light.direction));   // thin leaves pass light
                float3 direct = light.color * ndl * light.shadowAttenuation;
                float3 ambient = SampleSH(n);
                if (_BattlefieldSea > 0.5)
                {
                    float depth = _BattlefieldWaterY - i.positionWS.y;
                    if (depth > 0.02)
                    {
                        float k = max(_BattlefieldAbsorb, 5.0);
                        float att = exp(-max(depth - _BattlefieldCamDepth, 0.0) / k);
                        float3 hue = _BattlefieldSeaColor.rgb / max(max(_BattlefieldSeaColor.r, _BattlefieldSeaColor.g), max(_BattlefieldSeaColor.b, 0.001));
                        float caus = Caustics(i.positionWS.xz, _OceanCausticTime) * exp(-depth / 16.0);
                        direct *= att * lerp(hue, 1.0, 0.3 + 0.7 * att) * (1.0 + caus * 1.5);
                        ambient *= lerp(0.35, 1.0, att);
                    }
                }
                float3 albedo = _BaseColor.rgb * i.vcol * (0.75 + 0.35 * i.tip);
                float3 c = albedo * (direct + ambient);
                c += _BaseColor.rgb * i.vcol * _Emission * (0.6 + 0.4 * i.tip);
                c = MixFog(c, i.fog);
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}

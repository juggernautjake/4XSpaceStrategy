// BATTLEFIELD FOLIAGE (2026-12-18, docs/ground-warfare-design.md §3.3, stage G3 look pass).
//
// Jacob: "really work on trees and stuff too, and grass and different terrains" and "Different kinds of
// rocks and plants and trees and grass and terrain." One instanced shader for everything that grows or
// lies on a battlefield (VegetationLibrary meshes drawn by BattlefieldVegetation): trees, shrubs, grass,
// flowers, fungi, rocks. No textures: the mesh carries it all (see MeshKit):
//   COLOR.rgb  albedo (for class-1 leaves a grey the leaf palette multiplies)
//   COLOR.a    flex: how far this vertex bends in the wind (0 base .. 1 tip)
//   UV0        x class (0 solid, 1 tinted leaf, 2 fixed-colour leaf/petal), y glow, z gloss, w phase
//
// WIND   the whole plant bends along the wind (_BattlefieldWind.xy, strength .z from the world's air and
//        the wind setting) with slow gusts rolling across the field and a faster sway, phase by position;
//        leaves also flutter. _WindScale per material (trees 1, plants more, rocks 0).
// LIGHT  URP main light with shadows (cast and received), wrapped diffuse and a back-light glow on leaves
//        (light through thin leaves), Blinn gloss for obsidian/ice/metal, SH ambient darkened toward the
//        roots, glow brighter at night (_BattlefieldNight), fog.
// COLOUR per-instance jitter from the instance position: leaf palette A..B, brightness, and a share of
//        trees in autumn colours (_Autumn = fraction).
// FADE   grass and small plants shrink into the ground between _FadeStart and _FadeEnd metres from the
//        camera, so the cut-off ring is not a hard edge.
// Passes: UniversalForward, ShadowCaster, DepthOnly (all with the same wind, so shadows sway too).
Shader "Battlefield/Foliage"
{
    Properties
    {
        _LeafA ("Leaf colour A", Color) = (0.24, 0.42, 0.14, 1)
        _LeafB ("Leaf colour B", Color) = (0.32, 0.46, 0.16, 1)
        _AutumnA ("Autumn colour A", Color) = (0.78, 0.40, 0.10, 1)
        _AutumnB ("Autumn colour B", Color) = (0.70, 0.18, 0.08, 1)
        _Autumn ("Autumn share", Range(0, 1)) = 0
        _Jitter ("Brightness jitter", Range(0, 1)) = 0.25
        _Translucency ("Leaf translucency", Range(0, 2)) = 0.6
        _Emission ("Glow strength", Float) = 2.5
        _WindScale ("Wind response", Float) = 1
        _FadeStart ("Shrink-out start (m)", Float) = 100000
        _FadeEnd ("Shrink-out end (m)", Float) = 100001
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _LeafA;
            float4 _LeafB;
            float4 _AutumnA;
            float4 _AutumnB;
            float _Autumn;
            float _Jitter;
            float _Translucency;
            float _Emission;
            float _WindScale;
            float _FadeStart;
            float _FadeEnd;
        CBUFFER_END
        // Globals (BattlefieldVegetation): xy wind direction, z strength (0 = still air), w unused.
        float4 _BattlefieldWind;
        float _BattlefieldNight;

        float FolHash(float2 p)
        {
            p = frac(p * float2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return frac(p.x * p.y);
        }

        // Displace one vertex: distance shrink, wind bend, leaf flutter. Returns world position.
        float3 FoliageWorld(float3 posOS, float4 col, float4 uv, out float4 rnd)
        {
            float4x4 m = GetObjectToWorldMatrix();
            float3 origin = float3(m._m03, m._m13, m._m23);
            rnd = float4(FolHash(origin.xz), FolHash(origin.xz + 17.3), FolHash(origin.xz + 41.7), FolHash(origin.xz + 73.1));
            float3 wpos = TransformObjectToWorld(posOS);

            // shrink out with distance (grass, small plants)
            float dist = distance(origin, _WorldSpaceCameraPos.xyz);
            float fade = saturate((_FadeEnd - dist) / max(_FadeEnd - _FadeStart, 0.001));
            wpos = origin + (wpos - origin) * fade;

            float strength = _BattlefieldWind.z * _WindScale;
            if (strength > 0.0001)
            {
                float t = _Time.y;
                float2 dir = _BattlefieldWind.xy;
                float flex = col.a;
                float h = max(wpos.y - origin.y, 0.0);
                float phase = rnd.x * 6.2831;
                // gusts roll across the field along the wind; a quicker sway on top
                float along = dot(origin.xz, dir);
                float gust = 0.55 + 0.45 * sin(t * 0.9 - along * 0.035) * (0.6 + 0.4 * sin(t * 0.37 + along * 0.011));
                float sway = sin(t * 1.7 + phase) * 0.35 + sin(t * 2.9 + phase * 1.7) * 0.15;
                float bend = flex * flex * strength * h * 0.035 * (gust + sway);
                float2 perp = float2(-dir.y, dir.x);
                wpos.xz += dir * bend + perp * bend * 0.3 * sin(t * 1.3 + phase * 2.0);
                wpos.y -= 0.5 * bend * bend / max(h, 0.25);
                // leaves flutter
                if (uv.x > 0.5)
                {
                    float f = uv.w * 6.2831 + phase;
                    float3 flutter = float3(sin(t * 7.1 + f), sin(t * 5.3 + f * 1.3) * 0.6, cos(t * 6.4 + f));
                    wpos += flutter * 0.035 * strength * saturate(flex * 2.0) * min(1.0, 0.3 + h * 0.15);
                }
            }
            return wpos;
        }
        ENDHLSL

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
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                float4 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 color : COLOR;
                float4 uv : TEXCOORD2;
                float4 rnd : TEXCOORD3;
                float fog : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                float4 rnd;
                float3 wpos = FoliageWorld(v.positionOS.xyz, v.color, v.uv, rnd);
                o.positionWS = wpos;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(wpos);
                o.color = v.color;
                o.uv = v.uv;
                o.rnd = rnd;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                float cls = i.uv.x;
                bool leaf = cls > 0.5;
                float3 n = normalize(i.normalWS);
                n = IS_FRONT_VFACE(face, n, -n);

                // albedo
                float3 albedo = i.color.rgb;
                if (cls > 0.5 && cls < 1.5)
                {
                    float3 tint = lerp(_LeafA.rgb, _LeafB.rgb, i.rnd.x);
                    float aut = saturate((_Autumn - i.rnd.z) * 5.0);
                    tint = lerp(tint, lerp(_AutumnA.rgb, _AutumnB.rgb, i.rnd.w), aut);
                    albedo = albedo * tint * 2.0;
                }
                albedo *= 1.0 + (i.rnd.y - 0.5) * _Jitter;

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light light = GetMainLight(shadowCoord);
                float3 L = light.direction;
                float shadow = light.shadowAttenuation * light.distanceAttenuation;
                float nl = dot(n, L);
                float diff = leaf ? saturate((nl + 0.45) / 1.45) : saturate(nl);
                float3 direct = light.color * diff * shadow;
                float3 V = normalize(GetWorldSpaceViewDir(i.positionWS));
                if (leaf)
                {
                    // light through the leaf, strongest looking toward the sun
                    float back = saturate(dot(-V, L)) * saturate(-nl + 0.6);
                    direct += light.color * back * back * _Translucency * shadow * 0.8;
                }
                float gloss = i.uv.z;
                float3 spec = 0;
                if (gloss > 0.01)
                {
                    float3 hv = normalize(L + V);
                    spec = light.color * pow(saturate(dot(n, hv)), lerp(16.0, 96.0, gloss)) * gloss * 1.4 * shadow;
                }
                // ambient, darker toward the roots of leafy things
                float ao = leaf ? lerp(0.55, 1.0, saturate(i.color.a * 1.4 + 0.15)) : 1.0;
                float3 ambient = SampleSH(n) * ao;

                float3 c = albedo * (direct + ambient) + spec;
                float glow = i.uv.y;
                c += albedo * glow * _Emission * lerp(0.35, 1.0, _BattlefieldNight);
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
            Cull Off

            HLSLPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                float4 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 vertShadow(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float4 rnd;
                float3 wpos = FoliageWorld(v.positionOS.xyz, v.color, v.uv, rnd);
                float3 nws = TransformObjectToWorldNormal(v.normalOS);
                float4 pcs = TransformWorldToHClip(ApplyShadowBias(wpos, nws, _LightDirection));
                #if UNITY_REVERSED_Z
                    pcs.z = min(pcs.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    pcs.z = max(pcs.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return pcs;
            }

            half4 fragShadow() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
                float4 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 vertDepth(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float4 rnd;
                return TransformWorldToHClip(FoliageWorld(v.positionOS.xyz, v.color, v.uv, rnd));
            }

            half4 fragDepth() : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack Off
}

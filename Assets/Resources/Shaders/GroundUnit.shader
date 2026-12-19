// GROUND UNIT (2026-12-18, docs/battle-theatres.md §6 A2: ground unit models)
//
// "Please keep working on the assets and stuff for the space game. Think through the space battles and
//  ground battles..." [Jacob, 2026-12-18]
//
// The one material every procedural ground unit is drawn with (GroundUnitModels.Material). No textures:
// the colour is in the mesh's vertex colours (UnitMeshBuilder / UnitPaint):
//   rgb = albedo
//   a   = 0    plain surface
//         0.5  GLOW: emits rgb * _Glow (visors, engines, crystal spikes)
//         1    FACTION MARK: rgb is a grey shade, multiplied by the per-instance faction colour _Tint
// _Tint is a per-instance property (UNITY_INSTANCING_BUFFER), set per renderer through a
// MaterialPropertyBlock, so same-mesh units of different empires still GPU-instance together.
//
// Light: URP main light with its shadows (half-Lambert wrap so the dark side keeps some shape), a soft
// Blinn-Phong highlight (_Gloss), spherical-harmonics ambient (RenderSettings.ambientProbe, which the
// battlefield and gallery set), fog.
// Passes: UniversalForward, ShadowCaster, DepthOnly (all instanced).
Shader "Ground/GroundUnit"
{
    Properties
    {
        _Tint ("Faction Tint", Color) = (0.25, 0.45, 0.95, 1)
        _Glow ("Glow Strength", Float) = 2.2
        _Gloss ("Gloss", Range(0, 1)) = 0.35
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float _Glow;
            float _Gloss;
        CBUFFER_END
        UNITY_INSTANCING_BUFFER_START(UnitProps)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
        UNITY_INSTANCING_BUFFER_END(UnitProps)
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 color : COLOR;
                float fog : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.color = v.color;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 tint = UNITY_ACCESS_INSTANCED_PROP(UnitProps, _Tint);
                float a = i.color.a;
                float markMask = step(0.75, a);
                float glowMask = step(0.25, a) * (1.0 - markMask);

                float3 albedo = i.color.rgb;
                albedo = lerp(albedo, saturate(albedo * tint.rgb * 1.5), markMask);

                float3 n = normalize(i.normalWS);
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light light = GetMainLight(shadowCoord);
                float atten = light.shadowAttenuation * light.distanceAttenuation;
                float ndl = dot(n, light.direction);
                float wrap = saturate(ndl * 0.8 + 0.2);
                float3 direct = light.color * wrap * atten;

                float3 v = SafeNormalize(GetWorldSpaceViewDir(i.positionWS));
                float3 h = SafeNormalize(light.direction + v);
                float spec = pow(saturate(dot(n, h)), lerp(8.0, 64.0, _Gloss)) * _Gloss * 0.6 * step(0.0, ndl);
                float3 ambient = SampleSH(n);

                float3 c = albedo * (direct + ambient) + light.color * spec * atten;
                c = lerp(c, albedo * _Glow, glowMask);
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
            #pragma multi_compile_instancing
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
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }
    }
}

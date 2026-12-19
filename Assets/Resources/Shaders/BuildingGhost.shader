// PLACEMENT GHOST (2026-12-19) — the translucent preview of a building held for placement in the surface
// view (SurfaceBuildGhost.cs). Draws a BuildingModels mesh (the same one the globe will draw once it is
// built) as tinted glass: _GhostColor (green placeable / red refused; a = opacity), the model's own vertex
// colours kept as light and shade so its parts still read, and a bright rim so the silhouette stands out
// against the ground and the buildings round it.
//
// Two passes. The first ("SRPDefaultUnlit", which URP draws before "UniversalForward" for the same object)
// writes depth only, so the second blends only the NEAREST surface: the ghost reads as one solid tinted
// shape rather than a muddle of its own back walls. GPU instanced (Graphics.RenderMeshInstanced).
Shader "Buildings/Ghost"
{
    Properties
    {
        _GhostColor ("Ghost Colour (a = opacity)", Color) = (0.45, 1, 0.55, 0.45)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _GhostColor;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "GhostDepth"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }

            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "GhostColour"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                half facing = saturate(dot(n, V));
                half luma = dot(i.color.rgb, half3(0.3, 0.59, 0.11));
                half rim = pow(1 - facing, 2.5);
                half3 col = _GhostColor.rgb * (0.35 + 0.65 * luma) * (0.6 + 0.4 * facing) + _GhostColor.rgb * rim * 0.9;
                half a = saturate(_GhostColor.a * (0.75 + 0.5 * rim));
                return half4(col, a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}

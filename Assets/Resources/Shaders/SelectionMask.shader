// Flat silhouette of a hovered / selected object for SelectionHighlight: pass 0 writes R (selected), pass 1
// writes G (hovered). No depth test, so the whole outline shape counts even where something is in front.
Shader "Hidden/SelectionMask"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        struct A { float4 positionOS : POSITION; };
        struct V { float4 positionHCS : SV_POSITION; };
        V vert(A v) { V o; o.positionHCS = TransformObjectToHClip(v.positionOS.xyz); return o; }
        half4 fragSel(V i) : SV_Target { return half4(1, 0, 0, 0); }
        half4 fragHov(V i) : SV_Target { return half4(0, 1, 0, 0); }
        ENDHLSL
        Pass
        {
            Name "Selected"
            ZTest Always ZWrite Off Cull Off ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragSel
            ENDHLSL
        }
        Pass
        {
            Name "Hovered"
            ZTest Always ZWrite Off Cull Off ColorMask G
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragHov
            ENDHLSL
        }
    }
}

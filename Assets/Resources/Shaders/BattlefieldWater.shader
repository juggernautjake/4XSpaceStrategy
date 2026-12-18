// BATTLEFIELD WATER (2026-12-18, docs/ground-warfare-design.md §3.2, stage G3).
//
// The water surface of a battle region: seas, lakes, rivers, reef shallows and swamp pools. One mesh per
// terrain chunk, only where the ground dips under the water (BattlefieldBuilder). Vertex colour a = depth
// (0 shore .. 1 deep, from the builder), so shallow water is pale and see-through over its bed and deep
// water dark and opaque. Lit by the URP main light (a sun glint) and the ambient sky; slow ripples move
// the normal. Transparent, no shadow casting.
Shader "Battlefield/Water"
{
    Properties
    {
        _ShallowColor ("Shallow", Color) = (0.25, 0.55, 0.58, 0.45)
        _DeepColor ("Deep", Color) = (0.04, 0.16, 0.28, 0.92)
        _Glint ("Sun glint", Range(0, 4)) = 1.4
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                float _Glint;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 color : COLOR;
                float fog : TEXCOORD1;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.color = v.color;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _Time.y;
                float2 p = i.positionWS.xz;
                // Two drifting ripple sets as a slope field.
                float2 g = float2(cos(p.x * 0.31 + t * 0.9) + 0.6 * cos((p.x + p.y) * 0.53 - t * 1.3),
                                  cos(p.y * 0.27 + t * 0.7) + 0.6 * cos((p.y - p.x) * 0.47 + t * 1.1));
                float3 n = normalize(float3(-g.x * 0.06, 1.0, -g.y * 0.06));

                float depth = saturate(i.color.a);
                half4 col = lerp(_ShallowColor, _DeepColor, depth);

                Light light = GetMainLight();
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                float3 h = normalize(light.direction + v);
                float spec = pow(saturate(dot(n, h)), 120.0) * _Glint;
                float ndl = saturate(dot(n, light.direction));
                float fres = pow(1.0 - saturate(dot(n, v)), 4.0);

                float3 ambient = SampleSH(float3(0, 1, 0));
                float3 c = col.rgb * (light.color * (0.35 + 0.65 * ndl) + ambient) + light.color * spec + ambient * fres * 0.6;
                float a = saturate(col.a + fres * 0.35 + spec);
                c = MixFog(c, i.fog);
                return half4(c, a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}

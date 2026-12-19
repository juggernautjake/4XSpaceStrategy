// A world on the battle arena's sky (SbSky: the gas giant and its moon), drawn as part of the BACKDROP.
//
// The arena's sky is drawn like a skybox: every piece of it is scaled about the camera into a small shell
// (SbSky.SkyK of its true distance; scaling about the eye changes nothing on screen) and drawn FIRST, in
// the Background queue, writing no depth, so every ship, rock and effect drawn after it lands on top
// whatever its distance. That needs a body shader that writes no depth yet still hides its own far side:
// Cull Back on a convex sphere does that. Lit by hand from _SunDir (the arena's sun direction, toward the
// star) with a soft terminator and a thin rim, so it does not depend on the scene's lights or ambient.
// Colour = vertex colour (the bands) x light. Loaded by SbSky from Resources/Shaders.
Shader "FX/SkyBody"
{
    Properties
    {
        _SunDir ("Direction to the sun (world)", Vector) = (0, 0, 1, 0)
        [HDR] _Light ("Sunlight", Color) = (1.15, 1.1, 1.0, 1)
        _Ambient ("Night side", Float) = 0.06
        [HDR] _Rim ("Rim", Color) = (0.35, 0.4, 0.5, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Background" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "SkyBody"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
            struct Varyings   { float4 positionHCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 positionWS : TEXCOORD1; half4 color : COLOR; };

            CBUFFER_START(UnityPerMaterial)
                float4 _SunDir;
                half4 _Light;
                half _Ambient;
                half4 _Rim;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionHCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 s = normalize(_SunDir.xyz);
                float ndl = dot(n, s);
                float day = saturate(ndl * 1.15 + 0.08);
                day = day * day * (3.0 - 2.0 * day);
                float3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float rim = pow(1.0 - saturate(dot(n, v)), 4.0) * saturate(ndl + 0.45);
                float3 c = i.color.rgb * (_Ambient + day * _Light.rgb) + rim * _Rim.rgb;
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

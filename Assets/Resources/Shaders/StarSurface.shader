// A star's SURFACE up close (2026-12-17, stage 4 — StarLod). Drawn on a shell a hair outside the star's
// own sphere and cross-faded in by screen size, so from a distance the star is exactly what it always
// was (an emissive sphere + the Corona quad), and close up it boils.
//
//   * Granulation: two octaves of 3D value noise on the shell's OBJECT-space position (so the pattern
//     turns with the star), drifting slowly in time. Bright convection cells, darker lanes.
//   * _Detail >= 1.5 (shaderComplexity Full) adds a third, finer octave and slow large "active regions".
//   * Limb darkening: I = 1 - u(1 - mu), mu = N.V, plus a slight reddening toward the edge — the single
//     cue that turns a flat disc into a ball of gas.
//
// Colour is HDR (_Color x _Emission), so the surface keeps blooming as the plain sphere did. Alpha is
// _Fade: blended over the opaque star sphere, so a half-faded shell is a true cross-fade.
// Time is _SpaceTime (unscaled, set globally by GraphicsRuntime) so a paused game still has a living sun.
// Loaded from Resources/Shaders (StarLod), Shader.Find as the fallback.
Shader "Space/StarSurface"
{
    Properties
    {
        [HideInInspector] _MainTex ("Unused", 2D) = "black" {}
        [HDR] _Color ("Color", Color) = (1, 0.9, 0.7, 1)
        _Emission ("Emission", Range(0, 8)) = 2
        _Scale ("Cell Scale", Range(1, 40)) = 14
        _Speed ("Boil Speed", Range(0, 2)) = 0.12
        _Contrast ("Contrast", Range(0, 1)) = 0.45
        _Limb ("Limb Darkening", Range(0, 1)) = 0.6
        _Detail ("Detail (0..2)", Range(0, 2)) = 1
        _Fade ("LOD Fade", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-1" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "StarSurface"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Emission;
                float _Scale;
                float _Speed;
                float _Contrast;
                float _Limb;
                float _Detail;
                float _Fade;
            CBUFFER_END
            float _SpaceTime;

            float Hash3(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float Noise3(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash3(i + float3(0, 0, 0)), Hash3(i + float3(1, 0, 0)), f.x),
                                 lerp(Hash3(i + float3(0, 1, 0)), Hash3(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(Hash3(i + float3(0, 0, 1)), Hash3(i + float3(1, 0, 1)), f.x),
                                 lerp(Hash3(i + float3(0, 1, 1)), Hash3(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionHCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionOS = v.positionOS.xyz;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 toCam = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                float mu = saturate(dot(n, toCam));

                float t = _SpaceTime * _Speed;
                float3 p = normalize(i.positionOS) * _Scale;
                // Cells: a smoothstepped octave reads as blobs with lanes between them.
                float g1 = Noise3(p + float3(t, -t * 0.7, t * 0.4));
                float g2 = Noise3(p * 2.3 + float3(-t * 1.3, t, 0));
                float cells = smoothstep(0.3, 0.75, g1) * 0.7 + g2 * 0.3;
                if (_Detail >= 1.5)
                {
                    float g3 = Noise3(p * 5.1 + float3(0, t * 1.9, -t));
                    cells = cells * 0.82 + g3 * 0.18;
                    // Slow, large active regions: a little brighter (faculae) or darker (spot groups).
                    float region = Noise3(normalize(i.positionOS) * 2.2 + t * 0.05);
                    cells *= lerp(0.88, 1.1, region);
                }
                float bright = lerp(1.0 - _Contrast * 0.5, 1.0 + _Contrast * 0.35, cells);

                float limb = 1.0 - _Limb * (1.0 - sqrt(mu));
                half3 tint = lerp(half3(1.0, 0.72, 0.55), half3(1, 1, 1), saturate(mu * 1.6));
                half3 c = _Color.rgb * _Emission * bright * limb * tint;
                return half4(c, saturate(_Fade));
            }
            ENDHLSL
        }
    }
    Fallback Off
}

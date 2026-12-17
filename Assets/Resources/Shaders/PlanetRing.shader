// A planetary ring (or a star belt's dust band) seen from afar, 2026-12-17 — RingVisual.cs.
//
// MESH   a flat annulus in the ring's own plane (object y = the ring normal). uv0.x = 0..1 across the
//        ring (inner -> outer edge), uv0.y = the world-unit radius (for the docking lane below).
// LOOK   _MainTex is a 256 x 1 strip baked from PlanetRing.Profile and the moon gaps: rgb = banding tint,
//        a = optical depth. Lit by the star (_SunPos): the face the sun shines on is bright, the far face
//        glows only where the ring is thin enough to pass light, and a back-lit ring forward-scatters.
//        The PLANET'S SHADOW falls across the ring (a ray from the fragment toward the sun, tested
//        against the planet's sphere). The ring itself casts nothing: no ShadowCaster pass, and the
//        renderer has shadows off — so no shadow-map acne and no square shadow of the annulus.
// LOD    near the camera the sheet fades out (_NearFade: start, end in world units) because the 3D rocks
//        (DebrisRenderer) take over there — except inside the docking lane (radius < _DockR), where no
//        rocks are placed, so the sheet stays.
// Transparent, ZWrite Off, two-sided.
Shader "Planet/Ring"
{
    Properties
    {
        _MainTex ("Profile (rgb tint, a density)", 2D) = "white" {}
        _Color ("Colour", Color) = (0.88, 0.82, 0.7, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.9
        _SunPos ("Sun position (w = 1 to use)", Vector) = (0, 0, 0, 0)
        _PlanetPos ("Planet centre (w = radius, 0 = none)", Vector) = (0, 0, 0, 0)
        _NearFade ("Near fade start, end (world)", Vector) = (6, 15, 0, 0)
        _DockR ("Docking lane radius (world)", Float) = 0
        _Ambient ("Ambient", Range(0, 0.5)) = 0.06
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "PlanetRing"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
            };

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                float _Opacity;
                float4 _SunPos;
                float4 _PlanetPos;
                float4 _NearFade;
                float _DockR;
                float _Ambient;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionHCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(i.uv.x, 0.5));
                float a = tex.a * _Opacity * _Color.a;

                float3 n = normalize(i.normalWS);
                float3 v = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                float light = 1.0;
                if (_SunPos.w > 0.5)
                {
                    float3 l = normalize(_SunPos.xyz - i.positionWS);
                    float nl = dot(n, l), nv = dot(n, v);
                    float lit = sqrt(abs(nl));
                    // Same side as the sun: reflected light. Far side: only what a thin ring lets through.
                    float through = (nl * nv >= 0.0) ? 1.0 : lerp(0.25, 0.9, 1.0 - saturate(tex.a));
                    float forward = pow(saturate(dot(-v, l)), 6.0) * 0.8 * (1.0 - saturate(tex.a) * 0.6);
                    light = lit * through + forward;

                    // The planet's shadow across the ring.
                    if (_PlanetPos.w > 0.0)
                    {
                        float3 oc = _PlanetPos.xyz - i.positionWS;
                        float t = dot(oc, l);
                        if (t > 0.0)
                        {
                            float d2 = dot(oc, oc) - t * t;
                            float r2 = _PlanetPos.w * _PlanetPos.w;
                            light *= lerp(0.04, 1.0, smoothstep(r2 * 0.92, r2 * 1.08, d2));
                        }
                    }
                }
                float3 col = tex.rgb * _Color.rgb * (_Ambient + light);

                // Hand over to the 3D rocks near the camera (not in the docking lane, which has none).
                float dist = distance(_WorldSpaceCameraPos.xyz, i.positionWS);
                float fade = smoothstep(_NearFade.x, _NearFade.y, dist);
                float inLane = 1.0 - smoothstep(_DockR - 0.3, _DockR + 0.3, i.uv.y);
                a *= lerp(fade, 1.0, inLane);

                return half4(col, saturate(a));
            }
            ENDHLSL
        }
    }
    Fallback Off
}

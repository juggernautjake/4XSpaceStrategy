// Far rock specks of a star belt (BeltSpeckle.cs). Each quad is centred on its rock (POSITION, belt-local)
// and grown in view space to max(real size, ~1.5 px), so the whole belt reads as countless small rocks
// from the system view without shimmering. Lit by the star (_SunPos): a speck is brighter seen from the
// star's side (a rough phase law), dims to a dull glint on the far side. Round soft disc per speck.
// Fades out near the camera over _NearFade (start, end) where DebrisRenderer's 3D rocks fade in.
Shader "Debris/BeltSpeckle"
{
    Properties
    {
        _Color ("Belt Colour", Color) = (0.55, 0.5, 0.45, 1)
        _SunPos ("Sun Position (w = 1 to use)", Vector) = (0, 0, 0, 0)
        _NearFade ("Near fade start, end (world)", Vector) = (6, 15, 0, 0)
        _MinPx ("Min Speck Size (px)", Float) = 1.6
        _Bright ("Brightness", Float) = 1.25
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "BeltSpeckle"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 corner : TEXCOORD0; float4 data : TEXCOORD1; };
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 corner : TEXCOORD0;
                float4 col : TEXCOORD1;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _SunPos;
                float4 _NearFade;
                float _MinPx;
                float _Bright;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 cWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 cVS = TransformWorldToView(cWS);
                float dist = max(-cVS.z, 1e-3);
                // World units per pixel at this distance.
                float wpp = 2.0 * dist / (UNITY_MATRIX_P[1][1] * _ScreenParams.y);
                float realR = v.data.x;
                float minR = _MinPx * 0.5 * wpp;
                // Never more than ~2.5 px: a bigger speck reads as an out-of-focus disc, not a rock. Close
                // rocks are DebrisRenderer's job (these fade out there).
                float r = clamp(realR, minR, minR * 1.6);
                // Sub-pixel rocks are dimmed by how much of the speck they would really fill.
                float cover = saturate(realR / minR);
                cVS.xy += v.corner * r;
                o.positionHCS = TransformWViewToHClip(cVS);
                o.corner = v.corner;

                float3 L = _SunPos.w > 0.5 ? normalize(_SunPos.xyz - cWS) : float3(0, 1, 0);
                float3 V = normalize(_WorldSpaceCameraPos.xyz - cWS);
                float phase = 0.25 + 0.75 * saturate(dot(L, V) * 0.5 + 0.5);
                // Rock palette round the belt colour: grey-brown, a little rust or pale stone.
                float3 base = _Color.rgb;
                float3 rust = base * float3(1.15, 0.85, 0.65);
                float3 pale = lerp(base, float3(0.75, 0.73, 0.70), 0.5);
                float3 c = v.data.z < 0.33 ? rust : (v.data.z < 0.66 ? base : pale);
                c *= v.data.y * phase * _Bright;
                float near = _NearFade.y > _NearFade.x ? saturate((dist - _NearFade.x) / (_NearFade.y - _NearFade.x)) : 1.0;
                float a = (0.35 + 0.65 * sqrt(cover)) * near;
                o.col = float4(c, a);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float d = dot(i.corner, i.corner);
                float disc = saturate((1.0 - d) * 5.0);
                if (disc <= 0.001) discard;
                return half4(i.col.rgb, i.col.a * disc);
            }
            ENDHLSL
        }
    }
}

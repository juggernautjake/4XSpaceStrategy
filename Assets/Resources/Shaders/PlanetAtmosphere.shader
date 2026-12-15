// A planet's atmosphere as a LIMB GLOW (2026-12-14), for PlanetAppearance.AddAtmosphere and the
// unidentified-world rim BodyFog paints.
//
// The shell used to be a Sprites/Default sphere: one flat translucent colour over the whole disc, which
// at system zoom read as a tinted coin laid over the planet. Real air is seen edge-on: thin and clear
// looking straight down, bright where the line of sight grazes it at the limb. So the colour here is a
// fresnel term on the shell (1 - N.V, raised to _Power), and it is faded back to nothing at the shell's
// own silhouette (_EdgeSoft) so the halo has a soft outer edge rather than a drawn ring.
//
// _SunPos (xyz = the system's star in world space, w = 1 to use it) lights the day-side limb and leaves
// the night side at _NightFloor, so the glow follows the terminator. w = 0 (a preview stage with no star)
// draws an even rim all the way round.
//
// Blend SrcAlpha One for colour (additive: it only ever brightens), One One for alpha so the halo also
// survives a camera that clears to a TRANSPARENT target (the start menu's showcase planet).
// Loaded from Resources/Shaders, so it ships without an "Always Included Shaders" entry.
Shader "Planet/Atmosphere"
{
    Properties
    {
        // Unused. Present so code that reads Material.mainTexture on every renderer (the menu showcase's
        // teardown, for one) finds a property instead of logging that there is none.
        [HideInInspector] _MainTex ("Unused", 2D) = "black" {}
        [HDR] _Color ("Color", Color) = (0.5, 0.7, 1, 1)
        _Power ("Rim Power", Range(0.5, 8)) = 3
        _Intensity ("Intensity", Range(0, 4)) = 1.2
        _Haze ("Disc Haze", Range(0, 1)) = 0.05
        _EdgeSoft ("Edge Softness", Range(0.01, 0.6)) = 0.16
        _SunPos ("Sun Position (w = 1 to use)", Vector) = (0, 0, 0, 0)
        _NightFloor ("Night-side Floor", Range(0, 1)) = 0.22
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "PlanetAtmosphere"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha One, One One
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
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Power;
                float _Intensity;
                float _Haze;
                float _EdgeSoft;
                float4 _SunPos;
                float _NightFloor;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionHCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 toCam = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                float ndv = saturate(dot(n, toCam));

                // Brightest just inside the shell's edge, nothing AT the edge, little over the disc.
                float rim = pow(1.0 - ndv, _Power) * smoothstep(0.0, _EdgeSoft, ndv);
                float glow = (rim + _Haze) * _Intensity;

                if (_SunPos.w > 0.5)
                {
                    float3 l = normalize(_SunPos.xyz - i.positionWS);
                    // Wrapped a little past the terminator: air scatters light round the limb.
                    float day = saturate(dot(n, l) * 0.6 + 0.45);
                    glow *= lerp(_NightFloor, 1.0, day);
                }

                return half4(_Color.rgb, saturate(glow * _Color.a));
            }
            ENDHLSL
        }
    }
    Fallback Off
}

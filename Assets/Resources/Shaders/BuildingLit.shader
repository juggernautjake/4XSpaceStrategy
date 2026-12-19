// PROCEDURAL BUILDINGS (2026-12-18) — the one material every BuildingModels mesh is drawn with.
//
// Jacob: "We will need to work on the 3D representations of cities and utilities and stuff."
//
// Everything a building looks like is in its VERTICES (see BuildingKit.cs): colour.rgb albedo,
// colour.a gloss, uv0 = (night glow, faction tint weight, constant emission, blink). So one material
// draws a whole city in a draw call per model, GPU-instanced (Graphics.RenderMeshInstanced).
//
//   light      URP main light with its shadows + spherical-harmonics ambient (the battlefield sets both),
//              a little Blinn-Phong specular by gloss and a sky reflection on glass.
//   night      windows glow warm sodium (matching the planet surface's city lights, _CityLights) by
//              _BuildingNight (a GLOBAL float 0..1: the battlefield's hour sets it) — each window cell
//              is on or off by a hash of its position, so a tower is a lit checkerboard, not a stripe.
//   globe      when _GlobeCentre.w = 1 (SurfaceBuildings3D sets it per world, with _SunPos) the light is
//              the system's star and night is the world's own night side, exactly like the globe's lights.
//   tint       the owner's colour (_Tint, alpha = strength) on parts flagged for it (roofs, flags, trim).
//   emission   reactor rings, beacons (blinking), forge vents: always on.
//   lamps      (2026-12-19, globe vehicles) a night glow of 2 or more is a LAMP in the part's own colour
//              (headlights, tail lights, train strips), at strength glow - 1: full at night, faint by day.
//   animation  (2026-12-18 second pass) uv1 = (pivot, mode + phase), uv2 = (axis / rise, speed), only on
//              meshes that move: turbine rotors and radars SPIN, steam and smoke puffs BILLOW (grow, rise,
//              shrink away, loop), plasma and capacitor rings PULSE, pump arms ROCK. Mode codes start at 2,
//              so a mesh without the channels (zeros, or a default w = 1) never moves. Phase is offset per
//              instance (from its position), so a wind farm's rotors don't turn in lock-step. The shadow
//              and depth passes move the same way.
Shader "Buildings/Procedural"
{
    Properties
    {
        _Tint ("Faction Tint (a = strength)", Color) = (1, 1, 1, 0)
        [HDR] _WindowColor ("Window Light", Color) = (1.3, 0.88, 0.44, 1)
        _GlobeCentre ("Globe Centre (w = 1: globe mode)", Vector) = (0, 0, 0, 0)
        _SunPos ("Sun Position (w = 1 to use)", Vector) = (0, 0, 0, 0)
        _Brightness ("Brightness", Range(0.5, 2)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Tint;
            half4 _WindowColor;
            float4 _GlobeCentre;
            float4 _SunPos;
            half _Brightness;
        CBUFFER_END

        float _BuildingNight;   // global (Shader.SetGlobalFloat), 0 day .. 1 night

        float InstancePhase()
        {
            float4x4 o2w = GetObjectToWorldMatrix();
            float3 objPos = float3(o2w._m03, o2w._m13, o2w._m23);
            return frac(sin(dot(floor(objPos * 0.37), float3(12.9898, 78.233, 37.719))) * 43758.5453);
        }

        float3 RotateAbout(float3 v, float3 k, float a)
        {
            float c = cos(a), s = sin(a);
            return v * c + cross(k, v) * s + k * dot(k, v) * (1 - c);
        }

        // Moves an object-space vertex by its animation channels (see the header). Modes: 2 spin, 3 billow,
        // 4 pulse (emission only: nothing to do here), 5 rock.
        void Animate(inout float3 p, inout float3 n, float4 a, float4 b, float instPhase)
        {
            float mode = floor(a.w + 0.001);
            if (mode < 1.5 || mode > 5.5) return;
            float phase = frac(a.w) + instPhase;
            float axisLen2 = dot(b.xyz, b.xyz);
            if (mode < 2.5 || mode > 4.5)
            {
                if (axisLen2 < 1e-8) return;
                float len = sqrt(axisLen2);
                float3 k = b.xyz / len;
                float ang = mode < 2.5
                    ? _Time.y * b.w + phase * 6.2831853
                    : sin((_Time.y * b.w + phase) * 6.2831853) * len * 0.01745329;
                p = a.xyz + RotateAbout(p - a.xyz, k, ang);
                n = RotateAbout(n, k, ang);
            }
            else if (mode < 3.5)
            {
                // a puff: born small at the vent, swells as it rises, thins to nothing at the top
                float t = frac(_Time.y * b.w + phase);
                float s = sqrt(sin(t * 3.14159265)) * (0.45 + 0.85 * t);
                p = a.xyz + (p - a.xyz) * s + b.xyz * t;
            }
        }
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
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float4 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
                float4 uv2 : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half4 color : COLOR;
                float4 data : TEXCOORD2;      // glow, tint, emission, blink
                float4 cellOS : TEXCOORD3;    // object-space position (window cells) + w = instance seed
                half fog : TEXCOORD4;
                float3 pulse : TEXCOORD5;     // 1 = pulsing emission, phase, speed
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                float instPhase = InstancePhase();
                float3 posOS = v.positionOS.xyz, nOS = v.normalOS;
                Animate(posOS, nOS, v.uv1, v.uv2, instPhase);
                VertexPositionInputs p = GetVertexPositionInputs(posOS);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(nOS);
                float pm = floor(v.uv1.w + 0.001);
                o.pulse = float3(abs(pm - 4) < 0.5 ? 1 : 0, frac(v.uv1.w) + instPhase, v.uv2.w);
                o.color = v.color;
                o.data = v.uv0;
                float4x4 o2w = GetObjectToWorldMatrix();
                float3 objPos = float3(o2w._m03, o2w._m13, o2w._m23);
                o.cellOS = float4(v.positionOS.xyz, frac(sin(dot(floor(objPos * 0.37), float3(12.9898, 78.233, 37.719))) * 43758.5453));
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            float Hash3(float3 p)
            {
                return frac(sin(dot(p, float3(12.9898, 78.233, 37.719))) * 43758.5453);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                half3 albedo = i.color.rgb;
                half gloss = i.color.a;

                // Faction tint: keep the part's light and shade, take the owner's hue.
                half tintW = saturate(i.data.y) * _Tint.a;
                half luma = dot(albedo, half3(0.3, 0.59, 0.11));
                albedo = lerp(albedo, _Tint.rgb * (0.35 + 0.75 * luma), tintW);

                float3 L; half3 lightCol; half shadow = 1; half night;
                bool globe = _GlobeCentre.w > 0.5;
                if (globe)
                {
                    L = _SunPos.w > 0.5 ? normalize(_SunPos.xyz - i.positionWS) : normalize(float3(0.4, 0.5, -0.75));
                    float3 up = normalize(i.positionWS - _GlobeCentre.xyz);
                    float nlGeo = dot(up, L);
                    night = 1 - smoothstep(-0.12, 0.05, nlGeo);
                    lightCol = half3(1.15, 1.12, 1.05) * smoothstep(-0.06, 0.18, nlGeo);
                }
                else
                {
                    Light ml = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                    L = ml.direction;
                    lightCol = ml.color * ml.distanceAttenuation;
                    shadow = ml.shadowAttenuation;
                    night = saturate(_BuildingNight);
                }

                half ndl = saturate(dot(n, L));
                half3 ambient = max(SampleSH(n), half3(0.03, 0.03, 0.035));
                if (globe) ambient = half3(0.05, 0.05, 0.06) + ambient * 0.25;
                float3 H = normalize(L + V);
                half specPow = lerp(8.0, 120.0, gloss);
                half spec = pow(saturate(dot(n, H)), specPow) * gloss * 0.6;
                half fres = pow(1 - saturate(dot(n, V)), 4);
                half3 sky = SampleSH(reflect(-V, n));
                half3 col = albedo * (lightCol * ndl * shadow + ambient)
                          + lightCol * spec * shadow * ndl
                          + sky * fres * gloss * 0.35;
                col *= _Brightness;

                // Windows at night: a hash per ~window cell (3 m wide, 3.2 m floors) turns some on.
                half glow = i.data.x;
                if (glow > 1.5)
                    col += i.color.rgb * (glow - 1.0) * 2.0 * max(night, 0.12);
                else if (glow > 0.001 && night > 0.001)
                {
                    // Sample half a metre INSIDE the face: a wall lying exactly on a cell boundary flipped
                    // between two cells per pixel (2026-12-18 play-test: lit walls read as static noise).
                    float3 nOS = TransformWorldToObjectDir(n);
                    float3 cell = floor((i.cellOS.xyz - nOS * 0.5) * float3(0.34, 0.3125, 0.34));
                    float h = Hash3(cell + i.cellOS.w * 17.0);
                    half on = step(0.58, h) * (0.45 + 0.55 * frac(h * 7.13));
                    if (globe) on = 0.55;   // sub-pixel there: an even warm speckle, like the city lights
                    col += _WindowColor.rgb * glow * on * night;
                }
                // Constant emission (+ blink for beacons).
                half e = i.data.z;
                if (e > 0.001)
                {
                    half b = i.data.w > 0.5 ? step(0.55, frac(_Time.y * 0.7 + i.cellOS.w)) : 1;
                    if (i.pulse.x > 0.5) b *= 0.3 + 0.7 * (0.5 + 0.5 * sin((_Time.y * i.pulse.z + i.pulse.y) * 6.2831853));
                    col += i.color.rgb * e * 2.0 * b;
                }
                col = MixFog(col, i.fog);
                return half4(col, 1);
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
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float3 _LightDirection;

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 uv1 : TEXCOORD1; float4 uv2 : TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct VS { float4 positionCS : SV_POSITION; };

            VS vertShadow(A v)
            {
                VS o;
                UNITY_SETUP_INSTANCE_ID(v);
                float3 posOS = v.positionOS.xyz, nOS = v.normalOS;
                Animate(posOS, nOS, v.uv1, v.uv2, InstancePhase());
                float3 p = TransformObjectToWorld(posOS);
                float3 nn = TransformObjectToWorldNormal(nOS);
                float4 c = TransformWorldToHClip(ApplyShadowBias(p, nn, _LightDirection));
                #if UNITY_REVERSED_Z
                    c.z = min(c.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    c.z = max(c.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                o.positionCS = c;
                return o;
            }

            half4 fragShadow(VS i) : SV_Target { return 0; }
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
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            #pragma multi_compile_instancing

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 uv1 : TEXCOORD1; float4 uv2 : TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct VS { float4 positionCS : SV_POSITION; };

            VS vertDepth(A v)
            {
                VS o;
                UNITY_SETUP_INSTANCE_ID(v);
                float3 posOS = v.positionOS.xyz, nOS = v.normalOS;
                Animate(posOS, nOS, v.uv1, v.uv2, InstancePhase());
                o.positionCS = TransformObjectToHClip(posOS);
                return o;
            }

            half4 fragDepth(VS i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack Off
}

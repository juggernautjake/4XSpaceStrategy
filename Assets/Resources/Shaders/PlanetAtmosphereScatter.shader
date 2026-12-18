// A planet's air as LIGHT SCATTERING (2026-12-18), for PlanetAppearance.AddAtmosphere.
//
// Replaces the fresnel limb rim (Planet/Atmosphere, still used for selection glows and fog rims) on real
// atmospheres. Each pixel's view ray is traced through the air shell analytically (ray/sphere), stopping at
// the ground, and the light the air scatters toward the camera is summed over a few samples:
//
//   * density falls off exponentially with height (_ScaleHeight, a fraction of the shell's depth);
//   * sunlight reaching a sample is dimmed by the air between it and the star (a cheap Chapman-style
//     estimate from the sun's angle at that height), so light that crosses the most air (the terminator)
//     loses its blue first and the sunset band comes out warm on its own;
//   * the scattering colour (_Color) is the sky's colour; its complement is what survives the long path,
//     so a blue sky gets an orange sunset and a tan sky a bluish one, as on Mars;
//   * the night side scatters nothing (plus a faint _NightFloor so a world never vanishes outright).
//
// Blend: premultiplied. RGB adds the in-scattered light; alpha is the air's extinction, so the ground
// seen through a thick limb is hazed toward the sky, not just brightened. Alpha also ADDS (One One) so the
// halo survives a camera clearing to a transparent target (the menu showcase).
//
// The shell mesh is drawn front faces from outside and back faces from inside the air (the landed
// surface view); AirShellView switches it. The true air radius is the mesh's radius / _MeshPad: the mesh is a little
// bigger than the air so its flat facets never clip the soft outer edge.
//
// Inputs kept from Planet/Atmosphere for AtmosphereLod: _Fade (cross-fade with the far glow),
// _InnerHaze (close-up quality: more samples' worth of ground haze), _TermStrength (sunset warmth).
Shader "Planet/AtmosphereScatter"
{
    Properties
    {
        [HideInInspector] _MainTex ("Unused", 2D) = "black" {}
        [HDR] _Color ("Sky Colour", Color) = (0.35, 0.6, 1, 1)
        _Intensity ("Intensity", Range(0, 8)) = 2.2
        _Density ("Density", Range(0, 8)) = 1.2
        _ScaleHeight ("Scale Height (fraction of shell)", Range(0.05, 1)) = 0.28
        _PlanetRatio ("Ground radius / air radius", Range(0.5, 0.999)) = 0.926
        _MeshPad ("Mesh radius / air radius", Range(1, 1.2)) = 1.06
        _SunPos ("Sun Position (w = 1 to use)", Vector) = (0, 0, 0, 0)
        _NightFloor ("Night-side Floor", Range(0, 1)) = 0.03
        _Fade ("LOD Fade", Range(0, 1)) = 1
        _GroundVeil ("Veil Over Ground", Range(0, 1)) = 1
        _InnerHaze ("Inner Haze", Range(0, 1)) = 0.2
        _TermColor ("Terminator Tint", Color) = (1, 0.5, 0.25, 1)
        _TermStrength ("Terminator Strength", Range(0, 1)) = 0.5
        _Mie ("Forward Glow (Mie)", Range(0, 1)) = 0.25
        // Set per frame by AirShellView: outside the air, front faces with depth testing (the planet's
        // near side and anything in front hide what they should); inside it, the far side of the shell,
        // always drawn (the shell surrounds the camera).
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "PlanetAtmosphereScatter"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha, One One
            ZWrite Off
            ZTest [_ZTest]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Intensity;
                float _Density;
                float _ScaleHeight;
                float _PlanetRatio;
                float _MeshPad;
                float4 _SunPos;
                float _NightFloor;
                float _Fade;
                float _GroundVeil;
                float _InnerHaze;
                half4 _TermColor;
                float _TermStrength;
                float _Mie;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionHCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            // Ray (origin o, unit dir d) against a sphere at the origin of radius r: entry/exit distances.
            bool Sphere(float3 o, float3 d, float r, out float t0, out float t1)
            {
                float b = dot(o, d);
                float c = dot(o, o) - r * r;
                float disc = b * b - c;
                t0 = 0; t1 = 0;
                if (disc < 0) return false;
                float s = sqrt(disc);
                t0 = -b - s; t1 = -b + s;
                return t1 > 0;
            }

            // Relative air between height h (0 ground .. 1 top, in scale heights H) and space, toward a
            // light at cosine mu from the local zenith: a Chapman-style estimate that grows quickly as the
            // light drops to the horizon, and saturates on the night side.
            float SunDepth(float h01, float mu, float H)
            {
                float dens = exp(-h01 / H);
                float z = degrees(acos(clamp(mu, -1, 1)));
                // Kasten & Young air mass, held finite past the horizon.
                float m = 1.0 / max(mu + 0.50572 * pow(max(96.07995 - z, 0.5), -1.6364), 0.025);
                return dens * min(m, 40.0) * H;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 centre = TransformObjectToWorld(float3(0, 0, 0));
                float meshR = length(TransformObjectToWorld(float3(0.5, 0, 0)) - centre);
                float airR = meshR / _MeshPad;
                float groundR = airR * _PlanetRatio;
                float depth = airR - groundR;

                float3 camWS = _WorldSpaceCameraPos.xyz;
                float3 ro = (camWS - centre) / depth;           // work in units of the shell's depth
                float3 rd = normalize(i.positionWS - camWS);
                float Ra = airR / depth, Rg = groundR / depth;

                float a0, a1;
                if (!Sphere(ro, rd, Ra, a0, a1)) return 0;
                a0 = max(a0, 0);
                float g0, g1;
                bool hitsGround = Sphere(ro, rd, Rg, g0, g1) && g0 > 0;
                float tEnd = hitsGround ? g0 : a1;
                float len = tEnd - a0;
                if (len <= 0) return 0;

                bool sunOn = _SunPos.w > 0.5;
                float3 L = sunOn ? normalize(_SunPos.xyz - centre) : normalize(float3(0.4, 0.5, -0.75));

                // Scattering per unit length per channel: the sky colour, normalised so its brightest
                // channel is 1, scaled by density. Extinction uses the same coefficients.
                float3 sky = max(_Color.rgb, 0.02);
                float3 beta = sky / max(max(sky.r, sky.g), sky.b) * _Density;
                float H = _ScaleHeight;

                const int N = 10;
                float dt = len / N;
                float3 sum = 0;
                float viewDepth = 0;
                [unroll] for (int k = 0; k < N; k++)
                {
                    float t = a0 + (k + 0.5) * dt;
                    float3 p = ro + rd * t;
                    float r = length(p);
                    float h01 = saturate(r - Rg);
                    float dens = exp(-h01 / H);
                    viewDepth += dens * dt;
                    float mu = dot(p / r, L);
                    float sunD = SunDepth(h01, mu, H);
                    // Earth's shadow: past the terminator the sample is unlit (soft over a band).
                    float lit = smoothstep(-0.10, 0.04, mu);
                    float3 trans = exp(-(viewDepth + sunD) * beta);
                    sum += dens * trans * lit * dt;
                }

                float cosT = dot(rd, L);
                float rayleigh = 0.75 * (1 + cosT * cosT);
                float g = 0.76;
                float mie = (1 - g * g) / pow(abs(1 + g * g - 2 * g * cosT), 1.5) * 0.08 * _Mie;

                float3 inscatter = sum * beta * (rayleigh + mie) * _Intensity;
                // Sunset warmth: the extinction above already reddens long paths; this nudges the colour
                // the art direction wants without brightening the day side.
                float term = exp(-pow(dot(normalize(ro + rd * (a0 + len * 0.5)), L), 2) * 14.0) * _TermStrength;
                inscatter = lerp(inscatter, inscatter * _TermColor.rgb * 2.2, saturate(term * 0.6));

                // Faint night glow so the limb never vanishes entirely against black space.
                float nightLimb = (1 - exp(-viewDepth * 0.35)) * _NightFloor;
                inscatter += sky * nightLimb;

                float3 ext = exp(-viewDepth * beta * (0.35 + _InnerHaze));
                float alpha = saturate(1 - dot(ext, float3(0.3333, 0.3333, 0.3334)));
                if (!hitsGround) alpha *= 0.15;     // against space the air should only add light
                // Without a star (a preview stage), light the day side from a fixed angle, softer.
                if (!sunOn) inscatter *= 0.8;

                // Landed (AirShellView sets _GroundVeil < 1): thin the veil over the ground so the map stays
                // clear; the sky along the horizon is untouched.
                if (hitsGround) { inscatter *= _GroundVeil; alpha *= _GroundVeil; }
                inscatter *= _Fade; alpha *= _Fade;
                return half4(inscatter, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

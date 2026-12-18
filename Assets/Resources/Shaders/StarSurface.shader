// A star's SURFACE up close (2026-12-17, stage 4 — StarLod; reworked 2026-12-18 "make the suns look
// cool"). Drawn on a shell a hair outside the star's own sphere and cross-faded in by screen size, so from
// a distance the star is exactly what it always was (an emissive sphere + the Corona quad), and close up
// it boils. Everything is sampled on the shell's OBJECT-space direction, so the pattern turns with the
// star, and offset by _Seed, so no two suns share a face.
//
//   * Granulation: a 3D cellular (Voronoi F1/F2) field — bright domed convection cells with dark
//     intergranular lanes. The cell centres wander inside their cells and each cell brightens and fades
//     on its own clock, so the surface slowly BOILS rather than scrolls. Faded to its mean where a cell
//     is under ~2 px (fwidth), so a mid-distance sun never shimmers.
//   * Supergranulation: at _Detail >= 1.5 (shaderComplexity Full) a second, ~5x coarser cellular field
//     whose borders form the faint bright magnetic network; at Standard a cheap low-frequency mottle.
//   * Hot stars (A/B/O, above ~7000 K) have radiative envelopes and almost no surface convection: the
//     granulation is turned well down and finer there, and they carry no spots.
//   * Sunspots on cool stars (F late/G/K/M): a few seeded spots in the active latitudes, each a dark,
//     reddened umbra inside a filamented penumbra, drifting with differential rotation and slowly growing
//     and decaying. M dwarfs get fewer, bigger starspots. _Spots scales them (0 = none).
//   * Faculae: bright patches on the active regions and the network, visible mainly toward the limb
//     (as on the real Sun), _Faculae scales them.
//   * Limb darkening: the quadratic law I(mu) = 1 - u1(1-mu) - u2(1-mu)^2 with PER-CHANNEL coefficients
//     (blue darkens hardest), so the limb is both dimmer and redder — what makes a disc read as a ball of
//     gas. Weaker on hot stars.
//
// Colour is HDR: _Color (the star's own colour — the Inspector can retint it live) a little re-saturated,
// times a brightness derived from _Emission that keeps the disc centre above the bloom threshold (1.05)
// without driving ACES to flat white, so the star's hue still reads close up. Alpha is _Fade: blended
// over the opaque star sphere, so a half-faded shell is a true cross-fade.
// _Temp is the surface temperature in kelvin (drives spots / granulation / limb law), _Seed a per-star
// offset (StarLod hashes the star's name). Time is _SpaceTime (unscaled, set globally by GraphicsRuntime)
// so a paused game still has a living sun.
// Cost: Standard = one 27-tap cellular field + 3 value noises + <= 3 spots; Full = two cellular fields +
// 4 noises + <= 5 spots. Loaded from Resources/Shaders (StarLod), Shader.Find as the fallback.
Shader "Space/StarSurface"
{
    Properties
    {
        [HideInInspector] _MainTex ("Unused", 2D) = "black" {}
        [HDR] _Color ("Color", Color) = (1, 0.9, 0.7, 1)
        _Emission ("Emission", Range(0, 8)) = 2
        _Scale ("Granule Scale", Range(4, 120)) = 64
        _Speed ("Boil Speed", Range(0, 2)) = 0.12
        _Contrast ("Granule Contrast", Range(0, 1)) = 0.6
        _Limb ("Limb Darkening", Range(0, 1)) = 0.65
        _Detail ("Detail (0..2)", Range(0, 2)) = 1
        _Temp ("Temperature (K)", Range(2000, 45000)) = 5700
        _Seed ("Seed", Range(0, 100)) = 0
        _Spots ("Sunspots", Range(0, 1)) = 1
        _Faculae ("Faculae", Range(0, 1)) = 1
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
            #pragma target 3.5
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
                float4 _MainTex_ST;
                half4 _Color;
                float _Emission;
                float _Scale;
                float _Speed;
                float _Contrast;
                float _Limb;
                float _Detail;
                float _Temp;
                float _Seed;
                float _Spots;
                float _Faculae;
                float _Fade;
            CBUFFER_END
            float _SpaceTime;

            #define TAU 6.2831853

            float Hash3(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            // Three independent 0..1 values per lattice point (no sin: stable on every GPU).
            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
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

            // Cellular field with wandering feature points. Returns (F1, F2, id of the nearest cell).
            // `t` is a phase: each point orbits inside its own cell, so cells reshape and merge over time.
            float3 Cells(float3 x, float t)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                float f1 = 8.0, f2 = 8.0, id = 0.0;
                [unroll] for (int k = -1; k <= 1; k++)
                [unroll] for (int j = -1; j <= 1; j++)
                [unroll] for (int m = -1; m <= 1; m++)
                {
                    float3 g = float3(m, j, k);
                    float3 h = Hash33(i + g);
                    float3 o = 0.5 + 0.36 * sin(t + TAU * h);
                    float3 r = g + o - f;
                    float d = dot(r, r);
                    if (d < f1) { f2 = f1; f1 = d; id = h.x; }
                    else if (d < f2) { f2 = d; }
                }
                return float3(sqrt(f1), sqrt(f2), id);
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
                float m1 = 1.0 - mu;

                float T = _Temp;
                float hot = smoothstep(6800.0, 11000.0, T);      // radiative envelope: little convection
                float t = _SpaceTime * _Speed;
                float3 dn = normalize(i.positionOS);
                float3 seedOff = float3(_Seed * 1.37, _Seed * 0.71, _Seed * 2.13);
                bool full = _Detail >= 1.5;

                // ---- Granulation ----
                float scale = _Scale * lerp(1.0, 1.45, hot);
                float3 p = dn * scale + seedOff;
                // Irregular cell shapes: warp the lookup a little with a slow low-frequency field.
                float w1 = Noise3(dn * 3.1 + seedOff + t * 0.15);
                float3 warp = float3(w1, 1.0 - w1, w1 * w1) - 0.5;
                if (full)
                    warp.y = Noise3(dn * 3.7 - seedOff + t * 0.12) - 0.5;
                float3 c = Cells(p + warp * 0.9, t * 2.0);
                float lane = smoothstep(0.0, 0.42, c.y - c.x);                // dark intergranular lanes (soft)
                float dome = 1.0 - saturate(c.x * 1.15);                       // bright domed centres
                float life = 0.72 + 0.28 * sin(t * 3.0 + c.z * 61.0);          // each cell lives on its own clock
                float gran = lane * (0.5 + 0.5 * dome) * life / 0.58;          // ~1 on average
                // Fade to the mean where a cell shrinks under a couple of pixels: no sparkle at mid range.
                float fw = length(fwidth(p));
                float aa = 1.0 - smoothstep(0.22, 0.6, fw);
                float granAmt = _Contrast * lerp(1.0, 0.3, hot) * aa;
                float bright = lerp(1.0, gran, granAmt);

                // ---- Supergranulation: the bright magnetic network + large mottling ----
                float network = 0.0;
                if (full)
                {
                    float3 s = Cells(dn * scale * 0.19 - seedOff, t * 0.5);
                    network = 1.0 - smoothstep(0.0, 0.12, s.y - s.x);
                    bright *= 1.0 + 0.07 * network * (1.0 - hot);
                }
                float mottle = Noise3(dn * 5.5 + seedOff * 0.5 - t * 0.04);
                bright *= lerp(0.94, 1.05, mottle);
                if (!full) network = smoothstep(0.62, 0.8, mottle) * 0.6;

                // ---- Faculae: bright active-region patches, seen mainly toward the limb ----
                float region = smoothstep(0.52, 0.78, Noise3(dn * 2.4 + seedOff * 0.3 + t * 0.02));
                float facula = region * (0.35 + 0.65 * network) * pow(m1, 1.3) * smoothstep(0.02, 0.2, mu);
                bright *= 1.0 + 0.75 * facula * _Faculae * (1.0 - 0.6 * hot);

                // ---- Sunspots (cool stars only) ----
                float spotK = _Spots * (1.0 - smoothstep(6200.0, 7200.0, T));
                float spotDark = 1.0;      // multiplies brightness
                float umbraW = 0.0;        // how much of the umbra's reddening applies
                if (spotK > 0.01)
                {
                    float big = lerp(1.9, 1.0, saturate((T - 3200.0) / 2600.0));  // M dwarfs: big starspots
                    int count = full ? 5 : 3;
                    [loop] for (int si = 0; si < 5; si++)
                    {
                        if (si >= count) break;
                        float3 h = Hash33(float3(si * 7.13 + 1.0, _Seed * 3.1 + 2.0, 5.7));
                        if (h.z > spotK * (full ? 0.85 : 0.75) * (big > 1.3 ? 0.6 : 1.0)) continue;
                        // Active latitudes (+-8..35 deg), differential rotation: the equator laps the poles.
                        float lat = (0.14 + 0.47 * h.x) * (h.y > 0.5 ? 1.0 : -1.0);
                        float sl = sin(lat);
                        float lon = h.y * TAU + _SpaceTime * 0.004 * (1.0 - 0.45 * sl * sl);
                        float cl = cos(lat);
                        float3 cdir = float3(cl * cos(lon), sl, cl * sin(lon));
                        // Grow and decay over a few minutes.
                        float grow = saturate(sin(_SpaceTime * 0.006 + h.z * 40.0) * 1.4 + 0.45);
                        float rad = lerp(0.035, 0.085, frac(h.x * 13.7)) * big * grow;
                        if (rad < 0.004) continue;
                        float3 dv = dn - cdir;
                        float d = length(dv);                // chord ~= angle for small spots
                        float sd = d / rad;
                        if (sd > 1.25) continue;
                        // Penumbra filaments: radial streaks round the spot.
                        float3 e1 = normalize(cross(cdir, float3(0.0, 1.0, 0.0)) + 1e-4);
                        float3 e2 = cross(cdir, e1);
                        float2 az = float2(dot(dv, e1), dot(dv, e2)) / max(d, 1e-5);
                        float fil = Noise3(float3(az * 9.0, si * 3.3 + t * 0.3));
                        float pen = 1.0 - smoothstep(0.82, 1.05, sd);
                        float umb = 1.0 - smoothstep(0.34, 0.46, sd);
                        float penI = 0.55 + 0.22 * fil;
                        float spot = lerp(1.0, penI, pen);
                        spot = lerp(spot, 0.16, umb);
                        spotDark = min(spotDark, spot);
                        umbraW = max(umbraW, umb);
                    }
                    spotDark = lerp(1.0, spotDark, saturate(spotK * 1.5));
                    umbraW *= saturate(spotK * 1.5);
                }
                bright *= spotDark;

                // ---- Limb darkening, per channel (blue darkens hardest -> the limb reddens) ----
                float lk = _Limb * lerp(1.0, 0.7, hot);
                float3 u1 = lk * float3(0.55, 0.78, 0.98);
                float3 u2 = lk * float3(0.12, 0.08, 0.02);
                float3 ld = saturate(1.0 - u1 * m1 - u2 * m1 * m1);

                // Colour: the star's own, a touch re-saturated so ACES leaves a hue; umbrae run cooler.
                // 2026-12-18 screenshot pass: near-white star colours (a G star is 0.99/0.99/0.85) came out
                // pure white after tonemapping, so the hue is pushed toward an art blackbody ramp by
                // temperature: red-orange M, orange K, warm yellow G, cream F, white A, blue-white O/B.
                float3 ramp = T < 3700 ? float3(1.0, 0.42, 0.18)
                            : T < 5200 ? lerp(float3(1.0, 0.42, 0.18), float3(1.0, 0.62, 0.28), (T - 3700) / 1500)
                            : T < 6000 ? lerp(float3(1.0, 0.62, 0.28), float3(1.0, 0.80, 0.45), (T - 5200) / 800)
                            : T < 7500 ? lerp(float3(1.0, 0.80, 0.45), float3(1.0, 0.95, 0.85), (T - 6000) / 1500)
                            : T < 10000 ? lerp(float3(1.0, 0.95, 0.85), float3(0.85, 0.92, 1.0), (T - 7500) / 2500)
                            : float3(0.62, 0.76, 1.0);
                float3 col = lerp(_Color.rgb, ramp, 0.7);
                float lum = dot(col, float3(0.2126, 0.7152, 0.0722));
                col = max(0.0, lerp(lum.xxx, col, 1.25));
                col *= lerp(float3(1, 1, 1), float3(1.0, 0.62, 0.42), umbraW);

                // Brightness: centre ~1.7 (dim red dwarf) .. ~3.8 (blue giant) — blooms, keeps its colour.
                float e = 0.95 + 0.22 * _Emission;
                float3 rgb = col * e * bright * ld;
                return half4(rgb, saturate(_Fade));
            }
            ENDHLSL
        }
    }
    Fallback Off
}

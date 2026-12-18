// A camera-facing glow QUAD with a living edge (2026-12-17, stage 4 — StarLod / BlackHoleLod; the star
// modes reworked 2026-12-18 "make the suns look cool").
//
// The quad's UV is mapped to a disc: r = 0 at the centre, 1 at the quad's edge. _Limb is the radius of
// the body inside it (the star's visible silhouette, or a black hole's photon ring) in the same units.
//
//   Corona mode (_Ring = 0, _Point = 0): nothing inside the limb (the star covers it). Outside, three
//   layers: a tight bright skin hugging the limb (chromosphere / inner corona), the broad soft K-corona
//   falloff, and low-contrast coronal STREAMERS — broad tapered rays whose density drifts slowly outward
//   and whose pattern turns very slowly. _Streamers 0 gives the smooth glow only (shaderComplexity
//   Simple), 1 the full streamers. _Prom > 0 adds a few PROMINENCES: seeded looping arcs standing on the
//   limb, with plasma knots running down their legs, rising and subsiding over minutes, glowing in a
//   hydrogen-alpha pink mixed with the star's colour. _Prom 0 skips their cost entirely.
//   Colour: the star's own (_Color, HDR) a touch re-saturated, whitening only in the skin at the limb, so
//   the hue survives bloom + ACES instead of everything going to white.
//
//   Ring mode (_Ring = 1): a black hole's lensed glow — a thin hot band at the limb with a swirl moving
//   round it, and a wide dim skirt; nothing inside (the horizon is black there). Unchanged.
//
//   Point mode (_Point = 1): a far-away star as a CRISP coloured point — a small hot core, a short soft
//   halo and a very faint wide glare, no spikes. StarLod sizes this quad to a minimum on-screen size.
//
// Additive (SrcAlpha One) like FX/Additive, HDR so it blooms. _Fade is the LOD cross-fade, _Seed a
// per-star offset so neighbouring suns do not share streamers. Time is _SpaceTime (unscaled, global).
Shader "Space/Corona"
{
    Properties
    {
        [HideInInspector] _MainTex ("Unused", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1, 0.85, 0.6, 1)
        _Limb ("Limb Radius (0..1 of the quad)", Range(0.01, 0.95)) = 0.42
        _Falloff ("Falloff Power", Range(0.5, 6)) = 2.2
        _Streamers ("Streamers", Range(0, 1)) = 1
        _Speed ("Speed", Range(0, 2)) = 0.08
        _Ring ("Ring Mode", Range(0, 1)) = 0
        _Point ("Point Mode", Range(0, 1)) = 0
        _Prom ("Prominences", Range(0, 1)) = 0
        _Seed ("Seed", Range(0, 100)) = 0
        _Fade ("LOD Fade", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "SpaceCorona"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionHCS : SV_POSITION; float2 uv : TEXCOORD0; };

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                float _Limb;
                float _Falloff;
                float _Streamers;
                float _Speed;
                float _Ring;
                float _Point;
                float _Prom;
                float _Seed;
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

            float3 Saturated(float3 c, float k)
            {
                float lum = dot(c, float3(0.2126, 0.7152, 0.0722));
                return max(0.0, lerp(lum.xxx, c, k));
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionHCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = (i.uv - 0.5) * 2.0;
                float r = length(p);
                if (r >= 1.0) return half4(0, 0, 0, 0);

                float t = _SpaceTime * _Speed;
                float edgeFade = 1.0 - smoothstep(0.82, 1.0, r);

                // ---- Point mode: a far star as a crisp coloured point ----
                if (_Point > 0.5)
                {
                    float core = exp(-r * r * 55.0);
                    float halo = exp(-r * 7.5);
                    float glare = pow(1.0 - r, 4.0) * 0.12;
                    float pa = (core + halo * 0.42 + glare) * edgeFade;
                    float3 sc = Saturated(_Color.rgb, 1.35);
                    float3 prgb = lerp(sc, max(sc, _Color.rgb * 0.5 + 0.6), core * 0.55);
                    return half4(prgb, saturate(pa * _Color.a * _Fade));
                }

                float2 dir = r > 1e-4 ? p / r : float2(1, 0);
                float span = max(1e-3, 1.0 - _Limb);
                float x = saturate((r - _Limb) / span);          // 0 at the limb, 1 at the quad edge
                float outside = step(_Limb, r);
                float a;
                float3 rgb = _Color.rgb;

                if (_Ring < 0.5)
                {
                    // Layered glow, fading to exactly nothing at the quad's edge.
                    float skin = exp(-x * 14.0);                  // chromosphere / inner corona
                    float body = pow(1.0 - x, _Falloff);          // K-corona
                    a = skin * 0.55 + body * 0.55;

                    // Streamers: noise round a slowly turning circle (angle only) plus a radial term that
                    // drifts outward with time, so density flows away from the star along each ray.
                    float sa = sin(t * 0.35), ca = cos(t * 0.35);
                    float2 d2 = float2(dir.x * ca - dir.y * sa, dir.x * sa + dir.y * ca);
                    float3 so = float3(_Seed * 0.37, _Seed * 0.91, 0.0);
                    float s1 = Noise3(float3(d2 * 2.4, t * 0.5) + so);
                    float s2 = Noise3(float3(d2 * 6.0, t * 0.8 - x * 2.2) + so * 1.7);
                    float ray = saturate((s1 * 0.75 + s2 * 0.5 - 0.32) * 1.6);
                    ray = ray * ray * (3.0 - 2.0 * ray);
                    float reach = pow(1.0 - x, _Falloff * 0.5);   // rays reach further than the base glow
                    a += _Streamers * ray * reach * 0.42;
                    // A whisper of angular texture in the base glow too, so it is never a flat disc.
                    a *= lerp(1.0, 0.88 + 0.24 * s1, _Streamers);

                    // Prominences: looping arcs standing on the limb.
                    float prom = 0.0;
                    if (_Prom > 0.01)
                    {
                        float ang = atan2(p.y, p.x);
                        int count = _Prom > 0.75 ? 4 : 2;
                        [loop] for (int k = 0; k < 4; k++)
                        {
                            if (k >= count) break;
                            float3 h = Hash33(float3(k * 3.1 + 1.0, _Seed * 1.9 + 4.0, 9.2));
                            float baseAng = h.x * TAU + t * 0.08 * (h.y - 0.5);
                            float halfW = lerp(0.07, 0.2, h.y);                  // footprint half-width, rad
                            float life = saturate(sin(t * 0.25 + h.z * 40.0) * 0.9 + 0.55);
                            float height = _Limb * lerp(0.1, 0.26, h.z) * life;
                            if (height < 1e-3) continue;
                            float da = ang - baseAng;
                            da -= TAU * round(da / TAU);
                            float u = da / halfW;
                            if (abs(u) > 1.15) continue;
                            float y = (r - _Limb) / height;                    // 0 at the limb, 1 at the top
                            float arc = sqrt(saturate(1.0 - u * u));
                            float dd = (y - arc) / (0.11 + 0.12 * (1.0 - arc)); // legs a bit thicker
                            float strand = exp(-dd * dd);
                            // Plasma knots draining down the legs.
                            float knots = 0.45 + 0.9 * Noise3(float3(u * 5.0 - t * 2.5 * sign(u), y * 2.0, h.x * 17.0));
                            float feet = 1.0 - smoothstep(0.9, 1.15, abs(u));
                            prom += strand * knots * feet;
                        }
                        prom *= _Prom * outside;
                    }

                    a = a * outside * edgeFade;
                    float total = a + prom * 0.9;
                    float3 sc = Saturated(_Color.rgb, 1.25);
                    // Whiten only in the skin right at the limb; out in the corona keep the star's hue.
                    float3 glowCol = lerp(sc, _Color.rgb * 1.15, skin * 0.6);
                    float lum = dot(_Color.rgb, float3(0.2126, 0.7152, 0.0722));
                    float3 promCol = lerp(float3(1.0, 0.36, 0.32), sc / max(lum, 1e-3), 0.3) * max(lum, 0.6) * 1.3;
                    rgb = (glowCol * a + promCol * prom * 0.9) / max(total, 1e-4);
                    a = total;
                }
                else
                {
                    // Photon band at the limb, a swirl travelling round it, and a wide dim skirt.
                    float d = (r - _Limb) / max(1e-3, _Limb * 0.18);
                    float band = exp(-d * d);
                    float ang = atan2(p.y, p.x);
                    float swirl = Noise3(float3(cos(ang + t * 3.0) * 2.5, sin(ang + t * 3.0) * 2.5, t));
                    float skirt = pow(1.0 - x, _Falloff) * 0.35 * outside * (1.0 - smoothstep(0.85, 1.0, r));
                    a = band * lerp(1.0, 0.55 + 0.9 * swirl, _Streamers) + skirt;
                    a *= smoothstep(_Limb * 0.8, _Limb, r);      // dark inside: the horizon
                }

                return half4(rgb, saturate(a * _Color.a * _Fade));
            }
            ENDHLSL
        }
    }
    Fallback Off
}

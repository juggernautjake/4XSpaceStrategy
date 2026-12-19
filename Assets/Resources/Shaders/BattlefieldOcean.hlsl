// BATTLEFIELD OCEAN, SHARED (2026-12-18, docs/battle-theatres.md §5, A3).
//
// Jacob: "Work on under water plans and the movement of the waves and the ocean", and earlier "Please
// really work on how water is rendered at every level of play". The battlefield sea used to be a flat
// sheet whose waves lived only in the normal map. This file is the one definition of the moving surface,
// shared by Battlefield/Water (both passes: the sea from above and from below) and Battlefield/Terrain
// (the wet sand the swash leaves on the beach). BattlefieldOcean.cs evaluates exactly the same sum on the
// CPU (HeightAt / NormalAt) so floating things ride the waves the player sees. KEEP THE TWO IN STEP.
//
//   _OceanTex       one texel per battlefield vertex (2 m), from BattlefieldOcean.Bake:
//                     r = the still water surface (metres above the world's sea level, field frame)
//                     g = signed water depth: surface minus ground (negative on the beach)
//                     b = shore travel time: seconds a shallow-water wave takes to reach the shore from
//                         here (0 on land; an eikonal solve with speed sqrt(g h)), so crests near the
//                         shore run parallel to it, slow down and bunch up (wavelength shortens)
//                     a = 0 no water, else 0.1 + 0.9 * openness (1 open sea, ~0 lakes, rivers, pools)
//   OPEN SEA        eight Gerstner waves (_OceanWaveA/B): three swells 40-120 m long from the world's
//                   prevailing wind, five chop waves 3-26 m; each fades in water shallower than a quarter
//                   of its length, and where the camera-following grid is too coarse to hold it (LOD).
//   SHORE SWELL     one more wave whose phase is the shore travel time: it grows as the water shoals
//                   (Green's law, h^-1/4) until it is 0.38 x the depth, then breaks (sharper crest,
//                   foam); past the waterline the SWASH lifts the sheet up the beach and lets it fall
//                   back (fast run-up, slow backwash).
#ifndef BATTLEFIELD_OCEAN_INCLUDED
#define BATTLEFIELD_OCEAN_INCLUDED

TEXTURE2D(_OceanTex); SAMPLER(sampler_OceanTex);
float4 _OceanTexMap;        // uv = worldXZ * xy + zw
float4 _OceanTexInfo;       // 1 / texels, metres per texel, 0, 0
float4 _OceanWaveA[8];      // dir.x, dir.z, k (2 pi / wavelength), amplitude (m)
float4 _OceanWaveB[8];      // omega, Q (Gerstner steepness), phase, 1 = swell (open sea only)
float4 _OceanShore;         // shore omega, shore amplitude in 15 m of water, run-up (m), world y of sea level
float4 _OceanState;         // sea state 0..1, whitecap threshold (Jacobian), on (1), wind angle (rad)
float4 _OceanGrid;          // grid centre x, z (world), centre spacing (m), spacing growth per metre
float _OceanTime;
float _OceanCausticTime;

struct OceanSurf
{
    float3 disp;        // displacement from the still point (m)
    float3 normal;      // surface normal (world)
    float jacobian;     // < ~0.5: the surface folds (whitecaps)
    float crest;        // height above the still surface (m)
    float breaker;      // 0..1 breaking zone of the shore swell
    float phase;        // shore swell phase (radians)
    float baseY;        // still water surface, field metres
    float depth;        // signed water depth (m)
    float open;         // 0 lake/river .. 1 open sea
    float mask;         // 0 no water
};

float4 OceanSample(float2 xz)
{
    float2 uv = xz * _OceanTexMap.xy + _OceanTexMap.zw;
    float4 s = SAMPLE_TEXTURE2D_LOD(_OceanTex, sampler_OceanTex, uv, 0);
    float h = _OceanTexInfo.x * 0.5;
    if (uv.x < h || uv.y < h || uv.x > 1.0 - h || uv.y > 1.0 - h) s.a = 0.0;
    return s;
}

// Small-argument hash (no big sin(), so BattlefieldOcean.HashV on the CPU and every GPU agree).
float OceanHash(float2 p)
{
    float3 p3 = frac(float3(p.x, p.y, p.x) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}
float OceanNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = OceanHash(i), b = OceanHash(i + float2(1, 0)), c = OceanHash(i + float2(0, 1)), d = OceanHash(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// Swash: 0..1 over one shore-swell period: a quick run-up, then a slow backwash.
float OceanSwashShape(float phase)
{
    float u = frac(phase * 0.15915494);
    return u < 0.3 ? smoothstep(0.0, 0.3, u) : 1.0 - smoothstep(0.3, 1.0, u);
}

// The shore swell's phase: travel time to the shore, plus a slow wander along the coast so the sets
// don't land everywhere at once.
float OceanShorePhase(float2 xz, float travel, float t)
{
    return _OceanShore.x * (t + travel) + OceanNoise(xz * 0.013) * 6.2831853;
}

// The surface at the still point xz (world) at time t. `spacing` = metres between grid vertices there
// (waves shorter than ~4 vertices fade out; 0 = exact, as the CPU does).
OceanSurf OceanEvaluate(float2 xz, float t, float spacing)
{
    OceanSurf o = (OceanSurf)0;
    float4 s = OceanSample(xz);
    o.baseY = s.r; o.depth = s.g;
    o.mask = s.a > 0.05 ? 1.0 : 0.0;
    o.open = saturate((s.a - 0.1) / 0.9) * o.mask;
    float h = max(s.g, 0.0);
    float3 disp = 0;
    float sx = 0, sz = 0, jxx = 0, jzz = 0, jxz = 0;
    [unroll] for (int i = 0; i < 8; i++)
    {
        float4 a = _OceanWaveA[i];
        float4 b = _OceanWaveB[i];
        float lambda = 6.2831853 / a.z;
        float amp = a.w * saturate(h / (0.25 * lambda)) * o.mask;
        amp *= b.w > 0.5 ? o.open : lerp(0.2, 1.0, o.open);
        if (spacing > 0.0) amp *= saturate(lambda / (4.0 * spacing) - 1.0);
        float th = a.z * dot(a.xy, xz) - b.x * t + b.z;
        float sn, cs;
        sincos(th, sn, cs);
        disp.xz += b.y * amp * a.xy * cs;
        disp.y += amp * sn;
        float wa = a.z * amp;
        sx += a.x * wa * cs; sz += a.y * wa * cs;
        float qw = b.y * wa * sn;
        jxx += qw * a.x * a.x; jzz += qw * a.y * a.y; jxz += qw * a.x * a.y;
    }
    o.jacobian = (1.0 - jxx) * (1.0 - jzz) - jxz * jxz;
    float ny = 1.0 - (jxx + jzz);

    // Shore swell: crests parallel to the shore (down the travel-time slope), shoaling, breaking.
    float e = _OceanTexInfo.y;
    float2 g = float2(OceanSample(xz + float2(e, 0)).b - OceanSample(xz - float2(e, 0)).b,
                      OceanSample(xz + float2(0, e)).b - OceanSample(xz - float2(0, e)).b) / (2.0 * e);
    float gl = length(g);
    float2 dirS = gl > 1e-5 ? -g / gl : float2(0, 0);
    float wS = (1.0 - smoothstep(6.0, 20.0, h)) * o.open;
    float grow = _OceanShore.y * pow(15.0 / max(h, 0.3), 0.25);
    float cap = 0.38 * h;
    float As = min(grow, cap) * wS;
    float ks = _OceanShore.x * gl;
    if (spacing > 0.0 && ks > 1e-4) As *= saturate(6.2831853 / ks / (4.0 * spacing) - 1.0);
    o.breaker = wS * smoothstep(0.7, 1.0, grow / max(cap, 1e-3));
    float th = OceanShorePhase(xz, s.b, t);
    o.phase = th;
    float p = 1.0 + 2.0 * o.breaker;                       // crests sharpen as they break
    float sn, cs;
    sincos(th, sn, cs);
    float u = max(0.5 + 0.5 * sn, 1e-4);
    float up = pow(u, p);
    float f = 2.0 * up - 1.0;
    float df = p * up / u * cs;                            // d f / d phase
    float Qs = lerp(0.4, 0.9, o.breaker);
    disp.xz += Qs * As * dirS * cs;
    disp.y += As * f;
    // d phase / d xz = -ks * dirS (the phase falls toward the shore)
    sx -= As * df * ks * dirS.x;
    sz -= As * df * ks * dirS.y;

    // Swash on and near the beach: the sheet rides up and drains back.
    float sw = (1.0 - smoothstep(0.3, 1.5, s.g)) * o.mask * lerp(0.15, 1.0, o.open);
    disp.y += _OceanShore.z * OceanSwashShape(th) * sw;

    o.crest = disp.y;
    o.disp = disp;
    o.normal = normalize(float3(-sx, max(ny, 0.05), -sz));
    return o;
}

// Wet sand (Battlefield/Terrain): 0..1 where the swash has just been, fading as the beach drains. The
// level reached now, 0.8 s and 2 s ago (the sand stays dark a moment after the water has gone), and a
// faint damp band up to the highest run-up.
float OceanWetSand(float3 positionWS)
{
    if (_OceanState.z < 0.5) return 0.0;
    float4 s = OceanSample(positionWS.xz);
    if (s.a < 0.05) return 0.0;
    float open = saturate((s.a - 0.1) / 0.9);
    float above = positionWS.y - (_OceanShore.w + s.r);
    if (above < -0.3) return 0.0;
    float run = _OceanShore.z * lerp(0.15, 1.0, open) * (1.0 - smoothstep(0.3, 1.5, s.g));
    if (run < 1e-3) return 0.0;
    float th = OceanShorePhase(positionWS.xz, s.b, _OceanTime);
    float w = _OceanShore.x;
    float l0 = run * OceanSwashShape(th), l1 = run * OceanSwashShape(th - w * 0.8), l2 = run * OceanSwashShape(th - w * 2.0);
    float wet = smoothstep(above - 0.02, above + 0.04, l0);
    wet = max(wet, 0.75 * smoothstep(above - 0.02, above + 0.04, l1));
    wet = max(wet, 0.45 * smoothstep(above - 0.02, above + 0.04, l2));
    wet = max(wet, 0.25 * smoothstep(above - 0.05, above + 0.1, run * 1.05));
    return wet;
}

#endif

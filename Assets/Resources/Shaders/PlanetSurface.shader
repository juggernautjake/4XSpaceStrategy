// THE GLOBE IS THE MAP (2026-12-17, docs/sphere-surface-spec.md §5-7, stages 6-8).
//
// Draws a world's surface grid straight onto its sphere. The cell under a pixel is worked out from
// the OBJECT-SPACE DIRECTION, with the same conventions as SphereGrid (C#). It never uses mesh UVs, so
// the terrain, the picking ray and the plates agree to the pixel whichever sphere mesh is under it
// (the LOD swaps meshes).
//
// TWO LAYOUTS (_GridLayout, set by GlobeSurface from SphereGrid.IsCube):
//   0 LAT/LONG (W = 2H): direction -> (longitude, latitude) -> grid. Longitude wraps; polar caps.
//   1 CUBE-SPHERE (W = 3N, H = 2N atlas): direction -> face (largest |component|) -> equi-angular
//     face coords a, b = atan(dot(d, U) / dot(d, N)) * 4 / pi -> atlas cell. The face table in
//     CubeFace() MUST match SphereGrid.cs (FaceN3 / FaceU / FaceV, atlas column face % 3, row face / 3).
//     Screen derivatives are taken analytically from ddx/ddy of the direction (smooth everywhere) in
//     the pixel's own face frame, so nothing jumps at a seam; filtered samples are clamped inside the
//     face's atlas square so bilinear filtering never borrows texels from an unrelated face.
//
//   _BaseMap      one texel per cell: the cell's finished colour (biome + elevation shade), the same
//                 texture the old globe used, so TerraformRepaint's per-cell fades keep working.
//   _SplitTex     CUT CORNERS (2026-12-18, SphereGrid "CUT CORNERS"): 2 x 2 texels per cell, one per
//                 corner (texel 2 * cell + (east, north)). RGB = the colour the cut shows (GlobeSurface
//                 takes it from the cells across the corner's edges via SphereGrid.CornerCells, so it is
//                 right across cube seams), A = 1 when that corner is cut. A cut corner shows its colour
//                 beyond the line through the corner's two edge midpoints (|f - 0.5|.x + .y > 0.5):
//                 marching squares on the dual grid, so biome edges read as one continuous line.
//   _Splits       1 = draw cut corners; 0 while a TerrainMorph owns _BaseMap (its colours are not
//                 the grid's).
//   _OverlayTex   one texel per cell: the active LENS tint (rgb) and strength (a). Lit like terrain.
//   _MarkTex      one texel per cell: placement footprint / selection marks (rgb, a). Drawn
//                 half-emissive with an inner outline, so they read on the night side too.
//   _Hover        xy = hovered cell, z = 1 when there is one, w = 1 valid / 0 refused.
//   _GridSize     xy = cells (W, H), z = polar cap rows at each pole (0 on a cube).
//   _GridLayout   0 = lat/long, 1 = cube-sphere atlas.
//   _GridAlpha    0..1: grid line strength. C# fades it in by how many pixels a cell covers
//                 (GlobeSurface.LateUpdate), so lines appear as you zoom in: the grid's LOD.
//   _SunPos       xyz = the system's star (w = 1 to use it). Lit like the atmosphere shell, plus
//                 URP's main light for fill, plus ambient.
//   _EmissionMap  the lava glow (PlanetAppearance.ApplyLavaGlow), one texel per cell (grid layout).
//
// Far away (cells a few px or less) the crisp per-cell lookup would shimmer and read as pixel blocks,
// so it fades to a filtered sample with its coordinates nudged by a little 3D noise: from orbit
// coastlines and biome edges read as natural shapes rather than staircases.
//
// LOOK (2026-12-18, Jacob: "make the planets look really good"):
//   _ReliefTex   per cell: R = ground height (water held at shore level), G = water, B = city lights,
//                A = water depth (0 at the shore .. 1 deep; 0 on land).
//                Built by GlobeSurface.RebuildRelief. Bilinear.
//   _Relief      bump strength: the height's screen-space slope tilts the normal (surface gradient,
//                no tangents needed, so it is right on both layouts), plus fine noise relief on land.
//   _Detail      fine colour variation on land, from object-space noise.
//   Light: the star only (no URP main-light fill), a soft terminator warmed by _TermTint, a near-black
//   night side (_Ambient from C#), city lights on the night side, and a sun glint on water.
//
// RELIEF AND RING SHADOW (2026-12-19, docs/surface-view.md "Terrain relief" / "Ring shadow"):
//   _Displaced   1 while the globe wears GlobeRelief's displaced mesh (landed). Its vertices are moved
//                along their own direction, so the cell lookup (from the direction) is unchanged. Then the
//                mesh normal is the terrain's slope (lighting), the terminator and water still use the
//                sphere's own normal (from d), the per-pixel bump (cell relief + fine noise: the hill shading
//                and ground mottling) is added on top at FULL strength, exactly as on the smooth globe, and
//                steep slopes show bare rock.
//   _RingN       xyz = the ring plane's normal (world), w = 1 when this world has a ring.
//   _RingR       x, y = the ring's inner / outer edge (world units from the centre), z = shadow strength.
//   _RingTex     the ring's density strip (RingVisual: a = optical depth, inner -> outer). A ray from the
//                pixel toward the star is cut with the ring plane; where it crosses the ring, the star's
//                light is dimmed by the band's density.
Shader "Planet/Surface"
{
    Properties
    {
        [MainTexture] _BaseMap ("Cell Colours", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _SplitTex ("Cut Corners (2 x 2 per cell)", 2D) = "black" {}
        _OverlayTex ("Lens", 2D) = "black" {}
        _MarkTex ("Marks", 2D) = "black" {}
        _Hover ("Hover Cell", Vector) = (0, 0, 0, 1)
        _GridSize ("Grid (W, H, cap rows)", Vector) = (64, 32, 2, 0)
        _GridLayout ("Grid Layout (0 lat/long, 1 cube)", Float) = 0
        _Splits ("Draw Cut Corners", Float) = 1
        _GridAlpha ("Grid Alpha", Range(0, 1)) = 0
        _GridColor ("Grid Colour", Color) = (0.05, 0.08, 0.1, 1)
        _SunPos ("Sun Position (w = 1 to use)", Vector) = (0, 0, 0, 0)
        _SunStrength ("Sun Strength", Range(0, 3)) = 1.15
        _Ambient ("Ambient", Range(0, 1)) = 0.16
        _Smoothness ("Water Gloss", Range(0, 1)) = 0.15
        [HDR] _EmissionColor ("Emission", Color) = (0, 0, 0, 0)
        _EmissionMap ("Emission Map", 2D) = "black" {}
        _Time2 ("Pulse clock", Float) = 0
        // 2026-12-18 look pass (see LOOK at the bottom of the header).
        _ReliefTex ("Relief (R height, G water, B city lights)", 2D) = "black" {}
        _Relief ("Relief Strength", Range(0, 3)) = 1
        _Detail ("Colour Detail", Range(0, 1)) = 0.5
        _TermTint ("Terminator Tint", Color) = (1, 0.62, 0.42, 1)
        [HDR] _CityLights ("City Lights", Color) = (2.2, 1.5, 0.75, 1)
        _Swell ("Swell (x world wind flip, y strength)", Vector) = (1, 0.6, 0, 0)
        _Displaced ("Relief Mesh (0/1)", Float) = 0
        _RingN ("Ring Normal (w = 1: ringed)", Vector) = (0, 1, 0, 0)
        _RingR ("Ring (inner, outer, shadow)", Vector) = (0, 0, 0, 0)
        _RingTex ("Ring Density Strip", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "PlanetSurface"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 dirOS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
            };

            TEXTURE2D(_BaseMap);     SAMPLER(sampler_BaseMap);
            TEXTURE2D(_SplitTex);    SAMPLER(sampler_SplitTex);
            TEXTURE2D(_OverlayTex);  SAMPLER(sampler_OverlayTex);
            TEXTURE2D(_MarkTex);     SAMPLER(sampler_MarkTex);
            TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);
            TEXTURE2D(_ReliefTex);   SAMPLER(sampler_ReliefTex);
            TEXTURE2D(_RingTex);     SAMPLER(sampler_RingTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float4 _Hover;
                float4 _GridSize;
                float _GridLayout;
                float _Splits;
                float _GridAlpha;
                half4 _GridColor;
                float4 _SunPos;
                float _SunStrength;
                float _Ambient;
                float _Smoothness;
                half4 _EmissionColor;
                float _Time2;
                float _Relief;
                float _Detail;
                half4 _TermTint;
                half4 _CityLights;
                float4 _Swell;
                float _Displaced;
                float4 _RingN;
                float4 _RingR;
            CBUFFER_END

            // Value noise in 3D (hash per lattice point, smooth interpolation), 0..1.
            float Hash3(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }
            float Noise3(float3 x)
            {
                float3 i = floor(x), f = frac(x);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(lerp(Hash3(i), Hash3(i + float3(1, 0, 0)), f.x),
                                 lerp(Hash3(i + float3(0, 1, 0)), Hash3(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(Hash3(i + float3(0, 0, 1)), Hash3(i + float3(1, 0, 1)), f.x),
                                 lerp(Hash3(i + float3(0, 1, 1)), Hash3(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }
            float Fbm3(float3 x)
            {
                float a = 0.5, s = 0;
                [unroll] for (int k = 0; k < 4; k++) { s += a * Noise3(x); x = x * 2.03 + 17.1; a *= 0.5; }
                return s / 0.9375;
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionHCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.dirOS = v.positionOS.xyz;
                return o;
            }

            // Cell-centre lookup: exact texel, no filtering, wrapped in longitude (lat/long only; a
            // cube cell is always inside the atlas).
            half4 CellTex(TEXTURE2D_PARAM(tex, smp), float2 cell)
            {
                float2 size = _GridSize.xy;
                if (_GridLayout < 0.5) cell.x = fmod(cell.x + size.x, size.x);
                cell = clamp(cell, float2(0, 0), size - 1);
                return SAMPLE_TEXTURE2D_LOD(tex, smp, (cell + 0.5) / size, 0);
            }

            // The cube face a direction falls on, with its outward normal N, local east U and local
            // north V. Same table and tie-breaks as SphereGrid.DirFace / FaceN3 / FaceU / FaceV.
            int CubeFace(float3 d, out float3 N, out float3 U, out float3 V)
            {
                float3 a = abs(d);
                if (a.x >= a.y && a.x >= a.z)
                {
                    if (d.x >= 0) { N = float3(1, 0, 0); U = float3(0, 0, 1); V = float3(0, 1, 0); return 0; }
                    N = float3(-1, 0, 0); U = float3(0, 0, -1); V = float3(0, 1, 0); return 2;
                }
                if (a.z >= a.y)
                {
                    if (d.z >= 0) { N = float3(0, 0, 1); U = float3(-1, 0, 0); V = float3(0, 1, 0); return 1; }
                    N = float3(0, 0, -1); U = float3(1, 0, 0); V = float3(0, 1, 0); return 3;
                }
                if (d.y >= 0) { N = float3(0, 1, 0); U = float3(1, 0, 0); V = float3(0, 0, 1); return 4; }
                N = float3(0, -1, 0); U = float3(0, 0, 1); V = float3(1, 0, 0); return 5;
            }

            // The cut-corner texel for in-cell point f: the cell's corner (quadrant) f lies in, from the
            // 2 x 2-per-cell _SplitTex (same wrap and clamp as CellTex).
            half4 CornerTex(float2 cell, float2 f)
            {
                float2 size = _GridSize.xy;
                if (_GridLayout < 0.5) cell.x = fmod(cell.x + size.x, size.x);
                cell = clamp(cell, float2(0, 0), size - 1);
                float2 texel = cell * 2 + step(0.5, f);
                return SAMPLE_TEXTURE2D_LOD(_SplitTex, sampler_SplitTex, (texel + 0.5) / (size * 2), 0);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dirOS);
                float2 size = _GridSize.xy;
                bool cube = _GridLayout > 0.5;

                // Lat/long map coordinate (the lat/long grid, and nothing else on a cube).
                float lon = atan2(d.z, d.x);
                float u = lon / (2.0 * PI);
                u = u < 0 ? u + 1 : u;
                float v = asin(clamp(d.y, -1, 1)) / PI + 0.5;
                float2 g = float2(u, v) * size;           // grid coordinates
                // Derivatives across the date line: u jumps 1 -> 0 there; the wrapped copy does not.
                float2 g2 = float2(frac(u + 0.5), v) * size;
                float2 dgx = ddx(g), dgy = ddy(g);
                float2 dg2x = ddx(g2), dg2y = ddy(g2);
                // The direction's own derivatives: smooth across every seam (taken outside any branch).
                float3 ddX = ddx(d), ddY = ddy(d);
                // Where filtered samples may reach, in grid coordinates (the whole map on lat/long, the
                // pixel's face square on a cube).
                float2 sLo = float2(-1e6, 0.5), sHi = float2(1e6, size.y - 0.5);
                if (cube)
                {
                    float3 N, U, V;
                    int face = CubeFace(d, N, U, V);
                    float fn = size.y * 0.5;          // face size N
                    float dn = max(dot(d, N), 1e-4);
                    float du = dot(d, U), dv = dot(d, V);
                    float ta = du / dn, tb = dv / dn;
                    float2 ab = float2(atan(ta), atan(tb)) * (4.0 / PI);        // -1..1 across the face
                    float2 faceLo = float2(face - (face / 3) * 3, face / 3) * fn;
                    g = faceLo + clamp((ab + 1) * 0.5 * fn, 0, fn - 1e-3);
                    // d(atan(t)) = dt / (1 + t^2), dt = (dot(dd, U) dn - du dot(dd, N)) / dn^2: the
                    // derivative in THIS face's frame, so a quad straddling a seam sees no jump.
                    float2 k = (4.0 / PI) * 0.5 * fn / (float2(1 + ta * ta, 1 + tb * tb) * dn * dn);
                    dgx = k * float2(dot(ddX, U) * dn - du * dot(ddX, N), dot(ddX, V) * dn - dv * dot(ddX, N));
                    dgy = k * float2(dot(ddY, U) * dn - du * dot(ddY, N), dot(ddY, V) * dn - dv * dot(ddY, N));
                    sLo = faceLo + 0.5; sHi = faceLo + fn - 0.5;
                }
                else if (abs(dg2x.x) + abs(dg2y.x) < abs(dgx.x) + abs(dgy.x)) { dgx.x = dg2x.x; dgy.x = dg2y.x; }
                // Filtered (bilinear) samples: lat/long reads by (u, v) as it always has; a cube reads its
                // atlas, held inside the face so filtering never mixes in a face that is not next to it.
                float2 suv = cube ? clamp(g, sLo, sHi) / size : float2(u, v);
                float2 fw = abs(dgx) + abs(dgy);           // cells per pixel, per axis
                float cellPx = 1.0 / max(max(fw.x, fw.y), 1e-5);

                float2 cell = floor(g);
                float2 f = g - cell;

                // ---- terrain colour: crisp cells; a cut corner fades in as a smooth, ROUNDED biome edge
                // (2026-12-20, Jacob: "remove half grid wedges ... smooth/round out the exposed cube
                // corners (textures/looks)"). The cut DATA is unchanged — ground battlefields still read
                // SphereGrid's cut corners (TypeAtPoint) — only the DRAW changed. Instead of a hard
                // diagonal that read as a sharp triangular wedge, the cut corner's colour blends across a
                // soft band straddling the cut line, and the pointed tip at the cell corner is rounded off
                // (a circular arc), so a coast or biome edge reads as one smooth, continuous line with no
                // saw teeth and no wedge point.
                half4 col = CellTex(TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap), cell);
                half4 sp = CornerTex(cell, f);
                bool cutCorner = _Splits > 0.5 && sp.a > 0.5;
                float2 cq = abs(f - 0.5);                                // 0 at centre .. 0.5 at a corner
                float cutD = cq.x + cq.y - 0.5;                          // L1 signed dist to the cut line
                // Round the wedge's point: near the cell corner, pull the boundary back to a circular arc
                // (Euclidean distance) so the sharp tip becomes a smooth curve; away from the tip it stays
                // the straight marching-squares diagonal, keeping biome edges continuous across cells.
                const float cutRound = 0.16;                            // arc radius at the corner, cells
                float cutArc = length(cq - (0.5 - cutRound)) - cutRound;
                float cutSD = (cq.x > 0.5 - cutRound && cq.y > 0.5 - cutRound) ? cutArc : cutD;
                if (cutCorner)
                {
                    // Band: a fixed fraction of a cell (the soft, rounded look) widened to at least ~1px,
                    // so the edge also anti-aliases when zoomed right in. length(fw)*0.7071 ~ one pixel
                    // measured along the diagonal cut line, expressed in cell units.
                    float cutPx = max(length(fw) * 0.7071, 1e-5);
                    float cutBand = max(0.17, cutPx * 1.5);
                    float cutT = smoothstep(-cutBand, cutBand, cutSD);
                    col.rgb = lerp(col.rgb, sp.rgb, cutT);
                }

                // Far away: blend to a filtered sample, its coordinates nudged by noise so region edges
                // read as natural shapes (coasts, forest margins) instead of cell staircases.
                float crisp = saturate((cellPx - 4.0) / 6.0);
                float3 wdir = d * 9.0;
                float2 warp = (float2(Noise3(wdir), Noise3(wdir + 31.7)) - 0.5) * 1.3 + (float2(Noise3(wdir * 3.1 + 5.3), Noise3(wdir * 3.1 + 71.1)) - 0.5) * 0.5;
                float2 wg = cube ? clamp(g + warp, sLo, sHi) : g + warp;
                float2 wuv = cube ? wg / size : float2(frac(wg.x / size.x), clamp(wg.y / size.y, 0.5 / size.y, 1 - 0.5 / size.y));
                half4 relief = SAMPLE_TEXTURE2D_GRAD(_ReliefTex, sampler_ReliefTex, crisp < 1 ? wuv : suv, dgx / size, dgy / size);
                if (crisp < 1)
                {
                    half4 soft = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, wuv, dgx / size, dgy / size);
                    col = lerp(soft, col, crisp);
                }
                col *= _BaseColor;
                float isWater = saturate(relief.g * 1.4 - 0.2);

                // Fine colour variation on land (strongest mid-range; it would only shimmer from afar).
                float detailFade = saturate(cellPx * 0.6) * (1 - isWater) * _Detail;
                float dn1 = Fbm3(d * 70.0);
                col.rgb *= 1 + (dn1 - 0.5) * 0.16 * detailFade;

                // Normals: the mesh's (the terrain slope on the relief mesh; the sphere's, or an asteroid's
                // rock, otherwise) and the sphere's own, which sets the terminator.
                float3 nMesh = normalize(i.normalWS);
                float3 nGeo = nMesh;
                if (_Displaced > 0.5)
                {
                    nGeo = normalize(TransformObjectToWorldNormal(d));
                    // Steep slopes on the relief show bare rock (cliffs, mountain flanks), not the biome.
                    float slope = 1 - saturate(dot(nMesh, nGeo));
                    float rockK = smoothstep(0.1, 0.32, slope) * (1 - isWater) * 0.6;
                    half lum = dot(col.rgb, half3(0.3, 0.59, 0.11));
                    col.rgb = lerp(col.rgb, lum * half3(0.92, 0.86, 0.8) * 0.9 + half3(0.035, 0.03, 0.025), rockK);
                }

                // ---- the lens (overlay), lit with the ground ----
                half4 lens = CellTex(TEXTURE2D_ARGS(_OverlayTex, sampler_OverlayTex), cell);
                col.rgb = lerp(col.rgb, lens.rgb, lens.a * crisp + lens.a * 0.6 * (1 - crisp));

                // ---- relief: tilt the normal by the height's slope (surface gradient) ----
                float3 n = nMesh;
                if (_Relief > 0.001)
                {
                    // In OBJECT space (2026-12-18 fix): the world position of a planet far from the origin
                    // has too little float precision for per-pixel derivatives when zoomed in, so the bump
                    // turned to noise and NaN — black speckles along every coast. The unit direction d
                    // keeps full precision. Sphere radius is 0.5 in object space.
                    float hgt = relief.r * 0.035 + (Fbm3(d * 38.0) - 0.5) * 0.004 * (1 - isWater) * saturate(cellPx * 0.4);
                    hgt *= 0.5 * _Relief;
                    float3 pO = d * 0.5;
                    float3 dpdx = ddx(pO), dpdy = ddy(pO);
                    float dhdx = ddx(hgt), dhdy = ddy(hgt);
                    float3 r1 = cross(dpdy, d), r2 = cross(d, dpdx);
                    float det = dot(dpdx, r1);
                    float3 grad = sign(det) * (dhdx * r1 + dhdy * r2);
                    float3 nO = abs(det) * d - grad * 6.0;
                    float nn = dot(nO, nO);
                    if (nn > 1e-30 && !any(isnan(nO)))
                    {
                        float3 nB = normalize(TransformObjectToWorldNormal(nO * rsqrt(nn)));
                        // On the relief mesh the same bump tilts the real slope (2026-12-19: a third of it read as
                        // flat, untextured cells; the bump is the hill shading and ground mottling).
                        n = _Displaced > 0.5 ? normalize(nMesh + (nB - nGeo)) : nB;
                    }
                }

                // ---- lighting: the star, a soft warm terminator, a dark night ----
                float sun = 0;
                float3 Lw = float3(0.4, 0.5, -0.75);
                float day = 1;
                if (_SunPos.w > 0.5) Lw = normalize(_SunPos.xyz - i.positionWS);
                float nlGeo = dot(nGeo, Lw);
                // The terminator is soft (air scatters light a little round it) and set by the sphere,
                // so a bump can't light a slope on the night side.
                day = smoothstep(-0.06, 0.18, nlGeo);
                float nl = saturate(dot(n, Lw) * 0.85 + 0.15);
                // Ring shadow: from this point toward the star, through the ring plane.
                float ringSh = 1;
                if (_RingN.w > 0.5)
                {
                    float3 relW = mul((float3x3)GetObjectToWorldMatrix(), i.dirOS);   // from the centre, no translation
                    float ln = dot(Lw, _RingN.xyz);
                    if (abs(ln) > 1e-4)
                    {
                        float tR = -dot(relW, _RingN.xyz) / ln;
                        if (tR > 0)
                        {
                            float rr = length(relW + Lw * tR);
                            float ru = (rr - _RingR.x) / max(_RingR.y - _RingR.x, 1e-5);
                            if (ru > 0 && ru < 1)
                                ringSh = 1 - SAMPLE_TEXTURE2D_LOD(_RingTex, sampler_RingTex, float2(ru, 0.5), 0).a * _RingR.z;
                        }
                    }
                }
                sun = nl * day * ringSh * (_SunPos.w > 0.5 ? _SunStrength : 0.85);
                // Low sun reddens: light crossing the most air.
                half3 warm = lerp(_TermTint.rgb, half3(1, 1, 1), smoothstep(0.0, 0.35, nlGeo));
                float3 V = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                float3 Hh = normalize(Lw + V);
                float3 lit = col.rgb * (_Ambient + sun * warm);

                // ---- WATER (2026-12-18, Jacob: "really work on how water is rendered at every level of
                // play"). relief.a = depth (0 shore .. 1 deep, GlobeSurface). From orbit: depth colour
                // (turquoise shelves, dark deeps), a broad sun-glint patch and a sky-tinted Fresnel rim.
                // Closer in: moving wave facets break the glint into glitter, and a foam line works the
                // shore. Waves fade in with the cell's size on screen so nothing shimmers from afar.
                if (isWater > 0.001)
                {
                    float depthW = saturate(relief.a);
                    float t = _Time.y;
                    // Depth colour from the cell's own sea colour, so alien seas keep their hue.
                    half3 shallow = col.rgb * 1.55 + half3(0.02, 0.07, 0.06);
                    half3 deep = col.rgb * 0.62;
                    half3 seaCol = lerp(shallow, deep, smoothstep(0.0, 0.8, depthW));
                    lit = lerp(lit, seaCol * (_Ambient + sun * warm), isWater * 0.75);

                    // Wave normal: noise slope on the sphere (object space -> world), two octaves drifting.
                    // Sized to the grid (about three waves a cell) and faded in by how many pixels a wave
                    // covers, so it never goes finer than a pixel (that read as white salt from orbit).
                    float cellsPerRad = cube ? size.y * 0.5 * 2.0 / PI : size.y / PI;
                    float f1 = cellsPerRad * 3.0, f2 = f1 * 2.7;
                    float px1 = cellPx / 3.0;
                    float amp1 = saturate((px1 - 4.0) / 8.0), amp2 = saturate((px1 / 2.7 - 4.0) / 8.0);
                    float waveAmp = amp1;
                    float3 nW = nGeo;
                    if (amp1 > 0.001)
                    {
                        float3 p1 = d * f1 + float3(t * 0.35, t * 0.22, -t * 0.28);
                        float3 p2 = d * f2 + float3(-t * 0.6, t * 0.45, t * 0.5);
                        const float e = 0.3;
                        float b1 = Noise3(p1), b2 = Noise3(p2);
                        float3 gr = amp1 * float3(Noise3(p1 + float3(e, 0, 0)) - b1, Noise3(p1 + float3(0, e, 0)) - b1, Noise3(p1 + float3(0, 0, e)) - b1)
                                  + amp2 * 0.5 * float3(Noise3(p2 + float3(e, 0, 0)) - b2, Noise3(p2 + float3(0, e, 0)) - b2, Noise3(p2 + float3(0, 0, e)) - b2);
                        float3 gw = TransformObjectToWorldDir(gr, false);
                        gw -= nGeo * dot(gw, nGeo);
                        nW = normalize(nGeo - gw * (0.6 * lerp(0.4, 1.0, depthW)));
                    }

                    // Long swell (2026-12-18, Jacob: "Work on ... the movement of the waves and the ocean"):
                    // crests across the latitude lines, running with the world's prevailing wind (west in
                    // the tropics and polar caps, east in the mid-latitudes, flipped per world by
                    // _Swell.x = BattlefieldOcean.GlobeSwell, the same wind the battlefield's waves run
                    // with). A whole number of crests round the equator (no seam at the date line); faded in
                    // by pixel size like the chop, so no sub-pixel glitter from afar.
                    float cosLat = sqrt(saturate(1.0 - d.y * d.y));
                    float latA = asin(saturate(abs(d.y)));
                    float bandS = latA < 0.52 ? -1.0 : (latA < 1.05 ? 1.0 : -1.0);
                    float bandFade = smoothstep(0.0, 0.07, abs(latA - 0.52)) * smoothstep(0.0, 0.07, abs(latA - 1.05)) * saturate(cosLat * 4.0);
                    float nS = max(1.0, round(f1 * 2.5));
                    float swellPx = cellPx * (2.0 * PI / nS) * cellsPerRad * cosLat;
                    float ampS = saturate((swellPx - 6.0) / 10.0) * bandFade * _Swell.y;
                    if (ampS > 0.001)
                    {
                        float ph = nS * lon + Noise3(d * f1 * 0.35) * 2.5 - bandS * _Swell.x * t * 0.6;
                        float3 eW = TransformObjectToWorldDir(float3(-d.z, 0.0, d.x) / max(cosLat, 1e-3), true);
                        eW -= nGeo * dot(eW, nGeo);
                        nW = normalize(nW - eW * (cos(ph) * 0.35 * ampS * lerp(0.5, 1.0, depthW)));
                        waveAmp = max(waveAmp, ampS * 0.6);
                    }

                    // Sky reflection: Fresnel, blue by day, warm at the terminator, gone at night.
                    float fres = 0.02 + 0.98 * pow(1 - saturate(dot(nW, V)), 5);
                    half3 skyC = lerp(_TermTint.rgb * 0.55, half3(0.42, 0.6, 0.86), smoothstep(0.0, 0.35, nlGeo)) * day;
                    lit = lerp(lit, skyC * (0.35 + 0.65 * sun), fres * 0.55 * isWater);

                    // Sun: a broad glint patch (a rough sea seen from orbit) plus sharp glitter on the facets.
                    float nhG = saturate(dot(nGeo, Hh));
                    float nhW = saturate(dot(nW, Hh));
                    float glint = pow(nhG, 90) * 0.22 + pow(nhG, 700) * 1.2
                                + pow(nhW, 160) * 0.45 * waveAmp;
                    lit += glint * (0.3 + _Smoothness) * isWater * day * ringSh * warm * (0.6 + fres);

                    // Shore foam, once cells are big enough on screen to hold it.
                    float foamFade = saturate((cellPx - 5.0) / 12.0);
                    if (foamFade > 0.001)
                    {
                        float band = 1 - smoothstep(0.0, 0.14 + 0.05 * sin(t * 0.9 + Noise3(d * cellsPerRad) * 6.0), depthW);
                        float fn = Noise3(d * cellsPerRad * 7.0 + float3(t * 0.2, -t * 0.15, t * 0.1)) * 0.6 + Noise3(d * cellsPerRad * 2.5 - t * 0.1) * 0.6;
                        float foam = band * smoothstep(0.55, 0.85, fn) * foamFade * isWater * saturate(isWater * 3.0);
                        lit = lerp(lit, half3(0.92, 0.95, 0.97) * (_Ambient + sun * warm), foam * 0.85);
                    }
                }
                // Night side: city lights in warm sodium colours, flickering faintly by district.
                float night = 1 - smoothstep(-0.12, 0.05, nlGeo);
                float cityGlow = relief.b * night;
                if (cityGlow > 0.001)
                {
                    float spots = smoothstep(0.35, 0.8, Noise3(d * 220.0)) * 0.8 + 0.2;
                    lit += _CityLights.rgb * cityGlow * spots;
                }

                // ---- grid lines (LOD-faded by C#; also by cell size on screen) ----
                float lineFade = _GridAlpha * saturate((cellPx - 5) / 10);
                if (lineFade > 0.001)
                {
                    float2 edge = min(f, 1 - f) / max(fw, 1e-5);     // px to the nearest cell edge
                    float ln = 1 - saturate(min(edge.x, edge.y) - 0.35);
                    // (2026-12-20) The diagonal cut line is no longer drawn: the grid reads as clean square
                    // cells, and the biome edge itself is the smooth rounded colour blend above, so there
                    // are no wedge lines inside a cell.
                    // Lines darken the ground rather than paint a colour, so they fade with the night side.
                    lit = lerp(lit, lit * 0.35 + _GridColor.rgb * saturate(_Ambient + sun), ln * lineFade * 0.55);
                }

                // ---- polar caps: a faint hatch once the grid shows ----
                float capRows = _GridSize.z;
                if (!cube && capRows > 0 && (cell.y < capRows || cell.y >= size.y - capRows) && lineFade > 0.001)
                {
                    float hatch = step(0.5, frac((g.x + g.y) * 0.5));
                    lit = lerp(lit, lit * 0.82 + 0.04, hatch * lineFade * 0.5);
                }

                // ---- marks (footprint, selection): half emissive, with an inner border ----
                half4 mk = CellTex(TEXTURE2D_ARGS(_MarkTex, sampler_MarkTex), cell);
                if (mk.a > 0.001)
                {
                    float2 edge = min(f, 1 - f);
                    float border = 1 - smoothstep(0.06, 0.16, min(edge.x, edge.y));
                    float a = mk.a * (0.45 + 0.55 * border);
                    lit = lerp(lit, mk.rgb * (0.55 + 0.45 * saturate(sun + _Ambient + 0.3)), a);
                }

                // ---- the hovered cell: a bright outline ----
                if (_Hover.z > 0.5)
                {
                    float2 hc = _Hover.xy;
                    float dx = abs(cell.x - hc.x);
                    if (!cube) dx = min(dx, size.x - dx);   // lat/long wraps east-west; a cube compares cells
                    if (dx < 0.5 && abs(cell.y - hc.y) < 0.5)
                    {
                        float2 edge = min(f, 1 - f);
                        float o = 1 - smoothstep(0.04, 0.12, min(edge.x, edge.y));
                        float pulse = 0.75 + 0.25 * sin(_Time2 * 6);
                        half3 hcCol = _Hover.w > 0.5 ? half3(0.9, 1, 0.95) : half3(1, 0.35, 0.3);
                        lit = lerp(lit, hcCol, o * pulse);
                        lit += hcCol * 0.06;
                    }
                }

                // ---- lava glow ----
                half3 emis = SAMPLE_TEXTURE2D_GRAD(_EmissionMap, sampler_EmissionMap, suv, dgx / size, dgy / size).rgb * _EmissionColor.rgb;
                lit += emis;

                return half4(lit, 1);
            }
            ENDHLSL
        }

        // Depth for URP's depth prepass / depth texture, so post effects and soft particles see the globe.
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex dvert
            #pragma fragment dfrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 dvert(float4 p : POSITION) : SV_POSITION { return TransformObjectToHClip(p.xyz); }
            half dfrag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack Off
}

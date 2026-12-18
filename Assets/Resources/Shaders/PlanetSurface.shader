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
//   _SplitTex     one texel per cell: RGB = the cut corner's colour (GlobeSurface computes it from the
//                 cell across the cut, through SphereGrid.Step, so it is right across cube seams),
//                 A = split code (SphereGrid CellSplit) x 50 / 255.
//   _Splits       1 = draw split corners; 0 while a TerrainMorph owns _BaseMap (its colours are not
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
// Far away (a cell under ~1.5 px) the crisp per-cell lookup would shimmer, so it fades to a
// filtered sample: the planet still shows its biome regions from orbit, without the noise.
Shader "Planet/Surface"
{
    Properties
    {
        [MainTexture] _BaseMap ("Cell Colours", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _SplitTex ("Split Codes", 2D) = "black" {}
        _OverlayTex ("Lens", 2D) = "black" {}
        _MarkTex ("Marks", 2D) = "black" {}
        _Hover ("Hover Cell", Vector) = (0, 0, 0, 1)
        _GridSize ("Grid (W, H, cap rows)", Vector) = (64, 32, 2, 0)
        _GridLayout ("Grid Layout (0 lat/long, 1 cube)", Float) = 0
        _Splits ("Draw Split Corners", Float) = 1
        _GridAlpha ("Grid Alpha", Range(0, 1)) = 0
        _GridColor ("Grid Colour", Color) = (0.05, 0.08, 0.1, 1)
        _SunPos ("Sun Position (w = 1 to use)", Vector) = (0, 0, 0, 0)
        _SunStrength ("Sun Strength", Range(0, 3)) = 1.15
        _Ambient ("Ambient", Range(0, 1)) = 0.16
        _Smoothness ("Water Gloss", Range(0, 1)) = 0.15
        [HDR] _EmissionColor ("Emission", Color) = (0, 0, 0, 0)
        _EmissionMap ("Emission Map", 2D) = "black" {}
        _Time2 ("Pulse clock", Float) = 0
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
            CBUFFER_END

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

            bool InHalf(int code, float2 f)
            {
                // 1 NE, 2 NW, 3 SE, 4 SW (x east, y north), as SphereGrid.InSplitHalf.
                if (code == 1) return f.x + f.y > 1;
                if (code == 2) return f.y > f.x;
                if (code == 3) return f.y < f.x;
                if (code == 4) return f.x + f.y < 1;
                return false;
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

                // ---- terrain colour: crisp cells with sloped corners ----
                half4 col = CellTex(TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap), cell);
                half4 sp = CellTex(TEXTURE2D_ARGS(_SplitTex, sampler_SplitTex), cell);
                int code = _Splits > 0.5 ? (int)round(sp.a * 255.0 / 50.0) : 0;
                bool half2 = code > 0 && InHalf(code, f);
                if (half2) col = half4(sp.rgb, col.a);

                // Far away: blend to a filtered sample so sub-pixel cells don't shimmer.
                float crisp = saturate((cellPx - 0.8) / 1.2);
                if (crisp < 1)
                {
                    half4 soft = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, suv, dgx / size, dgy / size);
                    col = lerp(soft, col, crisp);
                }
                col *= _BaseColor;

                // ---- the lens (overlay), lit with the ground ----
                half4 lens = CellTex(TEXTURE2D_ARGS(_OverlayTex, sampler_OverlayTex), cell);
                col.rgb = lerp(col.rgb, lens.rgb, lens.a * crisp + lens.a * 0.6 * (1 - crisp));

                // ---- lighting: the star, URP's main light as fill, ambient ----
                float3 n = normalize(i.normalWS);
                float sun = 0;
                if (_SunPos.w > 0.5)
                {
                    float3 L = normalize(_SunPos.xyz - i.positionWS);
                    sun = saturate(dot(n, L)) * _SunStrength;
                    // A little gloss on water-coloured (blue-dominant) ground, toward the camera.
                    float3 V = normalize(_WorldSpaceCameraPos.xyz - i.positionWS);
                    float3 H = normalize(L + V);
                    float water = saturate((col.b - max(col.r, col.g)) * 4);
                    sun += pow(saturate(dot(n, H)), 60) * _Smoothness * water * 2;
                }
                else sun = 0.85;
                Light ml = GetMainLight();
                float fill = saturate(dot(n, ml.direction)) * 0.18 * dot(ml.color, float3(0.3, 0.5, 0.2));
                float3 lit = col.rgb * (_Ambient + sun + fill);

                // ---- grid lines (LOD-faded by C#; also by cell size on screen) ----
                float lineFade = _GridAlpha * saturate((cellPx - 5) / 10);
                if (lineFade > 0.001)
                {
                    float2 edge = min(f, 1 - f) / max(fw, 1e-5);     // px to the nearest cell edge
                    float ln = 1 - saturate(min(edge.x, edge.y) - 0.35);
                    // The diagonal of a split cell, fainter.
                    if (code > 0)
                    {
                        float diag = (code == 1 || code == 4) ? abs(f.x + f.y - 1) : abs(f.y - f.x);
                        float dpx = diag / max(length(fw) * 0.7071, 1e-5);
                        ln = max(ln, (1 - saturate(dpx - 0.35)) * 0.45);
                    }
                    lit = lerp(lit, _GridColor.rgb, ln * lineFade * 0.55);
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
                    lit = lerp(lit, mk.rgb * (0.55 + 0.45 * saturate(sun + _Ambient)), a);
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

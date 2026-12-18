using UnityEngine;

// Renders a planet's surface to a point-filtered Texture2D for the detailed map view.
// It samples the SAME deterministic noise field as the low-res grid (just far more densely, with
// extra octaves), so the continents and oceans line up exactly between the two views — the detailed
// version simply resolves finer coastlines and features. Ore-bearing areas are tinted so mineral
// regions are visible.
public static class SurfaceTextureRenderer
{
    // ---- On terrain colour ----
    // Terrain renders at FULL vibrance in every view — the map, the build grid and the 3D globes all get
    // the same colours TerrainColorMap defines, untouched.
    //
    // There used to be a MapTone() here that desaturated each map pixel 30% toward its own grey and
    // lifted it 28% toward white. Its job was to make the terrain recede so that placed structures — the
    // only saturated things left — read as the foreground. That worked, but it paid for the figure by
    // damaging the ground: every biome on every map view was permanently washed out, and a map's whole
    // job is to show you the ground.
    //
    // It's gone because structures no longer need it. They're drawn Vivid AND carry a thin black outline
    // (PlanetViewWindow.OutlineFootprint), and an outline separates figure from ground without touching
    // the ground at all — which is what an outline is for. Layering a global desaturation on top of that
    // would now be paying the cost twice for a separation already achieved.
    //
    // If structures ever stop reading clearly, the fix belongs on the structure: a heavier outline, a
    // drop shadow, anything local. Not another pass over every terrain pixel on the planet.

    // ============================================================================================
    // GRID-RESOLUTION render: EXACTLY ONE TEXEL PER GRID CELL.
    //
    // Reads body.surface.tiles DIRECTLY rather than re-sampling the noise field at a resolution that
    // ought to match. That's a stronger guarantee than matching numbers: the terrain you see IS the grid
    // the placement code tests against, so a tile and a footprint cell cannot drift apart even if
    // somebody changes the dimensions later.
    //
    // Build() below now samples at the same resolution (both take it from MapMetrics), so the two agree
    // — but only this one agrees BY CONSTRUCTION. Prefer it for anything you can build on.
    // ============================================================================================
    public static Texture2D BuildGrid(CelestialBody body)
    {
        if (body?.surface == null) return null;
        int w = body.surface.width, h = body.surface.height;

        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,   // hard cell edges: each texel reads as one buildable tile
            // Repeat, not Clamp: the map is a cylinder, so u=1 must blend into u=0. Under Clamp the edge
            // texel blends with itself and the join shows as a faint line on the 3D globe.
            wrapMode = TextureWrapMode.Repeat
        };

        var pixels = new Color32[w * h];
        FillGrid(body, pixels);
        tex.SetPixels32(pixels);
        tex.Apply();
        return tex;
    }

    /// Every cell's BuildGrid colour into `pixels` (w*h, row-major). Shared by BuildGrid and the
    /// terraform repaint (TerraformRepaint), which keeps its own buffer and texture per globe.
    public static void FillGrid(CelestialBody body, Color32[] pixels)
    {
        int w = body.surface.width, h = body.surface.height;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                pixels[y * w + x] = GridColor32(body, body.surface.tiles[x, y], x, y);
    }

    // ============================================================================================
    // A CUBE-SPHERE GRID AS A LAT/LONG PICTURE (2026-12-18, docs/cube-sphere-plan.md)
    //
    // The globe shader reads a grid texture in whatever layout the grid is (GlobeSurface). Anything else
    // that wraps a texture round a plain UV sphere (URP/Lit when the surface shader is missing) needs an
    // equirectangular map. On a lat/long grid that IS the grid texture; on a cube each texel (u, v) is
    // looked up through SphereNoise.Dir -> SphereGrid.CellAt. The texel -> cell table is the costly part
    // (trig per texel), so it is built once per grid size and kept.
    // ============================================================================================

    static int llW = -1, llH = -1, llTw, llTh;
    static int[] llIndex;

    /// Texel -> cell index (y * W + x) table for a W x H cube grid drawn as a tw x th lat/long map.
    public static int[] LatLongIndex(int w, int h, out int tw, out int th)
    {
        int n = SphereGrid.FaceN(w);
        if (llIndex == null || llW != w || llH != h)
        {
            llTw = 4 * n; llTh = 2 * n;   // the cube's own equatorial resolution
            var idx = new int[llTw * llTh];
            for (int y = 0; y < llTh; y++)
                for (int x = 0; x < llTw; x++)
                {
                    var c = SphereGrid.CellAt(w, h, SphereNoise.Dir((x + 0.5f) / llTw, (y + 0.5f) / llTh));
                    idx[y * llTw + x] = c.y * w + c.x;
                }
            llIndex = idx; llW = w; llH = h;
        }
        tw = llTw; th = llTh;
        return llIndex;
    }

    /// A grid's per-cell colours (W x H, row-major) as an equirectangular texture. Lat/long grids are
    /// already one, so they come back as a straight copy.
    public static Texture2D LatLongTexture(Color32[] cells, int w, int h)
    {
        if (cells == null || cells.Length != w * h) return null;
        Color32[] px = cells; int tw = w, th = h;
        if (SphereGrid.IsCube(w, h))
        {
            var idx = LatLongIndex(w, h, out tw, out th);
            px = new Color32[tw * th];
            for (int i = 0; i < px.Length; i++) px[i] = cells[idx[i]];
        }
        var tex = new Texture2D(tw, th, TextureFormat.RGBA32, false)
        {
            name = "SurfaceLatLong", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat
        };
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    /// BuildGrid's picture as a lat/long (equirectangular) texture, for a plain UV-mapped sphere.
    public static Texture2D BuildLatLong(CelestialBody body)
    {
        if (body?.surface == null) return null;
        int w = body.surface.width, h = body.surface.height;
        var cells = new Color32[w * h];
        FillGrid(body, cells);
        return LatLongTexture(cells, w, h);
    }

    /// One cell's colour on the one-texel-per-cell grid render (globe, thumbnails, moon panes).
    /// Without coordinates there is no per-cell variation (kept for callers that have none).
    public static Color32 GridColor32(CelestialBody body, TerrainTile tile) => GridColor32(body, tile, -1, -1);

    /// ...and with them: the cell's place on the map adds the broad colour variation and, on a gas
    /// giant, the fine cloud banding (CellMod). FillGrid and the terraform repaint both come through here.
    public static Color32 GridColor32(CelestialBody body, TerrainTile tile, int x, int y)
    {
        if (tile == null) return new Color32(0, 0, 0, 255);

        // Per-type colour, so every terrain type stays clearly distinguishable...
        Color c = TerrainColorMap.Get(tile.type);

        // ...and then, on a gas giant only, moved round the wheel by that world's own tint. The
        // table is keyed on terrain type and so cannot tell one giant from another; this is the
        // only place the BODY gets a say. Banding, storms and the per-tile jitter are all
        // structure and survive untouched — see GasGiantPalette.
        c = GasGiantPalette.Apply(body, c, tile.type);

        // The same per-tile shade jitter the detailed map uses, so the two views still look
        // like the same world — just at different fidelity. Times the ELEVATION shade, so the
        // globe and the thumbnails show the same relief the map does.
        float b = Mathf.Lerp(0.86f, 1.12f, tile.shade) * ElevationShade(body, tile.elevation);
        float mr = 1f, mg = 1f, mb = 1f;
        if (x >= 0 && y >= 0 && body?.surface != null)
            CellMod(body, tile, x, y, body.surface.width, body.surface.height,
                    MacroNoise.For(body, body.surface.width, body.surface.height), out mr, out mg, out mb);
        c = new Color(c.r * b * mr, c.g * b * mg, c.b * b * mb, 1f);

        // NO ore tint here — deliberately.
        //
        // This texture is the TERRAIN, and it is used by the planet map, the moon panes, the moon
        // thumbnails, the 3D globe and the loading screen alike. Tinting ore into it meant named
        // deposits speckled across every one of those views at all times, which both muddied the
        // terrain read and gave away a world's mineral wealth at a glance from anywhere.
        // Deposits are drawn on the OVERLAY layer instead, under the Mineral Index — see
        // PlanetViewWindow.RefreshOverlay. One place, one rule, and the globe gets it for free.
        return new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
    }

    // ============================================================================================
    // GRID render WITH BIOME TEXTURE: N x N texels per grid cell, still exactly one CELL per cell.
    //
    // Same tiles, same colours, same shade jitter as BuildGrid — the only difference is that each cell
    // is filled with its biome's grain (TerrainTextureMap) instead of one flat texel. The ONE-TO-ONE
    // RULE in MapMetrics is untouched: the texture is a picture of the grid at N times the resolution,
    // and nothing measures it. It is assigned to a RawImage whose UVs run 0..1 either way, so the map's
    // on-screen size, its zoom, its overlays and every footprint test are unaffected — verified by the
    // fact that `mapTex` is written to `mapImage.texture` and never read, measured or sampled back.
    //
    // WHY THIS IS A SEPARATE ENTRY POINT. BuildGrid also feeds the moon thumbnails, the moon panes and
    // the 3D globes, and those are drawn a couple of hundred pixels across. Handing them a texture
    // sixty-four times the size buys nothing a player can see and costs the memory on every body in the
    // system at once. Only the Planet View map — the one you actually build on, and the only one ever
    // zoomed in far enough to resolve a cell — asks for this.
    //
    // N is a power of two so the pattern downsample stays an exact box filter and the per-tile offset
    // below can be a mask. It is the largest such size that keeps the whole texture inside the budget,
    // so a 100x50 moon gets the art at its native 16 and a 640x320 super-earth gets 4.
    // ============================================================================================

    /// Texels the textured map may spend. 8M is 32 MB at RGBA32 — one texture, for one body, freed when
    /// the window closes. At this budget a 400x200 world renders at 8 texels per cell (3200x1600).
    // Quartered 2026-12-09 (was 8M): the surface map only needs to be identifiable, not fine. A 200x100
    // world now draws at 8 texels per cell, a 400x200 at 4 — 8 MB of texture, not 32.
    public const int MapTexelBudget = 2 * 1024 * 1024;

    /// Draw the 500 m elevation contours into the textured surface maps. A view setting, not saved
    /// (no PlayerPrefs), so every session starts with it OFF — the Terrain Heightmap shortcut turns it on.
    public static bool ShowContours = false;

    public static Texture2D BuildGridTextured(CelestialBody body) => BuildGridTextured(body, MapTexelBudget);

    public static Texture2D BuildGridTextured(CelestialBody body, int texelBudget) => BuildGridTextured(body, texelBudget, null);

    /// What a textured map was built from, kept by its owner (PlanetViewWindow) so a terraform step can
    /// repaint only the cells that changed (RepaintGridTextured) instead of rebuilding 2M texels.
    public sealed class TexturedMapState
    {
        public bool valid;
        internal int w, h, scale, tw, th, typeCount;
        internal float[][] pattern;
        internal Color[] colour;
        internal int[] cellKey;          // what each cell was painted as: type and elevation-shade band
        internal float sea;              // the sea level the bands were read against
        internal Color32[] cell;         // one cell's texels, reused
        internal MacroNoise macro;       // the body's broad colour field (2026-12-14)
        internal readonly System.Collections.Generic.List<int> dirty = new System.Collections.Generic.List<int>();
    }

    public static Texture2D BuildGridTextured(CelestialBody body, int texelBudget, TexturedMapState state)
    {
        if (state != null) state.valid = false;
        if (body?.surface == null) return null;
        int w = body.surface.width, h = body.surface.height;

        int scale = ScaleFor(w, h, texelBudget);
        // At one texel per cell there is no room for a pattern — a 1x1 patch is just the mean, which is
        // the flat colour. Hand it straight to the plain path rather than doing the same work slower.
        if (scale <= 1) return BuildGrid(body);

        int tw = w * scale, th = h * scale;
        // MIPMAPPED — see BuildMips for why, and for why the levels are built here rather than by Unity.
        var tex = new Texture2D(tw, th, TextureFormat.RGBA32, true)
        {
            filterMode = FilterMode.Point,   // still hard edges: this is pixel art, not a photograph
            wrapMode = TextureWrapMode.Repeat
        };

        // One pattern lookup per TYPE rather than per tile — a 400x200 world has 80,000 tiles and 41
        // types, and Pattern() is a dictionary hit plus a string concat.
        int typeCount = System.Enum.GetValues(typeof(TerrainType)).Length;
        var pattern = new float[typeCount][];
        var colour = new Color[typeCount];
        for (int t = 0; t < typeCount; t++)
        {
            var type = (TerrainType)t;
            pattern[t] = TerrainTextureMap.Pattern(type, scale);
            // PER BODY, not per type. This array used to be the raw table, which meant the detailed map
            // ignored GasGiantPalette entirely — a methane giant drew blue on the grid and tan here.
            // Folding the palette in as the array is built keeps the one-lookup-per-type optimisation
            // and costs one extra call per TYPE rather than per tile.
            colour[t] = GasGiantPalette.Apply(body, TerrainColorMap.Get(type), type);
        }

        var px = new Color32[tw * th];
        var cell = new Color32[scale * scale];
        var macro = MacroNoise.For(body, w, h);

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                FillCell(body, body.surface.tiles[x, y], x, y, scale, typeCount, colour, pattern, cell, macro);
                int ox = x * scale, oy = y * scale;
                for (int sy = 0; sy < scale; sy++)
                    System.Array.Copy(cell, sy * scale, px, (oy + sy) * tw + ox, scale);
            }

        // NOT ON A GAS GIANT. "Gas Giants do not need topography lines on their grid as they have no
        // surface." Its 'elevation' is cloud-deck noise, and a contour through it is a line about
        // nothing — the same reason the hover readout already leaves the metres off a giant.
        //
        // ...AND NOT WHEN THE PLAYER HAS SWITCHED THEM OFF (the Surface View's Terrain Heightmap toggle,
        // 2026-10-09). The lines are baked into this texture, so the toggle rebuilds it.
        bool[] contour = body.type == CelestialBodyType.GasGiant || !ShowContours ? null
                       : PaintContours(body, px, w, h, tw, scale);

        tex.SetPixels32(px, 0);
        BuildMips(tex, px, contour, tw, th, scale);
        tex.Apply(false);

        // Remember what was painted, so a terraform step can repaint just the cells that moved. Not with
        // contours baked in: a contour belongs to the EDGE between two cells, so one changed band can
        // move lines in its neighbours — that case rebuilds whole, as before.
        if (state != null && contour == null)
        {
            float sea = body.terrainParams.SeaLevelOrNeutral;
            state.w = w; state.h = h; state.scale = scale; state.tw = tw; state.th = th;
            state.typeCount = typeCount; state.pattern = pattern; state.colour = colour; state.cell = cell;
            state.macro = macro;
            state.sea = sea;
            if (state.cellKey == null || state.cellKey.Length != w * h) state.cellKey = new int[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    state.cellKey[y * w + x] = CellKey(body, body.surface.tiles[x, y], sea);
            state.valid = true;
        }
        return tex;
    }

    // One cell of the textured map: N x N texels of its biome's grain, shaded. The ONLY place those
    // texels are computed, so a full build and a terraform repaint cannot disagree.
    static void FillCell(CelestialBody body, TerrainTile tile, int x, int y, int scale, int typeCount,
                         Color[] colour, float[][] pattern, Color32[] cell, MacroNoise macro)
    {
        if (tile == null)
        {
            for (int i = 0; i < scale * scale; i++) cell[i] = new Color32(0, 0, 0, 255);
            return;
        }
        int mask = scale - 1;

        int ti = (int)tile.type;
        Color c = (uint)ti < (uint)typeCount ? colour[ti]
                                            : GasGiantPalette.Apply(body, TerrainColorMap.Get(tile.type), tile.type);
        float[] pat = (uint)ti < (uint)typeCount ? pattern[ti] : null;

        // The same per-tile shade jitter BuildGrid uses, so the two views still look like the
        // same world — and so a field of one biome is not a field of one repeated stamp. Times
        // the elevation shade: brighter every 500 m up, darker every 500 m down.
        float b = Mathf.Lerp(0.86f, 1.12f, tile.shade) * ElevationShade(body, tile.elevation);
        int gw = body.surface.width, gh = body.surface.height;
        CellMod(body, tile, x, y, gw, gh, macro, out float mr, out float mg, out float mb);
        float cr = c.r * b * mr * 255f, cg = c.g * b * mg * 255f, cb = c.b * b * mb * 255f;

        // Slide the pattern by a per-tile amount. The art tiles seamlessly, so any offset is a
        // valid window onto it, and without one every cell of a continent is the same stamp and
        // the grid reads as wallpaper. Hashed off the coordinates so it is stable across rebuilds
        // — the map must not shimmer when a terraform redraws it.
        uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663);
        int px0 = (int)(hash & (uint)mask), py0 = (int)((hash >> 8) & (uint)mask);

        for (int sy = 0; sy < scale; sy++)
        {
            int row = sy * scale;
            int prow = ((sy + py0) & mask) * scale;
            for (int sx = 0; sx < scale; sx++)
            {
                float m = pat != null ? pat[prow + ((sx + px0) & mask)] : 1f;
                cell[row + sx] = new Color32(
                    (byte)Mathf.Clamp(cr * m, 0f, 255f),
                    (byte)Mathf.Clamp(cg * m, 0f, 255f),
                    (byte)Mathf.Clamp(cb * m, 0f, 255f),
                    255);
            }
        }

        // ---- BIOME EDGES, DITHERED (2026-12-14) ----
        // Two biomes used to meet on a ruler-straight cell edge, which over a whole continent reads as a
        // stack of rectangles. Where a neighbour is a different biome, the outermost texel row (two at 8+
        // texels a cell) takes the NEIGHBOUR's colour through an ordered-dither mask: about half the
        // outer row, a quarter of the next. Pixel-art blending — no new colours, nothing soft — and the
        // cell still reads as itself from its middle. The tile TYPES are untouched; this is paint.
        // Not on a gas giant (its bands are already soft), and not below 4 texels a cell.
        if (scale < 4 || body.type == CelestialBodyType.GasGiant) return;
        var tiles = body.surface.tiles;
        int depth = scale >= 8 ? 2 : 1;
        for (int dir = 0; dir < 4; dir++)
        {
            // West, east, south, north in the cell's own frame (SphereGrid: 2, 0, 3, 1). Step wraps the
            // longitude, stops at a pole, and crosses cube seams onto the right cell of the next face.
            if (!SphereGrid.Step(gw, gh, x, y, DitherStep[dir], out int nx, out int ny)) continue;
            var nt = tiles[nx, ny];
            if (nt == null || nt.type == tile.type) continue;

            int ni = (int)nt.type;
            Color nc = (uint)ni < (uint)typeCount ? colour[ni]
                                                  : GasGiantPalette.Apply(body, TerrainColorMap.Get(nt.type), nt.type);
            float nb = Mathf.Lerp(0.86f, 1.12f, nt.shade) * ElevationShade(body, nt.elevation);
            CellMod(body, nt, nx, ny, gw, gh, macro, out float nr, out float ng, out float nbl);
            float ncr = nc.r * nb * nr * 255f, ncg = nc.g * nb * ng * 255f, ncb = nc.b * nb * nbl * 255f;

            for (int d = 0; d < depth; d++)
            {
                float weight = d == 0 ? 0.5f : 0.25f;
                for (int i = 0; i < scale; i++)
                {
                    int sx, sy;
                    if (dir == 0)      { sx = d;             sy = i; }
                    else if (dir == 1) { sx = scale - 1 - d; sy = i; }
                    else if (dir == 2) { sx = i;             sy = d; }
                    else               { sx = i;             sy = scale - 1 - d; }
                    // Absolute texel position into the Bayer matrix, so the mask is continuous across cells.
                    int ax = x * scale + sx, ay = y * scale + sy;
                    if (Bayer4[(ax & 3) + ((ay & 3) << 2)] >= weight) continue;
                    float m = pat != null ? pat[((sy + py0) & mask) * scale + ((sx + px0) & mask)] : 1f;
                    cell[sy * scale + sx] = new Color32(
                        (byte)Mathf.Clamp(ncr * m, 0f, 255f),
                        (byte)Mathf.Clamp(ncg * m, 0f, 255f),
                        (byte)Mathf.Clamp(ncb * m, 0f, 255f),
                        255);
                }
            }
        }
    }

    /// FillCell's edge order (west, east, south, north) as SphereGrid.Step directions.
    static readonly int[] DitherStep = { 2, 0, 3, 1 };

    /// 4x4 ordered-dither thresholds, 0..15/16.
    static readonly float[] Bayer4 =
    {
         0f / 16f,  8f / 16f,  2f / 16f, 10f / 16f,
        12f / 16f,  4f / 16f, 14f / 16f,  6f / 16f,
         3f / 16f, 11f / 16f,  1f / 16f,  9f / 16f,
        15f / 16f,  7f / 16f, 13f / 16f,  5f / 16f,
    };

    // ============================================================================================
    // PER-CELL COLOUR VARIATION (2026-12-14)
    //
    // A biome was one colour (times a per-tile jitter and the elevation band) from one side of the
    // world to the other, so a big region of it — the Pyrothian lava plain, a Terran ocean — was a flat
    // slab. Two things now vary it, both purely as PAINT (tile types and saves untouched) and both
    // deterministic per world:
    //
    //   * Rocky/icy/ocean worlds: a broad, smooth, seamless colour field (MacroNoise — value noise on a
    //     small lattice that wraps in longitude) moves brightness ±8% and nudges the hue warm/cool, so a
    //     plain has darker and sun-bleached stretches and an ocean has deeper and paler water.
    //   * Gas giants: fine sub-bands inside the generator's broad belts, wavered by the cloud deck's own
    //     turbulence (a giant's `elevation` is its cloud noise), a brighter equatorial zone and darker
    //     polar hoods — the generator's two-tone bands become a banded, turbulent atmosphere.
    //
    // Cheap by construction: the lattice is a few hundred floats built once per body (cached for the
    // last body asked), and a cell costs two bilinear lookups or two sines.
    // ============================================================================================
    static void CellMod(CelestialBody body, TerrainTile tile, int x, int y, int w, int h, MacroNoise macro,
                        out float mr, out float mg, out float mb)
    {
        mr = mg = mb = 1f;
        if (body == null || tile == null || h <= 0) return;

        if (body.type == CelestialBodyType.GasGiant)
        {
            // 0 equator .. 1 pole, linear in latitude. On a cube the row is not a latitude: ask the grid.
            float lat;
            if (SphereGrid.IsCube(w, h))
                lat = Mathf.Abs(Mathf.Asin(Mathf.Clamp(SphereGrid.CellSinLat(w, h, x, y), -1f, 1f))) / (Mathf.PI * 0.5f);
            else
            {
                float v = (y + 0.5f) / h;
                lat = Mathf.Abs(v - 0.5f) * 2f;
            }
            float phase = Mathf.Repeat(body.terrainSeed * 0.6180339f, 1f);
            float freq = 7f + phase * 6f;                         // fine stripes per hemisphere
            float wob = (tile.elevation - 0.5f) * 0.10f;          // the deck's own turbulence
            const float Tau = Mathf.PI * 2f;
            float s1 = Mathf.Sin(((lat + wob) * freq + phase) * Tau);
            float s2 = Mathf.Sin(((lat + wob * 1.7f) * freq * 2.7f + phase * 3f) * Tau);
            float bright = 1f + 0.08f * s1 + 0.04f * s2;
            float l2 = lat * lat;
            bright *= Mathf.Lerp(1f, 0.70f, l2 * l2);                   // polar hoods
            bright *= 1f + 0.07f * (1f - Mathf.Clamp01(lat * 5f));     // the bright equatorial zone
            float hue = 0.05f * s1;
            mr = bright * (1f + hue); mg = bright; mb = bright * (1f - hue);
            return;
        }

        if (macro == null) return;
        float k = macro.At(x, y) - 0.5f;                          // -0.5 .. 0.5
        float br = 1f + k * 0.16f;
        float drift;
        if (PlanetTerrainGenerator.IsWater(tile.type)) drift = -0.6f;                 // deeper / paler, teal-blue
        else if (tile.type == TerrainType.Snow || tile.type == TerrainType.Ice
              || tile.type == TerrainType.Glacier || tile.type == TerrainType.FrozenSea) drift = 0.25f;
        else drift = 1f;
        float hu = k * 0.10f * drift;
        mr = br * (1f + hu); mg = br; mb = br * (1f - hu);
    }

    /// A body's broad, seamless colour field: two octaves of value noise on lattices that wrap in
    /// longitude. Built once per body and size; the last one is cached, which is every caller's pattern
    /// (a texture build or a terraform repaint asks for one body many times in a row). Main thread only.
    public sealed class MacroNoise
    {
        int w, h, seed;
        bool cube;   // a cube atlas is sampled at each cell's lat/long position (SphereGrid.CellUV)
        float[] cubeAt;   // ...worked out once per cell (CellUV is trig), filled on first use
        CelestialBody owner;
        int p1, q1, p2, q2;
        float[] l1, l2;

        static MacroNoise last;

        public static MacroNoise For(CelestialBody body, int w, int h)
        {
            int seed = Mathf.RoundToInt(body.terrainSeed * 977f);
            if (last != null && last.owner == body && last.w == w && last.h == h && last.seed == seed) return last;
            last = new MacroNoise(body, w, h, seed);
            return last;
        }

        MacroNoise(CelestialBody body, int w, int h, int seed)
        {
            owner = body; this.w = Mathf.Max(1, w); this.h = Mathf.Max(1, h); this.seed = seed;
            cube = SphereGrid.IsCube(w, h);
            // ~28 cells a blob. A cube's equator is 4N cells round (a lat/long one W), and its lat/long
            // map is twice as wide as it is tall.
            int round = cube ? this.w / 3 * 4 : this.w;
            float aspect = cube ? 0.5f : this.h / (float)this.w;
            p1 = Mathf.Max(3, Mathf.RoundToInt(round / 28f));
            p2 = p1 * 3;
            q1 = Mathf.CeilToInt(aspect * p1) + 2;
            q2 = Mathf.CeilToInt(aspect * p2) + 2;
            l1 = Fill(p1, q1, seed);
            l2 = Fill(p2, q2, seed + 7919);
        }

        static float[] Fill(int p, int q, int seed)
        {
            var a = new float[p * q];
            for (int j = 0; j < q; j++)
                for (int i = 0; i < p; i++)
                {
                    unchecked
                    {
                        uint n = (uint)i * 374761393u + (uint)j * 668265263u + (uint)seed * 2246822519u;
                        n = (n ^ (n >> 13)) * 1274126177u;
                        n ^= n >> 16;
                        a[j * p + i] = (n & 0xFFFFFF) / 16777216f;
                    }
                }
            return a;
        }

        static float Sample(float[] l, int p, int q, float fx, float fy)
        {
            int x0 = (int)fx, y0 = (int)fy;
            float tx = fx - x0, ty = fy - y0;
            tx = tx * tx * (3f - 2f * tx); ty = ty * ty * (3f - 2f * ty);
            int xa = x0 % p, xb = (xa + 1) % p;
            int ya = Mathf.Min(y0, q - 1), yb = Mathf.Min(y0 + 1, q - 1);
            float a = l[ya * p + xa], b = l[ya * p + xb], c = l[yb * p + xa], d = l[yb * p + xb];
            float top = a + (b - a) * tx, bot = c + (d - c) * tx;
            return top + (bot - top) * ty;
        }

        /// 0..1 at a cell. x wraps (the map is a cylinder); y does not.
        public float At(int x, int y)
        {
            if (cube)
            {
                if (cubeAt == null)
                {
                    cubeAt = new float[w * h];
                    for (int j = 0; j < h; j++)
                        for (int i = 0; i < w; i++)
                        {
                            var uv = SphereGrid.CellUV(w, h, i, j);
                            cubeAt[j * w + i] = Eval(uv.x, uv.y * 0.5f);   // the lat/long map's (u, v * H/W)
                        }
                }
                return (uint)x < (uint)w && (uint)y < (uint)h ? cubeAt[y * w + x] : 0.5f;
            }
            return Eval((x + 0.5f) / w, (y + 0.5f) / w);   // both over WIDTH, so blobs come out round
        }

        float Eval(float u, float vy)
            => 0.7f * Sample(l1, p1, q1, u * p1, vy * p1) + 0.3f * Sample(l2, p2, q2, u * p2, vy * p2);
    }

    // What a cell's texels depend on that terraforming can move: its type, and its elevation-shade band
    // (the band is read against the sea, so a rising sea re-shades ground whose type did not change).
    static int CellKey(CelestialBody body, TerrainTile tile, float sea)
    {
        if (tile == null) return -1;
        int band = body.type == CelestialBodyType.GasGiant ? 0 : PlanetTerrainGenerator.ContourBand(tile.elevation, sea);
        return ((int)tile.type << 16) ^ (band & 0xFFFF);
    }

    // ============================================================================================
    // TERRAFORM REPAINT — only the cells that changed (2026-12-10)
    //
    // A terraform step used to rebuild the whole textured map: up to 2M texels filled, a fresh mip chain
    // allocated and box-filtered, a new 10 MB texture created and the old destroyed — once a second
    // while the window was open. Now the step hands over its dirty list (PlanetTerrainGenerator.
    // TerrainDelta) and this repaints those cells' texels and the mip texels above them, in place, in the
    // texture's own memory (GetPixelData — no managed copy), then uploads once. When the sea moved, the
    // elevation-shade bands can move on cells whose TYPE did not change, so every cell's key is
    // re-checked (a cheap integer pass) and only those whose key changed are repainted.
    //
    // Returns false when it cannot patch (no state, size changed, contours on) — the caller rebuilds.
    // ============================================================================================
    public static bool RepaintGridTextured(CelestialBody body, Texture2D tex, TexturedMapState st,
                                           System.Collections.Generic.List<int> changed, bool changedIsComplete)
    {
        if (body?.surface == null || tex == null || st == null || !st.valid) return false;
        if (ShowContours && body.type != CelestialBodyType.GasGiant) return false;
        int w = body.surface.width, h = body.surface.height;
        if (w != st.w || h != st.h || tex.width != st.tw || tex.height != st.th) return false;

        float sea = body.terrainParams.SeaLevelOrNeutral;
        var dirty = st.dirty;
        dirty.Clear();
        var tiles = body.surface.tiles;

        if (changed != null && changedIsComplete && sea == st.sea)
        {
            // THE DIRTY LIST ALONE — no other cell is looked at.
            for (int k = 0; k < changed.Count; k++)
            {
                int i = changed[k];
                if ((uint)i >= (uint)(w * h)) continue;
                st.cellKey[i] = CellKey(body, tiles[i % w, i / w], sea);
                dirty.Add(i);
            }
        }
        else
        {
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    int key = CellKey(body, tiles[x, y], sea);
                    if (key == st.cellKey[i]) continue;
                    st.cellKey[i] = key;
                    dirty.Add(i);
                }
            // A change the key cannot see (shade or elevation re-read) still repaints its cell.
            if (changed != null)
                for (int k = 0; k < changed.Count; k++)
                    if ((uint)changed[k] < (uint)(w * h)) dirty.Add(changed[k]);
            st.sea = sea;
        }
        if (dirty.Count == 0) return true;

        int scale = st.scale, tw = st.tw, th = st.th;

        // A changed cell's NEIGHBOURS dither their edges toward it (FillCell, 2026-12-14), so they are
        // repainted too. Duplicates only cost a second identical write.
        if (scale >= 4 && body.type != CelestialBodyType.GasGiant)
        {
            int n0 = dirty.Count;
            for (int k = 0; k < n0; k++)
            {
                int i = dirty[k], cx = i % w, cy = i / w;
                for (int dir = 0; dir < 4; dir++)
                    if (SphereGrid.Step(w, h, cx, cy, dir, out int nx, out int ny)) dirty.Add(ny * w + nx);
            }
        }
        var level0 = tex.GetPixelData<Color32>(0);
        for (int k = 0; k < dirty.Count; k++)
        {
            int i = dirty[k], x = i % w, y = i / w;
            FillCell(body, tiles[x, y], x, y, scale, st.typeCount, st.colour, st.pattern, st.cell,
                     st.macro ?? MacroNoise.For(body, w, h));
            int ox = x * scale, oy = y * scale;
            for (int sy = 0; sy < scale; sy++)
            {
                int row = (oy + sy) * tw + ox;
                for (int sx = 0; sx < scale; sx++) level0[row + sx] = st.cell[sy * scale + sx];
            }
        }

        // The mip texels over each dirty cell, level by level — BuildMips' plain box average (contours
        // are off on this path, so its line-wins rule never applies), so the chain is exactly what a
        // full build would have produced.
        int levels = tex.mipmapCount;
        int sw = tw, sh = th;
        for (int level = 1; level < levels; level++)
        {
            var src = tex.GetPixelData<Color32>(level - 1);
            var dst = tex.GetPixelData<Color32>(level);
            int dw = Mathf.Max(1, sw >> 1), dh = Mathf.Max(1, sh >> 1);
            for (int k = 0; k < dirty.Count; k++)
            {
                int i = dirty[k], cx = i % w, cy = i / w;
                int x0 = Mathf.Min((cx * scale) >> level, dw - 1), x1 = Mathf.Min(((cx + 1) * scale - 1) >> level, dw - 1);
                int y0 = Mathf.Min((cy * scale) >> level, dh - 1), y1 = Mathf.Min(((cy + 1) * scale - 1) >> level, dh - 1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int ax = Mathf.Min(x * 2, sw - 1), bx = Mathf.Min(x * 2 + 1, sw - 1);
                        int ay = Mathf.Min(y * 2, sh - 1), by = Mathf.Min(y * 2 + 1, sh - 1);
                        Color32 a = src[ay * sw + ax], b = src[ay * sw + bx], c = src[by * sw + ax], d = src[by * sw + bx];
                        dst[y * dw + x] = new Color32((byte)((a.r + b.r + c.r + d.r) / 4), (byte)((a.g + b.g + c.g + d.g) / 4),
                                                      (byte)((a.b + b.b + c.b + d.b) / 4), 255);
                    }
            }
            sw = dw; sh = dh;
        }

        tex.Apply(false);
        return true;
    }

    // ============================================================================================
    // THE MIP CHAIN — why a contour line went missing when you zoomed out
    //
    // "When zoomed out far enough the topography lines are not all being rendered. When zoomed in on
    // the grid surface, the lines will render clearly."
    //
    // A contour is one texel wide in a texture that is 4 to 16 texels per cell, and the texture had no
    // mip levels and Point filtering. Zoomed out to fit the pane, a 3200-texel map is drawn across
    // ~1450 pixels, so the GPU takes one texel in every 2.2 and skips the rest — and a one-texel line
    // is skipped wherever the stride happens to step over it. That is the dashed, half-missing look:
    // the lines were all there, and the sampler was reading between them. Zoomed in, every texel gets
    // a pixel and the lines come back whole. A 2.2-texel-wide line would have "fixed" the fit zoom and
    // been a 20-pixel bar at full zoom.
    //
    // MIPMAPS are the answer to minification and always were: each level is a half-resolution copy
    // the sampler reads instead of striding through level 0. But Unity's own generator box-filters, and
    // a box filter turns a one-texel line at 22% brightness into a two-texel smear at 60%, then 80%,
    // then nothing — the line fades out exactly as fast as it stops being skipped. So the levels are
    // built HERE, with one rule: a 2x2 block that contains any contour texel becomes a contour texel,
    // coloured from the line texels alone. A line is therefore at least one texel wide and full dark on
    // every level, which on screen means at least one pixel wide at every zoom. Everything else is a
    // plain box average, so the biome grain minifies cleanly instead of sparkling.
    //
    // Point filtering stays: magnified, the map still reads as hard-edged cells; it simply picks the
    // nearest LEVEL as well as the nearest texel when it shrinks.
    //
    // ---- AND THEN THE LINES LET GO --------------------------------------------------------------
    //
    // "Once we scroll out to a certain point the lines should kind of go away... some of the lines look
    // thicker than others."
    //
    // The line-wins rule was applied on EVERY level, and it stops making sense once a cell is only a
    // texel or two across. At the level where a cell is one texel, any cell touching a contour became a
    // whole dark cell — so lines grew as fat as the cells, and where contours run close together (any
    // mountain front) they merged into dark smears. Point sampling then turned a one-texel line into one
    // OR two screen pixels depending on where it fell, which is the uneven thickness.
    //
    // So the rule only holds while a cell is still at least ContourMinCellTexels across at that level.
    // Past it, the levels are plain box averages: the line texels from the last lined level are averaged
    // in, so the contours FADE — faint at the next level out, all but gone a level after that — rather
    // than vanishing in one step or thickening into a grid.
    // ============================================================================================

    /// The smallest a cell may be, in texels at a mip level, for that level still to carry solid lines.
    const int ContourMinCellTexels = 4;

    static void BuildMips(Texture2D tex, Color32[] level0, bool[] contour0, int tw, int th, int scale)
    {
        Color32[] src = level0; bool[] mask = contour0;
        int sw = tw, sh = th, level = 1;
        while (sw > 1 || sh > 1)
        {
            // Lines let go at this level? Then they stay let go for every smaller one.
            if ((scale >> level) < ContourMinCellTexels) mask = null;

            int dw = Mathf.Max(1, sw >> 1), dh = Mathf.Max(1, sh >> 1);
            var dst = new Color32[dw * dh];
            bool[] dmask = mask != null ? new bool[dw * dh] : null;
            for (int y = 0; y < dh; y++)
                for (int x = 0; x < dw; x++)
                {
                    int x0 = Mathf.Min(x * 2, sw - 1), x1 = Mathf.Min(x * 2 + 1, sw - 1);
                    int y0 = Mathf.Min(y * 2, sh - 1), y1 = Mathf.Min(y * 2 + 1, sh - 1);
                    int i00 = y0 * sw + x0, i01 = y0 * sw + x1, i10 = y1 * sw + x0, i11 = y1 * sw + x1;

                    int r = 0, g = 0, b = 0, n = 0;
                    if (mask != null)
                    {
                        // The line wins the block. Average only the line texels, so the colour under a
                        // contour on a bright plateau and a dark seabed stays that plateau's or seabed's.
                        if (mask[i00]) { r += src[i00].r; g += src[i00].g; b += src[i00].b; n++; }
                        if (mask[i01]) { r += src[i01].r; g += src[i01].g; b += src[i01].b; n++; }
                        if (mask[i10]) { r += src[i10].r; g += src[i10].g; b += src[i10].b; n++; }
                        if (mask[i11]) { r += src[i11].r; g += src[i11].g; b += src[i11].b; n++; }
                        if (n > 0) dmask[y * dw + x] = true;
                    }
                    if (n == 0)
                    {
                        r = src[i00].r + src[i01].r + src[i10].r + src[i11].r;
                        g = src[i00].g + src[i01].g + src[i10].g + src[i11].g;
                        b = src[i00].b + src[i01].b + src[i10].b + src[i11].b;
                        n = 4;
                    }
                    dst[y * dw + x] = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255);
                }
            tex.SetPixels32(dst, level);
            src = dst; mask = dmask; sw = dw; sh = dh; level++;
        }
    }

    // ============================================================================================
    // ELEVATION SHADE — the colour brightness shifter
    //
    // "At 0 m or sea level the color should stay the same, but every 500 meters up or down the shade
    // should get brighter or darker so that one can see why certain areas are separated by topography
    // lines without having to read the altitude. Ascending altitudes get brighter, descending darker.
    // Deep oceans darker in the deepest spots, the tops of tall terrain brighter."
    //
    // Read off the same 500 m band the contours are drawn from, so a line always separates two shades
    // and the shade always steps at a line: band 0 (0-500 m) is the biome's own colour, each band up is
    // a step brighter, each band down a step darker. An ocean tile's elevation is its SEABED, so a
    // trench is darker than a shelf for free. Clamped so a 10 km peak brightens to white rather than
    // past it and a deep trench stays a colour rather than black.
    //
    // Not on a gas giant: no ground, no height, no shade.
    // ============================================================================================
    //
    // THE TOP END IS A SOFT KNEE, NOT A CLAMP (2026-12-09: "high elevation spots are a bit too bright").
    // The ceiling came down from +45% to +28%, but a hard clamp at the lower ceiling would make every
    // band above ~5 km the same flat white-ish colour and erase exactly the relief the shade is for. So
    // the upward step is compressed smoothly toward ShadeMax instead: the first few bands step at almost
    // the full 5%, and each band higher still reads brighter than the one below, just by less.
    // The downward side (trenches) is unchanged: linear, clamped at ShadeMin.
    // ============================================================================================
    public const float ShadePerBand = 0.05f;
    public const float ShadeMin = 0.55f, ShadeMax = 1.28f;

    public static float ElevationShade(CelestialBody body, float elevation)
    {
        if (body == null || body.type == CelestialBodyType.GasGiant) return 1f;
        int band = PlanetTerrainGenerator.ContourBand(body, elevation);
        if (band <= 0) return Mathf.Max(1f + band * ShadePerBand, ShadeMin);
        float headroom = ShadeMax - 1f;
        return 1f + headroom * (1f - Mathf.Exp(-band * ShadePerBand / headroom));
    }

    // ============================================================================================
    // CONTOUR LINES — 500 m apart, on the cell edges, both above and below the water
    //
    // "A thin black border separating each elevation band ... giving the planet map a topographic read.
    // This is what replaces biomes-as-elevation."
    //
    // A SEPARATE PASS over the finished texture rather than a test inside the fill loop, for one
    // reason: a contour is a property of the BOUNDARY between two cells, so drawing it needs both of
    // them, and the fill loop only ever has one. Trying to do it inline means either sampling the
    // neighbour's tile again per texel or carrying a row of state, and both are more work than walking
    // the grid a second time over an array that is already hot.
    //
    // ONE TEXEL, on the inside edge of the LOWER cell — not both cells, or every line is two texels
    // wide and the map reads as a mesh laid over the ground rather than as contours on it. Which side
    // owns the line is arbitrary but must be consistent, or a slope drawn east-to-west and the same
    // slope drawn west-to-east would sit half a cell apart.
    //
    // LONGITUDE WRAPS and latitude does not. The map is a cylinder: the cell at x = w-1 borders the one
    // at x = 0, and a contour that stops at the seam is a contour with a visible join in it. The poles
    // are the top and bottom of the texture and border nothing, so the y comparison simply stops.
    //
    // ONLY IN THE TEXTURED PATH. BuildGrid draws one texel per cell and feeds the moon thumbnails, the
    // moon panes and the 3D globes; there is no edge to put a line on at that size, and a black texel
    // per cell boundary would be a black grid over a hundred-pixel picture. The Planet View map is the
    // one the request is about and the only one ever zoomed far enough to read a contour.
    // ============================================================================================

    /// Contour lines are drawn this far toward black. Not pure black: at scale 4 a line is a quarter of
    /// the cell edge, and full black there reads as a heavy grid rather than as a hairline over terrain.
    const float ContourDarken = 0.22f;

    /// Returns which texels carry a line, for the mip builder.
    static bool[] PaintContours(CelestialBody body, Color32[] px, int w, int h, int tw, int scale)
    {
        var lined = new bool[px.Length];
        // One band lookup per CELL rather than per comparison — every interior cell is otherwise read
        // twice (once as itself, once as its west/south neighbour), and the band is a divide and a floor.
        var band = new int[w * h];
        float water = body.terrainParams.SeaLevelOrNeutral;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var t = body.surface.tiles[x, y];
                band[y * w + x] = t == null ? 0
                    : PlanetTerrainGenerator.ContourBand(t.elevation, water);
            }

        if (SphereGrid.IsCube(w, h))
        {
            // CUBE: every edge through SphereGrid.Step, all four ways. A seam can turn the frame, so
            // "my east is your west" does not hold there; looking all four ways from every cell covers
            // each edge (twice, which Darken makes harmless). The lower cell's inner edge owns the line,
            // as below; the neighbour's side of a seam edge is the way back to this cell.
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int here = band[y * w + x];
                    for (int k = 0; k < 4; k++)
                    {
                        if (!SphereGrid.Step(w, h, x, y, k, out int nx, out int ny, out int turn)) continue;
                        int there = band[ny * w + nx];
                        if (there == here) continue;
                        if (here < there) ContourEdge(px, lined, tw, scale, x, y, k);
                        else ContourEdge(px, lined, tw, scale, nx, ny, (k + turn + 2) & 3);
                    }
                }
            return lined;
        }

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int here = band[y * w + x];
                int ox = x * scale, oy = y * scale;

                // ---- the eastern edge, wrapping at the seam ----
                int east = band[y * w + (x + 1 == w ? 0 : x + 1)];
                if (east != here)
                {
                    // The lower of the two owns the line, so it lands on one side of the step only.
                    int col = here < east ? ox + scale - 1 : (x + 1 == w ? 0 : ox + scale);
                    if (col < tw)
                        for (int sy = 0; sy < scale; sy++) Darken(px, lined, (oy + sy) * tw + col);
                }

                // ---- the northern edge; the poles have no neighbour ----
                if (y + 1 < h)
                {
                    int north = band[(y + 1) * w + x];
                    if (north != here)
                    {
                        int row = here < north ? oy + scale - 1 : oy + scale;
                        for (int sx = 0; sx < scale; sx++) Darken(px, lined, row * tw + ox + sx);
                    }
                }
            }
        return lined;
    }

    /// Darken cell (x, y)'s inner texel row along its edge k (0 = +x, 1 = +y, 2 = -x, 3 = -y).
    static void ContourEdge(Color32[] px, bool[] lined, int tw, int scale, int x, int y, int k)
    {
        int ox = x * scale, oy = y * scale;
        for (int i = 0; i < scale; i++)
        {
            int tx = k == 0 ? ox + scale - 1 : k == 2 ? ox : ox + i;
            int ty = k == 1 ? oy + scale - 1 : k == 3 ? oy : oy + i;
            Darken(px, lined, ty * tw + tx);
        }
    }

    static void Darken(Color32[] px, bool[] lined, int i)
    {
        if (lined[i]) return;   // a corner shared by two edges is darkened once, not squared
        lined[i] = true;
        var c = px[i];
        px[i] = new Color32((byte)(c.r * ContourDarken), (byte)(c.g * ContourDarken),
                            (byte)(c.b * ContourDarken), 255);
    }

    /// Texels per cell edge: the largest power of two, capped at the art's own size, whose square times
    /// the cell count still fits the budget.
    static int ScaleFor(int w, int h, int texelBudget)
    {
        long cells = (long)w * h;
        if (cells <= 0) return 1;
        int s = TerrainTextureMap.ArtSize;
        while (s > 1 && cells * s * s > texelBudget) s >>= 1;
        return s;
    }

    public static Texture2D Build(CelestialBody body)
    {
        // From MapMetrics, which is also what the grid is built at — so this renders exactly one texel
        // per cell, same as BuildGrid. The bare `* 6` that used to live here was the whole bug: it made
        // this render six times finer than the grid it was supposed to be depicting.
        int w = MapMetrics.SurfW(body);
        int h = MapMetrics.SurfH(body);
        // ALWAYS LAT/LONG. This render is the fallback for a body with no grid yet, and goes onto a
        // plain UV-mapped sphere; a cube-sphere's atlas dimensions become a 4N x 2N equirectangular map
        // (4N cells round the equator, as the cube has).
        if (SphereGrid.IsCube(w, h)) { int n = SphereGrid.FaceN(w); w = 4 * n; h = 2 * n; }

        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,   // crisp "pixel map" look
            // Repeat, not Clamp: the map is a cylinder, so u=1 must blend into u=0. Under Clamp the edge
            // texel blends with itself and the join shows as a faint line on the 3D globe.
            wrapMode = TextureWrapMode.Repeat
        };

        var p = body.terrainParams; // same params as the grid -> both views always match
        var pixels = new Color[w * h];

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float v = (y + 0.5f) / h;

                var s = PlanetTerrainGenerator.SampleNormalized(body, u, v, p, 6);
                // Through the palette, like the other two views. Without this the globe was the only
                // place a giant kept the raw tan table — so a blue giant turned tan as the camera pulled
                // back, which is the sort of inconsistency nobody reports because nobody believes it.
                Color c = GasGiantPalette.Apply(body, TerrainColorMap.Get(s.terrain), s.terrain);
                float b = Mathf.Lerp(0.80f, 1.18f, s.shade) * ElevationShade(body, s.elevation);
                c = new Color(c.r * b, c.g * b, c.b * b, 1f);

                // Emphasise coastlines: darken the waterline a touch for clearer continents.
                if (s.water && s.elevation > 0.30f)
                    c *= 0.85f;

                // No ore tint — same rule as BuildGrid above. Deposits belong to the Mineral Index
                // overlay, not to the terrain.
                pixels[y * w + x] = new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }
}

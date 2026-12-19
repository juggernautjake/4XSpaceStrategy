using System.Collections.Generic;
using UnityEngine;

/// THE BATTLEFIELD GROUND SURFACES (2026-12-18, docs/ground-warfare-design.md §3.2-3.3, stage G3 look pass).
///
/// Jacob: "really work on ... grass and different terrains", then "Different kinds of rocks and plants and
/// trees and grass and terrain ... each biome distinct on the ground". Two halves:
///
///   COLOUR    BaseColour: every biome has three ground colours mixed by two noise scales (meadow greens
///             with dry and lush patches, forest litter with moss, red and ochre canyon rock, cream and
///             gold sands, white salt, grey ash, black obsidian, violet crystal ground...), instead of one
///             flat map colour. Outcrop: a noise mask where bedrock pokes through grassy and hilly ground
///             (the builder greys it, BattlefieldProps piles rocks on it, the shader gives it strata).
///   DETAIL    twelve surface weights per vertex, baked into the terrain mesh's UV0..UV2 and read by
///             Battlefield/Terrain to add procedural, distance-faded detail with no textures:
///               uv0  grass (blade streaks, colour drift, worn patches, dirt paths) / sand (ripples) /
///                    cracked earth (polygon cracks) / snow (sparkle)
///               uv1  leaf litter (forest floor flecks) / mud (wet sheen, puddles) / rock (scree, strata) /
///                    dust (regolith and ash speckle, tiny craters)
///               uv2  crystal (glints) / ice (gloss, white cracks) / salt (crust polygons) / ember (glowing
///                    cracks on volcanic ground)
///             The weights are blurred like the builder's style channels, so biomes grade into each other
///             (an ECOTONE: forest litter thinning into meadow) instead of switching at a line.
public static class BattlefieldGround
{
    /// Alien worlds tint their vegetated ground toward the palette's grass (a = strength). Set per build.
    public static Color AlienGround = new Color(0f, 0f, 0f, 0f);

    static float P(float x, float z) => Mathf.PerlinNoise(x, z);

    static readonly Dictionary<TerrainType, Color[]> pal = new Dictionary<TerrainType, Color[]>
    {
        { TerrainType.Grassland, new[] { new Color(0.29f, 0.40f, 0.15f), new Color(0.37f, 0.44f, 0.18f), new Color(0.23f, 0.34f, 0.13f) } },
        { TerrainType.Plains, new[] { new Color(0.40f, 0.44f, 0.20f), new Color(0.47f, 0.46f, 0.25f), new Color(0.33f, 0.40f, 0.18f) } },
        { TerrainType.Steppe, new[] { new Color(0.50f, 0.48f, 0.30f), new Color(0.57f, 0.52f, 0.34f), new Color(0.44f, 0.43f, 0.28f) } },
        { TerrainType.Savanna, new[] { new Color(0.62f, 0.52f, 0.30f), new Color(0.68f, 0.58f, 0.34f), new Color(0.52f, 0.44f, 0.26f) } },
        { TerrainType.Forest, new[] { new Color(0.29f, 0.24f, 0.15f), new Color(0.23f, 0.30f, 0.14f), new Color(0.20f, 0.19f, 0.13f) } },
        { TerrainType.Taiga, new[] { new Color(0.30f, 0.25f, 0.18f), new Color(0.28f, 0.33f, 0.18f), new Color(0.42f, 0.42f, 0.32f) } },
        { TerrainType.Jungle, new[] { new Color(0.20f, 0.27f, 0.12f), new Color(0.27f, 0.22f, 0.14f), new Color(0.15f, 0.25f, 0.10f) } },
        { TerrainType.Swamp, new[] { new Color(0.24f, 0.22f, 0.15f), new Color(0.26f, 0.30f, 0.16f), new Color(0.18f, 0.18f, 0.12f) } },
        { TerrainType.Hills, new[] { new Color(0.32f, 0.42f, 0.17f), new Color(0.39f, 0.44f, 0.21f), new Color(0.27f, 0.36f, 0.15f) } },
        { TerrainType.Highlands, new[] { new Color(0.38f, 0.36f, 0.24f), new Color(0.44f, 0.42f, 0.28f), new Color(0.36f, 0.30f, 0.28f) } },
        { TerrainType.Mountains, new[] { new Color(0.42f, 0.40f, 0.38f), new Color(0.48f, 0.46f, 0.43f), new Color(0.35f, 0.34f, 0.33f) } },
        { TerrainType.Canyon, new[] { new Color(0.62f, 0.38f, 0.24f), new Color(0.70f, 0.50f, 0.32f), new Color(0.55f, 0.33f, 0.22f) } },
        { TerrainType.Badlands, new[] { new Color(0.60f, 0.42f, 0.30f), new Color(0.70f, 0.56f, 0.40f), new Color(0.52f, 0.34f, 0.26f) } },
        { TerrainType.Desert, new[] { new Color(0.78f, 0.66f, 0.46f), new Color(0.83f, 0.71f, 0.51f), new Color(0.72f, 0.60f, 0.42f) } },
        { TerrainType.Dunes, new[] { new Color(0.84f, 0.70f, 0.46f), new Color(0.89f, 0.75f, 0.51f), new Color(0.79f, 0.65f, 0.42f) } },
        { TerrainType.SaltFlat, new[] { new Color(0.90f, 0.89f, 0.86f), new Color(0.85f, 0.84f, 0.81f), new Color(0.93f, 0.92f, 0.90f) } },
        { TerrainType.Tundra, new[] { new Color(0.44f, 0.42f, 0.30f), new Color(0.50f, 0.45f, 0.32f), new Color(0.37f, 0.40f, 0.28f) } },
        { TerrainType.Beach, new[] { new Color(0.82f, 0.75f, 0.56f), new Color(0.87f, 0.80f, 0.61f), new Color(0.76f, 0.70f, 0.52f) } },
        { TerrainType.Island, new[] { new Color(0.30f, 0.42f, 0.16f), new Color(0.38f, 0.45f, 0.20f), new Color(0.26f, 0.36f, 0.14f) } },
        { TerrainType.Wasteland, new[] { new Color(0.46f, 0.42f, 0.34f), new Color(0.52f, 0.46f, 0.36f), new Color(0.40f, 0.37f, 0.31f) } },
        { TerrainType.AshWaste, new[] { new Color(0.30f, 0.29f, 0.28f), new Color(0.36f, 0.35f, 0.34f), new Color(0.23f, 0.22f, 0.22f) } },
        { TerrainType.LavaRock, new[] { new Color(0.18f, 0.14f, 0.12f), new Color(0.24f, 0.18f, 0.15f), new Color(0.13f, 0.11f, 0.10f) } },
        { TerrainType.ObsidianFlat, new[] { new Color(0.09f, 0.09f, 0.11f), new Color(0.14f, 0.13f, 0.15f), new Color(0.06f, 0.06f, 0.07f) } },
        { TerrainType.CrackedGround, new[] { new Color(0.52f, 0.42f, 0.32f), new Color(0.58f, 0.48f, 0.36f), new Color(0.46f, 0.37f, 0.29f) } },
        { TerrainType.Regolith, new[] { new Color(0.52f, 0.51f, 0.49f), new Color(0.58f, 0.57f, 0.55f), new Color(0.46f, 0.45f, 0.44f) } },
        { TerrainType.Crater, new[] { new Color(0.44f, 0.42f, 0.40f), new Color(0.50f, 0.48f, 0.46f), new Color(0.38f, 0.37f, 0.36f) } },
        { TerrainType.Barren, new[] { new Color(0.48f, 0.44f, 0.40f), new Color(0.54f, 0.49f, 0.44f), new Color(0.42f, 0.39f, 0.36f) } },
        { TerrainType.CrystalField, new[] { new Color(0.38f, 0.34f, 0.48f), new Color(0.46f, 0.40f, 0.56f), new Color(0.30f, 0.28f, 0.38f) } },
        { TerrainType.MetallicCrust, new[] { new Color(0.44f, 0.44f, 0.46f), new Color(0.50f, 0.46f, 0.40f), new Color(0.36f, 0.37f, 0.40f) } },
        { TerrainType.GeyserField, new[] { new Color(0.62f, 0.56f, 0.40f), new Color(0.72f, 0.64f, 0.44f), new Color(0.50f, 0.48f, 0.36f) } },
        { TerrainType.Snow, new[] { new Color(0.90f, 0.92f, 0.95f), new Color(0.94f, 0.95f, 0.97f), new Color(0.86f, 0.89f, 0.94f) } },
        { TerrainType.Glacier, new[] { new Color(0.80f, 0.88f, 0.94f), new Color(0.86f, 0.91f, 0.96f), new Color(0.72f, 0.83f, 0.92f) } },
        { TerrainType.CryoVolcano, new[] { new Color(0.72f, 0.78f, 0.84f), new Color(0.80f, 0.84f, 0.88f), new Color(0.62f, 0.66f, 0.72f) } },
    };

    static bool Vegetated(TerrainType t) => t == TerrainType.Grassland || t == TerrainType.Plains || t == TerrainType.Forest || t == TerrainType.Jungle
        || t == TerrainType.Hills || t == TerrainType.Savanna || t == TerrainType.Steppe || t == TerrainType.Swamp || t == TerrainType.Taiga || t == TerrainType.Island || t == TerrainType.Tundra;

    public static bool OutcropTerrain(TerrainType t) => t == TerrainType.Grassland || t == TerrainType.Plains || t == TerrainType.Hills
        || t == TerrainType.Highlands || t == TerrainType.Steppe || t == TerrainType.Tundra || t == TerrainType.Savanna || t == TerrainType.Taiga;

    /// Where bedrock pokes through (0 none .. 1 bare rock), field metres.
    public static float Outcrop(float mx, float mz, float ox, float oz)
    {
        float n = P(mx / 46f + ox * 0.7f + 3.1f, mz / 46f + oz * 0.7f + 8.4f) * 0.72f + P(mx / 12f + oz, mz / 12f + ox) * 0.34f;
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.76f, 0.9f, n));
    }

    /// The biome's ground colour at (mx, mz), or `fallback` for terrains without a palette.
    public static Color BaseColour(TerrainType t, float mx, float mz, float ox, float oz, Color fallback)
    {
        if (!pal.TryGetValue(t, out var c)) return fallback;
        float a = P(mx / 38f + ox * 1.3f, mz / 38f + oz * 1.3f);
        float b = P(mx / 9f + oz * 0.7f + 11f, mz / 9f + ox * 0.7f + 4f);
        var col = Color.Lerp(c[0], c[1], Mathf.SmoothStep(0f, 1f, a));
        col = Color.Lerp(col, c[2], Mathf.SmoothStep(0.45f, 0.85f, b) * 0.7f);
        if (AlienGround.a > 0f && Vegetated(t))
        {
            float l = col.grayscale;
            col = Color.Lerp(col, new Color(AlienGround.r, AlienGround.g, AlienGround.b) * (0.6f + l), AlienGround.a);
        }
        col.a = 1f;
        return col;
    }

    // ---- detail channels -----------------------------------------------------------------------

    const int Ch = 12;
    // indices
    const int Grass = 0, Sand = 1, Cracked = 2, Snow = 3, Litter = 4, Mud = 5, Rock = 6, Dust = 7, Crystal = 8, Ice = 9, Salt = 10, Ember = 11;

    static void Weights(TerrainType t, float[] w)
    {
        for (int i = 0; i < Ch; i++) w[i] = 0f;
        switch (t)
        {
            case TerrainType.Grassland: case TerrainType.Plains: case TerrainType.Hills: case TerrainType.Island: w[Grass] = 1f; break;
            case TerrainType.Savanna: case TerrainType.Steppe: w[Grass] = 0.7f; w[Dust] = 0.3f; break;
            case TerrainType.Highlands: w[Grass] = 0.6f; w[Rock] = 0.25f; break;
            case TerrainType.Forest: case TerrainType.Jungle: w[Litter] = 1f; break;
            case TerrainType.Taiga: w[Litter] = 0.8f; w[Grass] = 0.2f; break;
            case TerrainType.Swamp: w[Mud] = 1f; break;
            case TerrainType.Tundra: w[Grass] = 0.5f; w[Dust] = 0.3f; break;
            case TerrainType.Mountains: w[Rock] = 1f; break;
            case TerrainType.Canyon: w[Rock] = 0.6f; w[Sand] = 0.4f; break;
            case TerrainType.Badlands: w[Cracked] = 0.6f; w[Rock] = 0.4f; break;
            case TerrainType.Desert: case TerrainType.Dunes: case TerrainType.Beach: w[Sand] = 1f; break;
            case TerrainType.SaltFlat: w[Salt] = 1f; break;
            case TerrainType.CrackedGround: w[Cracked] = 1f; break;
            case TerrainType.Wasteland: w[Cracked] = 0.4f; w[Dust] = 0.6f; break;
            case TerrainType.Snow: w[Snow] = 1f; break;
            case TerrainType.Glacier: w[Ice] = 0.6f; w[Snow] = 0.4f; break;
            case TerrainType.Ice: case TerrainType.FrozenSea: w[Ice] = 1f; break;
            case TerrainType.CryoVolcano: w[Ice] = 0.5f; w[Snow] = 0.5f; break;
            case TerrainType.AshWaste: w[Dust] = 1f; w[Ember] = 0.25f; break;
            case TerrainType.LavaRock: w[Rock] = 0.5f; w[Ember] = 0.6f; w[Dust] = 0.3f; break;
            case TerrainType.ObsidianFlat: w[Rock] = 0.4f; w[Ember] = 0.15f; w[Ice] = 0.3f; break;
            case TerrainType.MagmaField: case TerrainType.MoltenRock: case TerrainType.Volcano: w[Ember] = 0.4f; w[Rock] = 0.3f; break;
            case TerrainType.Regolith: case TerrainType.Crater: case TerrainType.Barren: w[Dust] = 1f; break;
            case TerrainType.CrystalField: w[Crystal] = 1f; break;
            case TerrainType.MetallicCrust: w[Rock] = 0.4f; w[Crystal] = 0.2f; w[Cracked] = 0.4f; break;
            case TerrainType.GeyserField: w[Cracked] = 0.5f; w[Salt] = 0.3f; break;
        }
    }

    /// One terrain's surface weights as the three UV vectors (VegetationGallery's swatches).
    public static void SwatchWeights(TerrainType t, out Vector4 a, out Vector4 b, out Vector4 c)
    {
        var w = new float[Ch];
        Weights(t, w);
        a = new Vector4(w[0], w[1], w[2], w[3]); b = new Vector4(w[4], w[5], w[6], w[7]); c = new Vector4(w[8], w[9], w[10], w[11]);
    }

    /// Compute the per-vertex surface weights and put them on the field's terrain chunk meshes (UV0..2).
    /// `paintA` = built paint strength (roads, plazas: no natural detail there).
    public static void ApplyDetail(BattlefieldBuilder.Result res, TerrainType[] vType, float[] vCelsius, Vector3[] normals, float[] paintA, float ox, float oz)
    {
        var d = res.data;
        int V = d.vertsX, VV = V * V;
        float tm = BattlefieldScale.TileMetres;
        var ch = new float[Ch][];
        for (int k = 0; k < Ch; k++) ch[k] = new float[VV];
        var w = new float[Ch];
        for (int vz = 0; vz < V; vz++)
            for (int vx = 0; vx < V; vx++)
            {
                int vi = vz * V + vx;
                Weights(vType[vi], w);
                float mx = vx * tm, mz = vz * tm;
                if (OutcropTerrain(vType[vi]))
                {
                    float o = Outcrop(mx, mz, ox, oz);
                    if (o > 0f) { w[Rock] += o; w[Grass] *= 1f - o; w[Litter] *= 1f - o; }
                }
                float slope = 1f - normals[vi].y;
                float celsius = vCelsius[vi];
                if (celsius < -3f && !GroundTerrainRules.IsWater(vType[vi]))
                    w[Snow] = Mathf.Max(w[Snow], Mathf.Clamp01((-3f - celsius) / 10f) * Mathf.Clamp01(1.2f - slope * 4f));
                float keep = 1f - Mathf.Clamp01(paintA[vi] * 1.5f);
                float wy = d.waterY[vi];
                if (!float.IsNaN(wy) && wy > d.height[vi] + 0.05f) keep = 0f;
                for (int k = 0; k < Ch; k++) ch[k][vi] = w[k] * keep;
            }
        var tmp = new float[VV];
        for (int k = 0; k < Ch; k++) Blur(ch[k], tmp, V, 2);

        var uv0 = new List<Vector4>(4300); var uv1 = new List<Vector4>(4300); var uv2 = new List<Vector4>(4300);
        var pos = new List<Vector3>(4300);
        foreach (var m in res.meshes)
        {
            if (m == null || !m.name.StartsWith("BattlefieldChunk_")) continue;
            pos.Clear(); m.GetVertices(pos);
            uv0.Clear(); uv1.Clear(); uv2.Clear();
            foreach (var p in pos)
            {
                int gx = Mathf.Clamp(Mathf.RoundToInt(p.x / tm), 0, V - 1), gz = Mathf.Clamp(Mathf.RoundToInt(p.z / tm), 0, V - 1);
                int vi = gz * V + gx;
                uv0.Add(new Vector4(ch[Grass][vi], ch[Sand][vi], ch[Cracked][vi], ch[Snow][vi]));
                uv1.Add(new Vector4(ch[Litter][vi], ch[Mud][vi], ch[Rock][vi], ch[Dust][vi]));
                uv2.Add(new Vector4(ch[Crystal][vi], ch[Ice][vi], ch[Salt][vi], ch[Ember][vi]));
            }
            m.SetUVs(0, uv0); m.SetUVs(1, uv1); m.SetUVs(2, uv2);
        }
    }

    static void Blur(float[] a, float[] tmp, int n, int r)
    {
        float inv = 1f / (2 * r + 1);
        for (int y = 0; y < n; y++)
        {
            int row = y * n;
            float sum = 0f;
            for (int k = -r; k <= r; k++) sum += a[row + Mathf.Clamp(k, 0, n - 1)];
            for (int x = 0; x < n; x++)
            {
                tmp[row + x] = sum * inv;
                sum += a[row + Mathf.Min(n - 1, x + r + 1)] - a[row + Mathf.Max(0, x - r)];
            }
        }
        for (int x = 0; x < n; x++)
        {
            float sum = 0f;
            for (int k = -r; k <= r; k++) sum += tmp[Mathf.Clamp(k, 0, n - 1) * n + x];
            for (int y = 0; y < n; y++)
            {
                a[y * n + x] = sum * inv;
                sum += tmp[Mathf.Min(n - 1, y + r + 1) * n + x] - tmp[Mathf.Max(0, y - r) * n + x];
            }
        }
    }
}

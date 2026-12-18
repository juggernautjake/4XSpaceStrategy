using System.Collections.Generic;
using UnityEngine;

/// OLD SAVES ON THE CUBE-SPHERE GRID (2026-12-18, docs/cube-sphere-plan.md; Q22: "always convert").
///
/// A save written on the lat/long grid stores each world's biomes as a W x H lat/long raster and its
/// structures at lat/long cells. When that world now regenerates as a cube-sphere, nothing lines up:
/// the dimensions differ and a cell index means a different place. This converts the save onto the cube:
///
/// - TERRAIN: every cube cell takes the saved biome at the point of the old map under its centre.
/// - STRUCTURES: each keeps its shape and moves to the cube cell under its old centre. A footprint may
///   not cross a face seam, and two may not overlap, so one that doesn't fit there takes the nearest
///   free spot that does. Drawn shapes (painted areas) move cell by cell.
/// - CITY STOCKPILES are keyed by their city's origin cell; they follow the city (RemapStocks).
///
/// Ground under a structure isn't checked: a building that lands half on a coast keeps standing, as it
/// would after terraforming.
public static class CubeSaveConvert
{
    static readonly Dictionary<long, Vector2Int> moved = new Dictionary<long, Vector2Int>();

    static long Key(int bodyId, int x, int y) => ((long)bodyId << 32) | ((long)(x & 0xFFFF) << 16) | (long)(y & 0xFFFF);

    /// Call once at the start of a load.
    public static void Reset() { moved.Clear(); Converted = 0; }

    /// Worlds converted during this load (for the log).
    public static int Converted { get; private set; }

    /// Does a world saved as oldW x oldH need converting onto its regenerated surface?
    public static bool Needed(PlanetSurface s, int oldW, int oldH)
        => SphereGrid.IsCube(s) && oldW > 0 && oldH > 0 && !SphereGrid.IsCube(oldW, oldH);

    /// The saved biome under each cube cell. `cells` is the decoded old raster (row-major, oldW wide).
    public static void Terrain(PlanetSurface s, byte[] cells, int oldW, int oldH)
    {
        if (s == null || cells == null || cells.Length < oldW * oldH) return;
        for (int y = 0; y < s.height; y++)
            for (int x = 0; x < s.width; x++)
            {
                var t = s.tiles[x, y];
                if (t == null) continue;
                var uv = SphereGrid.CellUV(s, x, y);
                int ox = Mathf.Clamp(Mathf.FloorToInt(uv.x * oldW), 0, oldW - 1);
                int oy = Mathf.Clamp(Mathf.FloorToInt(uv.y * oldH), 0, oldH - 1);
                t.type = (TerrainType)cells[oy * oldW + ox];
                // Same rule as the plain restore: a tile with nothing lying on it is its own ground.
                if (!PlanetTerrainGenerator.IsCover(t.type)) t.ground = t.type;
            }
        Converted++;
    }

    /// Move every structure of `b` from its lat/long cells (oldW x oldH) onto the cube surface.
    public static void Buildings(CelestialBody b, int oldW, int oldH)
    {
        var s = b?.surface;
        if (s == null || b.placedBuildings == null || b.placedBuildings.Count == 0) return;

        // The seat of government first, then the biggest: they are the hardest to fit.
        var order = new List<PlacedBuilding>(b.placedBuildings);
        order.Sort((p, q) =>
        {
            int cp = p.Type == SurfaceBuildingType.PlanetCapitol ? 0 : 1, cq = q.Type == SurfaceBuildingType.PlanetCapitol ? 0 : 1;
            if (cp != cq) return cp.CompareTo(cq);
            return SurfaceBuildingDatabase.Footprint(q).Count.CompareTo(SurfaceBuildingDatabase.Footprint(p).Count);
        });

        var taken = new HashSet<Vector2Int>();
        var dropped = new List<PlacedBuilding>();
        foreach (var pb in order)
        {
            int ox = pb.x, oy = pb.y;
            bool ok = pb.HasDrawnShape ? MoveDrawn(s, pb, oldW, oldH, taken) : MoveShaped(s, pb, oldW, oldH, taken);
            if (!ok) { dropped.Add(pb); continue; }
            moved[Key(b.id, ox, oy)] = new Vector2Int(pb.x, pb.y);
        }
        foreach (var pb in dropped) b.placedBuildings.Remove(pb);
        if (dropped.Count > 0)
            Debug.LogWarning($"[CubeSaveConvert] {b.name}: {dropped.Count} structure(s) found no room on the cube grid and were removed.");
    }

    static Vector3 OldCentre(List<Vector2Int> cells, int oldW, int oldH)
    {
        Vector3 sum = Vector3.zero;
        foreach (var c in cells)
            sum += SphereGrid.CellDir(oldW, oldH, ((c.x % oldW) + oldW) % oldW, Mathf.Clamp(c.y, 0, oldH - 1));
        return sum.sqrMagnitude > 1e-8f ? sum.normalized : Vector3.forward;
    }

    static bool MoveShaped(PlanetSurface s, PlacedBuilding pb, int oldW, int oldH, HashSet<Vector2Int> taken)
    {
        var rel = SurfaceBuildingDatabase.CellsOf(pb.Type, pb.rotation);
        if (rel == null || rel.Length == 0) return false;
        var old = SurfaceBuildingDatabase.Footprint(pb);
        var target = SphereGrid.CellAt(s, OldCentre(old, oldW, oldH));

        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var c in rel) { minX = Mathf.Min(minX, c.x); minY = Mathf.Min(minY, c.y); maxX = Mathf.Max(maxX, c.x); maxY = Mathf.Max(maxY, c.y); }
        int fw = maxX - minX + 1, fh = maxY - minY + 1;

        // Candidate anchors in rings of growing distance round the target, on any face.
        var ring = new List<Vector2Int>();
        for (int r = 0; r <= 24; r += r < 4 ? 1 : 2)
        {
            SphereGrid.Disc(s, target.x, target.y, r, ring);
            ring.Sort((a, c) => SphereGrid.CellDistance(s, a, target).CompareTo(SphereGrid.CellDistance(s, c, target)));
            foreach (var centre in ring)
            {
                // Put the footprint's middle on the candidate, then pull it back onto the candidate's face.
                int ax = centre.x - minX - (fw - 1) / 2, ay = centre.y - minY - (fh - 1) / 2;
                SphereGrid.FaceOf(s.width, centre.x, centre.y, out int ci, out int cj);
                int n = SphereGrid.FaceN(s.width);
                int faceX0 = centre.x - ci, faceY0 = centre.y - cj;
                if (fw > n || fh > n) return false;
                ax = Mathf.Clamp(ax + minX, faceX0, faceX0 + n - fw) - minX;
                ay = Mathf.Clamp(ay + minY, faceY0, faceY0 + n - fh) - minY;
                if (!SphereGrid.FootprintFits(s.width, s.height, ax + minX, ay + minY, fw, fh)) continue;
                bool free = true;
                foreach (var c in rel) if (taken.Contains(new Vector2Int(ax + c.x, ay + c.y))) { free = false; break; }
                if (!free) continue;
                pb.x = ax; pb.y = ay;
                foreach (var c in rel) taken.Add(new Vector2Int(ax + c.x, ay + c.y));
                return true;
            }
        }
        return false;
    }

    static bool MoveDrawn(PlanetSurface s, PlacedBuilding pb, int oldW, int oldH, HashSet<Vector2Int> taken)
    {
        var cells = new List<Vector2Int>();
        var seen = new HashSet<Vector2Int>();
        for (int i = 0; i < pb.cellsX.Count; i++)
        {
            int x = ((pb.cellsX[i] % oldW) + oldW) % oldW, y = Mathf.Clamp(pb.cellsY[i], 0, oldH - 1);
            var c = SphereGrid.CellAt(s, SphereGrid.CellDir(oldW, oldH, x, y));
            if (taken.Contains(c) || !seen.Add(c)) continue;
            cells.Add(c);
        }
        if (cells.Count == 0) return false;
        pb.cellsX.Clear(); pb.cellsY.Clear();
        foreach (var c in cells) { pb.cellsX.Add(c.x); pb.cellsY.Add(c.y); taken.Add(c); }
        // The origin of a drawn shape is its first cell.
        pb.x = cells[0].x; pb.y = cells[0].y;
        return true;
    }

    /// City stockpiles are keyed by their city's origin cell: point them at where the city went.
    public static void RemapStocks(List<CityStockDTO> stocks)
    {
        if (stocks == null || moved.Count == 0) return;
        foreach (var st in stocks)
            if (st != null && st.bodyId >= 0 && moved.TryGetValue(Key(st.bodyId, st.x, st.y), out var to))
            { st.x = to.x; st.y = to.y; }
    }
}

using UnityEngine;

// ============================================================================================
// STATION INTERIOR KIT — the meshes of a station's decks (2026-12-18)
//
// Jacob: "...space station takeovers..." — the inside of the station you just boarded.
//
// Kit pieces, all built from UnitMeshBuilder boxes and cylinders on the GroundUnit shader (vertex colour,
// alpha 0.5 = glowing):
//   SHELL     deck plates per room (gratings in corridors), ceilings, wall runs (merged per row, as tall as the
//             ceiling they face), door lintels, hazard stripes at every doorway, the hangar's blue containment
//             field across the open bay mouth, the bridge's viewport onto space.
//   LIGHTS    ceiling panels per room kind: cool white corridors, red emergency light in the breached section and
//             airlocks, amber cargo, orange reactor, blue bridge, floodlights in the hangar.
//   PROPS     crates and cargo containers, consoles with lit screens, bunks, barricades, gantry pillars, a parked
//             shuttle, the reactor core (a glowing column ringed with containment bands), coolant tanks, the
//             control-node consoles.
//   DOORS     two sliding leaves per door (StationInterior.Tick animates them), a red / green lamp over each face.
// The meshes are built once per layout (StationLayout.kitCache) and reused by every battle on that layout.
// ============================================================================================
public static class StationInteriorKit
{
    sealed class Meshes { public Mesh shell, lights, props, leaf, lampRed, lampGreen; }

    static Color P(float r, float g, float b) => UnitPaint.Plain(r, g, b);
    static Color G(float r, float g, float b) => UnitPaint.Glow(new Color(r, g, b));

    static Color FloorCol(StationRoomKind k) => k switch
    {
        StationRoomKind.Hangar => P(0.30f, 0.32f, 0.33f),
        StationRoomKind.Reactor => P(0.30f, 0.24f, 0.21f),
        StationRoomKind.Bridge => P(0.21f, 0.24f, 0.33f),
        StationRoomKind.Cargo => P(0.33f, 0.32f, 0.26f),
        StationRoomKind.Quarters => P(0.36f, 0.33f, 0.30f),
        StationRoomKind.Airlock => P(0.27f, 0.27f, 0.27f),
        _ => P(0.24f, 0.26f, 0.29f),
    };

    static Color WallCol(StationRoom r)
    {
        if (r == null) return P(0.43f, 0.45f, 0.48f);
        if (r.vacuum) return P(0.39f, 0.35f, 0.35f);
        return r.kind switch
        {
            StationRoomKind.Hangar => P(0.48f, 0.49f, 0.52f),
            StationRoomKind.Reactor => P(0.43f, 0.35f, 0.30f),
            StationRoomKind.Bridge => P(0.35f, 0.39f, 0.49f),
            StationRoomKind.Cargo => P(0.49f, 0.46f, 0.38f),
            StationRoomKind.Quarters => P(0.55f, 0.52f, 0.48f),
            _ => P(0.46f, 0.49f, 0.55f),
        };
    }

    static Color LightCol(StationRoom r)
    {
        if (r.vacuum) return G(1f, 0.18f, 0.12f);
        return r.kind switch
        {
            StationRoomKind.Hangar => G(0.85f, 0.92f, 1f),
            StationRoomKind.Reactor => G(1f, 0.55f, 0.2f),
            StationRoomKind.Bridge => G(0.45f, 0.7f, 1f),
            StationRoomKind.Cargo => G(1f, 0.8f, 0.45f),
            StationRoomKind.Quarters => G(1f, 0.85f, 0.65f),
            StationRoomKind.Airlock => G(1f, 0.25f, 0.15f),
            _ => G(0.8f, 0.9f, 1f),
        };
    }

    public static GameObject Build(StationInterior si, Transform parent)
    {
        var L = si.L;
        if (!(L.kitCache is Meshes m)) { m = Make(L); L.kitCache = m; }
        var root = new GameObject("StationInterior");
        root.transform.SetParent(parent, false);
        root.transform.position = si.origin;
        Part(root.transform, "Shell", m.shell);
        Part(root.transform, "Lights", m.lights);
        Part(root.transform, "Props", m.props);
        foreach (var d in L.doors)
        {
            if (d.arch) continue;
            var rot = Quaternion.LookRotation(d.normal);
            d.leafL = Part(root.transform, "DoorL " + d.name, m.leaf).transform;
            d.leafR = Part(root.transform, "DoorR " + d.name, m.leaf).transform;
            d.leafL.localRotation = rot; d.leafR.localRotation = rot;
            d.lampRed = Part(root.transform, "LampRed", m.lampRed);
            d.lampGreen = Part(root.transform, "LampGreen", m.lampGreen);
            d.lampRed.transform.localPosition = d.lampGreen.transform.localPosition = d.centre;
            d.lampRed.transform.localRotation = d.lampGreen.transform.localRotation = rot;
            d.lampRed.SetActive(d.locked); d.lampGreen.SetActive(!d.locked);
        }
        si.view = root;
        si.Tick(0f);
        return root;
    }

    static GameObject Part(Transform parent, string name, Mesh mesh)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = GroundUnitModels.Material;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        GroundUnitModels.SetTint(mr, new Color(0.75f, 0.2f, 0.15f));
        return go;
    }

    static Meshes Make(StationLayout L)
    {
        var m = new Meshes();
        float M = StationLayout.ModM;
        int N = L.N;

        // ---- shell ------------------------------------------------------------------------------
        var b = new UnitMeshBuilder();
        foreach (var r in L.rooms)
        {
            var rc = r.rect;
            Vector3 c = new Vector3(rc.center.x * M, 0f, rc.center.y * M);
            Vector3 size = new Vector3(rc.width * M, 0.4f, rc.height * M);
            b.Box(c + Vector3.down * 0.2f, size, FloorCol(r.kind));
            b.Box(c + Vector3.up * (r.ceiling + 0.2f), size, P(0.24f, 0.24f, 0.27f));
            if (r.kind == StationRoomKind.Corridor)
            {
                // Grating seams across the walkway.
                for (int k = -3; k <= 3; k++)
                {
                    b.Box(c + new Vector3(k * 1.2f, 0.01f, 0f), new Vector3(0.06f, 0.02f, 8f), P(0.09f, 0.09f, 0.1f));
                    b.Box(c + new Vector3(0f, 0.01f, k * 1.2f), new Vector3(8f, 0.02f, 0.06f), P(0.09f, 0.09f, 0.1f));
                }
            }
            else
            {
                // Deck plate lines every 4 m.
                for (float x = rc.xMin * M + 4f; x < rc.xMax * M; x += 4f) b.Box(new Vector3(x, 0.01f, c.z), new Vector3(0.05f, 0.02f, rc.height * M - 4f), P(0.1f, 0.1f, 0.11f));
                for (float z = rc.yMin * M + 4f; z < rc.yMax * M; z += 4f) b.Box(new Vector3(c.x, 0.01f, z), new Vector3(rc.width * M - 4f, 0.02f, 0.05f), P(0.1f, 0.1f, 0.11f));
            }
        }
        // Walls, merged along rows.
        for (int tz = 0; tz < N; tz++)
        {
            int run = -1; float runTop = 0f; int runRoom = -2;
            for (int tx = 0; tx <= N; tx++)
            {
                int i = tz * N + tx;
                bool wall = tx < N && L.visibleWall[i];
                float t = wall ? L.top[i] : 0f;
                int rr = wall ? WallRoom(L, tx, tz) : -2;
                if (run >= 0 && (!wall || Mathf.Abs(t - runTop) > 0.01f || rr != runRoom))
                {
                    float x0 = run * 2f, x1 = tx * 2f;
                    var col = WallCol(runRoom >= 0 ? L.rooms[runRoom] : null);
                    b.Box(new Vector3((x0 + x1) * 0.5f, runTop * 0.5f, tz * 2f + 1f), new Vector3(x1 - x0, runTop, 2f), col);
                    // a dark skirting and a trim band
                    b.Box(new Vector3((x0 + x1) * 0.5f, 0.2f, tz * 2f + 1f), new Vector3(x1 - x0 + 0.04f, 0.4f, 2.04f), UnitPaint.Dark(col, 0.5f));
                    // a lit strip at shoulder height (the room's light colour, dimmed): walls read in the dark
                    Color strip = runRoom >= 0 ? UnitPaint.Dark(LightCol(L.rooms[runRoom]), 0.32f) : UnitPaint.Dark(col, 0.7f);
                    b.Box(new Vector3((x0 + x1) * 0.5f, 2.6f, tz * 2f + 1f), new Vector3(x1 - x0 + 0.04f, 0.14f, 2.04f), strip);
                    if (runTop > 6f) b.Box(new Vector3((x0 + x1) * 0.5f, runTop - 1.2f, tz * 2f + 1f), new Vector3(x1 - x0 + 0.04f, 0.14f, 2.04f), strip);
                    run = -1;
                }
                if (wall && run < 0) { run = tx; runTop = t; runRoom = rr; }
            }
        }
        // Door lintels and hazard stripes.
        foreach (var d in L.doors)
        {
            if (d.arch) continue;
            var rot = Quaternion.LookRotation(d.normal);
            float ca = L.rooms[d.roomA].ceiling, cb = L.rooms[d.roomB].ceiling;
            float h = StationLayout.DoorH;
            b.Box(d.centre - d.normal * 1f + Vector3.up * (h + (ca - h) * 0.5f), new Vector3(4f, ca - h, 2f), rot, P(0.26f, 0.27f, 0.3f));
            b.Box(d.centre + d.normal * 1f + Vector3.up * (h + (cb - h) * 0.5f), new Vector3(4f, cb - h, 2f), rot, P(0.26f, 0.27f, 0.3f));
            for (int k = -1; k <= 1; k += 2)
                for (int s = 0; s < 4; s++)
                    b.Box(d.centre + d.normal * (k * 2.6f) + d.lateral * (-1.5f + s) + Vector3.up * 0.015f, new Vector3(0.5f, 0.03f, 0.9f), rot * Quaternion.Euler(0f, 35f, 0f), s % 2 == 0 ? P(0.85f, 0.65f, 0.1f) : P(0.1f, 0.1f, 0.1f));
        }
        // The hangar's containment field and the bridge viewport.
        {
            var hr = L.rooms[L.hangar].rect;
            float z = hr.yMin * M + 2.03f, w = hr.width * M - 4f;
            b.Box(new Vector3(hr.center.x * M, 6.5f, z), new Vector3(w, 12f, 0.05f), G(0.15f, 0.35f, 0.7f));
            for (float x = hr.xMin * M + 4f; x < hr.xMax * M - 2f; x += 6f) b.Box(new Vector3(x, 6.5f, z + 0.03f), new Vector3(0.15f, 12f, 0.04f), G(0.4f, 0.75f, 1f));
            var br = L.rooms[L.bridge].rect;
            float bz = br.yMax * M - 2.03f, bw = br.width * M - 10f;
            b.Box(new Vector3(br.center.x * M, 3.5f, bz), new Vector3(bw, 4.4f, 0.05f), G(0.02f, 0.03f, 0.08f));
            var rng = new System.Random(L.seed + 7);
            for (int s = 0; s < 70; s++)
            {
                float sx = br.center.x * M + ((float)rng.NextDouble() - 0.5f) * bw, sy = 1.4f + (float)rng.NextDouble() * 4.2f;
                float sz = 0.03f + (float)rng.NextDouble() * 0.06f;
                b.Box(new Vector3(sx, sy, bz - 0.03f), new Vector3(sz, sz, 0.02f), G(0.9f, 0.92f, 1f));
            }
            // a sliver of the gas giant in the corner of the viewport
            b.Sphere(new Vector3(br.center.x * M + bw * 0.3f, 2.2f, bz + 0.6f), new Vector3(2.6f, 2.6f, 0.4f), G(0.45f, 0.3f, 0.2f), 14);
            // window mullions
            for (float x = br.xMin * M + 5f; x <= br.xMax * M - 5f; x += 4f) b.Box(new Vector3(x, 3.5f, bz - 0.05f), new Vector3(0.2f, 4.4f, 0.08f), P(0.15f, 0.16f, 0.2f));
        }
        m.shell = b.ToMesh("StationShell");

        // ---- lights -------------------------------------------------------------------------------
        var lb = new UnitMeshBuilder();
        for (int ri = 0; ri < L.rooms.Count; ri++)
        {
            var r = L.rooms[ri];
            var rc = r.rect;
            Color lc = LightCol(r);
            float y = r.ceiling - 0.06f;
            if (r.kind == StationRoomKind.Corridor)
            {
                Vector3 c = new Vector3(rc.center.x * M, y, rc.center.y * M);
                lb.Box(c, new Vector3(1.2f, 0.1f, 1.2f), lc);
                var cell = new Vector2Int(rc.xMin, rc.yMin);
                for (int k = 0; k < 4; k++)
                {
                    var dirv = k == 0 ? Vector2Int.right : k == 1 ? Vector2Int.left : k == 2 ? Vector2Int.up : Vector2Int.down;
                    if (L.LinkAt(cell, cell + dirv) < 0) continue;
                    Vector3 dv = new Vector3(dirv.x, 0f, dirv.y);
                    lb.Box(c + dv * 3.6f, new Vector3(dirv.x != 0 ? 5f : 0.35f, 0.1f, dirv.y != 0 ? 5f : 0.35f), lc);
                }
                // floor guide lights along the walkway edges
                lb.Box(new Vector3(c.x - 3.9f, 0.06f, c.z), new Vector3(0.12f, 0.1f, 0.6f), UnitPaint.Dark(lc, 0.6f));
                lb.Box(new Vector3(c.x + 3.9f, 0.06f, c.z), new Vector3(0.12f, 0.1f, 0.6f), UnitPaint.Dark(lc, 0.6f));
            }
            else
            {
                float step = r.kind == StationRoomKind.Hangar ? 10f : 7f;
                Vector3 panel = r.kind == StationRoomKind.Hangar ? new Vector3(3.5f, 0.2f, 3.5f) : new Vector3(3f, 0.1f, 0.8f);
                for (float x = rc.xMin * M + step * 0.6f; x < rc.xMax * M - 2f; x += step)
                    for (float z = rc.yMin * M + step * 0.6f; z < rc.yMax * M - 2f; z += step)
                        lb.Box(new Vector3(x, y, z), panel, lc);
                if (r.kind == StationRoomKind.Airlock || r.kind == StationRoomKind.Hangar)
                {
                    // warning beacons on the walls
                    Vector3 c = new Vector3(rc.center.x * M, 3.4f, rc.center.y * M);
                    lb.Box(c + new Vector3(rc.width * M * 0.5f - 2.1f, 0f, 0f), new Vector3(0.15f, 0.3f, 0.6f), G(1f, 0.45f, 0.1f));
                    lb.Box(c - new Vector3(rc.width * M * 0.5f - 2.1f, 0f, 0f), new Vector3(0.15f, 0.3f, 0.6f), G(1f, 0.45f, 0.1f));
                }
            }
        }
        m.lights = lb.ToMesh("StationLights");

        // ---- props --------------------------------------------------------------------------------
        var pb = new UnitMeshBuilder();
        var prng = new System.Random(L.seed + 3);
        foreach (var p in L.props)
        {
            Vector3 c = new Vector3((p.tx + p.w * 0.5f) * 2f, 0f, (p.tz + p.h * 0.5f) * 2f);
            float W = p.w * 2f, D = p.h * 2f, H = p.height;
            switch (p.kind)
            {
                case 0: case 9:
                {
                    Color cc = p.kind == 9 ? (prng.NextDouble() < 0.5 ? P(0.55f, 0.3f, 0.12f) : P(0.2f, 0.3f, 0.38f)) : P(0.32f, 0.33f, 0.28f);
                    pb.Box(c + Vector3.up * H * 0.5f, new Vector3(W - 0.25f, H, D - 0.25f), cc);
                    pb.Box(c + Vector3.up * H * 0.5f, new Vector3(W - 0.1f, 0.15f, D - 0.1f), UnitPaint.Dark(cc, 0.6f));
                    pb.Box(c + Vector3.up * (H - 0.1f), new Vector3(W - 0.1f, 0.12f, D - 0.1f), UnitPaint.Dark(cc, 0.6f));
                    if (p.kind == 9) pb.Box(c + new Vector3(0f, H * 0.5f, -(D - 0.25f) * 0.5f - 0.01f), new Vector3(W * 0.5f, 0.3f, 0.02f), P(0.9f, 0.9f, 0.85f));
                    break;
                }
                case 1:
                    pb.Box(c + Vector3.up * 0.45f, new Vector3(W - 0.3f, 0.9f, D - 0.6f), P(0.16f, 0.17f, 0.2f));
                    pb.Box(c + new Vector3(0f, 1.0f, 0.1f), new Vector3(W - 0.5f, 0.45f, 0.08f), Quaternion.Euler(-25f, 0f, 0f), G(0.2f, 0.75f, 0.9f));
                    break;
                case 2:
                    pb.Box(c + Vector3.up * 0.35f, new Vector3(W - 0.2f, 0.7f, D - 0.4f), P(0.3f, 0.3f, 0.32f));
                    pb.Box(c + Vector3.up * 0.78f, new Vector3(W - 0.4f, 0.18f, D - 0.6f), P(0.25f, 0.3f, 0.42f));
                    pb.Box(c + new Vector3(-(W - 0.3f) * 0.5f, 0.75f, 0f), new Vector3(0.12f, 1.5f, D - 0.4f), P(0.22f, 0.22f, 0.24f));
                    break;
                case 3:
                    pb.Taper(c + Vector3.up * H * 0.5f, new Vector3(W - 0.2f, H, D - 0.9f), 0.8f, P(0.36f, 0.37f, 0.39f));
                    pb.Box(c + Vector3.up * (H - 0.2f), new Vector3(W - 0.3f, 0.12f, D - 0.85f), P(0.85f, 0.6f, 0.1f));
                    break;
                case 4:
                    pb.Box(c + Vector3.up * H * 0.5f, new Vector3(1.4f, H, 1.4f), P(0.28f, 0.29f, 0.31f));
                    pb.Box(c + Vector3.up * 3.2f, new Vector3(1.5f, 0.2f, 1.5f), G(0.6f, 0.75f, 1f));
                    break;
                case 5:
                {
                    // A parked shuttle, nose to +x.
                    Color hull = P(0.62f, 0.6f, 0.56f);
                    pb.Taper(c + Vector3.up * 1.6f, new Vector3(W - 1.2f, 2.4f, 3.6f), 0.7f, hull);
                    pb.Box(c + new Vector3(W * 0.35f, 2.2f, 0f), new Vector3(1.6f, 0.8f, 2.4f), Quaternion.Euler(0f, 0f, -20f), G(0.3f, 0.6f, 0.9f));
                    pb.Box(c + new Vector3(-1f, 1.2f, 0f), new Vector3(4f, 0.25f, D - 0.4f), UnitPaint.Dark(hull, 0.8f));
                    pb.Box(c + new Vector3(-(W - 1.2f) * 0.5f - 0.1f, 1.6f, -0.9f), new Vector3(0.2f, 0.9f, 0.9f), G(0.4f, 0.7f, 1f));
                    pb.Box(c + new Vector3(-(W - 1.2f) * 0.5f - 0.1f, 1.6f, 0.9f), new Vector3(0.2f, 0.9f, 0.9f), G(0.4f, 0.7f, 1f));
                    pb.Box(c + new Vector3(0f, 0.25f, -1.4f), new Vector3(W - 3f, 0.5f, 0.3f), P(0.2f, 0.2f, 0.22f));
                    pb.Box(c + new Vector3(0f, 0.25f, 1.4f), new Vector3(W - 3f, 0.5f, 0.3f), P(0.2f, 0.2f, 0.22f));
                    UnitPaintMark(pb, c + new Vector3(0f, 2.81f, 0f), new Vector3(3f, 0.02f, 1.2f));
                    break;
                }
                case 6:
                    pb.Cyl(c, c + Vector3.up * 1.2f, 3.2f, P(0.24f, 0.22f, 0.21f), 16);
                    pb.Cyl(c + Vector3.up * 1.2f, c + Vector3.up * H, 2.1f, G(1f, 0.5f, 0.15f), 16, 2.1f, false);
                    for (float y = 2.5f; y < H - 0.5f; y += 3f) pb.Cyl(c + Vector3.up * y, c + Vector3.up * (y + 0.5f), 2.6f, P(0.3f, 0.28f, 0.27f), 16);
                    pb.Cyl(c + Vector3.up * (H - 1.2f), c + Vector3.up * H, 3.2f, P(0.24f, 0.22f, 0.21f), 16);
                    break;
                case 7:
                    pb.Cyl(c, c + Vector3.up * H, 0.85f, P(0.35f, 0.38f, 0.36f), 12);
                    pb.Cyl(c + Vector3.up * (H * 0.6f), c + Vector3.up * (H * 0.6f + 0.25f), 0.9f, G(0.3f, 0.9f, 0.6f), 12);
                    break;
                case 8:
                    pb.Box(c + Vector3.up * 0.6f, new Vector3(1.2f, 1.2f, 1.2f), P(0.22f, 0.24f, 0.28f));
                    pb.Box(c + Vector3.up * 1.22f, new Vector3(1f, 0.06f, 1f), G(0.25f, 0.9f, 1f));
                    pb.Cyl(c + Vector3.up * 1.25f, c + Vector3.up * 2.6f, 0.08f, G(0.25f, 0.9f, 1f), 6);
                    break;
            }
        }
        m.props = pb.ToMesh("StationProps");

        // ---- doors --------------------------------------------------------------------------------
        var db = new UnitMeshBuilder();
        db.Box(Vector3.zero, new Vector3(2.05f, StationLayout.DoorH - 0.05f, 0.35f), P(0.36f, 0.37f, 0.4f));
        db.Box(new Vector3(0f, 0f, 0f), new Vector3(2.07f, 0.25f, 0.37f), P(0.85f, 0.6f, 0.1f));
        db.Box(new Vector3(0f, 0.9f, 0f), new Vector3(0.3f, 1.2f, 0.38f), G(0.3f, 0.45f, 0.6f));
        m.leaf = db.ToMesh("StationDoorLeaf");
        m.lampRed = Lamp(G(1f, 0.1f, 0.05f));
        m.lampGreen = Lamp(G(0.15f, 1f, 0.3f));
        return m;
    }

    static void UnitPaintMark(UnitMeshBuilder b, Vector3 c, Vector3 size) => b.Box(c, size, UnitPaint.Mark(0.8f));

    static Mesh Lamp(Color c)
    {
        var b = new UnitMeshBuilder();
        b.Box(new Vector3(0f, 4.4f, -2.04f), new Vector3(1.4f, 0.22f, 0.08f), c);
        b.Box(new Vector3(0f, 4.4f, 2.04f), new Vector3(1.4f, 0.22f, 0.08f), c);
        return b.ToMesh("StationDoorLamp");
    }

    /// The room a wall tile is drawn in: the room of the floor tile it faces (the first found).
    static int WallRoom(StationLayout L, int tx, int tz)
    {
        int N = L.N;
        if (tx + 1 < N && L.solid[tz * N + tx + 1] != 1) return L.roomAt[tz * N + tx + 1];
        if (tx - 1 >= 0 && L.solid[tz * N + tx - 1] != 1) return L.roomAt[tz * N + tx - 1];
        if (tz + 1 < N && L.solid[(tz + 1) * N + tx] != 1) return L.roomAt[(tz + 1) * N + tx];
        if (tz - 1 >= 0 && L.solid[(tz - 1) * N + tx] != 1) return L.roomAt[(tz - 1) * N + tx];
        return -1;
    }
}

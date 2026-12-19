using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// STATION INTERIOR — the decks of an enemy station, assembled from a kit of 16 m modules, and the
// ICombatSpace the ground shooter fights in there (2026-12-18)
//
// Jacob: "I want to be able to have space battles and space station takeovers..." — after the siege and the
// boarding run, the fight goes inside: corridors, junctions, the hangar bay, the reactor room, the command
// bridge, a cargo hold, crew quarters, airlocks, a breached (vacuum, low-g) section.
//
// LAYOUT (StationLayout.Generate(seed)). An 11 x 11 grid of 16 m modules (8 x 8 tiles of 2 m; the ground
// shooter's path grid is 8 m, so every room edge lands on it). Rooms take one or more modules; each corridor
// module is its own little room. A fixed skeleton (hangar south, spine corridor, bridge north, reactor and cargo
// either side) is assembled with seeded variation: the whole station may be mirrored, one of two flanking
// loops is built (west through the cargo hold, or east with a second, maintenance hatch into the reactor),
// a breached corridor is open to space, and crates, consoles, bunks, barricades, pillars and a parked shuttle
// are scattered with clear lanes kept between every pair of doors. Layout and meshes are built once per seed
// and cached; each battle only re-bakes the small tile arrays.
//
// DATA. The layout is baked into a synthetic BattlefieldData (flat floor at 0, walls = Structure tiles as tall
// as the ceiling, props = low Structure tiles that give cover), so GcWorld's grids, cover, spawning and
// SurfaceAt (metal) work unchanged. What a heightfield can't say goes through ICombatSpace:
//   CeilingY      room ceilings (door frames are 4.2 m): soldiers can't jump through them.
//   Walkable      closed doors block.
//   Raycast       bullets, sight and the third-person camera: a tile DDA against floor, ceiling, walls,
//                 props and closed doors.
//   FindPath      a module graph (locked doors excluded): door to door, corridor corner to corner.
//   Snap          squad slots stay in the leader's room instead of landing behind a wall.
//   GravityScale  0.25 in the cargo hold (artificial gravity off), 0.35 in the breached section.
//   Vacuum        the breached section and the airlocks: unsealed kits take decompression damage there
//                 (StationAssault applies it; the boarders wear sealed suits).
// DOORS slide open when anyone comes within 5 m, unless locked (the reactor and bridge doors stay locked until
// the objectives before them are taken — StationAssault).
// ============================================================================================
public enum StationRoomKind { Corridor, Hangar, Airlock, Cargo, Reactor, Bridge, Quarters }

public sealed class StationRoom
{
    public int id;
    public string name;
    public StationRoomKind kind;
    public RectInt rect;              // in modules
    public float ceiling = 5f, gravity = 1f;
    public bool vacuum;
}

public sealed class StationDoor
{
    public int id;
    public Vector2Int a, b;           // module cells (a -> b)
    public int roomA, roomB;
    public bool arch, locked, lockedAtStart;
    public float open;                // 0 closed .. 1 open
    public string name;
    public Vector3 centre;            // local metres, on the boundary, floor level
    public Vector3 normal;            // a -> b
    public Vector3 lateral;           // along the boundary
    public Transform leafL, leafR;
    public GameObject lampRed, lampGreen;
}

public struct StationProp
{
    public int tx, tz, w, h;          // tiles
    public float height;
    public int kind;                  // 0 crate, 1 console, 2 bunk, 3 barricade, 4 pillar, 5 shuttle, 6 reactor core, 7 tank, 8 node console, 9 big crate
    public int room;
}

public sealed class StationLayout
{
    public const int Mod = 8;                    // tiles per module
    public const float ModM = Mod * BattlefieldScale.TileMetres;
    public const float DoorH = 4.2f;
    public int GW = 11, GH = 11, N;
    public int seed;
    public bool mirror, westLoop;
    public int[] cellRoom;
    public readonly List<StationRoom> rooms = new List<StationRoom>();
    public readonly List<StationDoor> doors = new List<StationDoor>();
    public readonly Dictionary<long, int> links = new Dictionary<long, int>();
    public readonly List<StationProp> props = new List<StationProp>();

    // tiles
    public byte[] solid;        // 0 floor, 1 wall, 2 prop
    public float[] top;         // walls / props: height (local metres)
    public float[] ceil;        // floor tiles: ceiling height
    public short[] doorAt;      // floor tiles in a doorway: door id, else -1
    public short[] roomAt;      // tile's room (-1 = outside)
    public bool[] visibleWall;

    // named places
    public int hangar, bridge, reactor, cargo, quarters, airlockW, airlockE, breachA, breachB;
    public int bridgeDoor, reactorDoor, reactorHatch = -1;
    public Vector3 hangarEntry, airlockWEntry, airlockEEntry, nodeA, nodeB, reactorPoint, bridgePoint, redFallback;

    static readonly Dictionary<int, StationLayout> cache = new Dictionary<int, StationLayout>();
    public object kitCache;     // StationInteriorKit's meshes for this layout

    public static StationLayout Get(int seed)
    {
        if (cache.TryGetValue(seed, out var l)) return l;
        l = Generate(seed);
        cache[seed] = l;
        return l;
    }

    // =========================================================================================
    // generation
    // =========================================================================================

    int MX(int x, int w = 1) => mirror ? GW - x - w : x;
    static long Key(Vector2Int a, Vector2Int b)
    {
        int ia = a.y * 64 + a.x, ib = b.y * 64 + b.x;
        if (ia > ib) { int t = ia; ia = ib; ib = t; }
        return ((long)ia << 20) | (long)ib;
    }

    int Room(string name, StationRoomKind kind, int x, int z, int w, int h, float ceiling, float gravity = 1f, bool vacuum = false)
    {
        var r = new StationRoom { id = rooms.Count, name = name, kind = kind, rect = new RectInt(MX(x, w), z, w, h), ceiling = ceiling, gravity = gravity, vacuum = vacuum };
        rooms.Add(r);
        for (int zz = r.rect.yMin; zz < r.rect.yMax; zz++)
            for (int xx = r.rect.xMin; xx < r.rect.xMax; xx++)
                cellRoom[zz * GW + xx] = r.id;
        return r.id;
    }

    int Corr(int x, int z, bool vacuum = false) => Room(vacuum ? "Breached corridor" : "Corridor", StationRoomKind.Corridor, x, z, 1, 1, 5f, vacuum ? 0.35f : 1f, vacuum);

    int Link(int x1, int z1, int x2, int z2, bool door, bool locked = false, string name = null)
    {
        var a = new Vector2Int(MX(x1), z1); var b = new Vector2Int(MX(x2), z2);
        var dr = new StationDoor { id = doors.Count, a = a, b = b, roomA = cellRoom[a.y * GW + a.x], roomB = cellRoom[b.y * GW + b.x], arch = !door, locked = locked, lockedAtStart = locked, name = name ?? "door" };
        Vector3 ca = CellCentre(a), cb = CellCentre(b);
        dr.centre = (ca + cb) * 0.5f;
        dr.normal = (cb - ca).normalized;
        dr.lateral = new Vector3(dr.normal.z, 0f, -dr.normal.x);
        doors.Add(dr);
        links[Key(a, b)] = dr.id;
        return dr.id;
    }

    public Vector3 CellCentre(Vector2Int c) => new Vector3((c.x + 0.5f) * ModM, 0f, (c.y + 0.5f) * ModM);
    public Vector3 RoomCentre(int r) { var rc = rooms[r].rect; return new Vector3(rc.center.x * ModM, 0f, rc.center.y * ModM); }
    public int CellRoom(int x, int z) => x < 0 || z < 0 || x >= GW || z >= GH ? -1 : cellRoom[z * GW + x];
    public int LinkAt(Vector2Int a, Vector2Int b) => links.TryGetValue(Key(a, b), out int d) ? d : -1;

    public static StationLayout Generate(int seed)
    {
        var L = new StationLayout { seed = seed };
        var rng = new System.Random(unchecked(seed * 486187739 + 1013));
        for (int k = 0; k < 8; k++) rng.Next();   // System.Random's first draws barely depend on the seed
        L.mirror = rng.NextDouble() < 0.5;
        L.westLoop = rng.NextDouble() < 0.5;
        bool breachEast = rng.NextDouble() < 0.6;
        L.cellRoom = new int[L.GW * L.GH];
        for (int i = 0; i < L.cellRoom.Length; i++) L.cellRoom[i] = -1;

        L.hangar = L.Room("Main hangar", StationRoomKind.Hangar, 4, 1, 3, 2, 14f);
        L.Corr(5, 3); L.Corr(5, 4); L.Corr(5, 5); L.Corr(5, 6);
        L.bridge = L.Room("Command bridge", StationRoomKind.Bridge, 4, 7, 3, 2, 7f);
        L.reactor = L.Room("Reactor", StationRoomKind.Reactor, 7, 4, 2, 2, 12f);
        L.Corr(6, 4);
        L.cargo = L.Room("Cargo hold", StationRoomKind.Cargo, 2, 4, 2, 2, 9f, 0.25f);
        L.Corr(4, 4);
        L.quarters = L.Room("Crew quarters", StationRoomKind.Quarters, 2, 6, 2, 2, 4.6f);
        L.Corr(4, 6);
        L.airlockW = L.Room("West ring airlock", StationRoomKind.Airlock, 1, 5, 1, 1, 4.6f, 0.6f, true);
        L.Corr(6, 6);
        L.breachA = L.Corr(7, 6, breachEast); L.breachB = L.Corr(8, 6, breachEast);
        L.airlockE = L.Room("East ring airlock", StationRoomKind.Airlock, 9, 6, 1, 1, 4.6f, 0.6f, true);
        if (L.westLoop) { L.Corr(3, 2); L.Corr(3, 3, !breachEast); }
        else { L.Corr(7, 2); L.Corr(7, 3, !breachEast); L.Corr(6, 3); }

        L.Link(5, 2, 5, 3, true, false, "Hangar bulkhead");
        L.Link(5, 3, 5, 4, false); L.Link(5, 4, 5, 5, false); L.Link(5, 5, 5, 6, false);
        L.bridgeDoor = L.Link(5, 6, 5, 7, true, true, "Bridge blast door");
        L.Link(5, 4, 6, 4, false);
        L.reactorDoor = L.Link(6, 4, 7, 4, true, true, "Reactor door");
        L.Link(5, 4, 4, 4, false);
        L.Link(4, 4, 3, 4, true, false, "Cargo door");
        L.Link(5, 6, 4, 6, false);
        L.Link(4, 6, 3, 6, true, false, "Quarters door");
        L.Link(2, 5, 1, 5, true, false, "West airlock");
        L.Link(5, 6, 6, 6, false);
        L.Link(6, 6, 7, 6, true, false, "Pressure seal");
        L.Link(7, 6, 8, 6, false);
        L.Link(8, 6, 9, 6, true, false, "East airlock");
        if (L.westLoop) { L.Link(4, 2, 3, 2, true, false, "Hangar side door"); L.Link(3, 2, 3, 3, false); L.Link(3, 3, 3, 4, true, false, "Cargo service door"); }
        else { L.Link(6, 2, 7, 2, true, false, "Hangar side door"); L.Link(7, 2, 7, 3, false); L.Link(7, 3, 6, 3, false); L.Link(6, 3, 5, 3, false); L.reactorHatch = L.Link(7, 3, 7, 4, true, true, "Reactor maintenance hatch"); }

        L.Bake(rng);
        return L;
    }

    // =========================================================================================
    // baking the tiles
    // =========================================================================================

    static readonly Vector2Int[] Dirs = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

    void Bake(System.Random rng)
    {
        N = GW * Mod;
        int n = N * N;
        solid = new byte[n]; top = new float[n]; ceil = new float[n]; doorAt = new short[n]; roomAt = new short[n]; visibleWall = new bool[n];
        var clear = new bool[n];
        for (int i = 0; i < n; i++) { solid[i] = 1; top[i] = 16f; doorAt[i] = -1; roomAt[i] = -1; }

        for (int cz = 0; cz < GH; cz++)
            for (int cx = 0; cx < GW; cx++)
            {
                int r = cellRoom[cz * GW + cx];
                if (r < 0) continue;
                var room = rooms[r];
                bool corr = room.kind == StationRoomKind.Corridor;
                var c = new Vector2Int(cx, cz);
                // Per side: 0 wall, 1 same room (open), 2 arch, 3 door.
                int[] side = new int[4];
                int[] sideDoor = { -1, -1, -1, -1 };
                for (int k = 0; k < 4; k++)
                {
                    var nb = c + Dirs[k];
                    int nr = CellRoom(nb.x, nb.y);
                    if (nr == r) { side[k] = 1; continue; }
                    int dl = nr >= 0 ? LinkAt(c, nb) : -1;
                    if (dl >= 0) { side[k] = doors[dl].arch ? 2 : 3; sideDoor[k] = dl; }
                }
                for (int lz = 0; lz < Mod; lz++)
                    for (int lx = 0; lx < Mod; lx++)
                    {
                        bool walk;
                        int k = -1;       // the edge this tile is on (if any)
                        if (lx == Mod - 1) k = 0; else if (lx == 0) k = 1; else if (lz == Mod - 1) k = 2; else if (lz == 0) k = 3;
                        int lat = k == 0 || k == 1 ? lz : lx;          // position along that edge
                        if (corr)
                        {
                            bool core = lx >= 2 && lx <= 5 && lz >= 2 && lz <= 5;
                            bool arm = (side[0] > 0 && lx >= 2 && lz >= 2 && lz <= 5) || (side[1] > 0 && lx <= 5 && lz >= 2 && lz <= 5)
                                    || (side[2] > 0 && lz >= 2 && lx >= 2 && lx <= 5) || (side[3] > 0 && lz <= 5 && lx >= 2 && lx <= 5);
                            walk = core || arm;
                            if (walk && k >= 0 && side[k] == 3 && (lat < 3 || lat > 4)) walk = false;   // door frame narrows the arm
                        }
                        else
                        {
                            walk = true;
                            for (int e = 0; e < 4; e++)
                            {
                                bool onEdge = e == 0 ? lx == Mod - 1 : e == 1 ? lx == 0 : e == 2 ? lz == Mod - 1 : lz == 0;
                                if (!onEdge || side[e] == 1) continue;
                                int la = e == 0 || e == 1 ? lz : lx;
                                bool open = side[e] == 2 ? la >= 2 && la <= 5 : side[e] == 3 && la >= 3 && la <= 4;
                                if (!open) walk = false;
                            }
                        }
                        int tx = cx * Mod + lx, tz = cz * Mod + lz, i = tz * N + tx;
                        roomAt[i] = (short)r;
                        if (!walk) continue;
                        solid[i] = 0; top[i] = 0f; ceil[i] = room.ceiling;
                        if (k >= 0 && side[k] == 3 && lat >= 3 && lat <= 4)
                        {
                            doorAt[i] = (short)sideDoor[k]; ceil[i] = DoorH;
                            // Keep a lane clear in front of every opening.
                            MarkClear(clear, tx, tz, 3);
                        }
                        else if (k >= 0 && side[k] == 2) MarkClear(clear, tx, tz, 2);
                    }
            }

        // Clear lanes from every opening to its rooms' centres, and round the objective spots.
        foreach (var d in doors)
        {
            Vector3 p = d.centre;
            ClearLine(clear, p, RoomCentre(d.roomA));
            ClearLine(clear, p, RoomCentre(d.roomB));
        }
        // Named places (before the props, so their spots stay open).
        var hr = rooms[hangar].rect;
        hangarEntry = new Vector3(hr.center.x * ModM, 0f, hr.yMin * ModM + 7f);
        airlockWEntry = RoomCentre(airlockW);
        airlockEEntry = RoomCentre(airlockE);
        nodeA = RoomCentre(cargo);
        nodeB = RoomCentre(quarters);
        Vector3 rc = RoomCentre(reactor), rd = doors[reactorDoor].centre;
        reactorPoint = rc + (rd - rc).normalized * 8f;
        bridgePoint = RoomCentre(bridge) + Vector3.forward * 2f;
        redFallback = RoomCentre(bridge) + Vector3.forward * 9f;
        MarkClear(clear, (int)(hangarEntry.x / 2f), (int)(hangarEntry.z / 2f), 4);
        MarkClear(clear, (int)(airlockWEntry.x / 2f), (int)(airlockWEntry.z / 2f), 3);
        MarkClear(clear, (int)(airlockEEntry.x / 2f), (int)(airlockEEntry.z / 2f), 3);
        PlaceProps(rng, clear);

        // Walls: as tall as the tallest ceiling they face; only those facing a floor tile are drawn.
        for (int tz = 0; tz < N; tz++)
            for (int tx = 0; tx < N; tx++)
            {
                int i = tz * N + tx;
                if (solid[i] != 1) continue;
                float h = 0f;
                for (int k = 0; k < 4; k++)
                {
                    int x = tx + Dirs[k].x, z = tz + Dirs[k].y;
                    if (x < 0 || z < 0 || x >= N || z >= N) continue;
                    int j = z * N + x;
                    if (solid[j] == 1) continue;
                    float cc = rooms[Mathf.Max(0, roomAt[j])].ceiling;
                    if (cc > h) h = cc;
                }
                if (h > 0f) { visibleWall[i] = true; top[i] = h; }
            }

    }

    void MarkClear(bool[] clear, int tx, int tz, int r)
    {
        for (int z = tz - r; z <= tz + r; z++)
            for (int x = tx - r; x <= tx + r; x++)
                if (x >= 0 && z >= 0 && x < N && z < N) clear[z * N + x] = true;
    }

    void ClearLine(bool[] clear, Vector3 a, Vector3 b)
    {
        float len = Vector3.Distance(a, b);
        for (float t = 0f; t <= len; t += 1f)
        {
            Vector3 p = Vector3.Lerp(a, b, len > 0f ? t / len : 0f);
            MarkClear(clear, (int)(p.x / 2f), (int)(p.z / 2f), 1);
        }
    }

    bool Free(bool[] clear, int tx, int tz, int w, int h, int room)
    {
        for (int z = tz; z < tz + h; z++)
            for (int x = tx; x < tx + w; x++)
            {
                if (x < 0 || z < 0 || x >= N || z >= N) return false;
                int i = z * N + x;
                if (solid[i] != 0 || clear[i] || doorAt[i] >= 0 || roomAt[i] != room) return false;
            }
        return true;
    }

    void Prop(bool[] clear, int tx, int tz, int w, int h, float height, int kind, int room)
    {
        props.Add(new StationProp { tx = tx, tz = tz, w = w, h = h, height = height, kind = kind, room = room });
        for (int z = tz; z < tz + h; z++)
            for (int x = tx; x < tx + w; x++)
            {
                int i = z * N + x;
                solid[i] = 2; top[i] = height;
            }
        // A one-tile walkway round every prop.
        for (int z = tz - 1; z <= tz + h; z++)
            for (int x = tx - 1; x <= tx + w; x++)
                if (x >= 0 && z >= 0 && x < N && z < N) clear[z * N + x] = true;
    }

    void Scatter(System.Random rng, bool[] clear, int room, int tries, int count, int minW, int maxW, float minH, float maxH, int kind)
    {
        var rc = rooms[room].rect;
        int x0 = rc.xMin * Mod + 1, z0 = rc.yMin * Mod + 1, x1 = rc.xMax * Mod - 1, z1 = rc.yMax * Mod - 1;
        int placed = 0;
        for (int t = 0; t < tries && placed < count; t++)
        {
            int w = rng.Next(minW, maxW + 1), h = rng.Next(1, 3);
            int x = rng.Next(x0, Mathf.Max(x0 + 1, x1 - w)), z = rng.Next(z0, Mathf.Max(z0 + 1, z1 - h));
            if (!Free(clear, x, z, w, h, room)) continue;
            Prop(clear, x, z, w, h, Mathf.Lerp(minH, maxH, (float)rng.NextDouble()), kind, room);
            placed++;
        }
    }

    void PlaceProps(System.Random rng, bool[] clear)
    {
        // Objective spots stay open (and get a console beside them).
        foreach (int r in new[] { cargo, quarters, bridge })
        {
            var c = RoomCentre(r);
            MarkClear(clear, (int)(c.x / 2f), (int)(c.z / 2f), 3);
        }
        // Reactor: the core (a column to the ceiling) and coolant tanks.
        {
            var c = RoomCentre(reactor);
            int cx = (int)(c.x / 2f) - 1, cz = (int)(c.z / 2f) - 1;
            Prop(clear, cx, cz, 3, 3, rooms[reactor].ceiling, 6, reactor);
            Vector3 dp = doors[reactorDoor].centre;
            Vector3 toDoor = (dp - c).normalized;
            Vector3 rp = c + toDoor * 8f;
            MarkClear(clear, (int)(rp.x / 2f), (int)(rp.z / 2f), 2);
            Scatter(rng, clear, reactor, 80, 4, 1, 1, 3f, 3.4f, 7);
            Scatter(rng, clear, reactor, 60, 3, 1, 2, 1.1f, 1.3f, 3);
        }
        // Hangar: the parked shuttle off to one side, crates, gantry pillars.
        {
            var rc = rooms[hangar].rect;
            int sx = rng.NextDouble() < 0.5 ? rc.xMin * Mod + 3 : rc.xMax * Mod - 9, sz = rc.yMin * Mod + 6;
            if (Free(clear, sx, sz, 6, 4, hangar)) Prop(clear, sx, sz, 6, 4, 3.4f, 5, hangar);
            for (int k = 0; k < 4; k++)
            {
                int px = rc.xMin * Mod + 4 + k * 5, pz = rc.yMax * Mod - 4;
                if (Free(clear, px, pz, 1, 1, hangar)) Prop(clear, px, pz, 1, 1, rooms[hangar].ceiling, 4, hangar);
            }
            Scatter(rng, clear, hangar, 120, 8, 1, 2, 1.2f, 2.2f, 0);
        }
        // Cargo: rows of crates, some stacked high (low gravity: they're strapped down).
        Scatter(rng, clear, cargo, 200, 10, 1, 2, 1.2f, 2.8f, 9);
        // Quarters: bunks along the walls, lockers.
        Scatter(rng, clear, quarters, 140, 8, 2, 2, 1.15f, 1.3f, 2);
        // Bridge: two arcs of consoles facing the viewport.
        {
            var rc = rooms[bridge].rect;
            int zA = rc.yMin * Mod + 9, zB = rc.yMin * Mod + 12;
            for (int x = rc.xMin * Mod + 3; x < rc.xMax * Mod - 3; x += 3)
            {
                if (Free(clear, x, zA, 2, 1, bridge)) Prop(clear, x, zA, 2, 1, 1.1f, 1, bridge);
                if (rng.NextDouble() < 0.7 && Free(clear, x + 1, zB, 1, 1, bridge)) Prop(clear, x + 1, zB, 1, 1, 1.1f, 1, bridge);
            }
        }
        // Node consoles beside the control points.
        foreach (var p in new[] { nodeA, nodeB })
        {
            int tx = (int)(p.x / 2f) + 2, tz = (int)(p.z / 2f) + 2;
            int r = roomAt[tz * N + tx];
            props.Add(new StationProp { tx = tx, tz = tz, w = 1, h = 1, height = 1.25f, kind = 8, room = r });
            solid[tz * N + tx] = 2; top[tz * N + tx] = 1.25f;
        }
        // Corridors: the odd barricade to one side.
        for (int r = 0; r < rooms.Count; r++)
        {
            if (rooms[r].kind != StationRoomKind.Corridor || rng.NextDouble() > 0.35) continue;
            var rc = rooms[r].rect;
            int x = rc.xMin * Mod + (rng.NextDouble() < 0.5 ? 2 : 5), z = rc.yMin * Mod + (rng.NextDouble() < 0.5 ? 2 : 5);
            int i = z * N + x;
            if (solid[i] == 0 && doorAt[i] < 0) Prop(clear, x, z, 1, 1, 1.2f, 3, r);
        }
    }

    // =========================================================================================
    // queries (local metres)
    // =========================================================================================

    public int Tile(float x, float z)
    {
        int tx = Mathf.Clamp((int)(x / 2f), 0, N - 1), tz = Mathf.Clamp((int)(z / 2f), 0, N - 1);
        return tz * N + tx;
    }

    public Vector2Int CellOf(Vector3 local) => new Vector2Int(Mathf.Clamp((int)(local.x / ModM), 0, GW - 1), Mathf.Clamp((int)(local.z / ModM), 0, GH - 1));

    public int RoomAt(Vector3 local) { int i = Tile(local.x, local.z); return roomAt[i]; }

    public string Describe()
    {
        int floor = 0, prop = 0;
        for (int i = 0; i < solid.Length; i++) { if (solid[i] == 0) floor++; else if (solid[i] == 2) prop++; }
        return $"{rooms.Count} rooms/modules, {doors.Count} openings ({doors.FindAll(d => !d.arch).Count} doors), {props.Count} props, {floor * 4} m² of deck, seed {seed}{(mirror ? " mirrored" : "")}, {(westLoop ? "west" : "east")} loop";
    }
}

/// One battle's station deck: the layout baked into BattlefieldData, live doors, and the ICombatSpace.
public sealed class StationInterior : ICombatSpace
{
    public readonly StationLayout L;
    public readonly BattlefieldData data;
    public readonly Vector3 origin;
    public GcWorld w;
    public GameObject view;

    public StationInterior(StationLayout layout, Vector3 origin)
    {
        L = layout; this.origin = origin;
        foreach (var d in L.doors) { d.open = d.arch ? 1f : 0f; d.locked = d.lockedAtStart; d.leafL = d.leafR = null; d.lampRed = d.lampGreen = null; }
        data = Bake();
    }

    BattlefieldData Bake()
    {
        int N = L.N;
        var d = new BattlefieldData
        {
            tilesX = N, vertsX = N + 1, sizeMetres = N * BattlefieldScale.TileMetres, origin = origin,
            radius = 0, cellsAcross = 1, gridW = 1, gridH = 1,
        };
        d.height = new float[(N + 1) * (N + 1)];
        d.waterY = new float[d.height.Length];
        for (int i = 0; i < d.waterY.Length; i++) d.waterY[i] = float.NaN;
        d.tileType = new TerrainType[N * N];
        d.tileCell = new int[N * N];
        d.tileFlags = new byte[N * N];
        d.structureTop = new float[N * N];
        for (int i = 0; i < N * N; i++)
        {
            d.tileType[i] = TerrainType.MetallicCrust;
            if (L.solid[i] != 0) { d.tileFlags[i] = (byte)BattlefieldData.TileFlag.Structure; d.structureTop[i] = L.top[i]; }
            else d.tileFlags[i] = (byte)BattlefieldData.TileFlag.Paved;
        }
        d.summary = "Station interior: " + L.Describe();
        return d;
    }

    // =========================================================================================
    // doors
    // =========================================================================================

    public void Unlock(int door, bool on = true) { if (door >= 0 && door < L.doors.Count) L.doors[door].locked = !on; }

    public void Tick(float dt)
    {
        foreach (var d in L.doors)
        {
            if (d.arch) continue;
            bool want = false;
            if (!d.locked && w != null)
            {
                Vector3 c = origin + d.centre;
                for (int i = 0; i < w.all.Count; i++)
                {
                    var cb = w.all[i];
                    if (cb.life == GcLife.Dead) continue;
                    float dx = cb.pos.x - c.x, dz = cb.pos.z - c.z;
                    if (dx * dx + dz * dz < 25f) { want = true; break; }
                }
            }
            d.open = Mathf.MoveTowards(d.open, want ? 1f : 0f, dt * 2.6f);
            if (d.leafL != null)
            {
                float s = 1f + d.open * 2.1f;
                d.leafL.localPosition = d.centre - d.lateral * s + Vector3.up * (StationLayout.DoorH * 0.5f);
                d.leafR.localPosition = d.centre + d.lateral * s + Vector3.up * (StationLayout.DoorH * 0.5f);
            }
            if (d.lampRed != null)
            {
                if (d.lampRed.activeSelf != d.locked) d.lampRed.SetActive(d.locked);
                if (d.lampGreen.activeSelf == d.locked) d.lampGreen.SetActive(!d.locked);
            }
        }
    }

    bool DoorClosed(int i, float need) { if (i < 0) return false; var d = L.doors[i]; return !d.arch && d.open < need; }

    // =========================================================================================
    // ICombatSpace
    // =========================================================================================

    public string SpaceName => "station interior";
    public BattlefieldData Data => data;
    public bool OwnsTraces => true;

    public float HeightAt(Vector3 world) => origin.y;

    public float CeilingY(Vector3 world)
    {
        int i = L.Tile(world.x - origin.x, world.z - origin.z);
        if (L.solid[i] == 0) return origin.y + L.ceil[i];
        int r = L.roomAt[i];
        return origin.y + (L.solid[i] == 2 && r >= 0 ? L.rooms[r].ceiling : L.top[i]);
    }

    public float GravityScale(Vector3 world)
    {
        int r = L.roomAt[L.Tile(world.x - origin.x, world.z - origin.z)];
        return r >= 0 ? L.rooms[r].gravity : 1f;
    }

    public bool Vacuum(Vector3 world)
    {
        int r = L.roomAt[L.Tile(world.x - origin.x, world.z - origin.z)];
        return r >= 0 && L.rooms[r].vacuum;
    }

    public string RoomName(Vector3 world)
    {
        int r = L.roomAt[L.Tile(world.x - origin.x, world.z - origin.z)];
        return r >= 0 ? L.rooms[r].name : "outside";
    }

    public bool Walkable(Vector3 world, float feetY, float stepUp)
    {
        int i = L.Tile(world.x - origin.x, world.z - origin.z);
        return !DoorClosed(L.doorAt[i], 0.7f);
    }

    /// Trace statistics (every ray: bullets, sight lines, the camera boom) for StationAssault.Status.
    public int rays, hitWall, hitDoor, hitProp, hitFloor, hitCeiling, leanedOver;
    /// Props this close to a ray's start are ignored: a soldier crouched behind a crate shoots (and looks) over
    /// it instead of into it (Editor pass 2026-12-18: 218 shots, 2 hits — rounds died in the shooter's own cover).
    public const float LeanOver = 1.6f;

    public bool Raycast(Vector3 from, Vector3 dir, float maxDist, out float dist, out Vector3 normal, out GcSurface surf)
    {
        rays++;
        dist = maxDist; normal = Vector3.up; surf = GcSurface.None;
        int N = L.N;
        const float T = 2f;
        Vector3 o = from - origin;
        if (dir.sqrMagnitude < 1e-8f) return false;
        int tx = Mathf.FloorToInt(o.x / T), tz = Mathf.FloorToInt(o.z / T);
        int sx = dir.x > 0f ? 1 : -1, sz = dir.z > 0f ? 1 : -1;
        float ax = Mathf.Abs(dir.x), az = Mathf.Abs(dir.z);
        float dX = ax > 1e-7f ? T / ax : float.PositiveInfinity, dZ = az > 1e-7f ? T / az : float.PositiveInfinity;
        float nX = ax > 1e-7f ? ((sx > 0 ? (tx + 1) * T - o.x : o.x - tx * T) / ax) : float.PositiveInfinity;
        float nZ = az > 1e-7f ? ((sz > 0 ? (tz + 1) * T - o.z : o.z - tz * T) / az) : float.PositiveInfinity;
        float t0 = 0f;
        int lastAxis = -1;
        for (int it = 0; it < 1024; it++)
        {
            float t1 = Mathf.Min(Mathf.Min(nX, nZ), maxDist);
            if (tx < 0 || tz < 0 || tx >= N || tz >= N) { hitWall++; return Hit(t0, lastAxis, sx, sz, GcSurface.Metal, out dist, out normal, out surf); }
            int i = tz * N + tx;
            byte s = L.solid[i];
            float y0 = o.y + dir.y * t0;
            if (s == 1 || DoorClosed(L.doorAt[i], 0.5f))
            {
                if (s == 1) hitWall++; else hitDoor++;
                return Hit(t0, lastAxis, sx, sz, GcSurface.Metal, out dist, out normal, out surf);
            }
            float floor = 0f, ceiling = L.ceil[i];
            if (s == 2)
            {
                // A prop: its side if we come in below its top, else its top; the room's ceiling over it.
                int r = L.roomAt[i];
                ceiling = r >= 0 ? L.rooms[r].ceiling : 16f;
                if (t0 < LeanOver) leanedOver++;
                else
                {
                    floor = L.top[i];
                    if (y0 < floor) { hitProp++; return Hit(t0, lastAxis, sx, sz, GcSurface.Metal, out dist, out normal, out surf); }
                }
            }
            if (dir.y < 0f)
            {
                float tf = (floor - o.y) / dir.y;
                if (tf >= t0 - 1e-4f && tf <= t1) { if (floor > 0f) hitProp++; else hitFloor++; dist = Mathf.Max(0f, tf); normal = Vector3.up; surf = GcSurface.Metal; return true; }
            }
            else if (dir.y > 0f)
            {
                float tc = (ceiling - o.y) / dir.y;
                if (tc >= t0 - 1e-4f && tc <= t1) { hitCeiling++; dist = Mathf.Max(0f, tc); normal = Vector3.down; surf = GcSurface.Metal; return true; }
            }
            if (t1 >= maxDist) break;
            if (nX < nZ) { t0 = nX; nX += dX; tx += sx; lastAxis = 0; }
            else { t0 = nZ; nZ += dZ; tz += sz; lastAxis = 2; }
        }
        return false;
    }

    static bool Hit(float t, int axis, int sx, int sz, GcSurface s, out float dist, out Vector3 normal, out GcSurface surf)
    {
        dist = Mathf.Max(0f, t);
        normal = axis == 0 ? new Vector3(-sx, 0f, 0f) : axis == 2 ? new Vector3(0f, 0f, -sz) : Vector3.up;
        surf = s;
        return true;
    }

    // ---- paths ------------------------------------------------------------------------------

    readonly int[] came = new int[256];
    readonly int[] queue = new int[256];
    readonly int[] viaDoor = new int[256];

    public bool FindPath(Vector3 from, Vector3 to, List<Vector3> outPath)
    {
        Vector3 lf = from - origin, lt = to - origin;
        var a = L.CellOf(lf); var b = L.CellOf(lt);
        int ra = L.CellRoom(a.x, a.y), rb = L.CellRoom(b.x, b.y);
        if (ra < 0 || rb < 0 || ra == rb) { outPath.Add(to); return true; }
        int GW = L.GW, n = GW * L.GH;
        for (int i = 0; i < n; i++) came[i] = -2;
        int s = a.y * GW + a.x, e = b.y * GW + b.x, head = 0, tail = 0;
        came[s] = -1; viaDoor[s] = -1; queue[tail++] = s;
        bool found = false;
        while (head < tail)
        {
            int cur = queue[head++];
            if (cur == e) { found = true; break; }
            var c = new Vector2Int(cur % GW, cur / GW);
            int rc = L.cellRoom[cur];
            for (int k = 0; k < 4; k++)
            {
                var nb = c + new Vector2Int(k == 0 ? 1 : k == 1 ? -1 : 0, k == 2 ? 1 : k == 3 ? -1 : 0);
                int nr = L.CellRoom(nb.x, nb.y);
                if (nr < 0) continue;
                int ni = nb.y * GW + nb.x;
                if (came[ni] != -2) continue;
                int dl = -1;
                if (nr != rc)
                {
                    dl = L.LinkAt(c, nb);
                    if (dl < 0 || L.doors[dl].locked) continue;
                }
                came[ni] = cur; viaDoor[ni] = dl; queue[tail++] = ni;
            }
        }
        if (!found) { outPath.Add(to); return true; }   // behind a locked door: walk up to it
        int start = outPath.Count;
        for (int i = e; i != s && i >= 0; i = came[i])
        {
            int dl = viaDoor[i];
            if (dl >= 0)
            {
                var d = L.doors[dl];
                int ri = L.cellRoom[i];
                // Entering room ri through d: the inner side first (added in reverse), then the outer side.
                Vector3 inward = (ri == d.roomB ? d.normal : -d.normal);
                if (L.rooms[ri].kind == StationRoomKind.Corridor && i != e) outPath.Add(origin + L.CellCentre(new Vector2Int(i % GW, i / GW)));
                outPath.Add(origin + d.centre + inward * 3f);
                outPath.Add(origin + d.centre - inward * 3f);
            }
        }
        outPath.Reverse(start, outPath.Count - start);
        outPath.Add(to);
        return true;
    }

    public Vector3 Snap(Vector3 slot, Vector3 anchor)
    {
        int ia = L.Tile(anchor.x - origin.x, anchor.z - origin.z), isl = L.Tile(slot.x - origin.x, slot.z - origin.z);
        if (L.roomAt[ia] == L.roomAt[isl] && L.solid[isl] == 0) return slot;
        // Pull the slot back towards the anchor until it is in the anchor's room, on the floor.
        for (float k = 0.8f; k > 0.05f; k -= 0.2f)
        {
            Vector3 p = Vector3.Lerp(anchor, slot, k);
            int i = L.Tile(p.x - origin.x, p.z - origin.z);
            if (L.roomAt[i] == L.roomAt[ia] && L.solid[i] == 0) return p;
        }
        return anchor;
    }
}

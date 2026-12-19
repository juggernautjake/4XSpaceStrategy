using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// GROUND UNIT MODELS — the one table of unit kind -> model generator (2026-12-18, battle-theatres §6 A2)
//
// "Please keep working on the assets and stuff for the space game. Think through the space battles and
//  ground battles..." [Jacob, 2026-12-18]
//
// Stage A2 of docs/battle-theatres.md: "Ground unit models: infantry by kit and species, vehicles by
// chassis, transports and pods, plus a unit gallery." Every ground unit the battle (G4+) will show is
// asked for here, by a UnitRequest (kind; and for infantry species, kit, weapon, body plan):
//
//   GroundUnitModels.Get(UnitRequest.Soldier(species, kit, weapon))   -> GroundUnitModel (cached)
//   GroundUnitModels.Get(UnitRequest.Vehicle(GroundUnitKind.Tank))
//   GroundUnitModels.Spawn(model, parent, pos, rot, factionColour)     -> GroundUnitRig (animated)
//   GroundUnitModels.SpawnSquad(members, ...)                          -> one LODGroup + one banner
//
// THE MODEL SWAP POINT is `Table` (kind -> generator). Procedural generators fill it today
// (InfantryModels, VehicleModels); an artist model replaces one with GroundUnitModels.Replace(kind, gen):
// a generator only has to return a GroundUnitModel whose parts carry the PartRoles the rig drives
// (Turret, Barrel, Wheel, Hip ...), and nothing else in the game changes.
//
// Models are built lazily on first use and cached by request (a soldier is 5 pose meshes + an LOD1);
// meshes are shared by every instance, and one shared material (Resources/Shaders/GroundUnit.shader,
// GPU instancing on) draws them all. FACTION COLOUR is per instance: a MaterialPropertyBlock sets _Tint,
// which the shader multiplies into the vertex-colour-marked parts (UnitPaint.Mark).
//
// LODs: LOD0 = the parts (or the infantry pose mesh), LOD1 = the low-poly single mesh, LOD2 = the squad
// BANNER (a pole and a faction-coloured flag with the unit-class icon, turned to face the camera and
// grown with distance so it stays readable). A lone unit gets its own LODGroup; a squad gets one for all
// its members and a single banner.
// ============================================================================================

/// Which unit model to build. Infantry use species / kit / weapon / plan; vehicles use kind (and species
/// for their paint, -1 = neutral).
public struct UnitRequest
{
    public GroundUnitKind kind;
    public int species;
    public InfantryKit kit;
    public InfantryWeapon weapon;
    public BodyPlan plan;

    public static UnitRequest Soldier(int species, InfantryKit kit, InfantryWeapon weapon = InfantryWeapon.Rifle)
        => new UnitRequest { kind = GroundUnitKind.Infantry, species = species, kit = kit, weapon = weapon, plan = BodyPlans.For(species) };
    /// A soldier with a forced silhouette (the gallery's fallback row).
    public static UnitRequest Soldier(int species, InfantryKit kit, InfantryWeapon weapon, BodyPlan plan)
        => new UnitRequest { kind = GroundUnitKind.Infantry, species = species, kit = kit, weapon = weapon, plan = plan };
    public static UnitRequest Vehicle(GroundUnitKind kind, int species = -1)
        => new UnitRequest { kind = kind, species = species };

    public string Key => kind == GroundUnitKind.Infantry ? $"Inf|{species}|{kit}|{weapon}|{plan}" : $"{kind}|{species}";
}

/// How a spawned unit handles its LODs: on its own (LODGroup + banner), as a squad member (the squad's
/// LODGroup takes its LOD0 / LOD1 renderers), or full detail only (no LOD1 object: galleries, close-ups).
public enum SpawnLod { Standalone, SquadMember, FullOnly }

/// The far-LOD banner icons.
public enum BannerIcon { Infantry, Mechanised, Armour, Walker, Artillery, AirDefence, Transport, Pod, Air }

public static class GroundUnitModels
{
    public delegate GroundUnitModel Generator(UnitRequest r);

    /// THE TABLE: unit kind -> generator. Replace an entry to swap in an artist model.
    static readonly Dictionary<GroundUnitKind, Generator> Table = new Dictionary<GroundUnitKind, Generator>
    {
        { GroundUnitKind.Infantry, BuildInfantry },
        { GroundUnitKind.ScoutCar, BuildVehicle },
        { GroundUnitKind.Apc, BuildVehicle },
        { GroundUnitKind.Tank, BuildVehicle },
        { GroundUnitKind.HoverTank, BuildVehicle },
        { GroundUnitKind.Walker, BuildVehicle },
        { GroundUnitKind.Spider, BuildVehicle },
        { GroundUnitKind.Artillery, BuildVehicle },
        { GroundUnitKind.AntiAir, BuildVehicle },
        { GroundUnitKind.TroopTransport, BuildVehicle },
        { GroundUnitKind.DropPod, BuildVehicle },
        { GroundUnitKind.DropPodOpen, BuildVehicle },
        { GroundUnitKind.Dropship, BuildVehicle },
    };

    /// Every vehicle kind, in gallery order.
    public static readonly GroundUnitKind[] VehicleKinds =
    {
        GroundUnitKind.ScoutCar, GroundUnitKind.Apc, GroundUnitKind.TroopTransport, GroundUnitKind.Tank, GroundUnitKind.AntiAir,
        GroundUnitKind.HoverTank, GroundUnitKind.Walker, GroundUnitKind.Spider, GroundUnitKind.Artillery,
        GroundUnitKind.DropPod, GroundUnitKind.DropPodOpen, GroundUnitKind.Dropship,
    };

    static readonly Dictionary<string, GroundUnitModel> cache = new Dictionary<string, GroundUnitModel>();
    static readonly Dictionary<BannerIcon, Mesh> banners = new Dictionary<BannerIcon, Mesh>();
    static Material material;
    static MaterialPropertyBlock mpb;
    static readonly int TintId = Shader.PropertyToID("_Tint");

    public static int CachedCount => cache.Count;

    /// Swap the generator for a kind (an artist model). Drops the cached models of that kind.
    public static void Replace(GroundUnitKind kind, Generator gen)
    {
        Table[kind] = gen;
        var drop = new List<string>();
        foreach (var kv in cache) if (kv.Value.kind == kind) drop.Add(kv.Key);
        foreach (var k in drop) { Destroy(cache[k]); cache.Remove(k); }
    }

    /// The model for a request, built on first use.
    public static GroundUnitModel Get(UnitRequest r)
    {
        string key = r.Key;
        if (cache.TryGetValue(key, out var m) && m != null) return m;
        if (!Table.TryGetValue(r.kind, out var gen)) gen = BuildVehicle;
        m = gen(r);
        m.key = key;
        if (m.banner == null) m.banner = Banner(IconOf(r.kind));
        cache[key] = m;
        return m;
    }

    /// Throw every cached mesh away (the gallery's "rebuild").
    public static void ClearCache()
    {
        foreach (var m in cache.Values) Destroy(m);
        cache.Clear();
        foreach (var b in banners.Values) if (b != null) Object.Destroy(b);
        banners.Clear();
    }

    static void Destroy(GroundUnitModel m)
    {
        if (m == null) return;
        var seen = new HashSet<Mesh>();
        foreach (var p in m.parts) if (p.mesh != null) seen.Add(p.mesh);
        if (m.poses != null) foreach (var p in m.poses) if (p != null) seen.Add(p);
        if (m.lod1 != null) seen.Add(m.lod1);
        foreach (var mesh in seen) Object.Destroy(mesh);
    }

    public static BannerIcon IconOf(GroundUnitKind k)
    {
        switch (k)
        {
            case GroundUnitKind.Infantry: return BannerIcon.Infantry;
            case GroundUnitKind.ScoutCar: case GroundUnitKind.Apc: return BannerIcon.Mechanised;
            case GroundUnitKind.Tank: case GroundUnitKind.HoverTank: return BannerIcon.Armour;
            case GroundUnitKind.Walker: case GroundUnitKind.Spider: return BannerIcon.Walker;
            case GroundUnitKind.Artillery: return BannerIcon.Artillery;
            case GroundUnitKind.AntiAir: return BannerIcon.AirDefence;
            case GroundUnitKind.TroopTransport: return BannerIcon.Transport;
            case GroundUnitKind.DropPod: case GroundUnitKind.DropPodOpen: return BannerIcon.Pod;
            default: return BannerIcon.Air;
        }
    }

    // ---- generators ---------------------------------------------------------------------------

    static string SpeciesName(int sp)
    {
        var all = SpeciesDatabase.All;
        return sp >= 0 && sp < all.Count ? all[sp].name : "Generic";
    }

    static GroundUnitModel BuildInfantry(UnitRequest r)
    {
        var m = new GroundUnitModel
        {
            kind = GroundUnitKind.Infantry,
            label = $"{SpeciesName(r.species)} · {r.kit}" + (r.weapon != InfantryWeapon.Rifle ? $" · {r.weapon}" : "") + (r.plan != BodyPlans.For(r.species) ? $" · {r.plan}" : ""),
            poses = new Mesh[BodyPlans.Poses.Length],
            radius = r.plan == BodyPlan.Insectoid ? 1.0f : 0.6f,
            height = (r.plan == BodyPlan.Avian ? 2.4f : r.plan == BodyPlan.Fallback ? 1.5f : 1.9f) * (r.kit == InfantryKit.Powered ? 1.22f : 1f),
            stride = r.plan == BodyPlan.Avian ? 1.9f : r.plan == BodyPlan.Insectoid ? 1.2f : 1.5f,
        };
        m.weaponFrames = new Matrix4x4[BodyPlans.Poses.Length];
        m.headFrames = new Matrix4x4[BodyPlans.Poses.Length];
        m.shoulderFrames = new Matrix4x4[BodyPlans.Poses.Length];
        foreach (var pose in BodyPlans.Poses)
        {
            m.poses[(int)pose] = InfantryModels.Build(r.plan, r.species, r.kit, r.weapon, pose, false);
            InfantryModels.LastFrames(out m.weaponFrames[(int)pose], out m.headFrames[(int)pose], out m.shoulderFrames[(int)pose]);
        }
        m.lod1 = InfantryModels.Build(r.plan, r.species, r.kit, r.weapon, InfantryPose.Stand, true);
        m.parts.Add(new UnitPart { name = "body", role = PartRole.Body, mesh = m.poses[(int)InfantryPose.Stand] });
        return m;
    }

    static GroundUnitModel BuildVehicle(UnitRequest r)
    {
        var m = new GroundUnitModel { kind = r.kind, label = r.kind.ToString() };
        var hi = new VehicleBuilder(m, false);
        VehicleModels.Generate(r.kind, hi, r.species);
        hi.Finish(r.kind.ToString());
        var lo = new VehicleBuilder(m, true);
        VehicleModels.Generate(r.kind, lo, r.species);
        m.lod1 = lo.Finish(r.kind.ToString());
        return m;
    }

    // ---- banner -------------------------------------------------------------------------------

    /// The far-LOD banner for a unit class: a 7 m pole, a 3.2 x 2 m faction flag (all UnitPaint.Mark) and a
    /// dark icon on both faces. Pivot at the pole's foot; the flag hangs toward +X in the XY plane.
    public static Mesh Banner(BannerIcon icon)
    {
        if (banners.TryGetValue(icon, out var mesh) && mesh != null) return mesh;
        var b = new UnitMeshBuilder(false);
        var pole = UnitPaint.Plain(0.25f, 0.25f, 0.27f);
        b.Cyl(Vector3.zero, new Vector3(0, 7.1f, 0), 0.07f, pole, 6);
        b.Ball(new Vector3(0, 7.2f, 0), 0.16f, UnitPaint.Glow(new Color(1f, 0.9f, 0.6f)), 6);
        float x0 = 0.07f, x1 = 3.3f, y0 = 4.9f, y1 = 6.95f;
        b.Card(new Vector3(x0, y1, 0), new Vector3(x1, y1, 0), new Vector3(x1, y0, 0), new Vector3(x0, y0, 0), UnitPaint.Mark(0.8f));
        // A darker border strip along the pole edge.
        b.Card(new Vector3(x0, y1, 0.005f), new Vector3(x0 + 0.18f, y1, 0.005f), new Vector3(x0 + 0.18f, y0, 0.005f), new Vector3(x0, y0, 0.005f), UnitPaint.Mark(0.45f));
        Vector2 c = new Vector2((x0 + x1) * 0.5f + 0.08f, (y0 + y1) * 0.5f);
        var ink = UnitPaint.Plain(0.06f, 0.06f, 0.07f);
        foreach (float z in new[] { -0.02f, 0.02f })
        {
            // NATO-like frame, then the class mark inside.
            Frame2D(b, c, 1.9f, 1.3f, 0.09f, z, ink);
            switch (icon)
            {
                case BannerIcon.Infantry:
                    Bar2D(b, c, 2.2f, 0.11f, 34f, z, ink); Bar2D(b, c, 2.2f, 0.11f, -34f, z, ink); break;
                case BannerIcon.Mechanised:
                    Bar2D(b, c, 2.2f, 0.11f, 34f, z, ink); Bar2D(b, c, 2.2f, 0.11f, -34f, z, ink);
                    Disc2D(b, c + new Vector2(-0.45f, -0.75f), 0.14f, z, ink); Disc2D(b, c + new Vector2(0.45f, -0.75f), 0.14f, z, ink); break;
                case BannerIcon.Armour:
                    Pill2D(b, c, 1.3f, 0.6f, 0.1f, z, ink); break;
                case BannerIcon.Walker:
                    Bar2D(b, c + new Vector2(-0.3f, 0f), 1.2f, 0.12f, 60f, z, ink); Bar2D(b, c + new Vector2(0.3f, 0f), 1.2f, 0.12f, -60f, z, ink); break;
                case BannerIcon.Artillery:
                    Disc2D(b, c, 0.28f, z, ink); break;
                case BannerIcon.AirDefence:
                    Disc2D(b, c + new Vector2(0, -0.2f), 0.2f, z, ink);
                    Bar2D(b, c + new Vector2(-0.3f, 0.3f), 0.8f, 0.1f, 35f, z, ink); Bar2D(b, c + new Vector2(0.3f, 0.3f), 0.8f, 0.1f, -35f, z, ink); break;
                case BannerIcon.Transport:
                    Bar2D(b, c, 1.6f, 0.12f, 0f, z, ink); Bar2D(b, c + new Vector2(0, 0.3f), 1.6f, 0.12f, 0f, z, ink); break;
                case BannerIcon.Pod:
                    Bar2D(b, c + new Vector2(-0.25f, 0.05f), 0.9f, 0.12f, -60f, z, ink); Bar2D(b, c + new Vector2(0.25f, 0.05f), 0.9f, 0.12f, 60f, z, ink);
                    Bar2D(b, c + new Vector2(0, 0.42f), 0.95f, 0.12f, 0f, z, ink); break;
                default:
                    Bar2D(b, c + new Vector2(-0.35f, 0f), 0.9f, 0.12f, 35f, z, ink); Bar2D(b, c + new Vector2(0.35f, 0f), 0.9f, 0.12f, -35f, z, ink); break;
            }
        }
        mesh = b.ToMesh($"Banner_{icon}");
        banners[icon] = mesh;
        return mesh;
    }

    static void Bar2D(UnitMeshBuilder b, Vector2 c, float len, float th, float angleDeg, float z, Color col)
    {
        float a = angleDeg * Mathf.Deg2Rad;
        Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (len * 0.5f), n = new Vector2(-Mathf.Sin(a), Mathf.Cos(a)) * (th * 0.5f);
        Vector3 P(Vector2 v) => new Vector3(v.x, v.y, z);
        b.Card(P(c - d + n), P(c + d + n), P(c + d - n), P(c - d - n), col);
    }

    static void Frame2D(UnitMeshBuilder b, Vector2 c, float w, float h, float th, float z, Color col)
    {
        Bar2D(b, c + new Vector2(0, h * 0.5f), w + th, th, 0f, z, col);
        Bar2D(b, c - new Vector2(0, h * 0.5f), w + th, th, 0f, z, col);
        Bar2D(b, c + new Vector2(w * 0.5f, 0), h + th, th, 90f, z, col);
        Bar2D(b, c - new Vector2(w * 0.5f, 0), h + th, th, 90f, z, col);
    }

    static void Disc2D(UnitMeshBuilder b, Vector2 c, float r, float z, Color col)
    {
        const int n = 10;
        for (int i = 0; i < n; i++)
        {
            float a0 = i * Mathf.PI * 2f / n, a1 = (i + 1) * Mathf.PI * 2f / n;
            Vector3 o = new Vector3(c.x, c.y, z);
            Vector3 p0 = o + new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0) * r, p1 = o + new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0) * r;
            b.Tri(o, p0, p1, col); b.Tri(o, p1, p0, col);
        }
    }

    static void Pill2D(UnitMeshBuilder b, Vector2 c, float w, float h, float th, float z, Color col)
    {
        // A rounded-rectangle outline (the armour mark): two straight sides and two half rings.
        float r = h * 0.5f, half = w * 0.5f - r;
        Bar2D(b, c + new Vector2(0, r), half * 2f, th, 0f, z, col);
        Bar2D(b, c - new Vector2(0, r), half * 2f, th, 0f, z, col);
        const int n = 6;
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < n; i++)
            {
                float a0 = -90f + i * 180f / n, a1 = -90f + (i + 1) * 180f / n;
                Vector2 o = c + new Vector2(s * half, 0);
                Vector2 p0 = o + new Vector2(s * Mathf.Cos(a0 * Mathf.Deg2Rad), Mathf.Sin(a0 * Mathf.Deg2Rad)) * r;
                Vector2 p1 = o + new Vector2(s * Mathf.Cos(a1 * Mathf.Deg2Rad), Mathf.Sin(a1 * Mathf.Deg2Rad)) * r;
                Vector2 mid = (p0 + p1) * 0.5f;
                Vector2 d = p1 - p0;
                Bar2D(b, mid, d.magnitude + th * 0.5f, th, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, z, col);
            }
    }

    // ---- material and instances ---------------------------------------------------------------

    /// The shared unit material (GroundUnit shader, GPU instancing on).
    public static Material Material
    {
        get
        {
            if (material != null) return material;
            var sh = Resources.Load<Shader>("Shaders/GroundUnit");
            if (sh == null || !sh.isSupported)
            {
                Debug.LogWarning("[GroundUnits] Shaders/GroundUnit missing or unsupported; falling back to URP Particles/Simple Lit (no faction tint).");
                sh = Shader.Find("Universal Render Pipeline/Particles/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit");
            }
            material = new Material(sh) { name = "GroundUnit", enableInstancing = true };
            if (material.HasProperty("_Glow")) material.SetFloat("_Glow", 2.2f);
            return material;
        }
    }

    /// Paint a renderer with a faction colour (per-instance _Tint).
    public static void SetTint(Renderer r, Color tint)
    {
        if (r == null) return;
        if (mpb == null) mpb = new MaterialPropertyBlock();
        mpb.Clear();
        mpb.SetColor(TintId, tint);
        r.SetPropertyBlock(mpb);
    }

    static MeshRenderer AddMesh(GameObject go, Mesh mesh, Color tint, bool shadows)
    {
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = Material;
        r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        r.receiveShadows = true;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        SetTint(r, tint);
        return r;
    }

    /// Instantiate a model: LOD0 parts (each its own transform, so the rig can move it), the LOD1 mesh (unless
    /// FullOnly), and — Standalone — its own banner and LODGroup. Returns the rig that animates it.
    public static GroundUnitRig Spawn(GroundUnitModel m, Transform parent, Vector3 pos, Quaternion rot, Color tint, SpawnLod lod = SpawnLod.Standalone)
    {
        bool standalone = lod == SpawnLod.Standalone;
        var root = new GameObject(m.label);
        if (parent != null) root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(pos, rot);

        var lod0 = new GameObject("LOD0");
        lod0.transform.SetParent(root.transform, false);
        var parts = new Transform[m.parts.Count];
        var lod0R = new List<Renderer>();
        MeshFilter bodyFilter = null;
        for (int i = 0; i < m.parts.Count; i++)
        {
            var p = m.parts[i];
            var go = new GameObject(p.name);
            go.transform.SetParent(p.parent >= 0 && p.parent < i ? parts[p.parent] : lod0.transform, false);
            go.transform.localPosition = p.pos;
            go.transform.localRotation = p.rot;
            parts[i] = go.transform;
            if (p.mesh != null)
            {
                lod0R.Add(AddMesh(go, p.mesh, tint, true));
                if (m.poses != null && bodyFilter == null) bodyFilter = go.GetComponent<MeshFilter>();
            }
        }

        Renderer lod1R = null;
        if (m.lod1 != null && lod != SpawnLod.FullOnly)
        {
            var go = new GameObject("LOD1");
            go.transform.SetParent(root.transform, false);
            lod1R = AddMesh(go, m.lod1, tint, true);
        }

        var rig = root.AddComponent<GroundUnitRig>();
        Renderer bannerR = null;
        if (standalone && m.banner != null)
        {
            var go = new GameObject("Banner");
            go.transform.SetParent(root.transform, false);
            bannerR = AddMesh(go, m.banner, tint, false);
            go.AddComponent<BannerBillboard>();
        }
        rig.Init(m, parts, bodyFilter, lod0R.ToArray(), lod1R);

        if (standalone)
        {
            var g = root.AddComponent<LODGroup>();
            var lods = new List<LOD> { new LOD(0.05f, lod0R.ToArray()) };
            if (lod1R != null) lods.Add(new LOD(0.012f, new[] { lod1R }));
            if (bannerR != null) lods.Add(new LOD(0f, new[] { bannerR }));
            else { var last = lods[lods.Count - 1]; last.screenRelativeTransitionHeight = 0f; lods[lods.Count - 1] = last; }
            g.SetLODs(lods.ToArray());
            g.RecalculateBounds();
        }
        return rig;
    }

    /// One squad member: its model and where it stands in the squad's frame (metres; +Z = the squad's front).
    public struct Member
    {
        public GroundUnitModel model;
        public Vector3 local;
        public float yaw;
        public Member(GroundUnitModel m, Vector3 local, float yaw = 0f) { model = m; this.local = local; this.yaw = yaw; }
    }

    /// A squad: its members under one root with ONE LODGroup (parts -> low-poly -> a single banner in the
    /// faction colour). `groundY(worldXZ)` (optional) drops each member onto the ground.
    public static GroundSquadView SpawnSquad(IList<Member> members, Transform parent, Vector3 pos, Quaternion rot, Color tint,
                                             BannerIcon icon, string name = "Squad", System.Func<Vector3, float> groundY = null)
    {
        var root = new GameObject(name);
        if (parent != null) root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(pos, rot);
        var view = root.AddComponent<GroundSquadView>();
        var l0 = new List<Renderer>();
        var l1 = new List<Renderer>();
        foreach (var mem in members)
        {
            if (mem.model == null) continue;
            Vector3 wp = root.transform.TransformPoint(mem.local);
            if (groundY != null) wp.y = groundY(wp);
            var rig = Spawn(mem.model, root.transform, wp, rot * Quaternion.Euler(0, mem.yaw, 0), tint, SpawnLod.SquadMember);
            view.members.Add(rig);
            l0.AddRange(rig.Lod0Renderers);
            if (rig.Lod1Renderer != null) l1.Add(rig.Lod1Renderer);
        }
        var bgo = new GameObject("Banner");
        bgo.transform.SetParent(root.transform, false);
        Vector3 bp = root.transform.position;
        if (groundY != null) bp.y = groundY(bp);
        bgo.transform.position = bp;
        var bannerR = AddMesh(bgo, Banner(icon), tint, false);
        var bb = bgo.AddComponent<BannerBillboard>();
        bb.baseScale = 1.4f;
        view.banner = bgo.transform;

        var g = root.AddComponent<LODGroup>();
        g.SetLODs(new[]
        {
            new LOD(0.10f, l0.ToArray()),
            new LOD(0.025f, l1.ToArray()),
            new LOD(0f, new Renderer[] { bannerR }),
        });
        g.RecalculateBounds();
        return view;
    }
}

/// A squad on show: its members' rigs and its banner.
public class GroundSquadView : MonoBehaviour
{
    public readonly List<GroundUnitRig> members = new List<GroundUnitRig>();
    public Transform banner;

    /// Point every turret / rifle at a world position (or clear with null).
    public void AimAt(Vector3? target)
    {
        foreach (var r in members) if (r != null) r.SetTarget(target);
    }
}

/// Turns a banner to face the camera (about Y only) and grows it with distance so the far LOD stays readable.
public class BannerBillboard : MonoBehaviour
{
    public float baseScale = 1f;
    /// Distance (m) beyond which the banner grows linearly.
    public float growFrom = 160f;
    Renderer rend;

    void Awake() { rend = GetComponent<Renderer>(); }

    void LateUpdate()
    {
        if (rend != null && !rend.isVisible) return;
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 to = transform.position - cam.transform.position;
        Vector3 flat = new Vector3(cam.transform.forward.x, 0f, cam.transform.forward.z);
        if (flat.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
        float s = baseScale * Mathf.Max(1f, to.magnitude / growFrom);
        transform.localScale = Vector3.one * s / Mathf.Max(1e-4f, transform.parent != null ? transform.parent.lossyScale.x : 1f);
    }
}

using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// ORBITAL STRUCTURE VISUALS (2026-12-10) — procedural models for the Wormhole Gate and the Fling Beacon,
// the ghost used while placing any structure, and the construction-site scaffold + progress bar.
//
//   WORMHOLE GATE — a tilted torus of dark hull with six violet emitter nodes, holding a wormhole mouth:
//                   two counter-rotating additive swirl discs (a procedural spiral texture) and a soft glow.
//   FLING BEACON  — a tall launch mast: a base plate, a mast, five charging coils that light up one after
//                   another (the charge climbing the mast), and a tilted launch dish with a hot emitter tip.
//   any other station class — a generic hub + ring + panels, used only for ghosts and sites (the finished
//                   station is drawn by UnitModelRenderer like every other station).
//
// Models are built in MODEL UNITS (about 2 across) and scaled to ModelSize(type) world units. A completed
// gate / beacon is a Unit drawn through UnitTokenRenderer: its token carries the model (AttachModel) instead
// of the class icon, so selection, concealment (ConcealBinding on the token) and galaxy-zoom hiding
// (MapTierVisibility) all work exactly as for any token. StructureModelFollower puts the model at the unit's
// real position, upright (the token itself floats above and billboards).
// ============================================================================================
public static class OrbitalStructureVisuals
{
    public static readonly Color GateViolet = new Color(0.72f, 0.45f, 1f);
    public static readonly Color GateCyan = new Color(0.35f, 0.9f, 1f);
    public static readonly Color BeaconAmber = new Color(1f, 0.68f, 0.25f);

    /// World size (across / tall) a structure is drawn at.
    public static float ModelSize(UnitType t)
    {
        switch (t)
        {
            case UnitType.WormholeGate: return 0.62f;
            case UnitType.FlingBeacon: return 0.58f;
            case UnitType.MegaStation: return 0.52f;
            case UnitType.HyperRelay: return 0.44f;
            default: return 0.34f;
        }
    }

    // ---- Shared resources ---------------------------------------------------------------------------

    static Mesh torus;
    static Texture2D swirl;
    static Shader litShader;
    static readonly Dictionary<int, Material> litCache = new Dictionary<int, Material>();

    /// A unit torus (major radius 1, tube 0.12) lying in the XZ plane, normals out, white vertex colours.
    public static Mesh Torus()
    {
        if (torus != null) return torus;
        const int seg = 48, side = 10;
        const float R = 1f, r = 0.12f;
        int n = (seg + 1) * (side + 1);
        var v = new Vector3[n];
        var nm = new Vector3[n];
        var col = new Color[n];
        for (int i = 0; i <= seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
            for (int j = 0; j <= side; j++)
            {
                float b = j * Mathf.PI * 2f / side;
                float cb = Mathf.Cos(b), sb = Mathf.Sin(b);
                Vector3 dir = new Vector3(ca * cb, sb, sa * cb);
                int k = i * (side + 1) + j;
                v[k] = new Vector3(ca * R, 0f, sa * R) + dir * r;
                nm[k] = dir;
                col[k] = Color.white;
            }
        }
        var tris = new int[seg * side * 6];
        int t = 0;
        for (int i = 0; i < seg; i++)
            for (int j = 0; j < side; j++)
            {
                int a0 = i * (side + 1) + j, a1 = (i + 1) * (side + 1) + j;
                tris[t++] = a0; tris[t++] = a0 + 1; tris[t++] = a1;
                tris[t++] = a0 + 1; tris[t++] = a1 + 1; tris[t++] = a1;
            }
        torus = new Mesh { name = "OrbitalTorus" };
        torus.vertices = v; torus.normals = nm; torus.colors = col; torus.triangles = tris;
        torus.RecalculateBounds();
        return torus;
    }

    /// A three-armed logarithmic spiral, bright at the core, transparent at the rim.
    public static Texture2D SwirlTex()
    {
        if (swirl != null) return swirl;
        const int N = 96;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x / (float)(N - 1)) * 2f - 1f, w = (y / (float)(N - 1)) * 2f - 1f;
                float rr = Mathf.Sqrt(u * u + w * w);
                float th = Mathf.Atan2(w, u);
                float arms = 0.5f + 0.5f * Mathf.Sin(3f * th + 7f * Mathf.Log(rr + 0.05f));
                float edge = Mathf.Clamp01(1f - rr);
                float core = Mathf.Clamp01(1f - rr * 2.2f);
                float a = Mathf.Clamp01(edge * edge * (0.25f + 0.75f * arms * arms) + core * core);
                byte g = (byte)(255f * Mathf.Clamp01(0.55f + 0.45f * arms));
                px[y * N + x] = new Color32(255, g, 255, (byte)(255f * a));
            }
        t.SetPixels32(px);
        t.Apply();
        swirl = t;
        return t;
    }

    /// A lit, slightly metallic hull material (URP Lit → Standard → unlit), shared per colour.
    public static Material Lit(Color c)
    {
        int key = ((int)(c.r * 255f) << 16) ^ ((int)(c.g * 255f) << 8) ^ (int)(c.b * 255f);
        if (litCache.TryGetValue(key, out var cached) && cached != null) return cached;
        if (litShader == null)
        {
            litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader == null) litShader = Shader.Find("Standard");
            if (litShader == null) litShader = SpaceMaterials.UnlitShader();
        }
        var m = new Material(litShader);
        SpaceMaterials.ApplyColor(m, c);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.65f);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.55f);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.55f);
        litCache[key] = m;
        return m;
    }

    /// A see-through unlit material for ghosts and scaffolds.
    public static Material Ghost(Color c) => SpaceMaterials.Unlit(c, fadeable: true);

    static GameObject TorusObject(Transform parent, string name, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = Torus();
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    static GameObject Part(PrimitiveType t, Transform parent, string name, Vector3 pos, Vector3 scale, Material mat)
    {
        var go = SpaceMaterials.Primitive(t, parent, name);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        var r = go.GetComponent<Renderer>();
        if (r != null) r.sharedMaterial = mat;
        return go;
    }

    // ---- Models -------------------------------------------------------------------------------------

    /// The structure's model under `parent`, scaled to ModelSize. `owner` tints the hull slightly.
    /// `species` (SpeciesDatabase index, -1 = the player's) picks the race's finish: a race whose
    /// SpeciesEconomy profile has organicStations (the Sylvans) gets a grown hull — bark-tinted, with leaf
    /// pods and a vine ring (2026-12-10).
    public static GameObject BuildModel(UnitType type, Transform parent, Color owner, int species = -1)
    {
        var root = new GameObject("Model_" + type);
        root.transform.SetParent(parent, false);
        var body = new GameObject("Body");
        body.transform.SetParent(root.transform, false);
        body.transform.localScale = Vector3.one * (ModelSize(type) * 0.5f);

        // 2026-12-14: the race's station colour (RacePalette) under the owner's 18%, instead of one steel grey
        // for everyone — Aquarii pearl-teal, Pyrothian basalt, Cryithn ice, Sylvan bark, Terran steel as before.
        // The Lit cache is keyed by colour, so this is at most a few more shared materials, not one per model.
        int race = species < 0 ? SpeciesManager.CurrentIndex : species;
        var pal = RacePalette.For(race);
        Color hull = Color.Lerp(pal.station, owner, 0.18f);
        if (type == UnitType.WormholeGate) BuildGate(body.transform, hull);
        else if (type == UnitType.FlingBeacon) BuildBeacon(body.transform, hull);
        else BuildGenericStation(body.transform, hull, pal.panel);
        var prof = SpeciesEconomy.For(race);
        if (prof.organicStations) GrowOrganicFinish(body.transform, prof);
        OwnMaterials(root);
        return root;
    }

    /// Every per-model material under `root` (unlit / additive / glow / coils — not the shared Lit cache)
    /// is destroyed with it (OwnedMaterials). Ghosts and sites are rebuilt often enough for that to add up.
    static void OwnMaterials(GameObject root)
    {
        var own = root.GetComponent<OwnedMaterials>();
        if (own == null) own = root.AddComponent<OwnedMaterials>();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
                if (m != null && !litCache.ContainsValue(m) && !own.mats.Contains(m)) own.mats.Add(m);
    }

    static void BuildGate(Transform t, Color hull)
    {
        // The ring stands tilted back toward the camera so its mouth reads from the map's high angle.
        var ring = new GameObject("Ring");
        ring.transform.SetParent(t, false);
        ring.transform.localRotation = Quaternion.Euler(-70f, 0f, 0f);

        var rim = TorusObject(ring.transform, "Rim", Lit(hull));
        rim.transform.localScale = new Vector3(1f, 1.6f, 1f);
        var inner = TorusObject(ring.transform, "InnerRim", SpaceMaterials.Unlit(GateViolet * 1.6f));
        inner.transform.localScale = new Vector3(0.84f, 0.5f, 0.84f);

        var node = SpaceMaterials.Unlit(new Color(0.9f, 0.7f, 1f) * 2f);
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.PI / 3f;
            var n = Part(PrimitiveType.Cube, ring.transform, "Emitter" + i,
                new Vector3(Mathf.Cos(a) * 1.05f, 0f, Mathf.Sin(a) * 1.05f), new Vector3(0.2f, 0.34f, 0.2f), node);
            n.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);
        }
        // Two struts down to a small keel, so it reads as a built thing rather than a floating hoop.
        var strutMat = Lit(hull * 0.8f);
        Part(PrimitiveType.Cube, ring.transform, "Keel", new Vector3(0f, 0f, -1.25f), new Vector3(0.55f, 0.22f, 0.3f), strutMat);

        // The mouth: two counter-rotating swirl discs in the ring's plane, plus a glow.
        var mouth = new GameObject("Mouth");
        mouth.transform.SetParent(ring.transform, false);
        var tex = SwirlTex();
        var a1 = SpaceMaterials.Additive(new Color(GateViolet.r, GateViolet.g, GateViolet.b, 0.9f));
        a1.mainTexture = tex;
        var d1 = Part(PrimitiveType.Quad, mouth.transform, "Swirl", Vector3.zero, Vector3.one * 1.85f, a1);
        d1.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        var a2 = SpaceMaterials.Additive(new Color(GateCyan.r, GateCyan.g, GateCyan.b, 0.6f));
        a2.mainTexture = tex;
        var d2 = Part(PrimitiveType.Quad, mouth.transform, "SwirlInner", new Vector3(0f, 0.01f, 0f), Vector3.one * 1.2f, a2);
        d2.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        var spin = mouth.AddComponent<GateSwirl>();
        spin.outer = d1.transform; spin.inner = d2.transform;

        var glowGo = SpaceMaterials.Glow(t, "Glow", 2.6f, new Color(GateViolet.r, GateViolet.g, GateViolet.b, 0.35f));
        glowGo.transform.localPosition = Vector3.zero;
    }

    static void BuildBeacon(Transform t, Color hull)
    {
        // Model space: the base sits at y = -1, the dish tops out near y = +1.
        var metal = Lit(hull);
        Part(PrimitiveType.Cylinder, t, "Base", new Vector3(0f, -0.95f, 0f), new Vector3(0.9f, 0.08f, 0.9f), metal);
        Part(PrimitiveType.Cylinder, t, "Plinth", new Vector3(0f, -0.82f, 0f), new Vector3(0.45f, 0.08f, 0.45f), Lit(hull * 0.75f));
        Part(PrimitiveType.Cylinder, t, "Mast", new Vector3(0f, -0.05f, 0f), new Vector3(0.12f, 0.85f, 0.12f), metal);
        // Three outrigger legs.
        for (int i = 0; i < 3; i++)
        {
            float a = i * 120f;
            var leg = Part(PrimitiveType.Cube, t, "Leg" + i, Vector3.zero, new Vector3(0.06f, 0.7f, 0.06f), Lit(hull * 0.85f));
            leg.transform.localRotation = Quaternion.Euler(0f, a, 28f);
            leg.transform.localPosition = Quaternion.Euler(0f, a, 0f) * new Vector3(0.2f, -0.6f, 0f);
        }

        var charge = t.gameObject.AddComponent<BeaconCharge>();
        const int coils = 5;
        charge.coils = new Material[coils];
        for (int i = 0; i < coils; i++)
        {
            var m = SpaceMaterials.Unlit(BeaconAmber * 0.4f);
            charge.coils[i] = m;
            var c = TorusObject(t, "Coil" + i, m);
            float y = -0.6f + i * 0.26f;
            float r = 0.3f - i * 0.025f;
            c.transform.localPosition = new Vector3(0f, y, 0f);
            c.transform.localScale = new Vector3(r, 0.9f, r);
        }

        var dish = Part(PrimitiveType.Sphere, t, "Dish", new Vector3(0f, 0.9f, 0.05f), new Vector3(0.95f, 0.16f, 0.95f), Lit(hull * 1.1f));
        dish.transform.localRotation = Quaternion.Euler(-28f, 0f, 0f);
        var tipMat = SpaceMaterials.Unlit(new Color(1f, 0.85f, 0.5f) * 2.2f);
        var tip = Part(PrimitiveType.Sphere, t, "Emitter", new Vector3(0f, 1.08f, -0.06f), Vector3.one * 0.14f, tipMat);
        var glowGo = SpaceMaterials.Glow(tip.transform, "TipGlow", 6f, new Color(BeaconAmber.r, BeaconAmber.g, BeaconAmber.b, 0.55f));
        charge.tipGlow = glowGo.transform;
    }

    /// The grown finish: every lit hull part re-tinted toward the race's bark, then leaf pods round the
    /// hub and a vine ring. Lit materials come from the shared Lit cache (not owned), so nothing leaks.
    static void GrowOrganicFinish(Transform t, SpeciesEconomyProfile prof)
    {
        var bark = Lit(prof.stationTint);
        foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true))
        {
            var m = r.sharedMaterial;
            if (m != null && litCache.ContainsValue(m)) r.sharedMaterial = bark;
        }
        var leaf = Lit(prof.stationAccent);
        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.PI * 2f / 5f;
            Part(PrimitiveType.Sphere, t, "LeafPod" + i, new Vector3(Mathf.Cos(a) * 0.62f, 0.12f * ((i & 1) == 0 ? 1f : -1f), Mathf.Sin(a) * 0.62f),
                 new Vector3(0.26f, 0.12f, 0.18f), leaf);
        }
        var vine = TorusObject(t, "VineRing", Lit(Color.Lerp(prof.stationTint, prof.stationAccent, 0.5f)));
        vine.transform.localScale = new Vector3(0.7f, 1.6f, 0.7f);
        vine.transform.localRotation = Quaternion.Euler(70f, 0f, 20f);
    }

    // `panel` (2026-12-14): the race's panel colour (RacePalette.panel); it was the Terran solar blue for all.
    static void BuildGenericStation(Transform t, Color hull, Color panel)
    {
        var metal = Lit(hull);
        Part(PrimitiveType.Sphere, t, "Hub", Vector3.zero, Vector3.one * 0.6f, metal);
        var ring = TorusObject(t, "Ring", metal);
        ring.transform.localScale = new Vector3(0.95f, 1f, 0.95f);
        var panelMat = Lit(panel);
        Part(PrimitiveType.Cube, t, "PanelL", new Vector3(-0.75f, 0f, 0f), new Vector3(0.5f, 0.03f, 0.35f), panelMat);
        Part(PrimitiveType.Cube, t, "PanelR", new Vector3(0.75f, 0f, 0f), new Vector3(0.5f, 0.03f, 0.35f), panelMat);
        Part(PrimitiveType.Cylinder, t, "Spire", new Vector3(0f, 0.45f, 0f), new Vector3(0.08f, 0.3f, 0.08f), metal);
    }

    /// Swap every renderer under `root` to one ghost material (and switch off its animation components'
    /// material writes, which would otherwise light the ghost). Returns the material, to re-tint.
    public static Material MakeGhost(GameObject root, Color c)
    {
        var m = Ghost(c);
        // The model's own materials are replaced below: free them now, and own the ghost material instead.
        var own = root.GetComponent<OwnedMaterials>();
        if (own == null) own = root.AddComponent<OwnedMaterials>();
        own.DestroyAll();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = m;
        foreach (var bc in root.GetComponentsInChildren<BeaconCharge>(true)) bc.enabled = false;
        own.mats.Add(m);
        return m;
    }

    /// Give a completed gate / beacon's token its model (UnitTokenRenderer.BuildToken).
    public static void AttachModel(Transform tokenRoot, Unit u)
    {
        if (tokenRoot == null || u == null) return;
        var holder = new GameObject("Structure");
        holder.transform.SetParent(tokenRoot, false);
        BuildModel(u.type, holder.transform, FactionManager.OwnerColor(u.owner), SpeciesEconomy.SpeciesOfFaction(u.owner));
        var f = holder.AddComponent<StructureModelFollower>();
        f.unit = u;
    }
}

/// Destroys the materials a procedural model (or site) made for itself when its GameObject goes.
public class OwnedMaterials : MonoBehaviour
{
    public readonly List<Material> mats = new List<Material>();

    public void DestroyAll()
    {
        for (int i = 0; i < mats.Count; i++) if (mats[i] != null) Destroy(mats[i]);
        mats.Clear();
    }

    void OnDestroy() => DestroyAll();
}

/// Keeps a structure's model at the unit's real position, upright and at its own scale, whatever the
/// billboarding token above it is doing. Runs after UnitTokenRenderer's LateUpdate.
[DefaultExecutionOrder(200)]
public class StructureModelFollower : MonoBehaviour
{
    public Unit unit;

    void LateUpdate()
    {
        var um = UnitManager.Instance;
        if (um == null || unit == null) return;
        transform.position = um.UnitPos(unit);
        transform.rotation = Quaternion.identity;
        var p = transform.parent;
        float ps = p != null ? Mathf.Max(0.0001f, p.lossyScale.x) : 1f;
        transform.localScale = Vector3.one / ps;
    }
}

/// The wormhole mouth's two discs turn in opposite directions and breathe.
public class GateSwirl : MonoBehaviour
{
    public Transform outer, inner;
    float a1, a2;

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        a1 += 50f * dt; a2 -= 85f * dt;
        if (a1 > 360f) a1 -= 360f;
        if (a2 < -360f) a2 += 360f;
        float breathe = 1f + 0.05f * Mathf.Sin(Time.unscaledTime * 2.1f);
        if (outer != null) { outer.localRotation = Quaternion.Euler(90f, a1, 0f); outer.localScale = Vector3.one * 1.85f * breathe; }
        if (inner != null) { inner.localRotation = Quaternion.Euler(90f, a2, 0f); inner.localScale = Vector3.one * 1.2f / breathe; }
    }
}

/// The beacon charging: a pulse of light climbs the coils, then the emitter flares.
public class BeaconCharge : MonoBehaviour
{
    public Material[] coils;
    public Transform tipGlow;
    const float Cycle = 2.4f;

    void Update()
    {
        if (coils == null) return;
        float t = (Time.unscaledTime % Cycle) / Cycle;   // 0..1 through one charge
        int n = coils.Length;
        for (int i = 0; i < n; i++)
        {
            if (coils[i] == null) continue;
            float at = (i + 0.5f) / (n + 1f);
            float k = Mathf.Clamp01(1f - Mathf.Abs(t - at) * 6f);
            float lit = t > at ? 0.55f : 0.25f;   // coils behind the pulse stay warm
            SpaceMaterials.ApplyColor(coils[i], OrbitalStructureVisuals.BeaconAmber * (lit + 1.8f * k));
        }
        if (tipGlow != null)
        {
            float flare = t > 0.85f ? 1f + 1.6f * Mathf.Sin((t - 0.85f) / 0.15f * Mathf.PI) : 1f;
            tipGlow.localScale = Vector3.one * 6f * flare;
        }
    }
}

// ============================================================================================
// CONSTRUCTION SITES on the map: a ghost of the structure, a turning scaffold ring, a welding beam from a
// working builder, and a progress bar that faces the camera. System view only.
// ============================================================================================
public class OrbitalSiteRenderer : MonoBehaviour
{
    public static OrbitalSiteRenderer Instance;

    class SiteVis
    {
        public GameObject root;
        public Transform model, bar, fill, scaffold;
        public LineRenderer beam;
        public float size;
    }

    readonly Dictionary<OrbitalSite, SiteVis> vis = new Dictionary<OrbitalSite, SiteVis>();
    readonly List<OrbitalSite> stale = new List<OrbitalSite>();
    int seenVersion = -1;
    Material barBg, barFill;

    const float BarWidth = 1f, BarHeight = 0.12f;

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("OrbitalSiteRenderer").AddComponent<OrbitalSiteRenderer>();
    }

    void Awake()
    {
        Instance = this;
        barBg = SpaceMaterials.Unlit(new Color(0.06f, 0.08f, 0.1f, 0.85f), fadeable: true);
        barFill = SpaceMaterials.Unlit(new Color(0.35f, 1f, 0.5f, 0.95f), fadeable: true);
    }

    void Sync()
    {
        seenVersion = OrbitalStructures.Version;
        var sites = OrbitalStructures.Sites;
        stale.Clear();
        foreach (var kv in vis)
        {
            bool alive = false;
            for (int i = 0; i < sites.Count; i++) if (sites[i] == kv.Key) { alive = true; break; }
            if (!alive) stale.Add(kv.Key);
        }
        foreach (var s in stale)
        {
            if (vis[s] != null && vis[s].root != null) Destroy(vis[s].root);
            vis.Remove(s);
        }
        for (int i = 0; i < sites.Count; i++)
            if (!vis.ContainsKey(sites[i])) vis[sites[i]] = Build(sites[i]);
    }

    SiteVis Build(OrbitalSite s)
    {
        var v = new SiteVis();
        v.root = new GameObject("Site_" + s.Name);
        v.root.transform.SetParent(transform, false);
        v.size = OrbitalStructureVisuals.ModelSize(s.type);

        var model = OrbitalStructureVisuals.BuildModel(s.type, v.root.transform, FactionManager.OwnerColor(s.owner), SpeciesEconomy.SpeciesOfFaction(s.owner));
        OrbitalStructureVisuals.MakeGhost(model, new Color(0.45f, 0.85f, 1f, 0.3f));
        v.model = model.transform;

        var sc = SpaceMaterials.MakeRing(v.root.transform, "Scaffold", v.size * 0.85f, new Color(1f, 0.75f, 0.3f, 0.7f), 0.02f, 24);
        v.scaffold = sc.transform;
        var strutMat = OrbitalStructureVisuals.Ghost(new Color(1f, 0.75f, 0.3f, 0.45f));
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
            var strut = SpaceMaterials.Primitive(PrimitiveType.Cube, sc.transform, "Strut" + i);
            strut.transform.localPosition = new Vector3(Mathf.Cos(a) * v.size * 0.85f, v.size * 0.3f, Mathf.Sin(a) * v.size * 0.85f);
            strut.transform.localScale = new Vector3(0.025f, v.size * 0.6f, 0.025f);
            var sr = strut.GetComponent<Renderer>();
            if (sr != null) sr.sharedMaterial = strutMat;
        }
        // The scaffold ring's and struts' materials go with the site (the weld beam's is shared).
        var own = v.root.AddComponent<OwnedMaterials>();
        own.mats.Add(sc.sharedMaterial);
        own.mats.Add(strutMat);

        var bar = new GameObject("Bar");
        bar.transform.SetParent(v.root.transform, false);
        v.bar = bar.transform;
        var bg = SpaceMaterials.Primitive(PrimitiveType.Quad, bar.transform, "Bg");
        bg.transform.localScale = new Vector3(BarWidth + 0.04f, BarHeight + 0.04f, 1f);
        var bgr = bg.GetComponent<Renderer>(); if (bgr != null) bgr.sharedMaterial = barBg;
        var fill = SpaceMaterials.Primitive(PrimitiveType.Quad, bar.transform, "Fill");
        var fr = fill.GetComponent<Renderer>(); if (fr != null) fr.sharedMaterial = barFill;
        v.fill = fill.transform;

        v.beam = FxKit.MakeLine(v.root.transform, "Weld", null);
        v.beam.widthMultiplier = 0.06f;
        return v;
    }

    void LateUpdate()
    {
        if (OrbitalStructures.Version != seenVersion) Sync();
        if (vis.Count == 0) return;
        bool show = GalaxyLOD.SystemMode;
        var cam = FxKit.Cam;
        var um = UnitManager.Instance;
        float now = Time.unscaledTime;

        foreach (var kv in vis)
        {
            var s = kv.Key; var v = kv.Value;
            if (v == null || v.root == null) continue;
            bool on = show && s.owner == FactionManager.Player && OrbitalStructures.TryPosition(s.place, out Vector3 pos);
            if (v.root.activeSelf != on) v.root.SetActive(on);
            if (!on) continue;
            OrbitalStructures.TryPosition(s.place, out pos);

            v.root.transform.position = pos;
            // Never smaller than ~22 px, so a site can be found from a zoomed-out system view.
            float px = FxKit.WorldPerPixel(pos);
            float k = Mathf.Max(1f, 22f * px / Mathf.Max(0.05f, v.size));
            v.model.localScale = Vector3.one * k;
            v.scaffold.localScale = Vector3.one * k;
            v.scaffold.localRotation = Quaternion.Euler(0f, now * 20f, 0f);

            float p = s.Progress;
            float barK = Mathf.Max(v.size * 1.4f, 56f * px) / BarWidth;
            v.bar.position = pos + Vector3.up * (v.size * 0.7f * k + 10f * px);
            if (cam != null) v.bar.rotation = cam.transform.rotation;
            v.bar.localScale = Vector3.one * barK;
            v.fill.localScale = new Vector3(Mathf.Max(0.001f, BarWidth * p), BarHeight, 1f);
            v.fill.localPosition = new Vector3(-BarWidth * 0.5f + BarWidth * p * 0.5f, 0f, -0.01f);

            // Weld beam from the first builder on station.
            Unit welder = null;
            for (int i = 0; i < s.builders.Count; i++) if (s.builders[i].working) { welder = s.builders[i].unit; break; }
            if (welder != null && um != null)
            {
                v.beam.enabled = true;
                v.beam.SetPosition(0, um.UnitPos(welder));
                v.beam.SetPosition(1, pos);
                float flick = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(now * 13f + s.id));
                Color c = new Color(1f, 0.8f, 0.45f, flick);
                v.beam.startColor = c; v.beam.endColor = c;
                v.beam.widthMultiplier = Mathf.Max(0.04f, 2f * px);
            }
            else if (v.beam.enabled) v.beam.enabled = false;
        }
    }
}

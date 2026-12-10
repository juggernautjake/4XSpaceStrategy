using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP WRECKS — parts that tear off, and big hulls that break apart (2026-12-10)
//
//   Fling       a turret / dish torn off a hull at < 50% (ShipCombatFx): the part's own shared mesh and
//               materials (scorch block copied), tumbling away and shrinking out after a few seconds.
//   FlingPlate  the same for class art, which has no separate parts: a jagged plate (one shared
//               procedural mesh) in the hull's own material.
//   BreakApart  a LARGE hull destroyed in view (CombatManager.Destroy): its LOD0 mesh is cut into 2–4
//               pieces along its length (cuts slanted at random), each drifting apart with the ship's
//               momentum, tumbling, burning at the cut, going off in secondary blasts, then shrinking into
//               the dark after ~10–14 s. Its turret parts are flung too. Per race (RaceVfxProfile.damageStyle):
//               Cryithn pieces shed shards and burst into crystal at the end instead of fading, Pyrothian
//               ones weep magma, Aquarii vent vapour, Sylvan smoulder sap. Only for READABLE meshes (the
//               generated hulls always are; imported class art may not be → the ordinary explosion).
//
// BUDGETS (CombatFx): MaxDebris flung parts, MaxWrecks hulls breaking at once, WreckPieces per hull.
// GameObjects are pooled; the cut meshes are owned and destroyed with their piece. Salvage is still
// DebrisManager's (SpawnFrom, unchanged). Nothing here feeds the simulation.
// ============================================================================================
public class ShipWrecks : MonoBehaviour
{
    static ShipWrecks instance;

    class Piece
    {
        public GameObject go;
        public MeshFilter mf;
        public MeshRenderer mr;
        public Mesh owned;              // a cut mesh this piece must destroy; null for shared meshes
        public Vector3 vel, spin;
        public Vector3 baseScale;
        public float age, life;
        public bool wreck;              // a hull piece (vs a flung part)
        public Vector3 burnLocal;       // mesh-local point that burns (the cut face)
        public float size;              // world size, for effects
        public float fxT, blastAt;
        public int blasts;
        public RaceVfxProfile vfx;
    }

    readonly List<Piece> live = new List<Piece>();
    readonly Stack<GameObject> pool = new Stack<GameObject>();
    static MaterialPropertyBlock tmp;
    static Mesh plate;

    static ShipWrecks Instance
    {
        get
        {
            if (instance != null) return instance;
            var go = new GameObject("ShipWrecks");
            instance = go.AddComponent<ShipWrecks>();
            go.AddComponent<MapTierVisibility>();
            return instance;
        }
    }

    int Count(bool wreck)
    {
        int n = 0;
        for (int i = 0; i < live.Count; i++) if (live[i].wreck == wreck) n++;
        return n;
    }

    int WreckHulls()
    {
        // Hulls breaking up right now ≈ live hull pieces / pieces per hull.
        int n = Count(true);
        return Mathf.CeilToInt(n / Mathf.Max(1f, CombatFx.WreckPieces));
    }

    Piece Rent(Mesh mesh, Renderer src, Vector3 pos, Quaternion rot, Vector3 scale)
    {
        GameObject go = null;
        while (pool.Count > 0 && go == null) go = pool.Pop();
        if (go == null)
        {
            go = new GameObject("WreckPiece");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        var p = new Piece { go = go, mf = go.GetComponent<MeshFilter>(), mr = go.GetComponent<MeshRenderer>() };
        p.mf.sharedMesh = mesh;
        go.transform.SetPositionAndRotation(pos, rot);
        go.transform.localScale = scale;
        p.baseScale = scale;
        if (src != null)
        {
            // One material per submesh (a plate has one; extra materials would redraw its last submesh).
            var mats = src.sharedMaterials;
            int subs = mesh != null ? Mathf.Max(1, mesh.subMeshCount) : 1;
            if (mats.Length > subs) System.Array.Resize(ref mats, subs);
            p.mr.sharedMaterials = mats;
            go.layer = src.gameObject.layer;   // the pixelation layer, if the hull was on it
            if (tmp == null) tmp = new MaterialPropertyBlock();
            int slots = mats.Length;
            for (int j = 0; j < slots; j++)
            {
                src.GetPropertyBlock(tmp, j);
                p.mr.SetPropertyBlock(tmp, j);
            }
        }
        p.mr.enabled = true;
        go.SetActive(true);
        live.Add(p);
        return p;
    }

    void Retire(Piece p)
    {
        if (p.owned != null) Destroy(p.owned);
        p.owned = null;
        if (p.go == null) return;
        p.mf.sharedMesh = null;
        p.mr.enabled = false;
        if (tmp == null) tmp = new MaterialPropertyBlock();
        tmp.Clear();
        for (int j = 0; j < p.mr.sharedMaterials.Length; j++) p.mr.SetPropertyBlock(tmp, j);
        p.go.SetActive(false);
        pool.Push(p.go);
    }

    // ============================================================================================
    // API
    // ============================================================================================

    /// A part torn off a hull (shared mesh; never destroyed here).
    public static void Fling(Mesh mesh, Renderer src, Vector3 pos, Quaternion rot, Vector3 scale, Vector3 vel, Vector3 spinDeg, float life, RaceVfxProfile vfx)
    {
        if (mesh == null || CombatFx.MaxDebris <= 0 || !FxKit.SystemView) return;
        var w = Instance;
        if (w.Count(false) >= CombatFx.MaxDebris) return;
        var p = w.Rent(mesh, src, pos, rot, scale);
        p.vel = vel; p.spin = spinDeg; p.life = life; p.wreck = false; p.vfx = vfx;
        p.size = mesh.bounds.size.magnitude * Mathf.Abs(scale.x);
        p.fxT = 0.05f;
    }

    /// A plate of hull torn away (class art): one shared jagged mesh in the hull's own first material.
    public static void FlingPlate(Vector3 pos, Renderer src, float size, Vector3 vel, RaceVfxProfile vfx)
    {
        if (CombatFx.MaxDebris <= 0 || !FxKit.SystemView || size <= 0f) return;
        Fling(PlateMesh(), src, pos, Random.rotation, Vector3.one * size, vel, Random.onUnitSphere * Random.Range(120f, 300f), Random.Range(3f, 5f), vfx);
    }

    /// Cut a destroyed hull into pieces. False when it cannot (budget, unreadable mesh, not in view) —
    /// the caller then plays the ordinary explosion. `size` = CombatManager.HullScale.
    public static bool BreakApart(Unit victim, ShipLights rig, float size)
    {
        if (rig == null || victim == null || CombatFx.MaxWrecks <= 0 || !FxKit.SystemView) return false;
        var w = Instance;
        if (w.WreckHulls() >= CombatFx.MaxWrecks) return false;

        // The most detailed readable mesh of the hull.
        MeshFilter best = null;
        int bestV = 0;
        foreach (var r in rig.HullRenderers)
        {
            if (r == null || !(r is MeshRenderer)) continue;
            if (r.name.StartsWith("Part_", System.StringComparison.Ordinal)) continue;   // a moving part (flung below)
            var f = r.GetComponent<MeshFilter>();
            if (f == null || f.sharedMesh == null || !f.sharedMesh.isReadable) continue;
            int vc = f.sharedMesh.vertexCount;
            if (vc > bestV) { bestV = vc; best = f; }
        }
        if (best == null || bestV < 12) return false;

        if (!rig.TryHeading(out Vector3 bowW, out Vector3 starW)) return false;
        int pieces = Mathf.Clamp(size >= 2.5f ? 4 : size >= 1.6f ? 3 : 2, 2, CombatFx.WreckPieces);
        var vfx = RaceVfx.For(victim);
        Vector3 shipVel = UnitModelRenderer.VelocityOf(victim);
        Vector3 centre = rig.CentreWorld;
        float len = rig.WorldLength;

        var src = best.GetComponent<MeshRenderer>();
        Transform mt = best.transform;
        var mesh = best.sharedMesh;
        Vector3 axis = mt.InverseTransformDirection(bowW).normalized;
        Vector3 side = mt.InverseTransformDirection(starW).normalized;
        Vector3 cutAxis = (axis + side * Random.Range(-0.35f, 0.35f)).normalized;

        var verts = mesh.vertices;
        var norms = mesh.normals;
        var uvs = mesh.uv;
        bool hasN = norms != null && norms.Length == verts.Length;
        bool hasUv = uvs != null && uvs.Length == verts.Length;

        float lo = float.MaxValue, hi = float.MinValue;
        for (int i = 0; i < verts.Length; i++) { float d = Vector3.Dot(verts[i], cutAxis); if (d < lo) lo = d; if (d > hi) hi = d; }
        var cuts = new float[pieces - 1];
        for (int c = 0; c < cuts.Length; c++)
            cuts[c] = Mathf.Lerp(lo, hi, (c + 1f) / pieces + Random.Range(-0.08f, 0.08f));
        System.Array.Sort(cuts);

        int subs = mesh.subMeshCount;
        var subTris = new int[subs][];
        for (int s = 0; s < subs; s++) subTris[s] = mesh.GetTriangles(s);

        var map = new int[verts.Length];
        var pv = new List<Vector3>(); var pn = new List<Vector3>(); var pu = new List<Vector2>();
        var ptris = new List<int>[subs];
        for (int s = 0; s < subs; s++) ptris[s] = new List<int>();

        // Hide the hull now; it is removed with the unit right after this.
        foreach (var r in rig.HullRenderers) if (r != null) r.enabled = false;

        for (int piece = 0; piece < pieces; piece++)
        {
            for (int i = 0; i < map.Length; i++) map[i] = -1;
            pv.Clear(); pn.Clear(); pu.Clear();
            for (int s = 0; s < subs; s++) ptris[s].Clear();
            float cutLo = piece == 0 ? float.MinValue : cuts[piece - 1];
            float cutHi = piece == pieces - 1 ? float.MaxValue : cuts[piece];
            Vector3 sum = Vector3.zero;
            for (int s = 0; s < subs; s++)
            {
                var tr = subTris[s];
                for (int t = 0; t + 2 < tr.Length; t += 3)
                {
                    int a = tr[t], b = tr[t + 1], c = tr[t + 2];
                    float d = (Vector3.Dot(verts[a], cutAxis) + Vector3.Dot(verts[b], cutAxis) + Vector3.Dot(verts[c], cutAxis)) / 3f;
                    if (d < cutLo || d >= cutHi) continue;
                    ptris[s].Add(Remap(a, map, verts, norms, uvs, hasN, hasUv, pv, pn, pu));
                    ptris[s].Add(Remap(b, map, verts, norms, uvs, hasN, hasUv, pv, pn, pu));
                    ptris[s].Add(Remap(c, map, verts, norms, uvs, hasN, hasUv, pv, pn, pu));
                }
            }
            if (pv.Count < 3) continue;
            for (int i = 0; i < pv.Count; i++) sum += pv[i];
            Vector3 mid = sum / pv.Count;

            var cut = new Mesh { name = "WreckPiece" };
            cut.indexFormat = pv.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            cut.SetVertices(pv);
            if (hasN) cut.SetNormals(pn);
            if (hasUv) cut.SetUVs(0, pu);
            cut.subMeshCount = subs;
            for (int s = 0; s < subs; s++) cut.SetTriangles(ptris[s], s, false);
            cut.RecalculateBounds();
            if (!hasN) cut.RecalculateNormals();

            var p = w.Rent(cut, src, mt.position, mt.rotation, mt.lossyScale);
            p.owned = cut;
            p.wreck = true;
            p.vfx = vfx;
            p.life = Random.Range(10f, 14f);
            // The cut face: the end of the piece toward its neighbour.
            float face = piece == 0 ? cutHi : cutLo;
            if (piece == 0 && pieces == 1) face = (lo + hi) * 0.5f;
            p.burnLocal = mid + cutAxis * (face - Vector3.Dot(mid, cutAxis));
            Vector3 pieceWorld = mt.TransformPoint(mid);
            Vector3 outward = pieceWorld - centre;
            outward = outward.sqrMagnitude > 1e-8f ? outward.normalized : Random.onUnitSphere;
            p.vel = shipVel * 0.8f + outward * len * Random.Range(0.08f, 0.2f) + Random.insideUnitSphere * len * 0.04f;
            p.spin = Random.onUnitSphere * Random.Range(6f, 24f);
            p.size = len / pieces;
            p.fxT = Random.Range(0f, 0.15f);
            p.blasts = Random.Range(1, 3);
            p.blastAt = Random.Range(0.4f, 2.5f);
        }

        // The turrets and dishes go flying as well.
        var partRig = rig.GetComponent<ShipPartRig>();
        if (partRig != null)
            for (int i = 0; i < partRig.Count; i++)
            {
                var rr = partRig.rend[i];
                if (rr == null || !rr.enabled) continue;
                if (partRig.parent[i] >= 0 && Random.value < 0.5f) continue;   // some barrels stay with their head
                var f = rr.GetComponent<MeshFilter>();
                if (f == null) continue;
                Vector3 outward = (rr.transform.position - centre);
                outward = outward.sqrMagnitude > 1e-8f ? outward.normalized : Random.onUnitSphere;
                Fling(f.sharedMesh, rr, rr.transform.position, rr.transform.rotation, rr.transform.lossyScale,
                      shipVel + outward * len * Random.Range(0.3f, 0.7f), Random.onUnitSphere * Random.Range(90f, 300f), Random.Range(4f, 8f), vfx);
                rr.enabled = false;
            }

        CombatAudio.Groan(centre, size);
        return true;
    }

    static int Remap(int i, int[] map, Vector3[] v, Vector3[] n, Vector2[] uv, bool hasN, bool hasUv,
                     List<Vector3> pv, List<Vector3> pn, List<Vector2> pu)
    {
        if (map[i] >= 0) return map[i];
        map[i] = pv.Count;
        pv.Add(v[i]);
        if (hasN) pn.Add(n[i]);
        if (hasUv) pu.Add(uv[i]);
        return map[i];
    }

    /// A small jagged plate, unit size, made once.
    static Mesh PlateMesh()
    {
        if (plate != null) return plate;
        plate = new Mesh { name = "HullPlate" };
        var v = new[]
        {
            new Vector3(-0.5f, 0f, -0.4f), new Vector3(0.1f, 0f, -0.55f), new Vector3(0.55f, 0f, -0.1f),
            new Vector3(0.35f, 0f, 0.5f), new Vector3(-0.2f, 0f, 0.45f), new Vector3(-0.55f, 0f, 0.05f),
            new Vector3(-0.5f, -0.08f, -0.4f), new Vector3(0.1f, -0.08f, -0.55f), new Vector3(0.55f, -0.08f, -0.1f),
            new Vector3(0.35f, -0.08f, 0.5f), new Vector3(-0.2f, -0.08f, 0.45f), new Vector3(-0.55f, -0.08f, 0.05f),
        };
        var t = new List<int>();
        for (int i = 1; i < 5; i++) { t.Add(0); t.Add(i + 1); t.Add(i); }
        for (int i = 1; i < 5; i++) { t.Add(6); t.Add(6 + i); t.Add(6 + i + 1); }
        for (int i = 0; i < 6; i++)
        {
            int a = i, b = (i + 1) % 6;
            t.Add(a); t.Add(b); t.Add(6 + b);
            t.Add(a); t.Add(6 + b); t.Add(6 + a);
        }
        plate.vertices = v;
        plate.triangles = t.ToArray();
        plate.RecalculateNormals();
        plate.RecalculateBounds();
        plate.hideFlags = HideFlags.DontSave;
        return plate;
    }

    // ============================================================================================
    // THE FRAME
    // ============================================================================================
    void Update()
    {
        // Animation, not simulation: frame time, capped at twice real time like the explosions.
        float dt = Mathf.Min(Time.deltaTime, Time.unscaledDeltaTime * 2f);
        if (dt <= 0f || live.Count == 0) return;
        var er = ExplosionRenderer.Instance;
        bool sys = FxKit.SystemView;

        for (int i = live.Count - 1; i >= 0; i--)
        {
            var p = live[i];
            p.age += dt;
            if (p.go == null || p.age >= p.life || !sys)
            {
                Retire(p); live.RemoveAt(i);
                continue;
            }
            var tr = p.go.transform;
            tr.position += p.vel * dt;
            p.vel *= Mathf.Exp(-0.05f * dt);
            tr.rotation = Quaternion.Euler(p.spin * dt) * tr.rotation;

            // Shrink into the dark at the end (Cryithn: burst into crystal instead).
            float left = p.life - p.age;
            if (left < 1.5f)
            {
                float k = Mathf.Clamp01(left / 1.5f);
                if (p.wreck && p.vfx != null && p.vfx.damageStyle == RaceDamage.Shatter && er != null && left + dt >= 1.5f)
                    er.Shards(tr.position, Random.onUnitSphere, p.vfx.damageColour, 16, p.size * 0.12f, p.size * 2f);
                if (p.wreck && p.vfx != null && p.vfx.damageStyle == RaceDamage.Shatter) k = k * k * k;
                tr.localScale = p.baseScale * k;
            }

            if (er == null) continue;
            p.fxT -= dt;
            if (p.fxT <= 0f)
            {
                p.fxT = p.wreck ? Random.Range(0.08f, 0.18f) : Random.Range(0.12f, 0.25f);
                float burn = 1f - Mathf.Clamp01(p.age / (p.life * 0.8f));
                Vector3 at = p.wreck ? tr.TransformPoint(p.burnLocal) : tr.position;
                var style = p.vfx != null ? p.vfx.damageStyle : RaceDamage.Burn;
                Color dc = p.vfx != null ? p.vfx.damageColour : new Color(1f, 0.5f, 0.15f);
                Color sc = p.vfx != null ? p.vfx.damageSmoke : new Color(0.22f, 0.21f, 0.2f);
                float s = Mathf.Max(0.02f, p.size * (p.wreck ? 0.25f : 0.5f));
                if (style == RaceDamage.Shatter) { if (Random.value < 0.4f) er.Glint(at, dc, s * 0.6f, 0.3f); }
                else
                {
                    if (burn > 0.05f) er.Smoke(at, s * (0.6f + burn), sc, 0.35f + 0.25f * burn, 1.4f);
                    if (p.wreck && burn > 0.2f && Random.value < CombatFx.Extras)
                        er.Ember(at, Random.insideUnitSphere * s * 2f, style == RaceDamage.Vapour ? new Color(0.6f, 0.95f, 1f) : dc, s * 0.25f, 0.6f);
                }
            }

            if (p.wreck && p.blasts > 0 && p.age >= p.blastAt)
            {
                p.blasts--;
                p.blastAt = p.age + Random.Range(0.6f, 2f);
                Vector3 at = tr.TransformPoint(p.burnLocal) + Random.insideUnitSphere * p.size * 0.2f;
                if (p.vfx != null && p.vfx.damageStyle == RaceDamage.Shatter) er.Shards(at, Random.onUnitSphere, p.vfx.damageColour, 8, p.size * 0.1f, p.size * 1.5f);
                else er.Secondary(at, Mathf.Clamp(p.size * 1.6f, 0.25f, 2.5f));
                var a = SimpleAudio.Instance;
                if (a != null) a.PlayImpact(at, 60f);
            }
        }
    }

    /// Scene unload / quit: the cut meshes are ours and are not scene objects, so free them here.
    void OnDestroy()
    {
        for (int i = 0; i < live.Count; i++) if (live[i].owned != null) Destroy(live[i].owned);
        live.Clear();
        if (instance == this) instance = null;
    }

    /// Drop everything (new game / load / galaxy reset).
    public static void ClearAll()
    {
        if (instance == null) return;
        for (int i = instance.live.Count - 1; i >= 0; i--) instance.Retire(instance.live[i]);
        instance.live.Clear();
    }
}

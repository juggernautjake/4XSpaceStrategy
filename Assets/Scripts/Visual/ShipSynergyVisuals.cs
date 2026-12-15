using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP SYNERGY VISUALS (2026-12-14) — the cues that show blocks working together
//
// Two places draw ShipSynergy's report, both from the same little mesh kit (SynergyMeshKit): soft glowing
// ARCS (two crossed ribbons per segment, bowed up over the hull so they are not buried in it) and small
// MARKERS (a "+" lying on a cell with a short upright), on the shared additive FX material (FxKit) with
// the colour in the vertex colours. One mesh, one renderer, one draw call per hull.
//
//   * THE DESIGNER'S 3D BUILD VIEW (ShipDesignerWindow.Synergy.cs): every link and marker of the report —
//     green for a generic bonus, the race's glow colour for a race rule, red-orange for a warning (an
//     exposed reactor, warheads against a reactor, a buried sensor). Rebuilt with the stats (each edit).
//   * THE SHIP IN GAME (ShipSynergyVisuals.Attach, from UnitModelRenderer.Build): POWER CONDUITS from the
//     nearest reactor core to each gun the report says is wired to a reactor (Reactor feed, Heat vents,
//     Charged spinal), from reactor to shield emitters (Shield tap), a SHIELD WEB between emitters (Shield
//     lattice, Root network), and a BROOD LINE between hangar doors (Brood cluster) — all at the generated
//     model's own anchors (ShipGenOut: gunP + gunGroup, reactorP, shieldP, hangarP), in the race's colours
//     (RacePalette emissive / accent, RaceVfx shield colour). Built ONCE with the model; ShipSynergyGlow only
//     breathes the brightness (a shared property block, no allocation) and hides the mesh when the hull is
//     under ~40 px on screen. Generated hulls only (class art has no anchors); designs only (catalogue ships
//     have no layout to show).
// ============================================================================================
public static class SynergyMeshKit
{
    public sealed class Buffers
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<Color32> c = new List<Color32>();
        public readonly List<int> t = new List<int>();
        public void Clear() { v.Clear(); uv.Clear(); c.Clear(); t.Clear(); }
    }

    /// A ribbon quad from p0 to p1, `half` = half its width (across V of FxKit.BeamTex: soft edges).
    static void Quad(Buffers b, Vector3 p0, Vector3 p1, Vector3 half, Color32 col)
    {
        int i = b.v.Count;
        b.v.Add(p0 - half); b.v.Add(p0 + half); b.v.Add(p1 + half); b.v.Add(p1 - half);
        b.uv.Add(new Vector2(0f, 0f)); b.uv.Add(new Vector2(0f, 1f)); b.uv.Add(new Vector2(1f, 1f)); b.uv.Add(new Vector2(1f, 0f));
        b.c.Add(col); b.c.Add(col); b.c.Add(col); b.c.Add(col);
        b.t.Add(i); b.t.Add(i + 1); b.t.Add(i + 2);
        b.t.Add(i); b.t.Add(i + 2); b.t.Add(i + 3);
    }

    /// One straight segment as two crossed ribbons, so it reads from any angle.
    static void Segment(Buffers b, Vector3 p0, Vector3 p1, Vector3 up, float width, Color32 col)
    {
        Vector3 dir = p1 - p0;
        if (dir.sqrMagnitude < 1e-8f) return;
        dir.Normalize();
        Vector3 s1 = Vector3.Cross(dir, up);
        if (s1.sqrMagnitude < 1e-6f) s1 = Vector3.Cross(dir, Vector3.right);
        s1.Normalize();
        Vector3 s2 = Vector3.Cross(dir, s1).normalized;
        Quad(b, p0, p1, s1 * (width * 0.5f), col);
        Quad(b, p0, p1, s2 * (width * 0.5f), col);
    }

    /// A glowing arc from a to z, bowed `lift` along `up` at its middle.
    public static void Arc(Buffers b, Vector3 a, Vector3 z, Vector3 up, float lift, float width, Color32 col, int segs = 4)
    {
        segs = Mathf.Clamp(segs, 1, 12);
        Vector3 prev = a;
        for (int i = 1; i <= segs; i++)
        {
            float t = i / (float)segs;
            Vector3 p = Vector3.Lerp(a, z, t) + up * (lift * 4f * t * (1f - t));
            Segment(b, prev, p, up, width, col);
            prev = p;
        }
    }

    /// A small "+" lying flat on a surface with normal `up`, and a short upright.
    public static void Marker(Buffers b, Vector3 centre, Vector3 up, float size, Color32 col)
    {
        Vector3 r = Vector3.Cross(up, Vector3.forward);
        if (r.sqrMagnitude < 1e-6f) r = Vector3.Cross(up, Vector3.right);
        r.Normalize();
        Vector3 f = Vector3.Cross(r, up).normalized;
        float h = size * 0.5f;
        Quad(b, centre - r * h, centre + r * h, f * (size * 0.16f), col);
        Quad(b, centre - f * h, centre + f * h, r * (size * 0.16f), col);
        Quad(b, centre, centre + up * (size * 0.55f), r * (size * 0.10f), col);
    }

    /// Fill `m` from the buffers (cleared when they are empty).
    public static void Apply(Mesh m, Buffers b)
    {
        if (m == null) return;
        m.Clear();
        if (b == null || b.v.Count == 0) return;
        m.indexFormat = b.v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        m.SetVertices(b.v);
        m.SetUVs(0, b.uv);
        m.SetColors(b.c);
        m.SetTriangles(b.t, 0);
        m.RecalculateBounds();
    }

    public static Color32 C(Color c, float a) => new Color32(
        (byte)Mathf.RoundToInt(Mathf.Clamp01(c.r) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(c.g) * 255f),
        (byte)Mathf.RoundToInt(Mathf.Clamp01(c.b) * 255f), (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
}

public static class ShipSynergyVisuals
{
    const int MaxPowerLinks = 12, MaxShieldLinks = 8, MaxHangarLinks = 6;

    /// Add the synergy conduits to a freshly built GENERATED model of a designed ship (UnitModelRenderer.Build,
    /// after the hull is sized, tinted and rigged, so none of those passes see this renderer). No-op otherwise.
    public static void Attach(GameObject model, Unit u)
    {
        if (model == null || u == null || !u.FromDesign) return;
        var gref = model.GetComponent<GeneratedShipRef>();
        var ship = gref != null ? gref.Ship : null;
        var hp = ship != null ? ship.hardpoints : null;
        if (hp == null || ship.hi == null) return;
        SynergyReport rep;
        try { rep = ShipSynergy.For(u); }
        catch (System.Exception e) { Debug.LogWarning("[ShipSynergy] visuals: " + e.Message); return; }
        if (rep == null || (rep.poweredGroups.Count == 0 && !rep.shieldPowered && !rep.shieldNetwork && !rep.hangarNetwork)) return;

        Bounds hb = ship.hi.bounds;
        float len = Mathf.Max(hb.size.x, Mathf.Max(hb.size.y, hb.size.z));
        if (len <= 1e-4f) return;
        float width = Mathf.Clamp(len * 0.012f, 0.04f, 0.30f);
        Vector3 up = Vector3.up;   // model space: +Y up (ShipPieceKit / ShipModelGen frames)

        var pal = RacePalette.For(rep.race);
        Color32 power = SynergyMeshKit.C(Color.Lerp(pal.emissive, Color.white, 0.15f), 0.60f);
        Color32 shield = SynergyMeshKit.C(RaceVfx.For(u).shieldColour, 0.45f);
        Color32 brood = SynergyMeshKit.C(Color.Lerp(pal.accent, pal.emissive, 0.5f), 0.50f);

        var buf = new SynergyMeshKit.Buffers();
        // Power conduits: reactor core -> each gun wired to a reactor.
        if (rep.poweredGroups.Count > 0 && hp.reactorP.Count > 0)
        {
            int n = 0;
            for (int i = 0; i < hp.gunP.Count && n < MaxPowerLinks; i++)
            {
                if (i >= hp.gunGroup.Count || !rep.poweredGroups.Contains(hp.gunGroup[i])) continue;
                Conduit(buf, Nearest(hp.reactorP, hp.gunP[i]), hp.gunP[i], up, width, power, len);
                n++;
            }
        }
        // Shield tap: reactor -> emitters.
        if (rep.shieldPowered && hp.reactorP.Count > 0)
            for (int i = 0; i < hp.shieldP.Count && i < MaxShieldLinks; i++)
                Conduit(buf, Nearest(hp.reactorP, hp.shieldP[i]), hp.shieldP[i], up, width * 0.8f, shield, len);
        // Shield web: emitter to emitter, bow to stern (lattice / root network).
        if (rep.shieldNetwork && hp.shieldP.Count >= 2)
            Chain(buf, hp.shieldP, MaxShieldLinks, up, width * 0.7f, shield, len);
        // Brood line: hangar door to hangar door (Aquarii brood cluster).
        if (rep.hangarNetwork && hp.hangarP.Count >= 2)
            Chain(buf, hp.hangarP, MaxHangarLinks, up, width * 0.8f, brood, len);
        if (buf.v.Count == 0) return;

        var root = new GameObject("SynergyConduits");
        root.transform.SetParent(model.transform, false);
        var meshGo = new GameObject("Mesh");
        meshGo.transform.SetParent(root.transform, false);
        var mesh = new Mesh { name = "SynergyConduits" };
        SynergyMeshKit.Apply(mesh, buf);
        meshGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = meshGo.AddComponent<MeshRenderer>();
        mr.sharedMaterial = FxKit.SharedAdditive(FxKit.BeamTex());
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        root.AddComponent<ShipSynergyGlow>().Init(mr, mesh, len, u.id);
    }

    static Vector3 Nearest(List<Vector3> pts, Vector3 to)
    {
        Vector3 best = pts[0]; float bd = float.MaxValue;
        for (int i = 0; i < pts.Count; i++)
        {
            float d = (pts[i] - to).sqrMagnitude;
            if (d < bd) { bd = d; best = pts[i]; }
        }
        return best;
    }

    static void Conduit(SynergyMeshKit.Buffers b, Vector3 a, Vector3 z, Vector3 up, float width, Color32 col, float len)
    {
        float d = Vector3.Distance(a, z);
        if (d < 1e-3f) return;
        // Bowed up over the plating so the line reads on the hull rather than vanishing inside it.
        SynergyMeshKit.Arc(b, a, z, up, Mathf.Min(len * 0.12f, 0.25f * d + width), width, col, d > len * 0.3f ? 8 : 5);
    }

    static void Chain(SynergyMeshKit.Buffers b, List<Vector3> pts, int max, Vector3 up, float width, Color32 col, float len)
    {
        var sorted = new List<Vector3>(pts);
        sorted.Sort((p, q) => p.z.CompareTo(q.z));   // model +Z = bow
        for (int i = 1; i < sorted.Count && i <= max; i++) Conduit(b, sorted[i - 1], sorted[i], up, width, col, len);
    }
}

/// Breathes a ship's synergy conduits and hides them when the hull is too small on screen to read them.
/// No per-frame allocation: FxKit.SetColour reuses one property block.
public sealed class ShipSynergyGlow : MonoBehaviour
{
    MeshRenderer mr;
    Mesh mesh;
    float hullLen, phase;
    int check;
    const float MinPixels = 40f;

    public void Init(MeshRenderer renderer, Mesh owned, float modelLength, int seed)
    {
        mr = renderer; mesh = owned; hullLen = modelLength;
        phase = (Mathf.Abs(seed * 7919) % 628) * 0.01f;
        check = 0;
    }

    void Update()
    {
        if (mr == null) return;
        if (--check <= 0)
        {
            check = 20;   // the size test a few times a second is plenty
            float wpp = FxKit.WorldPerPixel(transform.position);
            float px = hullLen * transform.lossyScale.x / Mathf.Max(1e-6f, wpp);
            bool show = px >= MinPixels;
            if (mr.gameObject.activeSelf != show) mr.gameObject.SetActive(show);
        }
        if (!mr.gameObject.activeSelf || !mr.isVisible) return;
        float k = 0.62f + 0.38f * (0.5f + 0.5f * Mathf.Sin(Time.time * 2.1f + phase));
        FxKit.SetColour(mr, new Color(k, k, k, 1f));
    }

    void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        mesh = null;
    }
}

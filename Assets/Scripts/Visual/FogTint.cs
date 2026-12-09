using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// THE FOG TINT (2026-12-08 outline §6, "Fog of War")
//
// "Dark gray tint outside current sensor range. Previously viewed areas receive a lighter gray tint."
//
// One flat translucent disc per star system, the size of its detection circle, laid just above the
// system plane:
//   - in sensor range (a player ship's sensors reach the system, or the player owns a world in it): no tint
//   - seen before but out of range now (SystemPresence.Known):                                     light grey
//   - never seen:                                                                                   dark grey
// The existing system fog (Visibility / SystemFog) still decides what is DRAWN inside an unexplored
// system; this adds the readable "where can I see right now" layer the outline asks for on top of it.
// Polled twice a second; Dev Mode clears it.
//
// SENSOR RANGE: SensorRangeMult = the Sensors techs (TechEffects.SensorRangeMult, +20% each) x the Deep
// Space Array (CoreBuildings.SensorMult). VisibilityService.PlayerSensorsSee multiplies every ship's
// sensor reach by it, so researching sensors really does push back the fog.
//
// The last-seen picture of rival ships outside sensor reach is FogGhosts' job (a frozen marker per ship).
// ============================================================================================
public class FogTint : MonoBehaviour
{
    public static FogTint Instance;
    public static bool Enabled = true;
    /// Dev Mode normally clears the tint (it sees everything); the sandbox can keep it on for testing.
    public static bool ForceInDev = false;

    public static float SensorRangeMult => TechEffects.SensorRangeMult * CoreBuildings.SensorMult;

    static readonly Color DarkFog = new Color(0.10f, 0.11f, 0.13f, 0.42f);
    static readonly Color SeenFog = new Color(0.45f, 0.47f, 0.50f, 0.16f);

    class Disc { public GameObject go; public Material mat; public int state = -1; }
    readonly Dictionary<StarSystemData, Disc> discs = new Dictionary<StarSystemData, Disc>();
    float pollIn;
    Mesh discMesh;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("FogTint");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<FogTint>();
    }

    void Update()
    {
        pollIn -= Time.unscaledDeltaTime;
        if (pollIn > 0f) return;
        pollIn = 0.5f;

        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null) { Clear(); return; }

        // Systems that left the galaxy (new game, deletion) lose their discs.
        List<StarSystemData> gone = null;
        // (A disc whose GameObject died is dropped too — GalaxyTrash rebuilds pivots in one frame.)
        foreach (var kv in discs)
            if (!g.systems.Contains(kv.Key) || kv.Key.pivot == null || kv.Value.go == null)
                (gone ??= new List<StarSystemData>()).Add(kv.Key);
        if (gone != null) foreach (var s in gone) { Kill(discs[s]); discs.Remove(s); }

        bool off = !Enabled || (GameMode.DevMode && !ForceInDev) || (GameManager.Instance != null && GameManager.Instance.IsGenerating);
        foreach (var sys in g.systems)
        {
            if (sys == null || sys.pivot == null) continue;
            int state = off ? 0 : StateOf(sys);
            if (!discs.TryGetValue(sys, out var d)) { d = MakeDisc(sys); discs[sys] = d; }
            // Follow the system (discs live under this object, not the pivot, so galaxy zoom keeps them).
            d.go.transform.position = sys.pivot.position + Vector3.up * 0.05f;
            if (d.state == state) continue;
            d.state = state;
            d.go.SetActive(state != 0);
            if (state == 1) SpaceMaterials.ApplyColor(d.mat, SeenFog);
            else if (state == 2) SpaceMaterials.ApplyColor(d.mat, DarkFog);
        }
    }

    /// 0 = in sensor range, 1 = seen before, 2 = never seen.
    static int StateOf(StarSystemData sys)
    {
        foreach (var b in sys.AllBodies())
            if (b != null && b.owner == FactionManager.Player) return 0;
        if (VisibilityService.PlayerSensorsSee(sys.pivot.position)) return 0;
        return SystemPresence.Known(sys) ? 1 : 2;
    }

    Disc MakeDisc(StarSystemData sys)
    {
        if (discMesh == null) discMesh = BuildDiscMesh(48);
        // Parented to THIS object, not the system's pivot: GalaxyLOD switches the systems' parent off above
        // system zoom, and the galaxy view is exactly where the fog matters most.
        var go = new GameObject("FogTint_" + sys.name);
        go.transform.SetParent(transform, false);
        go.transform.position = sys.pivot.position + Vector3.up * 0.05f;
        float r = Mathf.Max(4f, SystemPresence.DetectionRadius(sys));
        go.transform.localScale = new Vector3(r, 1f, r);
        go.AddComponent<MeshFilter>().sharedMesh = discMesh;
        var mr = go.AddComponent<MeshRenderer>();
        var mat = SpaceMaterials.Unlit(DarkFog, fadeable: true);
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        go.SetActive(false);
        return new Disc { go = go, mat = mat };
    }

    static Mesh BuildDiscMesh(int segments)
    {
        var m = new Mesh { name = "FogDisc" };
        var v = new Vector3[segments + 1];
        var tris = new int[segments * 3];
        v[0] = Vector3.zero;
        for (int i = 0; i < segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            v[i + 1] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            // Wound to face UP (+Y) as seen from the camera above the plane.
            tris[i * 3] = 0; tris[i * 3 + 1] = (i + 1) % segments + 1; tris[i * 3 + 2] = i + 1;
        }
        m.vertices = v; m.triangles = tris;
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    void Clear()
    {
        foreach (var kv in discs) Kill(kv.Value);
        discs.Clear();
    }

    static void Kill(Disc d)
    {
        if (d.go != null) Destroy(d.go);
        if (d.mat != null) Destroy(d.mat);   // SpaceMaterials.Unlit makes a new material; free it with the disc
    }
}

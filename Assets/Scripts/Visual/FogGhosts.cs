using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FOG GHOSTS (2026-12-09, outline §6: "previously viewed areas ... freeze visually until viewed again")
//
// When a foreign ship the player could see slips out of sight (VisibilityService.SensedNow turns false),
// a dim marker in its owner's colour is left FROZEN where it was last seen. It stays there — even if the
// real ship has long since moved on — until the player's sensors cover that spot again, at which point
// the ghost is cleared (and the real ship, if it is still there, is drawn as normal).
// Ghosts are a picture, not a simulation: they are not saved, not clickable, and Dev Mode clears them.
// ============================================================================================
public class FogGhosts : MonoBehaviour
{
    public static FogGhosts Instance;

    class Ghost { public GameObject go; public Material mat; public Vector3 at; }

    readonly Dictionary<Unit, Ghost> ghosts = new Dictionary<Unit, Ghost>();
    readonly Dictionary<Unit, bool> seen = new Dictionary<Unit, bool>();
    float pollIn;
    Mesh mesh;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("FogGhosts");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<FogGhosts>();
    }

    void Update()
    {
        pollIn -= Time.unscaledDeltaTime;
        if (pollIn > 0f) return;
        pollIn = 0.4f;

        var um = UnitManager.Instance;
        if (um == null || GameMode.DevMode || (GameManager.Instance != null && GameManager.Instance.IsGenerating))
        {
            ClearAll();
            return;
        }

        var alive = new HashSet<Unit>();
        foreach (var u in um.Units)
        {
            if (u == null || u.owner == FactionManager.Player) continue;
            alive.Add(u);
            bool now = VisibilityService.SensedNow(u) && !VisibilityService.Unexplored(u.location);
            seen.TryGetValue(u, out bool before);
            if (before && !now && !u.IsDestroyed && !ghosts.ContainsKey(u))
                ghosts[u] = Make(u, um.UnitPos(u));
            seen[u] = now;
        }

        // Clear ghosts whose spot is in view again, or whose ship no longer exists.
        List<Unit> drop = null;
        foreach (var kv in ghosts)
            if (!alive.Contains(kv.Key) || VisibilityService.PlayerSensorsSee(kv.Value.at) || seen.TryGetValue(kv.Key, out bool s) && s)
                (drop ??= new List<Unit>()).Add(kv.Key);
        if (drop != null) foreach (var u in drop) { Kill(ghosts[u]); ghosts.Remove(u); }

        List<Unit> gone = null;
        foreach (var kv in seen) if (!alive.Contains(kv.Key)) (gone ??= new List<Unit>()).Add(kv.Key);
        if (gone != null) foreach (var u in gone) seen.Remove(u);
    }

    Ghost Make(Unit u, Vector3 at)
    {
        if (mesh == null) mesh = BuildDiamond();
        var go = new GameObject("FogGhost_" + u.id);
        go.transform.SetParent(transform, false);
        go.transform.position = at + Vector3.up * 0.1f;
        go.transform.localScale = Vector3.one * 0.6f;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        var c = FactionManager.OwnerColor(u.owner);
        var mat = SpaceMaterials.Unlit(new Color(c.r * 0.6f + 0.2f, c.g * 0.6f + 0.2f, c.b * 0.6f + 0.2f, 0.45f), fadeable: true);
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return new Ghost { go = go, mat = mat, at = at };
    }

    static Mesh BuildDiamond()
    {
        var m = new Mesh { name = "FogGhost" };
        m.vertices = new[] { new Vector3(0, 0, 1), new Vector3(1, 0, 0), new Vector3(0, 0, -1), new Vector3(-1, 0, 0), new Vector3(0, 0.6f, 0) };
        m.triangles = new[] { 0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4, 0, 3, 2, 0, 2, 1 };
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    static void Kill(Ghost g)
    {
        if (g == null) return;
        if (g.go != null) Destroy(g.go);
        if (g.mat != null) Destroy(g.mat);
    }

    /// Sandbox: forget every ghost now.
    public static void Clear() { if (Instance != null) Instance.ClearAll(); }

    void ClearAll()
    {
        foreach (var kv in ghosts) Kill(kv.Value);
        ghosts.Clear();
        seen.Clear();
    }
}

using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP HARDPOINTS — where each hull's engines and guns really are
//
// Baked offline from the .glb geometry by tools/bake-ship-hardpoints.mjs into
// Resources/SpaceAssets/Ships/ship-hardpoints.json, because finding a drive bell means reading the
// emission texture and clustering the stern's triangles, which is no job for a frame budget.
//
// THE FRAME: positions are in UNITY MESH SPACE — glTF with X negated, exactly as glTFast imports it.
// The generated hulls are a single node at identity, so that is also the local frame of the
// instantiated model's root, and a point from this file can be used as a child's localPosition as-is.
//
// STALENESS: each entry records the ship-meshes.txt rotation it was baked under. A nozzle is "the
// rear-most cluster" only for the rotation that decides which end is the rear, so if the manifest line
// has changed since the bake (an F10 edit, a re-rolled hull) the entry is refused and ShipLights falls
// back to the hull's bounds. A wrong plume on the nose is much worse than a generic one at the stern.
// ============================================================================================
public static class ShipHardpoints
{
    public const string Path = "SpaceAssets/Ships/ship-hardpoints";

    [System.Serializable] public class Nozzle { public float[] p; public float r; public float glow; }
    /// `group`: the design system the gun belongs to (generated hulls only; baked entries leave it 0 and
    /// ShipLights ignores it for them).
    /// `turret`: generated hulls only — 1 + the ShipPartRig part index of the moving barrel this gun's
    /// muzzle rides on (ShipParts.cs), 0 for a fixed mount (and for every baked entry).
    [System.Serializable] public class Gun { public float[] p; public float[] d; public int group; public int turret; }

    [System.Serializable]
    public class Entry
    {
        public string name;
        public float[] rot;
        public bool station;
        public float[] boundsCenter, boundsSize;
        public Nozzle[] nozzles;
        public Gun[] guns;
    }

    [System.Serializable] class HardpointFile { public string frame; public Entry[] entries; }

    static Dictionary<string, Entry> byName;

    // ---- generated hulls (ShipModelGen): registered at build, keyed by the cache key "gen:…" ----
    static readonly Dictionary<string, Entry> generated = new Dictionary<string, Entry>();
    public const string GeneratedPrefix = "gen:";
    const int MaxGeneratedGuns = 16;   // ShipLights keeps at most 16 gun points

    public static bool IsGenerated(string meshPath) => meshPath != null && meshPath.StartsWith(GeneratedPrefix, System.StringComparison.Ordinal);

    /// Register a generated hull's nozzles and guns (mesh space = the model root's local space). More
    /// than 16 guns are thinned round-robin across their groups, so every battery keeps a muzzle.
    public static void Register(string key, ShipGenOut o)
    {
        if (string.IsNullOrEmpty(key) || o == null) return;
        var e = new Entry { name = key, rot = new float[] { 0f, 0f, 0f } };
        e.nozzles = new Nozzle[o.nozzleP.Count];
        for (int i = 0; i < e.nozzles.Length; i++)
            e.nozzles[i] = new Nozzle { p = A(o.nozzleP[i]), r = o.nozzleR[i], glow = o.nozzleGlow[i] };

        var pick = new List<int>();
        if (o.gunP.Count <= MaxGeneratedGuns) for (int i = 0; i < o.gunP.Count; i++) pick.Add(i);
        else
        {
            var groups = new List<int>();
            foreach (int g in o.gunGroup) if (!groups.Contains(g)) groups.Add(g);
            var cursor = new int[groups.Count];
            bool any = true;
            while (pick.Count < MaxGeneratedGuns && any)
            {
                any = false;
                for (int gi = 0; gi < groups.Count && pick.Count < MaxGeneratedGuns; gi++)
                {
                    for (int j = cursor[gi]; j < o.gunP.Count; j++)
                    {
                        if (o.gunGroup[j] != groups[gi]) continue;
                        pick.Add(j); cursor[gi] = j + 1; any = true;
                        break;
                    }
                }
            }
        }
        e.guns = new Gun[pick.Count];
        for (int i = 0; i < pick.Count; i++)
            e.guns[i] = new Gun
            {
                p = A(o.gunP[pick[i]]), d = A(o.gunD[pick[i]]), group = o.gunGroup[pick[i]],
                turret = pick[i] < o.gunPart.Count && o.gunPart[pick[i]] >= 0 ? o.gunPart[pick[i]] + 1 : 0,
            };
        generated[key] = e;
    }

    public static void Unregister(string key)
    {
        if (!string.IsNullOrEmpty(key)) generated.Remove(key);
    }

    static float[] A(Vector3 v) => new[] { v.x, v.y, v.z };

    public static void Reload()
    {
        byName = new Dictionary<string, Entry>(System.StringComparer.OrdinalIgnoreCase);
        var asset = Resources.Load<TextAsset>(Path);
        if (asset == null) return;
        try
        {
            var f = JsonUtility.FromJson<HardpointFile>(asset.text);
            if (f?.entries != null)
                foreach (var e in f.entries)
                    if (e != null && !string.IsNullOrEmpty(e.name)) byName[e.name] = e;
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[ShipHardpoints] Could not read Resources/{Path}.json ({ex.Message}). Hulls fall back to their bounds.");
        }
        Resources.UnloadAsset(asset);
    }

    /// The baked points for this mesh, if they were baked under the rotation the hull is using now.
    public static Entry For(string meshPath, Quaternion modelRotation)
    {
        if (string.IsNullOrEmpty(meshPath)) return null;
        // A generated hull is built bow +Z with identity rotation, so its points are never stale.
        if (IsGenerated(meshPath)) return generated.TryGetValue(meshPath, out var ge) ? ge : null;
        if (byName == null) Reload();
        if (!byName.TryGetValue(ShipMeshManifest.LeafName(meshPath), out var e) || e == null) return null;
        if (e.rot == null || e.rot.Length < 3) return null;
        var baked = Quaternion.Euler(e.rot[0], e.rot[1], e.rot[2]);
        return Quaternion.Angle(baked, modelRotation) < 1f ? e : null;
    }

    public static Vector3 V(float[] a) => a != null && a.Length >= 3 ? new Vector3(a[0], a[1], a[2]) : Vector3.zero;
}

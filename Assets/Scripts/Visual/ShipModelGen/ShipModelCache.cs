using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP MODEL CACHE — one set of generated meshes per (layout, civ, rules version), shared by every ship
// flying that layout (§7.5). Nothing is saved: the cache lives for the session.
//
// Key: "gen:" + Fnv64Hex(layout) + ":" + civ + ":" + ShipModelGen.RulesVersion. The key doubles as the
// "mesh path" ShipLights hands ShipHardpoints, which keeps the generated nozzles and guns in a
// dictionary of its own (Register / Unregister).
//
// Reference counting: Instantiate adds a GeneratedShipRef to the model root; its OnDestroy releases.
// Unreferenced entries stay (a rebuild of the same layout costs nothing) until the cache holds more
// than MaxEntries, then the least recently used unreferenced ones are evicted: their three Meshes are
// destroyed and their hardpoints unregistered. Materials are the civ's shared base set
// (ShipModelGen.BaseMaterials) plus HullMaterials' tinted copies, never per entry, so nothing leaks.
// ============================================================================================
public sealed class GeneratedShip
{
    public string Key;
    public Mesh hi, mid, lo;
    /// The moving parts (turret heads/barrels, dishes, hangar doors — ShipParts.cs); `hi` is then the
    /// hull without them. Null when the layout has none.
    public Mesh[] parts;
    public List<GenPartOut> partData;
    public ShipGenOut hardpoints;
    public int civ, tiles, refs;
    public string hull;
    public long lastUse;
}

public static class ShipModelCache
{
    const int MaxEntries = 48;
    static readonly Dictionary<string, GeneratedShip> map = new Dictionary<string, GeneratedShip>();
    static long clock;

    // 2026-12-14 designer pieces: ":p" when every design is drawn from its pieces (ShipPieceModel preference), so
    // toggling it never reuses a model built the other way. Lattice designs always use pieces (same key).
    public static string KeyFor(string layout, int civ) => "gen:" + ShipGenHash.Fnv64Hex(layout ?? "") + ":" + civ + ":" + ShipModelGen.RulesVersion + (ShipPieceModel.UsePiecesForAll ? ":p" : "");

    /// The generated model of this design for this civ (built now, synchronously, if it isn't cached).
    /// Null if the design is empty or generation failed — the caller falls back to the class art.
    public static GeneratedShip Acquire(ShipDesign d, string layout, int civ)
    {
        if (d == null) return null;
        if (string.IsNullOrEmpty(layout)) layout = d.LayoutSnapshot();
        string key = KeyFor(layout, civ);
        if (map.TryGetValue(key, out var hit) && hit != null && hit.hi != null)
        {
            hit.lastUse = ++clock;
            return hit;
        }

        ShipGenResult res;
        try { res = ShipModelGen.BuildFor(d, civ, layout); }
        catch (System.Exception e)
        {
            Debug.LogWarning("[ShipModelGen] Could not generate a model for " + (d.name ?? "a design") + " (" + e.Message + "). Using the class art.");
            return null;
        }
        if (res == null) return null;

        var g = new GeneratedShip
        {
            Key = key, civ = civ, tiles = res.tiles, hull = res.hull, hardpoints = res.hardpoints, lastUse = ++clock,
            hi = ShipModelGen.ToMesh(res.hiBody ?? res.hi, key + "_hi"),
            partData = res.hiBody != null ? res.parts : null,
            parts = res.hiBody != null ? ShipParts.ToMeshes(res.parts, key) : null,
            mid = ShipModelGen.ToMesh(res.mid, key),
            lo = ShipModelGen.ToMesh(res.lo, key + "_lo"),
        };
        ShipHardpoints.Register(key, res.hardpoints);
        map[key] = g;
        Trim(g);   // never the entry being handed out: it has no holder until Instantiate
        return g;
    }

    /// A model root under `parent` with the three LODs and the civ's base materials, counted as a holder.
    public static GameObject Instantiate(GeneratedShip g, Transform parent, string name)
    {
        if (g == null) return null;
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        ShipLOD.AttachMeshes(root, g.hi, g.mid, g.lo, ShipModelGen.BaseMaterials(g.civ));
        // Moving parts under LOD0 (ShipParts.Attach; ShipCombatFx animates them).
        if (g.parts != null) ShipParts.Attach(root, g.partData, g.parts, ShipModelGen.BaseMaterials(g.civ));
        root.AddComponent<GeneratedShipRef>().Hold(g);
        return root;
    }

    public static void Retain(GeneratedShip g) { if (g != null) { g.refs++; g.lastUse = ++clock; } }

    public static void Release(GeneratedShip g)
    {
        if (g == null) return;
        g.refs = Mathf.Max(0, g.refs - 1);
        Trim();
    }

    static readonly List<GeneratedShip> scratch = new List<GeneratedShip>();

    static void Trim(GeneratedShip keep = null)
    {
        if (map.Count <= MaxEntries) return;
        scratch.Clear();
        foreach (var kv in map) if (kv.Value != null && kv.Value.refs <= 0 && kv.Value != keep) scratch.Add(kv.Value);
        scratch.Sort((a, b) => a.lastUse.CompareTo(b.lastUse));
        for (int i = 0; i < scratch.Count && map.Count > MaxEntries; i++) Evict(scratch[i]);
        scratch.Clear();
    }

    static void Evict(GeneratedShip g)
    {
        map.Remove(g.Key);
        ShipHardpoints.Unregister(g.Key);
        if (g.hi != null) Object.Destroy(g.hi);
        if (g.mid != null) Object.Destroy(g.mid);
        if (g.lo != null) Object.Destroy(g.lo);
        if (g.parts != null)
            for (int i = 0; i < g.parts.Length; i++) if (g.parts[i] != null) Object.Destroy(g.parts[i]);
        g.hi = g.mid = g.lo = null;
        g.parts = null; g.partData = null;
    }

    /// Drop every unreferenced entry (e.g. after the rules or styles change).
    public static void Clear()
    {
        scratch.Clear();
        foreach (var kv in map) if (kv.Value != null && kv.Value.refs <= 0) scratch.Add(kv.Value);
        foreach (var g in scratch) Evict(g);
        scratch.Clear();
    }
}

/// Holds one reference on a cached generated model for as long as its model root exists.
public sealed class GeneratedShipRef : MonoBehaviour
{
    GeneratedShip ship;

    public GeneratedShip Ship => ship;

    public void Hold(GeneratedShip g)
    {
        ship = g;
        ShipModelCache.Retain(g);
    }

    void OnDestroy()
    {
        var g = ship;
        ship = null;
        ShipModelCache.Release(g);
    }
}

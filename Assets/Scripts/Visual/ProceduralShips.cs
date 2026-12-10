using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// PROCEDURAL SHIP LOOKS (2026-12-09, outline §8 "Ship Visuals / Models")
//
// "Either assign currently existing ship models to these hull types and roles, or generate ship looks
// procedurally from the shape and component layout created in the ship designer. Decide before heavy art
// production; test both in sandbox/creative mode."
//
// Both now exist. By default a designed ship is drawn with its hull's existing model (DesignBalance hull
// `modelType`). With the Sandbox's "Ship looks" switched to Procedural, every ship built from a design is
// drawn from its design instead: one block per grid cell, bow along +Z, the grid's columns running stern to
// bow and its rows port to starboard, each block coloured by what it carries (weapons red, armour steel,
// shields blue, power yellow, drives orange with a glow at the stern…) and armour cells slightly taller,
// so a heavily armoured hull reads as a slab and a gun-lined one bristles. UnitModelRenderer scales it to
// the class size like any model, gives it running lights and a pick box, and rebuilds every ship when the
// switch flips.
// ============================================================================================
public static class ProceduralShips
{
    public static bool Enabled;
    static readonly Dictionary<ComponentKind, Material> mats = new Dictionary<ComponentKind, Material>();
    static Material hullMat;

    public static void SetEnabled(bool on)
    {
        if (Enabled == on) return;
        Enabled = on;
        var r = UnitModelRenderer.Instance;
        if (r != null) r.RebuildAll();
    }

    static Color KindColour(ComponentKind k)
    {
        switch (k)
        {
            case ComponentKind.Weapon: return new Color(0.85f, 0.32f, 0.26f);
            case ComponentKind.PointDefense: return new Color(0.95f, 0.62f, 0.32f);
            case ComponentKind.Power: return new Color(0.95f, 0.85f, 0.35f);
            case ComponentKind.Thruster: return new Color(0.95f, 0.55f, 0.20f);
            case ComponentKind.Armor: return new Color(0.55f, 0.60f, 0.66f);
            case ComponentKind.Shield: return new Color(0.35f, 0.70f, 1.00f);
            case ComponentKind.Sensor: return new Color(0.40f, 0.85f, 0.95f);
            case ComponentKind.Command: return new Color(0.80f, 0.50f, 1.00f);
            default: return new Color(0.45f, 0.80f, 0.55f);
        }
    }

    static Material MatFor(ComponentKind k)
    {
        if (!mats.TryGetValue(k, out var m) || m == null) { m = SpaceMaterials.Unlit(KindColour(k)); mats[k] = m; }
        return m;
    }

    /// The ship's model, built from its design. Null when the design is gone (the caller uses the class model).
    public static GameObject Build(Unit u, Transform parent)
    {
        var d = u != null ? u.BuiltDesign : null;   // as built, not as the design reads today
        if (d == null) return null;
        if (hullMat == null) hullMat = SpaceMaterials.Unlit(new Color(0.22f, 0.25f, 0.30f));

        // Freeform designs (2026-12-09): the hull is the painted tiles, centred on their bounding box.
        if (!d.Bounds(out int bx0, out int by0, out int bx1, out int by1)) return null;
        float cx = (bx0 + bx1) * 0.5f, cy = (by0 + by1) * 0.5f;
        var root = new GameObject("Procedural_" + d.name);
        root.transform.SetParent(parent, false);

        // A keel plate under every painted tile — one block per run of a row, not per tile — so the hull
        // takes the design's own outline. Hull Frame tiles are this plate and nothing more.
        GameObject keel = null;
        var occupied = new HashSet<int>();
        foreach (var p in d.parts) occupied.Add(p.x * 1000 + p.y);
        for (int ry = by0; ry <= by1; ry++)
            for (int rx = bx0; rx <= bx1; rx++)
            {
                if (!occupied.Contains(rx * 1000 + ry)) continue;
                int run = rx;
                while (run + 1 <= bx1 && occupied.Contains((run + 1) * 1000 + ry)) run++;
                float midZ = (rx + run) * 0.5f - cx;
                keel = Block(root.transform, hullMat, new Vector3(ry - cy, -0.2f, midZ), new Vector3(1f, 0.3f, run - rx + 1));
                rx = run;
            }

        // Each system's facing, read once: a barrel points down its firing arc (2026-12-09).
        var facingOf = new Dictionary<int, int>();
        foreach (var sys in d.Systems()) facingOf[sys[0].group] = d.FacingOf(sys);

        foreach (var p in d.parts)
        {
            var c = ShipComponents.Get(p.id);
            if (c == null || c.id == ShipDesign.FrameId) continue;
            // Canvas x runs stern to bow -> +Z; canvas y runs across -> X.
            float z = p.x - cx;
            float x = p.y - cy;
            float height = c.kind == ComponentKind.Armor ? 0.9f : c.IsWeapon ? 0.6f : 0.7f;
            Block(root.transform, MatFor(c.kind), new Vector3(x, height * 0.5f, z), new Vector3(0.9f, height, 0.9f));
            // A system's PRIMARY tile is its turret or nozzle (the designer's rule): guns and point
            // defence get a barrel pointing down their firing arc (grid facing is clockwise from the bow,
            // and Euler about +Y turns +Z toward +X — starboard — the same way), drives a nozzle
            // pointing astern; the rest of a system is hull.
            if (!p.primary) continue;
            if (ShipDesign.HasArc(c))
            {
                float deg = facingOf.TryGetValue(p.group, out int fd) ? fd : 0f;
                Vector3 dir = Quaternion.Euler(0f, deg, 0f) * Vector3.forward;
                var barrel = Block(root.transform, MatFor(c.kind), new Vector3(x, height * 0.8f, z) + dir * 0.55f,
                                   new Vector3(0.2f, 0.2f, c.spinal ? 2.2f : c.IsWeapon ? 0.7f : 0.45f));
                barrel.transform.localRotation = Quaternion.Euler(0f, deg, 0f);
            }
            if (c.kind == ComponentKind.Thruster) Block(root.transform, MatFor(c.kind), new Vector3(x, 0.3f, z - 0.6f), new Vector3(0.5f, 0.5f, 0.4f));
        }
        if (keel == null) { Object.Destroy(root); return null; }
        return root;
    }

    static GameObject Block(Transform parent, Material mat, Vector3 at, Vector3 size)
    {
        var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var col = b.GetComponent<Collider>();
        if (col != null) Object.Destroy(col);   // the renderer adds one pick box for the whole ship
        b.transform.SetParent(parent, false);
        b.transform.localPosition = at;
        b.transform.localScale = size;
        b.GetComponent<Renderer>().sharedMaterial = mat;
        return b;
    }

    /// The model entry for a procedural ship: the class's size and motion, but no orientation correction
    /// (the blocks are built bow-forward), and resolved already.
    public static UnitModelLibrary.Entry EntryFrom(UnitModelLibrary.Entry classEntry)
        => new UnitModelLibrary.Entry
        {
            path = "procedural",
            size = classEntry.size,
            motion = classEntry.motion,
            spin = classEntry.spin,
            modelRotation = Quaternion.identity,
            oriented = true,
        };
}

using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SB REAL HULL — a strategic battle craft drawn as its Unit's OWN ship (2026-12-19)
//
// The arena's craft used to be the sandbox models by size class (SbModels: one Vanguard cruiser for every
// cruiser, destroyer and dreadnought). Now each craft wears the mesh the strategic map draws for its Unit:
//   * a designed ship: its design's generated model in its civ's style (ShipModelCache, the same cache and
//     key the map uses, so a fleet the map has already drawn costs nothing to build here);
//   * a catalogue ship: its civilization's class art (UnitModelLibrary.CivPath), else the class's shared mesh,
//     with the class art's LOD levels (ShipLOD) and the orientation the map resolved (ship-meshes.txt or the
//     bounds heuristic);
//   * the faction livery exactly as on the map: HullMaterials (owner tint, the player's CivLivery).
// Scaled so its longest side is the size class's hull length (a fighter 11 m, a frigate 180 m, a cruiser
// 420 m) and centred on the craft.
//
// GAMEPLAY IS UNCHANGED: the craft's hit spheres, subsystems (generators, turrets, engines, reactor) and
// flight stay the size class's layout (SbModels); only the view is replaced. Subsystems therefore have no
// drawn part on a real hull (their markers and the HUD still show them).
//
// ENGINES AND MUZZLES. Engine glows (SbFx reads SbShip.engines) sit on the hull's baked or generated
// nozzles (ShipHardpoints), else across the stern of its bounds. Gun mounts (where rounds and muzzle
// flashes leave) move to the hull's gun hardpoints: fixed forward guns to the forward-most ones, each turret
// to the nearest hardpoint on its side; with no hardpoints they are pulled onto the hull's bounding box. A
// mount moves a few metres at most against ranges of kilometres, so this is a look, not a balance change.
//
// FALLBACK: no mesh (no art, generation failed, an exception) leaves the SbModels view as it was.
// StrategicBattle.RealHulls = false turns the whole thing off.
// ============================================================================================
public static class SbRealHull
{
    const int MaxEngines = 6;

    /// Replace this craft's SbModels view with its Unit's own ship. False (and nothing changed) if there is none.
    public static bool Dress(SbWorld w, SbShip s, Unit u)
    {
        if (s == null || u == null || s.go == null || s.tr == null) return false;
        GameObject holder = null;
        try
        {
            holder = new GameObject("RealHull");
            holder.transform.SetParent(s.tr, false);
            var model = Build(u, holder.transform, out Quaternion modelRot, out string meshKey, out bool generated);
            if (model == null) { Object.Destroy(holder); return false; }

            // Measure in the craft's own frame: park the view at the identity for a moment.
            s.tr.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var mt = model.transform;
            var b0 = LocalBounds(model, s.tr);
            float largest = Mathf.Max(b0.size.x, Mathf.Max(b0.size.y, b0.size.z));
            if (largest <= 1e-4f) { Object.Destroy(holder); w.SyncView(s); return false; }
            mt.localScale *= s.spec.length / largest;
            var b1 = LocalBounds(model, s.tr);
            mt.localPosition -= b1.center;
            var hull = LocalBounds(model, s.tr);   // centred now

            // The livery, as the map paints it, then (class art only) the other two levels of detail.
            Color tint = FactionManager.OwnerColor(u.owner);
            int liveryCiv = u.owner != null && u.owner == FactionManager.Player ? SpeciesManager.CurrentIndex : -1;
            if (generated) HullMaterials.PrepareGenerated(model, tint, liveryCiv);
            else { HullMaterials.Prepare(model, tint, liveryCiv); ShipLOD.Attach(model, meshKey); }

            // Engines and muzzles from the hull's hardpoints (in the model root's frame).
            var hp = ShipHardpoints.For(meshKey, generated ? Quaternion.identity : modelRot);
            s.engines = Engines(hp, mt, s.tr, hull, s.Capital);
            Muzzles(s, hp, mt, s.tr, hull);

            // Swap the views: the sandbox model's sections and parts go, the real hull is the one section (a
            // dying capital tumbles it whole). Subsystems keep their spheres but have nothing drawn.
            for (int i = s.tr.childCount - 1; i >= 0; i--)
            {
                var c = s.tr.GetChild(i);
                if (c != holder.transform) Object.Destroy(c.gameObject);
            }
            foreach (var sub in s.subs) sub.view = null;
            s.sections = new[] { holder.transform };
            var rends = model.GetComponentsInChildren<Renderer>(true);
            foreach (var r in rends)
            {
                r.shadowCastingMode = s.Capital ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }
            s.rends = rends;
            SetLayer(holder, s.go.layer);
            s.realHull = true;
            w.SyncView(s);
            return true;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[StrategicBattle] {u.name}: could not draw its own hull ({e.Message}); using the battle model.");
            if (holder != null) Object.Destroy(holder);
            if (s.tr != null) w.SyncView(s);
            return false;
        }
    }

    /// The Unit's ship as the map draws it (generated design, else civ class art, else class art), under
    /// `parent`, oriented bow +Z. Null when it has none.
    static GameObject Build(Unit u, Transform parent, out Quaternion modelRot, out string meshKey, out bool generated)
    {
        modelRot = Quaternion.identity; meshKey = null; generated = false;
        var entry = UnitModelLibrary.For(u.type);
        int styleCiv = UnitModelLibrary.CivIndex(u);
        if (ShipModelGen.Generated && u.FromDesign)
        {
            var design = u.BuiltDesign;
            if (design != null && design.parts.Count > 0)
            {
                var gen = ShipModelCache.Acquire(design, string.IsNullOrEmpty(u.designLayout) ? null : u.designLayout, styleCiv);
                if (gen != null)
                {
                    var g = ShipModelCache.Instantiate(gen, parent, "Generated");
                    if (g != null)
                    {
                        meshKey = gen.Key; generated = true;
                        g.transform.localPosition = Vector3.zero;
                        g.transform.localRotation = Quaternion.identity;   // a generated bow is +Z
                        return g;
                    }
                }
            }
        }
        string civPath = UnitModelLibrary.CivPath(u);
        string path = civPath ?? entry?.path;
        if (string.IsNullOrEmpty(path)) return null;
        var prefab = UnitModelLibrary.Prefab(path, true);
        if (prefab == null) return null;
        var e = civPath != null && entry != null ? UnitModelLibrary.EntryForPath(entry, civPath) : entry;
        modelRot = e != null ? e.modelRotation : Quaternion.identity;
        meshKey = path;
        var go = Object.Instantiate(prefab, parent);
        go.name = "ClassArt";
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = modelRot;
        // Colliders on the art (if any) would only get in the way of nothing here, but they cost: off.
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
        return go;
    }

    /// Bounds of every renderer under `go`, in `frame`'s local space (frame at the identity: world = local).
    static Bounds LocalBounds(GameObject go, Transform frame)
    {
        var rends = go.GetComponentsInChildren<Renderer>();
        bool any = false;
        var b = new Bounds();
        foreach (var r in rends)
        {
            if (r == null || r is ParticleSystemRenderer) continue;
            var rb = r.bounds;
            Vector3 c = frame.InverseTransformPoint(rb.center);
            var lb = new Bounds(c, rb.size);
            if (!any) { b = lb; any = true; } else b.Encapsulate(lb);
        }
        return any ? b : new Bounds(Vector3.zero, Vector3.zero);
    }

    static Vector3 ToShip(Transform model, Transform frame, float[] p) => frame.InverseTransformPoint(model.TransformPoint(ShipHardpoints.V(p)));

    /// Nozzles (up to MaxEngines, the biggest) in the craft's frame; else the stern of the hull's bounds.
    static Vector3[] Engines(ShipHardpoints.Entry hp, Transform model, Transform frame, Bounds hull, bool capital)
    {
        if (hp != null && hp.nozzles != null && hp.nozzles.Length > 0)
        {
            var list = new List<ShipHardpoints.Nozzle>(hp.nozzles);
            list.Sort((a, b) => b.r.CompareTo(a.r));
            int n = Mathf.Min(MaxEngines, list.Count);
            var e = new Vector3[n];
            for (int i = 0; i < n; i++) e[i] = ToShip(model, frame, list[i].p);
            return e;
        }
        float z = hull.min.z + hull.size.z * 0.02f;
        if (!capital) return new[] { new Vector3(hull.center.x, hull.center.y, z) };
        float dx = hull.extents.x * 0.4f;
        return new[] { new Vector3(hull.center.x - dx, hull.center.y, z), new Vector3(hull.center.x, hull.center.y, z), new Vector3(hull.center.x + dx, hull.center.y, z) };
    }

    /// Gun mounts onto the hull's gun hardpoints (see the header). Mount arrays are shared by every craft of a
    /// layout, so each moved gun gets a new array.
    static void Muzzles(SbShip s, ShipHardpoints.Entry hp, Transform model, Transform frame, Bounds hull)
    {
        var pts = new List<Vector3>();
        if (hp != null && hp.guns != null) foreach (var g in hp.guns) if (g != null) pts.Add(ToShip(model, frame, g.p));
        var forward = new List<Vector3>(pts);
        forward.Sort((a, b) => b.z.CompareTo(a.z));
        foreach (var g in s.guns)
        {
            if (g.mounts == null || g.mounts.Length == 0) continue;
            var m = new Vector3[g.mounts.Length];
            if (pts.Count == 0)
            {
                // No hardpoints: onto the hull's bounding box (a turret no longer floats off a slimmer hull).
                for (int i = 0; i < m.Length; i++) m[i] = hull.ClosestPoint(g.mounts[i]);
            }
            else if (!g.IsTurret)
            {
                // Fixed forward guns: the forward-most hardpoints (a pair if there are two).
                for (int i = 0; i < m.Length; i++) m[i] = forward[i % forward.Count];
            }
            else
            {
                // A turret: the nearest hardpoint on its side of the hull, else its own spot on the hull's box.
                for (int i = 0; i < m.Length; i++)
                {
                    Vector3 want = g.mounts[i];
                    float best = float.MaxValue; Vector3 pick = hull.ClosestPoint(want);
                    foreach (var p in pts)
                    {
                        if (Vector3.Dot(p - hull.center, g.side) <= 0f) continue;
                        float d = (p - want).sqrMagnitude;
                        if (d < best) { best = d; pick = p; }
                    }
                    m[i] = pick;
                }
            }
            g.mounts = m;
        }
    }

    static void SetLayer(GameObject go, int layer)
    {
        go.layer = layer;
        foreach (Transform c in go.transform) SetLayer(c.gameObject, layer);
    }
}

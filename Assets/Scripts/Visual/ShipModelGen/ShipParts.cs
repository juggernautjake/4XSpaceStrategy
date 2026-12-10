using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP PARTS — the moving bits of a generated hull (2026-12-10, combat animation)
//
// The generator (ShipModuleKit) merges every module into one mesh, which is right for the hull and the
// LODs but leaves nothing that can MOVE. So at the HI level only, and only for the parts that animate,
// the module kit emits the geometry into a mesh of its own instead (ShipGenOut.BeginPart):
//
//   TurretYaw     a turret head (laser / ion / kinetic / xeno / railgun / bombard / point defence);
//                 pivots about the deck normal (+Y) at the plinth top.
//   TurretPitch   its barrel(s), a child of the head; pivots about the horizontal axis across the rest
//                 facing at the trunnion height. A gun hardpoint on it carries a MUZZLE transform.
//   Dish          a sensor dish / survey receiver; spins about +Y.
//   Door          a hangar door plate; slides up along +Y by `travel` when craft launch.
//
// The API is deliberately separate from the hull mesher (a later stage will replace that): parts are
// just meshes + pivots in the model root's local frame (bow +Z), produced by the module kit and
// consumed here. The mid and lo LODs stay merged and static (the turret heads are baked in at their
// rest facing), and ShipGenResult.hi stays the fully merged hull (the designer's View 3D and anything
// else that wants one mesh). ShipModelCache instantiates `hiBody` + these parts instead.
//
// Budgets (ShipGenOut.BeginPart): ≤ 10 turrets (20 parts), ≤ 2 dishes, ≤ 4 doors per hull. Anything
// past that stays merged and static. Part renderers join LOD0 of the hull's LODGroup.
// ============================================================================================
public enum ShipPartKind { TurretYaw, TurretPitch, Dish, Door }

/// One moving part as the generator emits it (pure data; built on any thread).
public sealed class GenPartOut
{
    public ShipPartKind kind;
    public int parent = -1;          // index of the part this one hangs from (a barrel's head), or -1
    public Vector3 pivot;            // model-root local (re-centred with the hull in BuildData)
    public Vector3 rest;             // the rest facing (horizontal unit vector) for turrets and doors
    public int group = -1;           // the design system it belongs to (gun mount → battery)
    public int gun = -1;             // index into ShipGenOut.gunP of the muzzle on this part, or -1
    public Vector3 muzzleLocal;      // that muzzle, relative to `pivot`
    public float travel;             // a door's slide
    public bool kinetic;             // barrels recoil (kinetic / rail / bombard)
    public float slew = 90f;         // traverse speed, degrees per second
    public GenMesh mesh = new GenMesh();   // build time only (released after packing)
    public GenMeshData data;               // packed, pivot-local
}

/// The parts of one instantiated generated hull: their transforms and how they move. Added by
/// ShipParts.Attach to the model root; read by ShipCombatFx (animation) and ShipLights (muzzles).
public sealed class ShipPartRig : MonoBehaviour
{
    public Transform[] part = new Transform[0];
    public Renderer[] rend = new Renderer[0];
    public ShipPartKind[] kind = new ShipPartKind[0];
    public int[] parent = new int[0];
    public Vector3[] rest = new Vector3[0];
    public Vector3[] restPos = new Vector3[0];
    public float[] travel = new float[0];
    public float[] slew = new float[0];
    public bool[] kinetic = new bool[0];
    public int[] group = new int[0];
    /// Per part: the muzzle transform on it (barrels only), else null.
    public Transform[] muzzle = new Transform[0];

    public int Count => part.Length;

    /// The muzzle transform of a turret part index, or null.
    public Transform MuzzleOf(int partIndex)
        => partIndex >= 0 && partIndex < muzzle.Length ? muzzle[partIndex] : null;
}

public static class ShipParts
{
    /// Upload the packed part meshes (main thread). One mesh per part, shared by every ship of the layout.
    public static Mesh[] ToMeshes(List<GenPartOut> parts, string key)
    {
        if (parts == null || parts.Count == 0) return null;
        var meshes = new Mesh[parts.Count];
        for (int i = 0; i < parts.Count; i++)
            meshes[i] = parts[i].data != null ? ShipModelGen.ToMesh(parts[i].data, key + "_part" + i) : null;
        return meshes;
    }

    /// Hang the parts under the hull's LOD0 renderer, add them to LOD0 of its LODGroup, and attach a
    /// ShipPartRig. `mats` = the civ's four base slots (PrepareGenerated retints them with the hull).
    public static ShipPartRig Attach(GameObject root, List<GenPartOut> parts, Mesh[] meshes, Material[] mats)
    {
        if (root == null || parts == null || meshes == null || parts.Count == 0) return null;
        Transform lod0 = root.transform.Find("LOD0_hi");
        if (lod0 == null) lod0 = root.transform;

        int n = parts.Count;
        var rig = root.AddComponent<ShipPartRig>();
        rig.part = new Transform[n];
        rig.rend = new Renderer[n];
        rig.kind = new ShipPartKind[n];
        rig.parent = new int[n];
        rig.rest = new Vector3[n];
        rig.restPos = new Vector3[n];
        rig.travel = new float[n];
        rig.slew = new float[n];
        rig.kinetic = new bool[n];
        rig.group = new int[n];
        rig.muzzle = new Transform[n];

        var added = new List<Renderer>(n);
        for (int i = 0; i < n; i++)
        {
            var p = parts[i];
            var go = new GameObject("Part_" + p.kind + "_" + i);
            Transform parentT = p.parent >= 0 && p.parent < i && rig.part[p.parent] != null ? rig.part[p.parent] : lod0;
            go.transform.SetParent(parentT, false);
            Vector3 local = p.parent >= 0 && p.parent < i ? p.pivot - parts[p.parent].pivot : p.pivot;
            go.transform.localPosition = local;
            go.transform.localRotation = Quaternion.identity;
            if (meshes[i] != null)
            {
                go.AddComponent<MeshFilter>().sharedMesh = meshes[i];
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = mats;
                rig.rend[i] = mr;
                added.Add(mr);
            }
            if (p.gun >= 0)
            {
                var mz = new GameObject("Muzzle").transform;
                mz.SetParent(go.transform, false);
                mz.localPosition = p.muzzleLocal;
                rig.muzzle[i] = mz;
            }
            rig.part[i] = go.transform;
            rig.kind[i] = p.kind;
            rig.parent[i] = p.parent;
            rig.rest[i] = p.rest.sqrMagnitude > 1e-6f ? p.rest.normalized : Vector3.forward;
            rig.restPos[i] = local;
            rig.travel[i] = p.travel;
            rig.slew[i] = p.slew;
            rig.kinetic[i] = p.kinetic;
            rig.group[i] = p.group;
        }

        // LOD0 only: at mid/lo the merged (static) heads take over.
        var group = root.GetComponent<LODGroup>();
        if (group != null && added.Count > 0)
        {
            var lods = group.GetLODs();
            if (lods.Length > 0)
            {
                var r0 = lods[0].renderers ?? new Renderer[0];
                var merged = new Renderer[r0.Length + added.Count];
                for (int i = 0; i < r0.Length; i++) merged[i] = r0[i];
                for (int i = 0; i < added.Count; i++) merged[r0.Length + i] = added[i];
                lods[0].renderers = merged;
                group.SetLODs(lods);
                group.RecalculateBounds();
            }
        }
        return rig;
    }
}

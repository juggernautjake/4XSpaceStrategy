using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// ============================================================================================
// FIRING ARCS (2026-12-09)
//
// A designed ship's weapon and point-defence systems each have a FACING and an ARC (ShipDesign: the
// facing is set in the designer, the width comes from the component via DesignBalance). This file is
// the bridge from those design numbers to the mounts CombatManager fires:
//
//   * ForMounts(unit, loadout) — which arcs each mount of a BUILT ship carries. A designed ship's
//     loadout is made by Weaponry.ParseDesignLoadout from Unit.designWeapons: one gun mount per entry,
//     in snapshot order, then the point-defence mounts. The gun entries are matched back, by component
//     id and in order, to the weapon systems of the layout the ship was built to (Unit.BuiltStats) —
//     the same order WeaponsSnapshot wrote them in. Point-defence mounts (at most three, however many
//     PD systems there are) share the PD systems round-robin, a mount covering the union of its
//     systems' arcs. Anything that cannot be matched — a catalogue ship, a ship from before weapon
//     snapshots, an old snapshot that no longer lines up — gets null, which means ALL-ROUND: arcs only
//     ever restrict a ship we can account for, so nothing about catalogue ships changes.
//
//   * TryHeading(unit) — where the ship is pointing NOW: the drawn hull's bow and starboard (ShipLights,
//     which already recovers ship space from the model's import rotation). A ship with no drawn hull
//     (token, de-rendered, off-screen system) has no heading, and every mount bears: combat must not
//     depend on whether the camera happens to be looking, beyond what the rig can tell us.
//
//   * Bearing / Covers — a target's bearing in degrees clockwise from the bow (+ = starboard, the
//     designer's +y), and whether any of a mount's arcs contains it.
// ============================================================================================
public struct FiringArc
{
    public float facing;   // degrees clockwise from the bow
    public float width;    // full width in degrees; 360 = all-round

    public FiringArc(float facing, float width) { this.facing = facing; this.width = width; }
}

/// One mount's arcs against the hull's heading at this moment — what point defence hands to
/// ProjectileRenderer so a screen only swats rounds inside its field of fire. `active` false (the
/// default) means "no restriction".
public struct ArcGate
{
    public bool active;
    public FiringArc[] arcs;
    public Vector3 bow, starboard;

    public bool Covers(Vector3 dir)
        => !active || FiringArcs.Covers(arcs, FiringArcs.Bearing(bow, starboard, dir));
}

public static class FiringArcs
{
    /// The drawn hull's bow and starboard, world space. False when the ship has no drawn hull.
    public static bool TryHeading(Unit u, out Vector3 bow, out Vector3 starboard)
    {
        bow = starboard = Vector3.zero;
        if (u == null) return false;
        var umr = UnitModelRenderer.Instance;
        if (umr == null) return false;
        var rig = umr.LightsOf(u);
        if (rig == null) return false;
        return rig.TryHeading(out bow, out starboard);
    }

    /// Bearing of `dir` in degrees clockwise from the bow, -180..180 (+ = starboard). Measured in the
    /// hull's own plane, so a banked or bobbing hull still reads its sides correctly.
    public static float Bearing(Vector3 bow, Vector3 starboard, Vector3 dir)
        => Mathf.Atan2(Vector3.Dot(dir, starboard), Vector3.Dot(dir, bow)) * Mathf.Rad2Deg;

    /// Does any of these arcs contain the bearing? Null or empty = all-round.
    public static bool Covers(FiringArc[] arcs, float bearing)
    {
        if (arcs == null || arcs.Length == 0) return true;
        for (int i = 0; i < arcs.Length; i++)
            if (ShipDesign.InArc(bearing, arcs[i].facing, arcs[i].width)) return true;
        return false;
    }

    /// Per mount of `loadout` (Weaponry.For(u)), its arcs; a null entry, or a null result, is all-round.
    public static FiringArc[][] ForMounts(Unit u, WeaponInfo[] loadout)
    {
        if (u == null || loadout == null || loadout.Length == 0) return null;
        if (!u.FromDesign || string.IsNullOrEmpty(u.designWeapons)) return null;
        var st = u.BuiltStats;
        if (st == null) return null;

        // The gun entries exactly as Weaponry.ParseDesignLoadout reads them, in its order.
        var gunIds = new List<string>();
        foreach (var entry in u.designWeapons.Split(';'))
        {
            int colon = entry.IndexOf(':');
            if (colon <= 0) continue;
            string id = entry.Substring(0, colon);
            if (id == "pd") continue;
            if (!float.TryParse(entry.Substring(colon + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || v <= 0f) continue;
            gunIds.Add(id);
        }
        // A loadout that is not the one this snapshot makes: leave the whole ship all-round rather
        // than hand a gun some other gun's arc.
        if (gunIds.Count > loadout.Length) return null;

        var result = new FiringArc[loadout.Length][];
        var used = new HashSet<WeaponClusterStats>();
        for (int k = 0; k < gunIds.Count; k++)
        {
            WeaponClusterStats match = null;
            foreach (var w in st.weapons)
                if (w.id == gunIds[k] && w.exposed && !used.Contains(w)) { match = w; break; }
            if (match == null) continue;
            used.Add(match);
            result[k] = new[] { new FiringArc(match.facing, match.arc) };
        }

        // Point defence: the mounts after the guns, sharing the exposed PD systems.
        var pds = new List<PdSystemStats>();
        foreach (var p in st.pdSystems) if (p.exposed) pds.Add(p);
        int pdMounts = 0;
        for (int k = gunIds.Count; k < loadout.Length; k++)
            if (loadout[k] != null && loadout[k].cls == WeaponClass.PointDefence) pdMounts++;
        if (pds.Count == 0 || pdMounts == 0) return result;
        int i = 0;
        for (int k = gunIds.Count; k < loadout.Length; k++)
        {
            if (loadout[k] == null || loadout[k].cls != WeaponClass.PointDefence) continue;
            var arcs = new List<FiringArc>();
            if (pds.Count >= pdMounts)
                for (int j = i; j < pds.Count; j += pdMounts) arcs.Add(new FiringArc(pds[j].facing, pds[j].arc));
            else
                arcs.Add(new FiringArc(pds[i % pds.Count].facing, pds[i % pds.Count].arc));
            result[k] = arcs.ToArray();
            i++;
        }
        return result;
    }
}

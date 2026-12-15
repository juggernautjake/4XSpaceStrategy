using UnityEngine;

// ============================================================================================
// COMBAT SPACE (2026-12-14 flight model) — where a ship really is in a fight, and how far its guns reach
//
// THE BUG THIS EXISTS FOR. UnitManager.UnitPos is the SIMULATION's position: for a ship docked at a world it
// is the world's centre, so every ship docked at one world — both fleets in a battle staged there — sat on
// the same point. The doctrine sims measured "group spread 0", and RivalTactics, which measured its
// standoffs and its ambush trigger with UnitPos, saw every enemy at distance 0: an Engage fleet backed off to
// its standoff from a point no player ship was actually at (and sat out of range for 100 s), and an ambush
// never held fire because the enemy was always "already inside the trap".
//
// Combat itself was never fooled — CombatManager aims at the DRAWN hulls — but only while a hull was drawn;
// an undrawn docked ship fell back to the world's centre too. One accessor now answers for everybody:
//
//   PosOf    the pilot's position while CombatFlight is flying the ship, else the drawn hull once the renderer
//            has placed it, else a per-ship spot in the world's anchorage (never the world's centre), else
//            the sim position.
//   VelOf    the matching velocity (the pilot's, or the drawn hull's), which the gunnery leads.
//
// And the two ranges every standoff decision needs: MaxReach (the longest gun) and EffectiveReach (the
// range at which at least half the ship's firepower can still fire). A standoff held at a fraction of the
// LONGEST gun leaves the short guns — usually most of the broadside — silent; that was the other half of
// the stalled Engage fight.
// ============================================================================================
public static class CombatSpace
{
    /// Where a ship is, for aiming, ranging and tactics.
    public static Vector3 PosOf(Unit u)
    {
        if (u == null) return Vector3.zero;
        if (CombatFlight.TryPos(u, out Vector3 flown)) return flown;
        // 2026-12-14 play-test fix: only a hull the renderer has PLACED (its centre, not its root). The first
        // version took any transform — a model or token made this frame sits on the world's centre for every
        // docked ship (FlightSim.Positions: gap 0.00), and a token is an icon stacked over its world anyway.
        var umr = UnitModelRenderer.Instance;
        if (umr != null && umr.TryPlacedCentre(u, out Vector3 drawn)) return drawn;
        return RestPos(u);
    }

    /// The ship's velocity in world units per second (the pilot's or the drawn hull's; zero at rest).
    public static Vector3 VelOf(Unit u) => UnitModelRenderer.VelocityOf(u);

    /// Where an undrawn ship sits: its own spot in the world's anchorage, in transit its course point, parked
    /// its parking spot. The anchorage spot is derived from the ship's id (golden-angle spiral) rather than
    /// its index in the world's list, so it is O(1) — this runs inside every targeting sweep.
    public static Vector3 RestPos(Unit u)
    {
        if (u == null) return Vector3.zero;
        var um = UnitManager.Instance;
        if (u.location != null)
        {
            Vector3 c; float pr = 0.5f;
            if (u.location.visualObject != null)
            {
                var host = u.location.visualObject.transform;
                c = host.position;
                pr = host.lossyScale.x * 0.5f;
            }
            else c = um != null ? um.WorldPos(u.location) : Vector3.zero;
            float ang = (u.id & 0xFFFF) * 2.39996f;
            float r = pr + 0.8f + (Mathf.Abs(u.id) % 5) * 0.3f;
            return c + new Vector3(Mathf.Cos(ang) * r, 0.35f, Mathf.Sin(ang) * r);
        }
        // In transit the course point (this used to return a stale parkPosition for an undrawn ship under way).
        if (u.status == UnitStatus.Traveling && um != null) return um.UnitPos(u);
        if (u.inSpace) return u.parkPosition;
        return um != null ? um.UnitPos(u) : Vector3.zero;
    }

    // ============================================================================================
    // REACH
    // ============================================================================================

    /// The longest reach of this ship's guns (0 = unarmed).
    public static float MaxReach(Unit u)
        => u != null && CombatManager.Instance != null ? CombatManager.Instance.ReachOf(u) : 0f;

    /// The range inside which at least half of this ship's gun firepower (attack share) can fire. Never more
    /// than MaxReach; 0 for an unarmed hull.
    public static float EffectiveReach(Unit u)
    {
        var lo = CombatManager.LoadoutOf(u, out _);
        return EffectiveReach(lo);
    }

    public static float EffectiveReach(WeaponInfo[] lo)
    {
        if (lo == null || lo.Length == 0) return 0f;
        float total = 0f;
        for (int i = 0; i < lo.Length; i++)
            if (lo[i] != null && lo[i].attackShare > 0f) total += lo[i].attackShare;
        if (total <= 0f) return 0f;
        // The largest r such that the mounts reaching at least r carry half the attack. k is small (a handful
        // of mounts), so the k² scan is cheaper than sorting into a scratch list.
        float best = 0f;
        for (int i = 0; i < lo.Length; i++)
        {
            var w = lo[i];
            if (w == null || w.attackShare <= 0f || w.range <= best) continue;
            float share = 0f;
            for (int j = 0; j < lo.Length; j++)
                if (lo[j] != null && lo[j].attackShare > 0f && lo[j].range >= w.range) share += lo[j].attackShare;
            if (share >= total * 0.5f - 1e-4f) best = w.range;
        }
        return best;
    }

    /// How far off `foe` this ship should hold, as a `frac` of its effective reach — ALWAYS inside the guns'
    /// actual range (at most 90% of the effective reach). A kiter instead tries to sit just outside the foe's
    /// longest gun while staying inside its own; if the foe out-ranges it there is nothing to kite, so it
    /// fights at its effective range like anyone else.
    public static float StandoffRange(Unit u, Unit foe, float frac, bool kite)
    {
        float eff = EffectiveReach(u), max = MaxReach(u);
        if (eff <= 0f) eff = Mathf.Max(4f, max);
        if (max <= 0f) max = eff;
        if (kite)
        {
            float theirs = MaxReach(foe);
            float outside = theirs * 1.08f;
            if (theirs > 0f && outside <= max * 0.92f) return Mathf.Clamp(outside, eff * 0.6f, max * 0.92f);
            if (theirs <= 0f) return Mathf.Max(3f, max * 0.9f);
            return Mathf.Max(3f, eff * 0.85f);
        }
        return Mathf.Clamp(eff * Mathf.Max(0.1f, frac), 3f, Mathf.Max(3f, eff * 0.9f));
    }
}

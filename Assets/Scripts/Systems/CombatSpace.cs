using System.Collections.Generic;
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
            // Nothing to kite with: fight like anyone else, where the guns hit (round 2).
            float hitAt = AccurateRange(u);
            return Mathf.Max(3f, hitAt > 0f ? Mathf.Min(eff * 0.85f, hitAt) : eff * 0.85f);
        }
        // Round 2 play-test fix: and never further out than its guns actually HIT from (AccurateRange). Held at
        // 0.7 x effective reach a pulse-laser frigate hit about half its shots, an autocannon a quarter; the
        // mirror match fell from ~95% hits to 15% and ran out the clock.
        float acc = AccurateRange(u);
        float want = eff * Mathf.Max(0.1f, frac);
        if (acc > 0f) want = Mathf.Min(want, acc);
        return Mathf.Clamp(want, 3f, Mathf.Max(3f, eff * 0.9f));
    }

    // ============================================================================================
    // ACCURACY (2026-12-14 flight model, round 2 play-test fix)
    //
    // A round hits when it passes within its weapon's hitRadius of the target's centre (ProjectileRenderer),
    // and it leaves the muzzle somewhere in a cone (Ballistics.DispersionDegrees: base spread, growing with
    // range and with the target's crossing speed), uniformly over the cone's area. So against a target at
    // distance d with cone half-angle s:
    //     P(hit) = min(1, (atan(hitRadius / d) / s)^2)
    // That falls off steeply with range: a Pulse Laser hits ~100% at 12, ~70% at 15, ~48% at 17. Before the
    // flight model fleets fought from wherever they were parked (close), so nobody noticed. A gunner closes
    // to where the guns hit: AccurateRange is the furthest distance at which the attack-share-weighted
    // P(hit) of the loadout, against a target crossing at a typical jink (TypicalCross), is still AccurateP.
    // Guided rounds and beams (no spread) count as sure hits.
    // ============================================================================================
    public const float AccurateP = 0.75f;
    const float TypicalCross = 0.5f;   // u/s: a frigate's jink, roughly
    static readonly Dictionary<WeaponInfo[], float> accCache = new Dictionary<WeaponInfo[], float>();

    /// The chance one round of this weapon hits a target `d` away crossing at `cross` u/s (0 out of range).
    public static float HitChance(WeaponInfo w, float d, float cross)
    {
        if (w == null || d > w.range) return 0f;
        if (w.IsGuided || w.spreadDeg <= 0.0001f) return 1f;
        d = Mathf.Max(0.5f, d);
        float spread = Ballistics.DispersionDegrees(w, Vector3.zero, new Vector3(0f, 0f, d), new Vector3(cross, 0f, 0f));
        if (spread <= 0.0001f) return 1f;
        float hitDeg = Mathf.Atan(w.hitRadius / d) * Mathf.Rad2Deg;
        float k = hitDeg / spread;
        return Mathf.Min(1f, k * k);
    }

    /// See above. 0 for an unarmed ship. Cached per loadout array (CombatManager keeps one per ship).
    public static float AccurateRange(Unit u) => AccurateRange(CombatManager.LoadoutOf(u, out _));

    public static float AccurateRange(WeaponInfo[] lo)
    {
        if (lo == null || lo.Length == 0) return 0f;
        if (accCache.TryGetValue(lo, out float cached)) return cached;
        float total = 0f, max = 0f;
        for (int i = 0; i < lo.Length; i++)
            if (lo[i] != null && lo[i].attackShare > 0f) { total += lo[i].attackShare; max = Mathf.Max(max, lo[i].range); }
        float best = 0f;
        if (total > 0f)
        {
            for (float d = 3f; d <= max + 0.01f; d += 0.5f)
            {
                float pHit = 0f;
                for (int i = 0; i < lo.Length; i++)
                {
                    var w = lo[i];
                    if (w == null || w.attackShare <= 0f) continue;
                    pHit += w.attackShare * HitChance(w, d, TypicalCross);
                }
                if (pHit / total >= AccurateP) best = d;
            }
            if (best <= 0f) best = 3f;   // nothing is that accurate anywhere: fight close
        }
        if (accCache.Count > 4096) accCache.Clear();
        accCache[lo] = best;
        return best;
    }

    // ============================================================================================
    // GUNNERY LOG (round 2 play-test fix) — why rounds miss, for the agent tests (FlightSim.Gunnery)
    //
    // Per shot CombatManager reports the cone it fired into, split by cause: the weapon's base spread, the
    // RANGE term, the target's JINK (jinks and breaks: CombatFlight.TryEvasionVel's evasive part), and its
    // other MOTION (the share of its steady course the cone is charged for). From those, the predicted
    // chance of a hit with and without each term — set against the actual hit rate in CombatTally, the gap
    // is what the cone does not model (lead error against a manoeuvring hull, seekers losing lock).
    // ============================================================================================
    static double logShots, logDist, logBase, logRange, logJink, logMotion, logP, logPNoMotion, logPNoRange, logInBand;

    public static void ResetGunnery() { logShots = logDist = logBase = logRange = logJink = logMotion = logP = logPNoMotion = logPNoRange = logInBand = 0; }

    /// 2026-12-14 flight tune: target-choice penalty for a target beyond where this ship's guns hit — 1.5 score
    /// per unit past 1.1 x AccurateRange (CombatManager's distance term is 0.35 a unit, focus +3 an ally).
    public static float OutOfBandPenalty(Unit self, float d)
    {
        float acc = AccurateRange(self);
        if (acc <= 0f) return 0f;
        float over = d - acc * 1.1f;
        return over > 0f ? over * 1.5f : 0f;
    }

    public static void NoteShot(WeaponInfo w, Vector3 from, Vector3 to, Unit target, Unit shooter = null)
    {
        if (w == null) return;
        Vector3 d = to - from;
        float dist = d.magnitude;
        if (dist < 0.01f) return;
        Vector3 los = d / dist;
        Vector3 jinkV = Vector3.zero, motionV = UnitModelRenderer.VelocityOf(target);
        if (CombatFlight.TryEvasionParts(target, out Vector3 jink, out Vector3 steady)) { jinkV = jink; motionV = steady * CombatFlight.SteadyShare; }
        float jinkX = (jinkV - los * Vector3.Dot(jinkV, los)).magnitude * w.spreadCrossFactor;
        float motionX = (motionV - los * Vector3.Dot(motionV, los)).magnitude * w.spreadCrossFactor;
        float rangeX = w.spreadDeg * w.spreadRangeFactor * Mathf.Clamp01(dist / Mathf.Max(0.01f, w.range));
        float baseX = w.spreadDeg;
        float acc = shooter != null ? AccurateRange(shooter) : 0f;
        if (acc > 0f && dist <= acc * 1.1f) logInBand++;
        logShots++; logDist += dist; logBase += baseX; logRange += rangeX; logJink += jinkX; logMotion += motionX;
        logP += P(w, dist, baseX + rangeX + jinkX + motionX);
        logPNoMotion += P(w, dist, baseX + rangeX);
        logPNoRange += P(w, dist, baseX + jinkX + motionX);
    }

    static float P(WeaponInfo w, float dist, float spread)
    {
        if (w.IsGuided || spread <= 0.0001f) return 1f;
        float k = Mathf.Atan(w.hitRadius / Mathf.Max(0.5f, dist)) * Mathf.Rad2Deg / spread;
        return Mathf.Min(1f, k * k);
    }

    public static string GunneryReport()
    {
        if (logShots <= 0) return "gunnery: no shots logged";
        double n = logShots;
        return $"gunnery over {n:0} shots: mean range {logDist / n:0.0} (in band {logInBand / n:P0}); cone deg base {logBase / n:0.00} + range {logRange / n:0.00} " +
               $"+ jink {logJink / n:0.00} + motion {logMotion / n:0.00}; predicted hit {logP / n:P0} " +
               $"(without jink+motion {logPNoMotion / n:P0}, without range term {logPNoRange / n:P0})";
    }
}

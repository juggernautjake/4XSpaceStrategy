using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// GROUND COMBAT AI — squads that move between cover, suppress, flank and throw grenades
// (2026-12-18, G6 direct control; ground-warfare-design.md §8 "Nearby squads follow your lead")
//
// Jacob: "Should feel like helldivers or halo or call of duty or battle field or battlefront." — so
// there has to be a fight: both sides field squads.
//
// SQUAD (GcSquad): 4-6 soldiers with one ORDER — Advance (to a capture point the side does not hold,
// re-chosen every 15 s), Follow (the player's squad: loose formation around the player), Attack / Move
// (the player's ping: T), Hold (Y). The squad's anchor walks a coarse A* path (8 m cells over the
// infantry cost grid: cliffs and structures block, water costs more) and members keep formation slots
// round it. Dead members are reinforced every 20 s at the side's spawn while its strength bar holds.
//
// SOLDIER BRAIN (GcBrain): thinks at 5 Hz (staggered), steers every step.
//   see       nearest enemies within sight (terrain sight penalty, crouch / prone and Recon stealth
//             shrink it; smoke blocks), line of sight over the heights; spotted enemies are known.
//   cover     under fire or engaged, it picks the best CoverGrid tile within 14 m (cover value, distance,
//             not closer to the enemy) and crouches there; heavy suppression puts it prone.
//   shoot     bursts (auto) or taps (semi), aim error = base + distance + suppression + target speed,
//             shrinking while it stays on target; ADS at range.
//   suppress  near misses and blasts raise suppression (GcWorld): worse aim, ducks into cover.
//   flank     a squad pinned for 12 s sends two members 25 m out to the side.
//   grenades  at 10-30 m against a target in cover or out of sight, every 12-20 s.
//   medics    revive downed squadmates (others do too, slower); anyone hurt uses a medkit when clear.
// ============================================================================================
public enum SquadOrder { Advance, Follow, Attack, Hold }

public sealed class GcSquad
{
    public string name;
    public int team;
    public bool playerSquad;
    public readonly List<Combatant> members = new List<Combatant>(8);
    public readonly List<GcLoadout> templates = new List<GcLoadout>(8);
    public SquadOrder order;
    public Vector3 orderPos;
    public int objective = -1;
    public Vector3 anchor, heading = Vector3.forward;
    public readonly List<Vector3> path = new List<Vector3>(64);
    public int pathIdx;
    float repathT, reinforceT, objectiveT;
    /// Seconds between reinforcements (one dead member back at the spawn each time); waves turn it off.
    public float ReinforceEvery = 20f;
    public bool noReinforce;
    public float pinnedT;
    public Vector3 lastThreat;
    public float lastThreatT = -99f;
    /// Close-quarters assaults (StationAssault's decks; false everywhere else, so the open-field shooter is
    /// unchanged). An Advance / Attack squad that has been under fire for a few seconds keeps moving: half its
    /// members bound to their formation slots (shooting as they go) while the other half covers, swapping every
    /// few seconds, so the anchor walks on down its path. Without it every member settled into the nearest
    /// cover in its own room until no enemy was in sight, which in a corridor with a defended junction at the
    /// end never happened (2026-12-18: the boarders took one control node and stalled short of the second).
    /// Flanking (meant for open ground: a point 25 m to the side) is off for these squads.
    public bool pushUnderFire;
    public bool pushing;
    public int pushPhase;
    float engagedT, pushPhaseT;
    /// Stuck detector (pushUnderFire squads only): the squad's distance to its order point is sampled; if it
    /// hasn't come down by 2 m in StuckAfter seconds the path is re-planned, and the second time in a row the
    /// anchor jumps straight to the point. Either way the whole squad rushes its slots for RushFor seconds
    /// (no cover-hugging half). `stuckEvents` counts the triggers (StationAssault reports it).
    public const float StuckAfter = 15f, RushFor = 10f;
    public float rushT;
    public int stuckEvents;
    float bestDist = float.MaxValue, noGainT;
    int stuckRun;
    Vector3 stuckFor;
    readonly GcWorld w;

    public GcSquad(GcWorld world, string name, int team) { w = world; this.name = name; this.team = team; }

    public Combatant Leader
    {
        get
        {
            if (playerSquad && w.player != null && w.player.life != GcLife.Dead) return w.player;
            foreach (var m in members) if (m.life == GcLife.Alive) return m;
            return null;
        }
    }

    public void SetOrder(SquadOrder o, Vector3 at)
    {
        order = o; orderPos = at; repathT = 0f; pinnedT = 0f;
        if (o == SquadOrder.Attack || o == SquadOrder.Hold) PlanPath(at);
    }

    public void MemberDied(Combatant c) { if (reinforceT < 1f) reinforceT = 0f; }

    void PlanPath(Vector3 to)
    {
        Vector3 from = anchor;
        var l = Leader; if (l != null && !l.isPlayer) from = l.pos;
        if (pushUnderFire && AliveCount > 0) from = Centroid();   // where the squad IS (the player-led squad's anchor can be stale)
        GcPath.Find(w, from, to, path);
        pathIdx = 0;
    }

    public void Tick(float dt)
    {
        var lead = Leader;
        // Orders.
        if (playerSquad && order == SquadOrder.Follow && w.player != null)
        {
            var p = w.player;
            anchor = p.life != GcLife.Dead ? p.pos : anchor;
            Vector3 f = p.Forward; f.y = 0f;
            if (f.sqrMagnitude > 0.01f) heading = f.normalized;
        }
        else
        {
            if (order == SquadOrder.Advance)
            {
                objectiveT -= dt;
                if (objectiveT <= 0f || objective < 0)
                {
                    objectiveT = 15f;
                    int o = w.objectives.ChooseFor(team, Centroid());
                    if (o != objective || path.Count == 0) { objective = o; if (o >= 0) { orderPos = w.objectives.points[o].pos; PlanPath(orderPos); } }
                }
            }
            repathT -= dt;
            if (repathT <= 0f && path.Count == 0 && order != SquadOrder.Follow) { repathT = 8f; PlanPath(orderPos); }
            // Walk the anchor down the path as the members catch up.
            Vector3 c = Centroid();
            if (path.Count > 0 && pathIdx < path.Count)
            {
                Vector3 wp = path[pathIdx];
                anchor = wp;
                Vector3 d2 = wp - c; d2.y = 0f;
                if (d2.magnitude < 9f || (pushUnderFire && HalfWithin(wp, 10f))) pathIdx++;
                if (d2.sqrMagnitude > 0.01f) heading = d2.normalized;
            }
            else anchor = orderPos;
        }
        // Pinned (engaged, not moving forward) long enough: flank.
        bool engaged = w.time - lastThreatT < 4f;
        pinnedT = engaged ? pinnedT + dt : Mathf.Max(0f, pinnedT - dt);
        if (pushUnderFire)
        {
            engagedT = engaged ? engagedT + dt : 0f;
            pushing = (order == SquadOrder.Advance || order == SquadOrder.Attack) && engagedT > 3f && AliveCount >= 2;
            pushPhaseT -= dt;
            if (pushPhaseT <= 0f) { pushPhaseT = 3.5f; pushPhase ^= 1; }
            pinnedT = 0f;
            rushT = Mathf.Max(0f, rushT - dt);
            if ((order == SquadOrder.Advance || order == SquadOrder.Attack) && AliveCount > 0)
            {
                if ((stuckFor - orderPos).sqrMagnitude > 1f) { stuckFor = orderPos; bestDist = float.MaxValue; noGainT = 0f; stuckRun = 0; }
                float dist = PathRemaining(Centroid());   // along the path: the straight line can grow on the right road
                if (dist < 6f || dist < bestDist - 2f) { bestDist = Mathf.Min(bestDist, dist); noGainT = 0f; if (dist < 6f) stuckRun = 0; }
                else noGainT += dt;
                if (noGainT > StuckAfter)
                {
                    noGainT = 0f; bestDist = dist; stuckEvents++; stuckRun++;
                    PlanPath(orderPos);
                    if (stuckRun >= 2) pathIdx = path.Count;   // straight for the point: the members route themselves through the doors
                    rushT = RushFor;
                }
            }
            else { noGainT = 0f; bestDist = float.MaxValue; }
        }
        if (pinnedT > 12f)
        {
            pinnedT = 0f;
            int sent = 0;
            Vector3 to = lastThreat - Centroid(); to.y = 0f;
            Vector3 side = Vector3.Cross(Vector3.up, to.normalized) * (Random.value < 0.5f ? -1f : 1f);
            foreach (var m in members)
            {
                if (m.life != GcLife.Alive || m.isPlayer || m.brain == null || sent >= 2) continue;
                m.brain.Flank(w.FindStand(Centroid() + side * 25f + to.normalized * Mathf.Min(20f, to.magnitude * 0.5f), 15f));
                sent++;
            }
        }
        // Reinforce the dead.
        reinforceT += dt;
        if (reinforceT >= ReinforceEvery && w.winner < 0 && (w.barsOff || w.strength[team] > GcWorld.BreakPoint) && !noReinforce)
        {
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m.isPlayer || m.life != GcLife.Dead || m.deathT < 6f) continue;
                reinforceT = 0f;
                var at = playerSquad && w.player != null && w.player.life == GcLife.Alive ? w.player.pos - w.player.Forward * 6f : w.spawn[team];
                w.Respawn(m, at, i < templates.Count ? templates[i] : null);
                w.AddFeed($"{m.name} reinforced", w.teamColor[team]);
                break;
            }
        }
    }

    /// At least half the squad's standing members within `r` (flat) of `p`: one straggler on a crate (or adrift
    /// in a low-gravity hold) no longer holds the whole squad's anchor back.
    bool HalfWithin(Vector3 p, float r)
    {
        int n = 0, near = 0;
        foreach (var m in members)
        {
            if (m.life != GcLife.Alive) continue;
            n++;
            Vector3 d = m.pos - p; d.y = 0f;
            if (d.sqrMagnitude < r * r) near++;
        }
        return n > 0 && near * 2 >= n;
    }

    /// Metres left along the path from `from` to the order point.
    float PathRemaining(Vector3 from)
    {
        static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
        if (path.Count == 0 || pathIdx >= path.Count) return Flat(orderPos - from);
        float s = Flat(path[pathIdx] - from);
        for (int i = pathIdx; i < path.Count - 1; i++) s += Flat(path[i + 1] - path[i]);
        return s;
    }

    public Vector3 Centroid()
    {
        Vector3 s = Vector3.zero; int n = 0;
        foreach (var m in members) if (m.life != GcLife.Dead) { s += m.pos; n++; }
        return n > 0 ? s / n : anchor;
    }

    /// Where member `i` should stand round the anchor.
    public Vector3 Slot(Combatant c)
    {
        int i = members.IndexOf(c);
        if (playerSquad) i = Mathf.Max(0, i - 1);
        Vector3 right = Vector3.Cross(Vector3.up, heading).normalized;
        float back = playerSquad && order == SquadOrder.Follow ? -4f - (i / 2) * 3f : -(i / 2) * 3.5f;
        float side = (i % 2 == 0 ? -1f : 1f) * (playerSquad ? 3.5f : 5f) * (1 + i / 4);
        Vector3 slot = w.Clamp(anchor + heading * back + right * side, 3f);
        return w.space != null ? w.space.Snap(slot, anchor) : slot;   // [ICombatSpace 2026-12-18] keep slots inside the anchor's room
    }

    public void Threat(Vector3 at)
    {
        lastThreat = at; lastThreatT = w.time;
    }

    public int AliveCount { get { int n = 0; foreach (var m in members) if (m.life != GcLife.Dead) n++; return n; } }
}

public sealed class GcBrain
{
    readonly GcWorld w;
    readonly Combatant c;
    float thinkT;
    public Combatant target;
    public GcDeployable targetDeployable;
    /// An enemy vehicle being engaged (anti-armour soldiers prefer them; 2026-12-18 test battles).
    public VehicleBase targetVehicle;
    /// Aim error multiplier per team (the test-battle difficulty: 0.55 veteran .. 1.6 green).
    public static readonly float[] AimSkill = { 1f, 1f };
    float engageD;
    Vector3 targetPoint;
    float seenAt = -99f, onTargetT;
    Vector3 errDir;
    float burstT, pauseT;
    Vector3 goal;
    /// Where Steer actually heads: the goal itself, or — inside an ICombatSpace with rooms — the next doorway
    /// on the way to it (ICombatSpace.FindPath, re-asked each think). Soldiers used to steer in a straight line
    /// at goals in the next room and pin themselves against the wall beside the door (2026-12-18: eight
    /// boarders stalled in the corridor outside the crew quarters for 200 s).
    Vector3 steerTo;
    static readonly List<Vector3> hop = new List<Vector3>(16);
    bool hasGoal;
    bool coverGoal, inCover;
    float coverHoldT;
    Vector3 flankPos;
    float flankT;
    float grenadeT, medT, stuckT, reviveT;
    Vector3 lastPos;
    Combatant reviveTarget;
    public string state = "idle";

    public GcBrain(GcWorld world, Combatant me)
    {
        w = world; c = me;
        thinkT = Random.value * 0.2f;
        grenadeT = Random.Range(5f, 12f);
    }

    public void Reset()
    {
        target = null; targetDeployable = null; targetVehicle = null; hasGoal = false; coverGoal = false; inCover = false; flankT = 0f; burstT = pauseT = 0f;
        reviveTarget = null; state = "idle";
    }

    public void Flank(Vector3 at) { flankPos = at; flankT = 14f; state = "flank"; }

    public void UnderFire(Combatant src, Vector3 from)
    {
        c.squad?.Threat(from);
        if (src != null && src.team != c.team && target == null && src.life != GcLife.Dead) { target = src; seenAt = w.time; }
        if (!inCover && coverHoldT <= 0f) thinkT = Mathf.Min(thinkT, 0.05f);
    }

    public void Step(float dt)
    {
        thinkT -= dt;
        if (thinkT <= 0f) { thinkT = 0.2f; Think(); }
        Steer(dt);
    }

    // ---- thinking (5 Hz) ----------------------------------------------------------------------

    float SightRange(Combatant t)
    {
        float r = 150f * c.trait.sightMult;
        if (w.InField(t.pos)) r *= 1f - GroundTerrainRules.SightPenalty(w.d.tileType[w.TileOf(t.pos)]) * 0.5f;
        if (t.stance == GcStance.Prone) r *= 0.5f; else if (t.stance == GcStance.Crouch) r *= 0.75f;
        r *= t.cls != null ? t.cls.stealth : 1f;
        if (w.time - t.lastFire < 2f) r = Mathf.Max(r, 180f);   // muzzle flashes give you away
        return r;
    }

    void Think()
    {
        grenadeT -= 0.2f; medT -= 0.2f; coverHoldT -= 0.2f; flankT -= 0.2f;
        if (c.life == GcLife.Downed) { c.wishMove = Vector3.zero; c.trigger = false; state = "downed"; return; }

        // ---- perception ----
        Combatant best = null; float bestD = float.MaxValue;
        Vector3 eye = c.Eye;
        int checks = 0;
        // Keep the current target while it is visible.
        if (target != null && (target.life == GcLife.Dead || target.team == c.team)) target = null;
        if (target != null)
        {
            float d = Vector3.Distance(target.pos, c.pos);
            if (d < SightRange(target) * 1.3f && w.Sees(eye, TargetPoint(target))) { seenAt = w.time; best = target; bestD = d; }
        }
        if (best == null)
        {
            for (int i = 0; i < w.all.Count && checks < 4; i++)
            {
                var o = w.all[i];
                if (o.team == c.team || o.life == GcLife.Dead) continue;
                float d = Vector3.Distance(o.pos, c.pos);
                bool known = o.Spotted(w.time) && d < 220f;
                if (d > SightRange(o) && !known) continue;
                if (d >= bestD) continue;
                checks++;
                if (!w.Sees(eye, TargetPoint(o))) continue;
                best = o; bestD = d;
            }
            if (best != null && best != target) { target = best; seenAt = w.time; onTargetT = 0f; }
        }
        bool visible = best != null;
        engageD = bestD;
        if (visible) { targetPoint = TargetPoint(best); c.squad?.Threat(best.pos); }
        // Enemy vehicles: soldiers with a rocket launcher go for them first; anyone shoots at one when no
        // soldier is in view.
        targetVehicle = null;
        int atSlot = AtSlot();
        if (best == null || atSlot >= 0)
        {
            float reach = atSlot >= 0 ? 230f : 120f, vd = reach;
            VehicleBase vbest = null;
            var live = VehicleBase.Live;
            for (int i = 0; i < live.Count; i++)
            {
                var v = live[i];
                if (v == null || v.Dead || v.Team == c.team || v.Team < 0) continue;
                float dv = Vector3.Distance(v.Centre, c.pos);
                if (dv >= vd) continue;
                // Unguided rockets and rifles do not catch aircraft far off: only a close (low, slow) one.
                if (v.Spec != null && v.Spec.Air && dv > 90f) continue;
                // A rifle does nothing to armour: without a launcher, only light vehicles (buggies, drones, small
                // boats) or anything right on top of us. (Combined arms, second Editor run: riflemen locked onto
                // distant tanks, went to ground "engaged", and never walked on to meet the enemy infantry.)
                if (atSlot < 0 && v.Spec != null && v.Spec.hp > 650f && dv > 45f) continue;
                if (!w.Sees(eye, v.Centre + Vector3.up * 0.4f)) continue;
                vd = dv; vbest = v;
            }
            if (vbest != null && (best == null || vd < Mathf.Max(bestD * 1.6f, 70f)))
            {
                targetVehicle = vbest; targetPoint = vbest.Centre; visible = true; engageD = vd;
                c.squad?.Threat(vbest.transform.position);
            }
        }
        // Enemy sentries and shield walls are targets too.
        targetDeployable = null;
        if (!visible)
            foreach (var dp in w.deployables)
            {
                if (!dp.alive || dp.team == c.team || dp.team < 0 || !(dp is GcSentry)) continue;
                if (Vector3.Distance(dp.pos, c.pos) > 70f || !w.Sees(eye, dp.Centre)) continue;
                targetDeployable = dp; targetPoint = dp.Centre; visible = true; break;
            }

        var ws = c.Weapon;
        // Switch to the sidearm when the main gun is dry; back when it is not.
        if (ws != null && !ws.def.UsesHeat && ws.mag == 0 && ws.reserve == 0 && c.current == 0) { c.current = 1; c.swapT = 0.5f; c.RefreshWeaponMesh(); }
        if (c.current == 1 && c.weapons[0] != null && (c.weapons[0].mag > 0 || c.weapons[0].reserve > 0) && !visible) { c.current = 0; c.swapT = 0.5f; c.RefreshWeaponMesh(); }
        // Rockets for armour; back to the rifle for infantry.
        if (targetVehicle != null && atSlot >= 0 && c.current != atSlot) { c.current = atSlot; c.swapT = 0.8f; c.RefreshWeaponMesh(); }
        else if (targetVehicle == null && targetDeployable == null && best != null && c.current == 1 && c.weapons[1] != null && c.weapons[1].def.id == WeaponId.RocketLauncher
                 && c.weapons[0] != null && (c.weapons[0].mag > 0 || c.weapons[0].reserve > 0)) { c.current = 0; c.swapT = 0.5f; c.RefreshWeaponMesh(); }
        // Rockets for sentries.
        if (targetDeployable != null && c.weapons[1] != null && c.weapons[1].def.id == WeaponId.RocketLauncher && c.current != 1 && c.weapons[1].mag + c.weapons[1].reserve > 0) { c.current = 1; c.swapT = 0.8f; c.RefreshWeaponMesh(); }

        // ---- revive a downed squadmate ----
        reviveTarget = null;
        if (c.squad != null && (!visible || bestD > 25f))
        {
            float reach = c.cls.cls == SoldierClass.Medic ? 35f : 15f;
            foreach (var m in c.squad.members)
                if (m != c && m.life == GcLife.Downed && Vector3.Distance(m.pos, c.pos) < reach) { reviveTarget = m; break; }
            if (reviveTarget == null && c.team == 0 && w.player != null && w.player.life == GcLife.Downed && Vector3.Distance(w.player.pos, c.pos) < reach) reviveTarget = w.player;
        }

        // ---- medkit, reload ----
        if (!visible && c.hp < c.maxHp * 0.45f && medT <= 0f) { w.UseMedkit(c); medT = 8f; }
        if (!visible && ws != null && !ws.def.UsesHeat && ws.mag < ws.def.mag * 0.35f) ws.StartReload(c.trait.reloadMult);

        // ---- grenade ----
        if (best != null && grenadeT <= 0f && c.grenades > 0 && bestD > 10f && bestD < 30f)
        {
            bool dug = w.Cover[w.TileOf(best.pos)] > 0.3f || best.stance != GcStance.Stand || w.time - seenAt > 1.5f;
            if (dug && Random.value < 0.5f)
            {
                var g = GcWeapons.Get(c.loadout.grenade == WeaponId.SmokeGrenade ? WeaponId.FragGrenade : c.loadout.grenade);
                Vector3 v = GcWorld.LobVelocity(c.Eye, best.pos + Vector3.up * 0.3f, Mathf.Clamp(bestD * 0.75f, 12f, 21f), g.gravity);
                w.Throw(c, g, v, Random.Range(0.5f, 1.2f));
                grenadeT = Random.Range(12f, 20f);
            }
        }

        // ---- where to go ----
        coverGoal = false;
        if (reviveTarget != null) { goal = reviveTarget.pos; hasGoal = true; state = "revive"; }
        else if (flankT > 0f) { goal = flankPos; hasGoal = true; state = "flank"; }
        else if ((visible || w.time - seenAt < 5f || c.suppression > 0.3f) && c.squad != null && (c.squad.rushT > 0f || (c.squad.pushing && c.squad.members.IndexOf(c) % 2 == c.squad.pushPhase)))
        {
            // Bounding (GcSquad.pushUnderFire): this half moves up to its slot, firing on the move; the other
            // half is in cover.
            goal = c.squad.Slot(c); hasGoal = true; inCover = false; coverHoldT = 0f;
            state = "push";
        }
        else if (visible || w.time - seenAt < 5f || c.suppression > 0.3f)
        {
            // In a fight: get into cover near here, facing the enemy.
            if (!inCover || coverHoldT <= 0f)
            {
                if (FindCover(visible ? targetPoint : (target != null ? target.pos : c.pos + c.Forward * 20f), out var cp))
                { goal = cp; hasGoal = true; coverGoal = true; coverHoldT = Random.Range(5f, 9f); }
                else if (visible && bestD > 70f) { goal = c.pos + (targetPoint - c.pos).normalized * 10f; hasGoal = true; }
                else hasGoal = false;
            }
            state = visible ? "engage" : "search";
        }
        else
        {
            goal = c.squad != null ? c.squad.Slot(c) : c.pos;
            hasGoal = true;
            inCover = false;
            state = "move";
        }
        if (hasGoal && Vector3.Distance(goal, c.pos) < 1.5f && coverGoal) inCover = true;

        // ---- stance ----
        float distGoal = hasGoal ? Vector3.Distance(goal, c.pos) : 0f;
        if (c.suppression > 0.6f && !hasGoal) c.wantStance = GcStance.Prone;
        else if ((inCover || (visible && distGoal < 2f)) && c.loadout.kit != InfantryKit.Powered) c.wantStance = c.suppression > 0.45f ? GcStance.Prone : GcStance.Crouch;
        else c.wantStance = GcStance.Stand;
        if (c.swimming) c.wantStance = GcStance.Stand;
        c.wantSprint = !visible && distGoal > 18f && reviveTarget == null;
        if (reviveTarget != null && distGoal > 6f) c.wantSprint = true;
        // Aim down sights to shoot at range (the AI never set `ads`, so every AI round went out with the hip
        // cone plus full bloom: 4-6 degrees, a few percent hits at 60 m).
        c.wantAds = visible && engageD > 12f && !c.wantSprint;

        // Aim error: re-rolled each think. Was 1.1 deg + 2.2 deg per 100 m + 1.8 deg on the move, on top of
        // the hip cone; now a trained shooter's drift that tightens while it stays on target, scaled by the
        // side's skill (test-battle difficulty).
        float spd = best != null ? new Vector2(best.vel.x, best.vel.z).magnitude : targetVehicle != null ? targetVehicle.Speed * 0.3f : 0f;
        // (Third Editor run: 6.4 % soldier accuracy on the beach with 381 rounds stopped by cover: tightened
        // toward ~12-20 % in the open.)
        float errDeg = (0.22f + (visible ? engageD * 0.0045f : 1.5f) + c.suppression * 1.9f + spd * 0.13f + (distGoal > 2f ? 0.45f : 0f))
                       * Mathf.Lerp(1f, 0.5f, Mathf.Clamp01(onTargetT / 3f)) * AimSkill[Mathf.Clamp(c.team, 0, 1)];
        errDir = Random.insideUnitSphere * errDeg;

        // Stuck: wiggle.
        if (hasGoal && distGoal > 2f && (c.pos - lastPos).sqrMagnitude < 0.04f) stuckT += 0.2f; else stuckT = 0f;
        lastPos = c.pos;
        // (No hop in low gravity: in the cargo hold a wiggle-jump left a soldier adrift for ~5 s.)
        if (stuckT > 1.6f) { goal = w.FindStand(c.pos + Random.insideUnitSphere * 8f, 10f); stuckT = 0f; c.wantJump = w.space == null || w.space.GravityScale(c.pos) > 0.9f; }

        // Route through doors (rooms only; open ground and FindPath-less spaces head straight for the goal).
        steerTo = goal;
        if (hasGoal && w.space != null)
        {
            hop.Clear();
            // FindPath from where we stand gives [near side of the first door, far side, ...] (or just the goal
            // when it is in this room). Head for the near side until we are at it or past it (nearer the far side
            // than the near side is), then for the far side; past the door, the next think starts from the new
            // room. (942ee4b used "first hop more than 2 m away": 2 m beyond the near side it was "more than 2 m
            // away" again, so soldiers turned back and oscillated a metre short of every door — the soak's endless
            // stuck re-plans.) The far side is never skipped while we are still on this side of the wall.
            if (w.space.FindPath(c.pos, goal, hop) && hop.Count > 0)
            {
                steerTo = hop[0];
                if (hop.Count > 1)
                {
                    Vector3 h = hop[0] - c.pos; h.y = 0f;
                    Vector3 toFar = hop[1] - c.pos; toFar.y = 0f;
                    Vector3 seg = hop[1] - hop[0]; seg.y = 0f;
                    if (h.sqrMagnitude < 1.5f * 1.5f || toFar.magnitude < seg.magnitude - 0.5f) steerTo = hop[1];
                }
            }
        }
    }

    /// The slot holding a rocket launcher with rounds left, or -1.
    int AtSlot()
    {
        for (int i = 0; i < c.weapons.Length; i++)
        {
            var ws = c.weapons[i];
            if (ws != null && ws.def.id == WeaponId.RocketLauncher && ws.mag + ws.reserve > 0) return i;
        }
        return -1;
    }

    Vector3 TargetPoint(Combatant t) => t.vehicle != null ? t.pos + Vector3.up * 1.6f : (Random.value < 0.15f ? t.Eye : t.Chest);

    bool FindCover(Vector3 enemy, out Vector3 best)
    {
        best = c.pos;
        float bestScore = -1f;
        float ts = BattlefieldScale.TileMetres;
        int cx = Mathf.FloorToInt((c.pos.x - w.d.origin.x) / ts), cz = Mathf.FloorToInt((c.pos.z - w.d.origin.z) / ts);
        float enemyDist = Vector3.Distance(c.pos, enemy);
        var cov = w.Cover;
        // Close-quarters squads (GcSquad.pushUnderFire) near the point they are taking or holding prefer cover
        // INSIDE its ring: a point is only taken (or kept contested) by standing in it.
        bool pull = false; Vector3 pullPos = Vector3.zero; float pullR2 = 0f;
        var sqd = c.squad;
        if (sqd != null && sqd.pushUnderFire)
        {
            var pts = w.objectives.points;
            if (sqd.order == SquadOrder.Hold) { pull = true; pullPos = sqd.orderPos; pullR2 = 8f * 8f; }
            else if (sqd.objective >= 0 && sqd.objective < pts.Count) { pull = true; pullPos = pts[sqd.objective].pos; float r = pts[sqd.objective].radius - 1f; pullR2 = r * r; }
            if (pull) { Vector3 dd = c.pos - pullPos; dd.y = 0f; if (dd.sqrMagnitude > 30f * 30f) pull = false; }
        }
        for (int dz = -7; dz <= 7; dz++)
            for (int dx = -7; dx <= 7; dx++)
            {
                int tx = cx + dx, tz = cz + dz;
                if (tx < 1 || tz < 1 || tx >= w.d.tilesX - 1 || tz >= w.d.tilesX - 1) continue;
                int i = tz * w.d.tilesX + tx;
                float cv = cov[i];
                Vector3 p = new Vector3(w.d.origin.x + (tx + 0.5f) * ts, 0f, w.d.origin.z + (tz + 0.5f) * ts);
                if (w.Blocked(p)) cv = 0f;
                if (w.space != null && (w.space.Snap(p, c.pos) - p).sqrMagnitude > 0.01f) continue;   // [ICombatSpace 2026-12-18] cover in this room only (not behind a bulkhead)
                // Next to a structure counts as hard cover.
                bool wall = false;
                if (cv < 0.5f)
                {
                    if (w.Blocked(p + (enemy - p).normalized * 2.2f) && !w.Blocked(p)) { wall = true; cv = 0.85f; }
                }
                if (cv < 0.25f) continue;
                p.y = w.GroundY(p);
                if (w.WaterDepth(p) > 0.6f) continue;
                float d = Vector3.Distance(p, c.pos);
                float closer = enemyDist - Vector3.Distance(p, enemy);
                float score = cv * 2f - d * 0.08f - Mathf.Max(0f, closer) * 0.05f + (wall ? 0.3f : 0f);
                if (pull) { Vector3 dp = p - pullPos; dp.y = 0f; if (dp.sqrMagnitude < pullR2) score += 0.6f; }
                if (score > bestScore) { bestScore = score; best = p; }
            }
        return bestScore > 0f;
    }

    // ---- steering (every step) -------------------------------------------------------------

    void Steer(float dt)
    {
        if (c.life != GcLife.Alive) { c.wishMove = Vector3.zero; c.trigger = false; return; }
        // Move.
        Vector3 move = Vector3.zero;
        if (hasGoal)
        {
            bool via = w.space != null && (steerTo - goal).sqrMagnitude > 0.01f;   // heading for a doorway on the way
            Vector3 to = (w.space != null ? steerTo : goal) - c.pos; to.y = 0f;
            float d = to.magnitude;
            if (d > 1.1f)
            {
                move = to / d;
                // Local avoidance: probe ahead, turn ±45 / ±90 if blocked.
                if (w.Blocked(c.pos + move * 2.2f) && !c.swimming)
                {
                    for (int k = 1; k <= 4; k++)
                    {
                        float ang = (k % 2 == 1 ? 1f : -1f) * (k <= 2 ? 45f : 90f);
                        Vector3 alt = Quaternion.Euler(0f, ang, 0f) * move;
                        if (!w.Blocked(c.pos + alt * 2.2f)) { move = alt; break; }
                    }
                }
                if (d < 3f && !via) move *= d / 3f;
            }
        }
        c.wishMove = move;

        // Revive.
        if (reviveTarget != null && reviveTarget.life == GcLife.Downed && Vector3.Distance(reviveTarget.pos, c.pos) < 2f)
        {
            c.wishMove = Vector3.zero;
            reviveTarget.reviveProgress += dt / Mathf.Max(0.5f, c.cls.reviveTime);
            if (reviveTarget.reviveProgress >= 1f) { w.Revive(c, reviveTarget); reviveTarget = null; }
            c.trigger = false;
            return;
        }

        // Aim and shoot.
        bool hasVehicle = targetVehicle != null && !targetVehicle.Dead;
        // [ICombatSpace 2026-12-18] in rooms, stop firing sooner once sight is lost (a door shut, a corner).
        bool hasTarget = hasVehicle || (target != null && target.life != GcLife.Dead && w.time - seenAt < (w.space != null ? 0.25f : 0.6f)) || (targetDeployable != null && targetDeployable.alive);
        c.ads = hasTarget && c.wantAds && c.swapT <= 0f && !c.sprinting;
        if (hasTarget)
        {
            Vector3 tp;
            if (hasVehicle)
            {
                var wsv = c.Weapon;
                float sp = wsv != null && wsv.def.Projectile && wsv.def.speed > 1f ? wsv.def.speed : 600f;
                float tt = Mathf.Min(3f, Vector3.Distance(targetVehicle.Centre, c.pos) / sp);
                tp = targetVehicle.Centre + targetVehicle.Velocity * tt;
            }
            else tp = targetDeployable != null ? targetDeployable.Centre : TargetPoint2(target);
            Vector3 muzzle = c.Muzzle;
            Vector3 dir = (tp - muzzle).normalized;
            dir = Quaternion.Euler(errDir.x, errDir.y, 0f) * dir;
            c.aimDir = Vector3.Slerp(c.aimDir, dir, Mathf.Clamp01(dt * 10f));
            float yawWant = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            c.yaw = Mathf.MoveTowardsAngle(c.yaw, yawWant, 400f * dt);
            c.pitch = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg;
            onTargetT += dt;
            bool facing = Mathf.Abs(Mathf.DeltaAngle(c.yaw, yawWant)) < 25f;
            var ws = c.Weapon;
            bool auto = ws != null && (ws.def.mode == GcFireMode.Auto || ws.def.mode == GcFireMode.Beam);
            if (!facing || ws == null) { c.trigger = false; return; }
            if (burstT > 0f) { burstT -= dt; c.trigger = auto || burstT > 0.04f; if (!auto && burstT <= 0.04f) c.trigger = false; }
            else if (pauseT > 0f) { pauseT -= dt; c.trigger = false; }
            else
            {
                burstT = auto ? Random.Range(0.25f, 0.75f) : 0.08f;
                pauseT = (auto ? Random.Range(0.35f, 0.9f) : Random.Range(0.3f, 0.75f) + ws.def.ShotInterval) * (1f + c.suppression);
                c.trigger = true;
            }
        }
        else
        {
            c.trigger = false;
            if (move.sqrMagnitude > 0.01f)
            {
                float yawWant = Mathf.Atan2(move.x, move.z) * Mathf.Rad2Deg;
                c.yaw = Mathf.MoveTowardsAngle(c.yaw, yawWant, 300f * dt);
                c.aimDir = c.Forward;
                c.pitch = 0f;
            }
        }
    }

    Vector3 TargetPoint2(Combatant t) => t.vehicle != null ? t.pos + Vector3.up * 1.6f : t.Chest + new Vector3(t.vel.x, 0f, t.vel.z) * Mathf.Min(0.3f, Vector3.Distance(t.pos, c.pos) / 400f);
}

/// Coarse A* over 8 m cells (4 x 4 tiles), allocation-free after the first call per field size.
public static class GcPath
{
    const int Cell = 4;
    static int n, size;
    static float[] g, cost;
    static int[] came, heap, stamp;
    static int heapCount, run;
    static BattlefieldData forData;

    static void Ensure(GcWorld w)
    {
        if (forData == w.d && cost != null) return;
        forData = w.d;
        size = Mathf.CeilToInt(w.d.tilesX / (float)Cell);
        n = size * size;
        g = new float[n]; cost = new float[n]; came = new int[n]; heap = new int[n * 4]; stamp = new int[n];
        float ts = BattlefieldScale.TileMetres;
        for (int cz = 0; cz < size; cz++)
            for (int cx = 0; cx < size; cx++)
            {
                int blocked = 0, water = 0, total = 0;
                for (int dz = 0; dz < Cell; dz++)
                    for (int dx = 0; dx < Cell; dx++)
                    {
                        int tx = cx * Cell + dx, tz = cz * Cell + dz;
                        if (tx >= w.d.tilesX || tz >= w.d.tilesX) continue;
                        total++;
                        Vector3 p = new Vector3(w.d.origin.x + (tx + 0.5f) * ts, 0f, w.d.origin.z + (tz + 0.5f) * ts);
                        if (w.Blocked(p)) blocked++;
                        else if (w.d.Has(tz * w.d.tilesX + tx, BattlefieldData.TileFlag.Water)) water++;
                    }
                float c = 1f;
                if (total == 0 || blocked > total * 0.55f) c = float.PositiveInfinity;
                else c += blocked / (float)total * 3f + water / (float)total * 2.5f;
                cost[cz * size + cx] = c;
            }
    }

    static int CellOf(GcWorld w, Vector3 p)
    {
        float m = BattlefieldScale.TileMetres * Cell;
        int cx = Mathf.Clamp((int)((p.x - w.d.origin.x) / m), 0, size - 1), cz = Mathf.Clamp((int)((p.z - w.d.origin.z) / m), 0, size - 1);
        return cz * size + cx;
    }

    static Vector3 CentreOf(GcWorld w, int i)
    {
        float m = BattlefieldScale.TileMetres * Cell;
        return w.OnGround(new Vector3(w.d.origin.x + (i % size + 0.5f) * m, 0f, w.d.origin.z + (i / size + 0.5f) * m));
    }

    static void Push(int i)
    {
        int k = heapCount++;
        heap[k] = i;
        while (k > 0) { int p = (k - 1) / 2; if (g[heap[p]] + H(heap[p]) <= g[heap[k]] + H(heap[k])) break; (heap[p], heap[k]) = (heap[k], heap[p]); k = p; }
    }
    static int goalCell;
    static float H(int i) { int dx = Mathf.Abs(i % size - goalCell % size), dz = Mathf.Abs(i / size - goalCell / size); return (dx + dz) * 0.95f; }
    static int Pop()
    {
        int top = heap[0];
        heap[0] = heap[--heapCount];
        int k = 0;
        while (true)
        {
            int l = k * 2 + 1, r = l + 1, m = k;
            if (l < heapCount && g[heap[l]] + H(heap[l]) < g[heap[m]] + H(heap[m])) m = l;
            if (r < heapCount && g[heap[r]] + H(heap[r]) < g[heap[m]] + H(heap[m])) m = r;
            if (m == k) break;
            (heap[m], heap[k]) = (heap[k], heap[m]); k = m;
        }
        return top;
    }

    /// Fill `outPath` with world waypoints from `from` to `to` (the goal itself last). Straight line if no path.
    public static bool Find(GcWorld w, Vector3 from, Vector3 to, List<Vector3> outPath)
    {
        outPath.Clear();
        if (w.space != null && w.space.FindPath(from, to, outPath)) return true;   // [ICombatSpace 2026-12-18] room-aware paths (station decks)
        Ensure(w);
        int s = CellOf(w, from), e = CellOf(w, to);
        goalCell = e;
        run++;
        heapCount = 0;
        g[s] = 0f; came[s] = -1; stamp[s] = run;
        Push(s);
        bool found = false;
        int iter = 0;
        while (heapCount > 0 && iter++ < n * 2)
        {
            int cur = Pop();
            if (cur == e) { found = true; break; }
            int cx = cur % size, cz = cur / size;
            for (int k = 0; k < 8; k++)
            {
                int dx = k < 3 ? k - 1 : k < 5 ? (k == 3 ? -1 : 1) : k - 6;
                int dz = k < 3 ? -1 : k < 5 ? 0 : 1;
                int nx = cx + dx, nz = cz + dz;
                if (nx < 0 || nz < 0 || nx >= size || nz >= size) continue;
                int ni = nz * size + nx;
                float c = cost[ni];
                if (float.IsInfinity(c) && ni != e) continue;
                float ng = g[cur] + (dx != 0 && dz != 0 ? 1.414f : 1f) * (float.IsInfinity(c) ? 1f : c);
                if (stamp[ni] == run && ng >= g[ni]) continue;
                stamp[ni] = run; g[ni] = ng; came[ni] = cur;
                if (heapCount < heap.Length) Push(ni);
            }
        }
        if (!found) { outPath.Add(to); return false; }
        for (int i = e; i >= 0 && i != s; i = came[i]) outPath.Add(CentreOf(w, i));
        outPath.Reverse();
        if (outPath.Count > 0) outPath[outPath.Count - 1] = to; else outPath.Add(to);
        return true;
    }
}

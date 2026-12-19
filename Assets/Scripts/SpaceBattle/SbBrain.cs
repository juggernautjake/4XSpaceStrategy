using UnityEngine;

// ============================================================================================
// SPACE BATTLE AI — fighter dogfighting, bomber runs, gunboat strafing, capital-ship broadsides, escorts,
// convoy freighters and boarding craft (2026-12-18)
//
// Jacob: "I want to be able to have space battles and space station takeovers..." — so the sky has to
// fight back: AI wingmen and enemies that dogfight like players do.
//
// Thinks at 5 Hz (staggered), steers every step with the same stick inputs a player has (SbMath.SteerToward),
// so an AI craft flies by exactly the rules the player's does.
//
//   FIGHTER / INTERCEPTOR   pick a target (orders first: the leader's target, whoever is on the leader, the
//                           nearest threat), PURSUE to its lead point (throttle matched behind it, boost when
//                           far), fire lasers inside a small cone, build a lock and loose a seeker; BREAK off
//                           (hard turn, boost) when about to overshoot or collide head-on; EVADE seekers locked
//                           on it (jink across the missile's line, flares inside 450 m); AVOID rocks and
//                           capital hulls ahead.
//   BOMBER                  attack RUNS on capital ships: approach a subsystem (shield generators first),
//                           hold the lock, loose torpedoes, egress at boost, swing round, repeat. Lasers at
//                           anything that crosses its nose.
//   GUNBOAT                 brawls with fighters; with none near it strafes capital turrets and generators
//                           (its ion cannon strips shields).
//   CAPITAL / FRIGATE       closes to broadside range of the enemy flagship (or station) and turns its side to
//                           it, throttled down; the turrets pick their own targets (SbWorld.Turrets); fires the
//                           spinal lance when the target drifts across its bow; launches fighters from a live
//                           hangar.
//   FREIGHTER               follows its convoy lane to the jump point.
//   BOARDING CRAFT          flies to its breach point, dodging.
// Orders (SbOrder) from the player: AttackMyTarget, CoverMe, Regroup, Subsystems, Free.
// ============================================================================================
/// 2026-12-18 strategic battles: an RTS order from the command view (StrategicBattle / SbCommand). It wins
/// over the brain's own choices; None = the brain fights as it likes (its SbOrder still applies).
public enum SbCmd { None, Move, Attack, Hold, Retreat }

public sealed class SbBrain
{
    public enum Role { Fighter, Bomber, Gunboat, Capital, Station, Freighter, Boarding }
    public readonly Role role;
    readonly SbShip s;
    float thinkT, breakT, missileT, flareT, jinkSeed, egressT;
    Vector3 goalDir, breakDir;
    float throttle = 1f;
    bool boost, fire, fire2;
    public string state = "idle";
    public Vector3 waypoint;            // freighters / boarding craft
    public bool hasWaypoint;
    public SbShip leader;               // wingmen fly with this ship (the player)
    SbShip threat; float threatT;

    // ---- RTS orders (2026-12-18 strategic battles) ----
    public SbCmd cmd = SbCmd.None;
    public Vector3 cmdPoint;            // Move: where to; Hold: the spot it keeps
    public SbShip cmdTarget;            // Attack: whom
    public const float HoldLeash = 900f;   // a craft on Hold fights only this far from its spot

    public SbBrain(SbShip ship, Role r)
    {
        s = ship; role = r;
        thinkT = Random.value * 0.2f;
        jinkSeed = Random.value * 100f;
        missileT = Random.Range(2f, 5f);
    }

    public static Role RoleFor(SbHull h)
    {
        switch (h)
        {
            case SbHull.Bomber: return Role.Bomber;
            case SbHull.Gunboat: return Role.Gunboat;
            case SbHull.Capital: case SbHull.Frigate: return Role.Capital;
            case SbHull.Station: case SbHull.MiningRig: return Role.Station;
            case SbHull.Freighter: return Role.Freighter;
            case SbHull.BoardingCraft: return Role.Boarding;
            default: return Role.Fighter;
        }
    }

    public void Hurt(SbShip src)
    {
        if (src == null || src.team == s.team) return;
        threat = src; threatT = 4f;
        if (role == Role.Fighter && (s.target == null || s.target.Capital) && src.Small) s.target = src;
    }

    public void Step(SbWorld w, float dt)
    {
        thinkT -= dt; threatT -= dt;
        if (thinkT <= 0f) { thinkT = 0.2f; Think(w); }
        Steer(w, dt);
    }

    // =========================================================================================
    // thinking
    // =========================================================================================

    void Think(SbWorld w)
    {
        if (cmd != SbCmd.None && ThinkCommand(w)) { if (cmd != SbCmd.Retreat) Avoid(w); return; }
        switch (role)
        {
            case Role.Bomber: ThinkBomber(w); break;
            case Role.Capital: ThinkCapital(w); break;
            case Role.Station: ThinkStation(w); break;
            case Role.Freighter: ThinkFreighter(w); break;
            case Role.Boarding: ThinkBoarding(w); break;
            default: ThinkFighter(w, role == Role.Gunboat); break;
        }
        // A craft holding a spot does not chase past its leash.
        if (cmd == SbCmd.Hold)
        {
            Vector3 back = cmdPoint - s.pos;
            if (back.magnitude > (s.Small ? HoldLeash : 300f)) { goalDir = back.normalized; state = "returning to hold"; if (s.Capital) throttle = 0.6f; }
        }
        // Rocks and hulls ahead win over everything.
        Avoid(w);
    }

    /// An RTS order. True = handled (skip the role's own thinking this tick).
    bool ThinkCommand(SbWorld w)
    {
        switch (cmd)
        {
            case SbCmd.Retreat:
            {
                // Straight out of the arena, by the nearest edge (the side's own if it is at the centre).
                Vector3 off = s.pos - w.origin; off.y *= 0.3f;
                Vector3 outDir = off.sqrMagnitude > 400f * 400f ? off.normalized : (s.team == 0 ? Vector3.back : Vector3.forward);
                goalDir = outDir; throttle = 1f; boost = s.boostFuel > 0.2f; fire = false; fire2 = false;
                state = "retreating";
                return true;
            }
            case SbCmd.Move:
            {
                Vector3 to = cmdPoint - s.pos;
                float d = to.magnitude;
                float arrive = s.Small ? 140f : Mathf.Max(200f, s.boundR * 0.6f);
                if (d < arrive) { cmd = SbCmd.Hold; state = "holding"; return false; }
                goalDir = to / d; throttle = s.Small ? 0.85f : 1f; boost = s.Small && d > 2000f && s.boostFuel > 0.5f;
                // Small craft shoot what crosses the nose on the way; capital turrets aim themselves.
                fire = false; fire2 = false;
                if (s.Small && s.target != null && s.target.alive && !s.target.dying)
                {
                    Vector3 tt = s.target.pos - s.pos;
                    fire = Vector3.Angle(s.Fwd, tt) < 4f && tt.magnitude < 1200f && s.heat < 0.85f;
                }
                state = "moving";
                if (s.Capital) Launch(w);
                return true;
            }
            case SbCmd.Attack:
                if (cmdTarget == null || !cmdTarget.alive || cmdTarget.dying || cmdTarget.jumped) { cmd = SbCmd.None; cmdTarget = null; return false; }
                s.target = cmdTarget;
                if (s.Capital && cmdTarget.Small)
                {
                    // A capital cannot dogfight: close on it and let the turrets work.
                    Vector3 tt = cmdTarget.pos - s.pos;
                    goalDir = tt.magnitude > 1200f ? tt.normalized : s.Fwd; throttle = tt.magnitude > 1200f ? 1f : 0.3f;
                    state = "attacking " + cmdTarget.name;
                    return true;
                }
                return false;   // the role's own attack logic, on this target
            case SbCmd.Hold:
                if (s.Capital)
                {
                    Vector3 back = cmdPoint - s.pos;
                    goalDir = back.magnitude > 250f ? back.normalized : s.Fwd;
                    throttle = back.magnitude > 250f ? 0.5f : 0f;
                    state = "holding";
                    // The lance still fires across the bow.
                    var t = s.target;
                    if (t == null || !t.alive || t.dying) { s.target = NearestEnemy(w, false, true, 5000f); t = s.target; }
                    fire2 = s.spec.spinal > 0f && t != null && s.lanceCool <= 0f && Vector3.Angle(s.Fwd, t.pos - s.pos) < 9f;
                    return true;
                }
                // Small craft: fight only what comes inside the leash (the Think tail pulls them back).
                if (s.target != null && (s.target.pos - cmdPoint).sqrMagnitude > HoldLeash * HoldLeash * 1.6f) s.target = null;
                if (s.target == null) s.target = NearestEnemyNear(w, cmdPoint, HoldLeash * 1.2f);
                if (s.target == null)
                {
                    state = "holding";
                    Vector3 back = cmdPoint - s.pos;
                    goalDir = back.magnitude > 200f ? back.normalized : Quaternion.AngleAxis(35f, Vector3.up) * s.Fwd;
                    throttle = 0.5f; boost = false; fire = false; fire2 = false;
                    return true;
                }
                return false;
        }
        return false;
    }

    SbShip NearestEnemyNear(SbWorld w, Vector3 at, float r)
    {
        SbShip best = null; float bd = r * r;
        for (int i = 0; i < w.ships.Count; i++)
        {
            var o = w.ships[i];
            if (!o.alive || o.dying || o.team == s.team || o.jumped) continue;
            float d = (o.pos - at).sqrMagnitude;
            if (d < bd) { bd = d; best = o; }
        }
        return best;
    }

    SbShip NearestEnemy(SbWorld w, bool smallOnly, bool capitalOnly, float maxD = 1e9f)
    {
        SbShip best = null; float bd = maxD * maxD;
        for (int i = 0; i < w.ships.Count; i++)
        {
            var o = w.ships[i];
            if (!o.alive || o.dying || o.team == s.team || o.jumped) continue;
            if (smallOnly && !o.Small) continue;
            if (capitalOnly && !o.Capital) continue;
            float d = (o.pos - s.pos).sqrMagnitude;
            if (d < bd) { bd = d; best = o; }
        }
        return best;
    }

    /// The enemy craft chasing `who` (closest one pointing at it).
    SbShip OnTail(SbWorld w, SbShip who)
    {
        if (who == null) return null;
        SbShip best = null; float bd = 1500f * 1500f;
        for (int i = 0; i < w.ships.Count; i++)
        {
            var o = w.ships[i];
            if (!o.alive || o.dying || o.team == s.team || !o.Small) continue;
            float d = (o.pos - who.pos).sqrMagnitude;
            if (d > bd) continue;
            if (o.target == who || Vector3.Dot(o.Fwd, (who.pos - o.pos).normalized) > 0.8f) { bd = d; best = o; }
        }
        return best;
    }

    bool IncomingMissile(SbWorld w, out Vector3 from, out float dist)
    {
        from = Vector3.zero; dist = float.MaxValue;
        for (int i = 0; i < SbWorld.MaxRounds; i++)
        {
            ref var r = ref w.rounds[i];
            if (!r.on || r.homing != s) continue;
            float d = (r.pos - s.pos).magnitude;
            if (d < dist) { dist = d; from = r.pos; }
        }
        return dist < 1400f;
    }

    void ThinkFighter(SbWorld w, bool gunboat)
    {
        // Orders and target choice.
        var lead = leader != null && leader.alive && !leader.dying ? leader : null;
        switch (s.order)
        {
            case SbOrder.AttackMyTarget:
                if (lead != null && lead.target != null) s.target = lead.target; break;
            case SbOrder.CoverMe:
                { var t = OnTail(w, lead ?? s.ward); if (t != null) s.target = t; break; }
            case SbOrder.Subsystems:
                if (s.target == null || !s.target.Capital) s.target = NearestEnemy(w, false, true); break;
        }
        if (s.ward != null && s.ward.alive && s.order == SbOrder.Free)
        {
            var t = OnTail(w, s.ward);
            if (t != null && (s.target == null || (s.target.pos - s.pos).sqrMagnitude > 900f * 900f)) s.target = t;
        }
        if (threatT > 0f && threat != null && threat.alive && s.target == null) s.target = threat;
        if (s.target == null || !s.target.alive || s.target.dying)
        {
            s.target = NearestEnemy(w, true, false, 4000f);
            if (s.target == null) s.target = NearestEnemy(w, false, false);
        }
        if (gunboat && s.target != null && s.target.Capital) s.targetSub = SbWorld.PickSub(s.target, s.targetSub);
        else if (s.target != null && s.target.Capital) s.targetSub = SbWorld.PickSub(s.target, -1);

        // Evade a seeker.
        if (IncomingMissile(w, out Vector3 mFrom, out float mDist))
        {
            state = "evade";
            Vector3 away = (s.pos - mFrom).normalized;
            Vector3 across = Vector3.Cross(away, s.Up).normalized;
            float jink = Mathf.Sin(w.time * 2.3f + jinkSeed) > 0f ? 1f : -1f;
            goalDir = (across * jink + away * 0.4f + s.Up * Mathf.Cos(w.time * 1.7f + jinkSeed) * 0.6f).normalized;
            throttle = 1f; boost = mDist < 900f; fire = false; fire2 = false;
            if (mDist < 450f && s.flares > 0 && flareT <= 0f) { s.ctl.flare = true; flareT = 3f; }
            flareT -= 0.2f;
            return;
        }
        flareT -= 0.2f;

        // Regroup: fly with the leader.
        if (s.order == SbOrder.Regroup && lead != null)
        {
            state = "regroup";
            Vector3 slot = lead.pos - lead.Fwd * 40f + lead.Right * ((s.id % 2 == 0 ? 1f : -1f) * (25f + (s.id % 3) * 15f)) + lead.Up * 6f;
            Vector3 to = slot - s.pos;
            goalDir = to.magnitude > 60f ? to.normalized : lead.Fwd;
            throttle = Mathf.Clamp01(to.magnitude / 200f + Vector3.Dot(lead.vel, s.Fwd) / Mathf.Max(1f, s.spec.maxSpeed));
            boost = to.magnitude > 600f; fire = false; fire2 = false;
            return;
        }

        var t2 = s.target;
        if (t2 == null)
        {
            state = "patrol";
            Vector3 home = (lead != null ? lead.pos : w.origin) - s.pos;
            goalDir = home.magnitude > 600f ? home.normalized : Quaternion.AngleAxis(25f, Vector3.up) * s.Fwd;
            throttle = 0.6f; boost = false; fire = false; fire2 = false;
            return;
        }
        Vector3 aim = SbMath.Lead(s.pos, s.vel, t2, s.targetSub, SbSpecs.Laser.speed);
        Vector3 toT = aim - s.pos;
        float dist = toT.magnitude;
        float angle = Vector3.Angle(s.Fwd, toT);
        // Break: too close and closing, or overshooting.
        float closing = -Vector3.Dot(t2.vel - s.vel, toT / Mathf.Max(1f, dist));
        float minD = t2.Capital ? t2.boundR * 0.35f + 120f : 90f;
        if (breakT > 0f)
        {
            breakT -= 0.2f;
            state = "break";
            goalDir = breakDir; throttle = 1f; boost = true; fire = false;
            return;
        }
        if (dist < minD && (closing > 30f || angle > 60f))
        {
            breakT = t2.Capital ? 3f : 1.4f;
            breakDir = (Vector3.Cross(toT, s.Right).normalized + s.Up * 0.5f + Random.insideUnitSphere * 0.3f).normalized;
            if (t2.Capital) breakDir = ((s.pos - t2.pos).normalized + Random.insideUnitSphere * 0.4f).normalized;
            return;
        }
        state = "pursue";
        goalDir = toT / Mathf.Max(1f, dist);
        // Match speed behind the target; full throttle to close.
        if (t2.Small && dist < 450f && angle < 40f) throttle = Mathf.Clamp01(Vector3.Dot(t2.vel, s.Fwd) / Mathf.Max(1f, s.spec.maxSpeed) + (dist - 180f) / 600f);
        else throttle = 1f;
        boost = dist > 1400f && s.boostFuel > 0.4f;
        var main = gunboat ? s.Gun(SbWeaponKind.Cannon) : s.Gun(SbWeaponKind.Laser);
        float range = main != null ? main.spec.range : 1200f;
        fire = angle < (t2.Capital ? 6f : 3.5f) && dist < range && s.heat < 0.85f;
        // Ion for shields.
        if (gunboat && t2.shield > 0.5f && angle < 4f && dist < SbSpecs.Ion.range) fire = true;
        missileT -= 0.2f;
        fire2 = false;
        var guided = s.Guided();
        if (guided != null && guided.ammo != 0 && s.locked && missileT <= 0f) { fire2 = true; missileT = Random.Range(5f, 9f); }
        var rockets = s.Gun(SbWeaponKind.Missile);
        if (gunboat && rockets != null && !rockets.spec.Guided && rockets.ammo != 0 && angle < 4f && dist < 900f && t2.Capital && missileT <= 0f) { fire2 = true; missileT = 4f; }
    }

    void ThinkBomber(SbWorld w)
    {
        if (IncomingMissile(w, out Vector3 mFrom, out float mDist) && mDist < 600f)
        {
            state = "evade";
            Vector3 away = (s.pos - mFrom).normalized;
            goalDir = (Vector3.Cross(away, s.Up).normalized + away * 0.5f).normalized;
            throttle = 1f; boost = true; fire = false; fire2 = false;
            if (s.flares > 0 && flareT <= 0f) { s.ctl.flare = true; flareT = 2.5f; }
            flareT -= 0.2f;
            return;
        }
        flareT -= 0.2f;
        if (s.order == SbOrder.AttackMyTarget && leader != null && leader.target != null && leader.target.Capital) s.target = leader.target;
        if (s.target == null || !s.target.alive || s.target.dying || !s.target.Capital) s.target = NearestEnemy(w, false, true);
        var t = s.target;
        if (t == null) { ThinkFighter(w, false); return; }
        int want = s.order == SbOrder.AttackMyTarget && leader != null && leader.target == t ? leader.targetSub : -1;
        s.targetSub = SbWorld.PickSub(t, want);
        Vector3 aim = t.AimPoint(s.targetSub);
        Vector3 toT = aim - s.pos;
        float dist = toT.magnitude;
        if (egressT > 0f)
        {
            egressT -= 0.2f;
            state = "egress";
            goalDir = breakDir; throttle = 1f; boost = true; fire = false; fire2 = false;
            return;
        }
        state = "attack run";
        goalDir = toT / Mathf.Max(1f, dist);
        throttle = dist > 1800f ? 1f : 0.75f;
        boost = dist > 2600f;
        fire = Vector3.Angle(s.Fwd, toT) < 5f && dist < 1100f;
        missileT -= 0.2f;
        var torp = s.Guided();
        fire2 = torp != null && torp.ammo != 0 && s.locked && missileT <= 0f;
        if (fire2) missileT = 1.8f;
        if (dist < t.boundR * 0.25f + 260f || (torp != null && torp.ammo == 0 && dist < 900f))
        {
            egressT = 5f;
            breakDir = ((s.pos - t.pos).normalized + t.Up * 0.4f + Random.insideUnitSphere * 0.4f).normalized;
            if (torp != null && torp.ammo == 0 && (w.Rearm == null || w.Rearm(s, torp))) torp.ammo = 4;   // a rearm between runs (sandbox; a strategic battle pays for it in supply)
        }
    }

    void ThinkCapital(SbWorld w)
    {
        var t = s.target;
        if (t == null || !t.alive || t.dying || !t.Capital)
        {
            // The biggest enemy hull in the fight.
            SbShip best = null; float score = float.MaxValue;
            for (int i = 0; i < w.ships.Count; i++)
            {
                var o = w.ships[i];
                if (!o.alive || o.dying || o.team == s.team || !o.Capital || o.jumped) continue;
                float sc = (o.pos - s.pos).magnitude / (o.spec.hp / 1000f);
                if (sc < score) { score = sc; best = o; }
            }
            s.target = best; t = best;
        }
        if (t == null)
        {
            // 2026-12-18 (strategic battle play-test: frigates sat "holding" while enemy craft were left): no hull
            // worth a broadside left — close on the nearest enemy craft so the flak and point defence reach it,
            // then circle it at flak range.
            var any = NearestEnemy(w, false, false);
            if (any == null) { state = "holding"; goalDir = s.Fwd; throttle = 0.2f; return; }
            s.target = any;
            Vector3 to = any.pos - s.pos;
            float d = to.magnitude;
            if (d > 900f) { state = "closing on craft"; goalDir = to / Mathf.Max(1f, d); throttle = 1f; }
            else { state = "engaging craft"; goalDir = Vector3.Cross(Vector3.up, to / Mathf.Max(1f, d)).normalized; throttle = 0.35f; }
            Launch(w);
            return;
        }
        s.targetSub = SbWorld.PickSub(t, s.targetSub);
        Vector3 toT = t.pos - s.pos;
        float dist = toT.magnitude;
        float want = s.hull == SbHull.Frigate ? 1300f : 1700f;
        if (dist > want + 700f) { state = "closing"; goalDir = toT / dist; throttle = 1f; }
        else
        {
            // Broadside: put the target abeam on the side with more live batteries.
            int port = 0, star = 0;
            foreach (var g in s.guns) if (g.IsTurret && g.spec.kind == SbWeaponKind.Battery && (g.sub < 0 || s.subs[g.sub].alive)) { if (g.side.x < 0f) port++; else star++; }
            float side = star >= port ? 1f : -1f;
            Vector3 flat = Vector3.ProjectOnPlane(toT, Vector3.up).normalized;
            goalDir = Vector3.Cross(Vector3.up, flat) * -side;   // forward such that the target is on `side`
            if (dist < want - 500f) goalDir = (goalDir - flat * 0.5f).normalized;
            state = side > 0f ? "broadside (starboard)" : "broadside (port)";
            throttle = 0.35f;
        }
        // Lance: fire when the target crosses the bow.
        if (s.spec.spinal > 0f && s.lanceCool <= 0f && Vector3.Angle(s.Fwd, toT) < 9f && dist < SbSpecs.Lance.range) fire2 = true;
        else if (!s.lanceCharging) fire2 = false;
        Launch(w);
    }

    void ThinkStation(SbWorld w)
    {
        state = "fortress";
        if (s.target == null || !s.target.alive || s.target.dying) s.target = NearestEnemy(w, false, true);
        Launch(w);
    }

    void Launch(SbWorld w)
    {
        if (!s.launchesFighters || !s.HasLive(SbSubKind.Hangar)) return;
        s.hangarT -= 0.2f;
        if (s.hangarT > 0f) return;
        s.hangarT = s.hull == SbHull.Station ? 14f : 18f;
        if (w.mode != null && !w.mode.AllowLaunch(w, s)) return;
        int own = 0;
        for (int i = 0; i < w.ships.Count; i++) if (w.ships[i].alive && w.ships[i].team == s.team && w.ships[i].Small) own++;
        if (own >= (w.mode != null ? w.mode.FighterCap(s.team) : 12)) return;
        Vector3 mouth = s.World(s.hangarMouth);
        Vector3 outDir = (mouth - s.pos).normalized;
        var hull = Random.value < 0.25f ? SbHull.Interceptor : (Random.value < 0.2f ? SbHull.Bomber : SbHull.Fighter);
        var f = w.Spawn(hull, s.team, mouth - w.origin + outDir * 20f, Quaternion.LookRotation(outDir, s.Up));
        f.brain = new SbBrain(f, RoleFor(hull));
        f.speed = f.spec.maxSpeed; f.vel = outDir * f.speed;
        w.fx.Flash(mouth, 30f, new Color(1.6f, 1.4f, 1f), 0.3f);
        w.AddFeed($"{s.name} launches a {f.spec.Name(f.team)}", s.team == 0 ? new Color(0.6f, 0.8f, 1f) : new Color(1f, 0.6f, 0.5f));
    }

    void ThinkFreighter(SbWorld w)
    {
        state = "convoy";
        if (hasWaypoint)
        {
            Vector3 to = waypoint - s.pos;
            goalDir = to.normalized; throttle = 1f;
        }
        else { goalDir = s.Fwd; throttle = 0.6f; }
    }

    void ThinkBoarding(SbWorld w)
    {
        state = "boarding run";
        if (!hasWaypoint) { ThinkFighter(w, false); return; }
        Vector3 to = waypoint - s.pos;
        float d = to.magnitude;
        goalDir = to / Mathf.Max(1f, d);
        // Weave on the way in; slow for the last stretch.
        if (d > 500f) goalDir = (goalDir + s.Right * Mathf.Sin(w.time * 1.3f + jinkSeed) * 0.25f).normalized;
        throttle = d > 600f ? 1f : Mathf.Clamp(d / 600f, 0.15f, 1f);
        boost = d > 1500f;
        fire = false; fire2 = false;
    }

    void Avoid(SbWorld w)
    {
        if (!s.Small && role != Role.Capital) return;
        float look = s.Small ? Mathf.Max(200f, s.speed * 2.2f) : 900f;
        Vector3 dir = s.vel.sqrMagnitude > 1f ? s.vel.normalized : s.Fwd;
        if (w.rocks != null && w.rocks.Ahead(s.pos, dir, look, s.spec.radius * 2.5f + (s.Capital ? s.spec.radius : 0f), out Vector3 c, out float r))
        {
            Vector3 off = s.pos + dir * Vector3.Dot(c - s.pos, dir) - c;
            if (off.sqrMagnitude < 1f) off = s.Up;
            goalDir = (goalDir * 0.3f + off.normalized * 1.2f).normalized;
            if (s.Small) state += " +avoid";
        }
        if (!s.Small) return;
        for (int i = 0; i < w.ships.Count; i++)
        {
            var o = w.ships[i];
            if (!o.alive || !o.Capital || o == s) continue;
            if (!SbMath.RaySphere(s.pos, dir, o.pos, o.boundR * 0.55f + 30f, look, out float t)) continue;
            Vector3 hitP = s.pos + dir * t;
            if (o.Surface(hitP, out Vector3 n) > 60f) continue;
            Vector3 off = Vector3.ProjectOnPlane(s.pos - o.pos, dir);
            if (off.sqrMagnitude < 1f) off = o.Up;
            goalDir = (goalDir * 0.2f + off.normalized * 1.4f).normalized;
            state += " +avoid hull";
            break;
        }
    }

    // =========================================================================================
    // steering (every step)
    // =========================================================================================

    void Steer(SbWorld w, float dt)
    {
        var c = s.ctl;
        bool flare = c.flare;
        c = default;
        c.flare = flare && s.flares > 0;
        // Off the edge of the arena: come back.
        Vector3 off = s.pos - w.origin;
        Vector3 dir = goalDir;
        if (off.magnitude > w.arenaR * 0.95f && cmd != SbCmd.Retreat) dir = (-off.normalized + dir * 0.3f).normalized;
        if (dir.sqrMagnitude < 1e-4f) dir = s.Fwd;
        SbMath.SteerToward(s, dir, ref c, s.Small ? 3.2f : 2.5f, s.Small);
        c.throttle = throttle;
        c.boost = boost;
        c.drift = s.Small && state == "pursue" && Vector3.Angle(s.Fwd, dir) > 70f && s.target != null && (s.target.pos - s.pos).sqrMagnitude < 300f * 300f;
        c.fire1 = fire;
        c.fire2 = fire2;
        c.fire2Down = fire2;
        if (role == Role.Capital || role == Role.Station)
        {
            // The turrets aim themselves; the lance is held to charge.
            c.fire1 = false; c.fire2 = fire2; c.fire2Down = false;
        }
        else if (fire2) fire2 = false;   // one launch per decision
        s.ctl = c;
        if (flare) s.ctl.flare = true;
        // Flares are a one-shot.
        if (c.flare && s.flareCool > 0f) s.ctl.flare = false;
    }
}

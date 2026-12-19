using System;
using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// CALL-INS — ordnance from the fleet in orbit (2026-12-18, G6 direct control; design §5 "Orbital strikes
// from ships in orbit ... powerful, delayed")
//
// Jacob: "...call-ins" (the original brief) and "We need ... ordinance": "orbital strike, orbital laser,
// artillery barrage, cluster bomb, smoke screen, supply drop, reinforcement pod, vehicle drop".
//
// Our take: the ships of YOUR fleet in orbit answer a soldier's beacon. Hold Left Ctrl to open the call-in
// panel, then key the call-in's code on the arrows / WASD (each has its own sequence) or press 1-4 for
// the loadout's four ordnance slots. The beacon is then in hand: left-click throws it (right-click puts it
// away). Where it lands a light column stands for the call-in's delay, then:
//   Orbital strike      one shell from orbit: 16 m blast that levels anything.
//   Orbital lance       an 8 s beam from orbit that walks onto the nearest enemies.
//   Artillery barrage   14 shells over 7 s within 18 m.
//   Cluster bomb        18 bomblets in a 40 m line from you to the beacon.
//   Smoke screen        a 36 m wall of smoke across the line from you to the beacon.
//   Supply drop         a drop pod with an ammo crate; +20 supply.
//   Reinforcements      a drop pod: you (if dead) and your fallen squadmates come down in it.
//   Sentry drop         a drop pod that unfolds an MG sentry.
//   Vehicle drop        a drop pod with the loadout's vehicle (DrivableRegistry.Factory, set by the vehicle
//                       work; until then it reports that no factory is registered and refunds the cooldown).
// Each has a cooldown and a supply cost. AVAILABILITY HOOK: GcCallIns.OrbitAvailable(kind, team) decides
// whether the fleet overhead can answer (null = always; the 4X layer will tie it to ships in orbit with
// Bombard weapons); GcCallIns.ShipsInOrbit(team) feeds the HUD line.
// ============================================================================================
public sealed class CallInDef
{
    public CallInKind kind;
    public string name, combo, blurb;
    public float delay, cooldown, supply;
    public Color colour;
}

public sealed class GcCallIns
{
    static Dictionary<CallInKind, CallInDef> defs;
    public static readonly CallInKind[] AllKinds = (CallInKind[])Enum.GetValues(typeof(CallInKind));
    public static readonly string[] VehicleKinds = System.Enum.GetNames(typeof(VehicleKind));   // the vehicle work's kinds (VehicleCatalog.TryParse)

    /// Hook for the 4X layer: can the fleet over this battle answer this call-in for this side?
    public static Func<CallInKind, int, bool> OrbitAvailable;
    /// Hook for the HUD: how many friendly ships are in orbit (-1 = unknown).
    public static Func<int, int> ShipsInOrbit;

    readonly GcWorld w;
    readonly float[,] cooldownUntil;
    WeaponDef beaconDef;

    struct Laser { public Vector3 pos; public float until, tickT; public int team; public Combatant owner; }
    struct Barrage { public Vector3 at, from; public int left; public float nextT, interval; public int team; public Combatant owner; public CallInKind kind; public Vector3 dir; public int index; }
    readonly List<Laser> lasers = new List<Laser>(4);
    readonly List<Barrage> barrages = new List<Barrage>(8);
    public int executed;

    public GcCallIns(GcWorld world)
    {
        w = world;
        cooldownUntil = new float[2, AllKinds.Length];
    }

    public static CallInDef Def(CallInKind k)
    {
        if (defs == null)
        {
            defs = new Dictionary<CallInKind, CallInDef>();
            void A(CallInKind k2, string n, string combo, float delay, float cd, float sup, Color col, string blurb)
                => defs[k2] = new CallInDef { kind = k2, name = n, combo = combo, delay = delay, cooldown = cd, supply = sup, colour = col, blurb = blurb };
            A(CallInKind.OrbitalStrike, "Orbital strike", "URDDR", 4f, 90f, 6f, new Color(1f, 0.35f, 0.2f), "One shell from orbit: a 16 m blast.");
            A(CallInKind.OrbitalLaser, "Orbital lance", "RDURD", 3f, 150f, 8f, new Color(1f, 0.2f, 0.6f), "8 s beam that walks onto enemies.");
            A(CallInKind.Artillery, "Artillery barrage", "DURRD", 3f, 100f, 6f, new Color(1f, 0.6f, 0.2f), "14 shells over 7 s within 18 m.");
            A(CallInKind.ClusterBomb, "Cluster bomb", "ULRDD", 2.5f, 80f, 5f, new Color(1f, 0.8f, 0.2f), "18 bomblets along the throw line.");
            A(CallInKind.SmokeScreen, "Smoke screen", "DDUL", 1.5f, 40f, 2f, new Color(0.8f, 0.8f, 0.8f), "A 36 m wall of smoke.");
            A(CallInKind.SupplyDrop, "Supply drop", "DDUR", 3f, 70f, 0f, new Color(0.3f, 1f, 0.4f), "Ammo crate in a drop pod; +20 supply.");
            A(CallInKind.Reinforcement, "Reinforcements", "URDLU", 2f, 60f, 4f, new Color(0.3f, 0.6f, 1f), "Drop pod with you and fallen squadmates.");
            A(CallInKind.SentryDrop, "Sentry drop", "DURL", 3f, 90f, 4f, new Color(0.9f, 0.9f, 0.3f), "Drop pod with an MG sentry.");
            A(CallInKind.VehicleDrop, "Vehicle drop", "DLDRU", 5f, 180f, 10f, new Color(0.4f, 0.9f, 1f), "Drop pod with your loadout's vehicle.");
        }
        return defs[k];
    }

    public static string ComboArrows(string combo)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char ch in combo) sb.Append(ch == 'U' ? "↑" : ch == 'D' ? "↓" : ch == 'L' ? "←" : "→");
        return sb.ToString();
    }

    public float CooldownLeft(CallInKind k, int team) => Mathf.Max(0f, cooldownUntil[Mathf.Clamp(team, 0, 1), (int)k] - w.time);

    public bool Ready(CallInKind k, int team, out string why)
    {
        why = "";
        float cd = CooldownLeft(k, team);
        if (cd > 0f) { why = $"cooling down {cd:0}s"; return false; }
        var d = Def(k);
        if (team == 0 && w.supply[0] < d.supply) { why = "not enough supply"; return false; }
        if (OrbitAvailable != null && !OrbitAvailable(k, team)) { why = "no ship in orbit can answer"; return false; }
        return true;
    }

    void Spend(CallInKind k, int team)
    {
        var d = Def(k);
        cooldownUntil[Mathf.Clamp(team, 0, 1), (int)k] = w.time + d.cooldown;
        if (team == 0) w.supply[0] = Mathf.Max(0f, w.supply[0] - d.supply);
    }

    /// Throw a beacon for a call-in from a soldier's hand. False if it is not ready.
    public bool ThrowBeacon(Combatant c, CallInKind k, Vector3 velocity)
    {
        if (!Ready(k, c.team, out string why)) { if (c.isPlayer) w.Message($"{Def(k).name}: {why}"); return false; }
        if (beaconDef == null)
        {
            beaconDef = GcWeapons.Get(WeaponId.ImpactGrenade).Clone();
            beaconDef.splashDamage = 0f; beaconDef.fuse = 0f; beaconDef.bounce = false; beaconDef.name = "Beacon";
        }
        Spend(k, c.team);
        Vector3 from = c.Eye + c.Forward * 0.4f;
        int i = w.SpawnProjectile(beaconDef, from, velocity, c.team, c, null, null, (int)k + 1);
        if (i >= 0) w.proj[i].beaconFrom = c.pos;
        GcAudio.Shot(beaconDef, from, c.isPlayer);
        w.AddFeed($"{c.name} called {Def(k).name}", w.teamColor[c.team]);
        return true;
    }

    /// Put a beacon straight down at a point (tests, AI). Spends the cooldown unless `free`.
    public bool PlaceBeacon(CallInKind k, Vector3 at, Vector3 from, int team, Combatant owner, bool free = false)
    {
        if (!free && !Ready(k, team, out _)) return false;
        if (!free) Spend(k, team);
        BeaconLanded((int)k, w.OnGround(at) + Vector3.up * 0.05f, from, team, owner);
        return true;
    }

    public void BeaconLanded(int kind, Vector3 pos, Vector3 from, int team, Combatant owner)
    {
        var k = (CallInKind)kind;
        w.deployables.Add(new GcBeaconMarker(w, pos, from, team, owner, k, Def(k).delay));
    }

    // ---- effects ------------------------------------------------------------------------------

    public void Execute(CallInKind k, Vector3 at, Vector3 from, int team, Combatant owner)
    {
        executed++;
        Vector3 line = at - from; line.y = 0f;
        Vector3 dir = line.sqrMagnitude > 1f ? line.normalized : Vector3.forward;
        switch (k)
        {
            case CallInKind.OrbitalStrike:
            {
                var d = GcWeapons.Get(WeaponId.OrbitalShell);
                Vector3 start = at + Vector3.up * 420f + dir * -30f;
                w.SpawnProjectile(d, start, (at - start).normalized * d.speed, team, owner, null, null);
                GcAudio.Incoming(at);
                break;
            }
            case CallInKind.OrbitalLaser:
                lasers.Add(new Laser { pos = at, until = w.time + 8f, team = team, owner = owner });
                GcAudio.Laser(at);
                break;
            case CallInKind.Artillery:
                barrages.Add(new Barrage { at = at, from = from, left = 14, nextT = w.time, interval = 0.5f, team = team, owner = owner, kind = k, dir = dir });
                GcAudio.Incoming(at);
                break;
            case CallInKind.ClusterBomb:
                barrages.Add(new Barrage { at = at, from = from, left = 18, nextT = w.time, interval = 0.06f, team = team, owner = owner, kind = k, dir = dir });
                break;
            case CallInKind.SmokeScreen:
            {
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                for (int i = 0; i < 6; i++)
                    w.zones.Add(new GcWorld.Zone { pos = w.OnGround(at + side * (i - 2.5f) * 6f), radius = 7f, until = w.time + 25f, team = team });
                GcAudio.Pop(at);
                break;
            }
            case CallInKind.SupplyDrop:
                w.deployables.Add(new GcDropPod(w, at, team, owner, (world, p) =>
                {
                    world.deployables.Add(new GcCrate(world, p + Vector3.right * 2.5f, team, owner, false, 12, 120f));
                    world.supply[Mathf.Clamp(team, 0, 1)] = Mathf.Min(100f, world.supply[Mathf.Clamp(team, 0, 1)] + 20f);
                    world.Message("Supply drop down: ammo crate (+20 supply)");
                }, "supplies"));
                break;
            case CallInKind.Reinforcement:
                w.deployables.Add(new GcDropPod(w, at, team, owner, (world, p) => Reinforce(world, p, team, owner), "reinforcements"));
                break;
            case CallInKind.SentryDrop:
                w.deployables.Add(new GcDropPod(w, at, team, owner, (world, p) =>
                {
                    world.deployables.Add(new GcSentry(world, p + Vector3.forward * 2.5f, dir == Vector3.zero ? 0f : Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, team, owner, 0));
                }, "sentry"));
                break;
            case CallInKind.VehicleDrop:
            {
                string kind = owner != null && owner.loadout != null ? owner.loadout.vehicleKind : "Tank";
                w.deployables.Add(new GcDropPod(w, at, team, owner, (world, p) => DropVehicle(world, p + Vector3.right * 5f, kind, team), "vehicle"));
                break;
            }
        }
    }

    void DropVehicle(GcWorld world, Vector3 p, string kind, int team)
    {
        IDrivable v = null;
        if (DrivableRegistry.Factory != null)
        {
            try { v = DrivableRegistry.Factory(kind, world.FindStand(p, 10f)); }
            catch (Exception e) { Debug.LogException(e); }
        }
        if (v == null)
        {
            world.Message($"Vehicle drop: no '{kind}' — DrivableRegistry.Factory is not set (the vehicle work registers it). Cooldown refunded.");
            cooldownUntil[Mathf.Clamp(team, 0, 1), (int)CallInKind.VehicleDrop] = world.time;
            return;
        }
        DrivableRegistry.Register(v);
        world.Message($"{v.DisplayName} delivered — press E beside it to get in");
    }

    static void Reinforce(GcWorld world, Vector3 p, int team, Combatant owner)
    {
        int n = 0;
        var pl = world.player;
        if (pl != null && pl.team == team && pl.life == GcLife.Dead)
        {
            world.Respawn(pl, p + Vector3.back * 2f, GcPlayer.I != null ? GcPlayer.I.PendingLoadout : null);
            GcPlayer.I?.OnRespawned();
            n++;
        }
        var sq = owner != null && owner.squad != null ? owner.squad : pl?.squad;
        if (sq != null)
            for (int i = 0; i < sq.members.Count && n < 4; i++)
            {
                var m = sq.members[i];
                if (m.isPlayer || m.life != GcLife.Dead) continue;
                world.Respawn(m, p + new Vector3(Mathf.Cos(i) * 2.5f, 0f, Mathf.Sin(i) * 2.5f), i < sq.templates.Count ? sq.templates[i] : null);
                n++;
            }
        world.Message(n > 0 ? $"Reinforcements: {n} down" : "Reinforcement pod down (nobody to bring)");
    }

    public void Tick(float dt)
    {
        for (int i = lasers.Count - 1; i >= 0; i--)
        {
            var l = lasers[i];
            if (w.time >= l.until) { lasers.RemoveAt(i); continue; }
            // Walk toward the nearest enemy within 25 m.
            Combatant best = null; float bd = 25f;
            foreach (var c in w.all)
            {
                if (c.team == l.team || c.life == GcLife.Dead) continue;
                float d = Vector3.Distance(c.pos, l.pos);
                if (d < bd) { bd = d; best = c; }
            }
            if (best != null) l.pos = Vector3.MoveTowards(l.pos, best.pos, 5f * dt);
            l.pos = w.OnGround(l.pos);
            w.fx.Beam(l.pos + Vector3.up * 600f, l.pos, new Color(1f, 0.25f, 0.6f), 1.4f);
            w.fx.Beam(l.pos + Vector3.up * 600f, l.pos, new Color(1f, 0.9f, 1f), 0.4f);
            l.tickT -= dt;
            if (l.tickT <= 0f)
            {
                l.tickT = 0.1f;
                w.fx.Fire(l.pos, 2f);
                w.fx.Decal(l.pos + Vector3.up * 0.05f, 2.2f, new Color(0.05f, 0.02f, 0.03f, 0.9f), 60f);
                w.fx.Light(l.pos + Vector3.up * 2f, new Color(1f, 0.4f, 0.8f), 18f, 25f, 0.12f);
                var def = GcWeapons.Get(WeaponId.OrbitalLaser);
                foreach (var c in w.all)
                {
                    if (c.life == GcLife.Dead || c.vehicle != null) continue;
                    if ((c.pos - l.pos).sqrMagnitude > def.splashRadius * def.splashRadius) continue;
                    w.Damage(c, new CombatHit { damage = def.damage * 0.1f, kind = GcDamage.Energy, armourPen = 1f, point = c.Chest, dir = Vector3.down, team = l.team, source = l.owner, weapon = WeaponId.OrbitalLaser, force = 6f });
                }
                for (int k = 0; k < DrivableRegistry.All.Count; k++)
                {
                    var dv = DrivableRegistry.All[k];
                    if (dv?.Root == null) continue;
                    Vector3 cc = w.DrivableCentre(dv); cc.y = l.pos.y;
                    if (Vector3.Distance(cc, l.pos) > def.splashRadius + w.DrivableRadius(dv) * 0.6f) continue;
                    try { GcWorld.HitDrivable(dv, new CombatHit { damage = def.damage * 0.1f, kind = GcDamage.Energy, armourPen = 1f, point = l.pos, dir = Vector3.down, team = l.team, source = l.owner, weapon = WeaponId.OrbitalLaser }); } catch (Exception e) { Debug.LogException(e); }
                }
                foreach (var dp in w.deployables)
                    if (dp.alive && dp.team != l.team && (dp.pos - l.pos).sqrMagnitude < 25f) dp.TakeHit(w, new CombatHit { damage = 60f, kind = GcDamage.Energy, armourPen = 1f, team = l.team, point = l.pos });
                w.Shake(l.pos, 0.12f);
            }
            lasers[i] = l;
        }
        for (int i = barrages.Count - 1; i >= 0; i--)
        {
            var b = barrages[i];
            if (b.left <= 0) { barrages.RemoveAt(i); continue; }
            if (w.time < b.nextT) continue;
            b.nextT = w.time + b.interval * UnityEngine.Random.Range(0.6f, 1.4f);
            b.left--;
            if (b.kind == CallInKind.Artillery)
            {
                var d = GcWeapons.Get(WeaponId.ArtilleryShell);
                Vector2 r = UnityEngine.Random.insideUnitCircle * 18f;
                Vector3 target = w.OnGround(b.at + new Vector3(r.x, 0f, r.y));
                Vector3 start = target - b.dir * 120f + Vector3.up * 260f;
                w.SpawnProjectile(d, start, (target - start).normalized * d.speed, b.team, b.owner, null, null);
            }
            else
            {
                var d = GcWeapons.Get(WeaponId.ClusterBomblet);
                float along = (b.index++ / 17f - 0.5f) * 40f;
                Vector3 target = w.OnGround(b.at + b.dir * along + new Vector3(UnityEngine.Random.Range(-3f, 3f), 0f, UnityEngine.Random.Range(-3f, 3f)));
                Vector3 start = target + Vector3.up * 70f;
                w.SpawnProjectile(d, start, Vector3.down * d.speed, b.team, b.owner, null, null);
            }
            barrages[i] = b;
        }
    }

    public int ActiveEffects => lasers.Count + barrages.Count;
}

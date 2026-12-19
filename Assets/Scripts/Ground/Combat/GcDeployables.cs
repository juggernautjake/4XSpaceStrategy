using UnityEngine;

// ============================================================================================
// DEPLOYABLES AND STATIC TURRETS (2026-12-18, G6 direct control)
//
// Jacob: "We need turrets and different types of guns and grenades and medkits and ordinance".
//
// DEPLOYABLES (gadgets and call-ins put them down; all take damage, EMP stuns them):
//   GcSentry       auto-turret, three variants: MG (70 m), rocket (guided, prefers vehicles), flak
//                  (anti-air bursts: flyers first, anything else after). Yaws and pitches to its target.
//   GcShieldWall   a 6 m curved barrier that stops enemy fire from the front (owner's side passes) for
//                  30 s or until broken.
//   GcMine         anti-personnel (anyone of the other side) or anti-vehicle (only drivables).
//   GcDrone        sensor drone: hovers over a point and spots enemies within 55 m for 30 s.
//   GcCrate        ammo crate (refills magazines and grenades of friendlies who touch it) or med pack
//                  (heals everyone near it for 12 s).
//   GcBeaconMarker a landed call-in beacon: a light column and a countdown, then the call-in fires.
//   GcDropPod      falls from orbit on a fire trail, crushes what is under it, opens, then delivers
//                  its payload (supplies, a sentry, squadmates, a vehicle, the player).
// STATIC TURRETS (GcStaticTurret, IDrivable): MG nests (sandbags + heavy MG), AA guns (twin flak) and
// artillery emplacements (the A2 towed gun model, indirect fire with a predicted impact point). Anyone
// can man one: the player with E, AI gunners placed by the sandbox. Driving one: mouse aims, fire1 fires.
// ============================================================================================
public abstract class GcDeployable
{
    public string label = "Deployable";
    public int team;
    public Combatant owner;
    public Vector3 pos;
    public float yaw;
    public float hp = 150f, maxHp = 150f;
    public bool alive = true;
    public float removeAt;
    public float radius = 0.6f;
    public float empT;
    public float until = float.MaxValue;
    public GameObject go;

    public virtual Vector3 Centre => pos + Vector3.up * 0.6f;

    protected GameObject View(GcWorld w, Mesh mesh, string name)
    {
        var g = new GameObject(name);
        g.transform.SetParent(w.Root, false);
        g.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
        AddMesh(g, mesh, w.teamColor[Mathf.Clamp(team, 0, 1)]);
        return g;
    }

    public static Renderer AddMesh(GameObject g, Mesh mesh, Color tint)
    {
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>();
        r.sharedMaterial = GroundUnitModels.Material;
        GroundUnitModels.SetTint(r, tint);
        return r;
    }

    public virtual void Tick(GcWorld w, float dt)
    {
        empT = Mathf.Max(0f, empT - dt);
        if (w.time >= until) Kill(w, false);
    }

    public virtual void TakeHit(GcWorld w, CombatHit h)
    {
        if (!alive) return;
        if (h.kind == GcDamage.Repair || h.kind == GcDamage.Heal) { hp = Mathf.Min(maxHp, hp + h.damage); return; }
        if (h.team == team) return;
        if (h.kind == GcDamage.Emp) { empT = Mathf.Max(empT, h.emp); return; }
        hp -= h.damage * (1f - 0.3f * (1f - h.armourPen));
        if (hp <= 0f) Kill(w, true);
    }

    public virtual void Kill(GcWorld w, bool destroyed)
    {
        if (!alive) return;
        alive = false;
        removeAt = w.time;
        if (destroyed)
        {
            w.fx.Explosion(Centre, 1.5f, GcSurface.Metal);
            GcAudio.Boom(Centre, 0.2f);
            w.AddFeed($"{label} destroyed", Color.gray);
        }
        Dispose();
    }

    public void Dispose()
    {
        if (go != null) Object.Destroy(go);
        go = null;
    }
}

public sealed class GcSentry : GcDeployable
{
    public readonly int variant;
    readonly GcWeaponState weapon;
    Transform head;
    float headYaw, headPitch, searchT;
    Combatant target;
    IDrivable targetVehicle;

    public GcSentry(GcWorld w, Vector3 at, float yawDeg, int team, Combatant owner, int variant)
    {
        this.variant = variant;
        this.team = team; this.owner = owner; pos = w.OnGround(at); yaw = yawDeg; headYaw = yawDeg;
        label = variant == 0 ? "MG sentry" : variant == 1 ? "Rocket sentry" : "Flak sentry";
        hp = maxHp = 260f; radius = 0.7f;
        until = w.time + 90f;
        weapon = new GcWeaponState(GcWeapons.Get(variant == 0 ? WeaponId.SentryMg : variant == 1 ? WeaponId.SentryRocket : WeaponId.SentryFlak));
        go = View(w, GcModels.SentryBase(), label);
        var h = new GameObject("Head");
        h.transform.SetParent(go.transform, false);
        h.transform.localPosition = new Vector3(0f, 0.78f, 0f);
        AddMesh(h, GcModels.SentryHead(variant), w.teamColor[Mathf.Clamp(team, 0, 1)]);
        head = h.transform;
    }

    public override Vector3 Centre => pos + Vector3.up * 0.9f;
    Vector3 Muzzle => head != null ? head.TransformPoint(new Vector3(0.06f, 0.08f, variant == 2 ? 1.05f : 0.85f)) : Centre;

    public override void Tick(GcWorld w, float dt)
    {
        base.Tick(w, dt);
        if (!alive) return;
        if (empT > 0f) { headPitch = Mathf.MoveTowards(headPitch, -20f, 40f * dt); Pose(); return; }
        searchT -= dt;
        if (searchT <= 0f)
        {
            searchT = 0.3f;
            target = null; targetVehicle = null;
            float range = weapon.def.range;
            float best = range;
            // Flak and rocket sentries prefer vehicles (flyers first for flak).
            if (variant != 0)
                for (int i = 0; i < DrivableRegistry.All.Count; i++)
                {
                    var dv = DrivableRegistry.All[i];
                    if (dv?.Root == null || dv is GcStaticTurret st && (st.Team < 0 || st.Team == team)) continue;
                    if (!(dv is GcStaticTurret) && !HostileVehicle(w, dv)) continue;
                    Vector3 c = w.DrivableCentre(dv);
                    float d = Vector3.Distance(c, Centre);
                    bool flyer = c.y - w.GroundY(c) > 6f;
                    if (variant == 2 && flyer) d *= 0.3f;
                    if (d < best && w.Sees(Centre, c, false)) { best = d; targetVehicle = dv; }
                }
            if (targetVehicle == null)
                foreach (var c in w.all)
                {
                    if (c.team == team || c.life == GcLife.Dead || c.vehicle != null) continue;
                    float d = Vector3.Distance(c.pos, pos);
                    if (d < best && w.Sees(Centre, c.Chest)) { best = d; target = c; }
                }
        }
        Vector3? aim = targetVehicle != null && targetVehicle.Root != null ? w.DrivableCentre(targetVehicle) : target != null && target.life != GcLife.Dead ? target.Chest : (Vector3?)null;
        bool fire = false;
        if (aim.HasValue)
        {
            Vector3 to = aim.Value - head.position;
            float wantYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            float wantPitch = Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg;
            headYaw = Mathf.MoveTowardsAngle(headYaw, wantYaw, 220f * dt);
            headPitch = Mathf.MoveTowards(headPitch, Mathf.Clamp(wantPitch, -25f, variant == 2 ? 85f : 45f), 150f * dt);
            fire = Mathf.Abs(Mathf.DeltaAngle(headYaw, wantYaw)) < 6f;
        }
        else headYaw += 25f * dt;
        Pose();
        if (weapon.mag <= 0 && !weapon.def.UsesHeat) { if (weapon.reserve <= 0) { until = Mathf.Min(until, w.time + 2f); } }
        Vector3 dir = head.forward;
        var s = new GcWorld.GcShot { c = owner, team = team, origin = Muzzle, dir = dir, fxMuzzle = Muzzle, spread = weapon.def.hipSpread, lockTarget = (object)targetVehicle ?? target };
        w.TickWeapon(weapon, fire, s, dt);
    }

    static bool HostileVehicle(GcWorld w, IDrivable dv) => true;   // vehicles carry no side yet: occupied ones are enemies if their driver is

    void Pose()
    {
        if (head == null) return;
        head.rotation = Quaternion.Euler(-headPitch, headYaw, 0f);
    }
}

public sealed class GcShieldWall : GcDeployable
{
    Transform sheet;
    public GcShieldWall(GcWorld w, Vector3 at, float yawDeg, int team, Combatant owner)
    {
        this.team = team; this.owner = owner; pos = w.OnGround(at); yaw = yawDeg;
        label = "Shield wall";
        hp = maxHp = 900f; radius = 0f;
        until = w.time + 30f;
        go = View(w, GcModels.ShieldEmitter(), label);
        var s = new GameObject("Field");
        s.transform.SetParent(go.transform, false);
        AddMesh(s, GcModels.ShieldSheet(), w.teamColor[Mathf.Clamp(team, 0, 1)]);
        sheet = s.transform;
        GcAudio.Deploy(pos);
    }

    public override Vector3 Centre => pos + Vector3.up * 1.3f;

    /// Does a ray cross the field (a 6 x 2.6 m panel through pos, facing yaw)?
    public bool RayHit(Vector3 from, Vector3 dir, float max, out float t)
    {
        t = 0f;
        if (empT > 0f) return false;
        Vector3 n = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        float den = Vector3.Dot(dir, n);
        if (Mathf.Abs(den) < 1e-4f) return false;
        t = Vector3.Dot(pos - from, n) / den;
        if (t < 0f || t > max) return false;
        Vector3 p = from + dir * t - pos;
        Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
        return Mathf.Abs(Vector3.Dot(p, right)) < 3.1f && p.y > -0.2f && p.y < 2.7f;
    }

    public override void Tick(GcWorld w, float dt)
    {
        base.Tick(w, dt);
        if (!alive || sheet == null) return;
        bool on = empT <= 0f;
        sheet.gameObject.SetActive(on && (hp > maxHp * 0.25f || Mathf.Repeat(w.time * 8f, 1f) > 0.3f));
        sheet.localScale = new Vector3(1f, 1f + Mathf.Sin(w.time * 6f) * 0.01f, 1f);
    }

    public override void TakeHit(GcWorld w, CombatHit h)
    {
        base.TakeHit(w, h);
        if (alive && h.team != team) w.fx.ShieldFlash(h.point);
    }
}

public sealed class GcMine : GcDeployable
{
    readonly bool antiVehicle;
    float armT;
    public GcMine(GcWorld w, Vector3 at, int team, Combatant owner, bool antiVehicle)
    {
        this.team = team; this.owner = owner; pos = w.OnGround(at); this.antiVehicle = antiVehicle;
        label = antiVehicle ? "AV mine" : "AP mine";
        hp = maxHp = 40f; radius = antiVehicle ? 0.35f : 0.2f;
        armT = 1.5f;
        go = View(w, GcModels.MineMesh(antiVehicle), label);
    }

    public override Vector3 Centre => pos + Vector3.up * 0.08f;

    public override void Tick(GcWorld w, float dt)
    {
        base.Tick(w, dt);
        if (!alive || empT > 0f) return;
        armT -= dt;
        if (armT > 0f) return;
        bool trip = false;
        if (!antiVehicle)
            foreach (var c in w.all)
            {
                if (c.team == team || c.life == GcLife.Dead || c.vehicle != null) continue;
                if ((c.pos - pos).sqrMagnitude < 2.2f * 2.2f) { trip = true; break; }
            }
        for (int i = 0; i < DrivableRegistry.All.Count && !trip; i++)
        {
            var dv = DrivableRegistry.All[i];
            if (dv?.Root == null || dv is GcStaticTurret) continue;
            Vector3 c = w.DrivableCentre(dv);
            if (c.y - w.GroundY(c) > 5f) continue;
            Vector3 dd = c - pos; dd.y = 0f;
            if (dd.magnitude < w.DrivableRadius(dv) * 0.7f + 1f) trip = true;
        }
        if (!trip) return;
        alive = false; removeAt = w.time;
        Dispose();
        var def = GcWeapons.Get(WeaponId.Mine);
        w.Explode(pos + Vector3.up * 0.2f, antiVehicle ? 4.5f : 3.5f, antiVehicle ? 420f : 160f, team, owner, WeaponId.Mine, def.armourPen);
    }
}

public sealed class GcDrone : GcDeployable
{
    readonly Vector3 home;
    float spotT;
    public GcDrone(GcWorld w, Vector3 at, int team, Combatant owner)
    {
        this.team = team; this.owner = owner; home = w.OnGround(at) + Vector3.up * 16f; pos = w.OnGround(at) + Vector3.up * 1.5f;
        label = "Sensor drone";
        hp = maxHp = 60f; radius = 0.5f;
        until = w.time + 30f;
        go = View(w, GcModels.DroneMesh(), label);
        GcAudio.Deploy(pos);
    }
    public override Vector3 Centre => pos;
    public override void Tick(GcWorld w, float dt)
    {
        base.Tick(w, dt);
        if (!alive) return;
        if (empT > 0f) { pos.y = Mathf.Max(w.GroundY(pos) + 0.3f, pos.y - 6f * dt); }
        else
        {
            Vector3 hover = home + new Vector3(Mathf.Sin(w.time * 0.6f) * 6f, Mathf.Sin(w.time * 1.3f) * 0.6f, Mathf.Cos(w.time * 0.6f) * 6f);
            pos = Vector3.MoveTowards(pos, hover, 8f * dt);
            spotT -= dt;
            if (spotT <= 0f) { spotT = 1f; w.SpotAround(pos, 55f, team, 2.5f, false); }
        }
        if (go != null) go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, w.time * 30f, 0f));
    }
}

public sealed class GcCrate : GcDeployable
{
    public readonly bool medical;
    public int uses;
    float pulseT;
    public GcCrate(GcWorld w, Vector3 at, int team, Combatant owner, bool medical, int uses, float life)
    {
        this.team = team; this.owner = owner; pos = w.FindStand(at, 6f); this.medical = medical; this.uses = uses;
        label = medical ? "Med pack" : "Ammo crate";
        hp = maxHp = 200f; radius = 0.6f;
        until = w.time + life;
        go = View(w, GcModels.CrateMesh(medical), label);
        GcAudio.Deploy(pos);
    }
    public override void Tick(GcWorld w, float dt)
    {
        base.Tick(w, dt);
        if (!alive) return;
        pulseT -= dt;
        if (pulseT > 0f) return;
        pulseT = 0.5f;
        foreach (var c in w.all)
        {
            if (c.team != team || c.life != GcLife.Alive || c.vehicle != null) continue;
            if ((c.pos - pos).sqrMagnitude > (medical ? 5f * 5f : 2.5f * 2.5f)) continue;
            if (medical)
            {
                if (c.hp < c.maxHp) { c.hp = Mathf.Min(c.maxHp, c.hp + 12f); if (Random.value < 0.4f) w.fx.Heal(c.Chest); }
            }
            else if (uses > 0 && Resupply(c)) { uses--; if (c.isPlayer) w.Message("Resupplied"); }
        }
        if (!medical && uses <= 0) until = Mathf.Min(until, w.time + 3f);
    }

    /// Top up a soldier's reserves, grenades and gadget charges. False if nothing was missing.
    public static bool Resupply(Combatant c)
    {
        bool any = false;
        foreach (var ws in c.weapons)
        {
            if (ws == null) continue;
            if (ws.def.UsesHeat) continue;
            int want = ws.def.reserve;
            if (ws.reserve < want) { ws.reserve = want; any = true; }
        }
        if (c.grenades < c.cls.grenades) { c.grenades = c.cls.grenades; any = true; }
        for (int i = 0; i < 2; i++)
        {
            int ch = GcClasses.Charges(c.Gadget(i));
            if (c.gadgetCharges[i] < ch) { c.gadgetCharges[i] = ch; any = true; }
        }
        if (c.underAmmo < 3 && c.loadout.primaryAtt.under == UnderKind.Launcher) { c.underAmmo = 3; any = true; }
        if (any) GcAudio.Reload(2);
        return any;
    }
}

public sealed class GcBeaconMarker : GcDeployable
{
    public readonly CallInKind kind;
    public readonly float fireAt;
    readonly Vector3 from;
    float beepT;
    public GcBeaconMarker(GcWorld w, Vector3 at, Vector3 from, int team, Combatant owner, CallInKind kind, float delay)
    {
        this.team = team; this.owner = owner; pos = at; this.kind = kind; this.from = from;
        label = "Beacon";
        hp = maxHp = 9999f; radius = 0f;
        fireAt = w.time + delay;
        go = View(w, GcModels.BeaconMesh(), "Beacon " + kind);
        GcAudio.Beacon(pos);
    }
    public float Left(GcWorld w) => fireAt - w.time;
    public override void Tick(GcWorld w, float dt)
    {
        if (!alive) return;
        Color col = GcCallIns.Def(kind).colour;
        w.fx.BeaconColumn(pos, col);
        beepT -= dt;
        if (beepT <= 0f) { beepT = Mathf.Clamp(Left(w) * 0.25f, 0.15f, 1f); GcAudio.Beacon(pos); }
        if (w.time >= fireAt)
        {
            alive = false; removeAt = w.time + 0.1f;
            w.callIns.Execute(kind, pos, from, team, owner);
        }
    }
}

public sealed class GcDropPod : GcDeployable
{
    readonly System.Action<GcWorld, Vector3> payload;
    readonly Vector3 ground;
    bool landed;
    float openT;
    GroundUnitRig rig;
    public GcDropPod(GcWorld w, Vector3 at, int team, Combatant owner, System.Action<GcWorld, Vector3> payload, string what)
    {
        this.team = team; this.owner = owner; this.payload = payload;
        ground = w.FindStand(at, 6f);
        pos = ground + Vector3.up * 320f;
        label = "Drop pod (" + what + ")";
        hp = maxHp = 9999f; radius = 1.4f;
        rig = GroundUnitModels.Spawn(GroundUnitModels.Get(UnitRequest.Vehicle(GroundUnitKind.DropPod)), w.Root, pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), w.teamColor[Mathf.Clamp(team, 0, 1)], SpawnLod.FullOnly);
        go = rig.gameObject;
        GcAudio.Incoming(ground);
    }
    public override Vector3 Centre => pos + Vector3.up * 2f;
    public override void Tick(GcWorld w, float dt)
    {
        if (!alive) return;
        if (!landed)
        {
            pos.y -= 150f * dt;
            w.fx.Trail(pos + Vector3.up * 4.5f, true);
            if (pos.y <= ground.y)
            {
                pos = ground; landed = true;
                w.Explode(ground + Vector3.up * 0.5f, 5f, 320f, team, owner, WeaponId.OrbitalShell, 1f);
                GcAudio.Pod(ground);
                w.Shake(ground, 0.8f);
                openT = 0.8f;
            }
            if (go != null) go.transform.position = pos;
            return;
        }
        if (openT > 0f)
        {
            openT -= dt;
            if (openT <= 0f)
            {
                var rot = go != null ? go.transform.rotation : Quaternion.identity;
                Dispose();
                rig = GroundUnitModels.Spawn(GroundUnitModels.Get(UnitRequest.Vehicle(GroundUnitKind.DropPodOpen)), w.Root, pos, rot, w.teamColor[Mathf.Clamp(team, 0, 1)], SpawnLod.FullOnly);
                go = rig.gameObject;
                until = w.time + 45f;
                try { payload?.Invoke(w, pos); } catch (System.Exception e) { Debug.LogException(e); }
            }
            return;
        }
        if (w.time >= until) Kill(w, false);
    }
    public override void TakeHit(GcWorld w, CombatHit h) { }
}

// =============================================================================================
// Static turrets
// =============================================================================================
public enum GcTurretKind { MgNest, Flak, Artillery }

public sealed class GcStaticTurret : MonoBehaviour, IDrivable
{
    public GcTurretKind kind;
    public int team = -1;              // the side of whoever mans it (-1 = empty)
    public float hp = 500f, maxHp = 500f;
    public Combatant gunner;
    public bool destroyed;
    public float yawDeg, pitchDeg, baseYaw;
    public float arc = 70f, minPitch = -10f, maxPitch = 30f;
    public Vector3 predictedImpact;
    GcWeaponState weapon;
    Transform yawT, pitchT, seat;
    Vector3 muzzleLocal;
    bool trigger;
    float empT, aiSearch, aiFireT;
    Combatant aiTarget;
    VehicleBase aiVehicle;     // 2026-12-18 test battles: AI gunners engage enemy vehicles too (flak: aircraft first)
    Quaternion yawRest = Quaternion.identity, pitchRest = Quaternion.identity;

    public int Team => team;

    public static GcStaticTurret Create(GcWorld w, GcTurretKind kind, Vector3 at, float facingDeg)
    {
        var go = new GameObject(kind == GcTurretKind.MgNest ? "MG nest" : kind == GcTurretKind.Flak ? "AA gun" : "Artillery emplacement");
        go.transform.SetParent(w.Root, false);
        Vector3 p = w.FindStand(at, 10f);
        go.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, facingDeg, 0f));
        var t = go.AddComponent<GcStaticTurret>();
        t.kind = kind;
        t.baseYaw = facingDeg; t.yawDeg = facingDeg;
        Color neutral = new Color(0.6f, 0.6f, 0.58f);
        switch (kind)
        {
            case GcTurretKind.MgNest:
            {
                var bags = new GameObject("Sandbags"); bags.transform.SetParent(go.transform, false);
                GcDeployable.AddMesh(bags, GcModels.SandbagRing(1.6f, 200f), neutral);
                var y = new GameObject("Gun"); y.transform.SetParent(go.transform, false); y.transform.localPosition = new Vector3(0f, 1.15f, 0.6f);
                GcDeployable.AddMesh(y, GcModels.HeavyMg(), neutral);
                t.yawT = y.transform; t.pitchT = y.transform;
                t.muzzleLocal = new Vector3(0f, 0.07f, 1.35f);
                t.weapon = new GcWeaponState(GcWeapons.Get(WeaponId.TurretMg));
                t.arc = 70f; t.minPitch = -15f; t.maxPitch = 25f; t.hp = t.maxHp = 600f;
                break;
            }
            case GcTurretKind.Flak:
            {
                var b = new GameObject("Base"); b.transform.SetParent(go.transform, false);
                GcDeployable.AddMesh(b, GcModels.FlakBase(), neutral);
                var y = new GameObject("Mount"); y.transform.SetParent(go.transform, false); y.transform.localPosition = new Vector3(0f, 0.8f, 0f);
                GcDeployable.AddMesh(y, GcModels.FlakGun(), neutral);
                t.yawT = y.transform; t.pitchT = y.transform;
                t.muzzleLocal = new Vector3(0.32f, 0.45f, 2.7f);
                t.weapon = new GcWeaponState(GcWeapons.Get(WeaponId.TurretFlak));
                t.arc = 180f; t.minPitch = -5f; t.maxPitch = 80f; t.hp = t.maxHp = 700f;
                break;
            }
            default:
            {
                var rig = GroundUnitModels.Spawn(GroundUnitModels.Get(UnitRequest.Vehicle(GroundUnitKind.Artillery)), go.transform, p, go.transform.rotation, neutral, SpawnLod.FullOnly);
                rig.enabled = false;   // the turret poses the cradle and barrel itself
                t.yawT = rig.Part(PartRole.Turret);
                t.pitchT = rig.Part(PartRole.Barrel);
                if (t.yawT != null) t.yawRest = t.yawT.localRotation;
                if (t.pitchT != null) t.pitchRest = t.pitchT.localRotation;
                var mf = t.pitchT != null ? t.pitchT.GetComponent<MeshFilter>() : null;
                t.muzzleLocal = new Vector3(0f, 0f, mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.max.z : 3f);
                t.weapon = new GcWeaponState(GcWeapons.Get(WeaponId.TurretArtillery));
                t.arc = 50f; t.minPitch = 0f; t.maxPitch = 60f; t.pitchDeg = 20f; t.hp = t.maxHp = 800f;
                break;
            }
        }
        var s = new GameObject("Seat"); s.transform.SetParent(go.transform, false); s.transform.localPosition = new Vector3(0f, 0f, -0.9f);
        t.seat = s.transform;
        DrivableRegistry.Register(t);
        w.turrets.Add(t);
        return t;
    }

    void OnDestroy() { DrivableRegistry.Unregister(this); }

    // ---- IDrivable ----
    public string DisplayName => kind == GcTurretKind.MgNest ? "MG nest (Bastion HMG)" : kind == GcTurretKind.Flak ? "AA gun (Skyrake flak)" : "Artillery (Longbow howitzer)";
    public Transform Root => transform;
    public int Seats => 1;
    public bool CanEnter(Vector3 fromPos) => !destroyed && gunner == null && Vector3.Distance(fromPos, seat.position) < 4f;
    public Transform SeatAnchor(int s) => seat;
    public void Enter(int s, GameObject occupant) { }
    public void Exit(int s, out Vector3 exitPos)
    {
        exitPos = seat.position - transform.forward * 0.8f;
        if (gunner != null) { gunner.vehicle = null; gunner.pos = exitPos; }
        gunner = null; team = -1; trigger = false;
    }
    public void Drive(in DriveInput input, float dt)
    {
        if (destroyed || empT > 0f) { trigger = false; return; }
        yawDeg += input.look.x * 2.2f;      // raw mouse axes (the same DriveInput the vehicles get)
        pitchDeg += input.look.y * 2.2f;
        Clamp();
        trigger = input.fire1;
    }
    public Camera Cam(int s) => null;
    public float Health01 => Mathf.Clamp01(hp / maxHp);
    public void TakeDamage(in CombatHit hit)
    {
        if (destroyed) return;
        if (hit.kind == GcDamage.Repair) { hp = Mathf.Min(maxHp, hp + hit.damage); return; }
        if (hit.kind == GcDamage.Emp) { empT = Mathf.Max(empT, hit.emp); return; }
        if (team >= 0 && hit.team == team) return;
        hp -= hit.damage * (1f - 0.4f * (1f - hit.armourPen));
        // The gunner behind the shield takes some of a blast.
        if (gunner != null && hit.kind == GcDamage.Explosive && GcWorld.I != null)
        {
            var h = hit; h.damage *= 0.3f; GcWorld.I.Damage(gunner, h);
        }
        if (hp <= 0f) Wreck();
    }

    void Wreck()
    {
        destroyed = true;
        var w = GcWorld.I;
        if (w != null)
        {
            w.fx.Explosion(transform.position + Vector3.up, 3f, GcSurface.Metal);
            GcAudio.Boom(transform.position, 0.5f);
            w.AddFeed($"{DisplayName} destroyed", Color.gray);
            if (gunner != null)
            {
                var g = gunner;
                Exit(0, out var ep);
                if (g.isPlayer && GcPlayer.I != null) GcPlayer.I.ForceExit();
                w.Damage(g, new CombatHit { damage = 60f, kind = GcDamage.Explosive, point = ep, dir = Vector3.up, team = -1, force = 8f });
            }
        }
        foreach (var r in GetComponentsInChildren<Renderer>()) GroundUnitModels.SetTint(r, new Color(0.12f, 0.1f, 0.09f));
    }

    void Clamp()
    {
        float off = Mathf.DeltaAngle(baseYaw, yawDeg);
        if (arc < 179f) yawDeg = baseYaw + Mathf.Clamp(off, -arc, arc);
        pitchDeg = Mathf.Clamp(pitchDeg, minPitch, maxPitch);
    }

    public Vector3 Muzzle => pitchT != null ? pitchT.TransformPoint(muzzleLocal) : transform.position + Vector3.up;
    public Vector3 AimDir => Quaternion.Euler(-pitchDeg, yawDeg, 0f) * Vector3.forward;
    public Vector3 EyePoint => kind == GcTurretKind.Artillery ? transform.position + Vector3.up * 2.4f : (yawT != null ? yawT.position : transform.position) + Vector3.up * 0.35f - AimDir * 0.9f;
    public GcWeaponState Weapon => weapon;
    public bool IsArtillery => kind == GcTurretKind.Artillery;

    /// Seat an AI gunner (they stay; the turret aims and fires for them).
    public void Man(Combatant c)
    {
        gunner = c; team = c.team;
        c.vehicle = this; c.seat = 0;
        c.pos = seat.position;
    }

    public void ManByPlayer(Combatant c) { gunner = c; team = c.team; c.vehicle = this; c.seat = 0; }

    public void Tick(GcWorld w, float dt)
    {
        if (destroyed) return;
        empT = Mathf.Max(0f, empT - dt);
        if (gunner != null && gunner.life == GcLife.Dead) { gunner.vehicle = null; gunner = null; team = -1; trigger = false; }
        if (gunner != null && !gunner.isPlayer && empT <= 0f) { if (w.aiFrozen) trigger = false; else AiAim(w, dt); }
        // Pose.
        if (kind == GcTurretKind.Artillery)
        {
            if (yawT != null) yawT.localRotation = yawRest * Quaternion.Euler(0f, Mathf.DeltaAngle(baseYaw, yawDeg), 0f);
            if (pitchT != null) pitchT.localRotation = pitchRest * Quaternion.Euler(-pitchDeg, 0f, 0f);
        }
        else if (yawT != null) yawT.rotation = Quaternion.Euler(-pitchDeg, yawDeg, 0f);
        if (gunner != null) gunner.pos = seat.position;
        // Fire.
        if (gunner != null)
        {
            Vector3 dir = pitchT != null ? pitchT.forward : AimDir;
            if (kind == GcTurretKind.Artillery) dir = AimDir;
            var s = new GcWorld.GcShot { c = gunner, team = gunner.team, origin = Muzzle + dir * 0.2f, dir = dir, fxMuzzle = Muzzle, spread = weapon.def.hipSpread + weapon.bloom, player = gunner.isPlayer, selfDrivable = this };
            w.TickWeapon(weapon, trigger && empT <= 0f, s, dt);
        }
        else w.TickWeapon(weapon, false, default, dt);
        if (kind == GcTurretKind.Artillery && Time.frameCount % 6 == 0) predictedImpact = Predict(w);
    }

    Vector3 Predict(GcWorld w)
    {
        var d = weapon.def;
        Vector3 p = Muzzle, v = AimDir * d.speed;
        for (int i = 0; i < 400; i++)
        {
            Vector3 n = p + v * 0.05f;
            v.y -= d.gravity * 0.05f;
            if (!w.InField(n)) return n;
            if (n.y <= w.GroundY(n)) return w.OnGround(n);
            p = n;
        }
        return p;
    }

    void AiAim(GcWorld w, float dt)
    {
        aiSearch -= dt;
        float range = kind == GcTurretKind.Artillery ? 600f : kind == GcTurretKind.Flak ? 300f : 160f;
        if (aiSearch <= 0f)
        {
            aiSearch = 0.5f;
            aiTarget = null;
            float best = range;
            foreach (var c in w.all)
            {
                if (c.team == team || c.life == GcLife.Dead) continue;
                float dd = Vector3.Distance(c.pos, transform.position);
                if (kind == GcTurretKind.Artillery && dd < 60f) continue;
                if (dd >= best) continue;
                float off = Mathf.DeltaAngle(baseYaw, Mathf.Atan2(c.pos.x - transform.position.x, c.pos.z - transform.position.z) * Mathf.Rad2Deg);
                if (arc < 179f && Mathf.Abs(off) > arc) continue;
                if (kind != GcTurretKind.Artillery && !w.Sees(EyePoint, c.Chest)) continue;
                if (kind == GcTurretKind.Artillery && !c.Spotted(w.time) && !w.Sees(EyePoint + Vector3.up * 3f, c.Chest)) continue;
                best = dd; aiTarget = c;
            }
            aiVehicle = null;
            float vbest = kind == GcTurretKind.Flak ? range * 1.6f : best;
            foreach (var v in VehicleBase.Live)
            {
                if (v == null || v.Dead || v.Team == team || v.Team < 0) continue;
                bool air = v.Spec.Air;
                if (kind == GcTurretKind.Artillery && air) continue;
                if (kind == GcTurretKind.MgNest && v.Spec.hp > 1000f) continue;   // the MG cannot hurt heavy armour
                float dd = Vector3.Distance(v.Centre, transform.position) * (kind == GcTurretKind.Flak && air ? 0.5f : 1f);
                if (kind == GcTurretKind.Artillery && dd < 60f) continue;
                if (dd >= vbest) continue;
                float off = Mathf.DeltaAngle(baseYaw, Mathf.Atan2(v.Centre.x - transform.position.x, v.Centre.z - transform.position.z) * Mathf.Rad2Deg);
                if (arc < 179f && Mathf.Abs(off) > arc) continue;
                if (kind != GcTurretKind.Artillery && !w.Sees(EyePoint, v.Centre)) continue;
                vbest = dd; aiVehicle = v;
            }
            if (aiVehicle != null) aiTarget = null;
        }
        trigger = false;
        if (aiVehicle != null && aiVehicle.Dead) aiVehicle = null;
        if (aiVehicle == null && (aiTarget == null || aiTarget.life == GcLife.Dead)) return;
        Vector3 aimAt = aiVehicle != null ? aiVehicle.Centre + aiVehicle.Velocity * Mathf.Min(2f, Vector3.Distance(aiVehicle.Centre, Muzzle) / Mathf.Max(50f, weapon.def.speed > 0f ? weapon.def.speed : 600f)) : aiTarget.Chest;
        Vector3 groundAt = aiVehicle != null ? aiVehicle.transform.position : aiTarget.pos;
        Vector3 to;
        if (kind == GcTurretKind.Artillery)
        {
            Vector3 v = GcWorld.LobVelocity(Muzzle, groundAt, weapon.def.speed, weapon.def.gravity);
            to = v;
        }
        else to = aimAt - Muzzle;
        float wantYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
        float wantPitch = Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg;
        yawDeg = Mathf.MoveTowardsAngle(yawDeg, wantYaw, 60f * dt);
        pitchDeg = Mathf.MoveTowards(pitchDeg, wantPitch, 40f * dt);
        Clamp();
        bool onTarget = Mathf.Abs(Mathf.DeltaAngle(yawDeg, wantYaw)) < 3f && Mathf.Abs(pitchDeg - wantPitch) < 3f;
        aiFireT -= dt;
        if (onTarget)
        {
            if (kind == GcTurretKind.Artillery) { if (aiFireT <= 0f) { trigger = true; aiFireT = 9f; } }
            else if (Mathf.Repeat(w.time, 1.6f) < 1.0f) trigger = true;
        }
    }
}

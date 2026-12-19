using UnityEngine;

// ============================================================================================
// THE PLAYER SOLDIER — controls, camera and feel (2026-12-18, G6 direct control; design §8 "Direct
// control: possess one unit, such as a soldier in third person")
//
// Jacob: "Please work on the models for the ground units. Like, work on the weapons and controls and all
// of that. Should feel like helldivers or halo or call of duty or battle field or battlefront."
//
// CONTROLS (old Input Manager, like the rest of the project)
//   WASD move · mouse look · Shift sprint · C crouch · Z prone · Space jump / vault
//   sprint + C = slide · sprint + Z = dive
//   LMB fire · RMB aim down sights · R reload · 1 / 2 or wheel = primary / sidearm · V melee
//   G grenade (hold to cook, release to throw) · B underbarrel launcher · H medkit
//   3 / 4 gadgets (sentry, shield wall, mines, drone, ammo / med pack, stim)
//   F (hold) revive a downed friend / repair a vehicle or turret · E enter / exit a vehicle or turret
//   Q spot the enemy you aim at · T squad: attack / move there · Y squad: hold here / follow me
//   Left Ctrl (hold) call-in panel: key a code on WASD / arrows, or 1-4; then LMB throws the beacon
//   X first / third person · Tab swap shoulder · Esc pause · L loadout (when paused or dead)
//   In a vehicle or turret: WASD drive, mouse aims, LMB / RMB fire, Shift boost, Space up / Ctrl down,
//   B brake, F special, E exit.
//
// CAMERA: over the right shoulder (Tab swaps), pulled in when aiming, pushed out of the terrain and the
// buildings (a trace from the head), first person on X (the body only casts its shadow; a viewmodel of
// the same weapon is held in front of the camera). Scoped weapons go to the scope when aimed. FOV kicks
// out when sprinting and sliding, zooms with the optic when aiming.
// FEEL: recoil kicks the view (pattern per weapon, recovering), the gun kicks back, explosions and big
// guns shake the camera (trauma, falls off with distance), landing dips it, hit-stop freezes the battle
// for a few frames on headshot kills and close blasts.
// ============================================================================================
[DefaultExecutionOrder(10040)]
public class GcPlayer : MonoBehaviour
{
    public static GcPlayer I { get; private set; }

    public GcWorld w;
    public Combatant me;
    public Camera cam;
    public bool FirstPerson { get; private set; }
    public bool inputEnabled = true;
    public float sensitivity = 2.2f;
    public GcLoadout PendingLoadout;

    // camera state
    public float camYaw, camPitch;
    float recoilPitch, recoilYaw, trauma, adsBlend, fovNow, baseFov = 70f, shoulder = 1f, dip, bobT, kick;
    float savedNear;
    Vector3 camPos;
    Vector3 lastMouse;
    // aim
    public Vector3 aimPoint;
    public GcTrace aimTrace;
    public bool Scoped => adsBlend > 0.6f && me != null && me.Weapon != null && me.Weapon.def.scoped && me.vehicle == null;
    // actions
    public bool callMenu;
    public string combo = "";
    public CallInKind? armed;
    public float cookT;
    public bool cooking;
    public float interactProgress;
    public string interactLabel = "";
    public float giveUpT;
    public float deadT;
    public Vector3? pingAt;
    public float pingUntil;
    public IDrivable driving;
    Camera vehicleCam;
    float repairTick;
    // viewmodel
    GameObject vm;
    MeshFilter vmMF;
    Renderer vmR;
    GcWeaponModel vmModel;
    public float lockProgress;
    public bool locked;

    public static GcPlayer Create(GcWorld world, Combatant player, Camera camera)
    {
        var go = new GameObject("GcPlayer");
        go.transform.SetParent(world.Root, false);
        var p = go.AddComponent<GcPlayer>();
        I = p;
        p.w = world; p.me = player; p.cam = camera;
        p.baseFov = 70f;
        p.fovNow = p.baseFov;
        p.savedNear = camera.nearClipPlane;
        p.camYaw = player.yaw;
        p.PendingLoadout = player.loadout.Copy();
        world.OnPlayerShot += p.Recoil;
        world.OnShake += p.ShakeAt;
        world.OnPlayerHurt += (from, dmg) => { p.trauma = Mathf.Min(1f, p.trauma + Mathf.Clamp(dmg / 80f, 0.05f, 0.4f)); GcAudio.Hurt(); };
        world.OnPlayerHitConfirm += (head, kill) => GcAudio.HitMarker(head, kill);
        p.BuildViewmodel();
        return p;
    }

    void OnDestroy()
    {
        if (I == this) I = null;
        if (vm != null) Destroy(vm);
        if (vehicleCam != null && cam != null) cam.enabled = true;
        if (w != null) { w.OnPlayerShot -= Recoil; w.OnShake -= ShakeAt; }
    }

    // ---- viewmodel ----------------------------------------------------------------------------

    void BuildViewmodel()
    {
        vm = new GameObject("Viewmodel");
        vm.transform.SetParent(cam.transform, false);
        vmMF = vm.AddComponent<MeshFilter>();
        var r = vm.AddComponent<MeshRenderer>();
        r.sharedMaterial = GroundUnitModels.Material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        vmR = r;
        vm.SetActive(false);
    }

    void RefreshViewmodel()
    {
        var ws = me.Weapon;
        vmModel = ws?.model;
        vmMF.sharedMesh = vmModel?.mesh;
        GroundUnitModels.SetTint(vmR, Color.Lerp(w.teamColor[me.team], me.loadout.primary, 0.85f));
    }

    public Vector3 FxMuzzle(Vector3 thirdPerson)
    {
        if (FirstPerson && vm != null && vm.activeSelf && vmModel != null && !Scoped) return vm.transform.TransformPoint(vmModel.muzzle);
        if (Scoped) return cam.transform.position + cam.transform.forward * 0.6f - cam.transform.up * 0.15f;
        return thirdPerson;
    }

    // ---- feel ---------------------------------------------------------------------------------

    void Recoil(GcWeaponState ws)
    {
        var d = ws.def;
        float k = (me.ads ? 0.7f : 1f) * (me.stance == GcStance.Prone ? 0.55f : me.stance == GcStance.Crouch ? 0.8f : 1f);
        if (d.att.under == UnderKind.Bipod && d.attachable && me.stance != GcStance.Stand) k *= 0.45f;
        float up = d.recoilUp * Random.Range(0.85f, 1.15f) * k;
        // A per-weapon pattern: drifts right then left as the burst goes on, with jitter.
        float side = d.recoilSide * (Mathf.Sin(ws.shotIndex * 0.55f + (int)d.id) * 0.8f + Random.Range(-0.5f, 0.5f)) * k;
        recoilPitch += up * 0.65f;
        recoilYaw += side * 0.65f;
        camPitch += up * 0.35f;      // the part you have to pull down yourself
        camYaw += side * 0.35f;
        kick = Mathf.Min(1.5f, kick + d.kick);
        trauma = Mathf.Min(1f, trauma + d.shake * 0.12f);
    }

    void ShakeAt(Vector3 at, float amount)
    {
        trauma = Mathf.Min(1.2f, trauma + amount);
    }

    // ---- per frame: input ---------------------------------------------------------------------

    void Update()
    {
        if (w == null || me == null || cam == null) return;
        if (w.paused || !inputEnabled) { SetCursor(false); ClearIntents(); return; }
        SetCursor(true);
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

        // Mouse look.
        float mx = Input.GetAxisRaw("Mouse X") * sensitivity, my = Input.GetAxisRaw("Mouse Y") * sensitivity;
        float zoomSens = adsBlend > 0.5f && me.Weapon != null ? Mathf.Lerp(1f, me.Weapon.def.adsZoom, 0.85f) : 1f;
        mx *= zoomSens; my *= zoomSens;

        if (driving != null) { DriveVehicle(dt, mx, my); return; }
        if (me.vehicle != null && driving == null) { driving = me.vehicle; return; }

        camYaw += mx;
        camPitch = Mathf.Clamp(camPitch + my, -80f, 80f);

        if (me.life == GcLife.Dead)
        {
            ClearIntents();
            deadT += dt;
            return;
        }
        deadT = 0f;

        if (me.life == GcLife.Downed)
        {
            ClearIntents();
            me.wishMove = MoveInput() * 0.5f;
            // Crawl and fight on with the sidearm (GcWorld drew it when you went down).
            me.yaw = Mathf.MoveTowardsAngle(me.yaw, camYaw, 400f * dt);
            me.pitch = camPitch;
            me.trigger = Input.GetMouseButton(0);
            if (Input.GetKeyDown(KeyCode.R) && me.Weapon != null && me.Weapon.StartReload(me.trait.reloadMult)) GcAudio.Reload(0);
            if (Input.GetKey(KeyCode.Space)) { giveUpT += dt; if (giveUpT > 2f) { w.Die(me, me.lastAttacker, me.lastWeapon, false, me.lastHurtFrom); giveUpT = 0f; } }
            else giveUpT = 0f;
            return;
        }

        // Call-in panel (hold Left Ctrl).
        callMenu = Input.GetKey(KeyCode.LeftControl);
        if (callMenu)
        {
            HandleCombo();
            me.wishMove = Vector3.zero;
            me.trigger = false;
        }
        else
        {
            combo = "";
            me.wishMove = MoveInput();
        }

        // Stance and movement.
        me.wantSprint = Input.GetKey(KeyCode.LeftShift) && !callMenu;
        if (Input.GetKeyDown(KeyCode.C)) me.wantStance = me.wantStance == GcStance.Crouch ? GcStance.Stand : GcStance.Crouch;
        if (Input.GetKeyDown(KeyCode.Z)) me.wantStance = me.wantStance == GcStance.Prone ? GcStance.Stand : GcStance.Prone;
        if (Input.GetKeyDown(KeyCode.Space)) { if (me.stance != GcStance.Stand && me.grounded) me.wantStance = GcStance.Stand; else me.wantJump = true; }
        if (me.wantSprint && me.wishMove.sqrMagnitude > 0.1f && me.wantStance == GcStance.Prone && me.stance == GcStance.Prone) me.wantStance = GcStance.Stand;

        // Body faces the camera (or the run, while sprinting in third person).
        if (me.sprinting && !FirstPerson && me.wishMove.sqrMagnitude > 0.1f)
            me.yaw = Mathf.MoveTowardsAngle(me.yaw, Mathf.Atan2(me.wishMove.x, me.wishMove.z) * Mathf.Rad2Deg, 720f * dt);
        else me.yaw = Mathf.MoveTowardsAngle(me.yaw, camYaw, 900f * dt);
        me.pitch = camPitch;

        // Weapons.
        if (Input.GetKeyDown(KeyCode.X)) SetFirstPerson(!FirstPerson);
        if (Input.GetKeyDown(KeyCode.Tab)) shoulder = -shoulder;
        float wheel = Input.mouseScrollDelta.y;
        if (Input.GetKeyDown(KeyCode.Alpha1) && !callMenu) Equip(0);
        if (Input.GetKeyDown(KeyCode.Alpha2) && !callMenu) Equip(1);
        if (Mathf.Abs(wheel) > 0.1f && !callMenu) Equip(1 - me.current);
        if (Input.GetKeyDown(KeyCode.R)) { if (me.Weapon != null && me.Weapon.StartReload(me.trait.reloadMult)) GcAudio.Reload(0); }
        me.wantAds = Input.GetMouseButton(1) && !armed.HasValue && !me.sprinting;
        me.ads = me.wantAds && me.swapT <= 0f;
        if (armed.HasValue)
        {
            me.trigger = false;
            if (Input.GetMouseButtonDown(0)) ThrowBeacon();
            if (Input.GetMouseButtonDown(1)) { armed = null; w.Message("Call-in put away"); }
        }
        else me.trigger = Input.GetMouseButton(0) && !callMenu && !cooking;
        if (me.trigger && me.sprinting) { me.wantSprint = false; me.sprinting = false; }

        if (Input.GetKeyDown(KeyCode.V)) w.Melee(me);
        if (Input.GetKeyDown(KeyCode.H)) { if (!w.UseMedkit(me)) w.Message(me.medkits <= 0 ? "No medkits" : "Already at full health"); }
        if (Input.GetKeyDown(KeyCode.B)) FireUnderbarrel();
        if (Input.GetKeyDown(KeyCode.Alpha3) && !callMenu) UseGadget(0);
        if (Input.GetKeyDown(KeyCode.Alpha4) && !callMenu) UseGadget(1);
        if (Input.GetKeyDown(KeyCode.Q)) Spot();
        if (Input.GetKeyDown(KeyCode.T)) Ping();
        if (Input.GetKeyDown(KeyCode.Y)) HoldOrFollow();
        if (Input.GetKeyDown(KeyCode.E)) TryEnter();

        // Grenade: hold to cook, release to throw.
        if (Input.GetKeyDown(KeyCode.G) && me.grenades > 0) { cooking = true; cookT = 0f; }
        if (cooking)
        {
            cookT += dt;
            var g = GcWeapons.Get(me.loadout.grenade);
            if (!Input.GetKey(KeyCode.G) || (g.fuse > 0f && cookT >= g.fuse)) { ThrowGrenade(g, cookT); cooking = false; }
        }

        Interact(dt);
        UpdateLock(dt);
    }

    Vector3 MoveInput()
    {
        Vector3 v = Vector3.zero;
        if (Input.GetKey(KeyCode.W)) v.z += 1f;
        if (Input.GetKey(KeyCode.S)) v.z -= 1f;
        if (Input.GetKey(KeyCode.D)) v.x += 1f;
        if (Input.GetKey(KeyCode.A)) v.x -= 1f;
        if (v.sqrMagnitude > 1f) v.Normalize();
        return Quaternion.Euler(0f, camYaw, 0f) * v;
    }

    void ClearIntents()
    {
        if (me == null) return;
        me.wishMove = Vector3.zero; me.trigger = false; me.wantSprint = false; me.ads = false; me.wantAds = false;
    }

    static void SetCursor(bool locked)
    {
        var want = locked ? CursorLockMode.Locked : CursorLockMode.None;
        if (Cursor.lockState != want) Cursor.lockState = want;
        if (Cursor.visible == locked) Cursor.visible = !locked;
    }

    public void SetFirstPerson(bool fp)
    {
        FirstPerson = fp;
        if (me != null) me.SetHidden(fp, true);
    }

    public void Equip(int slot)
    {
        if (slot == me.current || me.weapons[slot] == null) return;
        me.current = slot;
        me.swapT = me.Weapon.def.swapTime;
        me.Weapon.reloading = false;
        me.RefreshWeaponMesh();
        RefreshViewmodel();
        GcAudio.Reload(1);
    }

    void HandleCombo()
    {
        char key = '\0';
        if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow)) key = 'U';
        else if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow)) key = 'D';
        else if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow)) key = 'L';
        else if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow)) key = 'R';
        for (int i = 0; i < 4; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i)) { Arm(me.loadout.ordnance[i]); return; }
        if (key == '\0') return;
        combo += key;
        GcAudio.ComboKey(combo.Length);
        bool prefix = false;
        foreach (var k in me.loadout.ordnance)
        {
            var d = GcCallIns.Def(k);
            if (d.combo == combo) { Arm(k); combo = ""; return; }
            if (d.combo.StartsWith(combo)) prefix = true;
        }
        if (!prefix) { combo = ""; GcAudio.ComboFail(); }
    }

    public bool Arm(CallInKind k)
    {
        if (!w.callIns.Ready(k, me.team, out string why)) { w.Message($"{GcCallIns.Def(k).name}: {why}"); GcAudio.ComboFail(); return false; }
        armed = k;
        w.Message($"{GcCallIns.Def(k).name} ready — left-click to throw the beacon");
        GcAudio.Beacon(me.Eye);
        return true;
    }

    void ThrowBeacon()
    {
        if (!armed.HasValue) return;
        Vector3 v = cam.transform.forward * 20f + Vector3.up * 3f;
        if (w.callIns.ThrowBeacon(me, armed.Value, v)) armed = null;
    }

    void ThrowGrenade(WeaponDef g, float cooked)
    {
        Vector3 dir = cam.transform.forward;
        Vector3 v = (dir + Vector3.up * 0.18f).normalized * g.speed;
        if (w.Throw(me, g, v + new Vector3(me.vel.x, 0f, me.vel.z) * 0.5f, cooked)) { }
    }

    void FireUnderbarrel()
    {
        if (me.underAmmo <= 0 || me.current != 0) { if (me.underAmmo <= 0) w.Message("No underbarrel rounds"); return; }
        var d = GcWeapons.Get(WeaponId.UnderbarrelGl);
        me.underAmmo--;
        Vector3 dir = (aimPoint - me.Muzzle).normalized;
        w.SpawnProjectile(d, me.Muzzle, (dir + Vector3.up * 0.04f).normalized * d.speed, me.team, me, null, null);
        GcAudio.Shot(d, me.Muzzle, true);
        Recoil(new GcWeaponState(d));
    }

    public bool UseGadget(int i)
    {
        var g = me.Gadget(i);
        if (g == GadgetKind.None) return false;
        if (me.gadgetCharges[i] <= 0) { w.Message($"{g}: none left (resupply at an ammo crate)"); return false; }
        Vector3 fwd = Quaternion.Euler(0f, camYaw, 0f) * Vector3.forward;
        Vector3 front = me.pos + fwd * 2.5f;
        bool used = true;
        switch (g)
        {
            case GadgetKind.MedkitPack: w.deployables.Add(new GcCrate(w, me.pos + fwd * 3f, me.team, me, true, 0, 12f)); break;
            case GadgetKind.AmmoPack: w.deployables.Add(new GcCrate(w, me.pos + fwd * 2.5f, me.team, me, false, 4, 60f)); break;
            case GadgetKind.SentryMg: w.deployables.Add(new GcSentry(w, front, camYaw, me.team, me, 0)); GcAudio.Deploy(front); break;
            case GadgetKind.SentryRocket: w.deployables.Add(new GcSentry(w, front, camYaw, me.team, me, 1)); GcAudio.Deploy(front); break;
            case GadgetKind.SentryFlak: w.deployables.Add(new GcSentry(w, front, camYaw, me.team, me, 2)); GcAudio.Deploy(front); break;
            case GadgetKind.ShieldWall: w.deployables.Add(new GcShieldWall(w, me.pos + fwd * 3f, camYaw, me.team, me)); break;
            case GadgetKind.ApMine: w.deployables.Add(new GcMine(w, me.pos + fwd * 1.5f, me.team, me, false)); GcAudio.Deploy(front); break;
            case GadgetKind.AtMine: w.deployables.Add(new GcMine(w, me.pos + fwd * 1.5f, me.team, me, true)); GcAudio.Deploy(front); break;
            case GadgetKind.SensorDrone:
            {
                Vector3 at = aimTrace.hit && Vector3.Distance(aimPoint, me.pos) < 45f ? aimPoint : me.pos + fwd * 20f;
                w.deployables.Add(new GcDrone(w, at, me.team, me));
                break;
            }
            case GadgetKind.Stim:
                me.hp = Mathf.Min(me.maxHp, me.hp + 40f); me.stimT = 6f; w.fx.Heal(me.Chest); GcAudio.Medkit(me.pos);
                break;
            case GadgetKind.RepairTool:
                w.Message("Repair tool: hold F beside a damaged vehicle or turret");
                used = false;
                break;
        }
        if (used) me.gadgetCharges[i]--;
        return used;
    }

    void Spot()
    {
        int n = 0;
        foreach (var c in w.all)
        {
            if (c.team == me.team || c.life == GcLife.Dead) continue;
            Vector3 to = c.Chest - cam.transform.position;
            float d = to.magnitude;
            if (d > 250f || Vector3.Angle(cam.transform.forward, to) > 7f) continue;
            if (!w.Sees(cam.transform.position, c.Chest)) continue;
            c.spottedUntil = w.time + me.cls.spotTime;
            n++;
        }
        w.Message(n > 0 ? $"Spotted {n} enemy{(n > 1 ? "s" : "")}" : "Nothing spotted");
    }

    void Ping()
    {
        var sq = me.squad;
        if (sq == null) return;
        Vector3 at = aimTrace.hit ? aimTrace.point : cam.transform.position + cam.transform.forward * 60f;
        at = w.Clamp(at, 3f);
        sq.SetOrder(SquadOrder.Attack, w.OnGround(at));
        pingAt = at; pingUntil = w.time + 12f;
        if (aimTrace.actor != null && aimTrace.actor.team != me.team) aimTrace.actor.spottedUntil = w.time + 12f;
        w.Message("Squad: attack there");
        GcAudio.Ui();
    }

    void HoldOrFollow()
    {
        var sq = me.squad;
        if (sq == null) return;
        if (sq.order == SquadOrder.Follow) { sq.SetOrder(SquadOrder.Hold, me.pos); pingAt = me.pos; pingUntil = w.time + 8f; w.Message("Squad: hold here"); }
        else { sq.SetOrder(SquadOrder.Follow, me.pos); pingAt = null; w.Message("Squad: follow me"); }
        GcAudio.Ui();
    }

    void Interact(float dt)
    {
        interactLabel = "";
        bool held = Input.GetKey(KeyCode.F);
        // Revive.
        Combatant down = null; float bd = 2.6f;
        foreach (var c in w.all)
            if (c != me && c.team == me.team && c.life == GcLife.Downed && Vector3.Distance(c.pos, me.pos) < bd) { down = c; bd = Vector3.Distance(c.pos, me.pos); }
        if (down != null)
        {
            interactLabel = $"Hold F to revive {down.name}";
            if (held)
            {
                down.reviveProgress += dt / me.cls.reviveTime;
                interactProgress = down.reviveProgress;
                if (down.reviveProgress >= 1f) w.Revive(me, down);
            }
            else interactProgress = 0f;
            return;
        }
        // Repair.
        bool canRepair = me.loadout.gadget1 == GadgetKind.RepairTool || me.loadout.gadget2 == GadgetKind.RepairTool || me.cls.repairMult > 1f;
        var dv = DrivableRegistry.Nearest(me.pos, 7f);
        if (dv == null)
            foreach (var t in w.turrets) if (t != null && Vector3.Distance(t.transform.position, me.pos) < 5f) { dv = t; break; }
        if (canRepair && dv != null && dv.Health01 < 0.999f)
        {
            interactLabel = $"Hold F to repair {dv.DisplayName} ({dv.Health01 * 100f:0}%)";
            interactProgress = dv.Health01;
            if (held)
            {
                repairTick -= dt;
                if (repairTick <= 0f)
                {
                    repairTick = 0.25f;
                    try { GcWorld.HitDrivable(dv, new CombatHit { damage = 12f * me.cls.repairMult, kind = GcDamage.Repair, team = me.team, source = me, point = dv.Root.position }); } catch (System.Exception e) { Debug.LogException(e); }
                    w.fx.Sparks(w.DrivableCentre(dv), Vector3.up, 4, new Color(1f, 0.8f, 0.4f));
                }
            }
            return;
        }
        // Enter prompt.
        var near = DrivableRegistry.Nearest(me.pos, 8f);
        if (near != null) interactLabel = $"E: enter {near.DisplayName}";
        // Ammo crate.
        foreach (var dp in w.deployables)
            if (dp is GcCrate cr && dp.alive && !cr.medical && dp.team == me.team && Vector3.Distance(dp.pos, me.pos) < 3f) { interactLabel = "Ammo crate (walk into it to resupply)"; break; }
        interactProgress = 0f;
    }

    void UpdateLock(float dt)
    {
        var ws = me.Weapon;
        locked = false;
        if (ws == null || !ws.def.lockOn || !me.ads) { lockProgress = 0f; if (ws != null) ws.lockTarget = null; return; }
        object tgt = aimTrace.drivable != null ? (object)aimTrace.drivable : null;
        if (tgt == null && aimTrace.deployable is GcSentry s && s.team != me.team) tgt = s;
        if (tgt == null || (ws.lockTarget != null && ws.lockTarget != tgt)) { lockProgress = Mathf.Max(0f, lockProgress - dt * 2f); if (lockProgress <= 0f) ws.lockTarget = null; return; }
        lockProgress += dt / ws.def.lockTime;
        if (lockProgress >= 1f) { lockProgress = 1f; if (ws.lockTarget == null) GcAudio.Beacon(me.Eye); ws.lockTarget = tgt; locked = true; }
    }

    // ---- vehicles -----------------------------------------------------------------------------

    // Vehicles (merged with the vehicle work, 2026-12-18): E boards the nearest IDrivable that says it can be
    // entered (DrivableRegistry.Nearest; 4 m of the root, or the hull for big vehicles), the soldier's model is
    // the occupant (hidden while inside), Drive is called every frame with the keys (the vehicle work's
    // mapping), and Exit puts the soldier down at the exit point. A vehicle's Cam() binds the shared
    // VehicleCamera (it takes BattlefieldViewer.CameraOwner); turrets return null and keep this camera.
    void TryEnter()
    {
        var dv = DrivableRegistry.Nearest(me.pos, 4f);
        if (dv == null)
        {
            // Big hulls: their root can be far from the hatch; ask the vehicles themselves.
            float best = float.MaxValue;
            foreach (var d in DrivableRegistry.All)
            {
                if (d == null || (d is Object uo && uo == null) || d.Root == null) continue;
                bool can; try { can = d.CanEnter(me.pos); } catch { can = false; }
                if (!can) continue;
                float dd = (d.Root.position - me.pos).sqrMagnitude;
                if (dd < best) { best = dd; dv = d; }
            }
        }
        if (dv == null) { w.Message("Nothing to get into here"); return; }
        EnterDrivable(dv);
    }

    /// Board a drivable (a turret is manned, a vehicle's first free seat taken), wherever the soldier is:
    /// TryEnter checks the reach, tests and the test-battle launcher ("start in a vehicle") call this
    /// directly. True if aboard.
    public bool EnterDrivable(IDrivable dv)
    {
        if (dv == null || (dv is Object dvo && dvo == null) || me == null || me.life != GcLife.Alive) return false;
        if (driving != null) LeaveVehicle();
        int seat = 0;
        try
        {
            if (dv is GcStaticTurret t) { t.ManByPlayer(me); camYaw = t.yawDeg; camPitch = t.pitchDeg; }
            else
            {
                if (dv is VehicleBase vb) seat = Mathf.Max(0, vb.FreeSeat(0));
                dv.Enter(seat, me.go);
                if (dv is VehicleBase vb2) { seat = vb2.SeatOf(me.go); if (seat < 0) { w.Message($"{dv.DisplayName}: no free seat"); return false; } }
                me.vehicle = dv; me.seat = seat;
            }
        }
        catch (System.Exception e) { Debug.LogException(e); return false; }
        driving = dv;
        me.trigger = false; me.ads = false; cooking = false; armed = null;
        var vc = SafeCam(dv, seat);
        if (vc != null) { vehicleCam = vc; if (vc != cam) { cam.enabled = false; vc.enabled = true; } }
        w.Message($"In {dv.DisplayName} (seat {seat + 1}) — E to get out");
        return true;
    }

    /// Get out of whatever the soldier is in (tests, the launcher).
    public void LeaveVehicle() => ExitVehicle();

    static Camera SafeCam(IDrivable dv, int seat)
    {
        try { return dv.Cam(seat); } catch (System.Exception e) { Debug.LogException(e); return null; }
    }

    public void ForceExit()
    {
        if (driving == null) return;
        if (vehicleCam != null) { vehicleCam = null; cam.enabled = true; }
        driving = null;
        me.vehicle = null;
        BattlefieldViewer.CameraOwner = this;
    }

    void ExitVehicle()
    {
        var dv = driving;
        if (dv == null) return;
        Vector3 exitPos = me.pos;
        try { if (!(dv is Object uo && uo == null)) dv.Exit(me.seat, out exitPos); } catch (System.Exception e) { Debug.LogException(e); }
        if (dv is GcStaticTurret) { } else if (vehicleCam != null) camYaw = vehicleCam.transform.eulerAngles.y;
        if (vehicleCam != null) { vehicleCam = null; cam.enabled = true; }
        driving = null;
        me.vehicle = null;
        me.pos = w.FindStand(exitPos, 6f);
        me.vel = Vector3.zero;
        me.grounded = true;
        BattlefieldViewer.CameraOwner = this;
        w.Message("Out");
    }

    void DriveVehicle(float dt, float mx, float my)
    {
        var dv = driving;
        if (dv == null || (dv is Object o && o == null) || dv.Root == null || me.life == GcLife.Dead) { ForceExit(); return; }
        if (dv is VehicleBase dead && dead.Dead)
        {
            // Thrown clear of the wreck.
            ExitVehicle();
            w.Damage(me, new CombatHit { damage = 35f, kind = GcDamage.Explosive, explosive = true, point = me.pos, dir = Vector3.up, team = -1, force = 6f });
            return;
        }
        camYaw += mx; camPitch = Mathf.Clamp(camPitch + my, -60f, 70f);
        bool flyer = dv is VehicleBase fv && (fv.Spec.mover == VehicleMover.Heli || fv.Spec.mover == VehicleMover.Sub || fv.Spec.mover == VehicleMover.Jet);
        var input = new DriveInput
        {
            move = new Vector2((Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f),
                               (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1f : 0f)),
            vertical = (Input.GetKey(KeyCode.Space) ? 1f : 0f) - (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.C) || Input.GetKey(KeyCode.Q) ? 1f : 0f),
            look = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")),   // raw: the vehicle camera applies its own sensitivity
            fire1 = Input.GetMouseButton(0), fire2 = Input.GetMouseButton(1),
            boost = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
            brake = Input.GetKey(KeyCode.B) || (!flyer && Input.GetKey(KeyCode.Space)),
            special = Input.GetKey(KeyCode.F),
            exit = Input.GetKeyDown(KeyCode.E), seat = me.seat,
        };
        for (int i = 0; i < 4; i++)
        {
            if (!Input.GetKeyDown(KeyCode.Alpha1 + i) || i >= dv.Seats || i == me.seat) continue;
            if (dv is VehicleBase vb)
            {
                if (vb.SeatList[i].Taken) continue;
                vb.Enter(i, me.go);
                int got = vb.SeatOf(me.go);
                if (got >= 0) { me.seat = got; input.seat = got; vb.Cam(got); }
            }
            else { me.seat = i; input.seat = i; }
        }
        if (input.exit) { ExitVehicle(); return; }
        try { dv.Drive(input, dt); } catch (System.Exception e) { Debug.LogException(e); }
        if (Input.GetKeyDown(KeyCode.X)) SetFirstPerson(!FirstPerson);
    }

    // ---- camera -------------------------------------------------------------------------------

    void LateUpdate()
    {
        if (w == null || me == null || cam == null) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (w.paused) dt = 0f;
        var ws = me.Weapon;

        // Recoil recovery, trauma decay, kick spring.
        bool firing = w.time - me.lastFire < 0.12f;
        float rec = ws != null ? ws.def.recoilRecover : 8f;
        if (!firing) { recoilPitch = Mathf.MoveTowards(recoilPitch, 0f, rec * dt); recoilYaw = Mathf.MoveTowards(recoilYaw, 0f, rec * dt); }
        trauma = Mathf.Max(0f, trauma - dt * 1.4f);
        kick = Mathf.MoveTowards(kick, 0f, dt * 6f);
        dip = Mathf.Lerp(dip, 0f, dt * 6f);
        if (me.landImpact > 0f) { dip += me.landImpact * 0.25f; me.landImpact = 0f; }
        float adsTarget = me.ads && me.vehicle == null ? 1f : 0f;
        adsBlend = Mathf.MoveTowards(adsBlend, adsTarget, dt / Mathf.Max(0.05f, ws != null ? ws.def.adsTime : 0.2f));

        Quaternion look = Quaternion.Euler(-(camPitch + recoilPitch), camYaw + recoilYaw, 0f);
        float t = Time.unscaledTime;
        float tr2 = trauma * trauma;
        Quaternion shake = Quaternion.Euler((Mathf.PerlinNoise(t * 22f, 1f) - 0.5f) * 6f * tr2, (Mathf.PerlinNoise(2f, t * 22f) - 0.5f) * 6f * tr2, (Mathf.PerlinNoise(t * 18f, 5f) - 0.5f) * 8f * tr2);

        if (driving == null && !ReferenceEquals(BattlefieldViewer.CameraOwner, this)) BattlefieldViewer.CameraOwner = this;
        if (driving != null && vehicleCam == null) { ChaseCamera(look, shake); return; }
        if (driving != null) return;

        bool fp = FirstPerson || Scoped;
        Vector3 pivot;
        if (me.life == GcLife.Dead)
        {
            // Death cam: pull back and look at the body.
            pivot = me.pos + Vector3.up * 1.2f;
            Vector3 want = pivot - look * Vector3.forward * 6f + Vector3.up * 2f;
            camPos = CameraCollide(pivot, want);
            cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(pivot - camPos));
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, baseFov, dt * 4f);
            vm.SetActive(false);
            return;
        }
        float eye = me.EyeHeight;
        if (me.life == GcLife.Downed) eye = 0.4f;
        pivot = me.pos + Vector3.up * (eye - dip);
        if (me.swimming) { float wy = w.WaterY(me.pos); if (!float.IsNaN(wy)) pivot.y = wy + 0.35f; }

        // Head bob while walking (first person).
        float flat = new Vector2(me.vel.x, me.vel.z).magnitude;
        if (me.grounded && flat > 0.5f) bobT += dt * flat * 1.6f;
        Vector3 bob = fp && me.grounded ? new Vector3(Mathf.Cos(bobT) * 0.025f, Mathf.Abs(Mathf.Sin(bobT)) * 0.04f, 0f) * Mathf.Clamp01(flat / 4f) * (1f - adsBlend * 0.8f) : Vector3.zero;

        if (fp)
        {
            camPos = pivot + look * bob;
            cam.nearClipPlane = 0.03f;
        }
        else
        {
            float dist = Mathf.Lerp(me.stance == GcStance.Prone ? 2.2f : 2.7f, 1.35f, adsBlend) * (me.loadout.kit == InfantryKit.Powered ? 1.25f : 1f) + (me.sprinting ? 0.25f : 0f);
            Vector3 side = look * Vector3.right * (0.55f * shoulder);
            Vector3 want = pivot + side + Vector3.up * 0.18f - look * Vector3.forward * dist;
            camPos = CameraCollide(pivot + side * 0.3f, want);
            cam.nearClipPlane = 0.08f;
        }
        cam.transform.SetPositionAndRotation(camPos, look * shake);

        // FOV: sprint kick, slide kick, optic zoom.
        float fov = baseFov;
        if (me.sprinting) fov *= 1.09f;
        if (me.slideT > 0f) fov *= 1.14f;
        if (ws != null) fov = Mathf.Lerp(fov, baseFov * ws.def.adsZoom * (fp ? 1f : 1.08f), adsBlend);
        fovNow = Mathf.Lerp(fovNow, fov, 1f - Mathf.Exp(-dt * 14f));
        cam.fieldOfView = fovNow;

        // Aim: from the camera through the crosshair into the world; the gun shoots at that point.
        Vector3 fwd = cam.transform.forward;
        float skip = fp ? 0.2f : Vector3.Dot(pivot - camPos, fwd) + 0.3f;
        aimTrace = w.Trace(camPos + fwd * Mathf.Max(0f, skip), fwd, ws != null ? Mathf.Max(ws.def.range, 300f) : 300f, me.team, me);
        aimPoint = aimTrace.hit ? aimTrace.point : camPos + fwd * 400f;
        Vector3 muzzle = me.Muzzle;
        Vector3 aimDir = (aimPoint - muzzle);
        me.aimDir = aimDir.sqrMagnitude > 2f ? aimDir.normalized : fwd;
        if (Scoped && ws != null && ws.def.id == WeaponId.Sniper && !Input.GetKey(KeyCode.LeftShift))
        {
            // Scope sway (hold Shift to steady).
            me.aimDir = Quaternion.Euler(Mathf.Sin(t * 1.3f) * 0.25f, Mathf.Cos(t * 0.9f) * 0.3f, 0f) * me.aimDir;
        }

        // Viewmodel.
        bool showVm = fp && !Scoped && me.life == GcLife.Alive && !me.swimming && vmModel != null;
        if (vmModel != ws?.model) RefreshViewmodel();
        vm.SetActive(showVm);
        if (showVm)
        {
            Vector3 hip = new Vector3(0.16f, -0.17f, 0.3f), adsPos = new Vector3(0f, 0f, 0.2f) - vmModel.sight;
            Vector3 p = Vector3.Lerp(hip, adsPos, adsBlend);
            p += bob * 1.5f;
            p.z -= kick * 0.045f;
            Quaternion r = Quaternion.Euler(-kick * 4f, 0f, 0f);
            if (me.sprinting) { p += new Vector3(0.05f, -0.06f, -0.05f); r = Quaternion.Euler(18f, -28f, 8f); }
            if (ws != null && ws.reloading) { p += new Vector3(0f, -0.1f, 0f); r = r * Quaternion.Euler(25f, 10f, 25f); }
            if (me.swapT > 0f) p.y -= me.swapT * 0.5f;
            vm.transform.localPosition = p;
            vm.transform.localRotation = r;
        }
    }

    Vector3 CameraCollide(Vector3 from, Vector3 want)
    {
        Vector3 d = want - from;
        float len = d.magnitude;
        if (len < 0.01f) return want;
        d /= len;
        if (w.TraceTerrain(from, d, len + 0.3f, out float hit, out _, out _, false)) return from + d * Mathf.Max(0.2f, hit - 0.3f);
        // Never under the ground.
        float g = w.GroundY(want) + 0.25f;
        if (want.y < g) want.y = g;
        return want;
    }

    void ChaseCamera(Quaternion look, Quaternion shake)
    {
        var dv = driving;
        if (dv is GcStaticTurret t)
        {
            look = Quaternion.Euler(-t.pitchDeg, t.yawDeg, 0f);
            Vector3 eye = t.IsArtillery ? t.transform.position + Vector3.up * 3.5f - look * Vector3.forward * 7f : t.EyePoint;
            cam.transform.SetPositionAndRotation(eye, (t.IsArtillery ? Quaternion.Euler(-Mathf.Min(t.pitchDeg, 15f) + 8f, t.yawDeg, 0f) : look) * shake);
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, baseFov, 0.2f);
            Vector3 fwd = look * Vector3.forward;
            aimTrace = w.Trace(t.Muzzle, fwd, 600f, me.team, me, GcMask.All, t);
            aimPoint = t.IsArtillery ? t.predictedImpact : aimTrace.hit ? aimTrace.point : t.Muzzle + fwd * 600f;
            vm.SetActive(false);
            return;
        }
        // A generic vehicle without its own camera: chase it.
        Vector3 c = w.DrivableCentre(dv);
        float r = Mathf.Clamp(w.DrivableRadius(dv), 2f, 20f);
        Vector3 want = c + Vector3.up * r * 0.6f - look * Vector3.forward * r * 2.4f;
        camPos = CameraCollide(c + Vector3.up * r * 0.5f, want);
        cam.transform.SetPositionAndRotation(camPos, look * shake);
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, baseFov, 0.2f);
        Vector3 f2 = cam.transform.forward;
        aimTrace = w.Trace(camPos + f2 * r * 2.5f, f2, 600f, me.team, me, GcMask.All, dv);
        aimPoint = aimTrace.hit ? aimTrace.point : camPos + f2 * 600f;
        vm.SetActive(false);
    }

    public void OnRespawned()
    {
        armed = null; cooking = false; deadT = 0f; driving = null;
        camYaw = me.yaw;
        recoilPitch = recoilYaw = 0f;
        me.SetHidden(FirstPerson, true);
        RefreshViewmodel();
    }
}

using UnityEngine;

// ============================================================================================
// COMBATANT — one soldier on the ground battlefield, player or AI (2026-12-18, G6 direct control)
//
// Jacob: "Should feel like helldivers or halo or call of duty or battle field or battlefront." and
// "we need different kinds of units that are good at different kinds of things".
//
// State only: where it is (world metres; feet), how it is moving and standing (stand / crouch / prone,
// sprint, slide, swim), what it is carrying (two weapon states, grenades, two gadgets, medkits), how
// hurt it is (health, energy shield that regenerates after 4 s, armour by kit, suppression, EMP), and
// whether it is alive, DOWNED (bleeding out, can be revived) or dead. INTENTS (wishMove, aim, trigger,
// stance ...) are written by GcPlayer for the player and by GcBrain for AI; GcWorld turns them into
// movement, shots and damage the same way for both. The VIEW is the A2 infantry model (built with
// InfantryWeapon.None) holding a GcModels weapon at the pose's weapon frame, plus the loadout's helmet,
// visor and emblem overlays; deaths fall procedurally ("ragdoll-lite").
//
// ARMOUR BY KIT (health / armour / energy shield / speed):
//   Light 100 / 0 / 0 / 1.05   Medium 100 / 0.15 / 0 / 1.0   Heavy 115 / 0.3 / 0 / 0.92
//   Sealed 100 / 0.15 / 40 / 0.97   Powered 150 / 0.45 / 60 / 0.88
// (then x class and x species health multipliers). Effective armour = armour x (1 - armourPen).
// ============================================================================================
public enum GcStance { Stand, Crouch, Prone }
public enum GcLife { Alive, Downed, Dead }

public sealed class GcWeaponState
{
    public WeaponDef def;
    public GcWeaponModel model;
    public int mag, reserve;
    public float heat, overheatT;
    public float bloom;
    public float nextShot;
    public int burstLeft, shotIndex;
    public bool reloading, reloadEmpty;
    public float reloadT, reloadDur;
    public bool triggerPrev;
    public float lockT;
    public object lockTarget;     // IDrivable or Combatant being locked
    public bool beamOn;

    public GcWeaponState(WeaponDef d)
    {
        def = d;
        mag = d.UsesHeat ? 1 : d.mag;
        reserve = d.reserve;
        if (d.model != GcModel.None) model = GcModels.Weapon(d);
    }

    public bool Overheated => overheatT > 0f;
    public bool Empty => !def.UsesHeat && mag <= 0;
    public bool CanFire => !reloading && !Overheated && (def.UsesHeat || mag > 0 || def.mode == GcFireMode.Melee);
    public float AmmoShare => def.UsesHeat ? 1f - heat : def.mag > 0 ? mag / (float)def.mag : 1f;

    public bool StartReload(float speedMult = 1f)
    {
        if (def.UsesHeat || reloading || reserve <= 0 || mag >= def.mag || def.mode == GcFireMode.Melee) return false;
        reloading = true;
        reloadEmpty = mag == 0;
        reloadDur = (reloadEmpty ? def.reloadEmpty : def.reloadTactical) * speedMult;
        reloadT = 0f;
        burstLeft = 0;
        return true;
    }

    public void Refill(float share = 1f)
    {
        if (def.UsesHeat) { heat = 0f; overheatT = 0f; return; }
        reserve = Mathf.Max(reserve, Mathf.RoundToInt(def.reserve * share));
    }
}

public sealed class Combatant
{
    public int id;
    public string name;
    public int team;
    public bool isPlayer;
    public GcLoadout loadout;
    public ClassDef cls;
    public SpeciesTrait trait;
    public BodyPlan plan;

    // body
    public Vector3 pos, vel;
    public float yaw, pitch;               // body yaw (deg, 0 = +Z), look pitch (deg, + = up)
    public Vector3 aimDir = Vector3.forward;
    public bool grounded = true, swimming, sprinting, ads, wading;
    public GcStance stance;
    public float slideT, diveT, vaultT, airT;
    public float stimT;
    public float landImpact;

    // health
    public GcLife life;
    public float hp, maxHp, shield, maxShield, armour, shieldDelay;
    public float downT, downHp, reviveProgress;
    public float suppression, empT;
    public float lastHurt = -99f;
    public Vector3 lastHurtFrom;
    public Combatant lastAttacker;
    public WeaponId lastWeapon;
    public float deathT;
    public Vector3 deathVel, deathAxis;
    public float deathSpin;
    public bool deathFlung;

    // kit
    public GcWeaponState[] weapons = new GcWeaponState[2];
    public int current;
    public float swapT;
    public int grenades, medkits, underAmmo;
    public int[] gadgetCharges = new int[2];
    public float healLeft, meleeT, lastFire = -99f, cookT;
    public bool cooking;

    // intents (written by GcPlayer / GcBrain each frame or tick)
    public Vector3 wishMove;
    public bool wantSprint, wantJump, trigger, wantAds;
    public GcStance wantStance;

    // AI and squad
    public GcSquad squad;
    public GcBrain brain;
    public float spottedUntil;
    public IDrivable vehicle;
    public int seat;
    public int kills, deaths;

    // view
    public GameObject go;
    public GroundUnitRig rig;
    public GroundUnitModel model;
    public Transform weaponT, helmetT, emblemT;
    public MeshFilter weaponMF;
    public Renderer[] renderers;
    public bool hidden;

    public GcWeaponState Weapon => weapons[Mathf.Clamp(current, 0, weapons.Length - 1)];
    public bool Alive => life == GcLife.Alive;
    public bool Active => life != GcLife.Dead && vehicle == null;
    public bool Spotted(float now) => now < spottedUntil;
    public float Health01 => maxHp > 0 ? Mathf.Clamp01(hp / maxHp) : 0f;
    public float EyeHeight => swimming ? 1.55f : stance == GcStance.Prone ? 0.35f : stance == GcStance.Crouch ? 1.05f : (plan == BodyPlan.Avian ? 2.05f : 1.62f) * KitScale;
    public float KitScale => loadout != null && loadout.kit == InfantryKit.Powered ? 1.18f : 1f;
    public Vector3 Eye => pos + Vector3.up * EyeHeight;
    public Vector3 Chest => pos + Vector3.up * (stance == GcStance.Prone ? 0.25f : stance == GcStance.Crouch ? 0.8f : 1.2f * KitScale);
    public Vector3 Forward => Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;

    /// Health, armour and shield from kit, class and species (design §9 "armour (light, medium, heavy, sealed, powered)").
    public void ApplyKit()
    {
        float h = 100f, a = 0f, s = 0f;
        switch (loadout.kit)
        {
            case InfantryKit.Light: h = 100; a = 0f; break;
            case InfantryKit.Medium: h = 100; a = 0.15f; break;
            case InfantryKit.Heavy: h = 115; a = 0.3f; break;
            case InfantryKit.Sealed: h = 100; a = 0.15f; s = 40; break;
            case InfantryKit.Powered: h = 150; a = 0.45f; s = 60; break;
        }
        maxHp = h * cls.hpMult * trait.hpMult;
        armour = a;
        maxShield = s;
        hp = maxHp; shield = maxShield;
    }

    public float KitSpeed
    {
        get
        {
            switch (loadout.kit)
            {
                case InfantryKit.Light: return 1.05f;
                case InfantryKit.Heavy: return 0.92f;
                case InfantryKit.Sealed: return 0.97f;
                case InfantryKit.Powered: return 0.88f;
                default: return 1f;
            }
        }
    }

    /// Give the loadout's kit: weapons (with attachments), grenades, gadgets, medkits.
    public void Equip()
    {
        weapons[0] = new GcWeaponState(GcWeapons.Get(loadout.primaryWeapon).With(loadout.primaryAtt));
        weapons[1] = new GcWeaponState(GcWeapons.Get(loadout.secondaryWeapon).With(loadout.secondaryAtt));
        current = 0;
        grenades = cls.grenades;
        medkits = cls.medkits;
        underAmmo = loadout.primaryAtt.under == UnderKind.Launcher && weapons[0].def.attachable ? 3 : 0;
        gadgetCharges[0] = GcClasses.Charges(loadout.gadget1);
        gadgetCharges[1] = GcClasses.Charges(loadout.gadget2);
    }

    public GadgetKind Gadget(int i) => i == 0 ? loadout.gadget1 : loadout.gadget2;

    /// Pose-dependent hit volume: a capsule (a, b, radius) and the head sphere.
    public void HitShape(out Vector3 a, out Vector3 b, out float r, out Vector3 head, out float headR)
    {
        float k = KitScale;
        r = (loadout != null && loadout.kit == InfantryKit.Powered ? 0.42f : 0.32f);
        headR = 0.15f * k;
        if (life != GcLife.Alive || stance == GcStance.Prone)
        {
            Vector3 f = Forward;
            if (life == GcLife.Dead && deathAxis != Vector3.zero) f = Vector3.Cross(deathAxis, Vector3.up).normalized;
            a = pos + Vector3.up * 0.22f - f * 0.75f;
            b = pos + Vector3.up * 0.22f + f * 0.45f;
            head = pos + Vector3.up * 0.3f + f * 0.75f;
            return;
        }
        float top = stance == GcStance.Crouch ? 1.05f : 1.45f * k;
        if (swimming) { a = pos + Vector3.up * 0.9f; b = pos + Vector3.up * 1.35f; head = pos + Vector3.up * 1.6f; return; }
        a = pos + Vector3.up * 0.35f;
        b = pos + Vector3.up * top;
        head = pos + Vector3.up * (top + 0.25f * k);
    }

    // ---- view --------------------------------------------------------------------------------

    static readonly int[] PoseIndex = new int[5];
    /// How far the carry pose lifts the gun from the walk / stand frame toward the aim frame (0..0.9).
    public static float CarryRaise = 0.75f;

    /// Build the model for the loadout (species, kit, colours, helmet, emblem) under `parent`.
    public void BuildView(Transform parent, Color teamTint)
    {
        DestroyView();
        var req = UnitRequest.Soldier(loadout.species, loadout.kit, InfantryWeapon.None);
        model = GroundUnitModels.Get(req);
        plan = req.plan;
        Color tint = isPlayer || (squad != null && squad.playerSquad) ? Color.Lerp(teamTint, loadout.primary, 0.85f) : teamTint;
        rig = GroundUnitModels.Spawn(model, parent, pos, Quaternion.Euler(0f, yaw, 0f), tint, SpawnLod.FullOnly);
        rig.useUnscaledTime = true;
        rig.idleScan = false;
        go = rig.gameObject;
        go.name = name;
        var mat = GroundUnitModels.Material;

        var w = new GameObject("Weapon");
        w.transform.SetParent(go.transform, false);
        weaponT = w.transform;
        weaponMF = w.AddComponent<MeshFilter>();
        var wr = w.AddComponent<MeshRenderer>();
        wr.sharedMaterial = mat;
        GroundUnitModels.SetTint(wr, tint);

        var h = new GameObject("Helmet");
        h.transform.SetParent(go.transform, false);
        helmetT = h.transform;
        h.AddComponent<MeshFilter>().sharedMesh = GcModels.Helmet(plan, loadout.kit, loadout.helmet, loadout.secondary, loadout.visor);
        var hr = h.AddComponent<MeshRenderer>(); hr.sharedMaterial = mat; GroundUnitModels.SetTint(hr, tint);

        var e = new GameObject("Emblem");
        e.transform.SetParent(go.transform, false);
        emblemT = e.transform;
        e.AddComponent<MeshFilter>().sharedMesh = GcModels.Emblem(loadout.emblem, loadout.kit, loadout.secondary, loadout.primary);
        var er = e.AddComponent<MeshRenderer>(); er.sharedMaterial = mat; GroundUnitModels.SetTint(er, tint);

        renderers = go.GetComponentsInChildren<Renderer>(true);
        RefreshWeaponMesh();
        // Put the gun in the hands NOW: the world is paused behind the loadout screen at the start, so
        // UpdateView (which places it) did not run and the gun sat at the model's feet, in the ground, until
        // the first unpaused step (2026-12-18: "the player first appears with no gun in hand").
        go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
        PlaceAttachments();
    }

    public void RefreshWeaponMesh()
    {
        if (weaponMF == null) return;
        var ws = Weapon;
        weaponMF.sharedMesh = ws != null && ws.model != null ? ws.model.mesh : null;
    }

    public void DestroyView()
    {
        if (go != null) Object.Destroy(go);
        go = null; rig = null; weaponT = null; helmetT = null; emblemT = null; weaponMF = null; renderers = null;
    }

    public void SetHidden(bool hide, bool shadowsOnly = false)
    {
        hidden = hide;
        if (renderers == null) return;
        foreach (var r in renderers)
        {
            if (r == null) continue;
            if (shadowsOnly) { r.enabled = true; r.shadowCastingMode = hide ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly : UnityEngine.Rendering.ShadowCastingMode.On; }
            else { r.enabled = !hide; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; }
        }
    }

    static void Place(Transform t, Matrix4x4 m)
    {
        t.localPosition = m.GetColumn(3);
        t.localRotation = m.rotation;
        t.localScale = m.lossyScale;
    }

    /// Pose, place and (dead) topple the model. `firingRecently`: show the shouldered Aim pose.
    public void UpdateView(float dt, float now, bool firingRecently, float waterY)
    {
        if (go == null || rig == null) return;
        if (vehicle != null) { if (go.activeSelf) go.SetActive(false); return; }
        if (!go.activeSelf) go.SetActive(true);
        var t = go.transform;

        if (life == GcLife.Dead)
        {
            deathT += dt;
            rig.speed = 0f;
            if (deathFlung && deathT < 3f)
            {
                deathVel.y -= 18f * dt;
                t.position += deathVel * dt;
                t.rotation = Quaternion.AngleAxis(deathSpin * dt, deathAxis) * t.rotation;
                float g = GcWorld.I != null ? GcWorld.I.GroundY(t.position) : t.position.y;
                if (t.position.y < g && deathVel.y < 0f) { deathFlung = false; var p = t.position; p.y = g; t.position = p; pos = p; }
            }
            else
            {
                float fall = Mathf.Clamp01(deathT / 0.65f);
                float ang = fall * fall * 88f;   // accelerating topple
                t.position = pos + Vector3.up * (Mathf.Sin(fall * Mathf.PI) * 0.05f);
                if (deathAxis != Vector3.zero) t.rotation = Quaternion.AngleAxis(ang, deathAxis) * Quaternion.Euler(0f, yaw, 0f);
                if (deathT > 12f) t.position = pos - Vector3.up * Mathf.Clamp01((deathT - 12f) / 4f) * 0.6f;   // sink away
            }
            rig.frozenPose = true;
            if (rig.ShownPose != InfantryPose.Stand) rig.ShowPose(InfantryPose.Stand);
            PlaceAttachments();
            return;
        }

        Vector3 drawPos = pos;
        if (swimming && !float.IsNaN(waterY)) drawPos.y = waterY - 1.35f;
        t.position = drawPos;
        t.rotation = Quaternion.Euler(0f, yaw, 0f);
        float flat = new Vector2(vel.x, vel.z).magnitude;
        bool downed = life == GcLife.Downed;
        bool crouch = stance == GcStance.Crouch && !downed && !swimming;
        t.localScale = crouch ? new Vector3(1f, 0.72f, 1f) : Vector3.one;

        rig.prone = (stance == GcStance.Prone || downed) && !swimming;
        bool aimPose = (firingRecently || ads) && !sprinting && !rig.prone && !swimming;
        if (aimPose || crouch)
        {
            rig.frozenPose = true;
            if (rig.ShownPose != InfantryPose.Aim) rig.ShowPose(InfantryPose.Aim);
        }
        else
        {
            rig.frozenPose = false;
            rig.speed = flat > 0.3f ? flat * (sprinting ? 1.25f : 1f) : 0f;
        }
        PlaceAttachments();
        // Raise or lower the gun with the look pitch (a little, about the trigger hand).
        if (weaponT != null && rig.ShownPose == InfantryPose.Aim)
            weaponT.localRotation = weaponT.localRotation * Quaternion.Euler(-Mathf.Clamp(pitch, -35f, 35f) * 0.6f, 0f, 0f);
    }

    void PlaceAttachments()
    {
        if (model == null || model.weaponFrames == null) return;
        int p = (int)rig.ShownPose;
        if (weaponT != null)
        {
            var m = model.weaponFrames[p];
            var pose = rig.ShownPose;
            // Carry the gun at a ready, near-shouldered height instead of low at the hip: the walk and stand
            // frames are blended most of the way to the aim frame (not while sprinting, prone or swimming).
            bool carry = life == GcLife.Alive && !sprinting && !swimming && (pose == InfantryPose.Stand || pose == InfantryPose.WalkA || pose == InfantryPose.WalkB);
            if (carry)
            {
                var a = model.weaponFrames[(int)InfantryPose.Aim];
                weaponT.localPosition = Vector3.Lerp(m.GetColumn(3), a.GetColumn(3), CarryRaise);
                weaponT.localRotation = Quaternion.Slerp(m.rotation, a.rotation, CarryRaise + 0.1f);
                weaponT.localScale = m.lossyScale;
            }
            else Place(weaponT, m);
        }
        if (helmetT != null) Place(helmetT, model.headFrames[p]);
        if (emblemT != null) Place(emblemT, model.shoulderFrames[p]);
        if (weaponT != null && swimming) weaponT.localScale = Vector3.zero;   // slung while swimming
    }

    /// World muzzle point of the held weapon (falls back to the eye).
    public Vector3 Muzzle
    {
        get
        {
            var ws = Weapon;
            if (weaponT != null && ws != null && ws.model != null && go != null && go.activeInHierarchy && life == GcLife.Alive)
                return weaponT.TransformPoint(ws.model.muzzle);
            return Eye + Forward * 0.5f;
        }
    }

    public Vector3 EjectPort
    {
        get
        {
            var ws = Weapon;
            if (weaponT != null && ws != null && ws.model != null) return weaponT.TransformPoint(ws.model.eject);
            return Eye;
        }
    }
}

using UnityEngine;

// ============================================================================================
// SHIP COMBAT FX — the moving parts and the wounds of one drawn hull (2026-12-10)
//
// Added by ShipLights.Init next to the rig (one per drawn hull) and ticked from ShipLights.LateUpdate
// with the numbers the rig already worked out (pixels on screen, camera, world-per-pixel), so it adds
// no Update of its own and no per-frame allocation. Everything is keyed by the owner's race through
// RaceVfxProfile (the race × effect table) and budgeted by CombatFx (Settings: Combat effects).
//
// ---- PARTS (generated hulls: ShipPartRig, built by ShipParts.Attach) -----------------------------
//   TURRETS   heads yaw and barrels pitch onto the ship's current target (CombatManager.TargetOf) at the
//             part's traverse speed × the race's, clamped (±165° yaw, −6..50° pitch), and return to rest.
//             Kinetic barrels recoil (Kick, from CombatManager.FireOne via ShipLights.Recoil) and spring back.
//             Between shots, per race (RaceTurretIdle): Terran turrets SCAN slowly, Aquarii RIPPLE like
//             fronds, Pyrothian VENT heat after firing, Cryithn lenses PULSE, Sylvan barrels UNFURL for a
//             fight and fold away after it.
//   DISHES    spin slowly. DOORS slide open when craft launch (HangarLaunch), with amber launch lamps.
//   Animated only when the hull is at least CombatFx.TurretPx long on screen (LOD0 territory).
// ---- GLOWS (generated hulls: ShipGenOut anchors) -------------------------------------------------
//   Reactor cores pulse on the FleetClock (brighter under power); shield emitters flare when the shield
//   absorbs a hit and go dark while it is down. An Ionized ship's reactors stutter (systems overloaded),
//   and a dying ship's flicker and fail.
// ---- DAMAGE (every hull; class art uses its bounds-based damage points) --------------------------
//   < 75%  SCORCH: a per-renderer MaterialPropertyBlock darkens the base colour toward the race's scorch
//          tint and, on generated hulls, swaps in a pre-burnt copy of the civ's panel texture
//          (ShipModelGen.ScorchedPanel: noise burns + scratches, 3 levels). 8 steps, applied on change only.
//   < 50%  BREACHES (1–3 points): venting in the race's medium (atmosphere / vapour / magma / shards / sap),
//          sparks, flickering running lights, an exterior part (a turret, a dish) TEARS OFF and tumbles away
//          (ShipWrecks.Fling; class art throws a hull plate). Another at 25% and 12%.
//   < 25%  FIRES (1–3, CombatFx.MaxFires) at the breaches, heavy smoke, the fire loop (CombatAudio), and a
//          slow drifting roll (ShipLights.DamageRoll).
//   Health coming back (repairs) walks all of it back: scorch steps down, parts reattach, fires go out.
//   2026-12-14 additions: 75-50% occasional sparks off the scorched plating (smoke still from 60%); under 25%
//   the drive MISFIRES (ShipLights.EngineSputter: plume cores cut out at random, worse toward death).
// ---- REPAIR (2026-12-14, ShipRepair.IsRepairing, polled 4x/s) -------------------------------------
//   While a ship mends: blue-white WELDING sparks at its damage points (the breaches first), a teal SCAN
//   SWEEP — a bar of light gliding bow to stern and back — and, at a drydock or station, two or three
//   little repair DRONES circling the hull with blinking lamps. Field repair (W6, friendly space) has the
//   welding and the sweep only. Sprites are made on the ship's first repair, never for a whole ship.
// ---- 2026-12-18 (A5 space battle effects; Jacob: "Think through the space battles...") ------------------
//   An air-breathing (Burn) race's breaches vent a FROST plume — icy puffs and twinkling crystals
//   (SpaceFx.Frost) — beside the pale jet; a part tearing off leaves a small fire in the wound that burns
//   out in a few seconds (SpaceFx.BreachFire); an Ionized hull crackles with ion arcs between its damage
//   points. Cooling molten scars at hit points are SpaceFx's (CombatManager.ResolveHit -> SpaceFx.HullHit).
// ============================================================================================
public class ShipCombatFx : MonoBehaviour
{
    ShipLights rig;
    Unit unit;
    RaceVfxProfile vfx;
    ShipPartRig parts;
    ShipGenOut gen;
    int civ = -1;
    bool isStation;
    int seed;
    float hullLength;
    Bounds bounds;
    Vector3 up;

    // ---- turrets ----
    int[] turretPart = new int[0];     // yaw part index per turret
    int[] barrelPart = new int[0];     // its pitch part, or -1
    float[] yaw = new float[0], pitch = new float[0], recoil = new float[0], tPhase = new float[0];
    float[] ventIn = new float[0], lensIn = new float[0];
    float unfurl = 1f;
    int[] dishPart = new int[0];
    float dishAngle;
    int[] doorPart = new int[0];
    float[] doorOpen = new float[0], doorHold = new float[0];
    bool[] detached = new bool[0];      // per part
    bool partsRested = true;

    // ---- sprites ----
    class Spr { public Transform tr; public Renderer r; public bool on; public float baseScale; public float minPx; }
    Spr[] reactorSpr = new Spr[0], shieldSpr = new Spr[0], hangarSpr = new Spr[0], fireSpr = new Spr[0];
    Vector3[] reactorLocal = new Vector3[0], shieldLocal = new Vector3[0], hangarLocal = new Vector3[0];
    float shieldFlash, hangarLamp;
    bool spritesShown;

    // ---- damage ----
    Vector3[] points = new Vector3[0];  // root-local damage points (ShipLights)
    int[] breach = new int[3];
    int scorchStep;
    float ventT, sparkT, smokeT, audioT, rollPhase;
    int detachedCount;
    static MaterialPropertyBlock block;
    int fires;

    // ---- repair (2026-12-14) ----
    Spr scanSpr;
    Spr[] droneSpr;
    bool repairing, repairSprites;
    ShipRepair.Source repairSource;
    float repairCheck, weldT, scanPhase;
    static readonly Color WeldColour = new Color(0.75f, 0.95f, 1.8f);
    static readonly Color ScanColour = new Color(0.25f, 1.5f, 1.05f);
    static readonly Color DroneColour = new Color(0.6f, 1.3f, 1.8f);

    public bool Detached(int part) => part >= 0 && part < detached.Length && detached[part];

    // ============================================================================================
    // BUILD
    // ============================================================================================
    public void Init(ShipLights owner, Unit u, RaceVfxProfile profile, Vector3[] damagePoints, Bounds hullBounds,
                     Vector3 upLocal, float length, bool station)
    {
        rig = owner; unit = u; vfx = profile ?? RaceVfx.ForCiv(null);
        points = damagePoints ?? new Vector3[0];
        bounds = hullBounds; up = upLocal; hullLength = length; isStation = station;
        seed = u != null ? Mathf.Abs(u.id * 7349 + 11) : 11;
        rollPhase = (seed % 360) * Mathf.Deg2Rad;
        for (int i = 0; i < breach.Length; i++) breach[i] = points.Length > 0 ? (seed / (i + 1) + i * 5) % points.Length : 0;

        parts = GetComponent<ShipPartRig>();
        var gref = GetComponent<GeneratedShipRef>();
        if (gref != null && gref.Ship != null) { gen = gref.Ship.hardpoints; civ = gref.Ship.civ; }

        if (parts != null) BuildParts();
        if (gen != null) BuildGlows();
        fireSpr = new Spr[3];
        for (int i = 0; i < fireSpr.Length; i++) fireSpr[i] = MakeSpr("HullFire", FxKit.Dot(), length * 0.12f, 3f);
    }

    void BuildParts()
    {
        int n = parts.Count;
        detached = new bool[n];
        int nt = 0, nd = 0, ndoor = 0;
        for (int i = 0; i < n; i++)
        {
            if (parts.kind[i] == ShipPartKind.TurretYaw) nt++;
            else if (parts.kind[i] == ShipPartKind.Dish) nd++;
            else if (parts.kind[i] == ShipPartKind.Door) ndoor++;
        }
        turretPart = new int[nt]; barrelPart = new int[nt];
        yaw = new float[nt]; pitch = new float[nt]; recoil = new float[nt]; tPhase = new float[nt];
        ventIn = new float[nt]; lensIn = new float[nt];
        dishPart = new int[nd];
        doorPart = new int[ndoor]; doorOpen = new float[ndoor]; doorHold = new float[ndoor];
        int t = 0, d = 0, dr = 0;
        for (int i = 0; i < n; i++)
        {
            switch (parts.kind[i])
            {
                case ShipPartKind.TurretYaw:
                    turretPart[t] = i; barrelPart[t] = -1;
                    for (int j = i + 1; j < n; j++) if (parts.parent[j] == i) { barrelPart[t] = j; break; }
                    tPhase[t] = ((seed + t * 37) % 100) * 0.0628f;
                    lensIn[t] = (t % 4) * 0.35f;
                    t++;
                    break;
                case ShipPartKind.Dish: dishPart[d++] = i; break;
                case ShipPartKind.Door: doorPart[dr++] = i; break;
            }
        }
        // Sylvan barrels start folded until there is a fight.
        unfurl = vfx.turretIdle == RaceTurretIdle.Unfurl ? 0f : 1f;
    }

    void BuildGlows()
    {
        reactorLocal = gen.reactorP.ToArray();
        reactorSpr = new Spr[reactorLocal.Length];
        for (int i = 0; i < reactorSpr.Length; i++) reactorSpr[i] = MakeSpr("ReactorGlow", FxKit.Dot(), 0.55f, 1.5f);
        shieldLocal = gen.shieldP.ToArray();
        shieldSpr = new Spr[shieldLocal.Length];
        for (int i = 0; i < shieldSpr.Length; i++) shieldSpr[i] = MakeSpr("ShieldEmitter", FxKit.Dot(), 0.45f, 1.5f);
        int nh = Mathf.Min(gen.hangarP.Count, 6);
        hangarLocal = new Vector3[nh];
        hangarSpr = new Spr[nh];
        for (int i = 0; i < nh; i++) { hangarLocal[i] = gen.hangarP[i]; hangarSpr[i] = MakeSpr("LaunchLamp", FxKit.Dot(), 0.3f, 2f); }
    }

    Spr MakeSpr(string name, Texture tex, float scale, float minPx)
    {
        var r = FxKit.MakeQuad(transform, name, FxKit.SharedAdditive(tex));
        r.gameObject.SetActive(false);
        return new Spr { tr = r.transform, r = r, baseScale = scale, minPx = minPx, on = false };
    }

    // ============================================================================================
    // EVENTS (from ShipLights / ProjectileRenderer / CombatManager)
    // ============================================================================================

    /// A round left the barrel on part `barrel` (ShipPartRig index). `fraction` = CombatManager.RecoilFor.
    public void Kick(int barrel, float fraction)
    {
        for (int t = 0; t < turretPart.Length; t++)
        {
            if (barrelPart[t] != barrel && turretPart[t] != barrel) continue;
            bool kin = parts != null && parts.kinetic[turretPart[t]];
            float kick = kin ? Mathf.Clamp(0.05f + fraction * 1.6f, 0.05f, 0.24f) : 0.025f;
            recoil[t] = Mathf.Max(recoil[t], kick);
            if (vfx.turretIdle == RaceTurretIdle.Vent) ventIn[t] = 0.25f;
            if (vfx.turretIdle == RaceTurretIdle.LensPulse) lensIn[t] = 0f;
            return;
        }
    }

    /// The shield absorbed a hit: its emitters flare.
    public void ShieldFlash(float strength) => shieldFlash = Mathf.Min(1.5f, shieldFlash + 0.5f + strength * 2f);

    /// Strike craft (a hangar mount) launched from near `worldAt`: the nearest door opens, lamps strobe.
    public void HangarLaunch(Vector3 worldAt)
    {
        hangarLamp = 1.8f;
        if (doorPart.Length == 0) return;
        int best = 0; float bd = float.MaxValue;
        for (int i = 0; i < doorPart.Length; i++)
        {
            var tr = parts.part[doorPart[i]];
            if (tr == null) continue;
            float dd = (tr.position - worldAt).sqrMagnitude;
            if (dd < bd) { bd = dd; best = i; }
        }
        doorHold[best] = 1.6f;
    }

    // ============================================================================================
    // THE FRAME (called by ShipLights.LateUpdate while the hull is shown in system view)
    // ============================================================================================
    public void Tick(float dt, float px, bool detail, Quaternion camRot, float lossy, float wpp)
    {
        if (unit == null) return;
        float udt = Time.unscaledDeltaTime;
        float hf = unit.HealthFraction;

        TickScorch(hf);
        if (parts != null)
        {
            if (px >= CombatFx.TurretPx) { TickParts(dt, udt); partsRested = false; }
            else if (!partsRested) RestParts();
        }
        TickDetach(hf);
        // The drive misfires as the hull fails (2026-12-14) — set here, not in TickDamage, so the plumes
        // (drawn at any size over 2.5 px) stop sputtering as soon as repairs lift the hull past 25%.
        rig.EngineSputter = ShipLights.DamageEffects && hf < 0.25f && !isStation ? Mathf.Lerp(0.25f, 1f, Mathf.InverseLerp(0.25f, 0.03f, hf)) : 0f;

        // Repairing? (ShipRepair's cache; 4x a second is plenty for an effect that lasts days.)
        repairCheck -= udt;
        if (repairCheck <= 0f)
        {
            repairCheck = 0.25f;
            repairing = ShipRepair.IsRepairing(unit);
            repairSource = repairing ? ShipRepair.SourceOf(unit) : ShipRepair.Source.None;
        }

        if (!detail) { HideSprites(); rig.DamageRoll = Mathf.MoveTowards(rig.DamageRoll, 0f, udt * 2f); return; }
        spritesShown = true;
        TickGlows(hf, camRot, lossy, wpp, udt);
        TickDamage(hf, dt, udt, camRot, lossy, wpp);
        TickRepair(hf, udt, camRot, lossy, wpp);
    }

    // ---- repair: welding sparks, a scan sweep, drones (2026-12-14) -----------------------------------
    void TickRepair(float hf, float udt, Quaternion camRot, float lossy, float wpp)
    {
        if (!repairing)
        {
            if (repairSprites) HideRepairSprites();
            return;
        }
        if (!repairSprites) BuildRepairSprites();
        float len = WorldLen;
        var er = ExplosionRenderer.Instance;
        float time = Time.unscaledTime;

        // Welding: a blue-white glint and a couple of falling sparks at a damage point, breaches first.
        weldT -= udt;
        if (weldT <= 0f && er != null && points.Length > 0)
        {
            weldT = Random.Range(0.15f, 0.4f) / Mathf.Max(0.4f, CombatFx.BreachRate);
            int idx = hf < 0.5f && Random.value < 0.7f ? breach[Random.Range(0, breach.Length)] : Random.Range(0, points.Length);
            Vector3 p = transform.TransformPoint(points[idx]);
            er.Glint(p, WeldColour, len * 0.045f, 0.12f);
            Vector3 down = -transform.TransformDirection(up);
            for (int i = 0; i < 2; i++)
                er.Spark(p, (down + Random.insideUnitSphere * 0.8f).normalized * len * Random.Range(0.15f, 0.35f),
                         new Color(0.8f, 0.9f, 1f), Random.Range(0.2f, 0.35f), len * 0.012f);
        }

        // The scan sweep: a bar across the hull gliding stern -> bow -> stern (2.4 s a pass, a beat's rest).
        Vector3 bowL = rig.BowLocal, rightL = rig.RightLocal;
        scanPhase += udt / 2.4f;
        if (scanPhase > 2.25f) scanPhase -= 2.25f;
        float leg = Mathf.PingPong(Mathf.Min(scanPhase, 2f), 1f);
        float sweepOn = scanPhase < 2f ? Mathf.Sin(Mathf.Min(scanPhase, 2f) * Mathf.PI * 0.5f * 2f) : 0f;
        if (scanSpr != null && bowL.sqrMagnitude > 1e-6f)
        {
            float halfL = hullLength * 0.5f;
            Vector3 local = bounds.center + bowL * Mathf.Lerp(-halfL, halfL, leg);
            float width = Mathf.Abs(Vector3.Dot(bounds.size, rightL));
            if (width < 1e-4f) width = hullLength * 0.3f;
            Show(scanSpr, true);
            var t = scanSpr.tr;
            t.localPosition = local;
            t.rotation = FxKit.Streak(transform.TransformDirection(rightL));
            float w = Mathf.Max(hullLength * 0.035f * lossy, 1.5f * wpp) / lossy;
            float l = Mathf.Max(width * 1.25f * lossy, 4f * wpp) / lossy;
            t.localScale = new Vector3(w, l, 1f);
            Color c = ScanColour;
            c.a = Mathf.Clamp01(0.15f + 0.45f * Mathf.Abs(sweepOn));
            FxKit.SetColour(scanSpr.r, c);
        }

        // Drones: only at a drydock or a station, the yard's own work crews.
        int drones = repairSource == ShipRepair.Source.Yard ? 3 : repairSource == ShipRepair.Source.Station ? 2 : 0;
        for (int i = 0; i < droneSpr.Length; i++)
        {
            if (i >= drones) { Show(droneSpr[i], false); continue; }
            float a = time * (0.55f + 0.12f * i) + i * 2.1f + seed * 0.01f;
            Vector3 local = bounds.center
                          + bowL * Mathf.Cos(a) * hullLength * 0.62f
                          + rightL * Mathf.Sin(a) * Mathf.Max(hullLength * 0.25f, Mathf.Abs(Vector3.Dot(bounds.size, rightL)) * 0.75f)
                          + up * hullLength * (0.12f + 0.05f * Mathf.Sin(a * 1.7f));
            float blink = FleetClock.Strobe(0.8f, i * 0.33f, 0.25f);
            Draw(droneSpr[i], local, DroneColour * (1f + blink), 0.55f + 0.45f * blink, 1f, camRot, lossy, wpp);
        }
    }

    void BuildRepairSprites()
    {
        repairSprites = true;
        if (scanSpr == null) scanSpr = MakeSprMat("RepairScan", FxKit.SharedAdditive(FxKit.StreakTex()), 1f, 1.5f);
        if (droneSpr == null)
        {
            droneSpr = new Spr[3];
            for (int i = 0; i < droneSpr.Length; i++) droneSpr[i] = MakeSpr("RepairDrone", FxKit.Dot(), hullLength * 0.035f, 2.5f);
        }
    }

    Spr MakeSprMat(string name, Material mat, float scale, float minPx)
    {
        var r = FxKit.MakeQuad(transform, name, mat);
        r.gameObject.SetActive(false);
        return new Spr { tr = r.transform, r = r, baseScale = scale, minPx = minPx, on = false };
    }

    void HideRepairSprites()
    {
        Show(scanSpr, false);
        if (droneSpr != null) for (int i = 0; i < droneSpr.Length; i++) Show(droneSpr[i], false);
    }

    // ---- parts --------------------------------------------------------------------------------------
    void TickParts(float dt, float udt)
    {
        Unit target = CombatManager.TargetOf(unit);
        bool hasTarget = target != null && !target.IsDestroyed;
        bool fighting = hasTarget || CombatManager.InCombat(unit);
        Vector3 tPos = hasTarget ? CombatManager.PosOf(target) : Vector3.zero;
        float time = Time.unscaledTime;
        float step = Mathf.Min(dt > 0f ? dt : 0f, 0.1f);
        var er = ExplosionRenderer.Instance;
        float extras = CombatFx.Extras;

        // Sylvan: unfurl for a fight, fold away after it.
        if (vfx.turretIdle == RaceTurretIdle.Unfurl)
            unfurl = Mathf.MoveTowards(unfurl, fighting ? 1f : 0f, udt * (fighting ? 1.2f : 0.35f));

        for (int t = 0; t < turretPart.Length; t++)
        {
            int yi = turretPart[t];
            var yt = parts.part[yi];
            if (yt == null || detached[yi]) continue;
            Vector3 rest = parts.rest[yi];
            float wantYaw = 0f, wantPitch = 0f;

            if (hasTarget && yt.parent != null)
            {
                Vector3 dl = yt.parent.InverseTransformDirection(tPos - yt.position);
                var flat = new Vector3(dl.x, 0f, dl.z);
                if (flat.sqrMagnitude > 1e-10f)
                {
                    wantYaw = Mathf.Clamp(Vector3.SignedAngle(rest, flat, Vector3.up), -165f, 165f);
                    wantPitch = Mathf.Clamp(Mathf.Atan2(dl.y, flat.magnitude) * Mathf.Rad2Deg, -6f, 50f);
                }
                // Point defence twitches between incoming rounds.
                if (parts.slew[yi] > 200f) wantYaw += (Mathf.PerlinNoise(time * 1.7f, tPhase[t]) - 0.5f) * 40f;
            }
            else
            {
                switch (vfx.turretIdle)
                {
                    case RaceTurretIdle.Scan:
                        wantYaw = Mathf.Sin(time * 0.22f + tPhase[t]) * (fighting ? 35f : 16f);
                        break;
                    case RaceTurretIdle.Ripple:
                        wantYaw = Mathf.Sin(time * 1.1f + tPhase[t]) * 7f;
                        wantPitch = 4f + Mathf.Sin(time * 0.9f + tPhase[t] * 1.3f) * 4f;
                        break;
                }
            }

            float rate = parts.slew[yi] * Mathf.Max(0.2f, vfx.turretSlew);
            yaw[t] = Mathf.MoveTowardsAngle(yaw[t], wantYaw, rate * step);
            pitch[t] = Mathf.MoveTowards(pitch[t], wantPitch, rate * 0.6f * step);
            yt.localRotation = Quaternion.AngleAxis(yaw[t], Vector3.up);
            if (vfx.turretIdle == RaceTurretIdle.Unfurl) yt.localScale = Vector3.one * Mathf.Lerp(0.72f, 1f, unfurl);

            recoil[t] *= Mathf.Exp(-11f * step);
            int bi = barrelPart[t];
            if (bi >= 0 && parts.part[bi] != null)
            {
                var bt = parts.part[bi];
                Quaternion pq = Quaternion.AngleAxis(pitch[t], Vector3.Cross(rest, Vector3.up));
                bt.localRotation = pq;
                bt.localPosition = parts.restPos[bi] - (pq * rest) * recoil[t];
                if (vfx.turretIdle == RaceTurretIdle.Unfurl)
                {
                    float k = Mathf.Lerp(0.3f, 1f, unfurl);
                    var a = new Vector3(Mathf.Abs(rest.x), Mathf.Abs(rest.y), Mathf.Abs(rest.z));
                    bt.localScale = Vector3.one + a * (k - 1f);
                }
            }

            if (er == null || extras <= 0f) continue;
            // Pyrothian: the turret exhales heat a beat after it fires.
            if (ventIn[t] > 0f)
            {
                ventIn[t] -= udt;
                if (ventIn[t] <= 0f)
                {
                    Vector3 vp = yt.position + transform.TransformDirection(up) * hullLength * 0.03f * Mathf.Abs(transform.lossyScale.x);
                    float sz = WorldLen * 0.05f;
                    er.Ember(vp, transform.TransformDirection(up) * sz * 2f, vfx.damageColour, sz * 0.6f, 0.5f);
                    if (Random.value < extras) er.Vent(vp, transform.TransformDirection(up) * sz * 1.5f, new Color(0.25f, 0.17f, 0.13f), sz, 0.35f, 0.9f);
                }
            }
            // Cryithn: the lens pulses — fast in a fight, slow at peace.
            if (vfx.turretIdle == RaceTurretIdle.LensPulse)
            {
                lensIn[t] -= udt;
                if (lensIn[t] <= 0f)
                {
                    lensIn[t] = (fighting ? 1.3f : 4.2f) + (t % 3) * 0.2f;
                    var mz = parts.MuzzleOf(bi);
                    if (mz != null && Random.value < extras)
                        er.Glint(mz.position, Color.Lerp(vfx.weaponTint, vfx.beamAlt, 0.5f), WorldLen * (fighting ? 0.06f : 0.035f), 0.35f);
                }
            }
        }

        // Dishes turn; doors slide.
        dishAngle += udt * 14f;
        for (int i = 0; i < dishPart.Length; i++)
        {
            var tr = parts.part[dishPart[i]];
            if (tr != null && !detached[dishPart[i]]) tr.localRotation = Quaternion.AngleAxis(dishAngle * (i % 2 == 0 ? 1f : -0.7f) + i * 137f, Vector3.up);
        }
        for (int i = 0; i < doorPart.Length; i++)
        {
            int di = doorPart[i];
            var tr = parts.part[di];
            if (tr == null) continue;
            if (doorHold[i] > 0f) doorHold[i] -= udt;
            doorOpen[i] = Mathf.MoveTowards(doorOpen[i], doorHold[i] > 0f ? 1f : 0f, udt * (doorHold[i] > 0f ? 2.6f : 1.1f));
            float e = doorOpen[i] * doorOpen[i] * (3f - 2f * doorOpen[i]);
            tr.localPosition = parts.restPos[di] + Vector3.up * parts.travel[di] * e;
        }
    }

    /// Too small to see turning: put everything at rest once (the merged mid LOD shows rest anyway).
    void RestParts()
    {
        partsRested = true;
        if (parts == null) return;
        for (int i = 0; i < parts.Count; i++)
        {
            var tr = parts.part[i];
            if (tr == null) continue;
            tr.localRotation = Quaternion.identity;
            tr.localPosition = parts.restPos[i];
        }
        for (int t = 0; t < yaw.Length; t++) { yaw[t] = 0f; pitch[t] = 0f; recoil[t] = 0f; }
        for (int i = 0; i < doorOpen.Length; i++) { doorOpen[i] = 0f; doorHold[i] = 0f; }
    }

    float WorldLen => hullLength * Mathf.Abs(transform.lossyScale.x);

    // ---- glows ----------------------------------------------------------------------------------------
    void TickGlows(float hf, Quaternion camRot, float lossy, float wpp, float udt)
    {
        float time = Time.unscaledTime;
        // Power: steady when whole, stuttering when Ionized (overloaded) or badly hurt, failing near death.
        float power = 1f;
        bool ion = Ionization.Ionized(unit);
        if (ion || hf < 0.5f)
        {
            float n = Mathf.PerlinNoise(time * (ion ? 9f : 5f), seed * 0.01f);
            float dip = ion ? 0.75f : Mathf.InverseLerp(0.5f, 0.05f, hf) * 0.9f;
            power = 1f - dip * (n > 0.45f ? 1f : 0.3f);
        }
        // Ionized: arcs crawl between damage points now and then (2026-12-18, SpaceFx.IonArc).
        if (ion && points.Length > 1 && Random.value < udt * 2.2f * Mathf.Max(0.35f, CombatFx.Extras))
        {
            int a = Random.Range(0, points.Length), b = (a + 1 + Random.Range(0, points.Length - 1)) % points.Length;
            SpaceFx.IonArc(transform.TransformPoint(points[a]), transform.TransformPoint(points[b]), Ionization.IonColour * 2.2f,
                           Random.Range(0.15f, 0.3f), transform, WorldLen * 0.01f);
        }
        float throttle = rig != null ? rig.Throttle : 0f;
        Color rc = vfx.thrusterTail;
        float breathe = FleetClock.Breathe(RaceVfx.SnapBeats(2f), (seed % 4) * 0.25f, 0.35f);
        for (int i = 0; i < reactorSpr.Length; i++)
            Draw(reactorSpr[i], reactorLocal[i], Color.Lerp(rc, Color.white, 0.35f) * (1.4f + throttle), 0.55f * breathe * power,
                 0.8f + 0.25f * throttle, camRot, lossy, wpp);

        shieldFlash = Mathf.MoveTowards(shieldFlash, 0f, udt * 2.5f);
        bool down = unit.MaxShield > 0 && unit.Shield <= 0.01f;
        bool combat = CombatManager.InCombat(unit);
        for (int i = 0; i < shieldSpr.Length; i++)
        {
            float a = down ? 0f : (combat ? 0.35f : 0.18f) + shieldFlash * 0.7f;
            Draw(shieldSpr[i], shieldLocal[i], vfx.shieldColour * (1.3f + shieldFlash * 1.5f), a * power, 0.8f + shieldFlash * 0.6f, camRot, lossy, wpp);
        }

        hangarLamp = Mathf.MoveTowards(hangarLamp, 0f, udt);
        for (int i = 0; i < hangarSpr.Length; i++)
        {
            float k = hangarLamp > 0f ? FleetClock.Strobe(0.5f, i * 0.25f, 0.4f) : 0f;
            Draw(hangarSpr[i], hangarLocal[i], new Color(2.2f, 1.3f, 0.35f), k * Mathf.Clamp01(hangarLamp), 1f, camRot, lossy, wpp);
        }
    }

    // ---- scorch (MaterialPropertyBlock, on change only) ----------------------------------------------
    void TickScorch(float hf)
    {
        float s = Mathf.Clamp01(Mathf.InverseLerp(0.75f, 0.05f, hf));
        int stepNow = Mathf.RoundToInt(s * 8f);
        if (stepNow == scorchStep) return;
        scorchStep = stepNow;
        ApplyScorch(stepNow / 8f);
    }

    void ApplyScorch(float s)
    {
        if (rig == null) return;
        if (block == null) block = new MaterialPropertyBlock();
        int level = s >= 0.74f ? 3 : s >= 0.45f ? 2 : s > 0.01f ? 1 : 0;
        Texture burnt = civ >= 0 && level > 0 ? ShipModelGen.ScorchedPanel(civ, level) : null;
        var rs = rig.HullRenderers;
        for (int i = 0; i < rs.Length; i++)
        {
            var r = rs[i];
            if (r == null) continue;
            var mats = r.sharedMaterials;
            for (int j = 0; j < mats.Length; j++)
            {
                var m = mats[j];
                if (m == null) continue;
                int id = HullMaterials.BaseColorId(m);
                if (id < 0) continue;
                r.GetPropertyBlock(block, j);
                Color c = m.GetColor(id);
                Color dark = new Color(c.r * vfx.scorchTint.r, c.g * vfx.scorchTint.g, c.b * vfx.scorchTint.b, c.a);
                block.SetColor(id, Color.Lerp(c, dark, s * 0.55f));
                // The generated hull slot: a burnt copy of its panel texture (decal-like patches + scratches).
                if (civ >= 0 && j == 0)
                {
                    int tid = HullMaterials.BaseMapId(m);
                    if (tid >= 0)
                    {
                        Texture orig = m.GetTexture(tid);
                        Texture use = burnt != null ? burnt : orig;
                        if (use != null) block.SetTexture(tid, use);
                    }
                }
                r.SetPropertyBlock(block, j);
            }
        }
    }

    // ---- detaching parts ---------------------------------------------------------------------------
    static readonly float[] DetachAt = { 0.5f, 0.25f, 0.12f };

    void TickDetach(float hf)
    {
        // Repairs: put parts back once the hull is clearly above the line they came off at.
        while (detachedCount > 0 && hf > DetachAt[detachedCount - 1] + 0.08f)
        {
            detachedCount--;
            Reattach();
        }
        if (detachedCount < DetachAt.Length && hf < DetachAt[detachedCount])
        {
            detachedCount++;
            DetachOne();
        }
    }

    void DetachOne()
    {
        if (!VisibilityService.ShownToPlayer(unit) || !FxKit.SystemView) return;
        var er = ExplosionRenderer.Instance;
        Vector3 centre = transform.TransformPoint(bounds.center);
        if (parts != null)
        {
            int n = parts.Count, pick = -1;
            for (int k = 0; k < n; k++)
            {
                int i = (seed + detachedCount * 7 + k) % n;
                if (parts.parent[i] >= 0 || detached[i] || parts.kind[i] == ShipPartKind.Door) continue;
                pick = i; break;
            }
            if (pick >= 0)
            {
                detached[pick] = true;
                Vector3 vel = UnitModelRenderer.VelocityOf(unit);
                Vector3 outward = (parts.part[pick].position - centre);
                outward = outward.sqrMagnitude > 1e-8f ? outward.normalized : transform.TransformDirection(up);
                Vector3 throwV = vel + (outward + transform.TransformDirection(up) * 0.6f).normalized * WorldLen * Random.Range(0.25f, 0.5f);
                Vector3 spin = Random.onUnitSphere * Random.Range(90f, 240f);
                for (int i = 0; i < n; i++)
                {
                    if (i != pick && parts.parent[i] != pick) continue;
                    var rr = parts.rend[i];
                    if (rr == null) continue;
                    var mf = rr.GetComponent<MeshFilter>();
                    if (mf != null) ShipWrecks.Fling(mf.sharedMesh, rr, rr.transform.position, rr.transform.rotation, rr.transform.lossyScale, throwV, spin, Random.Range(4f, 7f), vfx);
                    rr.enabled = false;
                }
                if (er != null) Burst(er, parts.part[pick].position, outward);
                return;
            }
        }
        // Class art (or nothing left to lose): a plate of the hull itself tears away.
        if (points.Length > 0 && rig != null && rig.HullRenderers.Length > 0)
        {
            Vector3 p = transform.TransformPoint(points[breach[detachedCount % breach.Length]]);
            Vector3 outward = (p - centre).sqrMagnitude > 1e-8f ? (p - centre).normalized : Vector3.up;
            ShipWrecks.FlingPlate(p, rig.HullRenderers[0], WorldLen * 0.12f, UnitModelRenderer.VelocityOf(unit) + outward * WorldLen * 0.35f, vfx);
            if (er != null) Burst(er, p, outward);
        }
    }

    void Burst(ExplosionRenderer er, Vector3 at, Vector3 outward)
    {
        float sz = WorldLen * 0.12f;
        if (vfx.damageStyle == RaceDamage.Shatter) er.Shards(at, outward, vfx.damageColour, 10, sz * 0.4f, WorldLen * 1.5f);
        else er.Secondary(at, Mathf.Max(0.25f, sz * 2f));
        // The wound burns for a few seconds, then the vacuum puts it out (2026-12-18).
        if (ShipLights.DamageEffects) SpaceFx.BreachFire(rig, at, vfx);
        CombatAudio.Breach(at, unit);
    }

    void Reattach()
    {
        if (parts == null) return;
        for (int i = parts.Count - 1; i >= 0; i--)
        {
            if (!detached[i]) continue;
            detached[i] = false;
            for (int j = 0; j < parts.Count; j++)
                if ((j == i || parts.parent[j] == i) && parts.rend[j] != null) parts.rend[j].enabled = true;
            return;
        }
    }

    // ---- breaches, fires, smoke ------------------------------------------------------------------------
    void TickDamage(float hf, float dt, float udt, Quaternion camRot, float lossy, float wpp)
    {
        var er = ExplosionRenderer.Instance;
        bool on = ShipLights.DamageEffects && points.Length > 0;
        float len = WorldLen;
        Vector3 centre = transform.TransformPoint(bounds.center);

        // ---- the slow roll of a crippled hull (drawn by ShipLights on the hull's own parts) ----
        float rollWant = 0f;
        if (on && hf < 0.25f && !isStation)
            rollWant = Mathf.Sin(Time.unscaledTime * 0.33f + rollPhase) * Mathf.Lerp(2f, 7f, Mathf.InverseLerp(0.25f, 0f, hf));
        rig.DamageRoll = Mathf.MoveTowards(rig.DamageRoll, rollWant, udt * 3f);
        rig.LightFlicker = on && hf < 0.5f ? Mathf.InverseLerp(0.5f, 0.05f, hf) : 0f;

        fires = on && hf < 0.25f ? Mathf.Min(CombatFx.MaxFires, hf < 0.1f ? 3 : hf < 0.18f ? 2 : 1) : 0;
        for (int i = 0; i < fireSpr.Length; i++)
        {
            if (i >= fires) { Show(fireSpr[i], false); continue; }
            Vector3 local = points[breach[i]];
            float flick = 0.55f + 0.45f * Mathf.PerlinNoise(Time.time * 7f + i * 3.1f, seed * 0.13f);
            Color fc;
            float size = 1f;
            switch (vfx.damageStyle)
            {
                case RaceDamage.Shatter: fc = vfx.damageColour * (1.2f + flick); size = 0.6f; break;          // a crystal glow, not a flame
                case RaceDamage.Vapour: fc = new Color(0.6f, 1.2f, 1.6f) * flick; size = 0.55f; break;          // arcing, sputtering
                case RaceDamage.Sap: fc = new Color(1.3f, 0.75f, 0.2f) * (0.6f + 0.6f * flick); size = 0.75f; break; // smouldering
                case RaceDamage.Magma: fc = new Color(2.4f, 0.8f, 0.12f) * flick; size = 1.2f; break;
                default: fc = new Color(1.9f, 0.7f, 0.15f) * flick; break;
            }
            Draw(fireSpr[i], local, fc, flick, (0.7f + 0.5f * flick) * size, camRot, lossy, wpp);
        }

        if (!on || er == null || dt <= 0f || hf > 0.75f) { ReportAudio(hf, udt, centre); return; }

        // 75-50% (2026-12-14): the scorched plating throws an occasional spark — damaged, not yet hurt.
        if (hf >= 0.5f)
        {
            sparkT -= dt;
            if (sparkT <= 0f)
            {
                sparkT = Random.Range(1.2f, 2.6f) / Mathf.Max(0.4f, CombatFx.BreachRate);
                Vector3 sp = transform.TransformPoint(points[Random.Range(0, points.Length)]);
                if (vfx.damageStyle == RaceDamage.Shatter) er.Glint(sp, vfx.damageColour, len * 0.035f, 0.25f);
                else
                    for (int i = 0; i < 2; i++)
                        er.Spark(sp, Random.onUnitSphere * Random.Range(0.5f, 1.3f), new Color(1f, 0.75f, 0.35f), Random.Range(0.18f, 0.32f), len * 0.04f);
            }
            if (hf > 0.6f) { ReportAudio(hf, udt, centre); return; }
        }

        float sev = Mathf.InverseLerp(0.6f, 0.0f, hf);
        // The graphics quality's particle dial (2026-12-18, docs/lod-and-graphics.md "Particles"): smoke,
        // vents and sparks come this much more (or less) often. 1 at Medium, so Medium is unchanged.
        float puffRate = Mathf.Max(0.4f, GraphicsQuality.D.particles);
        // ---- smoke: wisps from 60%, a heavy pall under 25% ----
        smokeT -= dt;
        if (smokeT <= 0f)
        {
            smokeT = Mathf.Lerp(0.7f, 0.1f, sev) * Random.Range(0.7f, 1.3f) / Mathf.Max(0.4f, CombatFx.BreachRate) / puffRate;
            Vector3 p = transform.TransformPoint(points[hf < 0.5f ? breach[Random.Range(0, 3)] : Random.Range(0, points.Length)]);
            Color smoke = vfx.damageSmoke;
            if (vfx.damageStyle == RaceDamage.Shatter) er.Glint(p, vfx.damageColour, len * 0.05f, 0.3f);
            else er.Smoke(p, len * Mathf.Lerp(0.22f, hf < 0.25f ? 0.55f : 0.4f, sev), smoke, Mathf.Lerp(0.3f, 0.65f, sev), Mathf.Lerp(0.9f, 1.8f, sev));
        }

        if (hf < 0.5f)
        {
            // ---- breaches vent in the race's medium ----
            int nb = hf < 0.15f ? 3 : hf < 0.3f ? 2 : 1;
            ventT -= dt;
            if (ventT <= 0f)
            {
                ventT = Mathf.Lerp(0.45f, 0.14f, sev) * Random.Range(0.7f, 1.3f) / Mathf.Max(0.4f, CombatFx.BreachRate) / puffRate;
                Vector3 p = transform.TransformPoint(points[breach[Random.Range(0, nb)]]);
                Vector3 outward = (p - centre).sqrMagnitude > 1e-8f ? (p - centre).normalized : Vector3.up;
                Vent(er, p, outward, len);
            }
            // ---- sparks (crystal glints for Cryithn) ----
            sparkT -= dt;
            if (sparkT <= 0f)
            {
                sparkT = Mathf.Lerp(0.5f, 0.15f, sev) * Random.Range(0.6f, 1.4f) / Mathf.Max(0.4f, CombatFx.BreachRate) / puffRate;
                Vector3 p = transform.TransformPoint(points[breach[Random.Range(0, nb)]]);
                if (vfx.damageStyle == RaceDamage.Shatter)
                    er.Shards(p, (p - centre), vfx.damageColour, 2, len * 0.025f, len * 0.6f);
                else
                {
                    int n = Random.Range(2, 5);
                    for (int i = 0; i < n; i++)
                        er.Spark(p, Random.onUnitSphere * Random.Range(0.6f, 1.6f), new Color(1f, 0.7f, 0.3f), Random.Range(0.2f, 0.4f), len * 0.05f);
                }
            }
            // ---- fires throw embers ----
            if (fires > 0 && CombatFx.Extras > 0f && Random.value < dt * 6f * fires * CombatFx.Extras)
            {
                Vector3 p = transform.TransformPoint(points[breach[Random.Range(0, fires)]]);
                if (vfx.damageStyle != RaceDamage.Shatter && vfx.damageStyle != RaceDamage.Vapour)
                    er.Ember(p, (p - centre).normalized * len * 0.3f + Random.insideUnitSphere * len * 0.1f, vfx.damageColour, len * 0.03f, 0.7f);
            }
        }
        ReportAudio(hf, udt, centre);
    }

    void Vent(ExplosionRenderer er, Vector3 p, Vector3 outward, float len)
    {
        Vector3 v = (outward + Random.insideUnitSphere * 0.3f).normalized;
        switch (vfx.damageStyle)
        {
            case RaceDamage.Vapour:
                er.Vent(p, v * len * 1.4f, vfx.damageColour, len * 0.16f, 0.55f, 0.8f);
                er.Vent(p, v * len * 0.9f, vfx.damageSmoke, len * 0.22f, 0.35f, 1.1f);
                break;
            case RaceDamage.Magma:
                for (int i = 0; i < 2; i++) er.Ember(p, (v + Random.insideUnitSphere * 0.4f) * len * 0.5f, vfx.damageColour, len * 0.035f, 1.1f);
                er.Vent(p, v * len * 0.5f, vfx.damageSmoke, len * 0.2f, 0.5f, 1.2f);
                break;
            case RaceDamage.Shatter:
                er.Shards(p, v, vfx.damageColour, 3, len * 0.03f, len * 0.9f);
                break;
            case RaceDamage.Sap:
                for (int i = 0; i < 2; i++) er.Ember(p, (v + Random.insideUnitSphere * 0.5f) * len * 0.25f, vfx.damageColour, len * 0.025f, 1.4f);
                er.Vent(p, v * len * 0.35f, vfx.damageSmoke, len * 0.18f, 0.4f, 1.3f);
                break;
            default:   // atmosphere: a pale jet that disperses fast, freezing as it goes (2026-12-18: SpaceFx.Frost)
                er.Vent(p, v * len * 1.6f, new Color(0.78f, 0.8f, 0.84f), len * 0.14f, 0.45f, 0.6f);
                SpaceFx.Frost(p, v, len);
                break;
        }
    }

    void ReportAudio(float hf, float udt, Vector3 centre)
    {
        audioT -= udt;
        if (audioT > 0f) return;
        audioT = 0.25f;
        if (fires > 0) CombatAudio.ReportFire(centre, fires / 3f, vfx);
        float th = rig != null ? rig.Throttle : 0f;
        if (th > 0.25f && !isStation) CombatAudio.ReportEngine(centre, th, WorldLen);
    }

    // ---- sprite drawing (same rules as ShipLights.Draw: world size with a pixel floor) ---------------
    void Draw(Spr f, Vector3 local, Color colour, float alpha, float scaleMul, Quaternion camRot, float lossy, float wpp)
    {
        if (f == null) return;
        if (alpha <= 0.005f) { Show(f, false); return; }
        Show(f, true);
        f.tr.localPosition = local;
        f.tr.rotation = camRot;
        float world = Mathf.Max(f.baseScale * scaleMul * lossy, f.minPx * wpp);
        f.tr.localScale = Vector3.one * (world / lossy);
        colour.a = Mathf.Clamp01(alpha);
        FxKit.SetColour(f.r, colour);
    }

    static void Show(Spr f, bool on)
    {
        if (f == null || f.on == on || f.tr == null) return;
        f.on = on;
        f.tr.gameObject.SetActive(on);
    }

    public void HideSprites()
    {
        if (!spritesShown) return;
        spritesShown = false;
        for (int i = 0; i < reactorSpr.Length; i++) Show(reactorSpr[i], false);
        for (int i = 0; i < shieldSpr.Length; i++) Show(shieldSpr[i], false);
        for (int i = 0; i < hangarSpr.Length; i++) Show(hangarSpr[i], false);
        for (int i = 0; i < fireSpr.Length; i++) Show(fireSpr[i], false);
        if (repairSprites) HideRepairSprites();
    }
}

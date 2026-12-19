using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHOOTING AT EACH OTHER
//
// The rule the whole system rests on: SHIPS FIGHT WHEN THEY ARE NEAR SOMETHING THEY HATE. There is no
// attack order, no combat mode, no separate battle screen. A warship that finds itself within weapons
// range of a hostile hull opens fire, and it keeps firing until one of them is gone or out of range.
//
// That choice is load-bearing rather than a shortcut. An explicit attack order would mean combat only
// happens when the player is watching and clicking, which makes escorting pointless (the escort would
// need orders too), makes ancient defences impossible (nobody orders those), and makes a transport
// jumped in deep space a non-event. Proximity means the player's real decision is WHERE THEY SEND
// THINGS AND WITH WHAT — which is the decision the rest of the game is about.
//
// ---- WHAT A TICK DOES -------------------------------------------------------------------------
//
//   1. Group every living unit by locality, so a fight is resolved against a handful of neighbours
//      rather than against every ship in the galaxy. Combat ranges are tens of units; fleets are
//      hundreds apart.
//   2. For each armed unit, pick a target — the most dangerous thing it can reach, because a screen
//      of fighters in front of a dreadnought should not soak the dreadnought's fire.
//   3. Fire every mount that has come off cooldown, CAN AFFORD TO, and has a firing solution — once
//      each, and a mount that fires a salvo keeps sending rounds for the next few frames.
//   4. Let point-defence mounts swat down whatever is inbound.
//
// ---- FIRING ARCS (2026-12-09) ------------------------------------------------------------------
//
// A ship built from a design carries each weapon system's facing and arc (FiringArcs.ForMounts). A
// mount fires, and a point-defence mount engages a round, only inside its arc measured against the
// drawn hull's CURRENT heading — so where a ship points is now a combat question. Checked before the
// magazine is asked, so an out-of-arc mount never spends a round or a charge, and keeps its cooldown
// ready for the moment it bears. Rounds still owed from a salvo already paid for leave regardless.
// Retargeting prefers a hostile some mount can bear on. Catalogue ships fire all-round exactly as
// before. A ship with no drawn hull uses a SIMULATED heading (UpdateHeading: it follows the drawn hull
// while there is one, turns toward its course under way and toward WantsHeading at rest otherwise), so
// arcs no longer depend on the camera. An idle ship in open space swings its heaviest narrow battery
// onto its target (WantsHeading, read by UnitModelRenderer).
//
// Damage does not land here. A shot is handed to ProjectileRenderer, which flies it and calls back
// into ResolveHit when it arrives — so a missile crossing a gap really is in the air for that time,
// and a target that dies first eats none of the volley already aimed at it.
//
// ---- AIMING, WHICH USED NOT TO HAPPEN ---------------------------------------------------------
//
// Every shot used to be fired at the target's CURRENT position, which for anything with a travel time
// meant firing at where it had already stopped being. Now each mount solves an intercept (Ballistics
// .LeadAim), declines the shot outright if the target is outrunning the weapon, and then throws its
// own dispersion cone at the answer. Three consequences worth knowing about:
//
//   * unguided weapons genuinely hit things now, which is a substantial buff to every hull carrying
//     one and was never intended as a nerf in the first place;
//   * manoeuvring is a defence, because a solution is computed at the muzzle and a target that
//     changes velocity afterwards invalidates it;
//   * a mount will hold its fire rather than waste a round it cannot land — which matters little for
//     a laser and enormously for a torpedo tube carrying four.
//
// ---- AND SHIPS CAN RUN OUT ---------------------------------------------------------------------
//
// Magazines owns the two supply resources. Combat asks it before every trigger pull and spends
// through it afterwards; nothing else here knows what a magazine is.
//
// ---- TIME -------------------------------------------------------------------------------------
//
// Cooldowns run on SCALED time (Time.deltaTime already carries Time.timeScale), so a paused game
// stops the fight and a 5x game fights five times as fast, exactly like every other simulation here.
// The projectile and explosion renderers deliberately do NOT — see their headers.
// ============================================================================================
public class CombatManager : MonoBehaviour
{
    public static CombatManager Instance;

    /// How often engagements are re-evaluated, in seconds of game time. Targets do not need picking
    /// sixty times a second — they need picking often enough that a ship entering range starts
    /// shooting promptly, and rarely enough that the neighbour search is not the frame's biggest cost.
    const float RetargetInterval = 0.35f;

    /// Ships further apart than the longest weapon in the game never interact, so the neighbour search
    /// can bucket on this and skip everything else outright.
    const float MaxEngagementRange = 48f;

    /// A hard ceiling on rounds in the air. A hundred ships all firing missiles would otherwise fill
    /// the projectile list faster than it drains, and the frame cost is in the DRAWING, not the maths.
    const int ProjectileCeiling = 260;

    /// Per-unit firing state. Kept here rather than on Unit because it is pure runtime bookkeeping —
    /// it must not be saved, and a ship that reloads mid-battle with a hot cooldown is not a thing
    /// anyone needs restored.
    class Mounts
    {
        public WeaponInfo[] loadout;
        public float[] cooldown;      // seconds remaining per mount
        public Unit target;
        public float retargetIn;

        // ---- salvos ----------------------------------------------------------------------------
        //
        // A rack that empties two tubes per trigger pull cannot fire both on the same frame, or the
        // two rounds are one round drawn twice: same position, same heading, same everything, and the
        // volley reads as a single fat missile. Spacing them by a tenth of a second is what makes a
        // launch look like a launch.
        //
        // The ammunition for the WHOLE salvo is spent when the trigger is pulled, not as each round
        // leaves — see Magazines.CanFire. So a rack cannot start a two-round salvo with one round
        // left and quietly fire one and a half.
        public int[] salvoLeft;       // rounds still to leave this mount from the current pull
        public float[] salvoTimer;    // seconds until the next one does

        // ---- firing arcs -----------------------------------------------------------------------
        public FiringArc[][] arcs;    // per mount; null (whole or entry) = all-round. See FiringArcs.
        public bool hasWant;          // this frame: the heaviest narrow battery cannot bear, turn to...
        public Vector3 wantBow;       // ...this bow direction (world, flat). Drawing only.

        // ---- the heading arcs are measured against, worked out once per frame (UpdateHeading) ----
        public bool headed;           // false = no arcs on this ship: every mount bears
        public Vector3 bow, starboard;
        // The SIMULATED heading: follows the drawn hull while there is one, and carries on by itself
        // (turning toward its course, or toward wantBow when idle) while there is not, so arcs apply
        // whether or not the camera is drawing the ship. Runtime only, never saved: a loaded ship
        // starts from its course, or from a fixed per-ship heading.
        public Vector3 simBow;
        public bool simSet;
    }

    readonly Dictionary<Unit, Mounts> mounts = new Dictionary<Unit, Mounts>();
    /// (shooter's faction id, target) -> how many of that faction's ships were aiming at it last frame.
    readonly Dictionary<(int, Unit), int> aimCount = new Dictionary<(int, Unit), int>();

    /// COORDINATED FIRE (2026-12-14, agent battle sims). Targeting was "the most dangerous, then the
    /// nearest" per ship, with ties going to whichever hostile came first in the list. So which side
    /// FOCUSED its fire came down to where the ships happened to be parked: in 6 v 6 frigate mirrors the
    /// side spawned second won 9 of 10, firing as many shots at the same hit rate, because its ships
    /// shared one nearest enemy while the other side's each had a different one. Now each ship leans
    /// toward what its own side is already shooting — every side focuses, so geometry no longer decides
    /// the fight — and a race's doctrine (RaceDoctrine.Focus) sharpens or loosens it.
    public const float DefaultFocus = 0.5f;
    const float FocusPerAlly = 6f;
    readonly List<Unit> scratch = new List<Unit>();

    // ============================================================================================
    // WHO IS IN A FIGHT
    //
    // Asked by the renderer, every frame, for every drawn hull — because a ship under fire flies
    // evasively and a ship at peace does not, and the difference has to be cheap to ask about.
    //
    // Both ENDS of every engagement go in. A colony ship has no guns and picks no target, and it is
    // precisely the hull that should be jinking; marking only shooters would leave the things most
    // worth evading with the least reason to. So a unit is engaged if it has a target OR is one.
    //
    // Two sets swapped rather than one cleared, so a reader mid-frame never sees a half-built set —
    // the renderer runs in LateUpdate and this is filled in Update, which is exactly the ordering
    // where a single set would be observed empty for one frame every frame.
    static HashSet<Unit> engaged = new HashSet<Unit>();
    static HashSet<Unit> engagedNext = new HashSet<Unit>();

    /// Is this ship shooting at something, or being shot at?
    public static bool InCombat(Unit u) => u != null && engaged.Contains(u);

    public static void Create()
    {
        if (Instance != null) return;
        new GameObject("CombatManager").AddComponent<CombatManager>();
    }

    void Awake() { Instance = this; }

    /// Forget one ship's mounts (its loadout changed — a refit). They rebuild on its next shot.
    public static void Forget(Unit u)
    {
        if (Instance != null && u != null) Instance.mounts.Remove(u);
    }

    /// The ship this unit's guns are on right now, or null. Drawing only (turrets track it: ShipCombatFx).
    public static Unit TargetOf(Unit u)
    {
        var cm = Instance;
        if (cm == null || u == null) return null;
        return cm.mounts.TryGetValue(u, out var m) ? m.target : null;
    }

    /// Forget every ship's firing state. Called when a galaxy is replaced — the keys are Units that
    /// are about to stop existing, and this dictionary would otherwise hold them alive forever, the
    /// same hazard GameManager clears the other per-object caches for.
    public static void ResetAll()
    {
        if (Instance == null) return;
        Instance.mounts.Clear();
        Instance.aimCount.Clear();
        engaged.Clear();
        engagedNext.Clear();
        Magazines.ResetAll();
        Ionization.ResetAll();
        ShipDamage.Reset();   // knocked-out blocks, keyed on the same Units
        CombatOrders.ResetAll();
        CombatFlight.Reset();   // 2026-12-14 flight model: the pilots, keyed on the same Units
        ProjectileRenderer.Instance?.ClearAll();
        ExplosionRenderer.Instance?.ClearAll();
        ShipWrecks.ClearAll();
        SpaceFx.ClearAll();   // 2026-12-18 (A5): scars, arcs, pods, jump flashes
    }

    // ============================================================================================
    static readonly PerfSection PerfUpdate = PerfProbe.Section("CombatManager.Update");   // PerfOverlay / Unity Profiler
    void Update()
    {
        using var perf = PerfUpdate.Measure();
        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // A snapshot: firing can destroy ships, and destroying a ship mutates the manager's list.
        scratch.Clear();
        foreach (var u in um.Units)
            if (u != null && !u.IsDestroyed && u.hideReason == HideReason.None) scratch.Add(u);

        // Capacitors recharge and magazines refill here rather than in a manager of their own. Combat
        // already ticks every frame with the unit list in hand, and a second MonoBehaviour would be a
        // second thing to create, reset, and eventually forget to reset.
        Magazines.Tick(dt, scratch);
        // Ion Cannon debuffs wear off on the same game-day clock (Ionization.cs).
        Ionization.Tick(dt);
        // Shields refill on the same live list, and only for ships out of the fight — so this reads the
        // engaged set from LAST frame, before this frame's is built. See Shields.
        Shields.Tick(dt, scratch);

        engagedNext.Clear();

        // Who each side is already shooting (last frame's picks), for coordinated targeting (PickTarget).
        aimCount.Clear();
        foreach (var kv in mounts)
        {
            var t = kv.Value.target;
            if (t == null || t.IsDestroyed || kv.Key == null || kv.Key.IsDestroyed || kv.Key.owner == null) continue;
            var key = (kv.Key.owner.id, t);
            aimCount.TryGetValue(key, out int c);
            aimCount[key] = c + 1;
        }

        for (int i = 0; i < scratch.Count; i++)
        {
            var u = scratch[i];
            if (u.IsDestroyed) continue;

            var m = MountsFor(u);
            bool wantedLast = m.hasWant;     // last frame's wish, for a ship with no drawn hull to turn by
            m.hasWant = false;
            if (m.loadout.Length == 0) continue;

            // Once per frame, ahead of targeting, point defence and the guns, which all read it.
            UpdateHeading(u, m, wantedLast, dt);

            // ---- cooldowns ----
            for (int k = 0; k < m.cooldown.Length; k++)
                if (m.cooldown[k] > 0f) m.cooldown[k] -= dt;

            // ---- rounds still owed from a trigger already pulled ----
            //
            // Ahead of BOTH retargeting and the hold-fire check, and both placements are load-bearing.
            // A salvo whose ammunition has already been spent must finish leaving the tubes: if a
            // squadron is told to hold fire halfway through one, or the mount's target changes under
            // it, the remaining rounds would otherwise sit in `salvoLeft` forever and that mount would
            // never fire again for the rest of the game. Paid for is paid for.
            RunSalvos(u, m, dt);

            // ---- targeting ----
            m.retargetIn -= dt;
            bool needTarget = m.target == null || m.target.IsDestroyed || m.retargetIn <= 0f ||
                              !InRange(u, m.target, Weaponry.MaxRange(m.loadout));
            if (needTarget)
            {
                m.target = PickTarget(u, m, scratch, Weaponry.MaxRange(m.loadout));
                m.retargetIn = RetargetInterval;
            }

            // Both ends of the engagement, and BEFORE hold-fire can null the target: a squadron
            // slipping past something it cannot beat is still very much in a fight and should still be
            // flying like it.
            // 2026-12-14 flight model: an AMBUSHER lying dark (RivalTactics) is in a fight, but its quarry does not
            // know yet — marking the quarry engaged gave the trap away (its pilot turned to fight).
            if (m.target != null) { engagedNext.Add(u); if (!RivalTactics.HoldingFire(u)) engagedNext.Add(m.target); }

            // ---- point defence works whether or not this ship has a target of its own ----
            RunPointDefence(u, m, dt);

            // HOLD FIRE. A squadron under this protocol does not shoot first — it is how a player slips
            // a fleet past something it cannot beat. It suppresses INITIATING only, and deliberately
            // sits AFTER point defence: declining to start a fight and declining to swat a missile
            // already in the air are not the same decision, and nobody choosing "do not provoke them"
            // is choosing to be hit. Ships outside a squadron are unaffected and fight on the ordinary
            // proximity rule, which is what everything did before squadrons existed.
            // 2026-12-18 fleet behaviour: FleetStance.HoldingFire is the squadron Hold Fire check PLUS an
            // explicit Hold Fire stance (Behaviour button); with no stance set it is exactly Squadrons.HoldingFire.
            if (FleetStance.HoldingFire(u)) { m.target = null; continue; }
            // An EVASIVE stance only returns fire: it keeps its target (still "in a fight", still flying it) but
            // shoots only a hostile that is itself shooting at our side. Inert for every other stance.
            if (m.target != null && !FleetStance.MayFireAt(u, m.target)) continue;
            // A race lying in ambush (RivalTactics: the Long Watch before it has long guns) also waits.
            if (RivalTactics.HoldingFire(u)) continue;

            if (m.target == null) continue;

            // 2026-12-18 strategic battles: a ship about to open fire on a hostile — if it is a player fleet meeting
            // an enemy one, the game may pause here and ask "Take command / Auto-resolve?" (StrategicBattle,
            // BattlePrompt). After the hold-fire checks, so a fleet lying in ambush is not given away. Nothing
            // more fires this frame.
            if (StrategicBattle.OnEngage(u, m.target)) break;

            Vector3 from = PosOf(u), to = PosOf(m.target);
            Vector3 targetVel = UnitModelRenderer.VelocityOf(m.target);

            // Where the target lies off the bow, if this ship has arcs at all (UpdateHeading).
            Vector3 bow = m.bow, starboard = m.starboard;
            bool headed = m.headed;
            float bearing = headed ? FiringArcs.Bearing(bow, starboard, to - from) : 0f;
            if (headed) WantHeading(m, bearing, Vector3.Distance(from, to), to - from);

            // ---- fire everything that is ready ----
            for (int k = 0; k < m.loadout.Length; k++)
            {
                var w = m.loadout[k];
                if (w == null || w.attackShare <= 0f) continue;      // point defence fires elsewhere
                if (m.cooldown[k] > 0f) continue;
                if (m.salvoLeft[k] > 0) continue;                    // still emptying the last pull
                if (ShipDamage.MountMult(u, w) <= 0f) continue;      // its gun system has been shot away
                if (Vector3.Distance(from, to) > w.range) continue;
                // Out of this mount's arc: it holds, spending nothing, ready the moment the hull turns.
                if (headed && !FiringArcs.Covers(m.arcs[k], bearing)) continue;
                if (ProjectileRenderer.Instance != null &&
                    ProjectileRenderer.Instance.LiveCount >= ProjectileCeiling) break;

                // ---- can it afford to? --------------------------------------------------------
                //
                // Ahead of the cooldown being set, so a dry mount keeps trying every frame and opens
                // up the instant it is rearmed, rather than sitting out a reload it never paid for.
                if (!Magazines.CanFire(u, k, w)) continue;

                // ---- is the shot worth taking? ------------------------------------------------
                //
                // A round that provably cannot catch its target is not fired at all. For an energy
                // mount that is a small politeness; for a torpedo tube carrying four rounds it is the
                // difference between a weapon and a waste. Ballistics.CanReach is deliberately
                // optimistic — it declines only the genuinely hopeless.
                if (!Ballistics.CanReach(w, from, to, targetVel)) continue;

                // An Ionized ship's power-fed mounts cycle slower (Ionization.CooldownMult; 1 otherwise).
                // 2026-12-18 fleet supply: low combat supply slows the main guns (FleetSupply.CooldownMult; not PD).
                m.cooldown[k] = w.cooldown * Ionization.CooldownMult(u, w) * FleetSupply.CooldownMult(u);
                Magazines.Consume(u, k, w);

                m.salvoLeft[k] = Mathf.Max(1, w.salvo);
                m.salvoTimer[k] = 0f;                                // the first round goes now
                FireOne(u, m, k, w);
            }
        }

        // Swap rather than clear-and-refill, so a LateUpdate reader never catches a half-built set.
        var swap = engaged; engaged = engagedNext; engagedNext = swap;
    }

    /// Send the rounds still owed from trigger pulls already made.
    void RunSalvos(Unit u, Mounts m, float dt)
    {
        for (int k = 0; k < m.loadout.Length; k++)
        {
            if (m.salvoLeft[k] <= 0) continue;
            m.salvoTimer[k] -= dt;
            if (m.salvoTimer[k] > 0f) continue;
            FireOne(u, m, k, m.loadout[k]);
        }
    }

    /// One round out of one mount, with its firing solution worked out.
    ///
    /// This is where a shot stops being "the ship attacks" and becomes a piece of geometry. Three
    /// things happen in order, and the order is the whole model:
    ///
    ///   1. LEAD. Ballistics solves for where the target will be when the round gets there. An
    ///      unguided round is aimed at that point and nowhere else. A guided round does not need it
    ///      to hit — it works out its own intercept the whole way in — but it is handed the same
    ///      point as the place to coast toward if its seeker loses the target, which is a much better
    ///      guess than the target's present position.
    ///
    ///   2. DECLINE. No solution means the target is simply outrunning this weapon. The mount holds
    ///      its fire, and the round it did not waste is still in the magazine.
    ///
    ///   3. DISPERSE. The mount's own error cone is thrown at the perfect answer — bigger at range,
    ///      bigger against a target crossing fast. This is the only source of misses for a weapon
    ///      whose target is flying straight, and it is what stops perfect gunnery from meaning perfect
    ///      hit rates.
    void FireOne(Unit u, Mounts m, int k, WeaponInfo w)
    {
        m.salvoLeft[k]--;
        m.salvoTimer[k] = w.salvoSpacing;

        // The target died between one round of the salvo and the next. The rest of the salvo is
        // dropped rather than re-aimed: a rack that swung onto a fresh target mid-pull would let a
        // ship spend one reload killing two hulls, which is a free shot nobody authored.
        var target = m.target;
        if (target == null || target.IsDestroyed) { m.salvoLeft[k] = 0; return; }

        Vector3 tPos = PosOf(target);

        // ---- THE MUZZLE IS A REAL POINT ON THE HULL ----
        //
        // Each drawn hull carries baked gun hardpoints (ShipHardpoints: bow tip, flanks, a dorsal pair,
        // the keel; a station's rim). The shot leaves the one that best faces the target, rotating
        // through the good ones mount by mount so a broadside reads as several guns. A ship drawn as a
        // token, or not drawn at all, keeps the old scatter round its centre.
        Vector3 muzzle;
        ShipLights rig = UnitModelRenderer.Instance != null ? UnitModelRenderer.Instance.LightsOf(u) : null;
        if (rig == null || !rig.TryMuzzle(tPos, k, out muzzle))
            muzzle = PosOf(u) + Random.insideUnitSphere * 0.35f;

        Vector3 tVel = UnitModelRenderer.VelocityOf(target);

        // Motor-aware, not cruise-speed: a missile spends most of a short engagement still building
        // speed, and a solution that pretends otherwise aims well short of where the target will be.
        Vector3 aim = Ballistics.LeadAimFor(w, muzzle, tPos, tVel, out bool solved, out _);
        if (!solved) { m.salvoLeft[k] = 0; return; }

        // 2026-12-14 flight model (play-test fix): a piloted target's steady course is LED above; the cone is
        // charged only for what a gunner cannot predict (its jinks and breaks, and a share of the rest).
        Vector3 spreadVel = CombatFlight.TryEvasionVel(target, out Vector3 evasive) ? evasive : tVel;
        float spread = Ballistics.DispersionDegrees(w, muzzle, tPos, spreadVel);
        // 2026-12-15 race military: good gunners tighten the cone, good pilots on the target widen it. Guided rounds
        // and beams have no cone, so neither skill moves them (the outline's accuracy rule).
        spread *= RaceMilitary.Of(u).gunnery * RaceMilitary.Of(target).evasion;
        if (spread > 0.0001f)
        {
            Vector3 dir = aim - muzzle;
            float reach = dir.magnitude;
            if (reach > 0.001f)
                aim = muzzle + Ballistics.ApplyDispersion(dir / reach, spread) * reach;
        }

        CombatTally.Add(u, CombatTally.Shots, 1f);
        CombatSpace.NoteShot(w, muzzle, tPos, target, u);   // 2026-12-14 flight model: why rounds miss (agent tests)

        // ---- COVER: RING AND BELT ROCKS STOP ROUNDS (2026-12-17, RockField) ----
        //
        // A beam or an unguided round whose line runs into a cover rock ends there: it is fired at the rock
        // with no target, so it cannot hit, it reports a miss when it gets there, and it sparks on the
        // stone. Guided rounds (missiles, torpedoes) fly round the rocks and are not checked. Cheap: only
        // the zones whose bounding sphere the line crosses, and only the cells along it.
        if (!w.IsGuided && RockField.Blocks(muzzle, aim, out Vector3 rockHit))
        {
            ProjectileRenderer.Instance?.Fire(u, null, w, muzzle, rockHit, 0f);
            if (rig != null) rig.Recoil(aim - muzzle, RecoilFor(w));
            return;
        }
        ProjectileRenderer.Instance?.Fire(u, target, w, muzzle, aim, Weaponry.ShotDamage(u, w) * ShipDamage.MountMult(u, w));

        // A little kick back through the hull, heaviest for the slug-throwers. Drawing only.
        if (rig != null) rig.Recoil(aim - muzzle, RecoilFor(w));
    }

    /// How hard a round shoves the hull that fired it, as a fraction of the hull's length. Visual only.
    static float RecoilFor(WeaponInfo w)
    {
        switch (w.cls)
        {
            case WeaponClass.Railgun: return 0.10f;
            case WeaponClass.PlasmaCannon: return 0.06f;
            case WeaponClass.Torpedo: return 0.05f;
            case WeaponClass.Autocannon: return 0.025f;
            case WeaponClass.Missile: return 0.02f;
            case WeaponClass.PointDefence: return 0f;
            default: return 0.015f;
        }
    }

    // ============================================================================================
    // TARGETING
    // ============================================================================================

    /// The most dangerous hostile in reach.
    ///
    /// Dangerous rather than nearest, and that is the interesting half. Nearest-target means a screen
    /// of cheap hulls in front of a capital ship absorbs everything aimed at it, which turns every
    /// fight into a contest of who brought more chaff. Threat-weighted means the escort has to actually
    /// KILL what it is screening against — so escorting works by winning the fight, not by standing in
    /// the way. Distance still breaks ties, so a ship does not ignore something shooting it in favour
    /// of a slightly scarier thing across the system.
    ///
    /// FIRING ARCS: a hostile none of this ship's mounts can bear on right now (out of every arc, or
    /// only in the arc of a gun that cannot reach it) scores far below any that one can, so a ship with a
    /// port battery shoots what is to port. It is still picked when nothing better exists, so the ship
    /// stays engaged and turns toward it (WantHeading).
    Unit PickTarget(Unit self, Mounts m, List<Unit> pool, float reach)
    {
        // ---- A DESIGNATED TARGET BEATS THE HEURISTIC -------------------------------------------
        //
        // But only while it is a target this ship can actually do something about. A focus order that
        // outlives its range is worse than no order: it would have the ship hold its fire at something
        // it cannot reach while a hostile shoots it in the back. So the override is checked, validated
        // against the same reach every other candidate is, and otherwise falls straight through to the
        // automatic behaviour below. See CombatOrders.
        var designated = CombatOrders.FocusFor(self);
        if (designated != null && Vector3.Distance(PosOf(self), PosOf(designated)) <= reach)
            return designated;

        Unit best = null;
        float bestScore = float.NegativeInfinity;
        Vector3 p = PosOf(self);
        var doc = RaceDoctrine.For(self);
        float focus = doc != null ? doc.Focus(self.owner) : DefaultFocus;
        bool headed = m != null && m.headed;
        Vector3 hBow = headed ? m.bow : Vector3.zero, hStarboard = headed ? m.starboard : Vector3.zero;

        for (int i = 0; i < pool.Count; i++)
        {
            var o = pool[i];
            if (o == self || o.IsDestroyed) continue;
            if (!AreHostile(self, o)) continue;

            float d = Vector3.Distance(p, PosOf(o));
            if (d > reach * TechHooks.DetectMult(o)) continue;   // a Phase Cloak is picked out at half range
            // 2026-12-14 flight model: an ambusher running dark is only picked out close in (RivalTactics.ConcealMult).
            if (d > reach * RivalTactics.ConcealMult(o)) continue;

            // Threat is what it can do to me, tempered by how hard it is to kill. An unarmed hull still
            // scores above zero so a transport alone in space is not ignored forever.
            float threat = o.EffectiveAttack * 1.0f + o.EffectiveHealth * 0.05f + 1f;
            float score = threat - d * 0.35f;
            // The race's habit (RaceDoctrine): the Forge-Host goes for the biggest hull, the Shoal for the
            // weakest, the Grove for whatever is nearest; Threat is the default above.
            if (doc != null)
            {
                switch (doc.habit)
                {
                    case TargetHabit.Biggest: score += o.EffectiveHealth * 0.12f; break;
                    case TargetHabit.Weakest: score += (1f - o.HealthFraction) * 40f - o.Health * 0.03f; break;
                    case TargetHabit.Nearest: score -= d * 0.7f; break;
                }
            }
            if (self.owner != null && aimCount.TryGetValue((self.owner.id, o), out int aiming))
            {
                if (m != null && m.target == o) aiming--;   // its own last pick is not an ally's
                score += focus * FocusPerAlly * aiming;
            }
            // 2026-12-14 flight tune: a ship a pilot is flying prefers what it can HIT. Focus fire (+3 a score per
            // ally) used to pull the whole fleet onto a target up to a missile's 40 away, and the pilots chased
            // it while the guns fired from far outside their accurate range (CombatSpace.AccurateRange).
            if (CombatFlight.IsFlying(self)) score -= CombatSpace.OutOfBandPenalty(self, d);
            if (headed && !AnyMountBears(m, FiringArcs.Bearing(hBow, hStarboard, PosOf(o) - p), d)) score -= 100000f;
            if (score > bestScore) { bestScore = score; best = o; }
        }
        return best;
    }

    /// Do these two shoot at each other?
    ///
    /// Unowned hulls are the interesting case: a derelict probe or an ancient defence platform has no
    /// faction, and it is hostile to EVERYONE. That is what makes it a hazard of the map rather than a
    /// participant in the politics — nobody can ally with it and nobody has to declare war on it.
    public static bool AreHostile(Unit a, Unit b)
    {
        if (a == null || b == null) return false;
        if (a.owner == b.owner) return false;                 // includes two unowned hulls ignoring each other
        if (a.owner == null || b.owner == null) return true;  // ancient things hate everything that moves

        // Ally and Player are one side. Enemy is the other. Neutral shoots at nobody unprovoked, which
        // is the whole meaning of the word and keeps the Free Traders from being a war.
        bool aPlayerSide = a.owner.relation == FactionRelation.Player || a.owner.relation == FactionRelation.Ally;
        bool bPlayerSide = b.owner.relation == FactionRelation.Player || b.owner.relation == FactionRelation.Ally;
        bool aEnemy = a.owner.relation == FactionRelation.Enemy;
        bool bEnemy = b.owner.relation == FactionRelation.Enemy;

        return (aPlayerSide && bEnemy) || (aEnemy && bPlayerSide);
    }

    /// Can any gun mount reach `dist` and hold this bearing in its arc?
    static bool AnyMountBears(Mounts m, float bearing, float dist)
    {
        for (int k = 0; k < m.loadout.Length; k++)
        {
            var w = m.loadout[k];
            if (w == null || w.attackShare <= 0f || dist > w.range) continue;
            if (m.arcs == null || FiringArcs.Covers(m.arcs[k], bearing)) return true;
        }
        return false;
    }

    /// If the ship's heaviest arc-limited gun in reach cannot bear, record the bow direction that would
    /// put the target in the middle of its arc. Drawing only: UnitModelRenderer turns an idle hull in
    /// open space toward it (a docked or travelling ship keeps the heading its movement gives it).
    static void WantHeading(Mounts m, float bearing, float dist, Vector3 toTarget)
    {
        int best = -1;
        float bestShare = 0f;
        for (int k = 0; k < m.loadout.Length; k++)
        {
            var w = m.loadout[k];
            if (w == null || w.attackShare <= 0f || m.arcs[k] == null || dist > w.range) continue;
            if (w.attackShare > bestShare) { bestShare = w.attackShare; best = k; }
        }
        if (best < 0 || m.arcs[best].Length == 0 || FiringArcs.Covers(m.arcs[best], bearing)) return;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 1e-6f) return;
        // The mount looks `facing` clockwise of the bow, so the bow must sit that far ANTI-clockwise of
        // the target (Euler about +Y turns +Z toward +X, i.e. clockwise seen from above: starboard).
        m.wantBow = Quaternion.Euler(0f, -m.arcs[best][0].facing, 0f) * toTarget.normalized;
        m.hasWant = true;
    }

    /// The heading this ship's arcs are measured against this frame.
    ///
    /// A drawn hull is the authority (it is the ship the player sees turning, and UnitModelRenderer
    /// already swings an idle one onto wantBow), and the simulated heading copies it. With no drawn
    /// hull — a token, or a class with no mesh — the simulated heading carries on by itself: under way
    /// it turns toward the course at the hull's own turn rate (ShipPhysics.BaseTurnRate), at rest it
    /// turns toward last frame's wantBow at arcTurnDegPerDay. Both on scaled time, i.e. per game day.
    /// Before this a ship with no drawn hull fired all-round, so arcs depended on the camera.
    static void UpdateHeading(Unit u, Mounts m, bool wantedLast, float dt)
    {
        m.headed = false;
        if (m.arcs == null) return;

        // 2026-12-14 flight model: a ship CombatFlight is flying points where its pilot holds it, drawn or not.
        if (CombatFlight.TryHeading(u, out Vector3 flownBow, out Vector3 flownStarboard))
        {
            m.bow = flownBow; m.starboard = flownStarboard; m.headed = true;
            m.simBow = flownBow; m.simSet = true;
            return;
        }

        if (FiringArcs.TryHeading(u, out Vector3 drawnBow, out Vector3 drawnStarboard))
        {
            m.bow = drawnBow;
            m.starboard = drawnStarboard;
            m.headed = true;
            Vector3 flatBow = new Vector3(drawnBow.x, 0f, drawnBow.z);
            if (flatBow.sqrMagnitude > 1e-6f) { m.simBow = flatBow.normalized; m.simSet = true; }
            return;
        }

        Vector3 goal = Vector3.zero;
        float turnRate = 0f;
        if (u.status == UnitStatus.Traveling)
        {
            goal = u.travelTo - u.travelFrom;
            turnRate = ShipPhysics.BaseTurnRate(u);
        }
        else if (wantedLast)
        {
            goal = m.wantBow;
            turnRate = DesignBalance.Current.arcTurnDegPerDay * ShipPerformance.TurnMult(u);   // agile designs swing batteries round faster
        }
        goal.y = 0f;

        if (!m.simSet)
        {
            m.simBow = goal.sqrMagnitude > 1e-6f
                ? goal.normalized
                : Quaternion.Euler(0f, (u.id * 137) % 360, 0f) * Vector3.forward;
            m.simSet = true;
        }
        else if (goal.sqrMagnitude > 1e-6f && turnRate > 0f)
        {
            m.simBow = Vector3.RotateTowards(m.simBow, goal.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);
            m.simBow.y = 0f;
            if (m.simBow.sqrMagnitude < 1e-6f) m.simBow = goal.normalized;
            m.simBow.Normalize();
        }

        m.bow = m.simBow;
        m.starboard = Vector3.Cross(Vector3.up, m.simBow);   // +X for a +Z bow: starboard, as Bearing expects
        m.headed = true;
    }

    /// The simulated heading (flat, world space), if combat has one for this ship. UnitModelRenderer
    /// seeds a freshly built hull with it, so a rebuilt or newly drawn model faces the way combat
    /// thinks it does instead of snapping to +Z.
    public static bool TrySimHeading(Unit u, out Vector3 bow)
    {
        bow = Vector3.zero;
        if (Instance == null || u == null) return false;
        if (!Instance.mounts.TryGetValue(u, out var m) || m == null || !m.simSet) return false;
        bow = m.simBow;
        return bow.sqrMagnitude > 1e-6f;
    }

    /// Does combat want this idle ship to turn so a narrow battery bears? (UnitModelRenderer.)
    public static bool WantsHeading(Unit u, out Vector3 bowDir)
    {
        bowDir = Vector3.zero;
        if (Instance == null || u == null) return false;
        if (!Instance.mounts.TryGetValue(u, out var m) || m == null || !m.hasWant) return false;
        bowDir = m.wantBow;
        return true;
    }

    bool InRange(Unit a, Unit b, float reach)
        => a != null && b != null && Vector3.Distance(PosOf(a), PosOf(b)) <= reach;

    // ============================================================================================
    // POINT DEFENCE
    // ============================================================================================

    /// Sweep inbound rounds out of the air around this ship, and around anything friendly standing
    /// close enough to it.
    ///
    /// It used to protect the ship carrying it and nothing else, on the reasoning that area point
    /// defence makes one screening destroyer mandatory and every other hull interchangeable. That
    /// reasoning still holds and the screen is still PER HULL — but the flat version left a hole
    /// exactly where the game wanted a mechanic. A colony ship has no guns and no screen, and neither
    /// does a terraformer, a science vessel or a transport, because arming them would make them
    /// warships. So an escort could not actually protect the thing it was escorting: the torpedoes
    /// went straight past it into the hull beside it, and escorting was a formation and a protocol
    /// with no teeth.
    ///
    /// The limits that keep it from becoming a fleet-wide umbrella are in ProjectileRenderer
    /// .InterceptIncoming, which is where the geometry lives.
    void RunPointDefence(Unit u, Mounts m, float dt)
    {
        var pr = ProjectileRenderer.Instance;
        if (pr == null) return;

        // A screen turret only engages rounds inside its own arc, against the hull's heading now.
        Vector3 bow = m.bow, starboard = m.starboard;
        bool headed = m.headed;

        for (int k = 0; k < m.loadout.Length; k++)
        {
            var w = m.loadout[k];
            if (w == null || w.cls != WeaponClass.PointDefence) continue;
            if (m.cooldown[k] > 0f) continue;

            // The screen draws on the capacitor like any other energy mount. Small, but not nothing:
            // a ship swatting missiles all engagement has a little less charge for its own guns, which
            // is the honest cost of being the hull everything is shooting at.
            if (!Magazines.CanFire(u, k, w)) continue;

            var gate = new ArcGate { active = headed && m.arcs[k] != null, arcs = m.arcs != null ? m.arcs[k] : null, bow = bow, starboard = starboard };
            int killed = pr.InterceptIncoming(u, PosOf(u), w.range, 2, gate);
            if (killed > 0)
            {
                m.cooldown[k] = w.cooldown * Ionization.CooldownMult(u, w);   // point defence is power-fed too
                Magazines.Consume(u, k, w);
                // There can be dozens of these a second in a real engagement, and a battle that clicks like
                // a Geiger counter is a battle nobody can hear — so the PD chatter (2026-12-10) is one short
                // burst at a time, mixed low, on its own cooldown (CombatAudio).
                if (VisibilityService.ShownToPlayer(u)) CombatAudio.Pd(PosOf(u), u);
            }
        }
    }

    // ============================================================================================
    // DAMAGE
    // ============================================================================================

    public static DamageKind KindOf(WeaponClass c)
    {
        switch (c)
        {
            case WeaponClass.PulseLaser: case WeaponClass.BeamLaser: case WeaponClass.PlasmaCannon: return DamageKind.Energy;
            case WeaponClass.Missile: case WeaponClass.Torpedo: return DamageKind.Explosive;
            default: return DamageKind.Kinetic;
        }
    }

    /// For a ship built from a design: how much of an incoming round its evasion lets through, and how
    /// its armour mix rates against that round's family. Evasion matters most against kinetic slugs
    /// (unguided), less against guided explosives, barely against light (the outline's accuracy rule);
    /// at the 75% evasion cap a kinetic round does 62% damage. Catalogue ships: 1, 1.
    public static void DesignDefence(Unit target, WeaponClass c, out float evadeMult, out float armourMult)
    {
        evadeMult = 1f; armourMult = 1f;
        if (target == null || !target.FromDesign) return;
        var st = ShipBays.StatsOf(target);
        if (st == null) return;
        var kind = KindOf(c);
        float weight = kind == DamageKind.Kinetic ? 0.5f : kind == DamageKind.Explosive ? 0.3f : 0.1f;
        evadeMult = 1f - Mathf.Clamp(st.evasion, 0f, 0.75f) * weight;
        armourMult = kind == DamageKind.Kinetic ? st.vsKinetic : kind == DamageKind.Energy ? st.vsEnergy : st.vsExplosive;
        armourMult = Mathf.Clamp(armourMult, 0.5f, 2.5f);
    }

    /// A round arrived. Called by ProjectileRenderer when a shot reaches its target, never by the
    /// firing loop — the delay between the two IS the projectile's flight.
    public void ResolveHit(Unit shooter, Unit target, WeaponInfo w, float damage, Vector3 at)
        => ResolveHit(shooter, target, w, damage, at, at);

    /// `from` is where the round came from (the muzzle, or the start of the segment it swept on its
    /// last frame) — the direction a shield ripple and a spark spray need.
    /// ARMOUR AS A SHARE, NOT A SUBTRACTION (2026-12-14).
    ///
    /// Armour used to be subtracted from every round (`max(raw×0.1, raw − armour/pen)`). Per-round damage
    /// is attack × share × cooldown, so rapid-fire mounts carry 1–6 points a round — and against armour
    /// 6–35 every pulse laser, beam laser and autocannon hit the 10% floor against EVERY target, fighters
    /// included. The agent battle sims measured it: a 6 v 6 frigate mirror was still unfinished after
    /// 150 s, fighters could barely scratch each other, lasers (a starting weapon) did ~0.4 a round to
    /// anything, and +15% laser research moved a number that was already the floor.
    ///
    /// Now armour removes a SHARE of the round: armour / (armour + ArmourK × penetration). Heavy rounds
    /// still go through better (higher penetration), a dreadnought still shrugs off most of a swarm's
    /// light fire (armour 35 vs a pulse laser: −69%), but every weapon does real damage and every
    /// weapon/armour research step changes the outcome.
    public const float ArmourK = 16f;
    public static float ArmouredDamage(float raw, float armour, float penetration)
    {
        if (raw <= 0f) return 0f;
        float a = Mathf.Max(0f, armour);
        float reduction = a / (a + ArmourK * Mathf.Max(0.05f, penetration));
        return raw * (1f - reduction);
    }

    public void ResolveHit(Unit shooter, Unit target, WeaponInfo w, float damage, Vector3 at, Vector3 from)
    {
        if (target == null || target.IsDestroyed || w == null) return;
        // In-place research upgrades of a catalogue shooter, and point defence against strike craft (TechHooks).
        damage *= TechHooks.HitMult(shooter, target, w);
        // 2026-12-14 synergy: a CATALOGUE ship fights with its race's standard layout's synergies (attack / defence
        // stand-in); a designed ship has its own in its stats already (ShipSynergy.HitMult).
        damage *= ShipSynergy.HitMult(shooter, target);
        // 2026-12-15 race military: the shooter's race's firepower (RaceMilitary).
        damage *= RaceMilitary.Of(shooter).firepower;

        // ---- THE SHIELD TAKES IT FIRST (Shields.cs has the rules) ----
        //
        // Whatever the screen holds never reaches the hull. Whatever it cannot hold carries on, as raw
        // damage, into the armour sum below.
        float raw = Shields.Absorb(target, w, damage, out float absorbed, out bool collapsed, shooter);
        CombatTally.Add(shooter, CombatTally.Hits, 1f);
        CombatTally.Add(shooter, CombatTally.Absorbed, absorbed);

        // Armour removes a share of each round and penetration shrinks that share (ArmouredDamage) — a
        // railgun cruiser still goes through a dreadnought's plate far better than a pulse fighter does.
        float dealt = 0f;
        if (raw > 0.001f)
        {
            // A designed hull's own defences (2026-12-09: the designer showed them; combat ignored them):
            // its EVASION turns some hits into grazes, and its ARMOUR TYPE is stronger against one family.
            DesignDefence(target, w.cls, out float evadeMult, out float armourMult);
            // Design performance (2026-12-10, ShipPerformance): evasion against the mount's own tracking
            // whenever a design is on either side, the shooter's role vs bigger / smaller hulls, and the
            // armour on the face the round arrives on.
            // 2026-12-14 (agent battle sims): this line used to ASSIGN, which threw away the design's own
            // evasion from DesignDefence above. Both apply now.
            evadeMult *= ShipPerformance.GrazeMult(shooter, target, w);
            raw *= evadeMult * ShipPerformance.SizeMult(shooter, target);
            if (target.FromDesign && mounts.TryGetValue(target, out var tm) && tm != null && tm.headed)
                armourMult *= ShipPerformance.CoverMult(target, ShipPerformance.FaceOf(tm.bow, tm.starboard, PosOf(target), from));
            dealt = ArmouredDamage(raw, target.Armor * armourMult * TechHooks.ArmourMult(target), w.penetration);
            // 2026-12-14 synergy: a hit may strike an exposed reactor, warheads stored by a reactor, or an exposed
            // bridge (the design's core-strike chance, ShipSynergy.CritMult): x1.5 hull damage.
            dealt *= ShipSynergy.CritMult(target);
            target.Health -= dealt;
            CombatTally.Add(shooter, CombatTally.Dealt, dealt);
            CombatTally.Add(shooter, CombatTally.Graze, 1f - evadeMult);
            ShipDamage.OnHit(target, from, at);   // blocks knocked out as the hull is hurt (drives, guns, shields)
        }
        // 2026-12-14 flight model: the face it landed on (HOLD turns fresh armour to the enemy) and a nudge to break.
        CombatFlight.NoteHit(target, from, dealt + absorbed * 0.5f);

        // Keyed on the TARGET, not the shooter (system fog of war): a visible ship hit by one the player
        // cannot see still visibly takes the hit — the round itself was never drawn, so the flash on the
        // hull is how the player learns something unseen is firing. A hit on a hidden ship shows nothing.
        if (VisibilityService.ShownToPlayer(target))
        {
            Vector3 inbound = at - from;
            ShipLights rig = UnitModelRenderer.Instance != null ? UnitModelRenderer.Instance.LightsOf(target) : null;
            var fx = ExplosionRenderer.Instance;
            var audio = SimpleAudio.Instance;

            if (absorbed > 0f)
            {
                // The bubble ripples where it was struck, and the splash sits on the shell, not the hull.
                float strength = absorbed / Mathf.Max(1f, target.MaxShield);
                Vector3 splashAt = rig != null ? rig.ShieldStruck(inbound, strength, collapsed) : at;
                if (fx != null) fx.ShieldSplash(splashAt, RaceVfx.For(target).shieldColour, Mathf.Clamp01(strength * 4f));
                SpaceFx.ShieldHit(target, rig, splashAt, w);   // 2026-12-18 (A5): an ion cannon crackles over the shell
                if (audio != null)
                {
                    audio.PlayShieldHit(strength, splashAt);
                    if (collapsed) audio.PlayShieldDown(splashAt);
                }
            }

            if (dealt > 0f)
            {
                // On the side of the hull that was hit, not in the middle of the ship, so the scorch
                // that rides on the hull sits where the round went in.
                Transform hull = rig != null ? rig.transform : null;
                Vector3 onHull = rig != null ? rig.HullContact(from) : at;
                Color shot = RaceVfx.WeaponColour(shooter, w.colour);
                if (fx != null) fx.Impact(onHull, shot, dealt / Mathf.Max(1f, target.EffectiveHealth), hull, inbound, w);   // 2026-12-14: + w, the hit looks like its weapon family
                // 2026-12-18 (A5, docs/battle-theatres.md §1): a molten scar that stays and cools, ion arcs, and on a
                // hurt hull a small fire that burns out (SpaceFx).
                SpaceFx.HullHit(target, rig, onHull, dealt / Mathf.Max(1f, target.EffectiveHealth), w);
                // Scaled by what actually got through the armour, not by what was fired — a round that
                // barely scratches a dreadnought should not land with the same weight as one that hurts it.
                // Struck metal in the target race's timbre (CombatAudio; SimpleAudio's boom for explosives).
                CombatAudio.Impact(onHull, dealt, target, w);
            }
        }

        // Experience for landing it. `battles` is incremented on the KILL rather than per hit, in
        // Destroy below — a ship that fires a thousand rounds into one dreadnought fought one battle.
        // A round a shield stopped still did work, at half the credit.
        shooter?.AddExperience((dealt + absorbed * 0.5f) * 0.02f);

        // ION CANNON (2026-12-09): the hit overloads the target's power systems — slower energy weapons and
        // drives, FTL offline — whether the shield or the hull took it. See Ionization.cs.
        if (w.ionizes && target.Health > 0f) Ionization.Apply(target, shooter);

        if (target.Health <= 0f) Destroy(target, shooter);
    }

    /// A dumb-fire round reached where it was aimed and the target had moved. Nothing happens — this
    /// exists so the renderer has somewhere to say so, and so a future accuracy statistic has a hook.
    public void ReportMiss(Unit shooter) { CombatTally.Add(shooter, CombatTally.Misses, 1f); }

    /// 2026-12-18 strategic battles: a ship lost in a battle instance dies exactly as one shot down on the map
    /// (debris, notices, experience, removal). StrategicBattle writes results back through this.
    public void DestroyFromBattle(Unit victim, Unit killer) { if (victim != null) { victim.hp = 0f; Destroy(victim, killer); } }

    /// A ship dies: it explodes, it is heard, it is removed, and whoever killed it is credited.
    void Destroy(Unit victim, Unit killer)
    {
        if (victim == null) return;

        Vector3 at = PosOf(victim);
        float size = HullScale(victim);
        // 2026-12-08: every destroyed ship or station leaves researchable debris (DebrisManager).
        DebrisManager.SpawnFrom(victim, at);
        TechDiscovery.OnShipDestroyed(victim, killer);   // secret-tech clues (kill:*, salvage:*), the player's kills

        // A ship the player cannot see dies unseen and unheard (system fog of war, or any concealment).
        if (VisibilityService.ShownToPlayer(victim))
        {
            var fx = ExplosionRenderer.Instance;
            bool station = victim.Info != null && victim.Info.isStation;
            // 2026-12-10: a LARGE hull in view breaks apart (ShipWrecks: 2–4 drifting, burning pieces with
            // secondary blasts) under a smaller blast; a small one simply explodes. Cryithn hulls shatter.
            var umr = UnitModelRenderer.Instance;
            ShipLights hullRig = umr != null ? umr.LightsOf(victim) : null;
            bool broke = !station && size >= 1.3f && ShipWrecks.BreakApart(victim, hullRig, size);
            if (fx != null)
            {
                // 2026-12-14: staged by hull size, with the hull's momentum (ExplosionRenderer.Death; it shrinks a broken hull's blast itself).
                fx.Death(at, size, station, UnitModelRenderer.VelocityOf(victim), broke);
                var race = RaceVfx.For(victim);
                if (race.damageStyle == RaceDamage.Shatter)
                    fx.Shards(at, Vector3.up, race.damageColour, broke ? 12 : 22, size * 0.12f, size * 3f);
            }
            // 2026-12-18 (A5): hull-plate shards on a small ship's pop; a capital ship's reactor flash, shock rings and
            // lingering reactor glow; escape pods out of any crewed hull (SpaceFx; PodLaunched is the gameplay hook).
            SpaceFx.ShipDied(victim, at, size, station, UnitModelRenderer.VelocityOf(victim), broke, hullRig);
            SimpleAudio.Instance?.PlayShipDestroyed(size, at);
        }

        if (killer != null)
        {
            killer.battles++;
            // A kill is worth a real step of experience, scaled by what was killed — cleaning up
            // probes should not make a Legendary dreadnought.
            killer.AddExperience(12f + victim.EffectiveHealth * 0.05f + victim.EffectiveAttack * 0.4f);
        }

        bool mine = victim.owner == FactionManager.Player;
        string what = victim.Info != null ? victim.Info.name : "vessel";

        // RemoveUnit, not DestroyUnit: the latter is the SCRAP path and announces a self-destruct.
        // Any standing order aimed at it, or given to it, goes with it. Swept here rather than
        // periodically, because a dictionary keyed on a dead Unit is exactly the leak CombatOrders'
        // header warns about.
        CombatOrders.Forget(victim);

        UnitManager.Instance?.RemoveUnit(victim);

        if (mine)
        {
            NotificationManager.Instance?.Push($"{victim.name} destroyed",
                $"Your {what} was lost in action.", null, NotifKind.Danger);
        }
        else if (killer != null && killer.owner == FactionManager.Player)
        {
            NotificationManager.Instance?.Push($"{victim.name} destroyed",
                $"{killer.name} destroyed a hostile {what}.", null, NotifKind.Victory);
        }
    }

    // ============================================================================================
    // HELPERS
    // ============================================================================================

    /// The longest reach of this ship's guns (RivalTactics: how far a race likes to stand off).
    public float ReachOf(Unit u) => u == null ? 0f : Weaponry.MaxRange(MountsFor(u).loadout);

    Mounts MountsFor(Unit u)
    {
        if (mounts.TryGetValue(u, out var m) && m.loadout != null) return m;
        var loadout = Weaponry.For(u);
        m = new Mounts
        {
            loadout = loadout,
            cooldown = new float[loadout.Length],
            salvoLeft = new int[loadout.Length],
            salvoTimer = new float[loadout.Length],
            // Arcs from the layout the ship was BUILT to; null for catalogue ships (all-round).
            arcs = FiringArcs.ForMounts(u, loadout),
        };
        mounts[u] = m;
        return m;
    }

    /// Where a ship is, for aiming. 2026-12-14 flight model: one answer for everyone (CombatSpace.PosOf) —
    /// the pilot's position while CombatFlight flies the ship, else the drawn hull, else a per-ship anchorage
    /// spot. The old fallback put every undrawn ship docked at a world on the world's centre.
    public static Vector3 PosOf(Unit u) => CombatSpace.PosOf(u);

    /// 2026-12-14 flight model: a ship's mounts and their arcs (null arcs = all-round), for CombatFlight's
    /// choice of manoeuvre and CombatSpace's effective reach. Null when combat is not up.
    public static WeaponInfo[] LoadoutOf(Unit u, out FiringArc[][] arcs)
    {
        arcs = null;
        if (Instance == null || u == null) return null;
        var m = Instance.MountsFor(u);
        arcs = m.arcs;
        return m.loadout;
    }

    /// Roughly how big this hull is drawn, so its explosion is proportional to it.
    public static float HullScale(Unit u)
    {
        if (u == null) return 0.6f;
        var info = u.Info;
        if (info == null) return 0.6f;
        // Health is the only size-like number every hull has, and it tracks the classes' physical
        // scale closely enough for an explosion: a scout is a few hundred, a dreadnought thousands.
        return Mathf.Clamp(0.35f + info.health / 900f, 0.4f, 5f);
    }
}

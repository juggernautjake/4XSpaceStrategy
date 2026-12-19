using System;
using System.Collections.Generic;
using UnityEngine;

// Why a queued ship isn't currently being worked on — drives the label on its queue widget.
public enum BuildState { Building, Paused, WaitingForPower, Impossible }

// One ship in the build queue. Several can be Building at once: each occupies its hull's build power
// for as long as it is under construction and releases it the moment it rolls out.
public class BuildOrder
{
    public int id;
    public UnitType type;
    public float elapsed, duration;
    public bool paused;

    // What was actually paid for this hull, so cancelling refunds exactly that (costs shift as Industry
    // technologies land, so re-deriving the price at cancel time would refund the wrong amount).
    public int metalPaid, energyPaid;

    /// The squadron this hull joins the moment it rolls out, or 0 for none.
    ///
    /// Stamped when the order is QUEUED rather than read off a live setting when it completes, and
    /// that is the whole design: a player who queues three fighters for the Home Guard and then
    /// switches the destination to build a survey wing must not have the fighters follow the change.
    /// An order is a decision made at a moment, and it keeps the decision that was made.
    public int squadron;

    /// The world whose shipyard laid this hull down, by body id, or -1 for "the best yard". The ship rolls
    /// out docked there — in that planet's orbital field — and waits for orders (2026-10-09).
    public int yardBodyId = -1;
    /// The yard's star-system index + 1 (0 = unknown). Body ids repeat between systems, so the id alone
    /// would match body #3 of every system.
    public int yardSys1;

    /// A ship from a player design (ShipDesignerWindow): its name, the build power it takes, and the stats
    /// it will roll out with — fixed when queued, like the price. Empty for a catalogue hull.
    public string design = "";
    public string designWeapons = "";
    public string designLayout = "";   // ShipDesign.LayoutSnapshot at queue time
    public int powerOverride;
    public int designHealth, designArmor, designAttack, designSpeed, designSensor, designShield;

    /// A REFIT rather than a new hull (2026-12-09): the existing ship with this id is rebuilt to `design`
    /// when the order completes, instead of a new ship rolling out.
    public bool isRefit;
    public int refitUnitId = -1;

    // Set by the scheduler each tick; the UI reads it rather than recomputing the allocation.
    public BuildState state = BuildState.WaitingForPower;
    public bool Active => state == BuildState.Building;

    public int Power => powerOverride > 0 ? powerOverride : UnitDatabase.Get(type).buildPower;
    public string DisplayName => (isRefit ? "Refit: " : "") + (string.IsNullOrEmpty(design) ? UnitDatabase.Get(type).name : design);
    public float Progress => duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
    public float Remaining => Mathf.Max(0f, duration - elapsed);
}

// Owns all ships: creation/building (with a timed queue), movement (travel time driven by the
// slowest ship), exploration + limited research by scouts/research ships, and colony-ship claiming
// with objectives. Also awards experience so ships rank up toward Legendary.
public class UnitManager : MonoBehaviour
{
    public static UnitManager Instance;

    readonly List<Unit> units = new List<Unit>();
    readonly List<BuildOrder> buildQueue = new List<BuildOrder>();
    int nextId = 1;
    int nextOrderId = 1;

    public IReadOnlyList<BuildOrder> BuildQueue => buildQueue;
    public event Action OnBuildChanged;

    public CelestialBody HomePlanet { get; private set; }

    public event Action OnUnitsChanged;

    const float SpeedScale = 6f;
    const float HostileStaySeconds = 45f;   // limited stay on <80% worlds before forced return

    // Active hyper-relays / relay stations quicken travel fleet-wide: the effective speed scale is
    // multiplied by ShipUpgrades.SpeedMult (1 = no relays).
    /// World units per second per point of a ship's `speed`, with the relay network folded in.
    ///
    /// PUBLIC BECAUSE THE PREVIEW HAS TO USE THE SAME NUMBER. FleetMovementController quotes a travel
    /// time before the order is given, and it used to compute that from its own copy of the raw
    /// `SpeedScale` with a "must match UnitManager" comment over it. The copy was accurate exactly until
    /// the first relay went up: StationEffects raises ShipUpgrades.SpeedMult by 0.75 per point of relay
    /// boost and the preview did not know, so from the first relay station onward every quoted ETA ran
    /// long — and by more the bigger the network got. That is the one number the player uses to decide
    /// whether a crossing is worth making.
    public static float EffSpeedScale() => SpeedScale * Mathf.Max(1f, ShipUpgrades.SpeedMult);

    /// How long a fleet at this speed takes to cross this distance — the single definition of that,
    /// shared by the order itself and by the preview that quotes it. `slowestSpeed` is a float since 2026-12-18 so
    /// the owner's propulsion research (Unit.TravelSpeed) isn't rounded away; an int Speed still works.
    public static float TravelTime(float distance, float slowestSpeed)
        => TravelTime(distance, slowestSpeed, 1f);

    /// The same, quickened by `speedMult`. (Trips between the stars are timed by FtlTravel — SublightDays
    /// and the FTL methods — not by this, which caps at MaxTravelSeconds.)
    public static float TravelTime(float distance, float slowestSpeed, float speedMult)
        => Mathf.Clamp(distance / (Mathf.Max(1f, slowestSpeed) * EffSpeedScale() * Mathf.Max(1f, speedMult)), MinTravelSeconds, MaxTravelSeconds);

    /// The group's ETA to a point, as an order would fly it: in-system the ordinary TravelTime, between the
    /// stars the method Issue would pick (FtlTravel.AutoMethod). No allocation (hover previews).
    public float TripDays(List<Unit> group, Vector3 to, out FtlMethod method)
    {
        method = FtlMethod.Sublight;
        if (group == null || group.Count == 0) return 0f;
        var toSys = ShipRoster.SystemAt(to);
        bool far = false; float slow = float.MaxValue;
        for (int i = 0; i < group.Count; i++)
        {
            var gu = group[i];
            if (gu == null) continue;
            slow = Mathf.Min(slow, gu.TravelSpeed);
            if (FtlTravel.IsInterstellar(gu, toSys)) far = true;
        }
        if (slow == float.MaxValue) return 0f;
        if (!far) return TravelTime(Vector3.Distance(UnitPos(group[0]), to), slow);
        method = FtlTravel.AutoMethod(group, to, out float days);
        return days;
    }

    /// However short the hop, a crossing takes this long — and however long, never longer than this.
    public const float MinTravelSeconds = 3f, MaxTravelSeconds = 120f;

    // XP is earned by COMPLETING tasks (not by idling). Travel gives a little; missions give more.
    const float XpTravel = 8f, XpSample = 5f, XpSurvey = 30f, XpResearch = 45f, XpColonize = 60f;

    // A colony ship can found a city on a world at least this habitable for the current species.
    public const float ColonizeMinHabitability = 45f;

    public static void Create()
    {
        if (Instance != null) return;
        new GameObject("UnitManager").AddComponent<UnitManager>();
    }

    void Awake() { Instance = this; }

    public IReadOnlyList<Unit> Units => units;

    /// Something outside this class changed where the fleet is, or what is in it.
    ///
    /// C# events can only be raised from the type that declares them, and the renderers rebuild off this
    /// one — so a caller that re-homes ships (GalaxyTrash, evicting a fleet off a world it is deleting)
    /// has no way to tell them without it.
    public void NotifyUnitsChanged() => OnUnitsChanged?.Invoke();

    // ---- New game setup ----
    public void NewGame(CelestialBody homePlanet)
    {
        units.Clear();
        buildQueue.Clear();
        reinforceSquadron = 0;          // a new game has no squadrons for the yards to be pointed at
        ControlGroups.Clear();
        Fleets.Reset();
        Squadrons.Reset();            // ...and their standing orders, or a new game starts out holding
        SquadronAI.Instance?.Reset(); // the last one's patrol routes and withdraw thresholds
        nextId = 1;
        nextOrderId = 1;
        HomePlanet = homePlanet;
        ShipUpgrades.Reset();
        StationEffects.Reset();

        // NO STARTING FLEET (2026-10-09): "do not spawn in any ships around any world". Every hull is
        // built — the first ones from the shipyard the player places on their capital.
        OnUnitsChanged?.Invoke();
    }

    /// Re-home the empire: the player chose their starting world (HomeworldOnboarding), so the starting
    /// fleet, which waited at the cradle, moves into that world's orbit.
    public void SetHomePlanet(CelestialBody b, bool moveUnits)
    {
        if (b == null) return;
        var old = HomePlanet;
        HomePlanet = b;
        if (moveUnits && old != null && old != b)
            foreach (var u in units)
            {
                if (u == null || u.owner != FactionManager.Player || u.location != old) continue;
                if (old.units != null) old.units.Remove(u);
                u.location = b;
                if (b.units == null) b.units = new List<Unit>();
                b.units.Add(u);
            }
        OnUnitsChanged?.Invoke();
    }

    public void RefreshOwnerRingOf(CelestialBody b) { if (b != null) RefreshOwnerRing(b); }

    public Unit CreateUnit(UnitType type, Faction owner, CelestialBody at)
    {
        var u = new Unit { id = nextId++, type = type, owner = owner, location = at };
        u.name = $"{UnitDatabase.Get(type).name} {u.id}";
        units.Add(u);
        if (at != null) { if (at.units == null) at.units = new List<Unit>(); at.units.Add(u); }
        OnUnitsChanged?.Invoke();
        return u;
    }

    // ---- Building (timed queue) ----
    public void NotifyBuildChanged() => OnBuildChanged?.Invoke();

    // Whether the player's shipyards are advanced enough to build this class right now.
    public bool CanBuildShip(UnitType type, out string reason)
    {
        reason = null;
        var info = UnitDatabase.Get(type);
        if (info.designOnly) { reason = $"build a {info.name} from a design (Ship Designer)"; return false; }
        // 2026-12-09: the Fighter waits for Hangar Bays, the Transport for Cargo Bays (TechContent.CatalogueTechFor).
        string catalogueTech = TechContent.CatalogueTechFor(type);
        if (catalogueTech != null && !GameMode.DevMode && !TechContent.Has(catalogueTech))
        {
            reason = $"research {ShipDesignLibrary.TechName(catalogueTech)} first";
            return false;
        }
        int level = GameMode.DevMode ? Colony.MaxShipyardLevel : Colony.PlayerMaxShipyardLevel();
        if (level < info.minShipyardLevel)
        {
            reason = $"needs a level-{info.minShipyardLevel} shipyard (yours: {Colony.PlayerMaxShipyardLevel()})";
            return false;
        }
        // One progression path (2026-12-08): catalogue warships need the same hull tech as designs.
        string hullTech = TechContent.HullTechFor(type);
        if (hullTech != null && !GameMode.DevMode && !TechManager.IsResearched(hullTech))
        {
            reason = $"research {TechDatabase.Get(hullTech)?.name ?? hullTech} first";
            return false;
        }
        if (info.isProbe && !GameMode.DevMode && !EmpireTech.ProbesUnlocked)
        {
            reason = "reach Empire Tech Level 2 to build probes";
            return false;
        }
        if (!GameMode.DevMode && EmpireTech.Level < info.minEmpireLevel)
        {
            string what = info.isStation ? "deploy this station" : "build this class";
            reason = $"reach Empire Tech Level {info.minEmpireLevel} to {what} (yours: {EmpireTech.Level})";
            return false;
        }
        // Build power gates SIZE, not availability: your yards must be able to hold the hull on the
        // stocks at all. Upgrade a shipyard or research the slipway technologies to make room.
        int power = BuildPower.PlayerTotal();
        if (info.buildPower > power)
        { reason = $"needs {info.buildPower} build power (your yards total {power})"; return false; }
        int cm = ColonyManager.DiscCost(info.costMetal), ce = ColonyManager.DiscCost(info.costEnergy);
        if (!GameMode.DevMode && !PlayerEconomy.CanAfford(cm, ce, CostKind.Ship))
        { reason = $"need {SpeciesCosts.Words(cm, ce, CostKind.Ship)}"; return false; }
        return true;
    }

    // ============================================================================================
    // WHERE NEW HULLS GO
    //
    // A shipyard used to pile every hull it built over the capital, and moving them anywhere was a
    // manual job the player had to remember to do — which meant a war fought two systems away was
    // reinforced by a stack of ships sitting at home that nobody had noticed were finished.
    //
    // So a shipyard can be pointed at a squadron. New hulls join it on rollout and, if that squadron
    // has a rally point, fly straight there. This is the other half of the rally point: it was already
    // where a shaken ship RETREATS to, and it is the obvious place for a fresh one to report.
    //
    // Empire-wide rather than per-shipyard, because build power is pooled empire-wide already — the
    // player queues a hull, not a hull at a particular yard, so "which yard did this come from" is not
    // a question the build UI ever asks them.
    // ============================================================================================
    int reinforceSquadron;

    /// The squadron the yards are feeding, or 0.
    ///
    /// Reports 0 while that squadron has no ships in it. A wing wiped out in battle has its standing
    /// orders cleared as its last ship dies (ControlGroups.PruneEmptied), so a slot that has emptied is
    /// no longer the squadron the player pointed the yards at — it is an empty number with default
    /// orders and no rally point, and quietly feeding replacements into it would strand them at the
    /// yard while the UI claimed they were reinforcing something.
    ///
    /// The CHOICE is kept rather than erased, so binding ships to that slot again resumes the flow.
    /// That is what a player who lost a squadron and rebuilt it in the same slot would expect, and the
    /// row of buttons shows the difference honestly either way: while it is empty the control reads as
    /// Off, and the slot's own tooltip says it is empty and how to fill it.
    public int ReinforceSquadron
        => reinforceSquadron >= 1 && !ControlGroups.IsEmpty(reinforceSquadron) ? reinforceSquadron : 0;

    public void SetReinforceSquadron(int g)
    {
        CommandBus.NoteDirect("UnitManager.SetReinforceSquadron");   // co-op: player actions go through PlayerCommands
        reinforceSquadron = (g >= 1 && g <= ControlGroups.Count) ? g : 0;
        OnBuildChanged?.Invoke();
    }

    public bool QueueBuild(UnitType type) => QueueBuild(type, null);

    // ============================================================================================
    // BUILDING A PLAYER DESIGN (2026-12-08)
    //
    // A design rolls out as its hull's model class (HullBalance.modelType — the outline's "assign existing
    // models"), carrying the design's own HP, armour, attack, speed and sensors (ShipDesignStats.ToUnit).
    // Gates follow the hull: it must be researched, the yards must be big enough (DesignYardLevel), and
    // the pooled build power must hold it (DesignPower). The price is the designer's, through the same
    // discount every other hull gets.
    // ============================================================================================
    // 2026-12-14 Master Outline hull sizes (DesignBalance.PreOutlineSize): every hull still needs the yard and
    // the build power it did. Yard level: size 4 and under 1; up to 18 (was 10) 2 — a Destroyer, or a Cruiser
    // at its standard size or less, as before; bigger 3. Build power and build time read the design's WEIGHTED
    // size (ShipDesign.WeightedSize: a standard Titan 60 counts 30), so they are exactly what they were.
    public static int DesignYardLevel(ShipDesign d) => d.size <= 4 ? 1 : d.size <= 18 ? 2 : 3;
    public static int DesignPower(ShipDesign d) => Mathf.Clamp(1 + Mathf.FloorToInt(d.WeightedSize / 5f + 0.001f), 1, 8);
    /// Days to build a design before tech and yard speed-ups: 6 + 3 per (weighted) size point.
    public static float DesignBuildDays(ShipDesign d) => 6f + 3f * d.WeightedSize;

    public static bool DesignModelType(ShipDesign d, out UnitType type)
    {
        type = UnitType.Fighter;
        var h = d?.Hull;
        return h != null && System.Enum.TryParse(h.modelType, out type);
    }

    public bool CanBuildDesign(ShipDesign d, out string reason)
    {
        reason = null;
        if (d == null || d.Hull == null) { reason = "unknown design"; return false; }
        if (!ShipDesignLibrary.DesignUnlocked(d, out string needTech))
        {
            reason = $"research {ShipDesignLibrary.TechName(needTech)} first" + (d.Role != null && needTech == d.Role.unlockTech && ShipDesignLibrary.HullUnlocked(d.Hull) ? $" ({d.Role.name} role)" : "");
            return false;
        }
        if (!DesignModelType(d, out var model)) { reason = $"no model for {d.Hull.name}"; return false; }
        if (UnitDatabase.Get(model).isStation) { reason = $"{d.Hull.name} is drawn as a station — pick a mobile model"; return false; }
        // Another race's exclusive blocks (a Dev Mode "Design as" design) can't be built outside Dev Mode.
        string foreignBlocks = ShipComponents.ForeignBlocksProblem(d, null);
        if (foreignBlocks != null) { reason = foreignBlocks; return false; }
        // A design saved in Dev Mode can hold parts you haven't researched: those must be researched to BUILD it.
        foreach (var part in d.parts)
        {
            var c = ShipComponents.Get(part.id);
            if (c != null && !ShipComponents.Unlocked(c)) { reason = ShipComponents.LockReason(c, null); return false; }
        }
        var problems = d.Problems();
        problems.RemoveAll(ShipDesign.IsWarning);   // underpowered / over control capacity only warn
        if (problems.Count > 0) { reason = problems[0]; return false; }
        int level = GameMode.DevMode ? Colony.MaxShipyardLevel : Colony.PlayerMaxShipyardLevel();
        int need = DesignYardLevel(d);
        if (level < need) { reason = $"needs a level-{need} shipyard (yours: {Colony.PlayerMaxShipyardLevel()})"; return false; }
        int power = BuildPower.PlayerTotal();
        if (DesignPower(d) > power && !GameMode.DevMode) { reason = $"needs {DesignPower(d)} build power (your yards total {power})"; return false; }
        var s = ShipDesignStats.Of(d);
        int cm = ColonyManager.DiscCost(s.metal), ce = ColonyManager.DiscCost(s.energy);
        if (!GameMode.DevMode && !PlayerEconomy.CanAfford(cm, ce, CostKind.Ship)) { reason = $"need {SpeciesCosts.Words(cm, ce, CostKind.Ship)}"; return false; }
        return true;
    }

    /// Copy a design order's stats snapshot onto a ship, and restore it to full at its new numbers.
    static void ApplyDesign(Unit u, BuildOrder o)
    {
        u.designName = o.design;
        u.designHealth = o.designHealth; u.designArmor = o.designArmor; u.designAttack = o.designAttack;
        u.designSpeed = o.designSpeed; u.designSensor = o.designSensor; u.designShield = o.designShield;
        u.designWeapons = o.designWeapons ?? "";
        u.designLayout = o.designLayout ?? "";
        // New guns: forget the old mounts' cooldowns and magazines so both rebuild from the new loadout.
        CombatManager.Forget(u);
        Magazines.Forget(u);
        u.hp = -1f;       // full, at the design's own hull
        u.shield = -1f;   // and its own shields (renderers may have cached the class's)
    }

    // ============================================================================================
    // REFITS (2026-12-09) — upgrading ships you already have
    //
    // A ship docked at one of your shipyard worlds can be rebuilt to any saved design drawn with the
    // SAME model class (so it looks like itself afterwards) — including the newest version of its own
    // design, which is how new research (weapon upgrades, better armour, a re-laid-out grid) reaches the
    // ships already flying: their stats are a snapshot from the day they were laid down.
    // Price (reworked 2026-12-09): the new design's price less half the value of the ship being rebuilt,
    // and never under a quarter of the new design — so a 20-metal scout can't become a 240-metal corvette
    // for 120, and swapping between two equal designs still costs half. Time: half its build time.
    // Refits no longer double as the only repair: ships mend at your worlds (ShipRepair). It takes build power on the stocks like any
    // hull, appears in the shipyard queue as "Refit: <design>", and can be paused or cancelled (full refund).
    // The ship keeps its name, rank and experience.
    // ============================================================================================
    public const float RefitCostShare = 0.5f, RefitTimeShare = 0.5f;

    public bool IsRefitting(Unit u)
    {
        if (u == null) return false;
        foreach (var o in buildQueue) if (o.isRefit && o.refitUnitId == u.id) return true;
        return false;
    }

    /// Designs this ship could be refitted to (same model class, researched hull).
    public static List<ShipDesign> RefitOptions(Unit u)
    {
        var list = new List<ShipDesign>();
        if (u == null) return list;
        foreach (var d in ShipDesignLibrary.All)
            if (DesignModelType(d, out var t) && t == u.type && ShipDesignLibrary.HullUnlocked(d.Hull)) list.Add(d);
        return list;
    }

    /// Is this ship behind its own design (the design was edited, or research improved what it carries)?
    public static bool Outdated(Unit u)
    {
        if (u == null || !u.FromDesign) return false;
        var d = ShipDesignLibrary.Find(u.designName);
        if (d == null) return false;
        // Edited onto another hull class: this ship can't follow it, so it isn't "behind" it.
        if (!DesignModelType(d, out var t) || t != u.type) return false;
        var s = ShipDesignStats.Of(d);
        s.ToUnit(out int hpv, out int armor, out int attack, out int spd, out int sensor);
        return hpv != u.designHealth || armor != u.designArmor || attack != u.designAttack
            || spd != u.designSpeed || sensor != u.designSensor || s.ShieldToUnit() != u.designShield
            || s.WeaponsSnapshot() != (u.designWeapons ?? "")
            // Compared through BuiltDesign, which re-reads the ship's layout in today's format: a layout
            // saved before design systems (no "#group") must not read as out of date just for its format.
            || (!string.IsNullOrEmpty(u.designLayout) && (u.BuiltDesign == null || d.LayoutSnapshot() != u.BuiltDesign.LayoutSnapshot()));
    }

    public const float RefitFloorShare = 0.25f;

    public static void RefitPrice(Unit u, ShipDesign d, out int metal, out int energy)
    {
        var s = ShipDesignStats.Of(d);
        // What the ship being rebuilt is worth: its own design as built, else its catalogue class.
        int haveM = 0, haveE = 0;
        var built = u != null ? u.BuiltDesign : null;
        if (built != null) { var bs = ShipDesignStats.Of(built); haveM = bs.metal; haveE = bs.energy; }
        else if (u != null && u.Info != null) { haveM = u.Info.costMetal; haveE = u.Info.costEnergy; }
        float m = Mathf.Max(s.metal * RefitFloorShare, s.metal - haveM * RefitCostShare);
        float e = Mathf.Max(s.energy * RefitFloorShare, s.energy - haveE * RefitCostShare);
        metal = ColonyManager.DiscCost(Mathf.RoundToInt(m));
        energy = ColonyManager.DiscCost(Mathf.RoundToInt(e));
    }

    public bool CanRefit(Unit u, ShipDesign d, out string reason)
    {
        reason = null;
        if (u == null || d == null) { reason = "nothing to refit"; return false; }
        if (!ShipDesignLibrary.Contains(d)) { reason = "that design was deleted"; return false; }
        if (u.owner != FactionManager.Player || u.IsDestroyed) { reason = "not your ship"; return false; }
        if (IsRefitting(u)) { reason = "already on the stocks for a refit"; return false; }
        if (!DesignModelType(d, out var t) || t != u.type) { reason = $"{d.name} is a different hull class"; return false; }
        if (u.FromDesign && u.designName == d.name && !Outdated(u)) { reason = "already built to this design"; return false; }
        var at = u.location;
        if (at == null || at.owner != FactionManager.Player || at.shipyardLevel < 1)
        { reason = "dock it at one of your shipyard worlds"; return false; }
        if (!GameMode.DevMode && at.shipyardLevel < DesignYardLevel(d))
        { reason = $"needs a level-{DesignYardLevel(d)} shipyard here (this one is level {at.shipyardLevel})"; return false; }
        // Every other design gate (hull research, part research, a valid layout) is the build gate's.
        if (!CanBuildDesign(d, out string buildWhy) && !buildWhy.StartsWith("need ")) { reason = buildWhy; return false; }
        RefitPrice(u, d, out int cm, out int ce);
        if (!GameMode.DevMode && !PlayerEconomy.CanAfford(cm, ce, CostKind.Ship)) { reason = $"need {SpeciesCosts.Words(cm, ce, CostKind.Ship)}"; return false; }
        return true;
    }

    public bool QueueRefit(Unit u, ShipDesign d)
    {
        CommandBus.NoteDirect("UnitManager.QueueRefit");   // co-op: player actions go through PlayerCommands
        if (!CanRefit(u, d, out _) || !DesignModelType(d, out var type)) return false;
        RefitPrice(u, d, out int cm, out int ce);
        if (!GameMode.DevMode && !PlayerEconomy.Spend(cm, ce, CostKind.Ship)) return false;
        var s = ShipDesignStats.Of(d);
        s.ToUnit(out int hpv, out int armor, out int attack, out int spd, out int sensor);
        int level = Mathf.Max(1, Colony.PlayerMaxShipyardLevel());
        buildQueue.Add(new BuildOrder
        {
            id = nextOrderId++,
            type = type,
            duration = DesignBuildDays(d) * RefitTimeShare * TechEffects.BuildTimeMult / (1f + 0.15f * (level - 1)) * RaceMilitary.Player.buildTime,   // 2026-12-15 race military: build time
            metalPaid = GameMode.DevMode ? 0 : cm,
            energyPaid = GameMode.DevMode ? 0 : ce,
            yardBodyId = u.location != null ? u.location.id : -1, yardSys1 = SysKey(u.location),
            design = d.name, powerOverride = DesignPower(d),
            designHealth = hpv, designArmor = armor, designAttack = attack, designSpeed = spd, designSensor = sensor,
            designShield = s.ShieldToUnit(), designWeapons = s.WeaponsSnapshot(), designLayout = d.LayoutSnapshot(),
            isRefit = true, refitUnitId = u.id
        });
        Schedule();
        OnBuildChanged?.Invoke();
        { var orderAudio = SimpleAudio.Instance; if (orderAudio != null) orderAudio.PlayShipOrdered(type, d); }
        if (GameMode.DevMode) CompleteDevBuilds();
        return true;
    }

    public bool QueueDesign(ShipDesign d, CelestialBody at = null)
    {
        CommandBus.NoteDirect("UnitManager.QueueDesign");   // co-op: player actions go through PlayerCommands
        if (!CanBuildDesign(d, out _) || !DesignModelType(d, out var type)) return false;
        var s = ShipDesignStats.Of(d);
        int cm = ColonyManager.DiscCost(s.metal), ce = ColonyManager.DiscCost(s.energy);
        if (!GameMode.DevMode && !PlayerEconomy.Spend(cm, ce, CostKind.Ship)) return false;
        int level = Mathf.Max(1, Colony.PlayerMaxShipyardLevel());
        float speed = 1f + 0.15f * (level - 1);
        s.ToUnit(out int hpv, out int armor, out int attack, out int spd, out int sensor);
        int shield = s.ShieldToUnit();
        buildQueue.Add(new BuildOrder
        {
            id = nextOrderId++,
            type = type,
            duration = DesignBuildDays(d) * TechEffects.BuildTimeMult / speed * RaceMilitary.Player.buildTime,   // 2026-12-15 race military: build time
            metalPaid = GameMode.DevMode ? 0 : cm,
            energyPaid = GameMode.DevMode ? 0 : ce,
            squadron = ReinforceSquadron,
            yardBodyId = at != null && at.owner == FactionManager.Player && at.shipyardLevel > 0 ? at.id : -1,
            yardSys1 = at != null && at.owner == FactionManager.Player && at.shipyardLevel > 0 ? SysKey(at) : 0,
            design = d.name, powerOverride = DesignPower(d),
            designHealth = hpv, designArmor = armor, designAttack = attack, designSpeed = spd, designSensor = sensor,
            designShield = shield, designWeapons = s.WeaponsSnapshot(), designLayout = d.LayoutSnapshot()
        });
        Schedule();
        OnBuildChanged?.Invoke();
        { var orderAudio = SimpleAudio.Instance; if (orderAudio != null) orderAudio.PlayShipOrdered(type, d); }
        if (GameMode.DevMode) CompleteDevBuilds();
        return true;
    }

    /// Queue a hull at a particular world's shipyard. `at` null (or not a yard of the player's) means
    /// "wherever the best yard is when it finishes", which is what the empire-wide catalogue does.
    public bool QueueBuild(UnitType type, CelestialBody at)
    {
        CommandBus.NoteDirect("UnitManager.QueueBuild");   // co-op: player actions go through PlayerCommands
        var info = UnitDatabase.Get(type);
        if (!CanBuildShip(type, out _)) return false;
        int cm = ColonyManager.DiscCost(info.costMetal), ce = ColonyManager.DiscCost(info.costEnergy);
        if (!GameMode.DevMode && !PlayerEconomy.Spend(cm, ce, CostKind.Ship)) return false;  // free in Dev Mode
        // Higher-tier shipyards build faster (~15% per level above 1); Industry tech cuts time further.
        int level = Mathf.Max(1, Colony.PlayerMaxShipyardLevel());
        float speed = 1f + 0.15f * (level - 1);
        buildQueue.Add(new BuildOrder
        {
            id = nextOrderId++,
            type = type,
            duration = info.buildTime * TechEffects.BuildTimeMult / speed * RaceMilitary.Player.buildTime,   // 2026-12-15 race military: build time
            metalPaid = GameMode.DevMode ? 0 : cm,
            energyPaid = GameMode.DevMode ? 0 : ce,
            squadron = ReinforceSquadron,
            yardBodyId = at != null && at.owner == FactionManager.Player && at.shipyardLevel > 0 ? at.id : -1,
            yardSys1 = at != null && at.owner == FactionManager.Player && at.shipyardLevel > 0 ? SysKey(at) : 0
        });
        Schedule();
        OnBuildChanged?.Invoke();
        { var orderAudio = SimpleAudio.Instance; if (orderAudio != null) orderAudio.PlayShipOrdered(type, null); }   // "order confirmed" in the hull's voice
        if (GameMode.DevMode) CompleteDevBuilds();   // Dev Mode builds instantly
        return true;
    }

    /// DEV MODE BUILDS INSTANTLY (2026-10-11): every unpaused order rolls out now, through AdvanceBuild's
    /// own completion path (the yard it was queued at, the squadron and rally point it was stamped for,
    /// the "built" notification), so a Dev hull is indistinguishable from one that waited. Build power
    /// does not hold anything back — waiting for power is waiting, and Dev Mode removes waiting — but a
    /// PAUSED order stays paused: that is the player's decision, and unpausing it completes it at once.
    /// Called on queue and unpause in Dev Mode, and by GameMode when Dev Mode is switched on.
    public void CompleteDevBuilds()
    {
        if (!GameMode.DevMode || buildQueue.Count == 0) return;
        AdvanceBuild(0f);
    }

    // ---- Queue editing ----
    // Pausing freezes a hull's progress bar where it is and hands its build power to the next ship in
    // line; resuming picks up exactly where it left off (once power is free again).
    public void SetOrderPaused(BuildOrder o, bool paused)
    {
        CommandBus.NoteDirect("UnitManager.SetOrderPaused");   // co-op: player actions go through PlayerCommands
        if (o == null || o.paused == paused) return;
        o.paused = paused;
        Schedule();
        OnBuildChanged?.Invoke();
        if (!paused && GameMode.DevMode) CompleteDevBuilds();
    }

    // Cancel a queued or half-built ship. Its resources come straight back — an unfinished hull is
    // stripped for parts, so nothing is lost but the time.
    public void CancelOrder(BuildOrder o)
    {
        CommandBus.NoteDirect("UnitManager.CancelOrder");   // co-op: player actions go through PlayerCommands
        if (o == null || !buildQueue.Remove(o)) return;
        if (o.metalPaid > 0 || o.energyPaid > 0) PlayerEconomy.Refund(o.metalPaid, o.energyPaid, CostKind.Ship);
        Schedule();
        OnBuildChanged?.Invoke();
    }

    // Drag-to-reorder. Moving a ship up the queue can start it immediately (and stall whatever was
    // using its power), which is the whole point of being able to reprioritize.
    public void MoveOrder(int from, int to)
    {
        if (from < 0 || from >= buildQueue.Count) return;
        to = Mathf.Clamp(to, 0, buildQueue.Count - 1);
        if (from == to) return;
        var o = buildQueue[from];
        buildQueue.RemoveAt(from);
        buildQueue.Insert(to, o);
        Schedule();
        OnBuildChanged?.Invoke();
    }

    public int IndexOfOrder(BuildOrder o) => buildQueue.IndexOf(o);

    // ---- Build power ----
    public int TotalBuildPower => BuildPower.PlayerTotal();

    public int UsedBuildPower
    {
        get { int n = 0; foreach (var o in buildQueue) if (o.Active) n += o.Power; return n; }
    }

    public int FreeBuildPower => Mathf.Max(0, TotalBuildPower - UsedBuildPower);

    // Decide which ships are being worked on right now. Walks the queue IN ORDER and gives each ship the
    // power it needs; the first ship that doesn't fit stops the walk, so a big hull waiting on power
    // holds its place rather than being leapfrogged by cheaper ships behind it. Two exceptions keep the
    // queue from deadlocking: paused ships are skipped (that's what pausing is for), and a hull that
    // costs more than your entire empire could ever supply is skipped rather than blocking forever.
    void Schedule()
    {
        int total = TotalBuildPower;
        int free = total;
        bool blocked = false;

        foreach (var o in buildQueue)
        {
            if (o.paused) { o.state = BuildState.Paused; continue; }
            if (o.Power > total) { o.state = BuildState.Impossible; continue; }
            if (blocked) { o.state = BuildState.WaitingForPower; continue; }
            if (o.Power <= free) { o.state = BuildState.Building; free -= o.Power; }
            else { o.state = BuildState.WaitingForPower; blocked = true; }
        }
    }

    // Ships roll out at your most advanced shipyard (falling back to the home world).
    CelestialBody BestShipyardBody()
    {
        CelestialBody best = HomePlanet; int bestLevel = HomePlanet != null ? HomePlanet.shipyardLevel : 0;
        if (SystemContext.Galaxy != null)
            foreach (var b in SystemContext.AllBodies())
                if (b.owner == FactionManager.Player && b.shipyardLevel > bestLevel) { best = b; bestLevel = b.shipyardLevel; }
        return best != null ? best : HomePlanet;
    }

    /// Where a finished hull rolls out: the yard that queued it while that world is still a working
    /// yard of the player's, otherwise the best yard.
    CelestialBody YardFor(BuildOrder o)
    {
        if (o != null && o.yardBodyId >= 0)
            foreach (var b in SystemContext.AllBodies())
                if (IsBody(b, o.yardBodyId, o.yardSys1))
                {
                    if (b.owner == FactionManager.Player && b.shipyardLevel > 0) return b;
                    break;
                }
        return BestShipyardBody();
    }

    // The first ship actually under construction (for compact readouts), or null.
    public BuildOrder CurrentBuild
    {
        get { foreach (var o in buildQueue) if (o.Active) return o; return null; }
    }

    void AdvanceBuild(float dt)
    {
        if (buildQueue.Count == 0) return;

        // Re-run the allocation every tick: shipyards can be built, upgraded, lost or gained at any time,
        // and every completion frees power that the ships behind it should pick up immediately.
        Schedule();

        // Dev Mode: everything not paused completes this tick, whatever power it is waiting on.
        bool instant = GameMode.DevMode;

        bool completed = false;
        for (int i = buildQueue.Count - 1; i >= 0; i--)
        {
            var o = buildQueue[i];
            if (instant ? o.paused : !o.Active) continue;   // paused, waiting for power, or unbuildable: frozen
            if (instant) o.elapsed = o.duration;
            else o.elapsed += dt;
            if (o.elapsed < o.duration) continue;

            buildQueue.RemoveAt(i);

            // A REFIT: the ship already exists — rebuild it to the design rather than roll out a new one.
            if (o.isRefit)
            {
                Unit ship = null;
                foreach (var cand in units) if (cand != null && cand.id == o.refitUnitId) { ship = cand; break; }
                bool atYard = ship != null && !ship.IsDestroyed && IsBody(ship.location, o.yardBodyId, o.yardSys1);
                if (atYard)
                {
                    ApplyDesign(ship, o);
                    // The ship keeps its model object: tell the renderers its layout changed (UnitModelRenderer
                    // rebuilds a model whose design layout or civ style no longer matches).
                    OnUnitsChanged?.Invoke();
                    { var refitAudio = SimpleAudio.Instance; if (refitAudio != null) refitAudio.PlayShipLaunched(ship); }
                    NotificationManager.Instance?.Push($"{ship.name} refitted",
                        $"Now built to the current {o.design} design. {o.Power} build power freed.", null, NotifKind.Info);
                }
                else
                {
                    // The ship was lost, or left the yard before the work was done: nothing to refit, so
                    // the price comes back, and the player is told why.
                    if (o.metalPaid > 0 || o.energyPaid > 0) PlayerEconomy.Refund(o.metalPaid, o.energyPaid, CostKind.Ship);
                    NotificationManager.Instance?.Push("Refit abandoned",
                        ship == null || ship.IsDestroyed ? "The ship was lost before its refit finished. Refunded."
                                                         : $"{ship.name} left the shipyard before its refit finished. Refunded — dock it and refit again.",
                        null, NotifKind.Info);
                }
                completed = true;
                continue;
            }

            var yard = YardFor(o);
            var built = CreateUnit(o.type, FactionManager.Player, yard);
            if (!string.IsNullOrEmpty(o.design) && built != null)
            {
                ApplyDesign(built, o);
                built.name = $"{o.design} {built.id}";
                // CreateUnit already raised OnUnitsChanged — BEFORE the design was on the ship, so the model
                // renderer built it as class art. Raise it again now that designName / designLayout are set.
                OnUnitsChanged?.Invoke();
            }

            // Called before the notification is composed rather than inside it: Reinforce MOVES the
            // ship as well as describing what it did, and a side effect buried in a message argument
            // is a thing the next reader has to notice.
            string joined = Reinforce(built, o.squadron);

            { var launchAudio = SimpleAudio.Instance; if (launchAudio != null) launchAudio.PlayShipLaunched(built); }   // its own voice, not the generic chime
            NotificationManager.Instance?.Push($"{o.DisplayName} built",
                $"Ready at {(yard != null ? yard.name : "home")}. {o.Power} build power freed." + joined,
                null, NotifKind.Info);
            completed = true;
        }

        if (completed) { Schedule(); OnBuildChanged?.Invoke(); }   // freed power starts the next ships now
    }

    /// Put a freshly built hull into the squadron its order was stamped for, and send it to that
    /// squadron's rally point if it has one. Returns the sentence to append to the "ship built"
    /// notification, or "" when the order had no destination.
    ///
    /// A station is deliberately excluded from the FLIGHT but not from the squadron: stations do not
    /// travel, and ordering one to a rally point would either do nothing or look like a bug.
    ///
    /// The squadron is re-validated here rather than trusted from the order. Between laying a hull
    /// down and it rolling out, the player may well have disbanded the squadron it was meant for —
    /// dozens of in-game days can pass — and a ship silently joining a slot that now holds a different
    /// fleet is worse than one that simply reports for duty at the yard.
    string Reinforce(Unit u, int squadron)
    {
        if (u == null || squadron < 1 || squadron > ControlGroups.Count) return "";
        if (ControlGroups.IsEmpty(squadron)) return "\n\nIts squadron no longer exists, so it is waiting at the yard.";

        ControlGroups.AddTo(squadron, new List<Unit> { u });

        var orders = Squadrons.Of(squadron);
        if (orders == null || !orders.hasRally || u.Info == null || u.Info.isStation)
            return $"\n\nJoined {Squadrons.NameOf(squadron)}.";

        IssueMovePoint(new List<Unit> { u }, orders.rally, false);
        return $"\n\nJoined {Squadrons.NameOf(squadron)} and is on its way to their rally point.";
    }

    // ---- Movement ----
    public void SendUnits(List<Unit> group, CelestialBody target)
    {
        if (target == null || group == null || group.Count == 0) return;

        float slow = float.MaxValue;
        foreach (var u in group) slow = Mathf.Min(slow, u.TravelSpeed);

        // BETWEEN THE STARS (2026-12-10, FtlTravel): a ship whose trip leaves its system goes on its own —
        // by the order's FTL method, its own fastest, or sublight (always possible, just slow). Only the
        // ships staying inside the system fly the ordinary trip below.
        var toSystem = Ionization.SystemOfBody(target);
        group = SendFar(group, target, WorldPos(target), toSystem);
        if (group.Count == 0) { OnUnitsChanged?.Invoke(); return; }
        slow = float.MaxValue;
        foreach (var u in group) slow = Mathf.Min(slow, u.TravelSpeed);
        float ftlMult = 1f;

        Vector3 from = UnitPos(group[0]);

        // Intercept trajectory: solve for where a moving target will be when the fleet arrives, so the
        // ships fly a straight line to that predicted point rather than chasing the live position.
        var oc = target.visualObject != null ? target.visualObject.GetComponent<OrbitController>() : null;
        Vector3 to; float duration;
        if (oc != null)
        {
            float t = TravelTime(Vector3.Distance(from, WorldPos(target)), slow, ftlMult);
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = oc.PredictWorldPosition(t);
                t = TravelTime(Vector3.Distance(from, p), slow, ftlMult);
            }
            to = oc.PredictWorldPosition(t);
            duration = t;
        }
        else
        {
            to = WorldPos(target);
            duration = TravelTime(Vector3.Distance(from, to), slow, ftlMult);
        }

        if (!CanReach(group, to, out string reason))
        {
            // Drop the impossible order so it doesn't retry every frame, and say why once.
            foreach (var u in group) { if (u.orders.Count > 0) u.orders.RemoveAt(0); u.status = UnitStatus.Idle; }
            NotificationManager.Instance?.Push($"Out of range — {target.name}", reason, null, NotifKind.Danger);
            OnUnitsChanged?.Invoke();
            return;
        }

        // (An Ionized drive no longer drops the order: it only keeps the ship off FTL — FtlRules.ShipCan.)

        // Stations in the formation, so the fleet crosses as a wedge rather than as one overlapping
        // point. Purely a drawing concern — see FleetFormation.
        FleetFormation.Assign(group);

        foreach (var u in group)
        {
            // EACH SHIP LEAVES FROM WHERE IT ACTUALLY IS. This used to hand every ship the LEAD ship's
            // position, so a fleet whose members were selected across two worlds saw the stragglers
            // vanish and reappear alongside the leader on the frame the order was given. They still
            // arrive together — the duration is shared, computed from the lead ship — so a ship starting
            // further out simply flies faster to make the rendezvous, which is what a fleet forming up
            // looks like anyway.
            //
            // Read BEFORE `location` is cleared, or UnitPos has nothing left to answer with.
            Vector3 origin = UnitPos(u);

            if (u.location != null && u.location.units != null) u.location.units.Remove(u);
            u.location = null;
            u.status = UnitStatus.Traveling;
            u.travelTarget = target;
            u.travelFrom = origin;
            u.travelTo = to;
            u.travelElapsed = 0f;
            u.travelDuration = duration;
            u.missionTimer = 0f;
        }
        OnUnitsChanged?.Invoke();
    }

    public void SendUnitsHome(List<Unit> group) => IssueMove(group, HomePlanet, false);

    // ---- Self-destruct / scrap ----
    // Scrapping is only allowed on a world your faction has fully claimed or well established.
    public bool CanScrap(Unit u)
        => u != null && u.location != null &&
           (u.location.owner == FactionManager.Player || u.location.claimProgress >= 0.5f);

    public void DestroyUnit(Unit u, bool scrap)
    {
        if (u == null) return;

        Vector3 pos = u.location != null && u.location.visualObject != null
            ? u.location.visualObject.transform.position + Vector3.up * 1.2f
            : UnitPos(u);   // 2026-12-10: where it really is (a hyperlane leg curves; a parked ship is not mid-leg)

        // Not for a ship the player is not shown (system fog of war, or any concealment): the red X would
        // mark exactly where the hidden ship was.
        if (VisibilityService.ShownToPlayer(u))
        {
            UnitTokenRenderer.Instance?.FlashDestroy(pos);
            SimpleAudio.Instance?.PlayUnitDestroyed();
        }

        if (scrap && CanScrap(u))
        {
            float m = u.Info.costMetal * UnityEngine.Random.Range(0.2f, 0.3f);   // recover 20-30% of build cost
            float e = u.Info.costEnergy * UnityEngine.Random.Range(0.2f, 0.3f);
            PlayerEconomy.Add(ResourceType.Metal, m);
            PlayerEconomy.Add(ResourceType.Energy, e);
            NotificationManager.Instance?.Push($"{u.name} scrapped",
                $"Recovered {m:F0} metal and {e:F0} energy.", null, NotifKind.Info);
        }
        else
        {
            NotificationManager.Instance?.Push($"{u.name} self-destructed", "", null, NotifKind.Danger);
        }

        RemoveUnit(u);
    }

    /// Take a ship off the board. No refund, no notification, no sound — the CALLER says what happened.
    ///
    /// Split out of DestroyUnit because that method is the SCRAP path: it announces a self-destruct and
    /// plays the scuttle cue, which is exactly right for a ship the player chose to break up and
    /// exactly wrong for one that was shot. Combat deaths have their own explosion, their own sound and
    /// their own notification (see CombatManager.Destroy), and routing them through the scrap path told
    /// the player their dreadnought had self-destructed.
    public void RemoveUnit(Unit u)
    {
        if (u == null) return;
        if (u.location != null && u.location.units != null) u.location.units.Remove(u);
        units.Remove(u);
        Ionization.Forget(u);
        if (UnitSelection.IsSelected(u)) UnitSelection.Deselect(u);
        OnUnitsChanged?.Invoke();
    }

    /// Where a body IS in the world right now.
    ///
    /// Public because callers outside this class legitimately need it: the Send-to list measures how far
    /// each destination is, and GalaxyTrash reads a world's last position to park its ships when it is
    /// deleted. Both want the same answer this class already computes, and a second copy of "where is
    /// that body" would drift from this one the first time the fallback chain changed.
    public Vector3 WorldPos(CelestialBody b)
    {
        if (b == null) return Vector3.zero;
        if (b.visualObject != null) return b.visualObject.transform.position;
        if (b.system != null) return b.system.galaxyPosition;
        return Vector3.zero;
    }

    // ============================================================================================
    // THE FLIGHT PROFILE — burn, coast, brake
    //
    // Travel used to be a straight `Lerp(from, to, progress)`, which is a ship at a dead constant
    // speed: it leaps to full velocity the instant it undocks, holds it exactly, and stops dead on
    // arrival. Nothing with mass moves like that, and at system zoom — where you watch a ship cross —
    // it is the single thing that most makes the fleet read as counters sliding on a board.
    //
    // So position is eased along the same journey. A ship LEANS INTO its burn over the first stretch,
    // coasts most of the way, and brakes into its destination.
    //
    //   0.00 - 0.18   accelerating   (quadratic ease-in: slow off the mark, building)
    //   0.18 - 0.78   coasting       (linear — most of a journey is at speed)
    //   0.78 - 1.00   braking        (quadratic ease-out, arriving gently)
    //
    // WHAT THIS DELIBERATELY DOES NOT TOUCH: arrival TIME. `travelElapsed / travelDuration` still runs
    // 0 to 1 at a constant rate and Travel() still ends the trip on the same frame it always did — so
    // no ETA, no interception, no fuel or range calculation moves by a millisecond. Only where the
    // ship is drawn along the way changes. Easing the simulation instead would have been a gameplay
    // change wearing a visual change's clothes.
    //
    // The brake is longer than the burn (22% against 18%) because arriving is the half you watch: a
    // ship that slides to a halt at its destination reads as piloted, and one that stops instantly
    // reads as teleporting the last inch.
    const float BurnFrac  = 0.18f;
    const float BrakeFrac = 0.22f;

    /// Maps linear trip progress to eased DISTANCE along the trip. Both ends are pinned — Ease(0)=0,
    /// Ease(1)=1 — so a ship is never drawn short of its destination on the frame it arrives.
    public static float FlightEase(float t)
    {
        t = Mathf.Clamp01(t);

        const float coastStart = BurnFrac;
        const float coastEnd   = 1f - BrakeFrac;

        // Distance covered by each phase if the coast runs at unit speed. The burn and brake each
        // cover HALF what they would at full speed (the average of a linear ramp), which is what makes
        // the three pieces join without a jolt in velocity.
        float burnDist  = BurnFrac * 0.5f;
        float coastDist = coastEnd - coastStart;
        float brakeDist = BrakeFrac * 0.5f;
        float total     = burnDist + coastDist + brakeDist;

        float d;
        if (t < coastStart)
        {
            float k = t / BurnFrac;                  // 0..1 through the burn
            d = burnDist * k * k;
        }
        else if (t < coastEnd)
        {
            d = burnDist + (t - coastStart);
        }
        else
        {
            float k = (t - coastEnd) / BrakeFrac;    // 0..1 through the brake
            d = burnDist + coastDist + brakeDist * (1f - (1f - k) * (1f - k));
        }

        return d / total;
    }

    // A unit's current world position (at a body, parked in space, or mid-transit).
    public Vector3 UnitPos(Unit u)
    {
        if (u == null) return Vector3.zero;
        if (u.location != null) return WorldPos(u.location);
        if (u.status == UnitStatus.Traveling)
            return FtlTravel.TravelPoint(u, FlightEase(u.TravelProgress));   // follows a hyperlane's curve (2026-12-10)
        if (u.inSpace) return u.parkPosition;
        return Vector3.zero;
    }

    // Send a fleet to a point in empty space (not a body).
    public void SendUnitsToPoint(List<Unit> group, Vector3 worldPos)
    {
        if (group == null || group.Count == 0) return;
        float slow = float.MaxValue;
        foreach (var u in group) slow = Mathf.Min(slow, u.TravelSpeed);
        // Between the stars (FtlTravel): see SendUnits. Deep space between stars counts as leaving the system.
        var toSystem = ShipRoster.SystemAt(worldPos);
        group = SendFar(group, null, worldPos, toSystem);
        if (group.Count == 0) { OnUnitsChanged?.Invoke(); return; }
        slow = float.MaxValue;
        foreach (var u in group) slow = Mathf.Min(slow, u.TravelSpeed);
        Vector3 from = UnitPos(group[0]);
        float duration = TravelTime(Vector3.Distance(from, worldPos), slow);

        if (!CanReach(group, worldPos, out string reason))
        {
            foreach (var u in group) { if (u.orders.Count > 0) u.orders.RemoveAt(0); u.status = UnitStatus.Idle; }
            NotificationManager.Instance?.Push("Out of range", reason, null, NotifKind.Danger);
            OnUnitsChanged?.Invoke();
            return;
        }

        FleetFormation.Assign(group);

        foreach (var u in group)
        {
            // Its own position, not the lead ship's — see the note in IssueMove's departure.
            Vector3 origin = UnitPos(u);

            if (u.location != null && u.location.units != null) u.location.units.Remove(u);
            u.location = null;
            u.inSpace = false;
            u.travelTarget = null;   // no body -> pure space move
            u.status = UnitStatus.Traveling;
            u.travelFrom = origin;
            u.travelTo = worldPos;
            u.travelElapsed = 0f;
            u.travelDuration = duration;
            u.missionTimer = 0f;
        }
        OnUnitsChanged?.Invoke();
    }

    /// Starts every ship of `group` whose trip leaves its system (FtlTravel.Begin, else a sublight crossing
    /// timed by FtlTravel.SublightDays) and returns the ships that stay inside the system (the same list
    /// when there are none to send).
    List<Unit> SendFar(List<Unit> group, CelestialBody target, Vector3 dest, StarSystemData toSystem)
    {
        List<Unit> stay = null;
        for (int gi = 0; gi < group.Count; gi++)
        {
            var fu = group[gi];
            bool far = fu != null && FtlTravel.IsInterstellar(fu, toSystem);
            if (!far) { if (stay != null) stay.Add(fu); continue; }
            if (stay == null) { stay = new List<Unit>(group.Count); for (int k = 0; k < gi; k++) stay.Add(group[k]); }
            if (FtlTravel.Begin(this, fu, target, dest)) continue;
            SendSublight(fu, target, dest);
        }
        return stay ?? group;
    }

    /// One ship's sublight crossing between the stars (aimed where a moving body will be).
    void SendSublight(Unit u, CelestialBody target, Vector3 dest)
    {
        Vector3 origin = UnitPos(u);
        float sp = u.TravelSpeed;
        Vector3 aim = dest;
        float days = FtlTravel.SublightDays(sp, origin, aim);
        var orbit = target != null && target.visualObject != null ? target.visualObject.GetComponent<OrbitController>() : null;
        if (orbit != null)
            for (int i = 0; i < 4; i++) { aim = orbit.PredictWorldPosition(days); days = FtlTravel.SublightDays(sp, origin, aim); }
        FtlTravel.Clear(u);
        if (u.location != null && u.location.units != null) u.location.units.Remove(u);
        u.location = null;
        u.inSpace = false;
        u.status = UnitStatus.Traveling;
        u.travelTarget = target;
        u.travelFrom = origin;
        u.travelTo = aim;
        u.travelElapsed = 0f;
        u.travelDuration = days;
        u.missionTimer = 0f;
    }

    // ---- Travel range ----
    // A ship's reach in world units, scaled by empire drive/relay upgrades. 0 base range = unlimited
    // (probes). Early game this keeps most ships inside their home system; better drives and relays
    // extend it until colony/research ships — and eventually stations — can cross to other systems.
    public float EffectiveRange(Unit u)
        => (u == null || u.Info.range <= 0) ? float.MaxValue : u.Info.range * Mathf.Max(0.1f, ShipUpgrades.RangeMult);

    // A fleet is limited by its SHORTEST-ranged ship.
    public float GroupRange(List<Unit> group)
    {
        float r = float.MaxValue;
        if (group != null) foreach (var u in group) r = Mathf.Min(r, EffectiveRange(u));
        return r;
    }

    public bool CanReach(List<Unit> group, Vector3 targetPos, out string reason)
        => CanReachCore(group, targetPos, true, out reason, out _);

    /// The same answer, and whether it was FTL that said no (a system-bound ship asked to jump).
    public bool CanReach(List<Unit> group, Vector3 targetPos, out string reason, out bool noFtl)
        => CanReachCore(group, targetPos, true, out reason, out noFtl);

    /// For per-frame previews: builds no reason string.
    public bool CanReachQuiet(List<Unit> group, Vector3 targetPos)
        => CanReachCore(group, targetPos, false, out _, out _);

    // 2026-12-10 FTL: a move that leaves the system is never out of reach — a ship without a usable FTL
    // method crosses at sublight (FtlTravel). Range only limits moves inside a system.
    bool CanReachCore(List<Unit> group, Vector3 targetPos, bool explain, out string reason, out bool noFtl)
    {
        reason = null; noFtl = false;
        if (group == null || group.Count == 0) return true;
        var toSys = ShipRoster.SystemAt(targetPos);
        for (int i = 0; i < group.Count; i++)
            if (group[i] != null && FtlTravel.IsInterstellar(group[i], toSys)) return true;
        float dist = Vector3.Distance(UnitPos(group[0]), targetPos);
        float range = GroupRange(group);
        if (range >= float.MaxValue) return true;              // all-unlimited (e.g. probes)
        if (dist > range)
        {
            if (explain) reason = $"{dist:F0} units away · fleet range {range:F0}. Upgrade drives or build a relay to reach it.";
            return false;
        }
        return true;
    }

    public bool CanReachBody(List<Unit> group, CelestialBody body, out string reason)
    {
        reason = null;
        return body == null || CanReach(group, WorldPos(body), out reason);
    }

    // ---- Simulation ----
    const float ProbePulsePeriod = 2.5f;   // seconds between probe sensor pulses
    const float ProbeLifetime = 90f;       // a probe eventually loses power / signal

    static readonly PerfSection PerfUpdate = PerfProbe.Section("UnitManager.Update");   // PerfOverlay / Unity Profiler
    void Update()
    {
        using var perf = PerfUpdate.Measure();
        float dt = Time.deltaTime;   // scaled by game speed
        if (dt <= 0f) return;

        AdvanceBuild(dt);

        bool changed = false;

        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            u.serviceTime += dt;   // record only; XP now comes from completing tasks, not idling

            switch (u.status)
            {
                case UnitStatus.Traveling: changed |= Travel(u, dt); break;
                case UnitStatus.Exploring: Explore(u, dt); break;
                case UnitStatus.Researching: Research(u, dt); break;
                case UnitStatus.Colonizing: changed |= Colonize(u, dt); break;
                case UnitStatus.Idle:
                    if (!u.queuePaused && u.orders.Count > 0) StartNext(u);
                    break;
            }
        }

        if (changed) OnUnitsChanged?.Invoke();
    }

    // ---- Order queue (interruptible + queueable) ----
    // Issue a move; queue=false interrupts and replaces, queue=true appends to the end.
    public void IssueMove(List<Unit> group, CelestialBody target, bool queue)
        => Issue(group, () => new ShipOrder { kind = OrderKind.Move, target = target }, queue);

    public void IssueMovePoint(List<Unit> group, Vector3 pt, bool queue)
        => IssueMovePoint(group, pt, queue, false);

    /// `dock` — see ShipOrder.dock. Only the player's own "move here" passes true.
    public void IssueMovePoint(List<Unit> group, Vector3 pt, bool queue, bool dock)
        => Issue(group, () => new ShipOrder { kind = OrderKind.Move, isPoint = true, point = pt, dock = dock }, queue);

    public void IssueAction(List<Unit> group, OrderKind kind, CelestialBody target, bool queue)
        => Issue(group, () => new ShipOrder { kind = kind, target = target }, queue);

    /// A move by a method the player picked (FleetMovementController / SendToWindow menus): ships that can't
    /// use it stay put (FtlTravel.SplitFor says why). Sublight is always possible.
    public void IssueMoveVia(List<Unit> group, CelestialBody target, FtlMethod method)
        => Issue(group, () => new ShipOrder { kind = OrderKind.Move, target = target }, false, (int)method);

    public void IssueMovePointVia(List<Unit> group, Vector3 pt, bool dock, FtlMethod method)
        => Issue(group, () => new ShipOrder { kind = OrderKind.Move, isPoint = true, point = pt, dock = dock }, false, (int)method);

    void Issue(List<Unit> group, System.Func<ShipOrder> make, bool queue) => Issue(group, make, queue, -1);

    void Issue(List<Unit> group, System.Func<ShipOrder> make, bool queue, int ftlRequest)
    {
        if (group == null) return;

        // FTL (2026-12-10, FtlTravel): a fresh order that leaves the system is stamped with HOW the group
        // crosses — the method the player picked (ships that can't use it stay put), else the fastest one
        // every ship can use, so the fleet travels together — and the longest charge among them, so it
        // jumps / enters warp together. A queued order is decided when it starts (the ship may be elsewhere).
        int stampFtl = -1; float stampCharge = 0f;
        if (!queue)
        {
            var probeOrder = make();
            if (probeOrder != null && (probeOrder.isPoint || probeOrder.target != null))
            {
                Vector3 toPos = probeOrder.isPoint ? probeOrder.point : WorldPos(probeOrder.target);
                var toSys = probeOrder.isPoint ? ShipRoster.SystemAt(probeOrder.point) : Ionization.SystemOfBody(probeOrder.target);
                bool anyFar = false;
                for (int i = 0; i < group.Count; i++) if (group[i] != null && FtlTravel.IsInterstellar(group[i], toSys)) { anyFar = true; break; }
                if (anyFar)
                {
                    FtlMethod how;
                    if (ftlRequest >= 0) { how = (FtlMethod)ftlRequest; group = FtlTravel.SplitFor(group, how, toPos); stampFtl = ftlRequest; }
                    else { how = FtlTravel.AutoMethod(group, toPos, out _); if (how != FtlMethod.Sublight) stampFtl = (int)how; }
                    if (stampFtl > 0) stampCharge = FtlTravel.GroupCharge(group, how, toPos);
                }
            }
        }

        // Any explicit order releases a hold-position. Here rather than at every button that could
        // issue one: a player who has just told a ship where to go has unambiguously changed their
        // mind about it staying put, and making them clear the hold first would be a modal state
        // nobody asked for. See CombatOrders.ReleaseHold.
        CombatOrders.ReleaseHold(group);

        foreach (var u in group)
        {
            if (u == null) continue;
            var made = make();
            if (made != null) { made.ftl = stampFtl; made.ftlCharge = stampCharge; }
            // In warp or inside a hyperlane the course can't change: the new orders wait for the drop-out.
            if (!queue && FtlTravel.Committed(u))
            {
                u.orders.Clear();
                u.orders.Add(made);
                u.queuePaused = false;
                FtlTravel.MarkDropOut(u);
                continue;
            }
            if (!queue) { u.orders.Clear(); StopActivity(u); }
            u.orders.Add(made);
            u.queuePaused = false;
            if (u.status == UnitStatus.Idle) StartNext(u);
        }
        OnUnitsChanged?.Invoke();
    }

    // Fully stop a ship: clears the queue and any active travel/action.
    public void StopAll(Unit u)
    {
        if (u == null) return;
        u.orders.Clear();
        StopActivity(u);
        u.queuePaused = false;
        OnUnitsChanged?.Invoke();
    }

    // Pause/resume the queue (an in-progress action is suspended, keeping its progress).
    public void SetPaused(Unit u, bool paused)
    {
        if (u == null) return;
        u.queuePaused = paused;
        if (paused)
        {
            // Suspend an active action (survey/research/colonize) but keep progress; travel continues.
            if (u.status == UnitStatus.Exploring || u.status == UnitStatus.Researching || u.status == UnitStatus.Colonizing)
                u.status = UnitStatus.Idle;
        }
        else if (u.status == UnitStatus.Idle) StartNext(u);
        OnUnitsChanged?.Invoke();
    }

    // Remove a specific order from the queue (index 0 = the active one).
    public void RemoveOrder(Unit u, int index)
    {
        if (u == null || index < 0 || index >= u.orders.Count) return;
        if (index == 0) { SkipCurrent(u); return; }
        u.orders.RemoveAt(index);
        OnUnitsChanged?.Invoke();
    }

    // Halt just the current order (skip to the next queued one).
    public void SkipCurrent(Unit u)
    {
        if (u == null) return;
        StopActivity(u);
        if (u.orders.Count > 0) u.orders.RemoveAt(0);
        if (!u.queuePaused) StartNext(u);
        OnUnitsChanged?.Invoke();
    }

    // Stop travel/action without touching the queue; parks mid-transit ships in space.
    void StopActivity(Unit u)
    {
        if (u.status == UnitStatus.Traveling && u.location == null)
        {
            u.parkPosition = FtlTravel.TravelPoint(u, u.TravelProgress);
            u.inSpace = true;
            if (u.ftlPhase == FtlTravel.PhaseTransit)
            {
                FtlVisuals.Flash(u.parkPosition, FtlVisuals.WarpColour, u);   // dropped out
                SpaceFx.Jump((FtlMethod)u.ftlMode, u.parkPosition, u.travelTo - u.travelFrom, true, u);   // 2026-12-18 (A5)
            }
        }
        FtlTravel.Clear(u);   // a charge, warp or lane trip ends here (Stop All = "drop out of warp")
        Hyperlanes.CancelScan(u);
        u.travelTarget = null;
        if (u.status != UnitStatus.Idle) u.status = UnitStatus.Idle;
    }

    // Begin the front order (travelling first if we're not there yet).
    void StartNext(Unit u)
    {
        if (u.queuePaused || u.orders.Count == 0) { u.status = UnitStatus.Idle; return; }
        var o = u.orders[0];

        if (o.isPoint)
        {
            if (u.status != UnitStatus.Traveling) SendUnitsToPoint(new List<Unit> { u }, o.point);
            return;
        }
        if (o.target == null) { u.orders.RemoveAt(0); StartNext(u); return; }
        if (u.location != o.target)
        {
            if (u.status != UnitStatus.Traveling) SendUnits(new List<Unit> { u }, o.target);
            return;
        }
        BeginAction(u, o);
    }

    void BeginAction(Unit u, ShipOrder o)
    {
        var b = u.location;
        switch (o.kind)
        {
            case OrderKind.Move:
                u.orders.RemoveAt(0);
                if (u.orders.Count > 0) StartNext(u);
                else AutoAct(u, b);   // sensible default on arrival
                break;
            case OrderKind.Survey:
                if (b != null && u.Info.canExplore && !b.Surveyed) u.status = UnitStatus.Exploring;
                else FinishAction(u, OrderKind.Survey, b);
                break;
            case OrderKind.Research:
                // Declared up front: when b is null the && short-circuits, CanDeepSurvey never runs, and
                // the else branch below would read an unassigned out variable (CS0165).
                string whyNot = null;
                if (b != null && Survey.CanDeepSurvey(b, u, out whyNot))
                {
                    if (!b.Surveyed)
                    {
                        // MAP IT FIRST, THEN READ IT. Every research hull can survey, so a deep-survey order
                        // on an unmapped world used to be refused at the door ("must be surveyed first") by a
                        // ship perfectly able to do the mapping itself. Now it runs level 1 with the Research
                        // order still at the front of its queue: Explore's completion pops only a SURVEY
                        // order, the ship goes idle, StartNext comes straight back here, and this time the
                        // world is surveyed.
                        u.status = UnitStatus.Exploring;
                        break;
                    }
                    // Fresh clock per world. researchTimer is only zeroed on COMPLETION, so a ship
                    // pulled off a half-finished deep survey used to arrive at the next world already
                    // 60% done. (b.researchProgress is NOT zeroed any more: it mirrors the WORLD's
                    // deepProgress, and zeroing it flashed every readout to 0% for a frame.)
                    u.researchTimer = 0f;
                    u.status = UnitStatus.Researching;
                }
                else
                {
                    if (b != null && whyNot != null && b.deepProgress < 1f)
                        NotificationManager.Instance?.Push($"{u.name} can't start a Deep Survey",
                            $"{b.name}: {whyNot}.", null, NotifKind.Info);
                    FinishAction(u, OrderKind.Research, b);
                }
                break;
            case OrderKind.Colonize:
                if (b != null && u.Info.canColonize && Claim.ColonyShipMayTarget(b, u))
                {
                    // Re-settling one of the player's own empty worlds: FoundColony left claimProgress at the
                    // world's development, so start the landing countdown from zero like any other world.
                    if (b.owner == FactionManager.Player) b.claimProgress = 0f;
                    u.status = UnitStatus.Colonizing; b.claimingFaction = FactionManager.Player;
                }
                else FinishAction(u, OrderKind.Colonize, b);
                break;
            case OrderKind.Terraform:
                // A terraformer starts the project then idles here — staying present keeps it running
                // and doubles its pace (see ColonyManager.TickTerraform).
                if (b != null && u.Info.canTerraform)
                {
                    if (!b.terraforming && ColonyManager.Instance != null && !ColonyManager.Instance.ToggleTerraform(b))
                    { /* couldn't start (already at ceiling / not terraformable) — message already shown */ }
                    else
                        NotificationManager.Instance?.Push($"{u.name} is terraforming {b.name}",
                            "The terraformer will keep the project running (and twice as fast) while it stays here.", FlyTo(b), NotifKind.Info);
                }
                FinishAction(u, OrderKind.Terraform, b);
                break;
        }
    }

    // Default behaviour when a ship simply arrives (a plain Move): colonize > survey > research.
    void AutoAct(Unit u, CelestialBody b)
    {
        if (b == null) { u.status = UnitStatus.Idle; return; }
        if (u.Info.canColonize && b.owner != FactionManager.Player)
        { u.status = UnitStatus.Colonizing; b.claimingFaction = FactionManager.Player; }
        else if (u.Info.canExplore && !b.Surveyed) u.status = UnitStatus.Exploring;
        // Only while there is something left to read: a fully studied world used to put the ship into
        // Researching for one frame and straight back out, which flickered its task line.
        else if (u.Info.canResearch && b.Surveyed && b.deepProgress < 1f)
        { u.researchTimer = 0f; u.status = UnitStatus.Researching; }
        else u.status = UnitStatus.Idle;
    }

    // Pop the active order if it matches (so auto actions, which aren't a queued order, don't pop).
    void FinishAction(Unit u, OrderKind kind, CelestialBody b)
    {
        if (u.orders.Count > 0 && u.orders[0].kind == kind && u.orders[0].target == b)
            u.orders.RemoveAt(0);
        u.status = UnitStatus.Idle;
    }

    // Fly the camera to a body and lock onto it (used by completion notifications).
    System.Action FlyTo(CelestialBody b) => () =>
    {
        if (b != null && b.visualObject != null)
            CameraController.Instance?.FocusAndZoom(b.visualObject.transform, b.surfaceSize, true);
        PlanetUI.Instance?.Show(b);
    };

    // A launched probe pulses on a fixed cadence: it reveals every object within its sensor range and
    // relays a report home. It runs on starlight (no fuel) but eventually loses power and goes dark.
    void ProbeScan(Unit u, float dt)
    {
        u.missionTimer += dt;
        if (u.serviceTime > ProbeLifetime) { ProbeLoseSignal(u, "drifted beyond contact range"); return; }
        if (u.missionTimer < ProbePulsePeriod) return;
        u.missionTimer = 0f;

        Vector3 pos = UnitPos(u);
        float vis = u.Info.visionRange;
        int found = 0; string firstName = null;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.visited) continue;
            if (Vector3.Distance(pos, WorldPos(b)) <= vis)
            {
                b.visited = true; u.worldsExplored++; found++;
                if (firstName == null) firstName = b.name;
            }
        }
        if (found > 0)
        {
            SimpleAudio.Instance?.PlayNotify(NotifKind.Discovery);
            string msg = found == 1 ? $"detected {firstName}" : $"detected {firstName} and {found - 1} more object(s)";
            NotificationManager.Instance?.Push($"Probe pulse — {u.name}", $"Sensors {msg}. Data relayed home.", null, NotifKind.Discovery);
        }
    }

    void ProbeLoseSignal(Unit u, string why)
    {
        int seen = u.worldsExplored;
        u.status = UnitStatus.Idle;   // so Travel() stops processing this now-removed probe
        if (u.location != null && u.location.units != null) u.location.units.Remove(u);
        units.Remove(u);
        if (UnitSelection.IsSelected(u)) UnitSelection.Clear();
        SimpleAudio.Instance?.PlayNotify(NotifKind.Info);
        NotificationManager.Instance?.Push($"Signal lost — {u.name}",
            $"The probe {why} and went dark. It revealed {seen} object(s) before contact was lost.", null, NotifKind.Info);
        OnUnitsChanged?.Invoke();
    }

    bool Travel(Unit u, float dt)
    {
        if (u.Info.isProbe) { ProbeScan(u, dt); if (u.status != UnitStatus.Traveling) return true; }

        u.travelElapsed += dt;
        if (u.travelElapsed < u.travelDuration) return false;

        // A probe that reaches the end of its trajectory goes dark rather than "arriving".
        if (u.Info.isProbe) { ProbeLoseSignal(u, "reached the end of its trajectory"); return true; }

        // An FTL leg (FtlTravel): charge done -> jump / enter warp; lane legs; drop-out. LegArrive falls
        // through to the ordinary arrival below.
        if (u.ftlPhase != FtlTravel.PhaseNone)
        {
            int leg = FtlTravel.OnLegDone(this, u);
            if (leg == FtlTravel.LegContinue) return true;
            if (leg == FtlTravel.LegPark)
            {
                u.travelTarget = null;
                u.location = null;
                u.inSpace = true;
                u.parkPosition = u.travelTo;
                u.status = UnitStatus.Idle;
                if (!u.queuePaused) StartNext(u);
                return true;
            }
        }

        // Arrive.
        var dest = u.travelTarget;
        u.travelTarget = null;

        if (dest == null)
        {
            u.status = UnitStatus.Idle;
            bool dockHere = false;
            if (u.orders.Count > 0 && u.orders[0].isPoint) { dockHere = u.orders[0].dock; u.orders.RemoveAt(0); }

            // A point INSIDE A PLANET'S ORBITAL FIELD is that planet's orbit (ZoomField.cs): the ship
            // takes up station there and rides along with it, rather than holding a fixed point the
            // planet orbits away from. Only for the player's own "move here" (ShipOrder.dock) with
            // nothing else queued — AI patrol legs, escorts and standoffs keep their exact points, and a
            // waypoint on a longer route is a point in space.
            var host = dockHere && u.orders.Count == 0 && u.owner == FactionManager.Player
                ? ZoomFieldRules.HostAt(u.travelTo) : null;
            if (host != null)
            {
                u.location = host;
                u.inSpace = false;
                if (host.units == null) host.units = new List<Unit>();
                if (!host.units.Contains(u)) host.units.Add(u);
                NotificationManager.Instance?.Push($"{u.name} is in orbit of {host.name}",
                    $"{u.Info.name} · holding station in {host.name}'s orbital field.", FlyTo(host), NotifKind.Info);
                OnUnitsChanged?.Invoke();
                return true;
            }

            // Reached a point in empty space — hold position.
            u.location = null;
            u.inSpace = true;
            u.parkPosition = u.travelTo;
            NotificationManager.Instance?.Push($"{u.name} reached its destination", "Holding position in space.", null, NotifKind.Info);
            return true;
        }

        u.location = dest;
        u.inSpace = false;
        if (dest.units == null) dest.units = new List<Unit>();
        dest.units.Add(u);
        u.worldsExplored++;
        u.AddExperience(XpTravel);           // a little XP for completing a journey
        dest.visited = true;                 // arrival reveals the low-res mini map

        // Go idle; the order queue (or the class default via AutoAct) decides what to do here.
        u.status = UnitStatus.Idle;
        if (!u.queuePaused) StartNext(u);

        NotificationManager.Instance?.Push($"{u.name} arrived at {dest.name}",
            $"{u.Info.name} · {u.RankName}", FlyTo(dest), NotifKind.Info);
        return true;
    }

    // Survey: ONE order maps the whole world.
    //
    // It used to stop at a per-hull cap (surveyDepth) — a Scout reached 55% and the order popped itself,
    // so finishing a world meant clicking Survey two or three times. That reads as a broken button, not
    // as a ship limitation. Hull quality now buys SPEED instead (UnitInfo.surveyRate): a scout finishes
    // in a fraction of the time a colony ship takes, and both finish.
    //
    // This is the SURFACE pass — the map, the terrain, the mineral seams you can see from orbit, and the
    // points of interest: ruins, wrecks, anomalies, somebody else's settlements. What it cannot tell you
    // is what any of it MEANS. That takes a research ship on the ground — see DeepSurvey.
    //
    // Surveying only DISCOVERS ores (and collects a sample to carry); it never researches them. That
    // happens at a research ship, station or centre, and it costs research points.
    void Explore(Unit u, float dt)
    {
        var b = u.location;
        if (b == null) { u.status = UnitStatus.Idle; return; }
        if (b.Surveyed) { FinishAction(u, OrderKind.Survey, b); return; }   // already done

        // BAND SURVEY (Survey.cs): the ship sweeps its band of rows left to right across the whole map,
        // equator first, then outward. Band height comes from sensor tech, sweep time from the band's
        // tile count and the ship's scan rate (sensor size). Several ships split the bands.
        // explorationProgress is kept as the average of the rows, so everything that reads it is unaffected.
        float before = b.explorationProgress;
        Survey.AdvanceGround(b, u, dt);

        // Collect an ore SAMPLE at each survey milestone (discovered + carried; not researched here).
        if (Crossed(before, b.explorationProgress, 0.25f) || Crossed(before, b.explorationProgress, 0.5f) ||
            Crossed(before, b.explorationProgress, 0.75f) || Crossed(before, b.explorationProgress, 1f))
        {
            foreach (var ore in OreGenerator.OresOnBody(b))
            {
                if (!ResearchManager.IsDiscovered(ore)) { ResearchManager.Discover(ore); u.samples.Add((int)ore); u.AddExperience(XpSample); break; }
            }
        }

        if (b.explorationProgress >= 1f)
        {
            CompleteGround(u, b);
            return;
        }

        // NO hostile-world recall while a survey is running.
        //
        // There used to be one here: after HostileStaySeconds the ship was force-sent home. It quietly
        // undid the whole point of this rework — a large or very hostile world takes longer than the
        // timer, so the ship was yanked at ~56% and the player had to click Survey again, which is the
        // exact behaviour the per-pass cap was removed to eliminate. Worse, it called StopAll, so a
        // player who had queued five worlds lost all five orders, not just this one.
        //
        // Hostility already has its say: it divides the survey rate above, so a hostile world simply
        // takes longer to map. That is the same statement — "this is a nasty place to work" — expressed
        // as a cost rather than as a failure.
    }

    // THE DEEP SURVEY. Research ships only, and only on a world that has already been surveyed.
    //
    // The surface pass tells you a world HAS ruins. This is landing on them. It runs at roughly a third
    // the speed of a surface survey on purpose — it is the long, expensive, second look — and it pays
    // out accordingly: every ore on the world analysed rather than the handful the orbital pass sampled,
    // every point of interest excavated, precursor schematics recovered from the ruins, any Vael
    // fragment the world was hiding, and the Heat / Fertile / Weather indexes that make siting buildings
    // possible at all.
    //
    // ITS PACING LIVES IN Survey.cs (DeepSeconds / SweepSeconds): the hostility factor and the
    // EffectiveResearch / 24 crew curve, scaled by the ship's sensor size. Since 2026-12-10 it is ONE
    // band sweep over the world that reads every index at once; research ships on a world combine.

    void Research(Unit u, float dt)
    {
        var b = u.location;
        if (b == null || !u.Info.canResearch) { u.status = UnitStatus.Idle; return; }
        if (!b.Surveyed) { FinishAction(u, OrderKind.Research, b); return; }

        // ---- THE LEVEL-2 SURVEY ----
        //
        // One band sweep over the world (Survey.Reached), reading every index this world has as the line
        // passes. The same Empire Tech that speeds up mapping the ground speeds up reading it.
        //
        // `researchTimer` still runs alongside as the ship's OWN progress bar, because a research ship
        // arriving at a half-studied world should show how far ITS visit has got rather than inheriting
        // the world's total. `b.researchProgress` mirrors it for the inspector.
        if (b.deepProgress < 1f)
        {
            float before = b.deepProgress;
            float step = Survey.Fraction(b, u, dt, true);

            b.deepProgress = Mathf.Clamp01(b.deepProgress + step);
            u.researchTimer = Mathf.Clamp01(u.researchTimer + step);
            b.researchProgress = b.deepProgress;

            // (The per-index "Mineral index charted" reports went with the per-index sweeps: every index
            // is read in the one band sweep now, so CompleteDeep's single report says it all. The XP those
            // reports paid comes at the halfway mark instead.)
            if (before < 0.5f && b.deepProgress >= 0.5f) u.AddExperience(XpResearch);

            if (before < 1f && b.deepProgress >= 1f)
            {
                u.AddExperience(XpResearch);
                CompleteDeep(u, b);
                FinishAction(u, OrderKind.Research, b);
            }
            return;
        }

        // Nothing left to read.
        b.researchProgress = 1f;
        FinishAction(u, OrderKind.Research, b);
    }

    // ============================================================================================
    // THE TWO COMPLETIONS — one path each, whoever finishes the job
    //
    // A ship finishing a survey, a ship finishing a deep survey, and the Dev Mode "survey fully" control
    // all end here, so nothing can be half-unlocked by taking a different road: the rows are filled, the
    // progress is exactly 1, the research points are paid, the ruins are announced, the sites charted,
    // the ores entered in the Codex, the clue revealed and the Planet View refreshed — every time.
    // `u` may be null (the Dev control); everything ship-specific is skipped then.
    // ============================================================================================

    /// Level 1 is done on this world.
    public void CompleteGround(Unit u, CelestialBody b)
    {
        if (b == null) return;
        bool first = b.explorationProgress < 1f || u != null;   // a ship only gets here on the crossing frame

        var rows = Survey.Rows(b);
        for (int i = 0; i < rows.Length; i++) rows[i] = 1f;
        b.explorationProgress = 1f;
        b.visited = true;
        if (!first) { RevealBodyVisual(b); return; }

        // SURVEYS FEED RESEARCH. ResearchManager.AwardExploration existed and nothing called it, so a
        // mapped world was worth nothing to the labs. A world's survey data is now worth a grant of RP.
        ResearchManager.AwardExploration();
        if (u != null) u.AddExperience(XpSurvey);
        SimpleAudio.Instance?.PlayNotify(NotifKind.Research);

        // Pop the order first, so whether the ship carries straight on into a deep survey is known
        // before the report says what happens next.
        bool chained = false;
        if (u != null)
        {
            FinishAction(u, OrderKind.Survey, b);
            // A research hull with nothing else queued carries straight on to level 2 rather than idling
            // in orbit of a world it could be reading. (A queued Research order does the same through
            // StartNext; anything else queued goes first.)
            if (u.orders.Count == 0 && !u.queuePaused && Survey.CanDeepSurvey(b, u, out _))
            {
                u.researchTimer = 0f;
                u.status = UnitStatus.Researching;
                chained = true;
            }
        }

        int sites = b.pointsOfInterest != null ? b.pointsOfInterest.Count : 0;
        string found = sites > 0
            ? $" {sites} point(s) of interest on the surface — see the Survey tab."
            : " Nothing of note on the surface.";
        string deeper = chained
            ? $" {u.name} is starting the Deep Survey now: it reads every index overlay and charts the sites."
            : (u != null && u.Info.canResearch)
                ? " This ship can run a Deep Survey here next: it reads every index overlay and charts the sites."
                : " A research ship can run a Deep Survey here to read its index overlays and chart its sites.";
        string who = u != null ? u.name : "Dev Mode";
        NotificationManager.Instance?.Push($"{b.name} surveyed", $"Survey complete — map revealed. +{ResearchManager.PointsPerExploration} research points.",
            FlyTo(b), NotifKind.Research,
            detail: $"{who} finished surveying {b.name}. Its surface map and habitability are now known.{found}{deeper}" +
            (u != null && u.samples.Count > 0 ? $" {u.name} is carrying {u.samples.Count} ore sample(s) — take them to a world with a research centre to have them analysed." : ""));
        RevealBodyVisual(b);
        AncientLore.SurveyBody(b);   // announce any ancient ruins the surface pass turned up
        PlanetViewWindow.Instance?.RefreshIfShowing(b);
        OnUnitsChanged?.Invoke();
    }

    /// Level 2 is done on this world.
    public void CompleteDeep(Unit u, CelestialBody b)
    {
        if (b == null) return;
        if (b.explorationProgress < 1f) CompleteGround(null, b);
        b.deepProgress = 1f;
        b.researchProgress = 1f;
        // Reaching the end of the running order IS reaching the end of the old ladder; leaving
        // researchLevel behind would leave every reader of it describing a studied world as unstudied.
        b.researchLevel = CelestialBody.MaxResearchLevel;

        // Charts the sites, names the ores and pays the research points.
        DoDeepResearch(u, b);
        TechDiscovery.OnDeepSurvey(u, b);   // secret-tech clues (deep:<BodyType>, deep:scope)

        // The Vael fragment surfaces on the last thing a world has to give. A no-op on a world with no
        // fragment or one already recovered.
        AncientClues.Reveal(b);
    }

    /// DEV MODE: survey this world fully, now, through exactly the completions above. Inert outside
    /// Dev Mode. Returns false when there was nothing to do.
    public bool DevCompleteSurvey(CelestialBody b)
    {
        if (!GameMode.DevMode || b == null) return false;
        if (b.explorationProgress >= 1f && b.deepProgress >= 1f) return false;
        if (b.explorationProgress < 1f) CompleteGround(null, b);
        if (b.deepProgress < 1f) CompleteDeep(null, b);
        // Any ship still working the world has nothing left to do.
        if (b.units != null)
            foreach (var w in b.units)
                if (w != null && (w.status == UnitStatus.Exploring || w.status == UnitStatus.Researching))
                {
                    FinishAction(w, w.status == UnitStatus.Exploring ? OrderKind.Survey : OrderKind.Research, b);
                }
        PlanetViewWindow.Instance?.RefreshIfShowing(b);
        OnUnitsChanged?.Invoke();
        return true;
    }

    // A research ship finishing a deep survey of a world.
    //
    // IT RESEARCHES NOTHING AND EXCAVATES NOTHING. What it produces is OPPORTUNITIES: the sites it
    // charts become jobs the player can commission — each with a cost in research points, a duration
    // with a progress bar, and a payout in ore, technology or a precursor schematic (see
    // ResearchTaskManager). The ores it finds become entries in the codex that can then be researched
    // as paid projects.
    //
    // It used to do all of that work itself, for free, the moment it finished. That did not just make
    // exploring trivially rewarding — it made the entire timed-research system unreachable, because
    // resolving a site is exactly what removes the button offering to resolve it. The ship's job is to
    // find things and price them. Paying for them is the player's.
    public void DoDeepResearch(Unit researcher, CelestialBody b)
    {
        int studied = 0;

        // (The three-tier Deep Research ladder that used to be advanced here is gone: the level-2 survey
        // replaced it, every index is read by finishing the job, and Advance had become a no-op called
        // after researchLevel was already set to the maximum. See Survey.cs.)

        // ORES ARE DISCOVERED, NOT RESEARCHED.
        //
        // The ship's job is to find things and say what they are. Turning a discovered ore into a
        // researched one is a project you commission and pay for — it has a cost, a timer and a payout —
        // and doing it automatically here made every one of those projects resolve itself before the
        // player ever saw it offered.
        foreach (var ore in OreGenerator.OresOnBody(b))
            if (ResearchManager.Discover(ore)) studied++;

        // Every site is CHARTED, which is what turns it into a commissionable job. Nothing is dug.
        int opened = 0, ruins = 0;
        int quoted = 0;
        var reports = new System.Text.StringBuilder();

        if (b.pointsOfInterest != null)
            foreach (var poi in b.pointsOfInterest)
            {
                // Skip on `surveyed`, NOT on `explored`.
                //
                // POIGenerator marks SpecialResource and Settlement sites explored at generation — they
                // are not mysteries, you can see what they are. But a rich seam is still a DIG: its
                // IsResearchable clause asks whether its ore has been researched, not whether the site
                // has been visited. Skipping explored sites here would leave every ore deposit
                // permanently uncharted and so permanently un-diggable, quietly deleting the
                // special-resource excavation from the game.
                if (poi.surveyed) continue;

                poi.surveyed = true;          // now offerable in the Survey tab's site list
                if (!poi.IsResearchable) continue;   // context, not a job (settlements)
                opened++;
                quoted += poi.researchPointCost;
                if (poi.type == POIType.AncientRuins) ruins++;

                // What the ship could tell from the surface — enough to say what the site IS and what
                // studying it would take, not what it holds. Collected into ONE notification: five
                // popups in a frame is noise, not a discovery.
                string blurb = !string.IsNullOrEmpty(poi.description) ? poi.description : poi.title;
                reports.Append($"\n\n<b>{poi.title}</b>\n{blurb}\n" +
                               $"<color=#8FD0FF>Study: {poi.researchPointCost} research points, " +
                               $"~{GameCalendar.Duration(poi.researchDuration)}</color>");
            }

        // One closing report, so what the survey produced is legible as a list of things to now DO.
        SimpleAudio.Instance?.PlayNotify(NotifKind.Research);
        var summary = new System.Text.StringBuilder();
        summary.Append(studied > 0
            ? $"{studied} new ore(s) identified — research them from the Ore Codex. "
            : "No new ores here. ");
        if (opened > 0)
        {
            summary.Append($"{opened} site(s) charted and ready to study");
            if (ruins > 0) summary.Append($", {ruins} of them ancient ruins");
            summary.Append($" — {quoted} research points to work through them all. Commission them from " +
                           "the Survey tab's site list. ");
        }
        int indexes = Survey.PresentCount(b);
        summary.Append($"All {indexes} of this world's index overlays are charted. ");
        int rp = ResearchManager.AwardDeepSurvey(indexes);
        summary.Append($"+{rp} research points from the data.");

        NotificationManager.Instance?.Push($"Deep survey complete at {b.name}", summary.ToString(),
                                           FlyTo(b), NotifKind.Research,
                                           detail: summary.ToString() + reports.ToString());
        PlanetViewWindow.Instance?.RefreshIfShowing(b);
    }

    // What resolving a point of interest is worth. Ancient ruins are the prize — they're what open the
    // precursor tech tree — while a settlement is mostly context and a special-resource site pays out
    // in the ore itself rather than in points.
    public static int POIReward(PointOfInterest poi)
    {
        switch (poi.type)
        {
            case POIType.AncientRuins: return 60;
            case POIType.Mystery: return 45;
            case POIType.SpecialResource: return 20;
            case POIType.Settlement: return 30;
            default: return 15;
        }
    }

    void RevealBodyVisual(CelestialBody b)
    {
        if (b == null || b.visualObject == null) return;
        var fog = b.visualObject.GetComponent<BodyFog>();
        if (fog != null) Destroy(fog);
        PlanetAppearance.Apply(b, b.visualObject);
    }

    // A colony ship founds a city on a habitable-enough, unowned world, then is CONSUMED (it becomes
    // the city). If the world isn't habitable enough it says so and stops — terraform it first.
    bool Colonize(Unit u, float dt)
    {
        var b = u.location;
        if (b == null || !u.Info.canColonize || !Claim.ColonyShipMayTarget(b, u))
        { FinishAction(u, OrderKind.Colonize, b); return false; }

        if (b.habitability < ColonizeMinHabitability)
        {
            NotificationManager.Instance?.Push($"Can't colonize {b.name}",
                $"Habitability {b.habitability:F0}% is below the {ColonizeMinHabitability:F0}% needed. " +
                (Colony.CanReachLivable(b) ? "Terraform it first." : "This world can't be made livable for your species."),
                FlyTo(b), NotifKind.Danger);
            FinishAction(u, OrderKind.Colonize, b);
            return false;
        }

        // Founding takes a little time (bigger worlds take longer) and shows a loading bar.
        b.claimingFaction = FactionManager.Player;
        b.claimProgress = Mathf.Clamp01(b.claimProgress + (1f / (8f + b.surfaceSize * 1.2f)) * dt);
        // The order ends here. It used to end on the next tick because the world was now the player's;
        // since an owned EMPTY world is a valid target too (Claim.ColonyShipMayTarget), a ship left in
        // Colonizing could found it again once another landing replaced this one.
        if (b.claimProgress >= 1f) { FoundColony(u, b); FinishAction(u, OrderKind.Colonize, b); return true; }
        return false;
    }

    // ============================================================================================
    // THE SHIP HAS ARRIVED — NOW THE PLAYER PICKS THE SPOT
    //
    // This used to be the whole of founding a colony: it set the flag, made the population, and dropped
    // the grounded hull on whatever tile FindSpot happened to return. The world's first and most
    // permanent structure was sited by a function whose only rule is "the first place it fits".
    //
    // It is now split in two. This half establishes the CLAIM — the world is yours, revealed, no longer
    // being claimed — and then hands off to ColonyLanding, which opens the surface in Build Mode with the
    // colony ship on the cursor. FinishColonyLanding below is the other half, and it does not run until
    // the player has chosen where the ship comes down.
    //
    // NOTHING HERE MAKES THE WORLD SETTLED. `settled` is what says people live on a world, and until the
    // hull is on the ground nobody does. Keeping it false until then is what makes the ship abandonable:
    // close the window and you have a claimed, empty world and a colony ship still in orbit, which is
    // exactly the state you were in a moment ago.
    // ============================================================================================
    void FoundColony(Unit u, CelestialBody b)
    {
        b.owner = FactionManager.Player;
        b.claimingFaction = null;
        b.visited = true;
        // Owning fully reveals it — through the real completion, so a world settled before anyone mapped
        // it still pays its survey RP and announces its ruins rather than silently skipping both.
        if (b.explorationProgress < 1f) CompleteGround(null, b);
        b.claimProgress = Colony.ClaimProgress(b);
        u.AddExperience(XpColonize);

        RevealBodyVisual(b);
        RefreshOwnerRing(b);
        OnUnitsChanged?.Invoke();

        // Hand the landing to the player. The ship stays in orbit and stays selectable until the site is
        // chosen — see ColonyLanding.
        ColonyLanding.Begin(b, u);

        SimpleAudio.Instance?.PlayNotify(NotifKind.Victory);
        NotificationManager.Instance?.Push($"{b.name} is yours — choose a landing site",
            "The colony ship is in orbit and waiting. Open the surface and place it where you want the " +
            "colony to grow: everything you build on this world will spread out from that spot.",
            () => PlanetViewWindow.Instance?.ShowFor(b, PlanetViewWindow.Tab.Build), NotifKind.Victory);

        PlanetViewWindow.Instance?.ShowFor(b, PlanetViewWindow.Tab.Build);

        // A world with no lake or coast anywhere cannot take a city for a species that drinks
        // (WaterSupply): say so now, rather than leave the player hunting for a site that does not exist.
        // The claim stands — the world is an outpost — and Escape returns the ship to orbit.
        if (WaterSupply.SeatRuleApplies(b) && !WaterSupply.AnySeatSite(b))
            NotificationManager.Instance?.Push($"No water on {b.name}",
                WaterSupply.SeatRefusal(b) + ". Press Escape to keep the colony ship in orbit and settle a wetter world.",
                null, NotifKind.Danger);
    }

    /// The other half: the player chose a tile and the grounded hull is standing on it.
    ///
    /// Called only by ColonyLanding.Complete, which is called only when a ColonyShipBase is successfully
    /// placed. Everything that makes a world a COLONY rather than merely a claim lives here.
    public void FinishColonyLanding(CelestialBody b, Unit ship)
    {
        if (b == null) return;

        b.owner = FactionManager.Player;
        b.settled = true;               // people live here now — see Claim.cs
        b.cities = 1;
        // A beachhead, not a city: the colony ship's complement, scaled by how the species breeds.
        b.population = Population.ColonyStart(b, SpeciesManager.Current);
        if (!b.buildings.Contains((int)BuildingType.City)) b.buildings.Add((int)BuildingType.City);
        b.claimProgress = Colony.ClaimProgress(b);

        // Consume the colony ship — it IS the building now.
        if (ship != null)
        {
            if (b.units != null) b.units.Remove(ship);
            units.Remove(ship);
            if (UnitSelection.IsSelected(ship)) UnitSelection.Clear();
        }

        SimpleAudio.Instance?.PlayNotify(NotifKind.Victory);
        NotificationManager.Instance?.Push($"Colony founded on {b.name}!",
            $"{FactionManager.Player.name} settled {b.name}. The colony ship is now the world's seat of " +
            "government — upgrade it to a Planet Capitol when you can afford one.",
            FlyTo(b), NotifKind.Victory);
        RefreshOwnerRing(b);
        OnUnitsChanged?.Invoke();
        PlanetViewWindow.Instance?.RefreshIfShowing(b);
    }

    void RefreshOwnerRing(CelestialBody b)
    {
        if (b.visualObject == null) return;
        var oc = b.visualObject.GetComponent<OrbitController>();
        if (oc != null) oc.SetOwnerHighlight(FactionManager.OwnerColor(b.owner), true, Claim.IsMine(b));
    }

    static bool Crossed(float before, float after, float t) => before < t && after >= t;

    // ---- Save/load ----
    // Serialize every ship and deployed station to plain DTOs. A unit in transit is stored parked at its
    // current world position; on load it resumes any queued orders.
    public List<UnitDTO> ExportUnitDTOs()
    {
        var list = new List<UnitDTO>();
        foreach (var u in units)
        {
            var d = new UnitDTO
            {
                id = u.id,
                type = (int)u.type,
                isPlayer = u.owner == FactionManager.Player,
                ownerId = u.owner != null ? u.owner.id : -1,
                locationId = u.location != null ? u.location.id : -1, locationSys1 = SysKey(u.location),
                travelTargetSys1 = SysKey(u.travelTarget),
                experience = u.experience,
                hp = u.hp,                       // -1 if this ship has never been touched; see Unit.Health
                worldsExplored = u.worldsExplored,
                serviceTime = u.serviceTime,
                queuePaused = u.queuePaused,

                // The ship's own record and whatever it is in the middle of. All of this used to be
                // dropped, so every fleet loaded idle at its destination with its timers cleared and
                // its name rebuilt from its class and id.
                name = u.name,
                battles = u.battles,
                researchContributed = u.researchContributed,
                status = (int)u.status,
                travelTargetId = u.travelTarget != null ? u.travelTarget.id : -1,
                travelElapsed = u.travelElapsed,
                travelDuration = u.travelDuration,
                fromX = u.travelFrom.x, fromY = u.travelFrom.y, fromZ = u.travelFrom.z,
                toX = u.travelTo.x, toY = u.travelTo.y, toZ = u.travelTo.z,
                missionTimer = u.missionTimer,
                researchTimer = u.researchTimer,
                designName = u.designName ?? "", designWeapons = u.designWeapons ?? "", designLayout = u.designLayout ?? "",
                devSpawned = u.devSpawned,
                crewUsed = u.crewSupplyUsed, combatUsed = u.combatSupplyUsed,   // 2026-12-18 fleet supply
                stance = (int)u.stance, battlePrompt = (int)u.battlePrompt, battlePromptSize = u.battlePromptSize,   // 2026-12-18 fleet behaviour
                designHealth = u.designHealth, designArmor = u.designArmor, designAttack = u.designAttack,
                designSpeed = u.designSpeed, designSensor = u.designSensor, designShield = u.designShield,
                ftl = u.ftlGrandfathered ? 1 : 0,
                ftlMode = u.ftlMode, ftlPhase = u.ftlPhase,
                ftlDestX = u.ftlDest.x, ftlDestY = u.ftlDest.y, ftlDestZ = u.ftlDest.z,
                ftlRoute = new List<int>(u.ftlRoute), ftlFromSys = u.ftlFromSys, ftlDropOut = u.ftlDropOut
            };
            if (u.location == null) { var p = UnitPos(u); d.inSpace = true; d.px = p.x; d.py = p.y; d.pz = p.z; }
            foreach (var s in u.samples) d.samples.Add(s);
            foreach (var o in u.orders)
                d.orders.Add(new OrderDTO { kind = (int)o.kind, targetId = o.target != null ? o.target.id : -1, targetSys1 = SysKey(o.target), isPoint = o.isPoint, px = o.point.x, py = o.point.y, pz = o.point.z, dock = o.dock, ftl = o.ftl, ftlCharge = o.ftlCharge });
            list.Add(d);
        }
        return list;
    }

    // Serialize the build queue: which hulls are on the stocks, how far along, what they cost and
    // whether they're paused. Order matters — it's the power-allocation order.
    public List<BuildOrderDTO> ExportBuildQueue()
    {
        var list = new List<BuildOrderDTO>();
        foreach (var o in buildQueue)
            list.Add(new BuildOrderDTO
            {
                id = o.id, type = (int)o.type, elapsed = o.elapsed, duration = o.duration,
                paused = o.paused, metalPaid = o.metalPaid, energyPaid = o.energyPaid,
                squadron = o.squadron, yardBodyId = o.yardBodyId, hasYard = o.yardBodyId >= 0, yardSys1 = o.yardSys1,
                design = o.design ?? "", designWeapons = o.designWeapons ?? "", designLayout = o.designLayout ?? "", power = o.powerOverride, isRefit = o.isRefit, refitUnitId = o.refitUnitId,
                designHealth = o.designHealth, designArmor = o.designArmor, designAttack = o.designAttack,
                designSpeed = o.designSpeed, designSensor = o.designSensor, designShield = o.designShield
            });
        return list;
    }

    public void ImportBuildQueue(List<BuildOrderDTO> dtos)
    {
        buildQueue.Clear();
        // The per-order destinations come back from the save; the yard's CURRENT setting does not, and
        // is deliberately not saved. It is a "what am I doing right now" control, and a player loading
        // a game from three sessions ago would not remember setting it.
        reinforceSquadron = 0;
        nextOrderId = 1;
        if (dtos != null)
            foreach (var d in dtos)
                buildQueue.Add(new BuildOrder
                {
                    id = Mathf.Max(0, d.id), type = (UnitType)d.type, elapsed = d.elapsed, duration = d.duration,
                    paused = d.paused, metalPaid = d.metalPaid, energyPaid = d.energyPaid,
                    squadron = d.squadron, yardBodyId = d.hasYard ? d.yardBodyId : -1, yardSys1 = d.hasYard ? d.yardSys1 : 0,
                    design = d.design ?? "", designWeapons = d.designWeapons ?? "", designLayout = d.designLayout ?? "", powerOverride = d.power, isRefit = d.isRefit, refitUnitId = d.isRefit ? d.refitUnitId : -1,
                    designHealth = d.designHealth, designArmor = d.designArmor, designAttack = d.designAttack,
                    designSpeed = d.designSpeed, designSensor = d.designSensor, designShield = d.designShield
                });
        // 2026-12-19 co-op: order ids are saved (BuildOrderDTO.id) so a command naming one survives a load.
        foreach (var o in buildQueue) nextOrderId = Mathf.Max(nextOrderId, o.id + 1);
        foreach (var o in buildQueue) if (o.id <= 0) o.id = nextOrderId++;   // an older save's orders
        // 2026-12-09 squadron split: a Fighter + Strike design still on the stocks rolls out as a Bomber (see
        // ImportUnitDTOs). Refits keep the ship's own class.
        foreach (var o in buildQueue)
            if (!o.isRefit && o.type == UnitType.Fighter && !string.IsNullOrEmpty(o.designLayout))
            {
                var od = ShipDesign.FromLayout(o.designLayout, o.design);
                if (od != null && od.hull == "Bomber") o.type = UnitType.Bomber;
            }
        Schedule();
        OnBuildChanged?.Invoke();
    }

    // Rebuild the fleet from DTOs, resolving body references by id. Does NOT touch ShipUpgrades range
    // factors (those are restored by EmpireTech/TechManager before this runs).
    // ---- Body references across systems (2026-12-09) ----
    // Body ids restart at 0 in every star system, so a ship saved "at body 3" used to load at body 3 of
    // whichever system the loader's id map happened to hold last — rival garrisons reappeared in your
    // home system. References are now saved with the system's index (+1, so an older save's 0 = unknown).
    public static int SysKey(CelestialBody b)
    {
        var g = SystemContext.Galaxy;
        if (b == null || g == null) return 0;
        var sys = b.system ?? SystemPresence.SystemOf(b);
        return sys != null ? g.systems.IndexOf(sys) + 1 : 0;
    }

    static bool IsBody(CelestialBody b, int id, int sys1)
        => b != null && b.id == id && (sys1 <= 0 || SysKey(b) == sys1);

    static CelestialBody Resolve(int sys1, int id, Dictionary<int, CelestialBody> byId)
    {
        if (id < 0) return null;
        var g = SystemContext.Galaxy;
        if (sys1 > 0 && g != null && sys1 - 1 < g.systems.Count && g.systems[sys1 - 1] != null)
        {
            foreach (var b in g.systems[sys1 - 1].AllBodies()) if (b != null && b.id == id) return b;
            return null;
        }
        return byId != null && byId.TryGetValue(id, out var x) ? x : null;
    }

    public void ImportUnitDTOs(List<UnitDTO> dtos, Dictionary<int, CelestialBody> byId, CelestialBody homePlanet)
    {
        units.Clear();
        nextId = 1;
        HomePlanet = homePlanet;
        // Only for saves from BEFORE the surface grid, whose capital carried its yard and lab as bare
        // numbers. A capital founded through the opening (HomeworldOnboarding) builds its own yard and
        // laboratory, and the tiers follow what stands on the ground (SyncFacilityTiers) — forcing level
        // 1 here would hand it a yard it never built.
        bool preGrid = homePlanet != null && (homePlanet.placedBuildings == null || homePlanet.placedBuildings.Count == 0);
        if (homePlanet != null && homePlanet.owner == FactionManager.Player && preGrid)
        {
            homePlanet.shipyardLevel = Mathf.Max(1, homePlanet.shipyardLevel);
            homePlanet.researchCenterLevel = Mathf.Max(1, homePlanet.researchCenterLevel);   // pre-tier saves
            homePlanet.birthrightClaim = true;
            // The home world is settled by definition. Without this a save written before `settled`
            // existed would load with the capital marked unsettled, and TickColony — which now returns
            // early on unsettled worlds — would quietly stop the empire's entire economy.
            homePlanet.settled = true;
        }

        if (dtos != null)
            foreach (var d in dtos)
            {
                CelestialBody at = null;
                at = Resolve(d.locationSys1, d.locationId, byId);

                var u = new Unit
                {
                    id = d.id,
                    type = (UnitType)d.type,
                    owner = d.isPlayer ? FactionManager.Player : (d.ownerId > 0 ? FactionManager.Get(d.ownerId) : null),
                    location = at,
                    experience = d.experience,
                    hp = d.hp,                   // -1 from an older save, which Unit.Health fills to full
                    worldsExplored = d.worldsExplored,
                    serviceTime = d.serviceTime,
                    queuePaused = d.queuePaused,
                    battles = d.battles,
                    researchContributed = d.researchContributed,
                    missionTimer = d.missionTimer,
                    researchTimer = d.researchTimer
                };

                // A save from before names were stored has an empty string here, and the name it would
                // have had is the one the shipyard gives a hull of this class — which is what this line
                // used to compute unconditionally, renaming every ship the player had renamed.
                u.name = string.IsNullOrEmpty(d.name) ? $"{UnitDatabase.Get(u.type).name} {u.id}" : d.name;
                u.designName = d.designName ?? "";
                u.designWeapons = d.designWeapons ?? "";
                u.designLayout = d.designLayout ?? "";
                u.devSpawned = d.devSpawned;
                u.crewSupplyUsed = Mathf.Clamp01(d.crewUsed); u.combatSupplyUsed = Mathf.Clamp01(d.combatUsed);   // 2026-12-18 fleet supply (old saves: 0 = full)
                FleetStance.LoadInto(u, d.stance, d.battlePrompt, d.battlePromptSize);   // 2026-12-18 fleet behaviour (0 = not set)
                u.designHealth = d.designHealth; u.designArmor = d.designArmor; u.designAttack = d.designAttack;
                u.designSpeed = d.designSpeed; u.designSensor = d.designSensor; u.designShield = d.designShield;
                // 2026-12-10 FTL progression: -1 = a save from before it, when every ship could jump — keep FTL.
                u.ftlGrandfathered = d.ftl != 0;
                // 2026-12-09 squadron split: a Fighter built to a Fighter + Strike design is a Bomber now (its
                // layout reads back on the Bomber hull, ShipDesign.MigrateHull), so it flies as that class and
                // still matches its design for Outdated / refit (DesignModelType compares the class).
                if (u.type == UnitType.Fighter && !string.IsNullOrEmpty(u.designLayout))
                {
                    var built = u.BuiltDesign;
                    if (built != null && built.hull == "Bomber") u.type = UnitType.Bomber;
                }

                // ---- Put it back mid-journey ----
                //
                // `status` is -1 in a save written before it was stored; Idle is what those saves
                // effectively recorded, since that is what the loader used to assign to everything.
                //
                // A Traveling ship needs a duration for Travel() to run its clock against; without one
                // `travelElapsed < travelDuration` is false on the first tick and it "arrives" instantly
                // from wherever it was put down. So a crossing that cannot be described is dropped back
                // to Idle, and the order queue — which has always been saved — sends the ship off again.
                // That is exactly the old behaviour, so the fallback is the thing this used to do.
                //
                // A travelTargetId naming a body that is no longer there needs no special case: it
                // leaves travelTarget null, and Travel() already treats a null target on arrival as a
                // move to a point in space and holds position at travelTo.
                u.status = d.status >= 0 ? (UnitStatus)d.status : UnitStatus.Idle;
                u.travelTarget = Resolve(d.travelTargetSys1, d.travelTargetId, byId);
                u.travelElapsed = d.travelElapsed;
                u.travelDuration = d.travelDuration;
                u.travelFrom = new Vector3(d.fromX, d.fromY, d.fromZ);
                u.travelTo = new Vector3(d.toX, d.toY, d.toZ);
                // The FTL plan (FtlTravel). An older save has none (0): the ship arrives as it always did.
                u.ftlMode = d.ftlMode; u.ftlPhase = d.ftlPhase;
                u.ftlDest = new Vector3(d.ftlDestX, d.ftlDestY, d.ftlDestZ);
                u.ftlRoute.Clear();
                if (d.ftlRoute != null) u.ftlRoute.AddRange(d.ftlRoute);
                u.ftlFromSys = d.ftlFromSys; u.ftlDropOut = d.ftlDropOut;
                if (u.status != UnitStatus.Traveling) FtlTravel.Clear(u);
                if (u.status == UnitStatus.Traveling && u.travelDuration <= 0f)
                {
                    FtlTravel.Clear(u);
                    u.status = UnitStatus.Idle;
                    u.travelTarget = null;
                    u.travelElapsed = u.travelDuration = 0f;
                }

                if (at == null && d.inSpace) { u.inSpace = true; u.parkPosition = new Vector3(d.px, d.py, d.pz); }
                if (d.samples != null) foreach (var s in d.samples) u.samples.Add(s);
                if (d.orders != null)
                    foreach (var od in d.orders)
                    {
                        CelestialBody tgt = null;
                        tgt = Resolve(od.targetSys1, od.targetId, byId);
                        u.orders.Add(new ShipOrder { kind = (OrderKind)od.kind, target = tgt, isPoint = od.isPoint, point = new Vector3(od.px, od.py, od.pz), dock = od.dock, ftl = od.ftl, ftlCharge = od.ftlCharge });
                    }

                units.Add(u);
                nextId = Mathf.Max(nextId, u.id + 1);
                if (at != null) { if (at.units == null) at.units = new List<Unit>(); at.units.Add(u); }
            }

        StationEffects.Reset();   // relay/aura totals recompute next frame from the restored fleet
        OnUnitsChanged?.Invoke();
    }
}

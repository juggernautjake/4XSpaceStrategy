using System.Collections.Generic;
using UnityEngine;

public enum UnitStatus { Idle, Traveling, Exploring, Colonizing, Returning, Researching }
public enum Rank { Rookie, Regular, Veteran, Elite, Legendary }

// A queued instruction for a ship. Every order has an optional target (a body) or a point in space.
// Move = travel there (then auto-do the class default on arrival); the others are explicit actions
// performed once the ship is at the target.
public enum OrderKind { Move, Survey, Research, Colonize, Terraform }

public class ShipOrder
{
    public OrderKind kind;
    public CelestialBody target;   // null when moving to a point in empty space
    public Vector3 point;
    public bool isPoint;
    /// The PLAYER said "move here": if the point is inside a planet's orbital field, the ship takes up
    /// orbit there on arrival (UnitManager.Travel). AI-issued moves — patrol legs, escorts, intercept
    /// standoffs, rally — leave this false and keep their exact points.
    public bool dock;
    /// 2026-12-10 FTL (FtlTravel): the method this order crosses between the stars by — (int)FtlMethod the
    /// player picked or UnitManager.Issue chose for the whole group; -1 = the ship picks its own fastest.
    public int ftl = -1;
    /// The group's longest jump / warp charge (days), so a fleet enters FTL together.
    public float ftlCharge;

    public string Describe()
    {
        if (kind == OrderKind.Move) return isPoint ? "Move to deep space" : $"Move to {TargetName}";
        // OrderKind.Research is the DEEP SURVEY — the second, slower pass a research ship makes over a
        // world that has already been surveyed. The enum name is kept because its ordinal is serialized.
        if (kind == OrderKind.Research) return $"Deep Research {TargetName}";
        return $"{kind} {TargetName}";
    }
    string TargetName => target != null ? target.name : "?";
}

// A single ship. Carries its class, owner, current location, and its earned experience — the longer
// it serves and the more it accomplishes, the higher its rank (up to Legendary), which improves the
// stats tied to its role (research ships get better at research, warships at battle/survival).
public class Unit
{
    public int id;
    public string name;
    public UnitType type;
    public Faction owner;

    // Why this ship is not drawn — the same three reasons a world can be concealed for (see
    // Visibility.cs). This is the field a cloaking device writes: the ship keeps flying, keeps its
    // orders, keeps building and keeps being ticked; it simply is not rendered and cannot be clicked.
    // Not saved yet — a cloak is a state a tech will grant rather than something generation produces,
    // and there is no tech to grant it until that slice is built.
    public HideReason hideReason = HideReason.None;

    public CelestialBody location;         // where it currently is (null while mid-transit)
    public UnitStatus status = UnitStatus.Idle;

    // ---- CONDITION ----------------------------------------------------------------------------
    //
    // Hit points as they stand RIGHT NOW, as opposed to EffectiveHealth, which is the maximum this hull
    // and rank are worth. The two were the same thing until there was combat: nothing could hurt a
    // ship, so "how much health does this class have" and "how much has this ship got left" never
    // needed telling apart.
    //
    // NEGATIVE MEANS UNINITIALISED, and it has to mean something rather than defaulting to zero — a
    // ship built before this field existed, or loaded from a save written before it, would otherwise
    // come back at zero hit points and be destroyed by the first shot fired anywhere near it. Read it
    // through `Health`, never directly.
    public float hp = -1f;

    // 2026-12-18 FLEET SUPPLY (FleetSupply.cs): the share of crew supply (food, fuel) and combat supply
    // (ammunition, repair materials) USED. 0 = full, so new ships and older saves start full. Saved (UnitDTO).
    public float crewSupplyUsed, combatSupplyUsed;

    /// Current hit points, filling in from the hull's maximum the first time anyone asks.
    public float Health
    {
        get { if (hp < 0f) hp = EffectiveHealth; return hp; }
        set { hp = Mathf.Clamp(value, 0f, EffectiveHealth); }
    }

    /// 0..1, for a bar. A ship that has never been shot reads exactly 1.
    public float HealthFraction
    {
        get { int max = EffectiveHealth; return max <= 0 ? 1f : Mathf.Clamp01(Health / max); }
    }

    public bool IsDestroyed => Health <= 0f;

    // ---- SHIELDS (see Systems/Shields.cs for every rule) ------------------------------------------
    //
    // Runtime only. Negative means "not yet asked", and fills to full on first read — the same
    // convention `hp` uses, for the same reason: a ship that has never been in a fight has a full
    // screen, and a loaded game starts with every screen charged.
    [System.NonSerialized] public float shield = -1f;
    /// Shields.Clock at the last hit, which starts the regeneration delay.
    [System.NonSerialized] public float shieldHitAt = -999f;
    /// Shields.Clock when the screen last collapsed; the visual uses it to time the shatter.
    [System.NonSerialized] public float shieldDownAt = -999f;

    public int MaxShield => Shields.MaxFor(this);

    public float Shield
    {
        get { if (shield < 0f) shield = MaxShield; return shield; }
        set { shield = Mathf.Clamp(value, 0f, MaxShield); }
    }

    /// 0..1 for a bar; 0 for a hull that carries no shield at all (check MaxShield to tell them apart).
    public float ShieldFraction
    {
        get { int max = MaxShield; return max <= 0 ? 0f : Mathf.Clamp01(Shield / max); }
    }

    // Experience & record.
    public float experience;
    public int battles;
    public float researchContributed;
    public int worldsExplored;
    public float serviceTime;               // seconds in service

    // Travel state.
    public CelestialBody travelTarget;      // null when moving to a point in empty space
    public float travelElapsed, travelDuration;
    public Vector3 travelFrom, travelTo;    // world positions for the moving token

    // Which station this ship holds in its fleet's formation, and how many ships are in that fleet.
    // Assigned when a move order is issued (UnitManager.IssueMove / SendUnitsToPoint) and read by the
    // renderers to spread a flight out across its course — see FleetFormation.
    //
    // NOT SAVED, and it does not need to be. A save reloaded mid-flight falls back to the unit's id,
    // which spreads the fleet just as well; the only thing lost is that the slots are no longer in the
    // order the fleet was selected, and nothing anywhere depends on that order.
    [System.NonSerialized] public int formationSlot = -1;
    [System.NonSerialized] public int formationCount = 1;

    /// Gap to keep between stations, set from the LARGEST hull in the fleet when the order was issued.
    /// A pair of dreadnoughts drawn at fighter spacing interpenetrates; a pair of probes drawn at
    /// dreadnought spacing looks like two unrelated ships. 0 = use the default.
    [System.NonSerialized] public float formationSpacing = 0f;
    public Vector3 parkPosition;            // where it sits when idling in deep space
    public bool inSpace;                    // true when parked in space (no body)

    // Mission progress on the current world.
    public float missionTimer;              // limited stay on hostile worlds
    public float researchTimer;             // progress of an in-progress Research action (0..1)

    // Order queue. orders[0] is the active order; the rest are queued. When paused, the active order
    // still finishes but the queue does not advance to the next one.
    public List<ShipOrder> orders = new List<ShipOrder>();
    public bool queuePaused;

    // Ore samples collected by surveying but not yet researched (scouts can carry these back to a
    // world with a research centre to have them analysed).
    public List<int> samples = new List<int>();

    /// 2026-12-18 ground warfare G1 (Ground/Invasion.cs): the divisions aboard this ship's Troop Bays.
    /// Saved through GroundWarDTO (each division names its carrier's id), not UnitDTO.
    public List<Division> troops = new List<Division>();

    static readonly float[] RankXp = { 0f, 60f, 180f, 400f, 800f };

    public UnitInfo Info => UnitDatabase.Get(type);

    public Rank Rank
    {
        get
        {
            Rank r = Rank.Rookie;
            for (int i = 0; i < RankXp.Length; i++) if (experience >= RankXp[i]) r = (Rank)i;
            return r;
        }
    }

    public string RankName => Rank.ToString();
    public float RankMultiplier => 1f + (int)Rank * 0.15f;

    // ---- Built from a player design (2026-12-08 ship designer) ----------------------------------
    // The design's name and its stats as they were when THIS ship was laid down, already scaled to the
    // catalogue's numbers (ShipDesignStats.ToUnit). A snapshot, so editing the design later changes the
    // next ship, not the ones already flying. 0 = not from a design: the class's catalogue values apply.
    public string designName = "";
    public int designHealth, designArmor, designAttack, designSpeed, designSensor, designShield;
    /// The design's guns as built: "laser:91.2;missile:40;pd:2" (component id : share of damage per day;
    /// pd = point-defence mounts). Weaponry.For(unit) turns it into the ship's real mounts.
    public string designWeapons = "";
    /// The design's LAYOUT as built (ShipDesign.LayoutSnapshot: hull, role, size, parts). Everything that
    /// asks "what is this ship carrying" — bays, bombardment, flagship command, procedural looks — reads
    /// this, not the live design, so editing or deleting a design never changes a ship already flying
    /// (2026-12-09 review). Empty on ships from before it existed: those fall back to the live design.
    public string designLayout = "";
    public bool FromDesign => !string.IsNullOrEmpty(designName);
    /// 2026-12-18: put here by a Dev / Sandbox spawn (DevBattle), not built. Never counts as "you built / own
    /// a ..." for secret techs (TechDiscovery own:, TechContent.PlayerHas) or as a kill clue. Saved (UnitDTO).
    public bool devSpawned;

    /// 2026-12-18 fleet behaviour (FleetStance / BattlePrompt): this ship's OWN combat stance and battle-prompt
    /// rule, set with the command bar's Behaviour button. 0 = not set here: the ship follows its fleet, then
    /// its squadron's protocol / the Settings default — i.e. exactly what every ship did before. Saved (UnitDTO).
    public CombatStance stance = CombatStance.Inherit;
    public BattlePromptMode battlePrompt = BattlePromptMode.Inherit;
    /// The smallest enemy size class (ShipOutlines.SizeClass) that makes this ship's battles ask, under AtSize.
    public int battlePromptSize = (int)ShipOutlines.SizeClass.Cruiser;

    /// 2026-12-10 FTL progression (FtlRules): a ship from a save written before the rules existed keeps FTL
    /// for good — every ship could cross between stars then, so none is stranded. Saved (UnitDTO.ftl).
    public bool ftlGrandfathered;

    /// 2026-12-10 FTL TRAVEL PLAN (FtlTravel; all saved in UnitDTO). ftlPhase 0 = none (ordinary travel):
    /// 1 charging, 2 in transit (warp / inside a hyperlane: committed), 3 approaching a hyperlane gate.
    public int ftlMode, ftlPhase;
    public Vector3 ftlDest;                          // where the whole trip ends
    public List<int> ftlRoute = new List<int>();     // hyperlane systems still to reach (galaxy indices)
    public int ftlFromSys = -1;                      // the system the current lane leg starts from
    public bool ftlDropOut;                          // new orders wait: drop out at the end of this leg

    string builtLayoutKey; ShipDesign builtDesign;
    /// The design this ship was BUILT to (parsed from designLayout, cached), or the live design of that
    /// name for an older ship without a layout. Null for a catalogue ship.
    public ShipDesign BuiltDesign
    {
        get
        {
            if (!FromDesign) return null;
            if (string.IsNullOrEmpty(designLayout)) return ShipDesignLibrary.Find(designName);
            if (builtLayoutKey != designLayout)
            {
                builtDesign = ShipDesign.FromLayout(designLayout, designName);
                builtLayoutKey = designLayout;
            }
            return builtDesign;
        }
    }

    ShipDesign statsFor; ShipDesignStats builtStats; int statsVersion = -1;
    /// ShipDesignStats of BuiltDesign, cached on the ship (re-read only when its layout, or — for an older
    /// ship without one — the design library, changes). Read every frame by shields and combat.
    public ShipDesignStats BuiltStats
    {
        get
        {
            var d = BuiltDesign;
            if (d == null) return null;
            int ver = string.IsNullOrEmpty(designLayout) ? ShipDesignLibrary.Version : 0;
            if (!ReferenceEquals(d, statsFor) || ver != statsVersion)
            {
                builtStats = ShipDesignStats.Of(d, owner);   // the OWNER's in-place upgrades (TechHooks)
                statsFor = d; statsVersion = ver;
            }
            return builtStats;
        }
    }

    // Effective stats (rank boosts the role-relevant ones). A designed ship's own numbers replace its
    // class's, and rank applies to them the same way.
    public int BaseAttack => FromDesign ? designAttack : Info.attack;
    public int BaseHealth => FromDesign && designHealth > 0 ? designHealth : Info.health;
    public int EffectiveResearch => Mathf.RoundToInt(Info.research * (Info.canResearch ? RankMultiplier : 1f));
    // x the fleet's command factor (FleetLogistics): support ships past capacity fight worse, a titan's aura better.
    public int EffectiveAttack => Mathf.RoundToInt(BaseAttack * (BaseAttack > 0 ? RankMultiplier : 1f) * FleetLogistics.AttackFactor(this) * FleetSupply.MoraleMult(this));   // 2026-12-18: low crew supply hurts morale
    public int EffectiveHealth => Mathf.RoundToInt(BaseHealth * (1f + (int)Rank * 0.1f) * RaceMilitary.Of(owner).hull);   // 2026-12-15 race military: hull
    public int Armor => Mathf.RoundToInt((FromDesign ? designArmor : Info.armor) * RaceMilitary.Of(owner).armour) + (int)Rank;   // 2026-12-15 race military: armour
    // An Ionized ship (Ion Cannon, 2026-12-09) is slower while it lasts: Ionization.SlowSpeed (runtime only).
    // x ShipPerformance.SpeedMult: a design whose drive blocks are shot away slows (ShipDamage; 1 otherwise).
    public int Speed => Ionization.SlowSpeed(this, Mathf.Max(1, Mathf.RoundToInt((FromDesign && designSpeed > 0 ? Mathf.Max(1, Mathf.RoundToInt(designSpeed * ShipPerformance.SpeedMult(this))) : Info.speed) * RaceMilitary.Of(owner).speed)));   // 2026-12-15 race military: speed
    /// Speed for TRAVEL TIMES: Speed x the owner's propulsion research (TechHooks.SublightMult, tech-tree-v2 §2.9).
    /// A float, so a +5% research step on a speed-5 hull isn't rounded away; Speed stays the displayed rating.
    public float TravelSpeed => Mathf.Max(1, Speed) * TechHooks.SublightMult(owner) * FleetSupply.SpeedMult(this);   // 2026-12-18: low crew supply slows a ship
    /// Sensor reach: a design's sensors, else 0 (the fleet-wide default applies — see PlayerSensorsSee).
    public int SensorRange => designSensor;

    public void AddExperience(float xp)
    {
        experience += Mathf.Max(0f, xp) * RaceMilitary.Of(owner).veterancy;   // 2026-12-15 race military: veterancy
    }

    public float TravelProgress => travelDuration > 0f ? Mathf.Clamp01(travelElapsed / travelDuration) : 1f;

    public string HoverText()
    {
        string ownerHex = "#" + ColorUtility.ToHtmlStringRGB(FactionManager.OwnerColor(owner));
        return $"<b>{name}</b>\n{Info.name} · <color=#FFD24D>{RankName}</color>\n" +
               $"<color={ownerHex}>{FactionManager.OwnerName(owner)}</color>";
    }
}

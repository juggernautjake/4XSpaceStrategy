using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// ============================================================================================
// WHAT IS THAT SHIP DOING? — the ship status symbols (2026-12-10)
//
// "Create little symbols for actions that the different ships are performing. A ship might be orbiting,
// traveling somewhere, fighting, researching, stranded, in need of repairs, be a one off custom ship..."
//
// ONE PRIMARY STATE + UP TO TWO BADGES per ship, all DERIVED from state the game already keeps (no new
// gameplay state; the only memory here is presentation-side: when a ship last fought, how long it has
// sat on orders it cannot start). Evaluated at most 4x a second per ship and cached (Evaluate).
//
// PRIMARY — first that applies, top to bottom (the order IS the priority, also used to pick the one
// icon a stack / a galaxy fleet marker shows):
//
//   Retreating    combat   travelling to one of its own worlds while fighting / within 8 s of a fight
//   Fighting      combat   CombatManager.InCombat
//   Stranded      problem  at rest and: Ionized (FTL offline) / sat 3 s on orders it cannot start /
//                          between the stars with no usable FTL method
//   Out of ammo   problem  carries ordnance, fullest mount under 5%, not being rearmed
//   Rearming      work     Magazines.Resupplying
//   Charging      move     FtlTravel.Charging: warp coils (Charging glyph) or a jump drive (Jump glyph —
//                          a jump has no transit, so its charge IS the jump in progress)
//   Warp / Hyperlane / Wormhole / Fling   move   an FTL plan's transit or its approach to the gate / beacon
//   Colonising, Surveying (level 1), Deep survey (level 2)   work   UnitStatus
//   Constructing  work     building an orbital structure, or a designed ship lending Construction-Bay labour
//   Travelling    move     any other trip (sublight, in-system, returning)
//   Studying      work     Scan for Hyperlanes running, or a science hull within study radius of debris
//   Repairing     work     damaged and mending (ShipRepair.IsRepairing; 2026-12-14 not only docked)
//   Mining / Hauling  work a docked miner / a docked transport running its supply route
//   Awaiting orders info   YOUR ship, at rest in open space with nothing queued (or its queue paused)
//   In orbit      info     docked at a world or parked in its gravity well (ShipRoster.PlaceOf)
//   Holding       info     at rest in open space (anyone else's)
//
// BADGES — the first two that apply: Needs repairs (hull < 50%, unless it is repairing) · Low ammo
// (< 25%) · Ionized (when that is not already why it is stranded) · Fleet commander · Outdated design
// (refit available) · Custom design (one-off when it is the only ship of that design) · Cloaked.
// "Standard design" has an icon for the tooltip / legend but is never badged: it is the norm.
//
// COLOUR = CATEGORY, and each category has its own PLATE SHAPE so the colour is not the only cue:
//   combat red diamond · movement blue circle · work green rounded square · problem amber hexagon (dark
//   glyph, like a warning sign) · info grey small circle. The glyph is white with a dark outline.
//
// WHERE THEY SHOW (and the rules for each are in the file that draws them):
//   * over ships in system view ............ ShipStatusBillboards (screen-space, pooled, after ShipMarkers)
//   * on fleet markers at galaxy zoom ...... ShipStatusBillboards (one per owner per system / per cluster
//                                            between the stars; the highest-priority member's state)
//   * ship rows (Fleet window, both Orbit tabs), the Inspector header, the fleet "What each ship is
//     doing" list, the fleet roster ........ Chip() — a self-updating icon with its badges
//   * tooltips ............................. Chip hover and the map hover label: Describe() / LabelLine()
//   * the "Following: <ship>" plate ........ CameraFollowIndicator
//
// ART: drawn procedurally (signed-distance shapes with analytic AA, like TechIcons), 64 px with mips for
// the primary icon and 32 px for badges, cached on first use; legible at 16-24 px. Preview without Unity:
// `node tools/ship-status-icons-preview.mjs <out.png>` — a line-for-line JS mirror. Keep them in step.
// ============================================================================================
public enum ShipState : byte
{
    None,
    Orbiting, Holding, Idle,
    Travelling, Charging, JumpCharge, Warp, Hyperlane, Wormhole, Fling,
    Fighting, Retreating,
    Surveying, DeepSurvey, Studying, Constructing, Mining, Hauling, Colonising, Repairing, Rearming,
    NeedsRepair, OutOfAmmo, Stranded, Ionized,
    Custom, Standard, Outdated, Commander, Cloaked,
}

public enum ShipStateCategory : byte { Info, Movement, Combat, Work, Problem }

public struct ShipStatus
{
    public ShipState state;
    public ShipState badge0, badge1;   // ShipState.None when absent
    /// Why the primary state applies, when that is not obvious (a constant string — no allocation).
    public string reason;
    public bool oneOff;                // the Custom badge: the only ship of its design
}

public static class ShipStatusIcons
{
    // ---------------------------------------------------------------------------------------------
    // Categories, colours, labels
    // ---------------------------------------------------------------------------------------------

    public static ShipStateCategory CategoryOf(ShipState s)
    {
        switch (s)
        {
            case ShipState.Travelling: case ShipState.Charging: case ShipState.JumpCharge: case ShipState.Warp:
            case ShipState.Hyperlane: case ShipState.Wormhole: case ShipState.Fling:
                return ShipStateCategory.Movement;
            case ShipState.Fighting: case ShipState.Retreating:
                return ShipStateCategory.Combat;
            case ShipState.Surveying: case ShipState.DeepSurvey: case ShipState.Studying: case ShipState.Constructing:
            case ShipState.Mining: case ShipState.Hauling: case ShipState.Colonising: case ShipState.Repairing:
            case ShipState.Rearming:
                return ShipStateCategory.Work;
            case ShipState.NeedsRepair: case ShipState.OutOfAmmo: case ShipState.Stranded: case ShipState.Ionized:
            case ShipState.Outdated:
                return ShipStateCategory.Problem;
        }
        return ShipStateCategory.Info;
    }

    static readonly Color CombatCol = Hex(0xE5484D), MoveCol = Hex(0x3F8CFF), WorkCol = Hex(0x36B867),
                          ProblemCol = Hex(0xF2A73B), InfoCol = Hex(0x7A889B);
    static readonly Color Gold = Hex(0xFFD24D), DarkGlyph = Hex(0x2B1B06), Outline = new Color(0.02f, 0.03f, 0.06f, 1f);

    static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);

    public static Color ColorOf(ShipStateCategory c)
    {
        switch (c)
        {
            case ShipStateCategory.Combat: return CombatCol;
            case ShipStateCategory.Movement: return MoveCol;
            case ShipStateCategory.Work: return WorkCol;
            case ShipStateCategory.Problem: return ProblemCol;
        }
        return InfoCol;
    }

    public static Color ColorOf(ShipState s) => ColorOf(CategoryOf(s));

    /// The short label for a state: "Fighting", "In warp", "Needs repairs".
    public static string Label(ShipState s)
    {
        switch (s)
        {
            case ShipState.Orbiting: return "In orbit";
            case ShipState.Holding: return "Holding position";
            case ShipState.Idle: return "Awaiting orders";
            case ShipState.Travelling: return "Travelling";
            case ShipState.Charging: return "Charging warp coils";
            case ShipState.JumpCharge: return "Charging jump drive";
            case ShipState.Warp: return "In warp";
            case ShipState.Hyperlane: return "Hyperlane travel";
            case ShipState.Wormhole: return "Wormhole transit";
            case ShipState.Fling: return "Fling transit";
            case ShipState.Fighting: return "Fighting";
            case ShipState.Retreating: return "Retreating";
            case ShipState.Surveying: return "Surveying";
            case ShipState.DeepSurvey: return "Deep survey";
            case ShipState.Studying: return "Studying";
            case ShipState.Constructing: return "Constructing";
            case ShipState.Mining: return "Mining";
            case ShipState.Hauling: return "Hauling cargo";
            case ShipState.Colonising: return "Colonising";
            case ShipState.Repairing: return "Repairing";
            case ShipState.Rearming: return "Rearming";
            case ShipState.NeedsRepair: return "Needs repairs";
            case ShipState.OutOfAmmo: return "Out of ammunition";
            case ShipState.Stranded: return "Stranded";
            case ShipState.Ionized: return "Ionized";
            case ShipState.Custom: return "Custom design";
            case ShipState.Standard: return "Standard design";
            case ShipState.Outdated: return "Outdated design";
            case ShipState.Commander: return "Fleet commander";
            case ShipState.Cloaked: return "Cloaked";
        }
        return "";
    }

    /// Lower number = more important. The order of the primary list above; badges and None last.
    public static int Priority(ShipState s)
    {
        switch (s)
        {
            case ShipState.Retreating: return 0;
            case ShipState.Fighting: return 1;
            case ShipState.Stranded: return 2;
            case ShipState.OutOfAmmo: return 3;
            case ShipState.Rearming: return 4;
            case ShipState.Charging: case ShipState.JumpCharge: return 5;
            case ShipState.Warp: case ShipState.Hyperlane: case ShipState.Wormhole: case ShipState.Fling: return 6;
            case ShipState.Colonising: return 7;
            case ShipState.Surveying: return 8;
            case ShipState.DeepSurvey: return 9;
            case ShipState.Constructing: return 10;
            case ShipState.Travelling: return 11;
            case ShipState.Studying: return 12;
            case ShipState.Repairing: return 13;
            case ShipState.Mining: return 14;
            case ShipState.Hauling: return 15;
            case ShipState.Idle: return 16;
            case ShipState.Orbiting: return 17;
            case ShipState.Holding: return 18;
        }
        return 50;
    }

    /// At rest with nothing worth a billboard: in orbit, holding position.
    public static bool IsResting(ShipState s) => s == ShipState.Orbiting || s == ShipState.Holding || s == ShipState.None;

    /// A badge that is a problem (worth showing a billboard for on its own).
    public static bool IsProblemBadge(ShipState s) => s == ShipState.NeedsRepair || s == ShipState.OutOfAmmo || s == ShipState.Ionized;

    // ---------------------------------------------------------------------------------------------
    // Evaluation (cached, 4 Hz per ship)
    // ---------------------------------------------------------------------------------------------

    class Entry
    {
        public ShipStatus status;
        public float nextAt = -1f;
        public float lastCombat = -999f;
        public float ordersStuckSince = -1f;
        public float nextSlowAt = -1f;
        public bool outdated, custom, oneOff;
    }

    static readonly Dictionary<Unit, Entry> entries = new Dictionary<Unit, Entry>();
    static readonly List<Unit> scratchStale = new List<Unit>();
    static readonly Dictionary<string, int> designCounts = new Dictionary<string, int>();
    static float designCountsAt = -999f, nextPrune;

    /// Seconds between re-evaluations of one ship, and of its expensive bits (design checks).
    const float Refresh = 0.25f, SlowRefresh = 3f;
    /// How long after a fight a ship heading home still reads as retreating (real seconds).
    const float RetreatMemory = 8f;
    /// How long a ship may sit on orders it cannot start before it reads as stranded.
    const float StuckSeconds = 3f;

    public const string ReasonIonized = "Ionized — its FTL drive is offline until the charge bleeds off.";
    public const string ReasonStuck = "It has orders it cannot start from here (no route, or the destination refused it).";
    public const string ReasonNoFtl = "Between the stars with no FTL method it can use — sublight only.";

    /// The ship's current status, re-evaluated at most four times a second.
    public static ShipStatus Evaluate(Unit u)
    {
        if (u == null) return default;
        float now = Time.unscaledTime;
        if (!entries.TryGetValue(u, out var e)) { e = new Entry(); entries[u] = e; }
        if (now >= e.nextAt)
        {
            e.nextAt = now + Refresh + (Mathf.Abs(u.id) % 7) * 0.01f;   // staggered, so ships do not all refresh on one frame
            Compute(u, e, now);
        }
        if (now >= nextPrune) Prune(now);
        return e.status;
    }

    static void Prune(float now)
    {
        nextPrune = now + 10f;
        scratchStale.Clear();
        foreach (var kv in entries) if (kv.Key == null || kv.Key.IsDestroyed || now - kv.Value.nextAt > 30f) scratchStale.Add(kv.Key);
        for (int i = 0; i < scratchStale.Count; i++) entries.Remove(scratchStale[i]);
        scratchStale.Clear();
    }

    static void Compute(Unit u, Entry e, float now)
    {
        var info = u.Info;
        var st = new ShipStatus();
        bool travelling = u.status == UnitStatus.Traveling || u.status == UnitStatus.Returning;
        bool combat = CombatManager.InCombat(u);
        if (combat) e.lastCombat = now;
        bool recentCombat = now - e.lastCombat < RetreatMemory;
        bool ion = Ionization.Ionized(u);
        bool ord = Magazines.CarriesOrdnance(u);
        float ammo = ord ? Magazines.AmmoFraction(u) : 1f;
        bool rearming = Magazines.Resupplying(u);
        float hull = u.HealthFraction;
        bool mine = u.owner == FactionManager.Player;
        bool station = info != null && info.isStation;

        // Orders it cannot start: Idle, queue running, orders waiting — for longer than a frame's hiccup.
        if (u.status == UnitStatus.Idle && !u.queuePaused && u.orders != null && u.orders.Count > 0)
        { if (e.ordersStuckSince < 0f) e.ordersStuckSince = now; }
        else e.ordersStuckSince = -1f;

        if (travelling && (combat || recentCombat) && u.travelTarget != null && u.owner != null && u.travelTarget.owner == u.owner)
            st.state = ShipState.Retreating;
        else if (combat) st.state = ShipState.Fighting;
        else if (!travelling && !station && Stranded(u, e, ion, now, out st.reason)) st.state = ShipState.Stranded;
        else if (ord && ammo < 0.05f && !rearming) st.state = ShipState.OutOfAmmo;
        else if (rearming) st.state = ShipState.Rearming;
        else if (FtlTravel.Charging(u)) st.state = u.ftlMode == (int)FtlMethod.Jump ? ShipState.JumpCharge : ShipState.Charging;
        else if (travelling && u.ftlPhase != FtlTravel.PhaseNone && FtlState(u.ftlMode) != ShipState.None) st.state = FtlState(u.ftlMode);
        else if (u.status == UnitStatus.Colonizing) st.state = ShipState.Colonising;
        else if (u.status == UnitStatus.Exploring) st.state = ShipState.Surveying;
        else if (u.status == UnitStatus.Researching) st.state = ShipState.DeepSurvey;
        else if (OrbitalStructures.IsWorking(u) || LendsLabour(u)) st.state = ShipState.Constructing;
        else if (travelling) st.state = ShipState.Travelling;
        else if (Hyperlanes.IsScanning(u, out _, out _) || StudyingDebris(u)) st.state = ShipState.Studying;
        else if (hull < 0.999f && ShipRepair.IsRepairing(u)) st.state = ShipState.Repairing;   // 2026-12-14: the cached rule (docked, station, friendly space, W6 field)
        else if (u.location != null && info != null && info.isWorker && info.mineBonus > 0f) st.state = ShipState.Mining;
        else if (u.location != null && info != null && info.isWorker && info.supplyBonus > 0f && ShipBays.CargoFactor(u) > 0f) st.state = ShipState.Hauling;
        else if (mine && !station && u.status == UnitStatus.Idle && ShipRoster.PlaceOf(u) == null
                 && (u.orders == null || u.orders.Count == 0 || u.queuePaused)) st.state = ShipState.Idle;
        else if (ShipRoster.PlaceOf(u) != null) st.state = ShipState.Orbiting;
        else st.state = ShipState.Holding;

        // ---- the slow part: design checks (the library walk and the stats rebuild behind Outdated) ----
        if (now >= e.nextSlowAt)
        {
            e.nextSlowAt = now + SlowRefresh + (Mathf.Abs(u.id) % 11) * 0.05f;
            e.custom = e.oneOff = e.outdated = false;
            if (u.FromDesign)
            {
                var d = ShipDesignLibrary.Find(u.designName);
                e.custom = d == null || !d.isDefault;
                e.oneOff = e.custom && DesignCount(u.designName, now) <= 1;
                e.outdated = mine && UnitManager.Outdated(u);
            }
        }
        st.oneOff = e.oneOff;

        // ---- badges, first two that apply ----
        int n = 0;
        if (hull < 0.5f && st.state != ShipState.Repairing) Badge(ref st, ref n, ShipState.NeedsRepair);
        if (ord && ammo < 0.25f && st.state != ShipState.OutOfAmmo && st.state != ShipState.Rearming) Badge(ref st, ref n, ShipState.OutOfAmmo);
        if (ion && !(st.state == ShipState.Stranded && ReferenceEquals(st.reason, ReasonIonized))) Badge(ref st, ref n, ShipState.Ionized);
        if (IsCommander(u)) Badge(ref st, ref n, ShipState.Commander);
        if (e.outdated) Badge(ref st, ref n, ShipState.Outdated);
        if (e.custom) Badge(ref st, ref n, ShipState.Custom);
        if (u.hideReason == HideReason.Cloaked) Badge(ref st, ref n, ShipState.Cloaked);

        e.status = st;
    }

    static void Badge(ref ShipStatus st, ref int n, ShipState b)
    {
        if (n == 0) st.badge0 = b;
        else if (n == 1) st.badge1 = b;
        else return;
        n++;
    }

    static ShipState FtlState(int mode)
    {
        switch ((FtlMethod)mode)
        {
            case FtlMethod.Warp: return ShipState.Warp;
            case FtlMethod.Hyperlane: return ShipState.Hyperlane;
            case FtlMethod.Wormhole: return ShipState.Wormhole;
            case FtlMethod.Fling: return ShipState.Fling;
        }
        return ShipState.None;
    }

    static bool Stranded(Unit u, Entry e, bool ion, float now, out string reason)
    {
        reason = null;
        if (ion) { reason = ReasonIonized; return true; }
        if (e.ordersStuckSince >= 0f && now - e.ordersStuckSince >= StuckSeconds) { reason = ReasonStuck; return true; }
        // Between the stars with no way to use FTL at all (it can still crawl home at sublight).
        if (u.status == UnitStatus.Idle && u.location == null && u.inSpace && ShipRoster.SystemOf(u) == null)
        {
            bool any = false;
            var methods = FtlRules.Methods;
            for (int i = 0; i < methods.Length && !any; i++) any = FtlRules.ShipCan(u, methods[i]);
            if (!any) { reason = ReasonNoFtl; return true; }
        }
        return false;
    }

    /// A designed ship docked at its owner's world with Construction / Factory Bays: its labour builds there.
    static bool LendsLabour(Unit u)
    {
        if (u == null || !u.FromDesign || u.location == null || u.owner == null || u.location.owner != u.owner) return false;
        var s = ShipBays.StatsOf(u);
        return s != null && s.labor > 0f;
    }

    static bool StudyingDebris(Unit u)
    {
        if (u.owner != FactionManager.Player || u.Info == null) return false;
        if (!u.Info.canResearch && !ShipBays.IsScience(u)) return false;
        var fields = DebrisManager.All;
        if (fields == null || fields.Count == 0) return false;
        float r = DesignBalance.Current.debrisStudyRadius;
        Vector3 p = CombatManager.PosOf(u);
        for (int i = 0; i < fields.Count; i++)
            if (fields[i] != null && (fields[i].position - p).sqrMagnitude <= r * r) return true;
        return false;
    }

    static bool IsCommander(Unit u)
    {
        if (u == null || u.IsDestroyed || u.BaseAttack <= 0) return false;
        int sq = Squadrons.Of(u);
        if (sq < 1) return false;
        int f = Fleets.FleetOf(sq);
        if (!Fleets.Valid(f)) return false;
        var c = FleetLogistics.Of(f);
        return c.commander != null && c.commander == u.name;
    }

    /// How many ships (all owners) were built to this design — refreshed with the slow checks.
    static int DesignCount(string design, float now)
    {
        if (now - designCountsAt > SlowRefresh)
        {
            designCountsAt = now;
            designCounts.Clear();
            var um = UnitManager.Instance;
            if (um != null)
                for (int xi = 0; xi < um.Units.Count; xi++)
                {
                    var x = um.Units[xi];
                    if (x == null || x.IsDestroyed || !x.FromDesign) continue;
                    designCounts.TryGetValue(x.designName, out int c);
                    designCounts[x.designName] = c + 1;
                }
        }
        return designCounts.TryGetValue(design, out int k) ? k : 0;
    }

    /// The most important state among these ships (a stack, a fleet marker), and whether any of them has a
    /// problem badge.
    public static ShipState TopState(IReadOnlyList<Unit> ships, out bool anyProblem)
    {
        anyProblem = false;
        ShipState best = ShipState.None;
        int bestP = int.MaxValue;
        if (ships == null) return best;
        for (int i = 0; i < ships.Count; i++)
        {
            var u = ships[i];
            if (u == null) continue;
            var s = Evaluate(u);
            int p = Priority(s.state);
            if (p < bestP) { bestP = p; best = s.state; }
            if (IsProblemBadge(s.badge0) || IsProblemBadge(s.badge1)) anyProblem = true;
        }
        return best;
    }

    // ---------------------------------------------------------------------------------------------
    // Text: one line for a hover label, a full block for a tooltip
    // ---------------------------------------------------------------------------------------------

    static string HexOf(ShipState s) => ColorUtility.ToHtmlStringRGB(ColorOf(s));

    /// "■ Fighting · Needs repairs · Custom design", coloured by category — for the map's hover label.
    public static string LabelLine(Unit u)
    {
        var s = Evaluate(u);
        if (s.state == ShipState.None) return "";
        string line = $"<color=#{HexOf(s.state)}>■ {Label(s.state)}</color>";
        if (s.badge0 != ShipState.None) line += $" <color=#{HexOf(s.badge0)}>· {BadgeText(u, s, s.badge0)}</color>";
        if (s.badge1 != ShipState.None) line += $" <color=#{HexOf(s.badge1)}>· {BadgeText(u, s, s.badge1)}</color>";
        return line;
    }

    static string BadgeText(Unit u, ShipStatus s, ShipState b)
    {
        if (b == ShipState.NeedsRepair) return $"Needs repairs ({u.HealthFraction * 100f:0}% hull)";
        if (b == ShipState.OutOfAmmo) return "Low ammunition";
        if (b == ShipState.Custom && s.oneOff) return "One-off custom design";
        if (b == ShipState.Outdated) return "Outdated design — refit available";
        return Label(b);
    }

    /// The full tooltip: the primary state with what it means for this ship, then each badge.
    public static string Describe(Unit u)
    {
        if (u == null) return "";
        var s = Evaluate(u);
        string detail;
        switch (s.state)
        {
            case ShipState.Stranded: detail = s.reason ?? ""; break;
            case ShipState.Repairing: detail = $"{ShipRepair.StatusLine(u)} ({u.HealthFraction * 100f:0}% now)"; break;
            case ShipState.OutOfAmmo:
            case ShipState.Rearming: detail = Magazines.SupplyReport(u); break;
            case ShipState.Studying: detail = Hyperlanes.IsScanning(u, out _, out float left) ? $"Scanning for hyperlanes ({GameCalendar.Duration(left)} left)" : "Studying debris"; break;
            default: detail = FtlTravel.TaskText(u) ?? ShipRoster.StatusLine(u); break;
        }
        string text = $"<b>{u.name}</b>\n<color=#{HexOf(s.state)}>■ {Label(s.state)}</color>";
        if (!string.IsNullOrEmpty(detail)) text += $"\n<size=11>{detail}</size>";
        if (s.badge0 != ShipState.None) text += $"\n<color=#{HexOf(s.badge0)}>■ {BadgeText(u, s, s.badge0)}</color>";
        if (s.badge1 != ShipState.None) text += $"\n<color=#{HexOf(s.badge1)}>■ {BadgeText(u, s, s.badge1)}</color>";
        if (u.FromDesign && s.badge0 != ShipState.Custom && s.badge1 != ShipState.Custom)
        {
            var d = ShipDesignLibrary.Find(u.designName);
            if (d != null && d.isDefault) text += $"\n<color=#{HexOf(ShipState.Standard)}>■ Standard design</color>";
        }
        return text;
    }

    // ---------------------------------------------------------------------------------------------
    // Textures (cached; built on first use)
    // ---------------------------------------------------------------------------------------------

    public const int IconSize = 64, BadgeSize = 32;
    static readonly Dictionary<ShipState, Texture2D> icons = new Dictionary<ShipState, Texture2D>();
    static readonly Dictionary<ShipState, Texture2D> badges = new Dictionary<ShipState, Texture2D>();

    /// The 64 px icon for a state (mipmapped, so it is clean at 16-24 px). Null for None.
    public static Texture2D Icon(ShipState s)
    {
        if (s == ShipState.None) return null;
        if (icons.TryGetValue(s, out var t) && t != null) return t;
        t = Make(s, IconSize);
        icons[s] = t;
        return t;
    }

    /// The 32 px badge version (same art, drawn for 8-12 px).
    public static Texture2D BadgeIcon(ShipState s)
    {
        if (s == ShipState.None) return null;
        if (badges.TryGetValue(s, out var t) && t != null) return t;
        t = Make(s, BadgeSize);
        badges[s] = t;
        return t;
    }

    static float[] buf;

    static Texture2D Make(ShipState s, int n)
    {
        var cat = CategoryOf(s);
        var plate = Plate(cat, out float gs);
        var glyph = new Sdf().At(0f, 0f, gs);
        DrawGlyph(s, glyph);

        Color baseCol = ColorOf(cat);
        Color top = Color.Lerp(baseCol, Color.white, 0.2f), bot = Color.Lerp(baseCol, Color.black, 0.3f);
        Color gCol = s == ShipState.Commander ? Gold : cat == ShipStateCategory.Problem ? DarkGlyph : Color.white;
        bool gOutline = cat != ShipStateCategory.Problem;
        float px = 2f / n;

        int len = n * n * 4;
        if (buf == null || buf.Length < len) buf = new float[len];
        System.Array.Clear(buf, 0, len);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) * px - 1f, v = (y + 0.5f) * px - 1f;   // row 0 = bottom
                int i = (y * n + x) * 4;
                float dp = plate.Sd(u, v);
                Over(i, Outline, AA(dp - 0.1f, px));
                Over(i, Color.Lerp(bot, top, (v + 1f) * 0.5f), AA(dp, px));
                Over(i, Color.white, 0.2f * AA(Mathf.Abs(dp + 0.07f) - 0.025f, px));
                float dg = glyph.Sd(u, v);
                if (gOutline) Over(i, Outline, 0.85f * AA(dg - 0.075f, px));
                Over(i, gCol, AA(dg, px));
            }

        var outPx = new Color32[n * n];
        for (int p = 0; p < n * n; p++)
        {
            int i = p * 4;
            outPx[p] = new Color32((byte)(Mathf.Clamp01(buf[i]) * 255f), (byte)(Mathf.Clamp01(buf[i + 1]) * 255f),
                                   (byte)(Mathf.Clamp01(buf[i + 2]) * 255f), (byte)(Mathf.Clamp01(buf[i + 3]) * 255f));
        }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, true)
        { name = "ShipState_" + s + "_" + n, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
        tex.SetPixels32(outPx);
        tex.Apply(true, true);   // mips, then drop the CPU copy
        return tex;
    }

    static float AA(float d, float px) => Mathf.Clamp01(0.5f - d / px);

    static void Over(int i, Color c, float a)
    {
        if (a <= 0f) return;
        if (a > 1f) a = 1f;
        float da = buf[i + 3], oa = a + da * (1f - a);
        if (oa <= 0f) return;
        float k = da * (1f - a);
        buf[i] = (c.r * a + buf[i] * k) / oa;
        buf[i + 1] = (c.g * a + buf[i + 1] * k) / oa;
        buf[i + 2] = (c.b * a + buf[i + 2] * k) / oa;
        buf[i + 3] = oa;
    }

    /// The plate for a category, and the glyph scale that fits inside it.
    static Sdf Plate(ShipStateCategory c, out float gs)
    {
        var p = new Sdf();
        switch (c)
        {
            case ShipStateCategory.Combat: p.Box(0f, 0f, 0.66f, 0.66f, 45f, 0.2f); gs = 0.5f; break;
            case ShipStateCategory.Work: p.Box(0f, 0f, 0.7f, 0.7f, 0f, 0.24f); gs = 0.56f; break;
            case ShipStateCategory.Problem: p.Ngon(0f, 0f, 0.88f, 6); gs = 0.52f; break;
            case ShipStateCategory.Movement: p.Circle(0f, 0f, 0.86f); gs = 0.54f; break;
            default: p.Circle(0f, 0f, 0.82f); gs = 0.5f; break;
        }
        return p;
    }

    // Glyph-local box -1..1, y up. KEEP IN STEP with tools/ship-status-icons-preview.mjs.
    static void DrawGlyph(ShipState s, Sdf g)
    {
        switch (s)
        {
            case ShipState.Orbiting:
                g.Ellipse(0f, 0f, 0.95f, 0.42f, 20f, 0.17f); g.Cut().Circle(0f, 0f, 0.55f);
                g.Add().Circle(0f, 0f, 0.36f); g.Circle(0.78f, 0f, 0.17f); break;
            case ShipState.Holding:
                g.Box(-0.33f, 0f, 0.15f, 0.62f, 0f, 0.06f); g.Box(0.33f, 0f, 0.15f, 0.62f, 0f, 0.06f); break;
            case ShipState.Idle:
                g.Poly(-0.55f, 0.72f, 0.55f, 0.72f, 0.1f, 0f, 0.55f, -0.72f, -0.55f, -0.72f, -0.1f, 0f);
                g.Box(0f, 0.82f, 0.68f, 0.1f, 0f, 0.04f); g.Box(0f, -0.82f, 0.68f, 0.1f, 0f, 0.04f); break;
            case ShipState.Travelling:
                g.Seg(-0.55f, 0f, 0.3f, 0f, 0.26f); g.Arrow(0.4f, 0f, 0f, 0.55f);
                g.Seg(-0.95f, 0.45f, -0.55f, 0.45f, 0.15f); g.Seg(-0.95f, -0.45f, -0.55f, -0.45f, 0.15f); break;
            case ShipState.Charging:
                g.Poly(0.135f, 0.71f, -0.34f, -0.04f, -0.015f, -0.04f, -0.15f, -0.71f, 0.34f, 0.09f, 0.015f, 0.09f);
                g.Arc(0f, 0f, 0.9f, 200f, 450f, 0.15f); break;
            case ShipState.JumpCharge:
                g.Arc(0f, -0.35f, 0.72f, 20f, 160f, 0.2f); g.Arrow(0.68f, -0.1f, -70f, 0.36f);
                g.Circle(-0.78f, -0.72f, 0.14f); g.Circle(0.78f, -0.72f, 0.14f); break;
            case ShipState.Warp:
                g.Ellipse(0f, 0f, 0.92f, 0.52f, 0f, 0.15f); g.Poly(0.6f, 0f, -0.4f, 0.32f, -0.18f, 0f, -0.4f, -0.32f); break;
            case ShipState.Hyperlane:
                g.Arc(0f, -1.05f, 1.2f, 45f, 135f, 0.17f); g.Circle(-0.85f, -0.2f, 0.26f); g.Circle(0.85f, -0.2f, 0.26f);
                g.Circle(0f, 0.15f, 0.17f); break;
            case ShipState.Wormhole:
                g.Arc(0f, 0f, 0.8f, 30f, 300f, 0.17f); g.Arc(0f, 0f, 0.48f, 210f, 480f, 0.16f); g.Circle(0f, 0f, 0.17f); break;
            case ShipState.Fling:
                g.Arc(-0.2f, 0f, 0.55f, 90f, 270f, 0.2f); g.Seg(-0.2f, -0.55f, 0.4f, -0.55f, 0.2f);
                g.Arrow(0.4f, -0.55f, 0f, 0.4f); g.Circle(-0.2f, 0f, 0.17f); break;
            case ShipState.Fighting:
                g.Seg(-0.72f, -0.72f, 0.75f, 0.75f, 0.2f); g.Seg(0.72f, -0.72f, -0.75f, 0.75f, 0.2f);
                g.Seg(-0.66f, -0.3f, -0.3f, -0.66f, 0.2f); g.Seg(0.66f, -0.3f, 0.3f, -0.66f, 0.2f); break;
            case ShipState.Retreating:
                g.Seg(0.05f, 0.62f, -0.5f, 0f, 0.24f); g.Seg(-0.5f, 0f, 0.05f, -0.62f, 0.24f);
                g.Seg(0.6f, 0.62f, 0.05f, 0f, 0.24f); g.Seg(0.05f, 0f, 0.6f, -0.62f, 0.24f); break;
            case ShipState.Surveying:
                g.Circle(-0.6f, -0.6f, 0.18f); g.Arc(-0.6f, -0.6f, 0.62f, 5f, 85f, 0.17f);
                g.Arc(-0.6f, -0.6f, 1.05f, 8f, 82f, 0.17f); g.Arc(-0.6f, -0.6f, 1.48f, 12f, 78f, 0.17f); break;
            case ShipState.DeepSurvey:
                g.Circle(-0.15f, 0.15f, 0.5f, 0.2f); g.Seg(0.22f, -0.22f, 0.75f, -0.75f, 0.3f); g.Circle(-0.15f, 0.15f, 0.14f); break;
            case ShipState.Studying:
                g.Box(0f, 0.6f, 0.17f, 0.24f); g.Poly(-0.17f, 0.42f, 0.17f, 0.42f, 0.7f, -0.6f, 0.62f, -0.8f, -0.62f, -0.8f, -0.7f, -0.6f);
                g.Box(0f, 0.86f, 0.32f, 0.08f, 0f, 0.04f); g.Cut().Circle(0.15f, -0.48f, 0.13f); g.Circle(-0.18f, -0.25f, 0.09f); break;
            case ShipState.Constructing:
                g.Seg(-0.7f, -0.7f, 0.15f, 0.15f, 0.22f); g.Box(0.32f, 0.32f, 0.5f, 0.2f, -45f, 0.05f); break;
            case ShipState.Mining:
                g.Arc(0f, -0.25f, 0.92f, 35f, 145f, 0.22f); g.Seg(0f, 0.67f, 0f, -0.9f, 0.2f); break;
            case ShipState.Hauling:
                g.Box(-0.44f, -0.44f, 0.38f, 0.38f, 0f, 0.07f); g.Box(0.44f, -0.44f, 0.38f, 0.38f, 0f, 0.07f);
                g.Box(0f, 0.4f, 0.38f, 0.38f, 0f, 0.07f); break;
            case ShipState.Colonising:
                g.Seg(-0.5f, -0.78f, -0.5f, 0.88f, 0.17f); g.Poly(-0.42f, 0.88f, 0.78f, 0.56f, -0.42f, 0.22f);
                g.Box(-0.05f, -0.84f, 0.72f, 0.1f, 0f, 0.05f); break;
            case ShipState.Repairing:
                g.Seg(-0.62f, -0.62f, 0.2f, 0.2f, 0.26f); g.Circle(0.42f, 0.42f, 0.4f); g.Circle(-0.66f, -0.66f, 0.18f);
                g.Cut().Box(0.68f, 0.68f, 0.32f, 0.15f, 45f); break;
            case ShipState.Rearming:
                g.Box(-0.25f, -0.22f, 0.22f, 0.48f, 0f, 0.04f); g.Circle(-0.25f, 0.26f, 0.22f); g.Box(-0.25f, -0.76f, 0.3f, 0.08f, 0f, 0.03f);
                g.Seg(0.55f, 0.3f, 0.55f, -0.3f, 0.2f); g.Seg(0.25f, 0f, 0.85f, 0f, 0.2f); break;
            case ShipState.NeedsRepair:
                g.Poly(-0.72f, 0.78f, 0.72f, 0.78f, 0.72f, 0.05f, 0f, -0.92f, -0.72f, 0.05f);
                g.Cut().Seg(0.02f, 0.82f, -0.16f, 0.28f, 0.15f); g.Seg(-0.16f, 0.28f, 0.16f, -0.06f, 0.15f); g.Seg(0.16f, -0.06f, -0.04f, -0.6f, 0.15f); break;
            case ShipState.OutOfAmmo:
                g.Box(0f, -0.22f, 0.24f, 0.5f, 0f, 0.04f); g.Circle(0f, 0.28f, 0.24f); g.Box(0f, -0.78f, 0.32f, 0.08f, 0f, 0.03f);
                g.Cut().Seg(-0.85f, -0.85f, 0.85f, 0.85f, 0.36f); g.Add().Seg(-0.78f, -0.78f, 0.78f, 0.78f, 0.16f); break;
            case ShipState.Stranded:
                g.Circle(0f, 0f, 0.84f, 0.16f); g.Poly(0.48f, 0f, -0.4f, 0.34f, -0.18f, 0f, -0.4f, -0.34f);
                g.Cut().Seg(-0.7f, 0.7f, 0.7f, -0.7f, 0.34f); g.Add().Seg(-0.62f, 0.62f, 0.62f, -0.62f, 0.16f); break;
            case ShipState.Ionized:
                g.Poly(0.18f, 0.95f, -0.45f, -0.05f, -0.02f, -0.05f, -0.2f, -0.95f, 0.45f, 0.12f, 0.02f, 0.12f);
                g.Cut().Seg(-0.85f, 0.85f, 0.85f, -0.85f, 0.34f); g.Add().Seg(-0.78f, 0.78f, 0.78f, -0.78f, 0.16f); break;
            case ShipState.Custom:
                g.Poly(0f, 0.95f, 0.2f, 0.2f, 0.95f, 0f, 0.2f, -0.2f, 0f, -0.95f, -0.2f, -0.2f, -0.95f, 0f, -0.2f, 0.2f);
                g.Circle(0.62f, 0.62f, 0.13f); break;
            case ShipState.Standard:
                g.Box(-0.36f, 0.36f, 0.26f, 0.26f, 0f, 0.06f); g.Box(0.36f, 0.36f, 0.26f, 0.26f, 0f, 0.06f);
                g.Box(-0.36f, -0.36f, 0.26f, 0.26f, 0f, 0.06f); g.Box(0.36f, -0.36f, 0.26f, 0.26f, 0f, 0.06f); break;
            case ShipState.Outdated:
                g.Seg(0f, -0.72f, 0f, 0.1f, 0.3f); g.Arrow(0f, 0.35f, 90f, 0.55f); g.Box(0f, -0.86f, 0.55f, 0.08f, 0f, 0.04f); break;
            case ShipState.Commander:
                g.Poly(-0.8f, -0.5f, 0.8f, -0.5f, 0.86f, 0.42f, 0.42f, 0.02f, 0f, 0.58f, -0.42f, 0.02f, -0.86f, 0.42f);
                g.Circle(-0.86f, 0.52f, 0.12f); g.Circle(0f, 0.7f, 0.12f); g.Circle(0.86f, 0.52f, 0.12f);
                g.Box(0f, -0.7f, 0.8f, 0.1f, 0f, 0.04f); break;
            case ShipState.Cloaked:
                g.Ellipse(0f, 0f, 0.88f, 0.46f, 0f, 0.17f); g.Circle(0f, 0f, 0.24f);
                g.Cut().Seg(-0.8f, -0.75f, 0.8f, 0.75f, 0.34f); g.Add().Seg(-0.72f, -0.68f, 0.72f, 0.68f, 0.15f); break;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // A tiny signed-distance shape list (the subset of TechIcons' that the glyphs need)
    // ---------------------------------------------------------------------------------------------
    sealed class Sdf
    {
        const byte OpCircle = 0, OpSeg = 1, OpBox = 2, OpPoly = 3, OpArc = 4, OpEllipse = 5;
        struct Op { public byte type; public bool cut; public float a, b, c, d, e, f, sw; public int p0, pn; }

        readonly List<Op> ops = new List<Op>();
        readonly List<float> pts = new List<float>();
        float ox, oy, sc = 1f;
        bool cut;

        public Sdf At(float x, float y, float s) { ox = x; oy = y; sc = s; return this; }
        public Sdf Add() { cut = false; return this; }
        public Sdf Cut() { cut = true; return this; }
        float X(float x) => ox + x * sc;
        float Y(float y) => oy + y * sc;
        void Push(Op o) { o.cut = cut; ops.Add(o); }

        public Sdf Circle(float x, float y, float r, float sw = 0f)
        { Push(new Op { type = OpCircle, a = X(x), b = Y(y), c = r * sc, sw = sw * sc }); return this; }

        public Sdf Seg(float x0, float y0, float x1, float y1, float w)
        { Push(new Op { type = OpSeg, a = X(x0), b = Y(y0), c = X(x1), d = Y(y1), e = w * 0.5f * sc }); return this; }

        public Sdf Box(float x, float y, float hw, float hh, float rotDeg = 0f, float rad = 0f)
        { Push(new Op { type = OpBox, a = X(x), b = Y(y), c = hw * sc, d = hh * sc, e = rotDeg * Mathf.Deg2Rad, f = rad * sc }); return this; }

        public Sdf Poly(params float[] p)
        {
            int start = pts.Count;
            for (int i = 0; i + 1 < p.Length; i += 2) { pts.Add(X(p[i])); pts.Add(Y(p[i + 1])); }
            Push(new Op { type = OpPoly, p0 = start, pn = p.Length / 2 });
            return this;
        }

        public Sdf Ngon(float x, float y, float r, int n, float rotDeg = 0f)
        {
            var p = new float[n * 2];
            for (int i = 0; i < n; i++)
            {
                float a = (rotDeg + 90f + i * 360f / n) * Mathf.Deg2Rad;
                p[i * 2] = x + Mathf.Cos(a) * r; p[i * 2 + 1] = y + Mathf.Sin(a) * r;
            }
            return Poly(p);
        }

        /// A stroked arc from a0 to a1 degrees, counter-clockwise.
        public Sdf Arc(float x, float y, float r, float a0, float a1, float w)
        { Push(new Op { type = OpArc, a = X(x), b = Y(y), c = r * sc, d = a0 * Mathf.Deg2Rad, e = a1 * Mathf.Deg2Rad, f = w * 0.5f * sc }); return this; }

        /// An ellipse RING of stroke width w.
        public Sdf Ellipse(float x, float y, float ra, float rb, float rotDeg, float w)
        { Push(new Op { type = OpEllipse, a = X(x), b = Y(y), c = ra * sc, d = rb * sc, e = rotDeg * Mathf.Deg2Rad, f = w * 0.5f * sc }); return this; }

        /// A solid arrowhead with its tip `size` ahead of (x, y) along dirDeg.
        public Sdf Arrow(float x, float y, float dirDeg, float size)
        {
            float a = dirDeg * Mathf.Deg2Rad, cx = Mathf.Cos(a), sy = Mathf.Sin(a);
            return Poly(x + cx * size, y + sy * size,
                        x - cx * size * 0.6f - sy * size * 0.8f, y - sy * size * 0.6f + cx * size * 0.8f,
                        x - cx * size * 0.6f + sy * size * 0.8f, y - sy * size * 0.6f - cx * size * 0.8f);
        }

        public float Sd(float sx, float sy)
        {
            float d = 1e9f;
            for (int i = 0; i < ops.Count; i++)
            {
                float di = SdOp(ops[i], sx, sy);
                d = ops[i].cut ? Mathf.Max(d, -di) : Mathf.Min(d, di);
            }
            return d;
        }

        float SdOp(Op o, float sx, float sy)
        {
            float d;
            switch (o.type)
            {
                case OpCircle:
                    d = Len(sx - o.a, sy - o.b) - o.c;
                    break;
                case OpSeg:
                {
                    float bax = o.c - o.a, bay = o.d - o.b, pax = sx - o.a, pay = sy - o.b;
                    float h = Mathf.Clamp01((pax * bax + pay * bay) / Mathf.Max(1e-6f, bax * bax + bay * bay));
                    d = Len(pax - bax * h, pay - bay * h) - o.e;
                    break;
                }
                case OpBox:
                {
                    float bc = Mathf.Cos(-o.e), bs = Mathf.Sin(-o.e);
                    float lx = (sx - o.a) * bc - (sy - o.b) * bs, ly = (sx - o.a) * bs + (sy - o.b) * bc;
                    float qx = Mathf.Abs(lx) - o.c + o.f, qy = Mathf.Abs(ly) - o.d + o.f;
                    d = Len(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - o.f;
                    break;
                }
                case OpPoly:
                {
                    int n = o.pn, b0 = o.p0;
                    float dd = Sq(sx - pts[b0]) + Sq(sy - pts[b0 + 1]);
                    float sgn = 1f;
                    for (int i = 0, j = n - 1; i < n; j = i, i++)
                    {
                        float vix = pts[b0 + i * 2], viy = pts[b0 + i * 2 + 1];
                        float ex = pts[b0 + j * 2] - vix, ey = pts[b0 + j * 2 + 1] - viy;
                        float wx = sx - vix, wy = sy - viy;
                        float h = Mathf.Clamp01((wx * ex + wy * ey) / Mathf.Max(1e-9f, ex * ex + ey * ey));
                        float bx = wx - ex * h, by = wy - ey * h;
                        dd = Mathf.Min(dd, bx * bx + by * by);
                        bool c1 = sy >= viy, c2 = sy < pts[b0 + j * 2 + 1], c3 = ex * wy > ey * wx;
                        if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) sgn = -sgn;
                    }
                    d = sgn * Mathf.Sqrt(dd);
                    break;
                }
                case OpArc:
                {
                    float dx = sx - o.a, dy = sy - o.b;
                    float ang = Mathf.Atan2(dy, dx);
                    float span = o.e - o.d;
                    float rel = ang - o.d;
                    rel -= Mathf.Floor(rel / (2f * Mathf.PI)) * 2f * Mathf.PI;
                    if (rel <= span) d = Mathf.Abs(Len(dx, dy) - o.c) - o.f;
                    else
                    {
                        float e0x = o.a + Mathf.Cos(o.d) * o.c, e0y = o.b + Mathf.Sin(o.d) * o.c;
                        float e1x = o.a + Mathf.Cos(o.e) * o.c, e1y = o.b + Mathf.Sin(o.e) * o.c;
                        d = Mathf.Min(Len(sx - e0x, sy - e0y), Len(sx - e1x, sy - e1y)) - o.f;
                    }
                    break;
                }
                case OpEllipse:
                {
                    float ec = Mathf.Cos(-o.e), es = Mathf.Sin(-o.e);
                    float lx = (sx - o.a) * ec - (sy - o.b) * es, ly = (sx - o.a) * es + (sy - o.b) * ec;
                    float k0 = Len(lx / o.c, ly / o.d), k1 = Len(lx / (o.c * o.c), ly / (o.d * o.d));
                    d = Mathf.Abs(k1 > 1e-6f ? k0 * (k0 - 1f) / k1 : -Mathf.Min(o.c, o.d)) - o.f;
                    break;
                }
                default: d = 1e9f; break;
            }
            if (o.sw > 0f) d = Mathf.Abs(d) - o.sw * 0.5f;
            return d;
        }

        static float Len(float x, float y) => Mathf.Sqrt(x * x + y * y);
        static float Sq(float x) => x * x;
    }

    // ---------------------------------------------------------------------------------------------
    // The chip: a self-updating status icon (+ badges) for any ship row or header
    // ---------------------------------------------------------------------------------------------

    /// A status icon for `u` under `parent`, `size` px square, with up to two badges on its right edge and a
    /// hover tooltip (Describe). With `layout`, it carries a LayoutElement for a layout group; otherwise the
    /// caller positions the returned RectTransform. Updates itself four times a second; no per-frame work.
    public static RectTransform Chip(Transform parent, Unit u, float size, bool layout = true)
    {
        var go = UIFactory.NewUI(parent, "ShipStatus");
        var rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(size, size);
        if (layout)
        {
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = le.minWidth = size; le.preferredHeight = le.minHeight = size; le.flexibleWidth = 0f;
        }
        var main = Img(go.transform, "State", size, new Vector2(0.5f, 0.5f), Vector2.zero);
        main.raycastTarget = true;   // the tooltip; clicks still reach the row's Button (no click handler here)
        float bs = Mathf.Max(7f, Mathf.Round(size * 0.5f));
        var b0 = Img(go.transform, "Badge0", bs, new Vector2(1f, 1f), new Vector2(bs * 0.15f, bs * 0.1f));
        var b1 = Img(go.transform, "Badge1", bs, new Vector2(1f, 0f), new Vector2(bs * 0.15f, -bs * 0.1f));
        var chip = go.AddComponent<ShipStatusChip>();
        chip.Init(u, main, b0, b1);
        return rt;
    }

    static RawImage Img(Transform parent, string name, float size, Vector2 anchor, Vector2 pos)
    {
        var go = UIFactory.NewUI(parent, name);
        if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
        var img = go.AddComponent<RawImage>();
        img.raycastTarget = false;
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(size, size);
        rt.anchoredPosition = pos;
        img.enabled = false;
        return img;
    }
}

/// See ShipStatusIcons.Chip.
public class ShipStatusChip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    Unit unit;
    RawImage main, b0, b1;
    ShipState shown = ShipState.None, shown0 = ShipState.None, shown1 = ShipState.None;
    float nextAt;
    bool hovering;

    public void Init(Unit u, RawImage mainImg, RawImage badge0, RawImage badge1)
    {
        unit = u; main = mainImg; b0 = badge0; b1 = badge1;
        nextAt = 0f;
        Refresh();
    }

    void Update()
    {
        if (Time.unscaledTime < nextAt) return;
        Refresh();
    }

    void Refresh()
    {
        nextAt = Time.unscaledTime + 0.25f;
        if (unit == null || main == null) return;
        var s = ShipStatusIcons.Evaluate(unit);
        if (s.state != shown) { shown = s.state; Set(main, ShipStatusIcons.Icon(s.state)); }
        if (s.badge0 != shown0) { shown0 = s.badge0; Set(b0, ShipStatusIcons.BadgeIcon(s.badge0)); }
        if (s.badge1 != shown1) { shown1 = s.badge1; Set(b1, ShipStatusIcons.BadgeIcon(s.badge1)); }
    }

    static void Set(RawImage img, Texture2D t)
    {
        if (img == null) return;
        img.texture = t;
        img.enabled = t != null;
    }

    public void OnPointerEnter(PointerEventData e)
    {
        if (unit == null) return;
        hovering = true;
        TooltipManager.Instance.ShowAtCursorDelayed(ShipStatusIcons.Describe(unit));
    }

    public void OnPointerExit(PointerEventData e)
    {
        if (!hovering) return;
        hovering = false;
        TooltipManager.Instance.Hide();
    }

    void OnDisable()
    {
        if (!hovering) return;
        hovering = false;
        TooltipManager.HideIfAlive();
    }
}

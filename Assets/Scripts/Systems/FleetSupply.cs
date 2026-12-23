using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FLEET SUPPLY — why a fleet cannot stay out forever (2026-12-18)
//
// "Fleets cannot stay out forever; they return to resupply. Split into two parts, kept simple:
//    Combat supply: ammunition and repair materials. Ammo uses the most.
//    Crew supply: food, fuel and other crew needs."   [Raptok, docs/decisions-2026-12-18b.md answer 4]
//
// Two numbers per warship, 0..1, stored as the share USED (Unit.crewSupplyUsed / combatSupplyUsed) so a
// new ship and every save written before this reads 0 = full. A fleet's (or a battle side's) supply is the
// hull-weighted mean of its ships (GroupCrew / GroupCombat / SideFraction).
//
// WHO CARRIES IT: armed, mobile ships (BaseAttack > 0, not a station). Survey, colony and cargo hulls are
// left out on purpose: exploring far from home is their job, and a supply clock on them would be a chore.
//
// WHERE A SHIP IS (re-evaluated twice a real second, applied every tick on game days):
//   SUPPLIED   stopped at one of its owner's settled worlds, or within reach of a friendly station (26) or a
//              stocked supply carrier (14) — the same places Magazines rearms. Refills both.
//   FRIENDLY   in a star system its owner holds, or near a friendly station / carrier while under way.
//              Nothing drains, nothing refills.
//   AWAY       anywhere else. Crew supply drains; faster while moving.
//
// THE NUMBERS (game days; 1 day = 1 second at 1x)
//   crew drain, away and stopped ........ 1/720 a day   (about two years on station)
//   crew drain, away and moving ......... x2 = 1/360 a day (a year under way; early sublight trips to the next system take 60-125 days, so a full fleet can go, hold a while and come home)
//   combat drain, ordnance .............. 25% per full magazine fired (about four magazines away from home)
//   combat drain, energy mounts ......... 1.5% per full capacitor fired (coolant, wear)
//   combat drain, field repair .......... 50% per full hull mended out of supply (ShipRepair Source.Field)
//   refill when SUPPLIED ................ crew +25%/day, combat +10%/day
//   a supply carrier pays a quarter of what it hands out from its own stock, and stops handing out below 15%
//
// WHAT LOW SUPPLY DOES (below LowAt = 25%, scaling to the full effect at 0):
//   combat: main-gun cooldowns x1 -> x1.6 (point defence is untouched: a fleet out of supply can still
//           defend itself), no field repairs, no rearming magazines from the holds.
//   crew:   travel speed x1 -> x0.6, morale: attack x1 -> x0.8.
// The player is told once when a ship drops below 25% (one notice per tick, naming the ships), the roster and
// fleet window draw both bars, and rival warships break off for their nearest settled world (RivalTactics).
//
// Saved: the two Used numbers on UnitDTO (crewUsed, combatUsed; missing = full). Everything else is runtime.
// Battle HUD hook: SideFraction(ships) is the green supply bar under each side's health bar
// (docs/decisions-2026-12-18.md item 7), ready for the battle instance to read.
// ============================================================================================
public static class FleetSupply
{
    // ---- tuning ----
    public const float LowAt = 0.25f;
    public const float CrewDrainPerDay = 1f / 720f;   // 2026-12-18 tuned: 1/240 emptied a fleet before it reached the next system
    public const float MovingDrainMult = 2f;
    public const float OrdnancePerMagazine = 0.25f;
    public const float EnergyPerCapacitor = 0.015f;
    public const float RepairPerHull = 0.5f;
    public const float CrewRefillPerDay = 0.25f;
    public const float CombatRefillPerDay = 0.10f;
    public const float CarrierShare = 0.25f;
    public const float CarrierMinStock = 0.15f;
    /// The AI turns for home below this, and goes back out once both are at least TopUpAt.
    public const float ReturnAt = 0.2f, TopUpAt = 0.8f;

    public enum State { Supplied, Friendly, Away }

    struct Entry { public State state; public Unit via; }
    static readonly Dictionary<Unit, Entry> cache = new Dictionary<Unit, Entry>();
    static readonly HashSet<Unit> warnedCrew = new HashSet<Unit>(), warnedCombat = new HashSet<Unit>();
    static readonly List<Unit> newlyLow = new List<Unit>();
    static float evalIn;

    // ============================================================================================
    // READING IT
    // ============================================================================================

    /// Does this ship carry fleet supply at all? (armed and mobile)
    /// Operational endurance multiplier from Fleet Supply Modules (2026-12-23): each module roughly doubles
    /// how long the ship lasts away from resupply, so the crew-supply drain is divided by this.
    public static float Endurance(Unit u)
    {
        var st = u != null ? u.BuiltStats : null;
        return st != null && st.supplyStore > 0f ? 1f + st.supplyStore : 1f;
    }

    public static bool Uses(Unit u)
        => u != null && !u.IsDestroyed && u.Info != null && !u.Info.isStation && u.BaseAttack > 0;

    public static float Crew(Unit u) => Uses(u) ? Mathf.Clamp01(1f - u.crewSupplyUsed) : 1f;
    public static float Combat(Unit u) => Uses(u) ? Mathf.Clamp01(1f - u.combatSupplyUsed) : 1f;

    public static bool CrewLow(Unit u) => Uses(u) && Crew(u) < LowAt;
    public static bool CombatLow(Unit u) => Uses(u) && Combat(u) < LowAt;

    /// 0 at LowAt and above, rising to 1 at empty.
    static float Shortfall(float f) => f >= LowAt ? 0f : Mathf.Clamp01((LowAt - f) / LowAt);

    /// Main-gun cooldown multiplier (CombatManager). 1 above LowAt, 1.6 at empty.
    public static float CooldownMult(Unit u) => Uses(u) ? 1f + 0.6f * Shortfall(Combat(u)) : 1f;

    /// Strategic travel speed multiplier (Unit.TravelSpeed). 1 above LowAt, 0.6 at empty.
    public static float SpeedMult(Unit u) => Uses(u) ? 1f - 0.4f * Shortfall(Crew(u)) : 1f;

    /// Morale: attack multiplier (Unit.EffectiveAttack). 1 above LowAt, 0.8 at empty.
    public static float MoraleMult(Unit u) => Uses(u) ? 1f - 0.2f * Shortfall(Crew(u)) : 1f;

    /// May this ship mend in the field (ShipRepair Source.Field)? Not with its repair stores low.
    public static bool FieldRepairAllowed(Unit u) => !Uses(u) || Combat(u) >= LowAt;

    /// May magazines be refilled from the ship's own holds, away from supply? (Magazines)
    public static bool HoldsHaveAmmo(Unit u) => !Uses(u) || Combat(u) > 0.001f;

    public static State StateOf(Unit u)
        => u != null && cache.TryGetValue(u, out var e) ? e.state : State.Away;

    /// AI: should this ship break off for supply?
    public static bool NeedsResupply(Unit u) => Uses(u) && (Crew(u) < ReturnAt || Combat(u) < ReturnAt);

    /// AI: is a ship that broke off for supply full enough to go back out?
    public static bool ToppedUp(Unit u) => !Uses(u) || (Crew(u) >= TopUpAt && Combat(u) >= TopUpAt);

    // ---- groups ----

    /// Hull-weighted mean crew supply of the ships that carry it, or -1 when none does.
    public static float GroupCrew(IReadOnlyList<Unit> ships) => Mean(ships, 0);
    /// Hull-weighted mean combat supply of the ships that carry it, or -1 when none does.
    public static float GroupCombat(IReadOnlyList<Unit> ships) => Mean(ships, 1);

    /// THE BATTLE HUD'S GREEN BAR: one side's supply, 0..1 — the hull-weighted mean of each ship's lower
    /// supply (crew or combat), so a side that is out of either reads as out. -1 when no ship on the side
    /// carries supply (draw no bar). [decisions-2026-12-18 item 7: "a green supply bar under it"]
    public static float SideFraction(IReadOnlyList<Unit> ships) => Mean(ships, 2);

    static float Mean(IReadOnlyList<Unit> ships, int which)
    {
        if (ships == null) return -1f;
        float have = 0f, weight = 0f;
        for (int i = 0; i < ships.Count; i++)
        {
            var u = ships[i];
            if (!Uses(u)) continue;
            float w = Mathf.Max(1f, u.EffectiveHealth);
            float v = which == 0 ? Crew(u) : which == 1 ? Combat(u) : Mathf.Min(Crew(u), Combat(u));
            have += v * w; weight += w;
        }
        return weight <= 0f ? -1f : Mathf.Clamp01(have / weight);
    }

    /// How many ships in the group are below LowAt on either.
    public static int LowCount(IReadOnlyList<Unit> ships)
    {
        int n = 0;
        if (ships == null) return 0;
        for (int i = 0; i < ships.Count; i++) if (CrewLow(ships[i]) || CombatLow(ships[i])) n++;
        return n;
    }

    public static Color CrewColour(float f) => f < LowAt ? new Color(0.90f, 0.35f, 0.28f) : new Color(0.86f, 0.74f, 0.46f);
    public static Color CombatColour(float f) => f < LowAt ? new Color(0.90f, 0.35f, 0.28f) : new Color(0.40f, 0.86f, 0.42f);

    /// Tooltip lines for one ship.
    public static string Report(Unit u)
    {
        if (!Uses(u)) return "";
        string where;
        switch (StateOf(u))
        {
            case State.Supplied: where = "<color=#7FD46A>resupplying</color>"; break;
            case State.Friendly: where = "in friendly space (holding)"; break;
            default: where = u.status == UnitStatus.Traveling ? "<color=#FFBF4D>away, under way (drains 3x)</color>" : "<color=#FFBF4D>away from supply</color>"; break;
        }
        float c = Combat(u), k = Crew(u);
        string s = $"Combat supply {c * 100f:F0}% · Crew supply {k * 100f:F0}% — {where}";
        if (c < LowAt) s += $"\n<color=#FF8A7A>Combat supply low: guns fire {1f / CooldownMult(u) * 100f:F0}% as fast, no field repairs.</color>";
        if (k < LowAt) s += $"\n<color=#FF8A7A>Crew supply low: speed {SpeedMult(u) * 100f:F0}%, morale (attack) {MoraleMult(u) * 100f:F0}%.</color>";
        return s;
    }

    /// Tooltip lines for a group (fleet window, roster).
    public static string GroupReport(IReadOnlyList<Unit> ships)
    {
        float c = GroupCombat(ships), k = GroupCrew(ships);
        if (c < 0f) return "";
        int low = LowCount(ships);
        return $"Combat supply {c * 100f:F0}% · Crew supply {k * 100f:F0}%" +
               (low > 0 ? $"\n<color=#FF8A7A>{low} ship(s) low on supply: return to a colony, a station or a supply carrier.</color>" : "") +
               "\n<color=#9FB4C8>Combat supply (ammunition, repair materials) drains with firing and field repairs. " +
               "Crew supply (food, fuel) drains away from friendly space, faster when moving. Both refill at your worlds, stations and supply carriers.</color>";
    }

    // ============================================================================================
    // SPENDING (called by Magazines and ShipRepair)
    // ============================================================================================

    /// A mount fired: `magazineShare` = the share of its magazine this trigger pull spent (ordnance), or
    /// `capacitorShare` = the share of the capacitor (energy).
    public static void OnFired(Unit u, float magazineShare, float capacitorShare)
    {
        if (!Uses(u)) return;
        float cost = magazineShare * OrdnancePerMagazine + capacitorShare * EnergyPerCapacitor;
        if (cost > 0f) u.combatSupplyUsed = Mathf.Min(1f, u.combatSupplyUsed + cost);
    }

    /// Hull mended in the field (a share of the maximum).
    public static void OnFieldRepair(Unit u, float hullShare)
    {
        if (!Uses(u) || hullShare <= 0f) return;
        u.combatSupplyUsed = Mathf.Min(1f, u.combatSupplyUsed + hullShare * RepairPerHull);
    }

    /// Fill a ship completely (Dev / a new ship / a refit).
    public static void FillUp(Unit u)
    {
        if (u == null) return;
        u.crewSupplyUsed = 0f; u.combatSupplyUsed = 0f;
        warnedCrew.Remove(u); warnedCombat.Remove(u);
    }

    // ============================================================================================
    // THE TICK — from Magazines.Tick (CombatManager.Update), scaled seconds = game days
    // ============================================================================================

    public static void Tick(float dtDays, IReadOnlyList<Unit> all, IReadOnlyList<Unit> suppliers)
    {
        if (dtDays <= 0f || all == null) return;

        evalIn -= Time.unscaledDeltaTime;
        bool rebuild = evalIn <= 0f;
        if (rebuild) { evalIn = 0.5f; cache.Clear(); }

        newlyLow.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            var u = all[i];
            if (!Uses(u)) continue;
            if (!cache.TryGetValue(u, out var e)) { e = Evaluate(u, suppliers); cache[u] = e; }

            switch (e.state)
            {
                case State.Supplied:
                {
                    float crew = Mathf.Min(u.crewSupplyUsed, CrewRefillPerDay * dtDays);
                    float combat = Mathf.Min(u.combatSupplyUsed, CombatRefillPerDay * dtDays);
                    var via = e.via;
                    if (via != null)
                    {
                        // A supply carrier hands out from its own stock, at a quarter of the cost.
                        if (via.IsDestroyed || Crew(via) < CarrierMinStock || Combat(via) < CarrierMinStock) break;
                        via.crewSupplyUsed = Mathf.Min(1f, via.crewSupplyUsed + crew * CarrierShare);
                        via.combatSupplyUsed = Mathf.Min(1f, via.combatSupplyUsed + combat * CarrierShare);
                    }
                    u.crewSupplyUsed -= crew;
                    u.combatSupplyUsed -= combat;
                    break;
                }
                case State.Away:
                {
                    float rate = CrewDrainPerDay * (u.status == UnitStatus.Traveling ? MovingDrainMult : 1f) / Endurance(u);
                    u.crewSupplyUsed = Mathf.Min(1f, u.crewSupplyUsed + rate * dtDays);
                    break;
                }
            }

            // ---- warnings: once when a ship crosses LowAt, re-armed when it is back above half ----
            if (u.owner == FactionManager.Player)
            {
                float k = Crew(u), c = Combat(u);
                if (k < LowAt) { if (warnedCrew.Add(u)) newlyLow.Add(u); }
                else if (k > 0.5f) warnedCrew.Remove(u);
                if (c < LowAt) { if (warnedCombat.Add(u) && !newlyLow.Contains(u)) newlyLow.Add(u); }
                else if (c > 0.5f) warnedCombat.Remove(u);
            }
        }

        if (newlyLow.Count > 0) Warn();
        if (rebuild) Prune();
    }

    static Entry Evaluate(Unit u, IReadOnlyList<Unit> suppliers)
    {
        var e = new Entry { state = State.Away };
        bool moving = u.status == UnitStatus.Traveling;
        var here = u.location;
        if (!moving && here != null && here.settled && here.owner != null && here.owner == u.owner)
        { e.state = State.Supplied; return e; }

        Vector3 p = CombatManager.PosOf(u);
        bool nearFriend = false;
        if (suppliers != null)
            for (int i = 0; i < suppliers.Count; i++)
            {
                var s = suppliers[i];
                if (s == null || s == u || s.IsDestroyed || s.owner != u.owner) continue;
                bool station = s.Info != null && s.Info.isStation;
                float reach = station ? Magazines.StationSupplyRange : Magazines.CarrierSupplyRange;
                if (Vector3.SqrMagnitude(CombatManager.PosOf(s) - p) > reach * reach) continue;
                nearFriend = true;
                if (moving || s.status == UnitStatus.Traveling) continue;
                if (station) { e.state = State.Supplied; e.via = null; return e; }
                if (Crew(s) >= CarrierMinStock && Combat(s) >= CarrierMinStock && e.via == null)
                { e.state = State.Supplied; e.via = s; }
            }
        if (e.state == State.Supplied) return e;
        if (nearFriend) { e.state = State.Friendly; return e; }

        var sys = ShipRoster.SystemOf(u);
        if (sys != null && sys.owner != null && sys.owner == u.owner) e.state = State.Friendly;
        return e;
    }

    static void Warn()
    {
        var names = new System.Text.StringBuilder();
        for (int i = 0; i < newlyLow.Count && i < 4; i++)
        {
            if (i > 0) names.Append(", ");
            names.Append(newlyLow[i].name);
        }
        if (newlyLow.Count > 4) names.Append($" and {newlyLow.Count - 4} more");
        string title = newlyLow.Count == 1 ? $"{newlyLow[0].name} is low on supply" : $"{newlyLow.Count} ships are low on supply";
        NotificationManager.Instance?.Push(title,
            $"{names}. Low combat supply slows the guns and stops field repairs; low crew supply slows the ships and hurts morale. " +
            "Return to a colony, a station or a supply carrier.",
            null, NotifKind.Danger);
    }

    static readonly List<Unit> gone = new List<Unit>();
    static void Prune()
    {
        gone.Clear();
        foreach (var u in warnedCrew) if (u == null || u.IsDestroyed) gone.Add(u);
        foreach (var u in warnedCombat) if (u == null || u.IsDestroyed) gone.Add(u);
        foreach (var u in gone) { warnedCrew.Remove(u); warnedCombat.Remove(u); }
    }

    /// A galaxy is being replaced (CombatManager.ResetAll via Magazines.ResetAll).
    public static void ResetAll()
    {
        cache.Clear(); warnedCrew.Clear(); warnedCombat.Clear(); newlyLow.Clear();
        evalIn = 0f;
    }
}

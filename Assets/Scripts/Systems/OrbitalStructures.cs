using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// ORBITAL STRUCTURES — where a station stands, and construction ships that build them (2026-12-10)
//
// "Either build between the planets, or build them on the orbit line." Every orbital structure (every
// station class, the Wormhole Gate and the Fling Beacon) can be put down by a CONSTRUCTION SHIP at a site
// the player places in a solar system:
//
//   FREE   — a fixed point in the system's plane, BETWEEN the planets: outside every planet's orbital lane
//            (its gravity well swept round its orbit, so no world ever runs into it), clear of the star and
//            of other structures. It holds that point in the system for good.
//   ORBIT  — snapped onto a planet's orbit line. It RIDES that orbit at a fixed phase offset from the planet
//            (degrees of orbit ahead of / behind it), so it circles the star with the world, keeping its
//            place on the line. It must sit outside the planet's own gravity well.
//   LEGACY — everything that existed before: stations built at a shipyard dock at a world (location ==
//            body) and keep doing exactly that. Nothing here touches them.
//
// A placed structure is an ordinary Unit (an isStation class) parked in open space; this class owns its
// PLACEMENT (keyed by the unit) and moves its parkPosition every frame for orbit riders. Ordering it to move
// (a tow) or docking it drops the placement — it is then an ordinary deployed station again.
//
// CONSTRUCTION: the player picks a structure on a construction ship (Inspector → ORBITAL CONSTRUCTION), places
// the site (OrbitalPlacementTool), and pays the price up front. Each assigned builder flies to the site (to
// where an orbit rider WILL be when it arrives), holds station beside it and adds its LABOR (Construction
// Bays, ShipDesignStats.labor; a catalogue Construction Ship counts as 1) per day. Work needed =
// UnitInfo.buildTime x TechEffects.BuildTimeMult labor-days. Cancelling refunds everything before work
// starts, half after. Dev Mode builds instantly. The finished structure appears at the site, placed.
//
// GATES / BEACONS: buildable only by an empire with the matching FTL method (PH_FTL_WORM / PH_FTL_FLING, or
// a twin). FtlStructures is the read API the FTL rules use. Rivals with the tech raise one of each in their
// main system now and then (abstract construction, no ships) — see TickRivals.
//
// SAVE: CoreSystemsDTO.orbital (OrbitalStructuresDTO). Absent in older saves → nothing placed, no sites: every
// existing station stays exactly where it was (LEGACY).
// ============================================================================================
public enum OrbitalPlaceMode { Legacy = 0, Free = 1, Orbit = 2 }

public class OrbitalPlacement
{
    public OrbitalPlaceMode mode;
    public StarSystemData system;
    /// ORBIT: the planet whose orbit line it rides.
    public CelestialBody parent;
    /// ORBIT: degrees of orbit (the ellipse's own angle) from the planet, signed, -180..180.
    public float phase;
    /// FREE: offset from the system centre (its pivot), world units.
    public Vector3 local;

    [System.NonSerialized] public OrbitController orbitCache;

    public OrbitalPlacement Copy()
        => new OrbitalPlacement { mode = mode, system = system, parent = parent, phase = phase, local = local };
}

public class OrbitalSite
{
    public class Builder
    {
        public Unit unit;
        public bool sent;          // we have ordered it to the site at least once
        public Vector3 sentTo;     // where we last sent it (a player redirect differs → it is released)
        public CelestialBody sentFrom;   // where it was docked when we sent it (still there = not yet left)
        public bool working;       // on station this frame
        public int slot;
    }

    public int id;
    public UnitType type;
    public Faction owner;
    public OrbitalPlacement place = new OrbitalPlacement();
    public float work, workNeeded;
    public int metalPaid, energyPaid;
    public readonly List<Builder> builders = new List<Builder>();

    public float Progress => workNeeded > 0f ? Mathf.Clamp01(work / workNeeded) : 1f;
    public UnitInfo Info => UnitDatabase.Get(type);
    public string Name => Info != null ? Info.name : type.ToString();

    /// Labor working right now (builders on station).
    public float LaborNow
    {
        get
        {
            float l = 0f;
            for (int i = 0; i < builders.Count; i++)
                if (builders[i].working) l += OrbitalStructures.LaborOf(builders[i].unit);
            return l;
        }
    }
}

public static class OrbitalStructures
{
    // ---- Rules ------------------------------------------------------------------------------------
    /// The cursor snaps onto an orbit line within this many screen pixels of it.
    public const float SnapPixels = 16f;
    /// Two structures (or sites) keep at least this far apart.
    public const float StructureGap = 2.5f;
    /// A builder within this distance of its site is on station and working.
    public const float WorkRange = 3.5f;
    /// Clearance from the star: its radius x this, plus StarMarginAdd.
    public const float StarMarginMult = 1.6f, StarMarginAdd = 3f;
    /// Extra room past a planet's gravity well for an orbit rider.
    public const float WellMargin = 0.5f;
    /// Rivals with the tech consider raising a gate / beacon this often (days).
    public const float RivalBuildDays = 90f;
    /// Cancelling a site after work started refunds this share.
    public const float LateRefund = 0.5f;

    static readonly Dictionary<Unit, OrbitalPlacement> placed = new Dictionary<Unit, OrbitalPlacement>();
    static readonly List<OrbitalSite> sites = new List<OrbitalSite>();
    static readonly Dictionary<int, float> rivalClock = new Dictionary<int, float>();
    static int nextSiteId = 1;

    /// Bumped whenever a site or placement is added or removed — for UI signatures and the site renderer.
    public static int Version { get; private set; }
    static void Changed() => Version++;

    public static IReadOnlyList<OrbitalSite> Sites => sites;

    public static bool IsPlaced(Unit u) => u != null && placed.ContainsKey(u);

    public static OrbitalPlacement PlacementOf(Unit u)
        => u != null && placed.TryGetValue(u, out var p) ? p : null;

    // ---- Who builds -------------------------------------------------------------------------------

    /// Labor a ship brings to a site: its design's Construction Bays (ShipDesignStats.labor), or 1 for a
    /// catalogue Construction Ship. 0 = not a builder.
    public static float LaborOf(Unit u)
    {
        if (u == null || u.IsDestroyed || u.Info == null || u.Info.isStation) return 0f;
        if (u.FromDesign)
        {
            var s = u.BuiltStats;
            if (s != null && s.labor > 0f) return s.labor;
        }
        return u.type == UnitType.ConstructionShip ? 1f : 0f;
    }

    public static bool IsBuilder(Unit u) => LaborOf(u) > 0f;

    /// The site this ship is assigned to, or null.
    public static OrbitalSite SiteOf(Unit u)
    {
        if (u == null) return null;
        for (int i = 0; i < sites.Count; i++)
            for (int k = 0; k < sites[i].builders.Count; k++)
                if (sites[i].builders[k].unit == u) return sites[i];
        return null;
    }

    public static bool IsWorking(Unit u)
    {
        if (u == null) return false;
        for (int i = 0; i < sites.Count; i++)
            for (int k = 0; k < sites[i].builders.Count; k++)
                if (sites[i].builders[k].unit == u) return sites[i].builders[k].working;
        return false;
    }

    // ---- What may be built --------------------------------------------------------------------------

    /// Every structure a construction ship can be asked for, in menu order.
    public static readonly UnitType[] Buildable =
    {
        UnitType.WormholeGate, UnitType.FlingBeacon,
        UnitType.RelayStation, UnitType.SupplyStation, UnitType.ResearchStation, UnitType.BattleStation,
        UnitType.DeepSpaceStation, UnitType.MultiStation, UnitType.HyperRelay, UnitType.TerraformStation,
        UnitType.MegaStation,
    };

    /// Has this owner got an FTL method (a twin counts)? The player through TechContent, rivals through
    /// their own research. Dev Mode: the player has everything.
    public static bool HasMethod(Faction f, string techId)
    {
        if (f == null || string.IsNullOrEmpty(techId)) return false;
        if (f == FactionManager.Player) return GameMode.DevMode || TechContent.Has(techId);
        if (FactionResearch.Has(f, techId)) return true;
        string twin = TechContent.TwinOf(techId);
        return twin != null && FactionResearch.Has(f, twin);
    }

    /// The tech a structure needs beyond the Empire Tech gate, or null.
    public static string TechFor(UnitType t)
        => t == UnitType.WormholeGate ? "PH_FTL_WORM" : t == UnitType.FlingBeacon ? "PH_FTL_FLING" : null;

    public static void PriceOf(UnitType t, out int metal, out int energy)
    {
        var info = UnitDatabase.Get(t);
        metal = info != null ? ColonyManager.DiscCost(info.costMetal) : 0;
        energy = info != null ? ColonyManager.DiscCost(info.costEnergy) : 0;
    }

    /// Labor-days of work a structure needs.
    public static float WorkFor(UnitType t)
    {
        var info = UnitDatabase.Get(t);
        return info != null ? Mathf.Max(1f, info.buildTime * TechEffects.BuildTimeMult) : 1f;
    }

    /// May this owner lay down a site for this structure now (tech, Empire Tech level, and — for the
    /// player — the price)?
    public static bool CanBuild(Faction owner, UnitType t, out string why)
    {
        why = null;
        var info = UnitDatabase.Get(t);
        if (owner == null || info == null || !info.isStation) { why = "not an orbital structure"; return false; }
        string tech = TechFor(t);
        if (tech != null && !HasMethod(owner, tech))
        {
            why = t == UnitType.WormholeGate ? "needs Wormhole Generators (the Wormhole FTL method)"
                                             : "needs Fling Beacons (the Fling Beacon FTL method)";
            return false;
        }
        bool player = owner == FactionManager.Player;
        if (player && !GameMode.DevMode && !info.constructionOnly && EmpireTech.Level < info.minEmpireLevel)
        {
            why = $"reach Empire Tech Level {info.minEmpireLevel} (yours: {EmpireTech.Level})";
            return false;
        }
        if (player && !GameMode.DevMode)
        {
            PriceOf(t, out int cm, out int ce);
            // A space structure: a Sylvan pays the ship share of its metal (SpeciesCosts).
            if (!PlayerEconomy.CanAfford(cm, ce, CostKind.Ship)) { why = $"need {SpeciesCosts.Words(cm, ce, CostKind.Ship)}"; return false; }
        }
        return true;
    }

    // ---- Geometry -----------------------------------------------------------------------------------

    public static Vector3 SystemCenter(StarSystemData s)
        => s == null ? Vector3.zero : (s.pivot != null ? s.pivot.position : s.galaxyPosition);

    /// The planet's live orbit (its OrbitController), or null when it is not drawn / has no orbit.
    public static OrbitController OrbitOf(CelestialBody b)
    {
        if (b == null || b.visualObject == null) return null;
        var oc = b.visualObject.GetComponent<OrbitController>();
        if (oc == null || oc.parentBody == null) return null;
        return oc;
    }

    static OrbitController CachedOrbit(OrbitalPlacement p)
    {
        if (p.parent == null || p.parent.visualObject == null) return null;
        var oc = p.orbitCache;
        if (oc == null || oc.gameObject != p.parent.visualObject || oc.parentBody == null)
        {
            oc = OrbitOf(p.parent);
            p.orbitCache = oc;
        }
        return oc;
    }

    static float SemiMinor(OrbitController oc)
        => oc.orbitRadius * Mathf.Sqrt(Mathf.Max(0.0001f, 1f - oc.eccentricity * oc.eccentricity));

    /// The orbit's own angle (degrees, the same parameter OrbitController advances) nearest a world point.
    public static float AngleOn(OrbitController oc, Vector3 world)
    {
        float a = Mathf.Max(0.001f, oc.orbitRadius), b = Mathf.Max(0.001f, SemiMinor(oc));
        Vector3 rel = world - oc.parentBody.position - Vector3.up * oc.verticalOffset;
        Vector3 local = Quaternion.Inverse(Quaternion.Euler(oc.inclination, 0f, 0f)) * rel;
        return Mathf.Atan2(local.z / b, local.x / a) * Mathf.Rad2Deg;
    }

    /// The world point on an orbit line at an orbit angle — the same formula OrbitController.UpdatePosition uses.
    public static Vector3 PointOn(OrbitController oc, float deg)
    {
        float a = oc.orbitRadius, b = SemiMinor(oc);
        float rad = deg * Mathf.Deg2Rad;
        Vector3 local = new Vector3(Mathf.Cos(rad) * a, 0f, Mathf.Sin(rad) * b);
        return oc.parentBody.position + Quaternion.Euler(oc.inclination, 0f, 0f) * local + Vector3.up * oc.verticalOffset;
    }

    /// Where a placement is right now. False when it can't be resolved (its planet isn't drawn).
    public static bool TryPosition(OrbitalPlacement p, out Vector3 pos)
        => TryPositionAt(p, 0f, out pos);

    /// Where a placement will be `seconds` from now (an orbit rider moves with its planet).
    public static bool TryPositionAt(OrbitalPlacement p, float seconds, out Vector3 pos)
    {
        pos = Vector3.zero;
        if (p == null) return false;
        if (p.mode == OrbitalPlaceMode.Orbit)
        {
            var oc = CachedOrbit(p);
            if (oc == null) return false;
            float ang = AngleOn(oc, p.parent.visualObject.transform.position) + p.phase
                      + oc.direction * oc.orbitSpeed * seconds;
            pos = PointOn(oc, ang);
            return true;
        }
        if (p.mode == OrbitalPlaceMode.Free)
        {
            if (p.system == null) return false;
            pos = SystemCenter(p.system) + p.local;
            return true;
        }
        return false;
    }

    /// "On Tarsis II's orbit, 40° ahead" / "Between the planets of Mirfak".
    public static string Describe(OrbitalPlacement p)
    {
        if (p == null) return "";
        if (p.mode == OrbitalPlaceMode.Orbit && p.parent != null)
        {
            int deg = Mathf.RoundToInt(Mathf.Abs(p.phase));
            var oc = CachedOrbit(p);
            int dir = oc != null ? oc.direction : 1;
            string side = (p.phase * dir) >= 0f ? "ahead of" : "behind";
            return $"On {p.parent.name}'s orbit, {deg}° {side} it";
        }
        if (p.mode == OrbitalPlaceMode.Free)
            return p.system != null ? $"Between the planets of {p.system.name}" : "In open space";
        return "Docked";
    }

    // ---- Placement rules ----------------------------------------------------------------------------

    /// Why a spot is refused. A code plus the name it concerns, so the placement preview can re-check every
    /// frame without building a string; Candidate.Why formats it when it is actually shown.
    public enum Problem { None, OutsideSystem, Unexplored, NearStar, InLane, InPath, NotAnOrbit, InWell, NearStructure, NearSite }

    public struct Candidate
    {
        public bool valid;
        public Problem problem;
        public string problemName;
        public OrbitalPlaceMode mode;
        public StarSystemData system;
        public CelestialBody parent;
        public float phase;
        public Vector3 world;

        public string Why
        {
            get
            {
                switch (problem)
                {
                    case Problem.OutsideSystem: return "Outside any solar system";
                    case Problem.Unexplored: return "Unexplored system";
                    case Problem.NearStar: return "Too close to the star";
                    case Problem.InLane: return $"In {problemName}'s orbital lane — build between the orbits, or on the line itself";
                    case Problem.InPath: return $"In the path of {problemName}";
                    case Problem.NotAnOrbit: return "Not a planet's orbit";
                    case Problem.InWell: return $"Inside {problemName}'s gravity well — slide further along its orbit";
                    case Problem.NearStructure: return $"Too close to {problemName}";
                    case Problem.NearSite: return $"Too close to the {problemName} site";
                    default: return valid ? "" : "Can't build there";
                }
            }
        }

        public OrbitalPlacement ToPlacement()
        {
            var p = new OrbitalPlacement { mode = mode, system = system, parent = parent, phase = phase };
            if (mode == OrbitalPlaceMode.Free) p.local = world - SystemCenter(system);
            return p;
        }
    }

    static StarSystemData SystemOfBody(CelestialBody b)
    {
        if (b == null) return null;
        if (b.system != null) return b.system;
        if (b.parentBody != null && b.parentBody.system != null) return b.parentBody.system;
        return SystemPresence.SystemOf(b);
    }

    /// A FREE point: between the planets of the system it lies in.
    public static Candidate EvaluateFree(Faction owner, Vector3 point)
    {
        var c = new Candidate { mode = OrbitalPlaceMode.Free, world = point };
        var sys = ShipRoster.SystemAt(point);
        c.system = sys;
        if (sys == null) { c.problem = Problem.OutsideSystem; return c; }
        if (owner == FactionManager.Player && !sys.visited && !GameMode.DevMode) { c.problem = Problem.Unexplored; return c; }

        Vector3 center = SystemCenter(sys);
        c.world.y = center.y;
        float dx = point.x - center.x, dz = point.z - center.z;
        float fromStar = Mathf.Sqrt(dx * dx + dz * dz);
        if (fromStar < OrbitSafety.StarRadius(sys.combinedStar) * StarMarginMult + StarMarginAdd)
        { c.problem = Problem.NearStar; return c; }

        foreach (var b in sys.bodies)
        {
            if (b == null || b.parentBody != null) continue;
            var oc = OrbitOf(b);
            if (oc == null) continue;
            Vector3 onLine = PointOn(oc, AngleOn(oc, point));
            float ox = point.x - onLine.x, oz = point.z - onLine.z;
            float d = Mathf.Sqrt(ox * ox + oz * oz);
            if (ZoomFieldRules.IsHost(b))
            {
                if (d < ZoomFieldRules.Radius(b))
                { c.problem = Problem.InLane; c.problemName = b.name; return c; }
            }
            else if (d < OrbitSafety.DiscRadius(b) + 1.5f)
            { c.problem = Problem.InPath; c.problemName = b.name; return c; }
        }

        if (Crowded(point, sys, out c.problem, out c.problemName)) return c;
        c.valid = true;
        return c;
    }

    /// On a planet's orbit line at an orbit angle: rides the orbit at a fixed phase from the planet.
    public static Candidate EvaluateOrbit(Faction owner, CelestialBody planet, float orbitAngle)
    {
        var c = new Candidate { mode = OrbitalPlaceMode.Orbit, parent = planet };
        var oc = OrbitOf(planet);
        if (oc == null || !ZoomFieldRules.IsHost(planet)) { c.problem = Problem.NotAnOrbit; return c; }
        var sys = SystemOfBody(planet);
        c.system = sys;
        if (sys == null) { c.problem = Problem.OutsideSystem; return c; }
        if (owner == FactionManager.Player && !sys.visited && !GameMode.DevMode) { c.problem = Problem.Unexplored; return c; }

        float planetAngle = AngleOn(oc, planet.visualObject.transform.position);
        c.phase = Mathf.DeltaAngle(planetAngle, orbitAngle);
        c.world = PointOn(oc, orbitAngle);

        Vector3 pp = planet.visualObject.transform.position;
        float dx = c.world.x - pp.x, dz = c.world.z - pp.z;
        if (Mathf.Sqrt(dx * dx + dz * dz) < ZoomFieldRules.Radius(planet) + WellMargin)
        { c.problem = Problem.InWell; c.problemName = planet.name; return c; }

        if (Crowded(c.world, sys, out c.problem, out c.problemName)) return c;
        c.valid = true;
        return c;
    }

    /// Is a point within StructureGap of a placed structure or a site in the same system?
    static bool Crowded(Vector3 point, StarSystemData sys, out Problem problem, out string near)
    {
        problem = Problem.None;
        near = null;
        float gap2 = StructureGap * StructureGap;
        foreach (var kv in placed)
        {
            if (kv.Value.system != sys) continue;
            Vector3 q = kv.Key.parkPosition;
            float dx = q.x - point.x, dz = q.z - point.z;
            if (dx * dx + dz * dz < gap2) { problem = Problem.NearStructure; near = kv.Key.name; return true; }
        }
        for (int i = 0; i < sites.Count; i++)
        {
            if (sites[i].place.system != sys) continue;
            if (!TryPosition(sites[i].place, out Vector3 q)) continue;
            float dx = q.x - point.x, dz = q.z - point.z;
            if (dx * dx + dz * dz < gap2) { problem = Problem.NearSite; near = sites[i].Name; return true; }
        }
        return false;
    }

    // ---- Sites --------------------------------------------------------------------------------------

    /// Lay down a site and assign builders to it. The player pays now. Null (with why) on failure.
    public static OrbitalSite PlaceSite(Faction owner, UnitType t, Candidate c, List<Unit> builders, out string why)
    {
        why = null;
        if (!c.valid) { why = c.Why; return null; }
        if (!CanBuild(owner, t, out why)) return null;

        int cm = 0, ce = 0;
        bool player = owner == FactionManager.Player;
        if (player && !GameMode.DevMode)
        {
            PriceOf(t, out cm, out ce);
            if (!PlayerEconomy.Spend(cm, ce, CostKind.Ship)) { why = $"need {SpeciesCosts.Words(cm, ce, CostKind.Ship)}"; return null; }
        }

        var site = new OrbitalSite
        {
            id = nextSiteId++, type = t, owner = owner, place = c.ToPlacement(),
            workNeeded = WorkFor(t), metalPaid = cm, energyPaid = ce,
        };
        sites.Add(site);
        if (builders != null)
            foreach (var u in builders) Assign(site, u);
        Changed();

        if (player && GameMode.DevMode) { Complete(site); return site; }

        if (player)
        {
            var nm = NotificationManager.Instance;
            if (nm != null)
                nm.Push($"{site.Name} site laid down", $"{Describe(site.place)}. " +
                    (site.builders.Count > 0 ? $"{site.builders.Count} construction ship(s) on the way."
                                             : "Send a construction ship to build it (Inspector → Orbital Construction)."),
                    null, NotifKind.Info);
        }
        return site;
    }

    /// Put a builder on a site (off any other site first). Ignored for ships that can't build.
    public static void Assign(OrbitalSite site, Unit u)
    {
        if (site == null || u == null || !IsBuilder(u) || u.owner != site.owner) return;
        Release(u);
        site.builders.Add(new OrbitalSite.Builder { unit = u, slot = site.builders.Count });
        Changed();
    }

    /// Take a ship off whatever site it is building. It stays where it is.
    public static void Release(Unit u)
    {
        if (u == null) return;
        for (int i = 0; i < sites.Count; i++)
            for (int k = sites[i].builders.Count - 1; k >= 0; k--)
                if (sites[i].builders[k].unit == u) { sites[i].builders.RemoveAt(k); Changed(); }
    }

    /// Abandon a site: a full refund before any work, LateRefund after.
    public static void Cancel(OrbitalSite site)
    {
        if (site == null || !sites.Contains(site)) return;
        float share = site.work > 0f ? LateRefund : 1f;
        if (site.owner == FactionManager.Player && (site.metalPaid > 0 || site.energyPaid > 0))
        {
            PlayerEconomy.Refund(site.metalPaid * share, site.energyPaid * share, CostKind.Ship);
            var nm = NotificationManager.Instance;
            if (nm != null)
                nm.Push($"{site.Name} site abandoned",
                    $"Refunded {SpeciesCosts.Words(Mathf.RoundToInt(site.metalPaid * share), Mathf.RoundToInt(site.energyPaid * share), CostKind.Ship)}.", null, NotifKind.Info);
        }
        sites.Remove(site);
        Changed();
    }

    static void Complete(OrbitalSite site)
    {
        var um = UnitManager.Instance;
        if (um == null) return;
        if (!TryPosition(site.place, out Vector3 pos)) pos = SystemCenter(site.place.system) + site.place.local;
        sites.Remove(site);

        var u = um.CreateUnit(site.type, site.owner, null);
        u.inSpace = true;
        u.status = UnitStatus.Idle;
        u.parkPosition = pos;
        placed[u] = site.place.Copy();
        Changed();
        um.NotifyUnitsChanged();
        VisibilityService.Apply(u);

        if (site.owner == FactionManager.Player)
        {
            var nm = NotificationManager.Instance;
            var built = u;
            if (nm != null)
                nm.Push($"{site.Name} complete", $"{u.name} is operational — {Describe(site.place)}.",
                    () => ShipSelect.Focus(built), NotifKind.Victory);
        }
    }

    /// Place an already-built structure (Dev, rivals). Drops any dock it had.
    public static void PlaceExisting(Unit u, OrbitalPlacement p)
    {
        if (u == null || p == null || p.mode == OrbitalPlaceMode.Legacy) return;
        if (u.location != null && u.location.units != null) u.location.units.Remove(u);
        u.location = null;
        u.inSpace = true;
        u.status = UnitStatus.Idle;
        placed[u] = p;
        if (TryPosition(p, out Vector3 pos)) u.parkPosition = pos;
        Changed();
    }

    // ---- Ticking ------------------------------------------------------------------------------------

    static bool unitsDirty = true;
    static bool subscribed;
    static UnitManager subscribedTo;
    static float orderTick;
    static readonly List<Unit> scratchRemove = new List<Unit>();
    static readonly HashSet<Unit> scratchLive = new HashSet<Unit>();
    static readonly List<Unit> scratchOne = new List<Unit>(1);

    static void MarkDirty() => unitsDirty = true;

    /// Every frame (OrbitalStructuresDriver): move orbit riders, run the builders, pay out work.
    public static void FrameTick(float dtDays)
    {
        var um = UnitManager.Instance;
        if (um == null) return;
        if (!subscribed || subscribedTo != um)
        {
            um.OnUnitsChanged += MarkDirty;
            subscribed = true; subscribedTo = um;
            unitsDirty = true;
        }

        if (unitsDirty) Prune(um);

        // Placed structures: ride the orbit / hold the point. A tow or a dock ends the placement.
        scratchRemove.Clear();
        foreach (var kv in placed)
        {
            var u = kv.Key;
            if (u == null || u.IsDestroyed || u.status == UnitStatus.Traveling || u.location != null)
            { scratchRemove.Add(u); continue; }
            if (TryPosition(kv.Value, out Vector3 pos)) { u.inSpace = true; u.parkPosition = pos; }
        }
        if (scratchRemove.Count > 0)
        {
            foreach (var u in scratchRemove) placed.Remove(u);
            Changed();
        }

        orderTick -= Time.unscaledDeltaTime;
        bool orders = orderTick <= 0f;
        if (orders) orderTick = 0.5f;

        for (int i = sites.Count - 1; i >= 0; i--)
        {
            var site = sites[i];
            if (!TryPosition(site.place, out Vector3 at)) continue;
            float labor = 0f;
            for (int k = site.builders.Count - 1; k >= 0; k--)
            {
                var b = site.builders[k];
                if (!RunBuilder(um, site, b, at, orders)) { site.builders.RemoveAt(k); Changed(); continue; }
                if (b.working) labor += LaborOf(b.unit);
            }
            if (labor > 0f && dtDays > 0f)
            {
                site.work += labor * dtDays;
                if (site.work >= site.workNeeded) Complete(site);
            }
        }

        if (dtDays > 0f) TickRivals(um, dtDays);
    }

    /// Drop placements and builders whose ships no longer exist, and sites whose system was deleted.
    static void Prune(UnitManager um)
    {
        unitsDirty = false;
        scratchLive.Clear();
        foreach (var u in um.Units) if (u != null) scratchLive.Add(u);

        scratchRemove.Clear();
        foreach (var kv in placed) if (!scratchLive.Contains(kv.Key)) scratchRemove.Add(kv.Key);
        foreach (var u in scratchRemove) placed.Remove(u);
        bool changed = scratchRemove.Count > 0;

        var g = SystemContext.Galaxy;
        for (int i = sites.Count - 1; i >= 0; i--)
        {
            var s = sites[i];
            if (g != null && s.place.system != null && !g.systems.Contains(s.place.system)) { sites.RemoveAt(i); changed = true; continue; }
            for (int k = s.builders.Count - 1; k >= 0; k--)
                if (!scratchLive.Contains(s.builders[k].unit)) { s.builders.RemoveAt(k); changed = true; }
        }
        if (changed) Changed();
    }

    /// One builder's frame. False = release it (the player gave it other orders, it can't get there...).
    static bool RunBuilder(UnitManager um, OrbitalSite site, OrbitalSite.Builder b, Vector3 at, bool orders)
    {
        var u = b.unit;
        b.working = false;
        if (u == null || u.IsDestroyed || u.owner != site.owner || !IsBuilder(u)) return false;

        if (u.status == UnitStatus.Traveling)
        {
            // Redirected by the player (a move we did not give): it has other work now.
            // Not yet sent: it finishes the trip it is on, then we send it.
            // Judged by the ORDER it is flying, not travelTo: a multi-leg FTL trip's travelTo is only the
            // current leg's end, which would read as a redirect.
            if (b.sent && !FlyingOurOrder(u, b.sentTo)) return false;
            return true;
        }
        // Docked somewhere ELSE after we sent it: the player parked it at a world. (Still at the world it
        // was sent from = the order was refused or is waiting on an FTL charge; it is retried / waited on.)
        if (b.sent && u.location != null && u.location != b.sentFrom) return false;

        Vector3 here = um.UnitPos(u);
        float dx = here.x - at.x, dz = here.z - at.z;
        if (u.location == null && dx * dx + dz * dz <= WorkRange * WorkRange)
        {
            // On station: hold beside the site, riding with it.
            b.working = true;
            float ang = (b.slot * 137.5f + 30f) * Mathf.Deg2Rad;
            float r = 1.1f + 0.35f * (b.slot % 3);
            u.inSpace = true;
            u.parkPosition = at + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
            return true;
        }

        if (!orders) return true;
        if (u.orders != null && u.orders.Count > 0 && b.sent) return true;   // something of the player's queued

        // Fly to where the site WILL be on arrival (an orbit rider keeps moving).
        Vector3 aim = at;
        if (site.place.mode == OrbitalPlaceMode.Orbit)
        {
            float t = 0f;
            for (int it = 0; it < 3; it++)
            {
                float dist = Vector3.Distance(here, aim);
                t = UnitManager.TravelTime(dist, Mathf.Max(1, u.Speed));
                if (!TryPositionAt(site.place, t, out aim)) { aim = at; break; }
            }
        }
        scratchOne.Clear();
        scratchOne.Add(u);
        if (!um.CanReachQuiet(scratchOne, aim))
        {
            if (u.owner == FactionManager.Player)
            {
                var nm = NotificationManager.Instance;
                if (nm != null)
                    nm.Push($"{u.name} can't reach the {site.Name} site", "Out of range, or the site is in another system and it has no FTL. It has been taken off the job.",
                        null, NotifKind.Danger);
            }
            return false;
        }
        b.sent = true;
        b.sentTo = aim;
        b.sentFrom = u.location;
        um.IssueMovePoint(scratchOne, aim, false, false);
        // The order may have been refused (FTL split): it is then not travelling and will be retried.
        return true;
    }

    /// Is this travelling ship still flying the move we gave it? Its current order is our point (orders[0]
    /// stays in the queue until arrival); with no order on record, fall back to where the leg ends.
    static bool FlyingOurOrder(Unit u, Vector3 sentTo)
    {
        if (u.orders != null && u.orders.Count > 0)
        {
            var o = u.orders[0];
            return o != null && o.isPoint && (o.point - sentTo).sqrMagnitude <= 4f;
        }
        return (u.travelTo - sentTo).sqrMagnitude <= 4f;
    }

    // ---- Rivals --------------------------------------------------------------------------------------

    static readonly float[] RivalPhases = { 45f, -45f, 75f, -75f, 110f, -110f, 150f, -150f, 180f };

    /// Rivals with Wormhole Generators / Fling Beacons raise one gate and one beacon in the system of their
    /// most populous world (abstract construction, every RivalBuildDays). Optional texture: the FtlStructures
    /// API answers for every faction whether or not this ever fires.
    static void TickRivals(UnitManager um, float dtDays)
    {
        if (SystemContext.Galaxy == null) return;
        foreach (var f in FactionManager.All)
        {
            if (f == null || f == FactionManager.Player || FactionAI.ProfileFor(f) == null) continue;
            rivalClock.TryGetValue(f.id, out float t);
            t += dtDays;
            if (t < RivalBuildDays) { rivalClock[f.id] = t; continue; }
            rivalClock[f.id] = 0f;

            bool gate = HasMethod(f, "PH_FTL_WORM"), beacon = HasMethod(f, "PH_FTL_FLING");
            if (!gate && !beacon) continue;

            CelestialBody best = null;
            foreach (var b in SystemContext.AllBodies())
                if (b != null && b.owner == f && b.settled && ZoomFieldRules.IsHost(b) && OrbitOf(b) != null
                    && (best == null || b.population > best.population)) best = b;
            if (best == null) continue;
            var sys = SystemOfBody(best);
            if (sys == null) continue;

            UnitType want;
            if (gate && FtlStructures.GatesIn(sys, f.id) == 0) want = UnitType.WormholeGate;
            else if (beacon && FtlStructures.BeaconsIn(sys, f.id) == 0) want = UnitType.FlingBeacon;
            else continue;

            var oc = OrbitOf(best);
            float planetAngle = AngleOn(oc, best.visualObject.transform.position);
            foreach (float ph in RivalPhases)
            {
                var c = EvaluateOrbit(f, best, planetAngle + ph);
                if (!c.valid) continue;
                var u = um.CreateUnit(want, f, null);
                PlaceExisting(u, c.ToPlacement());
                um.NotifyUnitsChanged();
                VisibilityService.Apply(u);
                break;
            }
        }
    }

    // ---- Lifecycle and saves -------------------------------------------------------------------------

    public static void Reset()
    {
        placed.Clear();
        sites.Clear();
        rivalClock.Clear();
        nextSiteId = 1;
        unitsDirty = true;
        OrbitalStructuresDriver.ResetClock();
        Changed();
    }

    public static OrbitalStructuresDTO Export()
    {
        var d = new OrbitalStructuresDTO { nextSiteId = nextSiteId };
        var g = SystemContext.Galaxy;
        foreach (var kv in placed)
        {
            if (kv.Key == null || kv.Value == null) continue;
            var p = kv.Value;
            d.placed.Add(new OrbitalPlacementDTO
            {
                unitId = kv.Key.id, mode = (int)p.mode, sys = g != null && p.system != null ? g.systems.IndexOf(p.system) : -1,
                body = p.parent != null ? p.parent.id : -1, phase = p.phase, lx = p.local.x, ly = p.local.y, lz = p.local.z,
            });
        }
        foreach (var s in sites)
        {
            var p = s.place;
            var sd = new OrbitalSiteDTO
            {
                id = s.id, type = (int)s.type, owner = s.owner != null ? s.owner.id : 0, mode = (int)p.mode,
                sys = g != null && p.system != null ? g.systems.IndexOf(p.system) : -1,
                body = p.parent != null ? p.parent.id : -1, phase = p.phase, lx = p.local.x, ly = p.local.y, lz = p.local.z,
                work = s.work, need = s.workNeeded, metal = s.metalPaid, energy = s.energyPaid,
            };
            foreach (var b in s.builders) if (b.unit != null) sd.builders.Add(b.unit.id);
            d.sites.Add(sd);
        }
        foreach (var kv in rivalClock) { d.rivalIds.Add(kv.Key); d.rivalClock.Add(kv.Value); }
        return d;
    }

    /// After units and the galaxy are restored. Null (an older save) = nothing placed, no sites.
    public static void Import(OrbitalStructuresDTO d)
    {
        Reset();
        if (d == null) return;
        var um = UnitManager.Instance;
        var g = SystemContext.Galaxy;
        var units = new Dictionary<int, Unit>();
        if (um != null) foreach (var u in um.Units) if (u != null) units[u.id] = u;
        var bodies = new Dictionary<int, CelestialBody>();
        foreach (var b in SystemContext.AllBodies()) if (b != null) bodies[b.id] = b;

        if (d.placed != null)
            foreach (var pd in d.placed)
            {
                if (pd == null || !units.TryGetValue(pd.unitId, out var u)) continue;
                var p = Restore(pd.mode, pd.sys, pd.body, pd.phase, new Vector3(pd.lx, pd.ly, pd.lz), g, bodies);
                if (p == null) continue;
                placed[u] = p;
                u.location = null;
                u.inSpace = true;
            }
        if (d.sites != null)
            foreach (var sd in d.sites)
            {
                if (sd == null || !System.Enum.IsDefined(typeof(UnitType), sd.type)) continue;
                var p = Restore(sd.mode, sd.sys, sd.body, sd.phase, new Vector3(sd.lx, sd.ly, sd.lz), g, bodies);
                if (p == null) continue;
                var site = new OrbitalSite
                {
                    id = sd.id, type = (UnitType)sd.type, owner = FactionManager.Get(sd.owner) ?? FactionManager.Player,
                    place = p, work = sd.work, workNeeded = sd.need > 0f ? sd.need : WorkFor((UnitType)sd.type),
                    metalPaid = sd.metal, energyPaid = sd.energy,
                };
                if (sd.builders != null)
                    foreach (int id in sd.builders)
                        if (units.TryGetValue(id, out var bu) && IsBuilder(bu))
                            site.builders.Add(new OrbitalSite.Builder { unit = bu, slot = site.builders.Count });
                sites.Add(site);
            }
        nextSiteId = Mathf.Max(1, d.nextSiteId);
        foreach (var s in sites) nextSiteId = Mathf.Max(nextSiteId, s.id + 1);
        if (d.rivalIds != null && d.rivalClock != null)
            for (int i = 0; i < d.rivalIds.Count && i < d.rivalClock.Count; i++) rivalClock[d.rivalIds[i]] = d.rivalClock[i];
        Changed();
    }

    static OrbitalPlacement Restore(int mode, int sysIndex, int bodyId, float phase, Vector3 local,
                                    Galaxy g, Dictionary<int, CelestialBody> bodies)
    {
        var m = (OrbitalPlaceMode)mode;
        var p = new OrbitalPlacement { mode = m, phase = phase, local = local };
        if (g != null && sysIndex >= 0 && sysIndex < g.systems.Count) p.system = g.systems[sysIndex];
        if (m == OrbitalPlaceMode.Orbit)
        {
            if (bodyId < 0) return null;
            // Body ids are per SYSTEM in a galaxy (UnitManager.Resolve): look in the saved system first; the
            // flat map is only the fallback for a single-system game or a missing system index.
            CelestialBody b = null;
            if (p.system != null)
            {
                foreach (var sb in p.system.AllBodies()) if (sb != null && sb.id == bodyId) { b = sb; break; }
            }
            else bodies.TryGetValue(bodyId, out b);
            if (b == null) return null;
            p.parent = b;
            if (p.system == null) p.system = SystemOfBody(b);
            return p;
        }
        if (m == OrbitalPlaceMode.Free) return p.system != null ? p : null;
        return null;
    }
}

[System.Serializable]
public class OrbitalPlacementDTO
{
    public int unitId;
    public int mode;
    public int sys = -1;
    public int body = -1;
    public float phase, lx, ly, lz;
}

[System.Serializable]
public class OrbitalSiteDTO
{
    public int id;
    public int type;
    public int owner;
    public int mode;
    public int sys = -1;
    public int body = -1;
    public float phase, lx, ly, lz, work, need;
    public int metal, energy;
    public List<int> builders = new List<int>();
}

[System.Serializable]
public class OrbitalStructuresDTO
{
    public List<OrbitalPlacementDTO> placed = new List<OrbitalPlacementDTO>();
    public List<OrbitalSiteDTO> sites = new List<OrbitalSiteDTO>();
    public int nextSiteId = 1;
    public List<int> rivalIds = new List<int>();
    public List<float> rivalClock = new List<float>();
}

/// Advances OrbitalStructures every frame on game time. Created by GameBootstrap.
public class OrbitalStructuresDriver : MonoBehaviour
{
    public static OrbitalStructuresDriver Instance;
    double lastDay = -1;
    const float MaxStepDays = 2f;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("OrbitalStructures");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<OrbitalStructuresDriver>();
    }

    /// After a load the calendar jumps; don't pay that jump out as construction work.
    public static void ResetClock() { if (Instance != null) Instance.lastDay = -1; }

    static readonly PerfSection PerfUpdate = PerfProbe.Section("OrbitalStructuresDriver.Update");   // PerfOverlay / Unity Profiler
    void Update()
    {
        using var perf = PerfUpdate.Measure();
        if (GameManager.Instance != null && GameManager.Instance.IsGenerating) { lastDay = -1; return; }
        double now = GameCalendar.TotalDays;
        float dt = 0f;
        if (lastDay >= 0 && now >= lastDay) dt = Mathf.Min((float)(now - lastDay), MaxStepDays);
        lastDay = now;
        OrbitalStructures.FrameTick(dt);
    }
}

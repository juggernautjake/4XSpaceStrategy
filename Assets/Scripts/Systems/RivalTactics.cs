using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// RIVAL TACTICS (2026-12-14) — rival warships fly and fight like their race (RaceDoctrine)
//
// CombatManager fires the guns wherever ships happen to be; until now a rival's garrison sat docked at
// its worlds and every race fought identically. This is the layer that decides WHERE a rival ship puts
// itself, once a second, through the same move orders the player uses (UnitManager.IssueMovePoint /
// IssueMove), so there is still only one movement system:
//
//   HOLD      stay at the world it guards; turn only on a hostile inside reach of that world  (Sylvans)
//   ENGAGE    close to the doctrine's range on the most dangerous contact and hold there      (Terrans)
//   CHARGE    drive straight in to brawling range                                             (Pyrothians)
//   KITE      keep at the edge of reach, backing off toward home when pressed                 (Cryithn, with long guns)
//   ENCIRCLE  each ship takes its own bearing round the contact, so the shoal surrounds it    (Aquarii, with numbers)
//   AMBUSH    stay put and hold fire until the enemy is close (CombatManager asks HoldingFire) (Cryithn, before long guns)
//
// and for every stance: a ship below its race's withdraw line (RaceDoctrine.RetreatAt) breaks off for
// the safest world its faction holds; a ship never chases further than its PursueRange from its post,
// and with nothing in sight for a while it goes back to its post.
//
// RAIDS (TickDays, from CoreSystems): a faction at war with the player, past a grace period, now and then
// sends a WAR-BAND from its garrison at the player's nearest world — often for brash races, rarely for
// patient ones, and the calculating races only when the band outguns what defends the target. The band
// fights there with its race's tactics, then goes home. The player is told when one sets out.
//
// Runtime-only state (posts, raids): after a load, ships simply take the world they're at as their post.
// `Enabled` lets the battle simulator switch the whole layer off for clean mirror tests.
// ============================================================================================
public class RivalTactics : MonoBehaviour
{
    public static RivalTactics Instance;
    public static bool Enabled = true;

    const float ThinkInterval = 1f;
    const float ReorderCooldown = 3f;     // a ship isn't re-ordered more often than this
    const float ReturnAfter = 8f;         // seconds with nothing in sight before going back to its post
    const float RaidGraceDays = 120f;     // no raids in a game's opening months
    const float RaidMinDays = 45f, RaidMaxDays = 180f;
    const float RaidLingerDays = 12f;     // a band at its target with nothing left to fight goes home after this

    class Post
    {
        public CelestialBody home;        // where it stands guard (or the raid's target while raiding)
        public float quietFor;            // seconds with no contact
        public float nextOrder;           // Time.time when it may be re-ordered
        public bool retreating;
        public int raidId;                // 0 = not raiding
        public bool sprung;               // 2026-12-14: an ambush that has opened fire stays open on this contact
    }

    class Raid
    {
        public int id; public Faction f; public CelestialBody target, home; public float arrivedDays = -1f;
        public Faction targetOwner;   // who held the target when the band set out (2026-12-19: rivals are targets too)
        public readonly List<Unit> band = new List<Unit>();
    }

    static readonly Dictionary<Unit, Post> posts = new Dictionary<Unit, Post>();
    static readonly Dictionary<int, float> raidClock = new Dictionary<int, float>();
    static readonly List<Raid> raids = new List<Raid>();
    static int nextRaidId = 1;

    // CombatManager reads these: who is holding fire in ambush, and who each faction is already shooting.
    static readonly HashSet<Unit> ambushing = new HashSet<Unit>();

    float thinkIn;
    readonly List<Unit> scratch = new List<Unit>();
    readonly List<Unit> one = new List<Unit>(1);
    readonly Dictionary<Unit, int> encircleSlot = new Dictionary<Unit, int>();
    readonly Dictionary<Unit, int> encircleCount = new Dictionary<Unit, int>();

    static readonly PerfSection PerfThink = PerfProbe.Section("RivalTactics.Think");

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("RivalTactics").AddComponent<RivalTactics>();
    }

    void Awake() { Instance = this; }

    public static void Reset()
    {
        posts.Clear(); raidClock.Clear(); raids.Clear(); ambushing.Clear(); nextRaidId = 1;
    }

    /// Is this ship holding fire in ambush right now? (CombatManager, before it fires.)
    public static bool HoldingFire(Unit u) => Enabled && u != null && ambushing.Contains(u);

    /// 2026-12-14 flight model: how far off (as a share of a shooter's reach) an ambusher RUNNING DARK can be
    /// picked out — 1 for everyone else. A hull lying still with its engines cold and its guns silent is found
    /// only close in, a little inside the range it springs the trap at, so the trap is sprung by the
    /// ambusher and not discovered by its quarry. Cloaked (HID_STEALTH) ambushers spring closer and hide better.
    public static float ConcealMult(Unit u)
    {
        if (!HoldingFire(u)) return 1f;
        var doc = RaceDoctrine.For(u);
        float frac = doc != null ? doc.AmbushFrac(u.owner) : 0.7f;
        return Mathf.Clamp(frac * 0.8f, 0.3f, 0.6f);
    }

    /// RivalStrategy (2026-12-19) stations a warship: guard duty at `world`, or a patrol stop there. The ship
    /// flies there now and treats it as home (returns to it after a fight). Not while raiding or withdrawing.
    public static bool SetPost(Unit u, CelestialBody world)
    {
        if (u == null || world == null || u.IsDestroyed) return false;
        if (!posts.TryGetValue(u, out var p)) { p = new Post { home = world }; posts[u] = p; }
        if (p.raidId != 0 || p.retreating) return false;
        p.home = world; p.quietFor = 0f;
        var um = UnitManager.Instance;
        if (um != null && u.location != world)
        {
            var one = new List<Unit>(1) { u };
            um.IssueMove(one, world, false);
            p.nextOrder = Time.time + ReorderCooldown;
        }
        return true;
    }

    /// The world a warship guards (null if it has no post yet), and whether it is busy (raiding or withdrawing).
    public static CelestialBody PostWorld(Unit u) => u != null && posts.TryGetValue(u, out var p) ? p.home : null;
    public static bool IsBusy(Unit u) => u != null && posts.TryGetValue(u, out var p) && (p.raidId != 0 || p.retreating);

    /// Is this faction's war-band out right now, and where to? (RivalAudit.)
    public static string RaidTargetOf(Faction f)
    {
        foreach (var r in raids) if (r.f == f && r.target != null) return $"{r.target.name} ({FactionManager.OwnerName(r.target.owner)}, {r.band.Count} ships)";
        return null;
    }

    /// The war-band a ship is part of, for the UI ("raiding Testhome"), or null.
    public static string RaidOf(Unit u)
    {
        if (u == null || !posts.TryGetValue(u, out var p) || p.raidId == 0) return null;
        foreach (var r in raids) if (r.id == p.raidId && r.target != null) return "raiding " + r.target.name;
        return null;
    }

    // ============================================================================================
    // THE THINK, ONCE A SECOND
    // ============================================================================================
    void Update()
    {
        if (!Enabled) { if (ambushing.Count > 0) ambushing.Clear(); return; }
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        thinkIn -= dt;
        if (thinkIn > 0f) return;
        thinkIn = ThinkInterval;

        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null) return;
        using var perf = PerfThink.Measure();

        scratch.Clear();
        foreach (var u in um.Units)
            if (u != null && !u.IsDestroyed && u.hideReason == HideReason.None) scratch.Add(u);

        ambushing.Clear();
        encircleSlot.Clear(); encircleCount.Clear();

        // Pass 1: each rival warship's contact, so ENCIRCLE can share bearings among the ships on one contact.
        var contactOf = new Dictionary<Unit, Unit>();
        foreach (var u in scratch)
        {
            var doc = RaceDoctrine.For(u);
            if (doc == null || u.Info == null || u.Info.isStation) continue;
            if (RivalStrategy.IsCivilian(u)) continue;   // 2026-12-19: colony ships and scouts fly RivalStrategy's missions
            if (u.status == UnitStatus.Traveling && u.location == null && !InSystemMove(um, u)) continue;   // crossing between stars
            var c = Contact(um, u, doc);
            if (c != null)
            {
                contactOf[u] = c;
                encircleCount.TryGetValue(c, out int n);
                encircleSlot[u] = n;
                encircleCount[c] = n + 1;
            }
        }

        foreach (var u in scratch)
        {
            var doc = RaceDoctrine.For(u);
            if (doc == null || u.Info == null || u.Info.isStation) continue;
            if (RivalStrategy.IsCivilian(u)) continue;
            if (u.status == UnitStatus.Traveling && u.location == null && !InSystemMove(um, u)) continue;
            Think(um, u, doc, contactOf.TryGetValue(u, out var c) ? c : null);
        }

        // Forget the dead.
        if (posts.Count > 0)
        {
            var gone = new List<Unit>();
            foreach (var kv in posts) if (kv.Key == null || kv.Key.IsDestroyed) gone.Add(kv.Key);
            foreach (var g in gone) posts.Remove(g);
        }
    }

    /// A move inside one system (not an FTL crossing), which tactics may override.
    static bool InSystemMove(UnitManager um, Unit u)
    {
        var here = ShipRoster.SystemAt(um.UnitPos(u));
        var there = ShipRoster.SystemAt(u.travelTo);
        return here != null && here == there;
    }

    Post PostOf(Unit u)
    {
        if (posts.TryGetValue(u, out var p)) return p;
        p = new Post { home = u.location != null ? u.location : SafestWorld(u.owner, null) };
        posts[u] = p;
        return p;
    }

    /// The nearest hostile this ship notices: inside its race's sensor reach (cloaked hulls at a cut).
    static Unit Contact(UnitManager um, Unit u, RaceDoctrine doc)
    {
        float reach = SquadronAI.SensorRange * doc.SensorMult(u.owner);
        // 2026-12-14 flight model: REAL combat positions. UnitPos put every ship docked at a world on its centre,
        // so a fleet and the enemy docked beside it measured 0 apart (CombatSpace explains).
        Vector3 p = CombatSpace.PosOf(u);
        Unit best = null; float bestD = float.MaxValue;
        foreach (var o in um.Units)
        {
            if (o == null || o == u || o.IsDestroyed || o.hideReason != HideReason.None) continue;
            if (!CombatManager.AreHostile(u, o)) continue;
            float d = Vector3.Distance(p, CombatSpace.PosOf(o));
            if (d > reach * TechHooks.DetectMult(o) || d >= bestD) continue;
            best = o; bestD = d;
        }
        return best;
    }

    void Think(UnitManager um, Unit u, RaceDoctrine doc, Unit contact)
    {
        var f = u.owner;
        var post = PostOf(u);
        Vector3 pos = CombatSpace.PosOf(u);   // 2026-12-14: the real position, not the sim marker
        Vector3 homePos = post.home != null ? um.WorldPos(post.home) : pos;
        var tactic = doc.Tactic(f);

        // ---- withdraw when hurt (any stance) ----
        float retreat = doc.RetreatAt(f);
        if (retreat > 0f && u.HealthFraction < retreat && !post.retreating)
        {
            var safe = SafestWorld(f, contact);
            if (safe != null)
            {
                post.retreating = true;
                post.home = safe;
                if (post.raidId != 0) post.raidId = 0;     // a wounded raider leaves the band
                Order(um, u, post, safe, true);
                return;
            }
        }
        // ---- 2026-12-18 fleet supply: break off for the nearest settled world when crew or combat supply
        //      runs low (FleetSupply.NeedsResupply); back out once topped up (the same retreat flag) ----
        if (!post.retreating && FleetSupply.NeedsResupply(u))
        {
            var depot = NearestWorld(f, pos) ?? SafestWorld(f, contact);
            if (depot != null)
            {
                post.retreating = true;
                post.home = depot;
                if (post.raidId != 0) post.raidId = 0;
                Order(um, u, post, depot, true);
                return;
            }
        }
        if (post.retreating)
        {
            // Back in the fight once repaired (ShipRepair heals it at the world it fled to) and resupplied.
            if (u.HealthFraction >= 0.85f && FleetSupply.ToppedUp(u)) post.retreating = false;
            else return;
        }

        if (contact == null)
        {
            post.sprung = false;
            post.quietFor += ThinkInterval;
            if (post.quietFor >= ReturnAfter && post.home != null && u.location != post.home
                && u.status != UnitStatus.Traveling)
                Order(um, u, post, post.home, false);
            return;
        }
        post.quietFor = 0f;

        Vector3 cPos = CombatSpace.PosOf(contact);
        float dist = Vector3.Distance(pos, cPos);
        float reach = Mathf.Max(4f, CombatManager.Instance != null ? CombatManager.Instance.ReachOf(u) : 20f);
        // 2026-12-14 flight model — THE STALLED STANDOFF. `want` was rangeFrac x the LONGEST gun, measured from
        // the sim marker: a Terran fleet held 0.75 x its railgun's reach off a point no enemy was at, and every
        // shorter gun (most of its firepower) sat silent for 100 s. Now it is a share of the EFFECTIVE reach
        // (where half the firepower can still fire), never past 90% of it; a kiter sits just outside the
        // enemy's longest gun if its own can still reach (CombatSpace.StandoffRange).
        float want = CombatSpace.StandoffRange(u, contact, doc.rangeFrac, tactic == RaceStance.Kite);
        float tether = doc.PursueRange(f);
        bool contactNearPost = Vector3.Distance(cPos, homePos) <= reach * 1.1f;
        // 2026-12-14 flight model (play-test fix): a ship CombatFlight is flying, with this contact inside the
        // room its pilot has to fight in, is positioned by its PILOT (who flies this doctrine's range). Moving
        // its marker as well made the two layers fight — every re-order set it "travelling" and broke off its
        // manoeuvre, and the fleets hung 25-35 apart. The ambush and withdraw rules above and below still run.
        bool pilotFights = CombatFlight.IsFlying(u) && dist <= CombatFlight.FightRadius(u);

        switch (tactic)
        {
            case RaceStance.Hold:
                // Rooted: fight from where it stands; step out only to meet something attacking its post.
                if (!pilotFights && contactNearPost && dist > reach * 0.9f) MoveTo(um, u, post, Toward(cPos, pos, want), homePos, tether);
                break;

            case RaceStance.Ambush:
                // Lie still and dark until the enemy is committed, or until it is shot at. 2026-12-14: on real
                // positions (it used to measure 0 to an enemy docked at the same world: never holding), and once
                // sprung it STAYS sprung on this contact — a trap does not close again because the quarry backed off.
                if (!post.sprung && (dist <= reach * doc.AmbushFrac(f) || RecentlyHit(u))) post.sprung = true;
                if (!post.sprung) ambushing.Add(u);
                break;

            case RaceStance.Engage:
                if (!pilotFights && Mathf.Abs(dist - want) > want * 0.25f) MoveTo(um, u, post, Toward(cPos, pos, want), homePos, tether);
                break;

            case RaceStance.Charge:
                if (!pilotFights && dist > want * 1.1f) MoveTo(um, u, post, Toward(cPos, pos, want), homePos, tether);
                break;

            case RaceStance.Kite:
                if (pilotFights) break;
                if (dist < want * 0.8f)
                {
                    // Back off along the line from the contact, bent toward home so a kite is also a lure.
                    Vector3 away = (pos - cPos); away.y = 0f;
                    Vector3 toHome = homePos - pos; toHome.y = 0f;
                    Vector3 dir = (away.normalized + toHome.normalized * 0.35f).normalized;
                    if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
                    MoveTo(um, u, post, cPos + dir * want, homePos, tether * 1.5f);
                }
                else if (dist > want * 1.2f) MoveTo(um, u, post, Toward(cPos, pos, want), homePos, tether);
                break;

            case RaceStance.Encircle:
            {
                encircleSlot.TryGetValue(u, out int slot);
                encircleCount.TryGetValue(contact, out int count);
                count = Mathf.Max(1, count);
                // Bearings spread evenly round the contact, starting from the side the shoal came in on.
                Vector3 from = pos - cPos; from.y = 0f;
                float baseAng = Mathf.Atan2(from.z, from.x);
                float ang = baseAng + (slot - (count - 1) * 0.5f) * (2f * Mathf.PI / Mathf.Max(3, count)) * 0.9f;
                Vector3 spot = cPos + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * want;
                if (!pilotFights && Vector3.Distance(pos, spot) > want * 0.3f) MoveTo(um, u, post, spot, homePos, tether);
                break;
            }
        }
    }

    static Vector3 Toward(Vector3 target, Vector3 from, float stopAt)
    {
        Vector3 d = from - target; d.y = 0f;
        if (d.sqrMagnitude < 1e-4f) d = Vector3.forward;
        return target + d.normalized * stopAt;
    }

    /// Move to `spot`, but never further than `tether` from home.
    void MoveTo(UnitManager um, Unit u, Post post, Vector3 spot, Vector3 homePos, float tether)
    {
        if (Time.time < post.nextOrder) return;
        Vector3 off = spot - homePos;
        if (off.magnitude > tether) spot = homePos + off.normalized * tether;
        if (u.status == UnitStatus.Traveling && Vector3.Distance(u.travelTo, spot) < 1.5f) return;   // already going there
        if (Vector3.Distance(um.UnitPos(u), spot) < 1f) return;
        one.Clear(); one.Add(u);
        um.IssueMovePoint(one, spot, false);
        post.nextOrder = Time.time + ReorderCooldown;
    }

    void Order(UnitManager um, Unit u, Post post, CelestialBody to, bool urgent)
    {
        if (!urgent && Time.time < post.nextOrder) return;
        one.Clear(); one.Add(u);
        um.IssueMove(one, to, false);
        post.nextOrder = Time.time + ReorderCooldown;
    }

    static bool RecentlyHit(Unit u) => Shields.Clock - u.shieldHitAt < 4f;

    /// 2026-12-18 fleet supply: the faction's settled world nearest a point (where a ship resupplies).
    static CelestialBody NearestWorld(Faction f, Vector3 from)
    {
        var um = UnitManager.Instance;
        if (um == null) return null;
        CelestialBody best = null; float bestD = float.MaxValue;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner != f || !b.settled) continue;
            float d = (um.WorldPos(b) - from).sqrMagnitude;
            if (d < bestD) { bestD = d; best = b; }
        }
        return best;
    }

    /// The faction's world furthest from the threat (its most populous when there is no threat).
    static CelestialBody SafestWorld(Faction f, Unit threat)
    {
        var um = UnitManager.Instance;
        CelestialBody best = null; float bestScore = float.NegativeInfinity;
        Vector3 tPos = threat != null && um != null ? CombatSpace.PosOf(threat) : Vector3.zero;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner != f || !b.settled) continue;
            float score = b.population * 0.01f;
            if (threat != null && um != null) score += Vector3.Distance(um.WorldPos(b), tPos) * 0.05f;
            if (score > bestScore) { bestScore = score; best = b; }
        }
        return best;
    }

    // ============================================================================================
    // RAIDS — the strategic half, on the game-day clock (CoreSystems.Tick)
    // ============================================================================================
    public static void TickDays(float dtDays)
    {
        if (!Enabled || dtDays <= 0f) return;
        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null) return;

        UpdateRaids(um, dtDays);
        // 2026-12-18b rival difficulty (AIDifficulty.cs): each empire's OWN aggression level sets its grace,
        // interval, chance and (TryRaid) strength margin; all unchanged on Normal. An empire not in this game
        // (no profile: AIDifficulty.EmpireCount) never raids.
        foreach (var f in FactionManager.All)
        {
            // 2026-12-19 rival audit: allies of the player now strike back at the empires at war with it (the
            // two sides CombatManager.AreHostile already sets); neutrals never start a fight.
            if (f == null || (f.relation != FactionRelation.Enemy && f.relation != FactionRelation.Ally)
                || FactionAI.ProfileFor(f) == null) continue;
            if (GameCalendar.TotalDays < RaidGraceDays * AIDifficulty.RaidGraceMult(f)) continue;
            var doc = RaceDoctrine.For(f);
            if (doc == null || doc.raidDrive <= 0f) continue;
            if (!raidClock.TryGetValue(f.id, out float t))
                t = Mathf.Lerp(RaidMaxDays, RaidMinDays, doc.raidDrive) * Random.Range(0.6f, 1.2f) * AIDifficulty.RaidIntervalMult(f);
            t -= dtDays;
            if (t > 0f) { raidClock[f.id] = t; continue; }
            raidClock[f.id] = Mathf.Lerp(RaidMaxDays, RaidMinDays, doc.raidDrive) * Random.Range(0.75f, 1.25f) * AIDifficulty.RaidIntervalMult(f);
            if (Random.value > AIDifficulty.RaidChance(f, doc.raidDrive)) continue;
            TryRaid(um, f, doc);
        }
    }

    static void TryRaid(UnitManager um, Faction f, RaceDoctrine doc)
    {
        foreach (var r in raids) if (r.f == f) return;   // one war-band at a time

        // Ships fit to go: warships at their posts, healthy, not already busy.
        var ready = new List<Unit>();
        foreach (var u in um.Units)
        {
            if (u == null || u.owner != f || u.IsDestroyed || u.Info == null || u.Info.isStation) continue;
            if (RivalStrategy.IsCivilian(u)) continue;   // colony ships and scouts never join a war-band
            if (u.status == UnitStatus.Traveling || u.HealthFraction < 0.75f) continue;
            if (!FleetSupply.ToppedUp(u)) continue;      // 2026-12-19: no raid on half-empty magazines
            if (posts.TryGetValue(u, out var p) && (p.retreating || p.raidId != 0)) continue;
            ready.Add(u);
        }
        // 2026-12-19 rival audit: a share of the fleet always stays home (more for a calmer empire), not just 1-2.
        int keepHome = Mathf.Max(doc.raidsOnlyWhenStronger ? 2 : 1,
                                 Mathf.CeilToInt(ready.Count * (1f - Mathf.Clamp(AIDifficulty.AttackShare(f) * 1.6f, 0.25f, 0.8f))));
        if (ready.Count <= keepHome) return;

        CelestialBody home = SafestWorld(f, null);
        if (home == null) return;
        Vector3 homePos = um.WorldPos(home);

        // THE TARGET (2026-12-19): any settled world of an empire this one is at war with — the player and its
        // allies for an Enemy empire, the Enemy empires for the player's ally — weighed by distance and by
        // what defends it, so a war-band goes for the WEAKER neighbour. The player's worlds only after the
        // raid grace (TickDays), as before. It was the player's nearest world, always.
        CelestialBody target = null; float bestScore = float.MaxValue; float targetDefence = 0f;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || !b.settled || b.owner == null || b.owner == f) continue;
            if (!RivalStrategy.FactionsHostile(f, b.owner)) continue;
            if (b.owner != FactionManager.Player && FactionAI.ProfileFor(b.owner) == null) continue;
            float defence = DefenceAt(um, b, f);
            float d = Vector3.Distance(um.WorldPos(b), homePos);
            float score = d + defence * 40f;
            if (score < bestScore) { bestScore = score; target = b; targetDefence = defence; }
        }
        if (target == null) return;

        // Brash races send most of what they have; patient ones a measured detachment. An aggressive empire
        // sends more (AIDifficulty.AttackShare; Normal is the old share).
        float share = (doc.raidsOnlyWhenStronger ? 0.5f : 0.7f) * AIDifficulty.AttackShare(f) / 0.35f;
        int n = Mathf.Clamp(Mathf.CeilToInt(ready.Count * Mathf.Clamp(share, 0.2f, 0.9f)), 1, ready.Count - keepHome);
        ready.Sort((a, b) => b.EffectiveAttack.CompareTo(a.EffectiveAttack));
        var band = ready.GetRange(0, n);

        // Cautious races raid only when they outgun the defence; against another EMPIRE everyone checks (a
        // war-band that dies at a fortress world wastes the fleet the strategy layer built).
        if (doc.raidsOnlyWhenStronger || target.owner != FactionManager.Player)
        {
            float mine = 0f;
            foreach (var u in band) mine += Power(u);
            // not a fight they expect to win; 1.3x on Normal, less for a more aggressive empire (2026-12-18b)
            if (mine < targetDefence * AIDifficulty.RaidStrengthMargin(f) + 1f) return;
        }

        var raid = new Raid { id = nextRaidId++, f = f, target = target, home = home, targetOwner = target.owner };
        raid.band.AddRange(band);
        raids.Add(raid);
        foreach (var u in band)
        {
            var p = Instance != null ? Instance.PostOf(u) : new Post();
            posts[u] = p;
            p.raidId = raid.id; p.home = target; p.quietFor = 0f; p.nextOrder = 0f;
        }
        um.IssueMove(band, target, false);

        RivalStrategy.Note(f, $"war-band of {band.Count} sent against {target.name} ({FactionManager.OwnerName(target.owner)})");
        var sp = FactionAI.SpeciesOf(f);
        if (target.owner == FactionManager.Player)
            NotificationManager.Instance?.Push($"{f.name} war-band inbound",
                $"{band.Count} {(sp != null ? sp.name : "enemy")} warships are heading for {target.name}. " +
                $"{doc.title}: {doc.motto}.", null, NotifKind.Danger);
    }

    /// What defends a world against `attacker`: the armed ships hostile to it in that system (stations
    /// included), in Power units.
    static float DefenceAt(UnitManager um, CelestialBody target, Faction attacker)
    {
        float theirs = 0f;
        var tSys = target.system;
        foreach (var u in um.Units)
        {
            if (u == null || u.IsDestroyed || u.owner == null || u.EffectiveAttack <= 0) continue;
            if (!RivalStrategy.FactionsHostile(attacker, u.owner)) continue;
            if (u.location == target || (tSys != null && ShipRoster.SystemAt(um.UnitPos(u)) == tSys)) theirs += Power(u);
        }
        return theirs;
    }

    static float Power(Unit u) => Mathf.Max(1f, u.EffectiveAttack) * Mathf.Max(1f, u.Health) * 0.01f;

    static void UpdateRaids(UnitManager um, float dtDays)
    {
        for (int i = raids.Count - 1; i >= 0; i--)
        {
            var r = raids[i];
            r.band.RemoveAll(u => u == null || u.IsDestroyed || !posts.TryGetValue(u, out var p) || p.raidId != r.id);
            if (r.band.Count == 0 || r.target == null) { raids.RemoveAt(i); continue; }

            bool arrived = false, fighting = false;
            foreach (var u in r.band)
            {
                if (u.location == r.target || (r.target.system != null && ShipRoster.SystemAt(um.UnitPos(u)) == r.target.system)) arrived = true;
                if (CombatManager.InCombat(u)) fighting = true;
            }
            if (arrived && r.arrivedDays < 0f) r.arrivedDays = 0f;
            if (r.arrivedDays >= 0f && !fighting) r.arrivedDays += dtDays;
            // 2026-12-19 rival audit: a band that holds ANOTHER EMPIRE's world unopposed takes it (the same
            // Conquest the player's ground war uses). A player world is taken only by ground war, not here.
            if (r.arrivedDays >= RaidLingerDays * 0.75f && r.target.owner != FactionManager.Player
                && r.target.owner != r.f && r.band.Count >= 3 && DefenceAt(um, r.target, r.f) <= 0f)
            {
                var lost = r.target.owner;
                Conquest.Conquer(r.target, r.f, 0);
                RivalStrategy.Note(r.f, $"took {r.target.name} from {FactionManager.OwnerName(lost)}");
                RivalStrategy.Note(lost, $"lost {r.target.name} to {r.f.name}");
            }
            // The world has changed hands, or the band has hung about with nothing left to fight: go home.
            if (r.target.owner != r.targetOwner || r.arrivedDays >= RaidLingerDays)
            {
                foreach (var u in r.band)
                    if (posts.TryGetValue(u, out var p)) { p.raidId = 0; p.home = r.home; p.quietFor = 0f; }
                um.IssueMove(new List<Unit>(r.band), r.home, false);
                raids.RemoveAt(i);
            }
        }
    }
}

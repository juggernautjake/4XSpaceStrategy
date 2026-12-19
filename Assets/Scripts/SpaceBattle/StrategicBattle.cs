using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// STRATEGIC BATTLE — a real space battle instance between the strategic game's own ships (2026-12-18)
//
// Raptok: "space battles first" (docs/decisions-2026-12-18b.md answer 3). The design and the decisions it
// builds on are in docs/combat-instance-design.md ("Strategic battle instance (built 2026-12-18)") and
// docs/decisions-2026-12-18.md items 6-8, 11 and the extra notes.
//
// THE LOOP
//   1 TRIGGER  CombatManager asks OnEngage(shooter, target) whenever a ship picks a target. A player-side
//              ship (the player's or an ally's) meeting an enemy one, with at least one PLAYER ship in the
//              area (AI-only fights always auto-resolve), gathers every hostile and friendly hull within
//              GatherRadius of the two and asks BattlePrompt.ShouldAsk (Always ask / At size / Never: per
//              ship, per fleet, or the Settings default).
//   2 CHOOSE   The game pauses; a prompt offers TAKE COMMAND or AUTO-RESOLVE (StrategicBattlePrompt).
//              Auto-resolve = exactly today's fight on the map (CombatManager), and that area is not asked
//              about again while its fight goes on (a quiet spell of SuppressSeconds ends it).
//   3 BUILD    Take command opens the arena (SpaceBattleSandbox.StartStrategic, far below the galaxy; the
//              galaxy stays paused and cannot be saved). Every Unit becomes an SbShip of its size class
//              (HullFor), scaled to its own numbers (Scale), tinted in its faction's colour, the two sides
//              in battle lines facing each other. The real system's star colour (and worlds, if it has
//              any) is the backdrop.
//   4 FIGHT    No time limit. A side LOSES when it has no ships left in the fight (dead or fled, none in
//              reserve) or its combat supply runs out (then it ROUTS: every ship of it runs for the edge,
//              RoutSeconds at most). Badly hurt ships of a side that is losing may break off on their own.
//              STALEMATE: no hull damage anywhere for StalemateSeconds (after StalemateGrace) — the side with
//              less strength left (firepower x battle toughness) routs, with a notice; so a battle always ends.
//              UNIT CAP: past UnitCap ships a side, the rest wait in RESERVE and enter from their edge as
//              slots free. REINFORCEMENTS: ships whose travel ends in the area within the battle's elapsed
//              time (the galaxy clock is stopped, so this is when they WOULD have arrived) join from their
//              edge with a notice at the top of the screen.
//   5 CONTROL  The command view (default): RTS orders (box select, right-click move / attack, H hold,
//              G engage freely, R retreat). F flies a selected ship with the sandbox's own controls; X
//              returns to the command view. Backspace leaves the battle (the rest is auto-resolved on
//              the map).
//   6 RESULT   Written back to the Units exactly (Apply): hull and shield fractions, destroyed ships (the
//              same death as on the map: CombatManager.DestroyFromBattle), ordnance fired (a share of each
//              magazine), combat supply spent, and ships that fled or routed moved to a retreat point
//              RetreatDistance out of the fight. Late arrivals that joined are set down as arrived. Then
//              the game resumes at the speed it had.
//
// COMPARABLE STRENGTH (with Auto-resolve). The battle uses the numbers the map fight uses: hull =
// EffectiveHealth, shields = MaxShield, armour = Armor through CombatManager.ArmouredDamage's share
// (penetration 1), firepower = EffectiveAttack (morale and logistics included). A craft's guns are scaled so
// its nominal damage per second is EffectiveAttack x HpScale x Pace, and its hull is EffectiveHealth x
// HpScale: every craft keeps its strategic ratio of damage to toughness, so the side that would win on the
// map wins here unless it is commanded worse. Predict() gives the Lanchester estimate both use.
// 2026-12-19: Compare() measures the two side by side (StrategicBattleCompare.cs); the accuracy table and the map's
// point defence (tuning block) close the gaps found by reasoning; each craft is drawn as its own ship (SbRealHull).
//
// SUPPLY. Each craft carries min(crew, combat) supply in (the HUD's green bar; FleetSupply.SideFraction's
// rule). Ordnance costs FleetSupply.OrdnancePerMagazine per full magazine fired (and a rearm between
// torpedo runs is paid the same way), energy fire EnergyPerSecond of continuous fire; below LowAt the guns
// slow (as on the map). What was spent is added to Unit.combatSupplyUsed afterwards.
//
// TEST API (no human needed; run from the Editor / unity-pipeline):
//   StrategicBattle.DevStart()            spawn a hostile fleet (and a player squadron if none is near) where
//                                         the camera looks, and start the battle (DevStart(true): via the prompt)
//   StrategicBattle.Choose(true|false)    answer an open prompt (take command / auto-resolve)
//   StrategicBattle.Status()              sides, bars, every craft, phase, prediction
//   StrategicBattle.Simulate(60f)         step the battle 60 s at 50 Hz synchronously; finishes it if it ends
//   StrategicBattle.Order("hold"|"engage"|"retreat"|"attack"|"move x z"|"fly"|"command")   on all your ships
//   StrategicBattle.Reinforce(true, 3)    dev: 3 hostile (false: friendly) ships arrive and join
//   StrategicBattle.Predict()             Lanchester estimate for the battle (or the open prompt)
//   StrategicBattle.End()                 leave now and write back; the rest is auto-resolved on the map
// ============================================================================================
public static partial class StrategicBattle
{
    // ---- tuning ----
    public static bool Enabled = true;          // false: every fight auto-resolves (as before 2026-12-18)
    public static bool RealHulls = true;        // 2026-12-19: each craft drawn as its Unit's own ship (false: the sandbox models)
    public static int UnitCap = 40;             // craft per side in the arena at once; the rest wait in reserve
    public const float GatherRadius = 40f;      // strategic units round the first exchange that join the battle
    public const float SuppressSeconds = 20f;   // game seconds of quiet before an auto-resolved area asks again
    public const float RetreatDistance = 70f;   // fled ships end up this far out (> CombatManager's 48 reach)
    // ---- balance vs auto-resolve (2026-12-19; measure with Compare(), see BALANCE in StrategicBattleCompare.cs) ----
    // Static fields, not constants, so a Compare() sweep or the console can change them live; Constants() prints them.
    public static float HpScale = 10f;          // battle hit points per strategic hit point
    public static float Pace = 1f;              // battle damage per second per strategic attack point, / HpScale (fight length only)
    public const float EnergyPerSecond = 0.0017f;   // combat supply per second of continuous energy fire (~10 min)
    public const float RoutSeconds = 30f;
    public const float ArenaR = 6500f;
    public const float StalemateSeconds = 40f;
    public const float StalemateGrace = 75f;    // the stalemate clock only runs after this much battle time  // no hull damage for this long: the weaker side breaks off
    // THE ACCURACY TABLE. The map lands roughly the same share of every gun's rounds on anything (ships close to
    // where their guns hit: CombatSpace.AccurateRange, ~75-95%); the arena does not — a battery tracking a
    // fighter, or a fighter in a turning fight, lands a small share, while anything shooting a 180-420 m hull
    // lands most. So a craft's damage is x this by (its size, the target's size). Replaces the flat
    // SmallCraftAccuracyK = 3 of the first play-test (it also tripled fighters against capital ships).
    public static float AccSmallVsSmall = 1.3f; // fighters in a dogfight (2026-12-19 matched to the map by Compare)
    public static float AccSmallVsCap = 4.5f;   // fighters / bombers strafing a capital hull (Compare 12-19)
    public static float AccCapVsSmall = 2.5f;   // batteries, flak and PD on small craft (Compare 12-19)
    public static float AccCapVsCap = 1f;       // broadsides on capital hulls (was 1)
    // The map's point defence kills EVERY interceptable round (missiles, torpedoes, plasma) aimed at a ship that
    // carries PD (ProjectileRenderer.InterceptIncoming: 2 a mount every 0.2 s). True: a craft whose Unit has PD
    // takes only the shooter's non-interceptable share (Weaponry loadout shares), as on the map.
    public static bool MirrorPointDefence = true;
    public static float ShieldRegenShare = 0.005f;  // battle shields refill 0.5% a second once unhurt (the map: none in combat; was 2%)
    const float StepDt = 0.02f;

    public enum Phase { None, Fighting, Rout, Over }
    public enum View { Command, Fly }

    /// One strategic ship in the battle.
    public sealed class Rec
    {
        public Unit u;
        public int team;                        // 0 = the player's side, 1 = the enemy
        public bool controllable;               // the player's own (allies fight by themselves)
        public SbShip s;                        // null until it enters the arena
        public bool reserve, done, destroyed, fled, joinedLate;
        public Unit killer;
        public float hull01, shield01;          // as it came in
        public float crew, combat0, spent;      // supply: crew, combat as it came in, combat spent here
        public bool usesSupply;
        public int ammoCarried, ammoFired;
        public float weight;                    // EffectiveHealth, for the side's weighted means
        public float maxHp;                     // battle hit points at full hull
        public int[] lastFired;
        public int energyGuns;
        public float Supply => usesSupply ? Mathf.Clamp01(Mathf.Min(crew, combat0 - spent)) : 1f;
        public float Hp => done ? 0f : s != null ? Mathf.Max(0f, s.hp) : hull01 * maxHp;
    }

    sealed class Battle
    {
        public Vector3 centre;
        public StarSystemData system;
        public string where;
        public readonly List<Rec> recs = new List<Rec>();
        public Phase phase = Phase.Fighting;
        public int loser = -1, winner = -1;
        public string result = "";
        public float time, routT, overT, moraleT, scanT;
        public readonly float[] reserveT = new float[2];
        public float resumeScale = 1f;
        public bool aborted;
        public float startRatio = 1f, quietT, lastHull = -1f;
        public string routWhy;
        public readonly List<Canvas> hidden = new List<Canvas>();
    }

    sealed class Pending
    {
        public Vector3 centre;
        public List<Unit> mine, enemy;
        public float resumeScale;
        public string where;
    }

    struct Zone { public Vector3 centre; public float until; }

    static Battle battle;
    static Pending pending;
    static readonly List<Zone> zones = new List<Zone>();
    static bool finishing, hooked;
    static GameObject promptHost;
    public static string LastResult { get; private set; } = "";

    public static bool Active => battle != null || pending != null;
    public static bool Running => battle != null;
    public static bool Prompting => pending != null;
    public static Phase CurrentPhase => battle != null ? battle.phase : Phase.None;
    public static View CurrentView { get; private set; } = View.Command;
    public static IReadOnlyList<Rec> Records => battle != null ? battle.recs : (IReadOnlyList<Rec>)System.Array.Empty<Rec>();
    public static string Where => battle != null ? battle.where : pending != null ? pending.where : "";
    public static float Time01 => battle != null ? battle.time : 0f;
    public static string ResultText => battle != null ? battle.result : "";

    // ---- notices at the top of the screen (reinforcements, routs) ----
    public struct Notice { public string text; public Color colour; public float until; }
    public static readonly List<Notice> Notices = new List<Notice>();
    static void Note(string text, Color c)
    {
        Notices.Add(new Notice { text = text, colour = c, until = UnityEngine.Time.unscaledTime + 7f });
        if (Notices.Count > 5) Notices.RemoveAt(0);
        SpaceBattleSandbox.World?.AddFeed(text, c);
    }
    static readonly Color Friendly = new Color(0.55f, 0.8f, 1f), Hostile = new Color(1f, 0.5f, 0.4f), Gold = new Color(1f, 0.85f, 0.35f);

    // =========================================================================================
    // 1-2  TRIGGER AND PROMPT
    // =========================================================================================

    static bool PlayerSide(Unit u) => u != null && u.owner != null && (u.owner.relation == FactionRelation.Player || u.owner.relation == FactionRelation.Ally);
    static bool EnemySide(Unit u) => u != null && (u.owner == null || u.owner.relation == FactionRelation.Enemy);

    /// Called by CombatManager when `a` picks `b` as its target. True = the game has paused for the prompt
    /// (or a battle is running): the caller fires nothing more this frame.
    public static bool OnEngage(Unit a, Unit b)
    {
        if (battle != null || pending != null) return true;
        if (!Enabled || a == null || b == null) return false;
        bool aMine = PlayerSide(a), bMine = PlayerSide(b);
        if (aMine == bMine) return false;
        if (!(aMine ? EnemySide(b) : EnemySide(a))) return false;
        Vector3 centre = (CombatManager.PosOf(a) + CombatManager.PosOf(b)) * 0.5f;
        float now = UnityEngine.Time.time;
        for (int i = zones.Count - 1; i >= 0; i--)
        {
            var z = zones[i];
            if (z.until < now) { zones.RemoveAt(i); continue; }
            if ((z.centre - centre).sqrMagnitude < GatherRadius * GatherRadius * 1.5f) { z.until = now + SuppressSeconds; zones[i] = z; return false; }
        }
        var mine = new List<Unit>(); var enemy = new List<Unit>();
        Gather(centre, mine, enemy);
        bool anyPlayer = false;
        foreach (var u in mine) if (u.owner == FactionManager.Player) { anyPlayer = true; break; }
        if (!anyPlayer || enemy.Count == 0) { Suppress(centre); return false; }
        if (!BattlePrompt.ShouldAsk(mine, enemy)) { Suppress(centre); return false; }
        OpenPrompt(centre, mine, enemy);
        return true;
    }

    static void Suppress(Vector3 centre) => zones.Add(new Zone { centre = centre, until = UnityEngine.Time.time + SuppressSeconds });

    static void Gather(Vector3 centre, List<Unit> mine, List<Unit> enemy)
    {
        var um = UnitManager.Instance;
        if (um == null) return;
        foreach (var u in um.Units)
        {
            if (u == null || u.IsDestroyed || u.Info == null || u.hideReason != HideReason.None) continue;
            bool m = PlayerSide(u), e = !m && EnemySide(u);
            if (!m && !e) continue;
            if ((CombatManager.PosOf(u) - centre).sqrMagnitude > GatherRadius * GatherRadius) continue;
            (m ? mine : enemy).Add(u);
        }
    }

    static void OpenPrompt(Vector3 centre, List<Unit> mine, List<Unit> enemy)
    {
        float scale = TimeControl.Current > 0.001f ? TimeControl.Current : TimeControl.LastNonZero;
        var sys = NearestSystem(centre);
        pending = new Pending { centre = centre, mine = mine, enemy = enemy, resumeScale = scale, where = sys != null ? sys.name : "deep space" };
        TimeControl.Pause();
        if (promptHost == null) { promptHost = new GameObject("StrategicBattlePrompt"); promptHost.AddComponent<StrategicBattlePrompt>(); }
        Debug.Log($"[StrategicBattle] contact at {pending.where}: {mine.Count} of yours vs {enemy.Count} hostile. Take command or auto-resolve?");
    }

    /// The open prompt's numbers, for its window.
    public static void PromptInfo(out string where, out string mine, out string enemy, out string odds, out string rule)
    {
        where = mine = enemy = odds = rule = "";
        var p = pending;
        if (p == null) return;
        where = p.where;
        mine = Describe(p.mine);
        enemy = Describe(p.enemy);
        odds = PredictLine(p.mine, p.enemy);
        rule = "Battle prompt: " + BattlePrompt.Describe(BattlePrompt.GlobalMode, BattlePrompt.GlobalSize) + " (Settings > Gameplay, or a fleet's Behaviour button)";
    }

    static string Describe(List<Unit> list)
    {
        var counts = new SortedDictionary<int, int>();
        foreach (var u in list) { int k = (int)BattlePrompt.SizeClassOf(u); counts.TryGetValue(-k, out int n); counts[-k] = n + 1; }
        var sb = new StringBuilder();
        sb.Append(list.Count).Append(list.Count == 1 ? " ship" : " ships");
        if (list.Count > 0) sb.Append(": ");
        bool first = true;
        foreach (var kv in counts) { if (!first) sb.Append(", "); first = false; sb.Append(kv.Value).Append(' ').Append(((ShipOutlines.SizeClass)(-kv.Key)).ToString()); }
        return sb.ToString();
    }

    /// Answer the open prompt. True = take command (open the battle), false = auto-resolve on the map.
    public static string Choose(bool takeCommand)
    {
        var p = pending;
        if (p == null) return "Choose: no battle prompt is open.";
        pending = null;
        if (promptHost != null) { Object.Destroy(promptHost); promptHost = null; }
        if (!takeCommand)
        {
            Suppress(p.centre);
            TimeControl.Set(p.resumeScale);
            return $"Auto-resolve: the fight at {p.where} goes on on the map.";
        }
        // Ships may have died or moved in the meantime (they cannot: the game was paused), so re-gather.
        var mine = new List<Unit>(); var enemy = new List<Unit>();
        Gather(p.centre, mine, enemy);
        if (mine.Count == 0 || enemy.Count == 0) { TimeControl.Set(p.resumeScale); return "Take command: nobody is left to fight."; }
        return Begin(p.centre, mine, enemy, p.resumeScale) ? $"Battle of {Where}: {Count(0)} vs {Count(1)} ships." : "Could not open the battle (see console); auto-resolving.";
    }

    // =========================================================================================
    // 3  BUILD
    // =========================================================================================

    static bool Begin(Vector3 centre, List<Unit> mine, List<Unit> enemy, float resumeScale)
    {
        if (!hooked) { SpaceBattleSandbox.Stopped += OnSandboxStopped; hooked = true; }
        var b = new Battle { centre = centre, resumeScale = resumeScale > 0.001f ? resumeScale : 1f };
        b.system = NearestSystem(centre);
        b.where = b.system != null ? b.system.name : "deep space";
        foreach (var u in mine) b.recs.Add(NewRec(u, 0, false));
        foreach (var u in enemy) b.recs.Add(NewRec(u, 1, false));
        // Biggest first: within the cap, capital ships make the opening line; the small fry wait in reserve.
        b.recs.Sort((x, y) => ((int)BattlePrompt.SizeClassOf(y.u)).CompareTo((int)BattlePrompt.SizeClassOf(x.u)));
        battle = b;
        Notices.Clear();
        CurrentView = View.Command;
        Selection.Clear();
        int seed = b.system != null ? Mathf.Abs(b.system.name.GetHashCode()) % 100000 : 4242;
        b.startRatio = Ratio(mine, enemy);
        bool ok = SpaceBattleSandbox.StartStrategic(Setup, seed);
        if (ok) HideHud(b);
        if (!ok)
        {
            battle = null;
            Suppress(centre);
            TimeControl.Set(b.resumeScale);
            return false;
        }
        Debug.Log($"[StrategicBattle] battle of {b.where}: {Count(0)} vs {Count(1)} ships ({UnitCap} a side in the arena at once).");
        return true;
    }

    static Rec NewRec(Unit u, int team, bool late)
    {
        var r = new Rec
        {
            u = u, team = team, joinedLate = late, reserve = true,
            controllable = u.owner == FactionManager.Player,
            hull01 = u.HealthFraction,
            shield01 = u.MaxShield > 0 ? u.ShieldFraction : 0f,
            usesSupply = FleetSupply.Uses(u),
            crew = FleetSupply.Crew(u), combat0 = FleetSupply.Combat(u),
            weight = Mathf.Max(1f, u.EffectiveHealth),
        };
        r.maxHp = Mathf.Max(1f, u.EffectiveHealth) * HpScale;
        return r;
    }

    static void Setup(SbWorld w)
    {
        var b = battle;
        w.arenaR = ArenaR;
        w.PostStep = PostStep;
        w.Rearm = Rearm;
        w.Killed += OnKilled;
        w.root.gameObject.AddComponent<SbStrategicHud>();
        // The real system's star, and its worlds if it has any, as the backdrop.
        var sky = SpaceBattleSandbox.Sky;
        if (sky != null)
        {
            Color star = new Color(1f, 0.95f, 0.85f);
            bool planets = false, moons = false;
            var sys = b.system;
            if (sys != null)
            {
                var sd = sys.combinedStar ?? (sys.stars.Count > 0 ? sys.stars[0] : null);
                if (sd != null) star = sd.color;
                planets = sys.bodies.Count > 0;
                foreach (var body in sys.bodies) if (body != null && body.moons != null && body.moons.Count > 0) { moons = true; break; }
            }
            sky.Backdrop(star, planets, moons);
            // In the command camera's view (it looks down-range from above): just below the horizon, ahead-left.
            sky.AimSun(new Vector3(-0.41f, -0.21f, 0.89f));
            // The gas giant ahead-RIGHT (it used to sit ahead-left, right in front of the star: night side to the
            // camera), lit from between the star and the camera so its day side faces the command view.
            sky.FaceBodiesToViewer(new Vector3(15000f, -4000f, 22000f), 1.6f);
            sky.ApplyAmbient(1.1f);
        }
        if (SpaceBattleSandbox.Cam != null) SpaceBattleSandbox.Cam.backgroundColor = new Color(0.006f, 0.008f, 0.018f);
        // The opening lines: up to UnitCap a side, the rest in reserve.
        for (int team = 0; team < 2; team++)
        {
            var line = new List<Rec>();
            foreach (var r in b.recs) if (r.team == team && line.Count < UnitCap) line.Add(r);
            PlaceLine(w, line, team);
        }
        w.Banner($"BATTLE OF {b.where.ToUpperInvariant()}", 4f);
        int res0 = Reserve(0), res1 = Reserve(1);
        if (res0 > 0) Note($"{res0} of your ships wait in reserve (unit cap {UnitCap})", Friendly);
        if (res1 > 0) Note($"{res1} enemy ships wait in reserve", Hostile);
        // Start looking at your own line.
        Vector3 c = Vector3.zero; int n = 0;
        foreach (var r in b.recs) if (r.team == 0 && r.s != null) { c += r.s.pos; n++; }
        CamFocus = n > 0 ? c / n + new Vector3(0f, 0f, 900f) : w.origin;
        CamFocus.y = w.origin.y;
        CamYaw = 0f; CamPitch = 32f; CamDist = 4600f;
    }

    /// A side's battle line: capital ships abreast (rows of six, the bigger in front), small craft in
    /// squadrons ahead of them. Team 0 at -z facing +z, team 1 mirrored.
    static void PlaceLine(SbWorld w, List<Rec> line, int team)
    {
        float dir = team == 0 ? 1f : -1f;
        Quaternion face = team == 0 ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
        var caps = new List<Rec>(); var small = new List<Rec>();
        foreach (var r in line) (SbSpecs.Hull(HullFor(r.u)).capital ? caps : small).Add(r);
        float baseZ = -2300f * dir;
        for (int i = 0; i < caps.Count; i++)
        {
            int row = i / 6, col = i % 6, inRow = Mathf.Min(6, caps.Count - row * 6);
            float x = (col - (inRow - 1) * 0.5f) * 560f;
            Spawn(w, caps[i], new Vector3(x, (col % 2) * 60f - 30f, baseZ - row * 700f * dir), face);
        }
        for (int i = 0; i < small.Count; i++)
        {
            int row = i / 8, col = i % 8, inRow = Mathf.Min(8, small.Count - row * 8);
            float x = (col - (inRow - 1) * 0.5f) * 80f;
            Spawn(w, small[i], new Vector3(x, 80f + (col % 3) * 25f, baseZ + 450f * dir - row * 90f * dir), face);
        }
    }

    /// Bring a reserve or a late arrival in from its side's edge.
    static void EnterFromEdge(SbWorld w, Rec r)
    {
        float dir = r.team == 0 ? 1f : -1f;
        Vector3 at = new Vector3(Random.Range(-1800f, 1800f), Random.Range(-150f, 250f), -(w.arenaR - 700f) * dir);
        Spawn(w, r, at, r.team == 0 ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f));
        if (r.s != null) w.fx.Flash(r.s.pos, Mathf.Max(30f, r.s.boundR), r.team == 0 ? new Color(1.2f, 1.6f, 2.6f) : new Color(2.6f, 1.2f, 1f), 0.5f);
    }

    /// The SbShip standing for a strategic ship, by its size class.
    public static SbHull HullFor(Unit u)
    {
        if (u == null) return SbHull.Fighter;
        if (u.Info != null && u.Info.isStation) return SbHull.Station;
        bool armed = u.BaseAttack > 0;
        switch (BattlePrompt.SizeClassOf(u))
        {
            case ShipOutlines.SizeClass.Squadron:
                if (u.type == UnitType.Bomber) return SbHull.Bomber;
                if (u.type == UnitType.FighterIII) return SbHull.Interceptor;
                return SbHull.Fighter;
            case ShipOutlines.SizeClass.Light: return armed ? SbHull.Gunboat : SbHull.Freighter;
            case ShipOutlines.SizeClass.Medium: return armed ? SbHull.Frigate : SbHull.Freighter;
            case ShipOutlines.SizeClass.Destroyer: return SbHull.Frigate;
            default: return SbHull.Capital;   // Cruiser, Battleship, Dreadnought, Titan
        }
    }

    static void Spawn(SbWorld w, Rec r, Vector3 local, Quaternion rot)
    {
        var u = r.u;
        var hull = HullFor(u);
        var s = w.Spawn(hull, r.team, local, rot, u.name);
        s.tag = r; r.s = s; r.reserve = false;
        s.launchesFighters = false;   // no craft from thin air: every craft is a real ship
        s.brain = new SbBrain(s, SbBrain.RoleFor(hull));
        if (s.Capital) { s.speed = 0f; s.vel = Vector3.zero; }
        Scale(s, r);
        // 2026-12-19: drawn as its Unit's own ship (its design's generated mesh, or its civ's class art) with the
        // faction livery, scaled to the craft; hit spheres and subsystems stay the size class's (SbRealHull).
        if (!w.headless && RealHulls) SbRealHull.Dress(w, s, u);
        if (!s.realHull)
        {
            // Faction colours over the side's tint (blue / red stays readable).
            Color side = r.team == 0 ? SbModels.BlueTint : SbModels.RedTint;
            Color fac = u.owner != null ? u.owner.color : new Color(0.6f, 0.6f, 0.6f);
            Color tint = Color.Lerp(side, fac, 0.55f);
            if (s.rends != null) foreach (var rd in s.rends) if (rd != null) GroundUnitModels.SetTint(rd, tint);
        }
        if (u.BaseAttack <= 0) { s.brain.cmd = SbCmd.Hold; s.brain.cmdPoint = s.pos; }
    }

    /// The unit's own numbers on the craft (see COMPARABLE STRENGTH in the header).
    static void Scale(SbShip s, Rec r)
    {
        var u = r.u;
        float baseHp = s.spec.hp;
        s.maxHp = r.maxHp;
        s.hp = Mathf.Max(1f, r.maxHp * r.hull01);
        float k = s.maxHp / Mathf.Max(1f, baseHp);
        foreach (var sub in s.subs)
        {
            sub.maxHp *= k;
            if (sub.kind == SbSubKind.Reactor) sub.maxHp = Mathf.Max(sub.maxHp, s.maxHp * 0.6f);   // a reactor kill is not a cheap shortcut past the hull
            sub.hp = sub.maxHp;
        }
        float maxSh = Mathf.Max(0f, u.MaxShield) * HpScale;
        s.regenK = s.spec.shieldRegen > 0f ? maxSh * ShieldRegenShare / s.spec.shieldRegen : 0f;
        s.maxShield = maxSh;
        s.shield = maxSh * r.shield01;
        if (maxSh <= 0f) { s.shield = 0f; s.shieldBroken = true; }
        s.armourK = Mathf.Clamp(CombatManager.ArmouredDamage(1f, u.Armor, 1f), 0.05f, 1f);
        // Weapons: ordnance as carried; none at all on an unarmed hull.
        bool ordnance = Magazines.CarriesOrdnance(u);
        float ammoFrac = ordnance ? Magazines.AmmoFraction(u) : 0f;
        if (u.BaseAttack <= 0) s.guns.Clear();
        r.ammoCarried = 0; r.energyGuns = 0;
        float dps = 0f;
        foreach (var g in s.guns)
        {
            if (g.spec.ammo > 0) { g.ammo = Mathf.Max(0, Mathf.RoundToInt(g.spec.ammo * ammoFrac)); r.ammoCarried += g.ammo; }
            if (g.spec.kind == SbWeaponKind.PointDefence) continue;
            if (g.spec.ammo < 0) r.energyGuns++;
            if (g.ammo == 0) continue;
            float w = g.spec.ammo > 0 ? 0.5f : 1f;   // ordnance runs out: half weight
            dps += g.spec.damage / Mathf.Max(0.05f, g.spec.interval) * w;
        }
        if (s.spec.spinal > 0f && u.BaseAttack > 0) dps += SbSpecs.Lance.damage / SbSpecs.Lance.interval * 0.3f;
        float want = Mathf.Max(0f, u.EffectiveAttack) * HpScale * Pace;
        s.dmgK = dps > 0f ? want / dps : 0f;
        // The accuracy table (see the tuning block): x its rate on capital hulls, and x (small / capital) on small craft.
        float onCap = s.Small ? AccSmallVsCap : AccCapVsCap, onSmall = s.Small ? AccSmallVsSmall : AccCapVsSmall;
        s.dmgK *= onCap;
        s.vsSmallK = onCap > 0f ? onSmall / onCap : 1f;
        // The map's point defence (see MirrorPointDefence).
        s.screened = MirrorPointDefence && CarriesPd(u);
        s.vsScreenedK = MirrorPointDefence ? 1f - InterceptableShare(u) : 1f;
        r.lastFired = new int[s.guns.Count];
        s.fireK = FireK(r.Supply);
    }

    /// Does this Unit carry point defence (a PD mount in its loadout)? The map's PD screens it (see the tuning block).
    public static bool CarriesPd(Unit u)
    {
        var lo = u != null ? Weaponry.For(u) : null;
        if (lo == null) return false;
        foreach (var w in lo) if (w != null && w.cls == WeaponClass.PointDefence) return true;
        return false;
    }

    /// The share of this Unit's attack on interceptable mounts (missiles, torpedoes, plasma): what map PD stops.
    public static float InterceptableShare(Unit u)
    {
        var lo = u != null ? Weaponry.For(u) : null;
        if (lo == null) return 0f;
        float all = 0f, stop = 0f;
        foreach (var w in lo)
        {
            if (w == null || w.attackShare <= 0f) continue;
            all += w.attackShare;
            if (w.interceptable) stop += w.attackShare;
        }
        return all > 0f ? Mathf.Clamp01(stop / all) : 0f;
    }

    static float FireK(float supply) => 1f + 0.6f * Mathf.Clamp01((FleetSupply.LowAt - supply) / FleetSupply.LowAt);

    // =========================================================================================
    // 4  FIGHT (after every world step)
    // =========================================================================================

    static void OnKilled(SbShip victim, SbShip killer)
    {
        if (!(victim?.tag is Rec r) || r.done) return;
        r.destroyed = true; r.done = true;
        r.killer = killer?.tag is Rec kr ? kr.u : null;
        if (SpaceBattleSandbox.World != null && SpaceBattleSandbox.World.player == victim) ToCommand();
    }

    static bool Rearm(SbShip s, SbGun g)
    {
        if (!(s.tag is Rec r) || g.spec.ammo <= 0) return false;
        if (r.usesSupply && r.Supply <= 0.02f) return false;
        if (r.usesSupply) r.spent += FleetSupply.OrdnancePerMagazine * 4f / g.spec.ammo;
        r.ammoCarried += 4;   // what it fires from now on came out of its holds (paid above)
        return true;
    }

    static void PostStep(SbWorld w, float dt)
    {
        var b = battle;
        if (b == null || b.phase == Phase.Over) return;
        b.time += dt;
        foreach (var r in b.recs)
        {
            var s = r.s;
            if (s == null || r.done) continue;
            if (s.dying || (!s.alive && !s.jumped)) { r.destroyed = true; r.done = true; continue; }
            // Supply spent by what was fired this step.
            for (int i = 0; i < s.guns.Count && i < r.lastFired.Length; i++)
            {
                var g = s.guns[i];
                int d = g.fired - r.lastFired[i];
                if (d <= 0) continue;
                r.lastFired[i] = g.fired;
                if (g.spec.kind == SbWeaponKind.PointDefence) continue;
                if (g.spec.ammo > 0) { r.ammoFired += d; if (r.usesSupply) r.spent += d * FleetSupply.OrdnancePerMagazine / g.spec.ammo; }
                else if (r.usesSupply) r.spent += d * g.spec.interval / Mathf.Max(1, r.energyGuns) * EnergyPerSecond;
            }
            if (r.usesSupply) r.spent = Mathf.Min(r.spent, Mathf.Max(0f, r.combat0));
            s.fireK = FireK(r.Supply);
            // Out of the arena: fled.
            float off = (s.pos - w.origin).magnitude;
            bool running = (s.brain != null && s.brain.cmd == SbCmd.Retreat) || (s.isPlayer && off > w.arenaR + 600f);
            if (running && off > w.arenaR + 100f) Flee(w, r);
        }
        // Reserves and late arrivals enter as slots free (one a side every 1.5 s).
        for (int team = 0; team < 2; team++)
        {
            b.reserveT[team] -= dt;
            if (b.reserveT[team] > 0f || b.phase != Phase.Fighting) continue;
            if (InArena(team) >= UnitCap) continue;
            foreach (var r in b.recs)
                if (r.team == team && r.reserve && !r.done && r.u != null && !r.u.IsDestroyed)
                {
                    EnterFromEdge(w, r);
                    b.reserveT[team] = 1.5f;
                    Note($"{(team == 0 ? "Reinforcement" : "Enemy reinforcement")}: {r.u.name} enters the battle", team == 0 ? Friendly : Hostile);
                    break;
                }
        }
        b.scanT -= dt;
        if (b.scanT <= 0f) { b.scanT = 1f; ScanArrivals(); }
        b.moraleT -= dt;
        if (b.moraleT <= 0f) { b.moraleT = 5f; Morale(w); }
        Judge(w, dt);
    }

    static void Flee(SbWorld w, Rec r)
    {
        var s = r.s;
        r.fled = true; r.done = true;
        s.jumped = true;
        w.fx.Flash(s.pos, Mathf.Max(30f, s.boundR), new Color(1.4f, 1.8f, 3f), 0.5f);
        Note($"{s.name} escaped the battle", r.team == 0 ? Friendly : Hostile);
        if (w.player == s) ToCommand();
        s.alive = false;
    }

    /// Badly hurt ships of a side that is clearly losing may break off on their own (some losing ships try to flee).
    static void Morale(SbWorld w)
    {
        float h0 = SideHp(0), h1 = SideHp(1);
        float tot = h0 + h1;
        if (tot <= 0f) return;
        for (int team = 0; team < 2; team++)
        {
            float share = (team == 0 ? h0 : h1) / tot;
            if (share >= 0.35f) continue;
            foreach (var r in battle.recs)
            {
                var s = r.s;
                if (r.team != team || r.done || s == null || s.brain == null || s.isPlayer) continue;
                if (s.brain.cmd != SbCmd.None || s.Hull01 >= 0.25f || s.spec.maxSpeed <= 0f) continue;
                if (Random.value < 0.35f) { s.brain.cmd = SbCmd.Retreat; Note($"{s.name} breaks off and runs", team == 0 ? Friendly : Hostile); }
            }
        }
    }

    /// Ships whose trip ends here, within the battle's elapsed time, arrive and join (the galaxy clock is
    /// stopped: this is when they would have got here). Also anything dropped into the area (dev).
    static void ScanArrivals()
    {
        var b = battle; var um = UnitManager.Instance;
        if (b == null || um == null) return;
        var known = new HashSet<Unit>();
        foreach (var r in b.recs) known.Add(r.u);
        int[] joined = new int[2];
        foreach (var u in um.Units)
        {
            if (u == null || known.Contains(u) || u.IsDestroyed || u.Info == null || u.hideReason != HideReason.None) continue;
            bool m = PlayerSide(u), e = !m && EnemySide(u);
            if (!m && !e) continue;
            bool here = (CombatManager.PosOf(u) - b.centre).sqrMagnitude <= GatherRadius * GatherRadius;
            bool arriving = !here && u.status == UnitStatus.Traveling && u.ftlPhase == FtlTravel.PhaseNone && u.travelDuration > 0f
                            && (u.travelTo - b.centre).sqrMagnitude <= GatherRadius * GatherRadius
                            && u.travelDuration - u.travelElapsed <= b.time;
            if (!here && !arriving) continue;
            var r = NewRec(u, m ? 0 : 1, arriving);
            b.recs.Add(r);
            joined[r.team]++;
        }
        if (joined[0] > 0) Note($"REINFORCEMENTS: {joined[0]} friendly ship{(joined[0] == 1 ? "" : "s")} arriving", Friendly);
        if (joined[1] > 0) Note($"ENEMY REINFORCEMENTS: {joined[1]} hostile ship{(joined[1] == 1 ? "" : "s")} arriving", Hostile);
    }

    static void Judge(SbWorld w, float dt)
    {
        var b = battle;
        int a0 = Remaining(0), a1 = Remaining(1);
        if (b.phase == Phase.Fighting)
        {
            if (a0 == 0 || a1 == 0) { Over(w, a0 == 0 && a1 == 0 ? -1 : a0 == 0 ? 1 : 0, a0 == 0 && a1 == 0 ? "Both fleets are gone." : a0 == 0 ? "Your fleet is gone." : "The enemy fleet is gone."); return; }
            float s0 = SideSupply(0), s1 = SideSupply(1);
            bool out0 = s0 >= 0f && s0 <= 0.001f, out1 = s1 >= 0f && s1 <= 0.001f;
            if (out0 || out1) { Rout(w, out0 && out1 ? (SideHp(0) < SideHp(1) ? 0 : 1) : out0 ? 0 : 1, null); return; }
            // STALEMATE: no hull damage anywhere for StalemateSeconds — the side with less strength left breaks off.
            float hull = SideHp(0) + SideHp(1);
            // (Not in the first StalemateGrace seconds: battle lines 4.6 km apart take a while to close.)
            if (b.lastHull < 0f || hull < b.lastHull - 0.5f || b.time < StalemateGrace) b.quietT = 0f; else b.quietT += dt;
            b.lastHull = hull;
            if (b.quietT >= StalemateSeconds)
            {
                Strength(b, 0, out float f0, out float t0); Strength(b, 1, out float f1, out float t1);
                float st0 = f0 * t0, st1 = f1 * t1;
                if (st0 <= 0f && st1 <= 0f) { Over(w, -1, $"Stalemate: neither side can hurt the other ({StalemateSeconds:0} s without hull damage)."); return; }
                int lo = st0 < st1 ? 0 : 1;
                Rout(w, lo, lo == 0 ? $"STALEMATE — NO HULL DAMAGE FOR {StalemateSeconds:0} S: YOUR WEAKER FLEET BREAKS OFF" : $"STALEMATE — NO HULL DAMAGE FOR {StalemateSeconds:0} S: THE WEAKER ENEMY BREAKS OFF");
            }
        }
        else if (b.phase == Phase.Rout)
        {
            b.routT -= dt;
            int left = InArena(b.loser);   // its reserves never come in: they withdraw with it
            if (left == 0 || b.routT <= 0f || (b.loser == 0 ? a1 : a0) == 0)
                Over(w, 1 - b.loser, b.routWhy != null
                    ? (b.loser == 0 ? "Stalemate: your weaker fleet broke off." : "Stalemate: the weaker enemy broke off.")
                    : b.loser == 0 ? "Your fleet ran out of combat supply and withdrew." : "The enemy ran out of combat supply and fled.");
        }
    }

    static void Rout(SbWorld w, int loser, string why)
    {
        var b = battle;
        b.phase = Phase.Rout; b.loser = loser; b.winner = 1 - loser; b.routT = RoutSeconds;
        foreach (var r in b.recs)
        {
            if (r.team != loser || r.done || r.s == null) continue;
            if (r.s.isPlayer) ToCommand();
            if (r.s.brain != null) r.s.brain.cmd = SbCmd.Retreat;
        }
        b.routWhy = why;
        string t = why ?? (loser == 0 ? "OUT OF COMBAT SUPPLY — YOUR FLEET WITHDRAWS" : "ENEMY OUT OF COMBAT SUPPLY — THEY ARE RUNNING");
        w.Banner(t, 4f);
        Note(t, loser == 0 ? Hostile : Gold);
    }

    static void Over(SbWorld w, int winner, string why)
    {
        var b = battle;
        b.phase = Phase.Over; b.winner = winner; if (winner >= 0) b.loser = 1 - winner;
        b.overT = 5f;
        b.result = (winner == 0 ? "VICTORY — " : winner == 1 ? "DEFEAT — " : "DRAW — ") + why;
        w.Banner(b.result, 5f);
        Note(b.result, winner == 0 ? Gold : Hostile);
    }

    // ---- side read-outs ----

    public static int Count(int team) { int n = 0; if (battle != null) foreach (var r in battle.recs) if (r.team == team) n++; return n; }
    public static int InArena(int team) { int n = 0; if (battle != null) foreach (var r in battle.recs) if (r.team == team && r.s != null && !r.done) n++; return n; }
    public static int Reserve(int team) { int n = 0; if (battle != null) foreach (var r in battle.recs) if (r.team == team && r.reserve && !r.done) n++; return n; }
    public static int Remaining(int team) { int n = 0; if (battle != null) foreach (var r in battle.recs) if (r.team == team && !r.done && (r.s != null || r.reserve)) n++; return n; }

    /// The big bar: the side's hull left in the fight, of everything it has brought (fled and dead read 0).
    public static float SideHull01(int team)
    {
        if (battle == null) return 0f;
        float have = 0f, all = 0f;
        foreach (var r in battle.recs) if (r.team == team) { all += r.maxHp; have += r.Hp; }
        return all > 0f ? Mathf.Clamp01(have / all) : 0f;
    }

    static float SideHp(int team) { float h = 0f; if (battle != null) foreach (var r in battle.recs) if (r.team == team) h += r.Hp; return h; }

    /// The green bar: hull-weighted supply of the side's ships still in it (-1 = none carries supply).
    public static float SideSupply(int team)
    {
        if (battle == null) return -1f;
        float have = 0f, wsum = 0f;
        foreach (var r in battle.recs)
        {
            if (r.team != team || r.done || !r.usesSupply) continue;
            have += r.Supply * r.weight; wsum += r.weight;
        }
        return wsum > 0f ? Mathf.Clamp01(have / wsum) : -1f;
    }

    // =========================================================================================
    // 5  CONTROL — the frame (SbHost hands it over while SpaceBattleSandbox.Strategic)
    // =========================================================================================

    public static Vector3 CamFocus;
    public static float CamYaw, CamPitch = 52f, CamDist = 4200f;
    public static readonly List<SbShip> Selection = new List<SbShip>();
    public static bool Dragging;
    public static Vector2 DragFrom;   // screen (GUI y-down)
    static SbBrain flownBrain;

    internal static void HostUpdate(float dt)
    {
        var w = SpaceBattleSandbox.World;
        var b = battle;
        if (w == null) return;
        if (b == null) { SpaceBattleSandbox.Stop(); return; }
        if (b.phase == Phase.Over)
        {
            b.overT -= dt;
            if (b.overT <= 0f || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Finish();
            return;
        }
        if (Input.GetKeyDown(KeyCode.Backspace)) { End(); return; }
        if (CurrentView == View.Fly)
        {
            var p = w.player;
            if (p == null || !p.alive || p.dying || Input.GetKeyDown(KeyCode.X)) { ToCommand(); return; }
            SpaceBattleSandbox.ReadInput(dt);
            if (SpaceBattleSandbox.World == null) return;
            SpaceBattleSandbox.Tick(dt);
            return;
        }
        SbCommand.Input(w, dt);
        if (SpaceBattleSandbox.World == null || battle == null) return;
        SpaceBattleSandbox.Tick(dt);
    }

    internal static void HostLateUpdate(float dt)
    {
        var w = SpaceBattleSandbox.World;
        if (w == null) return;
        if (CurrentView == View.Command || w.player == null) SbCommand.Camera(SpaceBattleSandbox.Cam, w, dt);
        SpaceBattleSandbox.Draw(dt);
    }

    /// Fly this ship yourself (the sandbox's controls).
    public static bool Fly(SbShip s)
    {
        var w = SpaceBattleSandbox.World;
        if (w == null || s == null || !s.alive || s.dying || !(s.tag is Rec r) || !r.controllable || r.done) return false;
        if (w.player != null) ToCommand();
        flownBrain = s.brain;
        s.brain = null; s.isPlayer = true;
        s.ctl = default; s.ctl.throttle = s.Capital ? 0.3f : 0.7f;
        w.player = s;
        SbCamera.Reset();
        SbCamera.OrbitYaw = Quaternion.LookRotation(s.Fwd).eulerAngles.y;
        if (s.Capital) SbCamera.OrbitDist = s.boundR * 2.4f;
        SpaceBattleSandbox.Stick = Vector2.zero;
        CurrentView = View.Fly;
        Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
        w.Banner($"NOW FLYING: {s.name.ToUpperInvariant()} — X returns to command", 2.5f);
        return true;
    }

    /// Back to the command view; the flown ship's own brain takes it again.
    public static void ToCommand()
    {
        var w = SpaceBattleSandbox.World;
        CurrentView = View.Command;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        if (w == null) return;
        var p = w.player;
        if (p != null)
        {
            p.isPlayer = false;
            if (p.alive && !p.dying) p.brain = flownBrain ?? new SbBrain(p, SbBrain.RoleFor(p.hull));
            CamFocus = new Vector3(p.pos.x, w.origin.y, p.pos.z);
        }
        flownBrain = null;
        w.player = null;
        SpaceBattleSandbox.Paused = false;
        // Wing orders given while flying lapse.
        foreach (var s in w.ships) if (s.team == 0 && s.brain != null) { s.order = SbOrder.Free; s.brain.leader = null; }
    }

    /// An RTS order to these ships.
    public static int Command(IList<SbShip> ships, SbCmd cmd, Vector3 point = default, SbShip target = null)
    {
        int n = 0;
        if (ships == null) return 0;
        Vector3 c = Vector3.zero; int k = 0;
        foreach (var s in ships) if (s != null && s.alive) { c += s.pos; k++; }
        if (k > 0) c /= k;
        foreach (var s in ships)
        {
            if (s == null || !s.alive || s.dying || s.brain == null || !(s.tag is Rec r) || !r.controllable) continue;
            var br = s.brain;
            br.cmd = cmd; br.cmdTarget = target;
            if (cmd == SbCmd.Move)
            {
                Vector3 off = s.pos - c; off.y *= 0.5f;
                if (off.magnitude > 1200f) off = off.normalized * 1200f;
                br.cmdPoint = point + off;
            }
            else if (cmd == SbCmd.Hold) br.cmdPoint = s.pos;
            if (cmd == SbCmd.None) { br.cmdTarget = null; s.target = null; }
            n++;
        }
        return n;
    }

    // =========================================================================================
    // 6  RESULT
    // =========================================================================================

    /// Leave now: write back what happened; the rest of the fight goes on on the map (auto-resolve).
    public static string End()
    {
        if (pending != null) return Choose(false);
        if (battle == null) return "End: no battle is running.";
        battle.aborted = battle.phase != Phase.Over;
        if (battle.aborted) battle.result = "You left the battle; the rest is auto-resolved on the map.";
        return Finish();
    }

    static void OnSandboxStopped()
    {
        if (battle == null || finishing) return;
        battle.aborted = battle.phase != Phase.Over;
        if (battle.aborted && string.IsNullOrEmpty(battle.result)) battle.result = "The battle view was closed; the rest is auto-resolved on the map.";
        Finish();
    }

    static string Finish()
    {
        var b = battle;
        if (b == null || finishing) return LastResult;
        finishing = true;
        string summary;
        try
        {
            summary = Apply(b);
            battle = null;
            Selection.Clear();
            CurrentView = View.Command;
            if (SpaceBattleSandbox.Strategic) SpaceBattleSandbox.Stop();
            RestoreHud(b);
            TimeControl.Set(b.resumeScale);
            Suppress(b.centre);
        }
        finally { finishing = false; battle = null; }
        LastResult = summary;
        Debug.Log("[StrategicBattle] " + summary);
        var kind = b.winner == 0 ? NotifKind.Victory : b.winner == 1 ? NotifKind.Danger : NotifKind.Info;
        NotificationManager.Instance?.Push($"Battle of {b.where}", summary, null, kind);
        return summary;
    }

    /// Write the battle back onto the Units (see RESULT in the header). Returns the summary.
    static string Apply(Battle b)
    {
        var um = UnitManager.Instance;
        int[] lost = new int[2], fled = new int[2], fought = new int[2];
        // Where each side withdraws to: away from the other side's strategic centre.
        Vector3[] sideC = new Vector3[2]; int[] sideN = new int[2];
        foreach (var r in b.recs) if (r.u != null && !r.u.IsDestroyed) { sideC[r.team] += CombatManager.PosOf(r.u); sideN[r.team]++; }
        for (int t = 0; t < 2; t++) sideC[t] = sideN[t] > 0 ? sideC[t] / sideN[t] : b.centre;
        int spread = 0;
        foreach (var r in b.recs)
        {
            var u = r.u;
            if (u == null || u.IsDestroyed) continue;
            bool loserSide = b.loser == r.team && !b.aborted;
            if (r.s == null)
            {
                // Never entered (reserve): unchanged, but it withdraws with a beaten fleet.
                if (loserSide) Relocate(u, RetreatPoint(b, sideC, r.team, spread++));
                continue;
            }
            fought[r.team]++;
            if (r.destroyed)
            {
                lost[r.team]++;
                if (CombatManager.Instance != null) CombatManager.Instance.DestroyFromBattle(u, r.killer);
                else { u.hp = 0f; um?.RemoveUnit(u); }
                continue;
            }
            u.Health = Mathf.Max(1f, u.EffectiveHealth * r.s.Hull01);
            if (u.MaxShield > 0) u.Shield = u.MaxShield * r.s.Shield01;
            if (r.usesSupply && r.spent > 0f) u.combatSupplyUsed = Mathf.Clamp01(u.combatSupplyUsed + r.spent);
            if (r.ammoCarried > 0 && r.ammoFired > 0) Magazines.SpendOrdnanceShare(u, Mathf.Clamp01(r.ammoFired / (float)r.ammoCarried));
            u.AddExperience(r.s.dealt / HpScale * 0.02f);
            if (r.s.kills > 0) u.battles++;
            if (r.joinedLate && u.status == UnitStatus.Traveling) u.travelElapsed = Mathf.Max(u.travelElapsed, u.travelDuration);   // it got here
            if (r.fled) fled[r.team]++;
            if (r.fled || loserSide) Relocate(u, RetreatPoint(b, sideC, r.team, spread++));
        }
        um?.NotifyUnitsChanged();
        string res = string.IsNullOrEmpty(b.result) ? "Battle ended." : b.result;
        return $"{res} Yours: {fought[0]} fought, {lost[0]} lost, {fled[0]} fled. Enemy: {fought[1]} fought, {lost[1]} lost, {fled[1]} fled. ({b.time:0} s)";
    }

    static Vector3 RetreatPoint(Battle b, Vector3[] sideC, int team, int i)
    {
        Vector3 away = sideC[team] - sideC[1 - team]; away.y = 0f;
        if (away.sqrMagnitude < 1e-4f) away = team == 0 ? Vector3.back : Vector3.forward;
        away.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, away);
        float lane = ((i % 7) - 3) * 2.2f;
        return b.centre + away * (RetreatDistance + (i / 7) * 2.5f) + side * lane;
    }

    /// Put a strategic ship down at a point in open space, idle (it fled the battle).
    static void Relocate(Unit u, Vector3 p)
    {
        if (u.location != null && u.location.units != null) u.location.units.Remove(u);
        u.location = null;
        u.travelTarget = null;
        u.orders.Clear();
        u.ftlPhase = FtlTravel.PhaseNone;
        u.status = UnitStatus.Idle;
        u.inSpace = true;
        u.parkPosition = p;
        CombatFlight.Forget(u);
    }

    /// The galaxy's screen HUD (top bar, income bars, tutorial banner, notices, windows) is uGUI: switch off every
    /// enabled screen-space root canvas while the battle is open, and switch exactly those back on after
    /// (play-test: they drew over the battle bars). The battle HUD is IMGUI and is not affected.
    static void HideHud(Battle b)
    {
        b.hidden.Clear();
        foreach (var c in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (c == null || !c.enabled || !c.isRootCanvas || !c.gameObject.activeInHierarchy) continue;
            if (c.renderMode == RenderMode.WorldSpace) continue;
            c.enabled = false;
            b.hidden.Add(c);
        }
    }

    static void RestoreHud(Battle b)
    {
        foreach (var c in b.hidden) if (c != null) c.enabled = true;
        b.hidden.Clear();
    }

    static StarSystemData NearestSystem(Vector3 p)
    {
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null) return null;
        StarSystemData best = null; float bd = float.MaxValue;
        foreach (var s in g.systems)
        {
            if (s == null) continue;
            Vector3 d = s.galaxyPosition - p; d.y = 0f;
            if (d.sqrMagnitude < bd) { bd = d.sqrMagnitude; best = s; }
        }
        return best;
    }

    // =========================================================================================
    // COMPARABLE STRENGTH — the Lanchester estimate (same numbers as the map fight)
    // =========================================================================================

    static void Strength(IEnumerable<Unit> ships, out float fire, out float tough)
    {
        fire = 0f; tough = 0f;
        foreach (var u in ships)
        {
            if (u == null || u.IsDestroyed) continue;
            fire += Mathf.Max(0f, u.EffectiveAttack);
            float arm = Mathf.Clamp(CombatManager.ArmouredDamage(1f, u.Armor, 1f), 0.05f, 1f);
            tough += u.Health / arm + (u.MaxShield > 0 ? u.Shield : 0f);
        }
    }

    /// Lanchester square law: strength = firepower x toughness. Ratio > 1 favours the player's side.
    public static float Ratio(IEnumerable<Unit> mine, IEnumerable<Unit> enemy)
    {
        Strength(mine, out float f0, out float t0);
        Strength(enemy, out float f1, out float t1);
        float s0 = f0 * t0, s1 = f1 * t1;
        if (s1 <= 0f) return s0 > 0f ? 99f : 1f;
        return s0 / s1;
    }

    static string PredictLine(List<Unit> mine, List<Unit> enemy)
    {
        float r = Ratio(mine, enemy);
        string word = r > 1.6f ? "favourable" : r > 1.1f ? "slightly favourable" : r > 0.9f ? "even" : r > 0.6f ? "slightly unfavourable" : "unfavourable";
        return $"Estimated odds: {word} (your strength x{r:0.00} the enemy's; auto-resolve uses the same numbers)";
    }

    /// A side's strength NOW, in the battle: firepower of the ships still in it (or in reserve) x their battle
    /// hull (and shields) back in map hit points, through their armour.
    static void Strength(Battle b, int team, out float fire, out float tough)
    {
        fire = 0f; tough = 0f;
        foreach (var r in b.recs)
        {
            if (r.team != team || r.done || r.u == null) continue;
            fire += Mathf.Max(0f, r.u.EffectiveAttack);
            float arm = Mathf.Clamp(CombatManager.ArmouredDamage(1f, r.u.Armor, 1f), 0.05f, 1f);
            float sh = r.s != null ? r.s.shield : r.shield01 * r.u.MaxShield * HpScale;
            tough += (r.Hp / arm + Mathf.Max(0f, sh)) / HpScale;
        }
    }

    static string Odds(float r) => r > 1.6f ? "favourable" : r > 1.1f ? "slightly favourable" : r > 0.9f ? "even" : r > 0.6f ? "slightly unfavourable" : "unfavourable";

    public static string Predict()
    {
        if (pending != null) return PredictLine(pending.mine, pending.enemy);
        if (battle == null) return "Predict: no battle.";
        Strength(battle, 0, out float f0, out float t0); Strength(battle, 1, out float f1, out float t1);
        float now = f1 * t1 > 0f ? f0 * t0 / (f1 * t1) : (f0 * t0 > 0f ? 99f : 1f);
        return $"Odds at the start: x{battle.startRatio:0.00} ({Odds(battle.startRatio)}). Odds now: x{now:0.00} ({Odds(now)}; ships still in the fight, their battle hull and shields). Lanchester: firepower x toughness, the numbers auto-resolve uses.";
    }

    // =========================================================================================
    // TEST API
    // =========================================================================================

    /// Spawn a hostile fleet (and a player squadron if none is near) where the camera looks and start the
    /// battle. viaPrompt: open the Take command / Auto-resolve prompt instead (answer with Choose).
    public static string DevStart(bool viaPrompt = false)
    {
        if (battle != null) return "DevStart: a battle is already running (End() first).";
        if (pending != null) return "DevStart: a battle prompt is open (Choose(true|false)).";
        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null || FactionManager.Player == null) return "DevStart: no game is running.";
        var enemy = SandboxMode.Hostile;
        if (enemy == null) return "DevStart: nobody is at war with you.";
        // Anchor: a selected ship of yours, else your armed ship nearest the camera's focus, else the focus.
        Unit anchor = null;
        foreach (var u in UnitSelection.Selected) if (u != null && !u.IsDestroyed && u.owner == FactionManager.Player) { anchor = u; break; }
        Vector3 look = DevBattle.CameraFocus();
        if (anchor == null)
        {
            float bd = 60f * 60f;
            foreach (var u in um.Units)
            {
                if (u == null || u.IsDestroyed || u.owner != FactionManager.Player || u.BaseAttack <= 0 || (u.Info != null && u.Info.isStation)) continue;
                float d = (CombatManager.PosOf(u) - look).sqrMagnitude;
                if (d < bd) { bd = d; anchor = u; }
            }
        }
        Vector3 centre = anchor != null ? CombatManager.PosOf(anchor) : look;
        centre.y = 0f;
        int armed = 0;
        foreach (var u in um.Units)
            if (u != null && !u.IsDestroyed && u.owner == FactionManager.Player && u.BaseAttack > 0 && (CombatManager.PosOf(u) - centre).sqrMagnitude < 20f * 20f) armed++;
        float ang = Random.Range(0f, Mathf.PI * 2f);
        Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
        DevPlace(um, enemy, new[] { UnitType.Cruiser, UnitType.Frigate, UnitType.Frigate, UnitType.FighterII, UnitType.FighterII, UnitType.Fighter }, centre + dir * 12f, dir);
        if (armed == 0) DevPlace(um, FactionManager.Player, new[] { UnitType.Cruiser, UnitType.Frigate, UnitType.Frigate, UnitType.FighterIII, UnitType.Fighter }, centre - dir * 3f, -dir);
        um.NotifyUnitsChanged();
        var mine = new List<Unit>(); var foes = new List<Unit>();
        Vector3 mid = centre + dir * 5f;
        Gather(mid, mine, foes);
        if (mine.Count == 0 || foes.Count == 0) return $"DevStart: spawned, but found {mine.Count} of yours and {foes.Count} hostile in range.";
        if (viaPrompt) { OpenPrompt(mid, mine, foes); return $"DevStart: prompt open at {Where} ({mine.Count} vs {foes.Count}). Choose(true) takes command, Choose(false) auto-resolves."; }
        float scale = TimeControl.Current > 0.001f ? TimeControl.Current : TimeControl.LastNonZero;
        return Begin(mid, mine, foes, scale) ? $"DevStart: battle of {Where}, {Count(0)} vs {Count(1)} ships. {Predict()}" : "DevStart: could not open the battle (see console).";
    }

    static void DevPlace(UnitManager um, Faction owner, UnitType[] types, Vector3 at, Vector3 facing)
    {
        Vector3 side = Vector3.Cross(Vector3.up, facing).normalized;
        for (int i = 0; i < types.Length; i++)
        {
            int row = (i + 1) / 2;
            float s = (i % 2 == 0 ? 1f : -1f) * row;
            var u = um.CreateUnit(types[i], owner, null);
            if (u == null) continue;
            u.devSpawned = true;
            u.inSpace = true;
            u.parkPosition = at + side * (s * 1.6f) - facing * (row * 1.2f);
            u.status = UnitStatus.Idle;
        }
    }

    /// Dev: `count` ships arrive for the hostile (or your) side and join from the edge.
    public static string Reinforce(bool hostile, int count = 3)
    {
        var b = battle; var um = UnitManager.Instance;
        if (b == null || um == null) return "Reinforce: no battle is running.";
        var f = hostile ? SandboxMode.Hostile : FactionManager.Player;
        if (f == null) return "Reinforce: no such faction.";
        var types = new UnitType[Mathf.Clamp(count, 1, 30)];
        for (int i = 0; i < types.Length; i++) types[i] = i % 3 == 0 ? UnitType.Frigate : UnitType.FighterII;
        DevPlace(um, f, types, b.centre + Vector3.right * 4f, Vector3.forward);
        um.NotifyUnitsChanged();
        ScanArrivals();
        return $"Reinforce: {types.Length} {(hostile ? "hostile" : "friendly")} ships joined ({Reserve(hostile ? 1 : 0)} waiting to enter).";
    }

    /// Orders to all your ships (or switch view): "hold", "engage", "retreat", "attack" (nearest enemy capital,
    /// else nearest), "move x z" (arena metres from the centre), "fly" (your biggest ship), "command".
    public static string Order(string what)
    {
        var w = SpaceBattleSandbox.World;
        if (battle == null || w == null) return "Order: no battle is running.";
        var mine = new List<SbShip>();
        foreach (var r in battle.recs) if (r.controllable && !r.done && r.s != null && r.s.alive) mine.Add(r.s);
        string[] a = (what ?? "").Trim().ToLowerInvariant().Split(' ');
        switch (a[0])
        {
            case "hold": return $"Hold: {Command(mine, SbCmd.Hold)} ships.";
            case "engage": case "free": return $"Engage freely: {Command(mine, SbCmd.None)} ships.";
            case "retreat": return $"Retreat: {Command(mine, SbCmd.Retreat)} ships.";
            case "attack":
            {
                SbShip t = null; float bd = float.MaxValue; Vector3 c = Vector3.zero;
                foreach (var s in mine) c += s.pos; if (mine.Count > 0) c /= mine.Count;
                foreach (var s in w.ships) if (s.alive && !s.dying && s.team == 1 && !s.jumped) { float d = (s.pos - c).sqrMagnitude * (s.Capital ? 0.25f : 1f); if (d < bd) { bd = d; t = s; } }
                if (t == null) return "Attack: no enemy in the arena.";
                return $"Attack {t.name}: {Command(mine, SbCmd.Attack, default, t)} ships.";
            }
            case "move":
                if (a.Length < 3 || !float.TryParse(a[1], out float x) || !float.TryParse(a[2], out float z)) return "Order(\"move x z\") (metres from the arena centre).";
                return $"Move to ({x:0}, {z:0}): {Command(mine, SbCmd.Move, w.origin + new Vector3(x, 0f, z))} ships.";
            case "fly":
            {
                SbShip best = null;
                foreach (var s in mine) if (best == null || s.boundR > best.boundR) best = s;
                return Fly(best) ? $"Flying {best.name} (X returns to the command view)." : "Fly: none of your ships can be flown.";
            }
            case "command": ToCommand(); return "Command view.";
        }
        return "Order: hold | engage | retreat | attack | move x z | fly | command";
    }

    /// Step the battle `seconds` at 50 Hz now (a flown ship on autopilot). Finishes it if it ends.
    public static string Simulate(float seconds)
    {
        var w = SpaceBattleSandbox.World;
        if (battle == null || w == null) return pending != null ? "Simulate: a prompt is open (Choose(true) first)." : "Simulate: no battle is running.";
        float t0 = battle.time;
        float h0 = SideHull01(0), h1 = SideHull01(1);
        SbAudio.Mute = true;
        int steps = Mathf.CeilToInt(Mathf.Max(0f, seconds) / StepDt);
        var p = w.player;
        bool auto = p != null && p.brain == null;
        if (auto) p.brain = flownBrain ?? new SbBrain(p, SbBrain.RoleFor(p.hull));
        try
        {
            for (int i = 0; i < steps && battle != null && battle.phase != Phase.Over; i++) w.Step(StepDt);
        }
        finally
        {
            SbAudio.Mute = false;
            if (auto && p != null && w.player == p && p.alive) p.brain = null;
        }
        if (battle == null) return "Simulate: the battle was closed. " + LastResult;
        string line = $"Simulated {battle.time - t0:0.0}s: your hull {h0 * 100f:0}% -> {SideHull01(0) * 100f:0}%, supply {Pct(SideSupply(0))}; enemy hull {h1 * 100f:0}% -> {SideHull01(1) * 100f:0}%, supply {Pct(SideSupply(1))}; in arena {InArena(0)} vs {InArena(1)}, reserve {Reserve(0)} vs {Reserve(1)}, phase {battle.phase}.";
        if (battle.phase == Phase.Over) return line + " " + Finish();
        return line;
    }

    static string Pct(float f) => f < 0f ? "n/a" : (f * 100f).ToString("0") + "%";

    /// The arena sky's renderers and the camera (SpaceBattleSandbox.SkyStatus), for backdrop checks.
    public static string SkyStatus() => SpaceBattleSandbox.SkyStatus();

    public static string Status()
    {
        if (pending != null)
        {
            PromptInfo(out string where, out string m, out string e, out string odds, out string rule);
            return $"Battle prompt open at {where}: yours {m}; enemy {e}. {odds}. {rule}. Choose(true) / Choose(false).";
        }
        var b = battle;
        if (b == null) return "Strategic battle: none running." + (string.IsNullOrEmpty(LastResult) ? "" : " Last: " + LastResult);
        var sb = new StringBuilder(1024);
        sb.AppendLine($"Battle of {b.where}, t={b.time:0.0}s, phase {b.phase}{(b.phase == Phase.Rout ? $" (loser {(b.loser == 0 ? "you" : "enemy")}, {b.routT:0}s left)" : "")}, view {CurrentView}{(SpaceBattleSandbox.Paused ? " PAUSED" : "")}{(string.IsNullOrEmpty(b.result) ? "" : " | " + b.result)}");
        sb.AppendLine($"Yours: hull {SideHull01(0) * 100f:0}% supply {Pct(SideSupply(0))} | {InArena(0)} in arena, {Reserve(0)} reserve, {Remaining(0)} remaining of {Count(0)}");
        sb.AppendLine($"Enemy: hull {SideHull01(1) * 100f:0}% supply {Pct(SideSupply(1))} | {InArena(1)} in arena, {Reserve(1)} reserve, {Remaining(1)} remaining of {Count(1)}");
        sb.AppendLine(Predict());
        foreach (var r in b.recs)
        {
            string st = r.destroyed ? "DESTROYED" : r.fled ? "FLED" : r.reserve ? "reserve" : r.s == null ? "-" : r.s.dying ? "BREAKING UP" : "fighting";
            sb.Append($"  [{(r.team == 0 ? "you" : "foe")}] {r.u?.name} ({HullFor(r.u)}): {st}");
            if (r.s != null) sb.Append($" hull {r.s.Hull01 * 100f:0}% shield {r.s.Shield01 * 100f:0}% dmgK {r.s.dmgK:0.00} armour x{r.s.armourK:0.00} dealt {r.s.dealt:0} kills {r.s.kills} order {(r.s.brain != null ? r.s.brain.cmd + " / " + r.s.brain.state : r.s.isPlayer ? "FLOWN" : "-")}");
            sb.AppendLine($" supply {Pct(r.usesSupply ? r.Supply : -1f)} ammo {r.ammoFired}/{r.ammoCarried}{(r.joinedLate ? " (late arrival)" : "")}");
        }
        return sb.ToString();
    }
}

/// The Take command / Auto-resolve window, while the galaxy waits (IMGUI, like the battle HUD).
public class StrategicBattlePrompt : MonoBehaviour
{
    GUIStyle title, body, button;

    void Update()
    {
        if (!StrategicBattle.Prompting) { Destroy(gameObject); return; }
        if (!TimeControl.IsPaused) TimeControl.Pause();   // the galaxy waits for the answer
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) PlayerCommands.BattleChoice(true);
        else if (Input.GetKeyDown(KeyCode.A) && !UIFactory.IsTypingInField()) PlayerCommands.BattleChoice(false);
    }

    void OnGUI()
    {
        if (!StrategicBattle.Prompting) return;
        if (title == null)
        {
            title = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, richText = true };
            body = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true, richText = true, alignment = TextAnchor.UpperCenter };
            button = new GUIStyle(GUI.skin.button) { fontSize = 16, fontStyle = FontStyle.Bold };
        }
        GUI.depth = -100;
        StrategicBattle.PromptInfo(out string where, out string mine, out string enemy, out string odds, out string rule);
        float W = 560f, H = 270f;
        var r = new Rect((Screen.width - W) * 0.5f, (Screen.height - H) * 0.4f, W, H);
        var o = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.85f); GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = new Color(1f, 0.6f, 0.3f, 0.9f); GUI.DrawTexture(new Rect(r.x, r.y, r.width, 3f), Texture2D.whiteTexture);
        GUI.color = o;
        GUI.Label(new Rect(r.x, r.y + 12f, W, 30f), $"HOSTILE CONTACT — {where.ToUpperInvariant()}", title);
        GUI.Label(new Rect(r.x + 20f, r.y + 52f, W - 40f, 22f), $"<color=#8cc8ff><b>Yours:</b> {mine}</color>", body);
        GUI.Label(new Rect(r.x + 20f, r.y + 76f, W - 40f, 22f), $"<color=#ff8c78><b>Enemy:</b> {enemy}</color>", body);
        GUI.Label(new Rect(r.x + 20f, r.y + 104f, W - 40f, 40f), odds, body);
        if (GUI.Button(new Rect(r.x + 40f, r.y + 160f, 220f, 44f), "Take command (Enter)", button)) PlayerCommands.BattleChoice(true);
        if (GUI.Button(new Rect(r.x + W - 260f, r.y + 160f, 220f, 44f), "Auto-resolve (A)", button)) PlayerCommands.BattleChoice(false);
        GUI.Label(new Rect(r.x + 20f, r.y + 216f, W - 40f, 44f), $"<size=11><color=#9aa4b4>{rule}. Saving is disabled during a battle.</color></size>", body);
    }
}

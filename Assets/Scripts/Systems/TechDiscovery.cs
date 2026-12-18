using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// TECH DISCOVERY — the staged discovery of SECRET technologies (tech tree v2 phase A5, 2026-12-10).
// Data: TechContentSecrets (the routes). Design: docs/tech-tree-v2.md "Secret techs v2: discovery".
//
// Per faction, per secret: how many times each clue has landed, a stage (Unknown → Rumour → Fragment →
// Understood, never backwards) and, for rivals, slow study points. The player's state drives the research
// window ("?" nodes, the clue journal) and the notifications; a rival's grants it the tech quietly and
// feeds the player's "rival:" and "salvage:" clues.
//
// CLUE KEYS. Fired by the game (one line at each site):
//   ruins:<civ>  ruins:<civ>@<BodyType>  ruins:any     ResearchTaskManager.Complete (civ from "Ruins of X")
//   poi:<Kind>   poi:<Kind>@<BodyType>                 ResearchTaskManager.Complete (Mystery POI kind)
//   derelict:<Orbit>  derelict:vael                    AnomalyWindow.StudyDerelict
//   comet:<Payload>  comet:any                         CometManager.Study
//   deep:<BodyType>  deep:scope  deep:any              UnitManager.CompleteDeep (scope = a ship with Survey Scopes)
//   quake:<Severity>  quake:any                        EarthquakeManager.Strike (player worlds)
//   debris:<techId>  debris:any                        DebrisManager.Complete
//   kill:species:<n> kill:alien kill:ownerless kill:station kill:any   CombatManager.Destroy (the player's kills)
//   salvage:<secretId>                                 the same kill, when the victim's people know that secret
// Polled every two seconds (a state, so it lands in full the first time it holds):
//   species:<n> tech:<id> civtechs:<n> colony:<BodyType> colonies:<n> building:<SurfaceBuildingType>
//   terraform insys:blackhole gate own:<UnitType> contact:<n|any> vael:<i> vaelcount:<n> schematics:<n>
//   level:<n> stage:<secretId>:<n> revealed:<techId> rival:<secretId>
//
// Contact (met species) is sticky and saved: a rival people's ship or world in a system where the player has
// a ship or a world. Main thread only. Saved in SaveGame.secretDiscovery (SecretDiscoveryDTO).
// ============================================================================================
public static class TechDiscovery
{
    // Clue kinds (SecretClue.kind). Fired = matched by key only.
    const int KFired = 0, KSpecies = 1, KTech = 2, KCivTechs = 3, KColony = 4, KColonies = 5, KBuilding = 6,
              KTerraform = 7, KInSys = 8, KGate = 9, KOwn = 10, KContact = 11, KVael = 12, KVaelCount = 13,
              KSchematics = 14, KLevel = 15, KStage = 16, KRevealed = 17, KRival = 18;

    sealed class State
    {
        public int[] hits;
        public int bonus;     // a rival's study points
        public int stage;     // SecretStage, never lowered
        public bool done;     // player: the on-research insight was given; rival: the tech was granted
    }

    static readonly Dictionary<int, Dictionary<string, State>> states = new Dictionary<int, Dictionary<string, State>>();
    static readonly HashSet<int> met = new HashSet<int>();   // species the player has met

    /// Bumped whenever the PLAYER's discovery state changes (the research window's rebuild signature).
    public static int Version { get; private set; }

    static float pollAt;
    static bool quiet = true;       // the first poll after a new game / load lands silently
    static float rivalDays;
    const float PollSeconds = 2f;
    const float RivalStepDays = 20f, RivalStudyChance = 0.12f;

    static int PlayerId { get { var p = FactionManager.Player; return p != null ? p.id : 0; } }

    // ---------------------------------------------------------------------------------------------
    // Parsing (once per clue, at data build — touches no game state)
    // ---------------------------------------------------------------------------------------------
    public static void Parse(SecretClue c)
    {
        if (c == null || c.kind >= 0) return;
        string key = c.key ?? "";
        int colon = key.IndexOf(':');
        string pre = colon < 0 ? key : key.Substring(0, colon);
        string arg = colon < 0 ? "" : key.Substring(colon + 1);
        c.arg = arg; c.argInt = -1;
        int n;
        switch (pre)
        {
            case "species": c.kind = KSpecies; c.argInt = int.TryParse(arg, out n) ? n : -1; break;
            case "tech": c.kind = KTech; break;
            case "civtechs": c.kind = KCivTechs; c.argInt = int.TryParse(arg, out n) ? n : 1; break;
            case "colony": c.kind = KColony; c.argInt = System.Enum.TryParse(arg, out CelestialBodyType bt) ? (int)bt : -1; break;
            case "colonies": c.kind = KColonies; c.argInt = int.TryParse(arg, out n) ? n : 1; break;
            case "building": c.kind = KBuilding; c.argInt = System.Enum.TryParse(arg, out SurfaceBuildingType sb) ? (int)sb : -1; break;
            case "terraform": c.kind = KTerraform; break;
            case "insys": c.kind = KInSys; break;
            case "gate": c.kind = KGate; break;
            case "own": c.kind = KOwn; c.argInt = System.Enum.TryParse(arg, out UnitType ut) ? (int)ut : -1; break;
            case "contact": c.kind = KContact; c.argInt = int.TryParse(arg, out n) ? n : -1; break;   // "any" = -1
            case "vael": c.kind = KVael; c.argInt = int.TryParse(arg, out n) ? n : -1; break;
            case "vaelcount": c.kind = KVaelCount; c.argInt = int.TryParse(arg, out n) ? n : 1; break;
            case "schematics": c.kind = KSchematics; c.argInt = int.TryParse(arg, out n) ? n : 1; break;
            case "level": c.kind = KLevel; c.argInt = int.TryParse(arg, out n) ? n : 1; break;
            case "stage":
            {
                c.kind = KStage;
                int c2 = arg.LastIndexOf(':');
                if (c2 > 0) { c.argInt = int.TryParse(arg.Substring(c2 + 1), out n) ? n : 3; c.arg = arg.Substring(0, c2); }
                else c.argInt = 3;
                break;
            }
            case "revealed": c.kind = KRevealed; break;
            case "rival": c.kind = KRival; break;
            default: c.kind = KFired; break;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // State
    // ---------------------------------------------------------------------------------------------
    static State StateOf(int fid, SecretDef d)
    {
        if (!states.TryGetValue(fid, out var map)) { map = new Dictionary<string, State>(); states[fid] = map; }
        if (!map.TryGetValue(d.id, out var s)) { s = new State { hits = new int[d.clues.Count] }; map[d.id] = s; }
        else if (s.hits == null || s.hits.Length != d.clues.Count) System.Array.Resize(ref s.hits, d.clues.Count);
        return s;
    }

    static State Peek(int fid, string id)
        => states.TryGetValue(fid, out var map) && map.TryGetValue(id, out var s) ? s : null;

    static int SpeciesOfFaction(int fid)
    {
        if (fid == PlayerId) return SpeciesManager.CurrentIndex;
        var prof = FactionAI.ProfileFor(FactionManager.Get(fid));
        return prof != null ? prof.speciesIndex : -1;
    }

    static int PointsOf(SecretDef d, State s, int species)
    {
        int mult = d.native >= 0 && d.native == species ? 2 : 1;
        int p = s.bonus;
        for (int i = 0; i < d.clues.Count && i < s.hits.Length; i++)
            p += Mathf.Min(s.hits[i], d.clues[i].times) * d.clues[i].points * mult;
        return p;
    }

    static bool ClueComplete(SecretDef d, State s, string key)
    {
        int i = d.IndexOf(key);
        return i >= 0 && i < s.hits.Length && s.hits[i] >= d.clues[i].times;
    }

    static bool StepMet(SecretDef d, State s, SecretStep step)
    {
        foreach (var k in step.anyOf) if (ClueComplete(d, s, k)) return true;
        return false;
    }

    static int ComputeStage(SecretDef d, State s, int species)
    {
        if (s.stage >= (int)SecretStage.Understood) return s.stage;
        int pts = PointsOf(d, s, species);
        int st = pts >= 1 ? 1 : 0;
        if (pts >= d.fragmentAt) st = 2;
        if (pts >= d.understoodAt)
        {
            bool all = true;
            foreach (var step in d.steps) if (!StepMet(d, s, step)) { all = false; break; }
            if (all) st = 3;
        }
        return Mathf.Max(s.stage, st);
    }

    // ---------------------------------------------------------------------------------------------
    // Firing (the player's events)
    // ---------------------------------------------------------------------------------------------
    /// A discovery event happened to the player. Every secret with a clue of this key takes one hit.
    public static void Fire(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        int fid = PlayerId, sp = SpeciesManager.CurrentIndex;
        var defs = TechContentSecrets.Defs;
        for (int k = 0; k < defs.Count; k++)
        {
            var d = defs[k];
            int i = d.IndexOf(key);
            if (i < 0) continue;
            var s = StateOf(fid, d);
            if (s.stage >= (int)SecretStage.Understood || s.hits[i] >= d.clues[i].times) continue;
            s.hits[i]++;
            Version++;
            Evaluate(d, s, sp, d.clues[i], true);   // a real event, as it happens: always announced
        }
    }

    static void Evaluate(SecretDef d, State s, int species, SecretClue landed, bool notify)
    {
        int before = s.stage;
        int after = ComputeStage(d, s, species);
        if (after > before)
        {
            s.stage = after;
            Version++;
            OnStage(d, before, after, landed, notify);
        }
        else if (notify && landed != null && landed.points > 0 && d.show == SecretMode.Mystery && before >= 1 && before < 3)
            Notify("A clue to an unknown technology", landed.found + "\n" + Progress(d), d.id, NotifKind.Research);
    }

    static void OnStage(SecretDef d, int before, int after, SecretClue landed, bool notify)
    {
        if (after >= (int)SecretStage.Understood) { Unlock(d, notify); return; }
        if (!notify || d.show != SecretMode.Mystery) return;
        string found = landed != null && !string.IsNullOrEmpty(landed.found) ? "\nClue: " + landed.found : "";
        if (after == (int)SecretStage.Rumour)
            Notify("A rumour of something unknown", RumourText(d.id) + found + "\n" + LeadLine(d, 1), d.id, NotifKind.Discovery);
        else
            Notify("A fragment of something: " + d.kind, RumourText(d.id) + found + "\nIt still needs: " + Requirement(d.id), d.id, NotifKind.Discovery);
    }

    static void Unlock(SecretDef d, bool notify)
    {
        var t = TechDatabase.Get(d.id);
        if (t == null) return;
        if (d.unlock == SecretUnlock.Instant)
        {
            if (TechManager.IsResearched(d.id)) return;
            TechManager.Grant(d.id);
            ApplyInsight(d, StateOf(PlayerId, d));
            // Granted silently on a load / new game catch-up; announced otherwise (Hidden ones included —
            // this is the moment they appear).
            if (notify)
                Notify("Secret technology mastered: " + t.name,
                       d.lore + "\n" + (string.IsNullOrEmpty(t.unlockNote) ? t.desc : t.unlockNote), d.id, NotifKind.Ancient);
            return;
        }
        if (!TechManager.IsRevealed(d.id) && !TechManager.IsResearched(d.id))
            TechManager.Reveal(t, "Understood at last: " + d.lore + " It can now be researched.");
    }

    static void ApplyInsight(SecretDef d, State s)
    {
        if (s.done) return;
        s.done = true;
        if (!string.IsNullOrEmpty(d.insightId) && d.insightAmount > 0f)
        {
            var t = TechDatabase.Get(d.id);
            TechManager.AddInsight(d.insightId, d.insightAmount, "Learned from " + (t != null ? t.name : d.id) + ".");
        }
    }

    static void Notify(string title, string body, string id, NotifKind kind)
    {
        var nm = NotificationManager.Instance;
        if (nm == null) return;
        string sel = id;
        nm.Push(title, body, () => ResearchWindow.ShowTech(sel), kind);
    }

    // ---------------------------------------------------------------------------------------------
    // The hooks (one line at each site)
    // ---------------------------------------------------------------------------------------------
    static readonly string[] RuinCivs =
    { "Velari", "velari", "Themis", "themis", "Kadesh", "kadesh", "Sunken Choir", "choir", "Iron Prophets", "iron",
      "Umbral", "umbral", "First Builders", "builders", "Ashen Court", "ashen", "Lattice Kings", "lattice", "Pale Synod", "synod" };

    /// The precursor civilisation of a ruin, from its title ("Ruins of the Pale Synod" -> "synod"), or null.
    public static string RuinCiv(string title)
    {
        if (string.IsNullOrEmpty(title)) return null;
        for (int i = 0; i + 1 < RuinCivs.Length; i += 2)
            if (title.IndexOf(RuinCivs[i], System.StringComparison.OrdinalIgnoreCase) >= 0) return RuinCivs[i + 1];
        return null;
    }

    /// A ruin or anomaly excavation finished (ResearchTaskManager — always the player's).
    public static void OnSiteStudied(PointOfInterest poi, CelestialBody body)
    {
        if (poi == null) return;
        string at = body != null ? body.type.ToString() : null;   // the "<key>@<BodyType>" suffix
        if (poi.type == POIType.AncientRuins)
        {
            Fire("ruins:any");
            string civ = RuinCiv(poi.title);
            if (civ == null) return;
            Fire("ruins:" + civ);
            if (at != null) Fire("ruins:" + civ + '@' + at);
        }
        else if (poi.type == POIType.Mystery && !string.IsNullOrEmpty(poi.kind))
        {
            Fire("poi:" + poi.kind);
            if (at != null) Fire("poi:" + poi.kind + '@' + at);
        }
    }

    public static void OnDerelictStudied(Derelict d)
    {
        if (d == null) return;
        Fire("derelict:" + d.orbit);
        if (d.clueIndex >= 0) Fire("derelict:vael");
    }

    public static void OnCometStudied(Comet c)
    {
        if (c == null) return;
        Fire("comet:" + c.payload);
        Fire("comet:any");
    }

    /// A deep survey finished. `u` null = the Dev control (counts as the player's).
    public static void OnDeepSurvey(Unit u, CelestialBody b)
    {
        if (b == null || (u != null && u.owner != FactionManager.Player)) return;
        Fire("deep:" + b.type);
        Fire("deep:any");
        if (u != null && ShipBays.IsScience(u)) Fire("deep:scope");
    }

    /// An earthquake struck. Only the player's worlds count (it is their seismographs).
    public static void OnQuake(CelestialBody b, string severity)
    {
        if (b == null || b.owner != FactionManager.Player) return;
        Fire("quake:" + severity);
        Fire("quake:any");
    }

    public static void OnDebrisStudied(DebrisField f)
    {
        if (f == null) return;
        Fire("debris:any");
        if (!string.IsNullOrEmpty(f.tech)) Fire("debris:" + f.tech);
    }

    /// A ship or station was destroyed. Only the player's kills are discoveries.
    public static void OnShipDestroyed(Unit victim, Unit killer)
    {
        if (victim == null || killer == null || killer.owner != FactionManager.Player || victim.owner == FactionManager.Player) return;
        if (victim.devSpawned) return;   // a Dev / Sandbox target teaches nothing (2026-12-18)
        Fire("kill:any");
        var info = victim.Info;
        if (info != null && info.isStation) Fire("kill:station");
        if (victim.owner == null) { Fire("kill:ownerless"); Fire("kill:alien"); return; }
        int sp = SpeciesOfFaction(victim.owner.id);
        if (sp >= 0) Fire("kill:species:" + sp);
        if (sp != SpeciesManager.CurrentIndex) Fire("kill:alien");
        // What the victim's people have learned comes apart in the wreck.
        if (states.TryGetValue(victim.owner.id, out var map))
            foreach (var kv in map)
                if (kv.Value.stage >= (int)SecretStage.Understood) Fire("salvage:" + kv.Key);
    }

    // ---------------------------------------------------------------------------------------------
    // Tick: polled clues (player) and rival study
    // ---------------------------------------------------------------------------------------------
    public static void Tick(float dtDays)
    {
        if (FactionManager.Player == null) return;
        if (dtDays > 0f)
        {
            rivalDays += dtDays;
            if (rivalDays >= RivalStepDays) { rivalDays -= RivalStepDays; if (rivalDays > RivalStepDays) rivalDays = 0f; RivalStep(); }
        }
        if (Time.unscaledTime < pollAt) return;
        pollAt = Time.unscaledTime + PollSeconds;
        Poll();
    }

    // World facts, gathered once per poll and only when a pending clue needs them.
    static readonly bool[] colonyType = new bool[System.Enum.GetValues(typeof(CelestialBodyType)).Length];
    static readonly bool[] ownType = new bool[System.Enum.GetValues(typeof(UnitType)).Length];
    static int colonies;
    static bool terraform, inBlackHole, ownGate;
    static readonly HashSet<StarSystemData> playerSys = new HashSet<StarSystemData>();
    static readonly List<(StarSystemData sys, int species)> rivalPresence = new List<(StarSystemData sys, int species)>();

    static void Poll()
    {
        // Dev "grant every technology" is undone when switched off: no polled clue (tech:, civtechs:, stage:)
        // may land, and nothing may be unlocked, on the strength of it.
        if (DevCheats.AllTechGranted) return;
        int fid = PlayerId, sp = SpeciesManager.CurrentIndex;
        var defs = TechContentSecrets.Defs;
        bool needWorld = false, needContact = false;
        for (int k = 0; k < defs.Count; k++)
        {
            var d = defs[k];
            var s = StateOf(fid, d);
            // A tech researched or revealed some other way (its old rule, debris insight) is Understood. Not
            // while Dev "grant every technology" is on: that grant is undone when it is switched off.
            bool granting = DevCheats.AllTechGranted;
            if (s.stage < 3 && !granting && (TechManager.IsResearched(d.id) || TechManager.IsRevealed(d.id)))
            { s.stage = 3; Version++; }
            if (s.stage >= 3) continue;
            for (int i = 0; i < d.clues.Count; i++)
            {
                if (s.hits[i] >= d.clues[i].times) continue;
                int kind = d.clues[i].kind;
                if (kind == KColony || kind == KColonies || kind == KTerraform || kind == KInSys || kind == KGate || kind == KOwn) needWorld = true;
                if (kind == KContact || kind == KRival) needContact = true;
            }
        }
        if (needWorld || needContact) GatherFacts(needContact);

        bool notify = !quiet;
        for (int k = 0; k < defs.Count; k++)
        {
            var d = defs[k];
            var s = StateOf(fid, d);
            if (s.stage >= 3)
            {
                if (DevCheats.AllTechGranted) continue;
                // Understood but not unlocked (a Dev grant switched off, a save edited by hand): unlock it again.
                if (d.unlock == SecretUnlock.Instant ? !TechManager.IsResearched(d.id)
                                                     : !TechManager.IsResearched(d.id) && !TechManager.IsRevealed(d.id))
                    Unlock(d, false);
                // A Research secret's one-time insight lands once it is researched.
                if (!s.done && TechManager.IsResearched(d.id)) ApplyInsight(d, s);
                continue;
            }
            SecretClue landed = null;
            for (int i = 0; i < d.clues.Count; i++)
            {
                var c = d.clues[i];
                if (c.kind == KFired || s.hits[i] >= c.times || !Holds(c, sp)) continue;
                s.hits[i] = c.times;   // a state: lands in full
                Version++;
                if (landed == null || c.points > landed.points) landed = c;
            }
            if (landed != null) Evaluate(d, s, sp, landed, notify);
        }
        quiet = false;
    }

    static bool Holds(SecretClue c, int species)
    {
        switch (c.kind)
        {
            case KSpecies: return c.argInt == species;
            case KTech: return !string.IsNullOrEmpty(c.arg) && TechDatabase.Get(c.arg) != null && TechContent.Has(c.arg);
            case KCivTechs: return CivTechsResearched(species) >= c.argInt;
            case KColony: return c.argInt >= 0 && c.argInt < colonyType.Length && colonyType[c.argInt];
            case KColonies: return colonies >= c.argInt;
            case KBuilding: return c.argInt >= 0 && (TechManager.PlayerHasBuilding((SurfaceBuildingType)c.argInt)
                // 2026-12-10: a Sylvan world's Planet Capitol IS the Mother Tree now (SylvanWays); the old
                // placeable MotherTree is retired, so "building:MotherTree" also counts a Sylvan capitol.
                || (c.argInt == (int)SurfaceBuildingType.MotherTree && species == SylvanWays.SpeciesIndex
                    && TechManager.PlayerHasBuilding(SurfaceBuildingType.PlanetCapitol)));
            case KTerraform: return terraform;
            case KInSys: return c.arg == "blackhole" && inBlackHole;
            case KGate: return ownGate;
            case KOwn: return c.argInt >= 0 && c.argInt < ownType.Length && ownType[c.argInt];
            case KContact: return c.argInt < 0 ? met.Count > 0 : met.Contains(c.argInt);
            case KVael: return c.argInt >= 0 && AncientClues.IsFound(c.argInt);
            case KVaelCount: return AncientClues.FoundCount >= c.argInt;
            case KSchematics: return AncientLore.SchematicsFound >= c.argInt;
            case KLevel: return EmpireTech.Level >= c.argInt;
            case KStage: return (int)StageOf(c.arg) >= c.argInt;
            case KRevealed: return TechManager.IsRevealed(c.arg) || TechManager.IsResearched(c.arg);
            case KRival: return RivalKnownToPlayer(c.arg);
            default: return false;
        }
    }

    static int CivTechsResearched(int species)
    {
        int n = 0;
        foreach (var t in TechDatabase.All)
            if (t.species >= 0 && t.species == species && TechManager.IsResearched(t.id)) n++;
        return n;
    }

    static void GatherFacts(bool contact)
    {
        System.Array.Clear(colonyType, 0, colonyType.Length);
        System.Array.Clear(ownType, 0, ownType.Length);
        colonies = 0; terraform = false; inBlackHole = false; ownGate = false;
        playerSys.Clear(); rivalPresence.Clear();
        var player = FactionManager.Player;
        // Index loops, not SystemContext.AllBodies() / foreach over IReadOnlyList: no iterator garbage per poll.
        var g = SystemContext.Galaxy;
        if (g != null)
        {
            for (int si = 0; si < g.systems.Count; si++)
            {
                var gs = g.systems[si];
                if (gs == null) continue;
                for (int bi = 0; bi < gs.bodies.Count; bi++)
                {
                    var b = gs.bodies[bi];
                    if (b == null) continue;
                    FactBody(b, player, contact);
                    for (int mi = 0; mi < b.moons.Count; mi++) FactBody(b.moons[mi], player, contact);
                }
            }
        }
        else
        {
            var bodies = SystemContext.Bodies;
            for (int bi = 0; bi < bodies.Count; bi++)
            {
                var b = bodies[bi];
                if (b == null) continue;
                FactBody(b, player, contact);
                for (int mi = 0; mi < b.moons.Count; mi++) FactBody(b.moons[mi], player, contact);
            }
        }
        var um = UnitManager.Instance;
        if (um != null)
            for (int ui0 = 0; ui0 < um.Units.Count; ui0++)
            {
                var u = um.Units[ui0];
                // A Dev / Sandbox spawn is neither a build nor a contact (2026-12-18).
                if (u == null || u.owner == null || u.IsDestroyed || u.devSpawned) continue;
                if (u.owner == player)
                {
                    int ui = (int)u.type;
                    if (ui >= 0 && ui < ownType.Length) ownType[ui] = true;
                    if (u.type == UnitType.WormholeGate) ownGate = true;
                    var sys = ShipRoster.SystemOf(u);
                    if (sys != null) { playerSys.Add(sys); if (sys.isBlackHole) inBlackHole = true; }
                }
                else if (contact)
                {
                    int rs = SpeciesOfFaction(u.owner.id);
                    if (rs < 0 || met.Contains(rs)) continue;
                    var sys = ShipRoster.SystemOf(u);
                    if (sys != null) rivalPresence.Add((sys, rs));
                }
            }
        if (!contact) return;
        foreach (var rp in rivalPresence)
            if (playerSys.Contains(rp.sys) && met.Add(rp.species)) Version++;
    }

    static void FactBody(CelestialBody b, Faction player, bool contact)
    {
        if (b == null || b.owner == null) return;
        var sys = b.system != null ? b.system : SystemPresence.SystemOf(b);
        if (b.owner == player)
        {
            colonies++;
            int ti = (int)b.type;
            if (ti >= 0 && ti < colonyType.Length) colonyType[ti] = true;
            if (b.terraforming) terraform = true;
            if (sys != null) playerSys.Add(sys);
        }
        else if (contact && sys != null)
        {
            int rs = SpeciesOfFaction(b.owner.id);
            if (rs >= 0) rivalPresence.Add((sys, rs));
        }
    }

    // A rival people that the player has met knows this secret.
    static bool RivalKnownToPlayer(string id)
    {
        foreach (var kv in states)
        {
            if (kv.Key == PlayerId) continue;
            if (!kv.Value.TryGetValue(id, out var s) || s.stage < 3) continue;
            int rs = SpeciesOfFaction(kv.Key);
            if (rs >= 0 && met.Contains(rs)) return true;
        }
        return false;
    }

    /// Does this rival faction understand the secret?
    public static bool RivalKnows(Faction f, string id)
    {
        if (f == null) return false;
        var s = Peek(f.id, id);
        return s != null && s.stage >= 3;
    }

    // Rivals study the secrets of their own people (a secret's native species), slowly, and are granted the
    // tech when they understand it and hold its prerequisites. Simple on purpose.
    static void RivalStep()
    {
        var defs = TechContentSecrets.Defs;
        foreach (var f in FactionManager.All)
        {
            if (f == null || f.relation == FactionRelation.Player) continue;
            var prof = FactionAI.ProfileFor(f);
            if (prof == null) continue;
            FactionResearchState rs = null;
            foreach (var st in FactionResearch.All) if (st.factionId == f.id) { rs = st; break; }
            if (rs == null) continue;   // no worlds, no research yet
            for (int k = 0; k < defs.Count; k++)
            {
                var d = defs[k];
                if (d.native < 0 || d.native != prof.speciesIndex) continue;
                var s = StateOf(f.id, d);
                if (s.stage < 3 && Random.value < RivalStudyChance)
                {
                    s.bonus++;
                    int st = s.bonus >= d.understoodAt ? 3 : s.bonus >= d.fragmentAt ? 2 : 1;
                    if (st > s.stage) s.stage = st;
                }
                if (s.stage < 3 || s.done || rs.researched.Contains(d.id)) continue;
                var t = TechDatabase.Get(d.id);
                if (t == null) continue;
                bool ok = true;
                if (d.unlock == SecretUnlock.Research && t.prereqs != null)
                    foreach (var p in t.prereqs) if (!rs.researched.Contains(p)) { ok = false; break; }
                if (!ok) continue;
                rs.researched.Add(d.id);
                s.done = true;
                TechHooks.MarkDirty();
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Queries for the research window (built on demand: selection, hover)
    // ---------------------------------------------------------------------------------------------
    public static bool IsTracked(string id) => TechContentSecrets.Get(id) != null;

    /// The player's stage for this secret (Understood also when the tech is revealed or researched).
    public static SecretStage StageOf(string id)
    {
        if (string.IsNullOrEmpty(id)) return SecretStage.Unknown;
        if (TechManager.IsResearched(id) || TechManager.IsRevealed(id)) return SecretStage.Understood;
        var s = Peek(PlayerId, id);
        return s != null ? (SecretStage)Mathf.Clamp(s.stage, 0, 3) : SecretStage.Unknown;
    }

    /// Drawn as a "?" node: a Mystery-mode secret at Rumour or Fragment.
    public static bool ShowsAsMystery(string id)
    {
        var d = TechContentSecrets.Get(id);
        if (d == null || d.show != SecretMode.Mystery) return false;
        var st = StageOf(id);
        return st == SecretStage.Rumour || st == SecretStage.Fragment;
    }

    public static int Points(string id)
    {
        var d = TechContentSecrets.Get(id);
        var s = d != null ? Peek(PlayerId, id) : null;
        return s != null ? PointsOf(d, s, SpeciesManager.CurrentIndex) : 0;
    }

    public static string RumourText(string id)
    {
        var d = TechContentSecrets.Get(id);
        if (d == null) return "";
        return d.native >= 0 && d.native == SpeciesManager.CurrentIndex && !string.IsNullOrEmpty(d.nativeRumour) ? d.nativeRumour : d.rumour;
    }

    public static string KindText(string id) { var d = TechContentSecrets.Get(id); return d != null ? d.kind : ""; }

    /// "Discovery 3 / 4 · Fragment" style progress.
    public static string Progress(string id) { var d = TechContentSecrets.Get(id); return d != null ? Progress(d) : ""; }

    static string Progress(SecretDef d)
    {
        var st = StageOf(d.id);
        return $"Discovery: {StageName(st)} ({Mathf.Min(Points(d.id), d.understoodAt)}/{d.understoodAt})";
    }

    public static string StageName(SecretStage st)
    {
        switch (st)
        {
            case SecretStage.Rumour: return "Rumour";
            case SecretStage.Fragment: return "Fragment";
            case SecretStage.Understood: return "Understood";
            default: return "Unknown";
        }
    }

    /// The first unmet step's label (one requirement, the Fragment stage's rule); "more study" if all are met.
    public static string Requirement(string id)
    {
        var d = TechContentSecrets.Get(id);
        if (d == null) return "";
        var s = StateOf(PlayerId, d);
        foreach (var step in d.steps) if (!StepMet(d, s, step)) return step.label;
        return "more study — " + LeadLine(d, 1);
    }

    /// Every step, met or not (the Understood / Dev view).
    public static void Steps(string id, List<string> into)
    {
        into.Clear();
        var d = TechContentSecrets.Get(id);
        if (d == null) return;
        var s = StateOf(PlayerId, d);
        foreach (var step in d.steps) into.Add((StepMet(d, s, step) ? "<color=#4DFF6E>met</color> " : "<color=#FF6659>not yet</color> ") + step.label);
    }

    /// The journal: what each landed clue said, in order.
    public static void Journal(string id, List<string> into)
    {
        into.Clear();
        var d = TechContentSecrets.Get(id);
        if (d == null) return;
        var s = StateOf(PlayerId, d);
        for (int i = 0; i < d.clues.Count && i < s.hits.Length; i++)
            if (s.hits[i] > 0 && !string.IsNullOrEmpty(d.clues[i].found))
                into.Add(d.clues[i].times > 1 ? $"{d.clues[i].found} ({Mathf.Min(s.hits[i], d.clues[i].times)}/{d.clues[i].times})" : d.clues[i].found);
    }

    /// Cryptic pointers toward clues not yet found (at most `max`).
    public static void Leads(string id, int max, List<string> into)
    {
        into.Clear();
        var d = TechContentSecrets.Get(id);
        if (d == null) return;
        var s = StateOf(PlayerId, d);
        for (int i = 0; i < d.clues.Count && into.Count < max; i++)
        {
            var c = d.clues[i];
            if (string.IsNullOrEmpty(c.hint) || c.points <= 0 || (i < s.hits.Length && s.hits[i] >= c.times)) continue;
            if (!into.Contains(c.hint)) into.Add(c.hint);
        }
    }

    static readonly List<string> scratch = new List<string>();
    static string LeadLine(SecretDef d, int max)
    {
        Leads(d.id, max, scratch);
        return scratch.Count > 0 ? "Lead: " + string.Join(" · ", scratch) : "";
    }

    /// Dev Mode: the whole route — every clue key, its points and hits, and every step.
    public static string Route(string id)
    {
        var d = TechContentSecrets.Get(id);
        if (d == null) return "";
        var s = StateOf(PlayerId, d);
        var sb = new System.Text.StringBuilder();
        sb.Append(d.unlock == SecretUnlock.Instant ? "Standalone: granted when understood" : "Researchable once understood")
          .Append(" · ").Append(d.show == SecretMode.Hidden ? "hidden until understood" : "\"?\" from the first rumour")
          .Append(" · fragment at ").Append(d.fragmentAt).Append(", understood at ").Append(d.understoodAt);
        if (d.native >= 0) sb.Append(" · native: ").Append(SpeciesDatabase.Get(d.native).name).Append(" (double points)");
        if (!string.IsNullOrEmpty(d.insightId)) sb.Append(" · gives ").Append(Mathf.RoundToInt(d.insightAmount * 100f)).Append("% insight into ").Append(d.insightId);
        for (int i = 0; i < d.clues.Count; i++)
        {
            var c = d.clues[i];
            int h = i < s.hits.Length ? s.hits[i] : 0;
            sb.Append("\n  ").Append(h >= c.times ? "<color=#4DFF6E>" : h > 0 ? "<color=#FFBF4D>" : "<color=#9FB4C8>")
              .Append(c.key).Append("</color> +").Append(c.points).Append(c.times > 1 ? " x" + c.times : "").Append(" (").Append(h).Append(')');
        }
        foreach (var step in d.steps)
            sb.Append("\n  STEP ").Append(StepMet(d, s, step) ? "<color=#4DFF6E>met</color> " : "<color=#FF6659>open</color> ")
              .Append(string.Join(" | ", step.anyOf));
        return sb.ToString();
    }

    /// Dev Mode: push the player's discovery of this secret one stage on (Understood unlocks it as usual).
    public static void DevAdvance(string id)
    {
        var d = TechContentSecrets.Get(id);
        if (d == null) return;
        var s = StateOf(PlayerId, d);
        if (s.stage >= 3) return;
        int before = s.stage;
        s.stage = Mathf.Min(3, s.stage + 1);
        Version++;
        OnStage(d, before, s.stage, null, true);
    }

    // ---------------------------------------------------------------------------------------------
    // Lifecycle and save
    // ---------------------------------------------------------------------------------------------
    public static void Reset()
    {
        states.Clear(); met.Clear();
        quiet = true; pollAt = 0f; rivalDays = 0f;
        Version++;
    }

    public static SecretDiscoveryDTO Export()
    {
        var dto = new SecretDiscoveryDTO { version = 1 };
        dto.met.AddRange(met);
        foreach (var fk in states)
            foreach (var kv in fk.Value)
            {
                var d = TechContentSecrets.Get(kv.Key);
                var s = kv.Value;
                if (d == null) continue;
                var e = new SecretStateDTO { faction = fk.Key, id = kv.Key, stage = s.stage, bonus = s.bonus, done = s.done };
                for (int i = 0; i < d.clues.Count && i < s.hits.Length; i++)
                    if (s.hits[i] > 0) { e.clueKeys.Add(d.clues[i].key); e.clueHits.Add(s.hits[i]); }
                if (e.stage == 0 && e.bonus == 0 && e.clueKeys.Count == 0) continue;
                dto.states.Add(e);
            }
        return dto;
    }

    /// Null or empty (a save from before secrets were staged) = start fresh; the first poll then catches up
    /// silently with what is already true (techs researched, fragments found, worlds settled).
    public static void Import(SecretDiscoveryDTO dto)
    {
        Reset();
        if (dto == null) return;
        if (dto.met != null) foreach (var m in dto.met) met.Add(m);
        if (dto.states == null) return;
        foreach (var e in dto.states)
        {
            if (e == null) continue;
            var d = TechContentSecrets.Get(e.id);
            if (d == null) continue;
            var s = StateOf(e.faction, d);
            s.stage = Mathf.Clamp(e.stage, 0, 3); s.bonus = Mathf.Max(0, e.bonus); s.done = e.done;
            if (e.clueKeys != null && e.clueHits != null)
                for (int i = 0; i < e.clueKeys.Count && i < e.clueHits.Count; i++)
                {
                    int ci = d.IndexOf(e.clueKeys[i]);
                    if (ci >= 0) s.hits[ci] = Mathf.Clamp(e.clueHits[i], 0, d.clues[ci].times);
                }
        }
        Version++;
    }
}

/// SaveGame.secretDiscovery. Every field has a JsonUtility-safe default, so a save without it loads empty.
[System.Serializable]
public class SecretDiscoveryDTO
{
    public int version;
    public List<int> met = new List<int>();
    public List<SecretStateDTO> states = new List<SecretStateDTO>();
}

[System.Serializable]
public class SecretStateDTO
{
    public int faction;
    public string id;
    public int stage, bonus;
    public bool done;
    /// Hits by clue KEY (not index), so adding clues to a secret later never shifts a saved count.
    public List<string> clueKeys = new List<string>();
    public List<int> clueHits = new List<int>();
}

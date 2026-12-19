using System.Collections.Generic;
using UnityEngine;

// The living civilisations of the galaxy. Every non-player faction is given a RACE (one of the playable
// species) and a PERSONALITY derived from that race — how fast it breeds, how eagerly it grabs new
// worlds, and how harsh a world it's willing to settle. From a seeded homeworld each civilisation then
// grows and spreads SLOWLY and NATURALLY on its own: its settled worlds' populations climb toward a
// carrying capacity, and every so often it colonises the best habitable unclaimed world it can reach.
//
// Deliberately self-contained: it does NOT touch the player's ColonyManager / PlayerEconomy (which stay
// player-only). It owns the whole life of the AI factions — their species lens, their growth, their
// expansion — so nothing here has to reach into the player-hardwired economy stack.
public class FactionAI : MonoBehaviour
{
    public static FactionAI Instance;

    // A civilisation's race + personality. Persisted (see GameStateSerializer) so a reload keeps each
    // faction's character and expansion clock exactly where it was.
    public class Profile
    {
        public int factionId;
        public int speciesIndex;     // which race (SpeciesDatabase index)
        public float expansionism;   // 0..1: how eagerly it colonises (shorter cooldown, roams further)
        public float growthDrive;    // ~0.6..1.6: population growth-rate multiplier
        public float hardiness;      // the minimum habitability (%) it will settle — hardy races go lower
        public float expandCooldown; // seconds until its next colonisation attempt
        public string temperament;   // flavour label for the UI
        // 2026-12-18b difficulty (AIDifficulty.cs): this empire's own levels, -2..2 (0 = Normal). Dealt at
        // game creation from the Economy / Aggression sliders; most take the chosen pair, the rest vary.
        public int economyLevel;
        public int aggressionLevel;
    }

    static readonly Dictionary<int, Profile> _profiles = new Dictionary<int, Profile>();

    public static Profile ProfileFor(Faction f) => f != null && _profiles.TryGetValue(f.id, out var p) ? p : null;
    public static Species SpeciesOf(Faction f)
    {
        var p = ProfileFor(f);
        return p != null ? SpeciesDatabase.Get(p.speciesIndex) : null;
    }

    // A one-line "who they are" for the UI: race + temperament.
    public static string Describe(Faction f)
    {
        var p = ProfileFor(f);
        if (p == null) return null;
        var sp = SpeciesDatabase.Get(p.speciesIndex);
        // Dev Mode only (2026-12-18b): the empire's difficulty profile, for testing the slider mix.
        string dev = GameMode.DevMode ? $" · <color=#FFBF4D>[Dev] {AIDifficulty.ProfileLine(f)}</color>" : "";
        return $"{sp.name} · {p.temperament}{dev}";
    }

    // How often each faction takes a turn of thought (game-seconds; scales with game speed since it uses
    // Time.deltaTime). Deliberately slow — this is meant to feel gradual, not frantic.
    const float StepSeconds = 3f;
    const int MaxWorldsPerFaction = 10;   // keep expansion gentle; leave the galaxy room for the player

    float _accum;

    public static void Create()
    {
        if (Instance != null) return;
        new GameObject("FactionAI").AddComponent<FactionAI>();
    }

    void Awake() { Instance = this; }

    // ---- New game: give every non-player faction a race + personality and a homeworld ----
    /// `dropHomeless` (2026-12-19 rival audit): an empire that finds no home world at all is removed from
    /// the game rather than left as a profile with nothing — it used to sit at 0 worlds, 0 people, 0 ships
    /// forever (the first rival play-test: two of five). The Sandbox keeps its races (its galaxy has no
    /// worlds yet; the Sandbox window adds them).
    public static void NewGame(Galaxy galaxy, bool dropHomeless = true)
    {
        _profiles.Clear();
        RivalStrategy.Reset();
        if (galaxy == null) return;
        AssignProfiles(galaxy.visualSeed);
        SeedHomeworlds(galaxy, dropHomeless);
    }

    /// After a load (GameStateSerializer.Apply, once the fleet is back): an empire with no world AND no ship
    /// was never given a home (a save from before the 2026-12-19 fix, when a small galaxy could not fit
    /// every rival). Give it one now if any world will do, else remove it cleanly. An empire that lost its
    /// worlds in war but still has ships is a remnant and is left alone.
    public static void RepairHomeless(Galaxy galaxy, bool sandbox)
    {
        if (galaxy == null || sandbox || _profiles.Count == 0) return;
        var homeless = new List<int>();
        foreach (var kv in _profiles)
        {
            var f = FactionManager.Get(kv.Key);
            if (f == null || WorldCount(f) > 0) continue;
            bool hasShips = false;
            var um = UnitManager.Instance;
            if (um != null) foreach (var u in um.Units) if (u != null && u.owner == f && !u.IsDestroyed) { hasShips = true; break; }
            if (!hasShips) homeless.Add(kv.Key);
        }
        if (homeless.Count == 0) return;
        var used = new HashSet<StarSystemData>();
        foreach (var b in SystemContext.AllBodies())
            if (b != null && b.owner != null && b.owner != FactionManager.Player && b.settled && b.system != null) used.Add(b.system);
        foreach (int id in homeless)
        {
            var f = FactionManager.Get(id);
            var prof = _profiles[id];
            if (PlaceHome(galaxy, f, prof, used)) Debug.Log($"[FactionAI] {f.name} had no home in this save; settled one.");
            else { _profiles.Remove(id); Debug.Log($"[FactionAI] {f.name} had no home in this save and none fits; removed from the game."); }
        }
    }

    static int WorldCount(Faction f)
    {
        int n = 0;
        foreach (var b in SystemContext.AllBodies()) if (b != null && b.owner == f && b.settled) n++;
        return n;
    }

    // 2026-12-18b: only AIDifficulty.EmpireCount of the roster spawn (AIDifficulty.PickEmpires; a faction
    // with no profile is skipped by every rival system), and each spawned empire is dealt its economy /
    // aggression levels (AIDifficulty.Mix). Both from the galaxy seed on their own System.Random, so the
    // shared generation stream below is drawn exactly as before.
    static void AssignProfiles(int seed)
    {
        int speciesCount = Mathf.Max(1, SpeciesDatabase.All.Count);
        var active = AIDifficulty.PickEmpires(AIDifficulty.EmpireCount, seed);
        var levels = AIDifficulty.Mix(active.Count, AIDifficulty.Economy, AIDifficulty.Aggression, seed);
        foreach (var f in FactionManager.All)
        {
            if (f == null || f.relation == FactionRelation.Player) continue;
            int slot = active.IndexOf(f.id);
            if (slot < 0) continue;   // not in this game

            var sp = SpeciesDatabase.Get(f.id % speciesCount);   // a distinct race per faction where possible
            float fert = sp.fertility / 10f, adapt = sp.adaptability / 10f, dur = sp.durability / 10f;

            var p = new Profile
            {
                factionId = f.id,
                speciesIndex = f.id % speciesCount,
                // Breeders and adaptable races push out harder; everyone keeps a floor of ambition.
                expansionism = Mathf.Clamp01(0.3f + (fert + adapt) * 0.3f + Random.Range(-0.08f, 0.08f)),
                // Fertility drives how fast the population climbs.
                growthDrive = Mathf.Clamp(0.7f + fert * 0.7f + Random.Range(-0.1f, 0.1f), 0.6f, 1.6f),
                // Durable, wide-tolerance races will colonise worlds that would kill a softer species.
                hardiness = Mathf.Clamp(52f - dur * 2.6f - (sp.tolerance - 1f) * 8f, 25f, 50f),
                expandCooldown = Random.Range(25f, 70f),
                economyLevel = levels[slot].x,
                aggressionLevel = levels[slot].y,
            };
            p.temperament = Temperament(p, sp);
            _profiles[f.id] = p;
        }
    }

    static string Temperament(Profile p, Species sp)
    {
        string drive = p.expansionism > 0.6f ? "Expansionist" : p.expansionism < 0.4f ? "Reclusive" : "Measured";
        string breed = sp.fertility >= 8 ? " breeders" : sp.fertility <= 3 ? " slow-breeders" : "";
        string grit = p.hardiness <= 34f ? ", hardy pioneers" : "";
        return (drive + breed + grit).Trim();
    }

    // EVERY EMPIRE GETS A HOME (2026-12-19 rival audit). It used to demand a world rated 40%+ for the race
    // and, failing that, simply gave the empire nothing — in the default 5-system galaxy two of five rivals
    // spawned homeless. Now a home is looked for in falling tiers: a good world (40%+) in a system no other
    // empire holds; a good world anywhere; any livable world (the race's own hardiness floor) in a free
    // system; then the best settleable world left. Only when there is no settleable world at all is the
    // empire dropped (dropHomeless) — the wizard's galaxy-size rule (AIDifficulty.MinSystems) makes that rare.
    static void SeedHomeworlds(Galaxy galaxy, bool dropHomeless)
    {
        var usedSystems = new HashSet<StarSystemData>();
        var homeless = new List<int>();
        foreach (var kv in _profiles)
        {
            var f = FactionManager.Get(kv.Key);
            if (f == null) continue;
            if (!PlaceHome(galaxy, f, kv.Value, usedSystems)) homeless.Add(kv.Key);
        }
        foreach (int id in homeless)
        {
            var f = FactionManager.Get(id);
            Debug.LogWarning($"[FactionAI] No world anywhere could take {(f != null ? f.name : "#" + id)}" +
                             (dropHomeless ? "; it is not in this game." : "."));
            if (dropHomeless) _profiles.Remove(id);
        }
    }

    static bool PlaceHome(Galaxy galaxy, Faction f, Profile prof, HashSet<StarSystemData> usedSystems)
    {
        var species = SpeciesDatabase.Get(prof.speciesIndex);
        for (int tier = 0; tier < 4; tier++)
        {
            CelestialBody best = null; StarSystemData bestSys = null; float bestScore = float.NegativeInfinity;
            foreach (var sys in galaxy.systems)
            {
                if (sys == null || sys == galaxy.Home || sys.bodies == null) continue;
                bool sysUsed = usedSystems.Contains(sys);
                if ((tier == 0 || tier == 2) && sysUsed) continue;
                foreach (var b in sys.AllBodies())
                {
                    if (!Settleable(b)) continue;
                    float hab = HabFor(b, species);
                    float floor = tier <= 1 ? 40f : tier == 2 ? Mathf.Min(prof.hardiness, 40f) : 0f;
                    if (hab < floor) continue;                          // a civilisation starts on a decent world
                    float score = hab + Random.Range(0f, 10f) - (sysUsed ? 40f : 0f);   // spread the homeworlds out
                    score += ResourceScore(b, prof.speciesIndex, f);                // its own kind of ground (2026-12-14)
                    if (score > bestScore) { bestScore = score; best = b; bestSys = sys; }
                }
            }
            if (best == null) continue;
            Settle(best, f, species, true);
            if (bestSys != null) usedSystems.Add(bestSys);
            return true;
        }
        return false;
    }

    static readonly PerfSection PerfUpdate = PerfProbe.Section("FactionAI.Update");   // PerfOverlay / Unity Profiler
    // ---- Per-turn life: grow the worlds, and now and then reach for a new one ----
    void Update()
    {
        using var perf = PerfUpdate.Measure();
        if (SystemContext.Galaxy == null || _profiles.Count == 0) return;
        _accum += Time.deltaTime;
        if (_accum < StepSeconds) return;
        float step = _accum;
        _accum = 0f;
        Step(step);
    }

    /// One turn of growth and expansion for every empire, `step` days long. Public for RivalAudit.Simulate.
    public static void Step(float step)
    {
        if (SystemContext.Galaxy == null || _profiles.Count == 0) return;
        foreach (var kv in _profiles)
        {
            var f = FactionManager.Get(kv.Key);
            var prof = kv.Value;
            if (f == null) continue;
            var species = SpeciesDatabase.Get(prof.speciesIndex);

            int worlds = GrowWorlds(f, prof, species, step);
            if (worlds == 0) continue;   // a faction with no worlds left doesn't respawn

            prof.expandCooldown -= step;
            if (prof.expandCooldown <= 0f)
            {
                // Its research matters (2026-12-08): Society logistics raise how many worlds it can hold.
                // 2026-12-19 rival audit: a colony is now a real Colony Ship built at its capital and flown to
                // the world (RivalStrategy) — this clock only says the empire wants one. Instant settling is
                // kept for when the strategy layer is switched off.
                if (worlds < MaxWorlds(f))
                {
                    if (RivalStrategy.Enabled) RivalStrategy.ColonyDue(f);
                    else TryExpand(f, prof, species);
                }
                // More expansionist civilisations come back around sooner.
                // 2026-12-19: with real colony ships the clock is a REQUEST, not a settling, so it runs slower —
                // 200-330 days on Normal (was 30-90 days of "try to teleport"; it only looked calm because a small
                // galaxy had no candidates). With the people gate (RivalStrategy.PopPerColony) and flight times this
                // gives a Normal empire about 3-6 worlds at five years.
                float span = RivalStrategy.Enabled ? Mathf.Lerp(330f, 200f, prof.expansionism) : Mathf.Lerp(90f, 30f, prof.expansionism);
                prof.expandCooldown = span * Random.Range(0.85f, 1.15f)
                                      / FactionResearch.ExpansionSpeed(f)
                                      / AIDifficulty.EconomyMult(f);   // 2026-12-18b this empire's economy level; 1 on Normal
            }
        }
    }

    // Grow every settled world this faction owns toward its carrying capacity (logistic, so it slows as it
    // fills), and let cities accrue with population. Returns how many settled worlds the faction has.
    static int GrowWorlds(Faction f, Profile prof, Species species, float step)
    {
        int count = 0;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner != f || !b.settled) continue;
            count++;

            float hab = HabFor(b, species);
            int cap = CapacityFor(b, species, hab);

            // 2026-12-18b (docs/population.md): the shared rules — logistic toward the ceiling plus a crawl,
            // scaled by habitability (floor PopulationRules.AiHabFloor so a HARDY race's marginal colony still
            // grows), no births and people fleeing while it is bombarded, losses on a hostile or overfull
            // world. The same numbers as before on a quiet world. Rival worlds have no farms or housing to
            // read, so food and housing are folded into the ceiling (CapacityFor).
            float rate = PopulationRules.AiGrowthPerDay(b, cap, hab, prof.growthDrive);
            if (rate > 0f) rate *= FactionResearch.GrowthMult(f) * AIDifficulty.EconomyMult(f);   // 2026-12-18b this empire's economy level
            b.popAccum += rate * step;   // NonSerialized fractional carry; ColonyManager never touches non-player worlds
            if (b.popAccum >= 1f)
            {
                int add = Mathf.FloorToInt(b.popAccum);
                b.population = Mathf.Min(Mathf.Max(cap, b.population), b.population + add);
                b.popAccum -= add;
            }
            else if (b.popAccum <= -1f)
            {
                int lost = Mathf.FloorToInt(-b.popAccum);
                b.population = Mathf.Max(1, b.population - lost);   // a rival world is conquered, not emptied
                b.popAccum += lost;
            }

            // Cities thicken as the population grows — one per ~60 people, capped so it stays believable.
            int wantCities = Mathf.Clamp(1 + b.population / 60, 1, 25);
            if (b.cities < wantCities) b.cities++;
        }
        return count;
    }

    /// How many settled worlds an empire may hold: 10, plus what its Society logistics research adds.
    public static int MaxWorlds(Faction f) => MaxWorldsPerFaction + FactionResearch.ExtraWorlds(f);

    // Colonise the best habitable unclaimed world this faction can reach, at once (the pre-2026-12-19 rule,
    // used only with RivalStrategy switched off).
    static void TryExpand(Faction f, Profile prof, Species species)
    {
        var best = PickColonyTarget(f, null, null, null);
        if (best != null) Settle(best, f, species, false);
    }

    /// The world this empire would colonise next, or null. Preferring systems where it already has a
    /// foothold, so its territory grows outward as a contiguous patch rather than scattering, and (2026-12-19)
    /// nearer systems over far ones. `known` (optional) limits it to systems the empire has charted;
    /// `exclude` skips worlds a colony ship is already flying to; `from` is where distance is measured.
    ///
    /// 2026-12-19 rival audit: the old rule took only planets the race rates at its hardiness (25-50%) or
    /// better, and in a small galaxy that was often none — the play-test's rivals sat on one world for five
    /// years. Sizable gas-giant moons now count (as they do for the player's second start), and when no
    /// world clears the race's own floor it will settle a MARGINAL one (down to AiHabFloor + 10) — a small
    /// colony that grows slowly, as a hardy outpost would.
    public static CelestialBody PickColonyTarget(Faction f, HashSet<CelestialBody> exclude,
                                                 HashSet<StarSystemData> known, Vector3? from)
    {
        var prof = ProfileFor(f);
        if (prof == null) return null;
        var species = SpeciesDatabase.Get(prof.speciesIndex);
        float marginal = Mathf.Max(PopulationRules.AiHabFloor + 10f, prof.hardiness - 15f);
        CelestialBody best = null; float bestScore = float.NegativeInfinity;
        foreach (var b in SystemContext.AllBodies())
        {
            if (!Settleable(b)) continue;
            if (exclude != null && exclude.Contains(b)) continue;
            if (known != null && b.system != null && !known.Contains(b.system)) continue;
            float hab = HabFor(b, species);
            if (hab < marginal) continue;   // won't settle a world it cannot live on
            float score = hab + Random.Range(0f, 12f);
            if (hab < prof.hardiness) score -= 40f;   // below its tolerance: only when nothing better is left
            if (SystemHasOwner(b, f)) score += 25f;   // grow next to what it already holds
            if (from.HasValue && b.system != null)
                score -= Vector3.Distance(from.Value, b.system.galaxyPosition) * 0.01f * (1.2f - prof.expansionism);
            // 2026-12-14 (RaceResources): a world rich in what THIS race values — Pyrothians reach for volcanic,
            // metal-crusted worlds, Aquarii for seas, Cryithn for ice and crystal, Sylvans for bright living soil.
            score += ResourceScore(b, prof.speciesIndex, f);
            if (score > bestScore) { bestScore = score; best = b; }
        }
        return best;
    }

    /// May a rival settle this world now? (RivalStrategy re-checks a colony ship's target on arrival.)
    public static bool CanSettle(CelestialBody b) => Settleable(b);

    // ---- Helpers ----

    static bool Settleable(CelestialBody b)
    {
        if (b == null || b.owner != null) return false;
        // Moons only when sizable and round a gas giant (2026-12-19; the same test as the player's second start).
        if (b.parentBody != null && !(b.parentBody.type == CelestialBodyType.GasGiant && b.mass >= GalaxyGenerator.MinStartMoonMass)) return false;
        if (b.type == CelestialBodyType.GasGiant || b.type == CelestialBodyType.Asteroid) return false;
        // A CONCEALED WORLD IS NOT A PLACE TO PUT A CIVILISATION.
        //
        // Generation hides a rare world as Undiscovered, and SeedHomeworlds runs afterwards — with no
        // ownership assigned yet, so the `b.owner != null` test above does not protect it. A rival
        // capital planted there would be invisible and unclickable but would still grow, expand and be
        // impossible to attack, while its owner ring kept drawing around nothing.
        if (VisibilityService.HiddenInWorld(b)) return false;
        // Leave the player's home system to the player — rivals grow their empires elsewhere.
        var g = SystemContext.Galaxy;
        if (g != null && b.system == g.Home) return false;
        return true;
    }

    static float HabFor(CelestialBody b, Species species)
    {
        var star = b.hostStar;
        return star != null ? Habitability.Rate(star, species, b) : b.habitability;
    }

    /// Colonisation points for how much a world's ground, ores and features are worth to this race
    /// (RaceResources.Score x DesignBalance.raceAppraisalAIWeight; about -15..+25). The appraisal reads a
    /// cached terrain make-up, so asking it of every candidate world costs a scan only the first time.
    static float ResourceScore(CelestialBody b, int speciesIndex, Faction f)
        => RaceResources.Score(b, speciesIndex, f) * DesignBalance.Current.raceAppraisalAIWeight;

    static bool SystemHasOwner(CelestialBody b, Faction f)
    {
        var sys = b.system;
        if (sys == null || sys.bodies == null) return false;
        foreach (var other in sys.bodies)
            if (other != null && other.owner == f) return true;
        return false;
    }

    /// A rival world's population ceiling for its owner's race (Migration reads it). 0 for a world with
    /// no rival profile.
    public static int CapacityOf(CelestialBody b)
    {
        var prof = b != null ? ProfileFor(b.owner) : null;
        if (prof == null) return 0;
        var species = SpeciesDatabase.Get(prof.speciesIndex);
        return CapacityFor(b, species, HabFor(b, species));
    }

    /// A rival world's habitability for its owner's race (Migration reads it).
    public static float HabitabilityOf(CelestialBody b)
    {
        var prof = b != null ? ProfileFor(b.owner) : null;
        return prof == null ? (b != null ? b.habitability : 0f) : HabFor(b, SpeciesDatabase.Get(prof.speciesIndex));
    }

    static int CapacityFor(CelestialBody b, Species species, float hab)
    {
        float size = Mathf.Max(1, b.surfaceSize);
        float habF = Mathf.InverseLerp(20f, 100f, hab);          // barely-livable worlds hold far fewer (floor matches growth)
        float fert = species.fertility / 10f;
        return Mathf.Max(5, Mathf.RoundToInt(size * Mathf.Lerp(2f, 18f, habF) * (0.7f + fert * 0.6f)));
    }

    public static void Settle(CelestialBody b, Faction f, Species species, bool homeworld)   // public for the Sandbox (2026-12-08)
    {
        if (b == null || f == null) return;
        b.owner = f;
        b.settled = true;
        if (b.cities < 1) b.cities = 1;
        // A new colony is a colony ship's beachhead, by the same rule as the player's (Population.ColonyStart,
        // 2026-12-18b; it was 6-16 units, a city's worth, before). A homeworld is an established civilisation.
        if (b.population <= 0) b.population = homeworld ? Random.Range(40, 80) : Population.ColonyStart(b, species);

        // The first civilisation to settle a system flies its flag over it, so the galaxy view and the
        // system window show who holds it (persisted via the system's ownerId).
        if (b.system != null && b.system.owner == null) b.system.owner = f;

        // Wear the faction's owner ring so the player can see a civilisation holds this world (the same ring
        // player/colonised worlds use). At new-game time the visuals already exist; on load the renderer
        // draws the ring itself from body.owner, so this is only for rings claimed live.
        // Only if the player can see it happen (FogOwnerRings): a claim in fogged space shows up the next
        // time the player's sensors reach the world.
        FogOwnerRings.ShowIfSensed(b);
    }

    // ---- Save / load ----
    public static List<FactionAIDTO> ToDTOs()
    {
        var list = new List<FactionAIDTO>();
        foreach (var kv in _profiles)
        {
            var p = kv.Value;
            list.Add(new FactionAIDTO
            {
                factionId = p.factionId,
                speciesIndex = p.speciesIndex,
                expansionism = p.expansionism,
                growthDrive = p.growthDrive,
                hardiness = p.hardiness,
                expandCooldown = p.expandCooldown,
                temperament = p.temperament,
                economyLevel = p.economyLevel,
                aggressionLevel = p.aggressionLevel,
                difficultySet = true,
            });
        }
        return list;
    }

    /// `legacyLevel`: an older save's single rival dial (-1 Easy .. 2 Brutal), applied to every empire it
    /// carries no levels for — they all played at that level, so that is what they keep (2026-12-18b).
    public static void LoadDTOs(List<FactionAIDTO> dtos, int legacyLevel = 0)
    {
        _profiles.Clear();
        if (dtos == null) return;
        int legacy = AIDifficulty.FromLegacy(legacyLevel);
        foreach (var d in dtos)
            _profiles[d.factionId] = new Profile
            {
                factionId = d.factionId,
                speciesIndex = d.speciesIndex,
                expansionism = d.expansionism,
                growthDrive = d.growthDrive,
                hardiness = d.hardiness,
                expandCooldown = d.expandCooldown,
                temperament = string.IsNullOrEmpty(d.temperament) ? "Measured" : d.temperament,
                economyLevel = d.difficultySet ? AIDifficulty.Clamp(d.economyLevel) : legacy,
                aggressionLevel = d.difficultySet ? AIDifficulty.Clamp(d.aggressionLevel) : legacy,
            };
    }
}

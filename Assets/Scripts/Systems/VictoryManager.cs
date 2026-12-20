using System.Collections.Generic;
using UnityEngine;

// Watches the galaxy once a day and fires the victory popup the first time an ENABLED condition is
// met. Created in GameBootstrap; drives off GameCalendar.OnDayChanged (fires once per in-game day,
// never mid-frame), so it costs nothing while paused and scales with game speed, not frame rate.
//
// Each condition pops at most once: VictoryConfig.MarkAnnounced is set BEFORE the popup shows, and
// that flag is saved, so choosing "keep playing" — or reloading an already-won game — stays quiet.
public class VictoryManager : MonoBehaviour
{
    public static VictoryManager Instance;

    // Re-checking every single day is wasteful (a win is not a per-day event); a few days' latency is
    // invisible to the player and keeps the galaxy sweep cheap when a 300-system map arrives.
    const int CheckEveryDays = 5;
    int dayCounter;

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("VictoryManager").AddComponent<VictoryManager>();
        Object.DontDestroyOnLoad(Instance.gameObject);
        GameCalendar.OnDayChanged += Instance.OnDay;
    }

    void OnDestroy()
    {
        if (Instance == this) GameCalendar.OnDayChanged -= OnDay;
    }

    void OnDay()
    {
        // Only once a game is actually running — not during generation, the loading screen, or the
        // start menu (EscapeMenu.GameRunning already encodes exactly that rule).
        if (!EscapeMenu.GameRunning) return;
        if (!VictoryConfig.AnyEnabled()) return;

        if (++dayCounter < CheckEveryDays) return;
        dayCounter = 0;

        Evaluate();
    }

    void Evaluate()
    {
        var census = Census.Take();
        bool hasRivals = AIDifficulty.EmpireCount > 0;

        // One condition per check: if several are met at once they pop on consecutive checks rather
        // than stacking modal windows on top of each other.
        for (int i = 0; i < Victory.Count; i++)
        {
            var c = (VictoryCondition)i;
            if (!VictoryConfig.IsEnabled(c) || VictoryConfig.IsAnnounced(c)) continue;
            if (!Met(c, census, hasRivals)) continue;

            VictoryConfig.MarkAnnounced(c);
            Announce(c);
            return;
        }
    }

    static bool Met(VictoryCondition c, Census s, bool hasRivals) => c switch
    {
        // Player holds worlds and no rival empire holds a single colony. Needs rivals to exist, or a
        // solo sandbox would "win" on the first check.
        VictoryCondition.Conquest =>
            hasRivals && s.playerWorlds > 0 && s.rivalWorlds == 0,

        VictoryCondition.Domination =>
            s.totalSystems > 0 && s.playerSystems >= Mathf.CeilToInt(s.totalSystems * Victory.DominationSystemShare),

        VictoryCondition.Technology =>
            EmpireTech.AtMax,

        VictoryCondition.Economic =>
            PlayerEconomy.Get(ResourceType.Energy) >= Victory.EconomicEnergy,

        VictoryCondition.Population =>
            s.totalPop > 0 && s.playerPop >= s.totalPop * Victory.PopulationShare,

        // Every surviving empire other than the player is an ally. Needs at least one survivor, or
        // this would be the same event as Conquest.
        VictoryCondition.Diplomatic =>
            hasRivals && s.survivingRivals > 0 && s.survivingRivals == s.alliedRivals,

        _ => false,
    };

    void Announce(VictoryCondition c)
    {
        NotificationManager.Instance?.Push(
            $"Victory — {Victory.Name(c)}",
            Victory.Blurb(c),
            () => VictoryPopup.Instance?.Show(c),
            NotifKind.Victory);
        VictoryPopup.Instance?.Show(c);
    }

    // A single galaxy sweep feeding every condition, so a check is one pass over bodies plus one over
    // systems rather than one pass per condition.
    struct Census
    {
        public int playerWorlds, rivalWorlds;
        public long playerPop, totalPop;
        public int playerSystems, totalSystems;
        public int survivingRivals, alliedRivals;

        public static Census Take()
        {
            var s = new Census();
            var player = FactionManager.Player;

            // Which non-player factions still hold a colony, and how many worlds / people each has.
            var worldsByFaction = new Dictionary<int, int>();
            foreach (var b in SystemContext.AllBodies())
            {
                if (!b.settled || b.owner == null) continue;
                bool isPlayer = b.owner == player;
                if (isPlayer) { s.playerWorlds++; s.playerPop += b.population; }
                else { s.rivalWorlds++; worldsByFaction.TryGetValue(b.owner.id, out int n); worldsByFaction[b.owner.id] = n + 1; }
                s.totalPop += b.population;
            }

            foreach (var f in FactionManager.All)
            {
                if (f == player) continue;
                if (worldsByFaction.TryGetValue(f.id, out int n) && n > 0)
                {
                    s.survivingRivals++;
                    if (f.relation == FactionRelation.Ally) s.alliedRivals++;
                }
            }

            var g = SystemContext.Galaxy;
            if (g != null)
            {
                s.totalSystems = g.systems.Count;
                foreach (var sys in g.systems)
                    if (sys.owner == player) s.playerSystems++;
            }
            return s;
        }
    }
}

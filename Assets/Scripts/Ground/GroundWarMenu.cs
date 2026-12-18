using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// GROUND WAR ORDERS IN THE RIGHT-CLICK MENU (2026-12-18, ground warfare stage G1)
//
// "An Invade order opens the planet map in a landing mode ... you pick 1–3 landing zones."
// [docs/ground-warfare-design.md §2.1] The planet-map landing mode belongs with the battle scene; G1 offers
// the same choice as a short list: right-click a world with ships selected (FleetMovementController's body
// menu, which calls AddOptions):
//
//   at one of YOUR settled worlds, with ships that have Troop Bay room docked there:
//     "Raise <race> Infantry Division and embark (50 metal, 15 energy, 5 people)" — one per template
//     "Embark N divisions waiting here"            "Disembark N divisions here"
//   at an ENEMY world, with loaded ships docked there:
//     "Invade <world>..." -> a second menu listing the capital and the nearest defender-held regions, each
//     with its terrain and about how many defenders stand in it.
//   anywhere: a status line while a ground battle is being fought there.
// The Dev object menu (nothing selected, Dev Mode) adds "Dev: invade test" on an enemy world.
// ============================================================================================

public static class GroundWarMenu
{
    const string Grey = "<color=#8A94A0>";

    /// Ships in `group` docked at `b`.
    static List<Unit> DockedAt(List<Unit> group, CelestialBody b)
    {
        var list = new List<Unit>();
        foreach (var u in group) if (u != null && u.location == b && !u.IsDestroyed) list.Add(u);
        return list;
    }

    public static void AddOptions(List<ContextMenu.Option> options, List<Unit> group, CelestialBody b)
    {
        if (options == null || group == null || b == null) return;
        var docked = DockedAt(group, b);
        var player = FactionManager.Player;

        var bt = GroundWar.BattleOn(b);
        if (bt != null)
        {
            var reg = GroundWar.World(b).regions[bt.region];
            options.Add(new ContextMenu.Option($"{Grey}Ground battle for {reg.name}: day {bt.days:0}, attackers {bt.AttackNow:0}/{bt.attackStart:0}, defenders {bt.defenders:0}/{bt.defendStart:0}</color>", null, false));
            return;
        }

        int room = 0, carried = 0;
        foreach (var u in docked) { room += Invasion.Free(u); carried += u.troops != null ? u.troops.Count : 0; }

        if (b.owner == player && b.settled)
        {
            if (room > 0)
            {
                int sp = SpeciesManager.CurrentIndex;
                foreach (var k in DivisionTemplates.All)
                {
                    var t = DivisionTemplates.For(k, sp);
                    bool fits = room >= t.size;
                    bool can = Invasion.CanRaise(b, k, out string why);
                    if (!fits) { can = false; why = $"needs {t.size} free bay slots"; }
                    string label = $"{ResourceIcons.Tag(StatIcon.Attack)}Raise {t.label} and embark ({t.metal} metal, {t.energy} energy, {t.people} people)";
                    if (!can) label = $"{Grey}{label} — {why}</color>";
                    var kk = k;
                    options.Add(new ContextMenu.Option(label, () => RaiseAndEmbark(b, kk, docked), can));
                }
                int waiting = 0;
                foreach (var d in GroundWar.DivisionsOn(b)) if (d.owner == player && d.region < 0) waiting++;
                if (waiting > 0)
                    options.Add(new ContextMenu.Option($"Embark {waiting} division{(waiting == 1 ? "" : "s")} waiting at {b.name}", () =>
                    {
                        int n = 0;
                        foreach (var u in docked) n += GroundWar.EmbarkAll(u);
                        NotificationManager.Instance?.Push("Troops embarked", $"{n} division{(n == 1 ? "" : "s")} boarded at {b.name}.", null, NotifKind.Info);
                    }));
            }
            if (carried > 0)
                options.Add(new ContextMenu.Option($"Disembark {carried} division{(carried == 1 ? "" : "s")} at {b.name}", () =>
                {
                    foreach (var u in docked)
                        if (u.troops != null)
                            foreach (var d in u.troops.ToArray()) Invasion.Disembark(d, out _);
                }));
            return;
        }

        if (b.owner == null || !Invasion.AtWar(player, b.owner)) return;
        bool landed = false;
        foreach (var d in GroundWar.DivisionsOn(b)) if (d.owner == player) { landed = true; break; }
        if (carried == 0 && !landed) return;

        if (!Invasion.CanInvade(docked, b, out _, out string whyNot))
        {
            options.Add(new ContextMenu.Option($"{Grey}Invade {b.name} — {whyNot}</color>", null, false));
            return;
        }
        var groupCopy = new List<Unit>(docked);
        options.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Attack)}Invade {b.name}... ({carried} division{(carried == 1 ? "" : "s")} aboard)",
            () => ShowRegionMenu(Input.mousePosition, groupCopy, b)));
    }

    static void RaiseAndEmbark(CelestialBody b, DivisionKind k, List<Unit> docked)
    {
        var d = Invasion.Raise(b, k, false, out string why);
        if (d == null) { NotificationManager.Instance?.Push("Can't raise a division", why, null, NotifKind.Danger); return; }
        foreach (var u in docked) if (Invasion.Free(u) >= d.size && Invasion.Embark(d, u, out _)) break;
        NotificationManager.Instance?.Push($"{d.name} raised",
            d.carrier != null ? $"Raised at {b.name} and aboard {d.carrier.name}." : $"Raised at {b.name}; it waits there for a transport.",
            null, NotifKind.Info);
    }

    /// The landing-zone pick: the capital and the nearest defender-held regions.
    static void ShowRegionMenu(Vector2 at, List<Unit> ships, CelestialBody b)
    {
        var g = GroundWar.World(b);
        var opts = new List<ContextMenu.Option>();
        foreach (int i in Invasion.Targets(g, 8))
        {
            var r = g.regions[i];
            float def = g.Total * Garrison.ShareOf(g, i);
            float terr = GroundAutoResolve.RegionDefence(r, SpeciesManager.CurrentIndex);
            string label = $"Land in {r.name} — {r.terrain}{(r.urban ? ", urban" : "")}, ~{def:0} defenders, cover x{terr:0.0#}" +
                           (r.contested ? " (contested)" : "");
            int idx = i;
            opts.Add(new ContextMenu.Option(label, () =>
            {
                if (GroundWar.StartBattle(ships, b, idx, out string why) == null)
                    NotificationManager.Instance?.Push($"Can't invade {b.name}", why, null, NotifKind.Danger);
            }));
        }
        if (opts.Count == 0) opts.Add(new ContextMenu.Option($"{Grey}No region left to attack</color>", null, false));
        opts.Add(new ContextMenu.Option("Cancel", null));
        ContextMenu.Instance?.Show(at, opts);
    }

    /// Dev object menu: a one-click end-to-end test against an enemy world.
    public static void AddDevOptions(List<ContextMenu.Option> opts, CelestialBody b)
    {
        if (!GameMode.DevMode || b == null || b.owner == null || !b.settled || !Invasion.AtWar(FactionManager.Player, b.owner)) return;
        opts.Add(new ContextMenu.Option("Dev: invade test (2 Transports, 4 Infantry, fast-resolve)", () => Debug.Log(GroundWar.DevInvadeTest(b, 2, true))));
        opts.Add(new ContextMenu.Option("Dev: ground state to console", () => Debug.Log(GroundWar.Describe(b))));
    }
}

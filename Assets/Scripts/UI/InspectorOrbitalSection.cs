using System.Collections.Generic;
using UnityEngine;

// The Inspector's ORBITAL CONSTRUCTION section (2026-12-10, OrbitalStructures): on a construction ship's
// Overview — what it is building, the site's progress, and the buttons that start, join, leave or abandon a
// site — and the PLACEMENT line on a placed structure's Effects tab.
public partial class InspectorWindow
{
    void BuildOrbitalConstruction(Transform p, Unit u)
    {
        if (u == null || u.owner != FactionManager.Player || !OrbitalStructures.IsBuilder(u)) return;

        Header(p, "ORBITAL CONSTRUCTION");
        var card = Card(p);
        Stat(card, ResourceIcons.Tag(ResourceKind.Labor) + "Labor", () =>
            $"{OrbitalStructures.LaborOf(u):0.#} <color=#9FB4C8>(Construction Bays — work per day at a site)</color>");
        Stat(card, "Job", () =>
        {
            var s = OrbitalStructures.SiteOf(u);
            if (s == null) return "<color=#9FB4C8>none — build a structure between the planets or on an orbit line</color>";
            if (OrbitalStructures.IsWorking(u))
            {
                float labor = Mathf.Max(0.01f, s.LaborNow);
                float days = Mathf.Max(0f, s.workNeeded - s.work) / labor;
                return $"<color=#4DFF6E>building</color> the {s.Name} — {GameMode.BuildTimeText(days)} left";
            }
            return $"<color=#8FD0FF>flying to</color> the {s.Name} site";
        });
        Bar(card, () =>
        {
            var s = OrbitalStructures.SiteOf(u);
            if (s == null) return (0f, "", UITheme.Good);
            return (s.Progress, $"{s.Name} {s.Progress * 100f:F0}%", UITheme.Good);
        });

        var build = UIFactory.Button(card, "", () => OpenStructureMenu(u), 24);
        live.Button(build, () => OrbitalPlacementTool.Instance != null
            ? (true, "Build an orbital structure…")
            : (false, "Build — placement tool not available"));

        var join = UIFactory.Button(card, "", () =>
        {
            var s = NearestOpenSite(u);
            if (s != null) OrbitalStructures.Assign(s, u);
        }, 24);
        live.Button(join, () =>
        {
            var s = NearestOpenSite(u);
            if (s == null) return (false, "Join a site — none waiting");
            return OrbitalStructures.SiteOf(u) == s ? (false, $"Working on the {s.Name}") : (true, $"Join the {s.Name} site");
        });

        var leave = UIFactory.Button(card, "", () => OrbitalStructures.Release(u), 24);
        live.Button(leave, () => OrbitalStructures.SiteOf(u) != null ? (true, "Leave the site (it waits for builders)") : (false, "Leave the site — not on one"));

        var abandon = UIFactory.Button(card, "", () => OrbitalStructures.Cancel(OrbitalStructures.SiteOf(u)), 24);
        live.Button(abandon, () =>
        {
            var s = OrbitalStructures.SiteOf(u);
            if (s == null) return (false, "Abandon site — not on one");
            return (true, s.work > 0f ? $"Abandon the {s.Name} site (refund {OrbitalStructures.LateRefund * 100f:0}%)" : $"Abandon the {s.Name} site (full refund)");
        });
        Note(card, "Sites go BETWEEN the planets (a fixed point) or ON a planet's orbit line (it rides the orbit with the planet). Several construction ships on one site build it faster.");
    }

    /// The structures a construction ship can lay down, as a pop-up list; picking one arms the placement tool
    /// with this ship (and any other selected builders).
    void OpenStructureMenu(Unit u)
    {
        var menu = ContextMenu.Instance;
        var tool = OrbitalPlacementTool.Instance;
        if (menu == null || tool == null || u == null) return;

        var group = new List<Unit>();
        if (UnitSelection.IsSelected(u))
            foreach (var s in UnitSelection.Selected)
                if (s != null && s.owner == FactionManager.Player && OrbitalStructures.IsBuilder(s)) group.Add(s);
        if (!group.Contains(u)) group.Add(u);

        var options = new List<ContextMenu.Option>();
        foreach (var t in OrbitalStructures.Buildable)
        {
            var info = UnitDatabase.Get(t);
            if (info == null) continue;
            // An FTL structure for a method this empire doesn't have is simply not offered (Dev Mode shows all).
            string tech = OrbitalStructures.TechFor(t);
            if (tech != null && !OrbitalStructures.HasMethod(FactionManager.Player, tech)) continue;
            bool can = OrbitalStructures.CanBuild(FactionManager.Player, t, out string why);
            OrbitalStructures.PriceOf(t, out int cm, out int ce);
            float labor = 0f;
            foreach (var g in group) labor += OrbitalStructures.LaborOf(g);
            string days = GameMode.BuildTimeText(OrbitalStructures.WorkFor(t) / Mathf.Max(0.1f, labor));
            string label = can
                ? $"{info.name}  {ResourceIcons.Tag(ResourceKind.Metal)}{cm} {ResourceIcons.Tag(ResourceKind.Energy)}{ce} · {days}"
                : $"{info.name} — {why}";
            var tt = t;
            var gg = group;
            options.Add(new ContextMenu.Option(label, () => tool.Arm(tt, gg), can));
        }
        if (options.Count == 0) options.Add(new ContextMenu.Option("Nothing to build yet", null, false));
        menu.Show(Input.mousePosition, options);
    }

    static OrbitalSite NearestOpenSite(Unit u)
    {
        var um = UnitManager.Instance;
        if (um == null || u == null) return null;
        Vector3 here = um.UnitPos(u);
        OrbitalSite best = null;
        float bestD = float.MaxValue;
        var sites = OrbitalStructures.Sites;
        for (int i = 0; i < sites.Count; i++)
        {
            if (sites[i].owner != u.owner) continue;
            if (!OrbitalStructures.TryPosition(sites[i].place, out Vector3 at)) continue;
            float d = (at - here).sqrMagnitude;
            if (d < bestD) { bestD = d; best = sites[i]; }
        }
        return best;
    }

    /// Effects tab: where a placed structure stands, and what a gate / beacon does.
    void StructurePlacementStats(Transform card, Unit u)
    {
        if (u == null || u.Info == null || !u.Info.isStation) return;
        Stat(card, "Placement", () =>
        {
            var pl = OrbitalStructures.PlacementOf(u);
            return pl != null ? OrbitalStructures.Describe(pl) : (u.location != null ? $"Docked at {u.location.name}" : "Free-floating");
        });
        if (u.type == UnitType.WormholeGate)
            Stat(card, "Gate network", () =>
            {
                var sys = FtlStructures.SystemOf(u);
                int here = u.owner != null ? FtlStructures.GatesIn(sys, u.owner.id) : 0;
                return sys != null ? $"{here} gate(s) of yours in {sys.name}" : "outside any system";
            });
        if (u.type == UnitType.FlingBeacon)
            Stat(card, "Fling cost", () =>
                $"{ResourceIcons.Tag(ResourceKind.Energy)}~{FtlStructures.FlingEnergyCost(2500f, 1)} per ship to a neighbouring star — more the further the throw");
    }
}

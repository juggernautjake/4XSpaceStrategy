using System.Text;
using UnityEngine;

// ============================================================================================
// SHIP DESIGNER — SYNERGIES (2026-12-14)
//
// Shows ShipSynergy's report for the design being edited (lastStats.synergy, evaluated by ShipDesignStats.Of
// on every edit — never per frame):
//   * a "Synergies" section in the Performance block: the race's way of building (hover for its rules and
//     its civ-tech strength), then each active bonus with its value (green), each race rule (race colour)
//     and each warning (amber, "!"), every line with a "why" tooltip (the exact rule and its cap);
//   * the hovered piece's synergies in the hover readout (and "Braced" on a braced tile);
//   * glowing links and markers in the 3D build view (SynergyMeshKit): green = bonus, race glow = race rule,
//     red-orange = warning. One mesh on the lattice stage, rebuilt with the stats and with the build view.
// Hooks: BuildPerformance (Performance.cs), HoverReadout (ShipDesignerWindow.cs), L3Rebuild / CloseLattice
// (Lattice.cs) — one marked line each.
// ============================================================================================
public partial class ShipDesignerWindow
{
    GameObject synLinkGo;
    Mesh synLinkMesh;
    readonly SynergyMeshKit.Buffers synBuf = new SynergyMeshKit.Buffers();

    static readonly SynergyTone[] SynOrder = { SynergyTone.Bonus, SynergyTone.Race, SynergyTone.Warning };

    /// The "Synergies" section (BuildPerformance, before the design warnings).
    void AppendSynergies(StringBuilder sb, ShipDesignStats s)
    {
        var rep = s != null ? s.synergy : null;
        sb.Append("\n<b>Synergies</b>  <size=10><color=#9FB4C8>(how the blocks work together; hover)</color></size>\n");
        if (rep != null && rep.race >= 0)
        {
            perfTips["syn_race"] = $"{ShipComponents.RaceAdjective(rep.race)} way of building — {ShipSynergy.RaceTitle(rep.race)}.\n{ShipSynergy.RaceSummary(rep.race)}\n" +
                                   $"Race rules are x{rep.raceStrength:0.##}: +{ShipSynergy.RaceTechStep * 100f:0}% per own civ tech researched (at most x{1f + ShipSynergy.RaceTechCap:0.##}).\n" +
                                   "Rival fleets of this race fly their race's standard layouts and get the same rules.";
            sb.Append($"<link=\"syn_race\"><size=10><color=#{ShipSynergy.RaceHex(rep.race)}>{ShipComponents.RaceAdjective(rep.race)}: {ShipSynergy.RaceTitle(rep.race)} · x{rep.raceStrength:0.##}</color></size></link>\n");
        }
        if (rep == null || !rep.Any)
        {
            sb.Append("<size=10><color=#9FB4C8>None yet. Try a gun against a reactor, a sensor touching a gun, cargo beside a launcher, shields spread out, reactors buried and plated.</color></size>\n");
            return;
        }
        int i = 0;
        foreach (var tone in SynOrder)
            foreach (var e in rep.entries)
            {
                if (e.tone != tone) continue;
                string col = tone == SynergyTone.Warning ? "FFB070" : tone == SynergyTone.Race ? ShipSynergy.RaceHex(rep.race) : "4DFF6E";
                Line(sb, "syn" + (i++), (tone == SynergyTone.Warning ? "! " : "") + e.name, $"<color=#{col}>{e.value}</color>", e.detail);
            }
        if (rep.critChance > 0f)
            Line(sb, "syn_crit", "Core-strike chance", $"<color=#FFB070>{rep.critChance * 100f:0.#}%</color>",
                $"Every hit on the hull has this chance to strike something vital and deal x{ShipSynergy.CritDamage:0.#} hull damage (all causes, at most {ShipSynergy.CritCap * 100f:0}%).");
    }

    /// The hovered piece's synergies, for HoverReadout ("" when it takes part in none).
    string SynergyHoverText(ShipDesignPart part)
    {
        var rep = lastStats != null ? lastStats.synergy : null;
        if (rep == null || part == null) return "";
        string lines = rep.HoverLines(part.group, ShipDesign.CellKey(part.x, part.y, part.z));
        return lines.Length == 0 ? "" : "\n<b>SYNERGIES</b>\n" + lines;
    }

    /// Rebuild the build view's synergy links from the last stats (cheap: a few hundred quads at most).
    void L3BuildSynergyLinks()
    {
        if (l3Stage == null || working == null) return;
        if (synLinkGo == null)
        {
            synLinkGo = L3MeshObject("Synergy", out synLinkMesh);
            synLinkGo.GetComponent<MeshRenderer>().sharedMaterial = FxKit.SharedAdditive(FxKit.BeamTex());   // shared: never destroyed here
        }
        synBuf.Clear();
        var rep = lastStats != null ? lastStats.synergy : null;
        if (rep != null && rep.links.Count > 0)
        {
            var bonus = new Color32(90, 255, 130, 210);
            var warn = new Color32(255, 105, 55, 235);
            var race = SynergyMeshKit.C(RacePalette.For(rep.race).emissive, 0.85f);
            foreach (var l in rep.links)
            {
                var col = l.tone == SynergyTone.Warning ? warn : l.tone == SynergyTone.Race ? race : bonus;
                // On the cells' top faces, bowed up over the seam, so a link between two touching pieces reads too.
                Vector3 a = CellCentre(l.ax, l.ay, l.az) + Vector3.up * 0.55f;
                if (l.Marker) { SynergyMeshKit.Marker(synBuf, a + Vector3.up * 0.03f, Vector3.up, 0.8f, col); continue; }
                Vector3 b = CellCentre(l.bx, l.by, l.bz) + Vector3.up * 0.55f;
                float dist = Vector3.Distance(a, b);
                SynergyMeshKit.Arc(synBuf, a, b, Vector3.up, 0.35f + 0.12f * dist, 0.2f, col, dist > 2.5f ? 8 : 4);
            }
        }
        SynergyMeshKit.Apply(synLinkMesh, synBuf);
    }

    /// The window is closing (CloseLattice): the mesh is ours; the object went with the stage.
    void CloseSynergyLinks()
    {
        if (synLinkMesh != null) { Destroy(synLinkMesh); synLinkMesh = null; }
        if (synLinkGo != null) { Destroy(synLinkGo); synLinkGo = null; }
    }
}

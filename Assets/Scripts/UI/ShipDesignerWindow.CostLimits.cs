using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// SHIP DESIGNER — COST BREAKDOWN AND CLASS LIMITS (2026-12-15, Jacob: "We need a way of pricing out what each part
// of a ship costs, and how to parameterize each ship class so that when we are building a specific ship type we
// have limitations on what exactly we can build.")
//
// Two sections of the stats column (StatsPanel.cs), filled by BuildStats:
//
//   COST      how the total is built up: the hull's own base price (HullBalance metal / energyPerSize x the
//             design's size), then each palette category (Hull & Structure, Weapons, Defence ...) with its parts
//             (tiles, systems, metal, energy, share of the total). Shaped plates count by volume, exactly as
//             ShipDesignStats.Of sums them. These are the design's AUTHORED numbers; the "You pay" line goes
//             through ResourceIcons.Price(.., CostKind.Ship), which applies the race's ship-cost rules.
//   CLASS LIMITS  ShipDesign.ClassLimits(): interior, weapon / hangar systems, spinal, Control Room, flagship
//             parts... as used / max, amber at the cap (one more is refused), red over it (a Problem).
// ============================================================================================
public partial class ShipDesignerWindow
{
    class CostLine { public string id; public int tiles; public HashSet<int> systems = new HashSet<int>(); public float metal, energy; }

    /// The cost section's text and summary. `s` is the design's stats (its metal / energy are the totals).
    void FillCostSection(ShipDesignStats s)
    {
        if (working == null) return;
        var h = working.Hull;
        int size = Mathf.Max(1, working.size);
        int baseM = h != null ? Mathf.RoundToInt(h.metalPerSize * size) : 0;
        int baseE = h != null ? Mathf.RoundToInt(h.energyPerSize * size) : 0;
        float total = Mathf.Max(1f, s.metal + s.energy);

        // Per category, per part: the same sums as ShipDesignStats.Of (a shaped armour / frame plate by its volume).
        var byCat = new Dictionary<PaletteCategory, List<CostLine>>();
        foreach (var p in working.parts)
        {
            var c = ShipComponents.Get(p.id);
            if (c == null) continue;
            float vol = p.shape != 0 && ShipDesign.IsArmour(c) ? ShipShapes.Volume(p.shape) : 1f;
            var cat = ShipPieces.CategoryOf(c);
            if (!byCat.TryGetValue(cat, out var lines)) byCat[cat] = lines = new List<CostLine>();
            var line = lines.Find(l => l.id == p.id);
            if (line == null) { line = new CostLine { id = p.id }; lines.Add(line); }
            line.tiles++;
            line.systems.Add(p.group);
            line.metal += c.metal * vol; line.energy += c.energy * vol;
        }

        string Share(float m, float e) => $"<color=#9FB4C8>{(m + e) / total * 100f:0}%</color>";
        var sb = new StringBuilder();
        sb.Append($"<color=#9FB4C8>Total (as designed)</color><pos=46%>{ResourceIcons.Price(s.metal, s.energy, water: 0)}\n");
        sb.Append($"<b>You pay</b> <size=10><color=#9FB4C8>(your race's ship costs)</color></size><pos=46%>{ResourceIcons.Price(s.metal, s.energy, CostKind.Ship)}\n");
        sb.Append("<size=6>\n</size>");
        sb.Append($"<b>Hull</b> <size=10><color=#9FB4C8>({(h != null ? h.name : working.hull)}, size {size})</color></size><pos=62%>{ResourceIcons.Price(baseM, baseE, water: 0)}<pos=90%>{Share(baseM, baseE)}\n");
        if (byCat.Count == 0) sb.Append("<color=#9FB4C8>No parts yet: the price is the bare hull. Paint parts and they are priced here.</color>\n");
        foreach (var cat in ShipPieces.Categories)
        {
            if (!byCat.TryGetValue(cat, out var lines)) continue;
            float cm = 0f, ce = 0f;
            foreach (var l in lines) { cm += l.metal; ce += l.energy; }
            sb.Append($"<b>{ShipPieces.CategoryName(cat)}</b><pos=62%>{ResourceIcons.Price(Mathf.RoundToInt(cm), Mathf.RoundToInt(ce), water: 0)}<pos=90%>{Share(cm, ce)}\n");
            lines.Sort((a, b) => (b.metal + b.energy).CompareTo(a.metal + a.energy));
            foreach (var l in lines)
            {
                var c = ShipComponents.Get(l.id);
                string hex = c != null ? ShipComponentArt.Hex(c) : "FFFFFF";
                string count = $"{l.tiles} tile{(l.tiles == 1 ? "" : "s")}{(l.systems.Count > 1 ? $", {l.systems.Count} systems" : "")}";
                sb.Append($"<size=11>  <color=#{hex}>{(c != null ? c.name : l.id)}</color> <color=#9FB4C8>{count}</color><pos=62%>{ResourceIcons.Price(Mathf.RoundToInt(l.metal), Mathf.RoundToInt(l.energy), water: 0)}<pos=90%>{Share(l.metal, l.energy)}</size>\n");
            }
        }
        sb.Append("<size=10><color=#9FB4C8>Each part's price is per tile (a shaped plate pays its share of a cube); the hull's is per size point. Hover a part for its card.</color></size>");

        // Summary: the biggest category, so a closed header still says where the money goes.
        string top = "";
        float topV = baseM + baseE;
        top = "hull";
        foreach (var kv in byCat)
        {
            float v = 0f;
            foreach (var l in kv.Value) v += l.metal + l.energy;
            if (v > topV) { topV = v; top = ShipPieces.CategoryShort(kv.Key).ToLowerInvariant(); }
        }
        SetStatSection("cost", sb.ToString(), $"{ResourceIcons.Price(s.metal, s.energy, CostKind.Ship)} · most on {top} ({topV / total * 100f:0}%)");
    }

    /// The class limits section: one row per limit, used / max, coloured.
    void FillLimitsSection()
    {
        if (working == null) return;
        var rows = working.ClassLimits();
        var sb = new StringBuilder();
        int over = 0, full = 0;
        foreach (var r in rows)
        {
            string col = r.bad ? "FF6659" : r.full ? "FFB070" : "4DFF6E";
            string val = !string.IsNullOrEmpty(r.note) ? $"<color=#{(r.bad ? "FF6659" : "C8D6E5")}>{r.note}</color>"
                       : r.max >= 0 ? $"<color=#{col}><b>{r.used}</b> / {r.max}</color>" : $"{r.used}";
            sb.Append($"<color=#9FB4C8>{r.label}</color><pos=52%>{val}");
            if (r.bad) sb.Append(" <color=#FF6659>over</color>");
            else if (r.full && r.max >= 0 && string.IsNullOrEmpty(r.note)) sb.Append(" <size=10><color=#FFB070>at the cap</color></size>");
            sb.Append('\n');
            if (r.bad) over++; else if (r.full && r.max >= 0 && string.IsNullOrEmpty(r.note)) full++;
        }
        var h = working.Hull;
        sb.Append($"<size=10><color=#9FB4C8>The {(h != null ? h.name : "hull")} class's rules: a placement past a cap is refused with the reason under the cursor. " +
                  "A battery of many tiles counts as one system, so at the cap you can still grow the ones you have.</color></size>");
        SetStatSection("limits", sb.ToString(), over > 0 ? $"<color=#FF6659>{over} over</color>" : full > 0 ? $"{full} at the cap" : "all within limits");
    }
}

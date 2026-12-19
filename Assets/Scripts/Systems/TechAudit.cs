using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

// ============================================================================================
// TECH AUDIT (2026-12-18, decisions-2026-12-18b "Tech consolidation"; docs/tech-tree-v2.md §2.10)
//
// "Merge any duplicate unlocks of the same discovery." A self-check, run from the Sandbox window (TEST ->
// "Tech audit") or by hand (TechAudit.Report() in the Editor's immediate window / a test). It lists:
//   * counts: techs (live, merged, milestones, starting, secret, per species), surface buildings and ship
//     components (gated / free / Pre-Space Age / species-unique);
//   * DUPLICATE UNLOCKS: any building or component that two different (live) techs unlock — by its gate
//     (SurfaceBuildingInfo.requiredTech, ComponentDef.tech, followed through merges) or by a tech's unlock
//     text naming it ("Unlocks the X", "Designer: X"). A surface building and a ship component with the same
//     name (the Fission Reactor plant and the Fission Reactor block) count as one item: one discovery;
//   * gates that name a merged (deprecated) id or an id not in the tree, and live twin pairs.
// Nothing here changes game state. Main thread (TechDatabase, ShipComponents and SurfaceBuildingDatabase).
// ============================================================================================
public static class TechAudit
{
    /// Run the audit and return the report (also written to the console). An empty "DUPLICATE UNLOCKS" section
    /// is the pass condition.
    public static string Report() => Report(true);

    public static string Report(bool log)
    {
        var sb = new StringBuilder();
        var dups = DuplicateUnlocks();
        sb.AppendLine("=== TECH AUDIT ===");
        Counts(sb);

        sb.AppendLine();
        sb.AppendLine($"DUPLICATE UNLOCKS (an item unlocked by two or more different techs): {dups.Count}");
        foreach (var kv in dups)
        {
            sb.Append("  ").Append(kv.Key).Append(": ");
            bool first = true;
            foreach (var id in kv.Value)
            {
                var t = TechDatabase.Get(id);
                sb.Append(first ? "" : ", ").Append(id).Append(t != null ? $" ({t.name})" : "");
                first = false;
            }
            sb.AppendLine();
        }

        sb.AppendLine();
        var bad = BadGates();
        sb.AppendLine($"GATES ON MERGED OR MISSING TECHS: {bad.Count}");
        foreach (var line in bad) sb.Append("  ").AppendLine(line);

        int twins = 0;
        foreach (var t in TechDatabase.All)
            if (!t.deprecated && string.CompareOrdinal(t.id, TechContent.TwinOf(t.id) ?? "") < 0) twins++;
        sb.AppendLine($"LIVE TWIN PAIRS: {twins}");

        string text = sb.ToString();
        if (log)
        {
            if (dups.Count > 0) Debug.LogWarning(text);
            else Debug.Log(text);
        }
        return text;
    }

    /// Item name -> the live techs that unlock it, for every item unlocked by MORE than one. Empty = clean.
    public static SortedDictionary<string, SortedSet<string>> DuplicateUnlocks()
    {
        var byItem = new Dictionary<string, SortedSet<string>>();
        void Add(string item, string techId)
        {
            if (string.IsNullOrEmpty(item) || string.IsNullOrEmpty(techId)) return;
            var t = TechDatabase.Resolve(techId);
            if (t == null || t.deprecated) return;   // a gate not in the tree yet is BadGates' business
            if (!byItem.TryGetValue(item, out var set)) byItem[item] = set = new SortedSet<string>();
            set.Add(t.id);
        }

        // 1. Gates. A building and a component of the same name are one item (one discovery).
        var names = new HashSet<string>();
        foreach (var info in SurfaceBuildingDatabase.All)
        {
            if (info == null || info.retired || string.IsNullOrEmpty(info.BaseName)) continue;
            names.Add(info.BaseName);
            Add(info.BaseName, info.requiredTech);
        }
        foreach (var c in ShipComponents.All)
        {
            if (c == null || c.legacy || string.IsNullOrEmpty(c.name)) continue;
            names.Add(c.name);
            Add(c.name, c.tech);
        }

        // 2. Unlock text that names an item right after "Unlocks the [surface]" or "Designer:" (a word boundary
        // after the name, so "Laser" is not found in "Phased Laser PD").
        foreach (var t in TechDatabase.All)
        {
            if (t.deprecated || string.IsNullOrEmpty(t.unlockNote)) continue;
            foreach (var n in names)
            {
                if (t.unlockNote.IndexOf(n, System.StringComparison.Ordinal) < 0) continue;
                string pat = @"(Unlocks the (surface )?|Designer: )" + Regex.Escape(n) + @"(?![A-Za-z])";
                if (Regex.IsMatch(t.unlockNote, pat)) Add(n, t.id);
            }
        }

        var result = new SortedDictionary<string, SortedSet<string>>();
        foreach (var kv in byItem) if (kv.Value.Count > 1) result[kv.Key] = kv.Value;
        return result;
    }

    /// Gates naming a merged id (should name its survivor) or an id that is not in the tree.
    public static List<string> BadGates()
    {
        var list = new List<string>();
        foreach (var info in SurfaceBuildingDatabase.All)
        {
            if (info == null || string.IsNullOrEmpty(info.requiredTech)) continue;
            var t = TechDatabase.Get(info.requiredTech);
            if (t == null) list.Add($"building {info.BaseName}: {info.requiredTech} is not in the tree");
            else if (t.deprecated) list.Add($"building {info.BaseName}: {t.id} is merged into {t.mergedInto}");
        }
        foreach (var c in ShipComponents.All)
        {
            if (c == null || string.IsNullOrEmpty(c.tech)) continue;
            var t = TechDatabase.Get(c.tech);
            // Blocks may name future techs on purpose (hidden until the tech exists): reported, but as such.
            if (t == null) list.Add($"component {c.id}: {c.tech} is not in the tree (hidden until it is)");
            else if (t.deprecated) list.Add($"component {c.id}: {t.id} is merged into {t.mergedInto}");
        }
        return list;
    }

    static void Counts(StringBuilder sb)
    {
        int total = 0, live = 0, merged = 0, milestones = 0, starting = 0, secret = 0;
        var perSpecies = new SortedDictionary<int, int>();
        var perPool = new SortedDictionary<string, int>();
        foreach (var t in TechDatabase.All)
        {
            total++;
            if (t.deprecated) { merged++; continue; }
            live++;
            if (t.milestone) milestones++;
            if (t.starting) starting++;
            if (TechManager.IsSecret(t)) secret++;
            if (t.species >= 0) { perSpecies.TryGetValue(t.species, out int n); perSpecies[t.species] = n + 1; }
            string pool = t.Pool.ToString();
            perPool.TryGetValue(pool, out int p); perPool[pool] = p + 1;
        }
        sb.AppendLine($"Techs: {total} ({live} live, {merged} merged into a survivor), milestones {milestones}, starting {starting}, secret {secret}");
        sb.Append("  live by pool:");
        foreach (var kv in perPool) sb.Append(' ').Append(kv.Key).Append(' ').Append(kv.Value);
        sb.AppendLine();
        sb.Append("  civ techs by species:");
        foreach (var kv in perSpecies)
        {
            var sp = SpeciesDatabase.Get(kv.Key);
            sb.Append(' ').Append(sp != null ? sp.name : kv.Key.ToString()).Append(' ').Append(kv.Value);
        }
        sb.AppendLine();

        int bTotal = 0, bGated = 0, bPre = 0, bSpecies = 0, bRetired = 0;
        var pre = new List<string>();
        foreach (var info in SurfaceBuildingDatabase.All)
        {
            if (info == null) continue;
            bTotal++;
            if (info.retired) { bRetired++; continue; }
            if (!string.IsNullOrEmpty(info.requiredTech)) bGated++;
            if (info.requiredSpecies >= 0) bSpecies++;
            if (info.preSpaceAgeOnly) { bPre++; pre.Add(info.BaseName); }
        }
        sb.AppendLine($"Surface buildings: {bTotal} ({bGated} tech-gated, {bSpecies} species-unique, {bPre} Pre-Space Age only: {string.Join(", ", pre)}; {bRetired} retired)");

        int cTotal = 0, cGated = 0, cSpecies = 0, cLegacy = 0;
        foreach (var c in ShipComponents.All)
        {
            if (c == null) continue;
            cTotal++;
            if (c.legacy) cLegacy++;
            if (!string.IsNullOrEmpty(c.tech)) cGated++;
            if (c.species >= 0) cSpecies++;
        }
        sb.AppendLine($"Ship components: {cTotal} ({cGated} tech-gated, {cSpecies} species-exclusive, {cLegacy} legacy)");

        // The surface power ladder as it stands (what a space-age player may build, and its gate).
        sb.Append("Power ladder (space age):");
        foreach (var info in SurfaceBuildingDatabase.All)
        {
            if (info == null || info.retired || info.preSpaceAgeOnly || info.energyPerSec <= 0f
                || info.category != SurfaceBuildingCategory.Electrical) continue;
            sb.Append(' ').Append(info.BaseName).Append(info.requiredSpecies >= 0 ? " (species)" : "")
              .Append(" [").Append(string.IsNullOrEmpty(info.requiredTech) ? "free" : info.requiredTech).Append("],");
        }
        sb.AppendLine();
    }
}

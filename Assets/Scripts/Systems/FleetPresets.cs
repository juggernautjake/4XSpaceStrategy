using System;
using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FLEET-LAYOUT PRESETS (2026-12-23, Cities & Resource-Hierarchy spec, Phase 5a)
//
// A preset is a named fleet composition — player designs and/or catalogue classes, each with a count — that
// the player saves once and rebuilds with a single click at any shipyard. The easiest way to make one is to
// queue the ships you want in the Shipyard, then "Save queue as preset": the current build queue is snapshotted
// into a reusable template. Afterwards a preset's "Build" button queues the whole composition again.
//
// Stored in PlayerPrefs as one JSON blob, so presets are reusable TEMPLATES across games rather than part of a
// single save file (and no save-format change — safer for Raptok's existing saves). A preset entry whose design
// no longer exists in the current game, or whose class is not yet researched, is simply skipped when building,
// and the caller is told which ones were skipped.
// ============================================================================================
public static class FleetPresets
{
    [Serializable] public class Entry { public bool isDesign; public string key = ""; public int count = 1; }
    [Serializable] public class Preset { public string name = ""; public List<Entry> entries = new List<Entry>(); }
    [Serializable] class Store { public List<Preset> presets = new List<Preset>(); }

    const string PrefKey = "fleetPresets.v1";
    static Store store;

    /// Bumps on every change, so a UI can gate its rebuild on it.
    public static int Version { get; private set; }

    static Store Data()
    {
        if (store == null)
        {
            store = new Store();
            string json = PlayerPrefs.GetString(PrefKey, "");
            if (!string.IsNullOrEmpty(json))
                try { store = JsonUtility.FromJson<Store>(json) ?? new Store(); } catch { store = new Store(); }
            if (store.presets == null) store.presets = new List<Preset>();
        }
        return store;
    }

    public static IReadOnlyList<Preset> All => Data().presets;

    static void Save()
    {
        PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(Data()));
        PlayerPrefs.Save();
        Version++;
    }

    public static void Remove(Preset p) { if (p != null && Data().presets.Remove(p)) Save(); }

    public static void Rename(Preset p, string name)
    {
        if (p == null || string.IsNullOrWhiteSpace(name)) return;
        p.name = name.Trim();
        Save();
    }

    /// Snapshot the player's current build queue (its new-hull orders; refits excluded) into a new preset.
    /// Returns null if the queue has no buildable hulls in it.
    public static Preset SaveFromQueue()
    {
        var um = UnitManager.Instance;
        if (um == null) return null;
        var entries = new List<Entry>();
        foreach (var o in um.BuildQueue)
        {
            if (o == null || o.isRefit) continue;
            bool isDesign = !string.IsNullOrEmpty(o.design);
            string k = isDesign ? o.design : o.type.ToString();
            var e = entries.Find(x => x.isDesign == isDesign && x.key == k);
            if (e == null) entries.Add(new Entry { isDesign = isDesign, key = k, count = 1 });
            else e.count++;
        }
        if (entries.Count == 0) return null;
        var p = new Preset { name = AutoName(entries), entries = entries };
        Data().presets.Add(p);
        Save();
        return p;
    }

    public static string Summary(Preset p)
    {
        if (p == null || p.entries == null || p.entries.Count == 0) return "(empty)";
        var parts = new List<string>(p.entries.Count);
        foreach (var e in p.entries) parts.Add($"{e.count}× {Label(e)}");
        return string.Join("  +  ", parts);
    }

    public static int ShipCount(Preset p)
    {
        if (p == null || p.entries == null) return 0;
        int n = 0;
        foreach (var e in p.entries) n += e.count;
        return n;
    }

    static string AutoName(List<Entry> entries)
    {
        Entry top = null;
        foreach (var e in entries) if (top == null || e.count > top.count) top = e;
        string baseName = top != null ? Label(top) + " group" : "Fleet";
        string name = baseName;
        int n = 2;
        while (Data().presets.Exists(x => x.name == name)) name = $"{baseName} {n++}";
        return name;
    }

    static string Label(Entry e)
    {
        if (e == null) return "?";
        if (e.isDesign) return e.key;
        if (Enum.TryParse<UnitType>(e.key, out var t)) { var info = UnitDatabase.Get(t); return info != null ? info.name : e.key; }
        return e.key;
    }

    /// Queue every ship in the preset at `at` (null = the best yard). Returns how many hulls were queued and
    /// sets `skipped` to a human-readable list of entries that could not be built (design gone / class not yet
    /// researched), or null if everything queued.
    public static int QueueAll(Preset p, CelestialBody at, out string skipped)
    {
        skipped = null;
        if (p == null || p.entries == null) return 0;
        int queued = 0;
        var gone = new List<string>();
        foreach (var e in p.entries)
        {
            if (e.isDesign)
            {
                ShipDesign d = null;
                foreach (var x in ShipDesignLibrary.All) if (x != null && x.name == e.key) { d = x; break; }
                if (d == null || !ShipDesignLibrary.DesignUnlocked(d, out _)) { gone.Add($"{e.count}× {e.key}"); continue; }
                for (int i = 0; i < e.count; i++) if (PlayerCommands.QueueDesign(d, at)) queued++;
            }
            else
            {
                if (!Enum.TryParse<UnitType>(e.key, out var t) || TechContent.CatalogueHidden(t)) { gone.Add($"{e.count}× {Label(e)}"); continue; }
                for (int i = 0; i < e.count; i++) if (PlayerCommands.QueueBuild(t, at)) queued++;
            }
        }
        if (gone.Count > 0) skipped = string.Join(", ", gone);
        return queued;
    }
}

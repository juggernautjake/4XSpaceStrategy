using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SPACE DEBRIS (2026-12-08 outline §6)
//
// "Destroyed ships/stations leave researchable debris. Science ship grants percentage progress toward
// unknown component techs, or research points to the matching field if already known."
//
// SPAWN: CombatManager.Destroy calls SpawnFrom(victim) for every ship or station destroyed. The field
// remembers which TECH its wreckage teaches — a rival's or a derelict's hull points at the hidden
// Xeno-Derived Components; otherwise the tech behind the dead hull's main weapon family, armour or class —
// and which research pool that tech belongs to.
//
// STUDY: any of the player's ships that can research (UnitInfo.canResearch — science ships, research
// vessels) within DesignBalance.debrisStudyRadius of a field studies it automatically; it takes
// debrisStudyDays with one ship, faster with more. On completion:
//   - the tech is UNKNOWN to the player  -> debrisTechProgress (25%) of it (TechManager.AddInsight), which
//     reveals a hidden tech and finishes it outright at 100%;
//   - the tech is already known          -> debrisResearchPoints (60) into that tech's pool.
// The field is then used up. Fields are saved (CoreSystemsDTO.debris) and drawn as a dim scatter.
//
// CRYSTALLINE ARMOR (2026-12-14). The outline: rare crystalline armour comes "via anomaly OR debris", but
// TechFor never named HID_CRYSTAL, so debris could not give it. Now each alien or rival wreck (any owner but
// the player) has a CrystalChance roll to carry a grown lattice (DebrisField.crystal, saved). Studying such a
// field ALSO puts debrisTechProgress into Crystalline Armor through TechManager.AddInsight — the same call
// every debris lesson uses, which reveals the hidden tech with its own notification and respects the
// prerequisite cap — unless the player already has it, may not have it (another species' tech) or its
// insight is already capped. Nothing about the lattice is shown before the study completes.
// ============================================================================================
public class DebrisField
{
    public int id;
    public Vector3 position;
    public string tech;            // what its wreckage can teach
    public string source;          // "Cruiser wreckage", for the readout
    public float progress;         // 0..1
    [System.NonSerialized] public GameObject visual;
    // Has the player ever had it in view? Wreckage that appears out of sensor range is a NEW change in
    // fogged space, so it stays undrawn until something of the player's sees it; once seen it is
    // remembered (the last-known picture). Saved as DebrisDTO.unseen.
    [System.NonSerialized] public bool seen;
    // 2026-12-14: an alien / rival wreck in it carried a crystalline lattice (see CRYSTALLINE ARMOR above).
    public bool crystal;
}

[System.Serializable]
public class DebrisDTO
{
    public int id;
    public float x, y, z, progress;
    public string tech, source;
    // Inverted ("unseen", not "seen") so a save from before the flag existed loads with false here,
    // i.e. every field already seen — that is how those saves drew them.
    public bool unseen;
    // 2026-12-14: DebrisField.crystal. A save from before reads false (no lattice), which is what it had.
    public bool crystal;
}

public static class DebrisManager
{
    static readonly List<DebrisField> fields = new List<DebrisField>();
    static int nextId = 1;
    static Transform root;
    static Material sharedMat;   // one material for every field, so studied fields leak nothing

    public static IReadOnlyList<DebrisField> All => fields;

    public static void Reset()
    {
        foreach (var f in fields) if (f.visual != null) Object.Destroy(f.visual);
        fields.Clear();
        nextId = 1;
    }

    /// What a destroyed unit's wreckage can teach.
    static string TechFor(Unit u)
    {
        if (u == null) return "EN_ARMOR1";
        // Wreckage of ANOTHER SPECIES teaches Xeno-Derived Components (until it is known, then points):
        // ownerless hulls, and rival empires whose race differs from yours. Your own wrecks, and those of
        // a rival of your own species, teach their hull's technology.
        if (u.owner == null) return "HID_ALIEN";
        // Your OWN wreckage teaches nothing you don't already know: its study is worth research points
        // (Composite Armor is a starting tech). It used to teach Reactive Armor, so losing four corvettes
        // near a science ship was a way to research.
        if (u.owner == FactionManager.Player) return "EN_ARMOR1";
        if (u.owner != FactionManager.Player)
        {
            var sp = FactionAI.SpeciesOf(u.owner);
            if (sp == null || sp != SpeciesManager.Current) return "HID_ALIEN";
        }
        var info = u.Info;
        if (info != null && info.isStation) return "EN_FOUNDRY";
        switch (u.type)
        {
            case UnitType.Dreadnought: return "EN_HULL6";
            case UnitType.Carrier: return "EN_HANGAR";
            case UnitType.Cruiser: return "EN_HULL4";
            case UnitType.Frigate: return "EN_HULL3";
            default: return "EN_ARMOR2";
        }
    }

    /// Chance that one alien / rival wreck carries a crystalline lattice (2026-12-14).
    const float CrystalChance = 0.06f;
    const string CrystalTech = "HID_CRYSTAL";

    public static DebrisField SpawnFrom(Unit victim, Vector3 at)
    {
        if (victim == null) return null;
        // 2026-12-14: rolled per wreck, so a big battle against aliens is likelier to leave a lattice.
        bool crystal = victim.owner != FactionManager.Player && Random.value < CrystalChance;
        string what = victim.Info != null ? victim.Info.name : "vessel";
        // A wreck inside an existing field's study radius joins it rather than starting another, so a
        // battle leaves one field to study, not fifty.
        float r2 = DesignBalance.Current.debrisStudyRadius * DesignBalance.Current.debrisStudyRadius;
        string tech = TechFor(victim);
        foreach (var f in fields)
            if ((f.position - at).sqrMagnitude <= r2)
            {
                // Alien wreckage is the rarer lesson: it upgrades a field started by our own wrecks.
                if (tech == "HID_ALIEN") f.tech = tech;
                if (crystal) f.crystal = true;
                return f;
            }
        var nf = Spawn(at, TechFor(victim), $"{what} wreckage");
        nf.crystal = crystal;
        return nf;
    }

    /// Fields in unexplored, unsensed space are not drawn (VisibilityService.FoggedAt) — wreckage must not
    /// mark a fight in a system the player has never seen. Nor, since 2026-12-09, in an explored system
    /// outside sensor range until the player has actually seen it: out of range, the picture is frozen.
    static void ApplyVisibility(DebrisField f)
    {
        if (!f.seen && VisibilityService.SensedAt(f.position)) f.seen = true;
        bool show = GameMode.DevMode || (!VisibilityService.FoggedAt(f.position) && f.seen);
        if (f.visual != null && f.visual.activeSelf != show) f.visual.SetActive(show);
    }

    public static DebrisField Spawn(Vector3 at, string tech, string source)
    {
        var f = new DebrisField { id = nextId++, position = at, tech = tech, source = source };
        fields.Add(f);
        Draw(f);
        return f;
    }

    static void Draw(DebrisField f)
    {
        if (root == null) root = new GameObject("DebrisFields").transform;
        var go = new GameObject("Debris_" + f.id);
        go.transform.SetParent(root, false);
        go.transform.position = f.position;
        var rng = new System.Random(f.id * 7919);
        if (sharedMat == null) sharedMat = SpaceMaterials.Unlit(new Color(0.55f, 0.50f, 0.45f));
        var mat = sharedMat;
        for (int i = 0; i < 7; i++)
        {
            var bit = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var col = bit.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);   // clicks belong to the ships and worlds around it
            bit.transform.SetParent(go.transform, false);
            bit.transform.localPosition = new Vector3((float)rng.NextDouble() - 0.5f, ((float)rng.NextDouble() - 0.5f) * 0.3f, (float)rng.NextDouble() - 0.5f) * 1.6f;
            bit.transform.localRotation = Quaternion.Euler((float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 360f, 0f);
            bit.transform.localScale = Vector3.one * (0.08f + (float)rng.NextDouble() * 0.12f);
            bit.GetComponent<Renderer>().sharedMaterial = mat;
        }
        f.visual = go;
        ApplyVisibility(f);
    }

    public static void Tick(float dtDays)
    {
        if (fields.Count == 0 || UnitManager.Instance == null) return;
        var bal = DesignBalance.Current;
        float r2 = bal.debrisStudyRadius * bal.debrisStudyRadius;
        List<DebrisField> done = null;
        foreach (var f in fields)
        {
            ApplyVisibility(f);
            int ships = 0;
            foreach (var u in UnitManager.Instance.Units)
            {
                if (u == null || u.owner != FactionManager.Player || u.Info == null) continue;
                if (!u.Info.canResearch && !ShipBays.IsScience(u)) continue;   // a designed ship with a science lab counts
                if ((CombatManager.PosOf(u) - f.position).sqrMagnitude <= r2) ships++;
            }
            if (ships == 0) continue;
            f.progress += dtDays / Mathf.Max(1f, bal.debrisStudyDays) * Mathf.Sqrt(ships);
            if (f.progress >= 1f) (done ??= new List<DebrisField>()).Add(f);
        }
        if (done == null) return;
        foreach (var f in done) Complete(f);
    }

    static void Complete(DebrisField f)
    {
        var bal = DesignBalance.Current;
        var t = TechDatabase.Get(f.tech);
        string body;
        // Insight already as far as it can go (its prerequisites aren't in hand yet): worth points instead.
        bool capped = t != null && !TechManager.RequirementsMet(t) && TechManager.InsightOf(t.id) >= TechManager.InsightCapUnmet - 0.001f;
        if (t != null && !TechManager.IsResearched(t.id) && !capped)
        {
            bool finished = TechManager.AddInsight(t.id, bal.debrisTechProgress, $"Studied from {f.source}.");
            body = finished ? $"The wreckage completed our understanding of {t.name}."
                            : $"+{bal.debrisTechProgress * 100f:0}% toward {t.name} ({TechManager.InsightOf(t.id) * 100f:0}% understood).";
        }
        else
        {
            var pool = t != null ? t.Pool : ResearchPool.Engineering;
            ResearchManager.AddPoints(pool, bal.debrisResearchPoints);
            body = $"+{bal.debrisResearchPoints} {pool} research from technology we already know.";
        }
        if (f.crystal)
        {
            string lattice = StudyCrystal(bal);
            if (lattice != null) body += "\n" + lattice;
        }
        NotificationManager.Instance?.Push($"Debris studied: {f.source}", body, null, NotifKind.Research);
        TechDiscovery.OnDebrisStudied(f);   // secret-tech clues (debris:<techId>)
        if (f.visual != null) Object.Destroy(f.visual);
        fields.Remove(f);
    }

    /// The lattice in a studied field: insight into Crystalline Armor when it can still be learned this way
    /// (2026-12-14). Returns the line for the study's notification, or null when nothing was learned.
    static string StudyCrystal(DesignBalanceData bal)
    {
        var t = TechDatabase.Get(CrystalTech);
        if (t == null || t.deprecated || TechManager.IsResearched(t.id) || !TechManager.SpeciesMet(t)) return null;
        if (!TechManager.RequirementsMet(t) && TechManager.InsightOf(t.id) >= TechManager.InsightCapUnmet - 0.001f) return null;
        bool finished = TechManager.AddInsight(t.id, bal.debrisTechProgress, "A crystalline lattice was found growing through the wreckage.");
        return finished ? $"A crystalline lattice in the wreck completed our understanding of {t.name}."
                        : $"A crystalline lattice grew through the wreck: +{bal.debrisTechProgress * 100f:0}% toward {t.name} ({TechManager.InsightOf(t.id) * 100f:0}% understood).";
    }

    public static List<DebrisDTO> Export()
    {
        var l = new List<DebrisDTO>();
        foreach (var f in fields)
            l.Add(new DebrisDTO { id = f.id, x = f.position.x, y = f.position.y, z = f.position.z, progress = f.progress, tech = f.tech, source = f.source, unseen = !f.seen, crystal = f.crystal });
        return l;
    }

    public static void Import(List<DebrisDTO> list)
    {
        Reset();
        if (list == null) return;
        foreach (var d in list)
        {
            var f = new DebrisField { id = d.id, position = new Vector3(d.x, d.y, d.z), progress = d.progress, tech = d.tech, source = d.source, seen = !d.unseen, crystal = d.crystal };
            fields.Add(f);
            if (f.id >= nextId) nextId = f.id + 1;
            Draw(f);
        }
    }
}

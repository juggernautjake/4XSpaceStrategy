using System.Collections.Generic;
using System.Text;

// Running per-faction combat totals: shots fired, rounds that connected, rounds that missed, damage the
// shields soaked, damage that reached the hull, and the summed graze (1 - evasion multiplier) over hull
// hits. A few dictionary adds per round, always on, read by the battle simulator and Dev tools to answer
// "why did that side win?" with numbers (2026-12-14: written to chase a mirror-match bias).
public static class CombatTally
{
    public const int Shots = 0, Hits = 1, Misses = 2, Absorbed = 3, Dealt = 4, Graze = 5, Count = 6;
    static readonly Dictionary<int, float[]> by = new Dictionary<int, float[]>();

    public static void Add(Unit u, int slot, float v)
    {
        int key = u != null && u.owner != null ? u.owner.id : -1;
        if (!by.TryGetValue(key, out var a)) { a = new float[Count]; by[key] = a; }
        a[slot] += v;
    }

    public static void Reset() => by.Clear();

    public static float Get(int factionId, int slot) => by.TryGetValue(factionId, out var a) ? a[slot] : 0f;

    public static string Report()
    {
        var sb = new StringBuilder();
        foreach (var kv in by)
        {
            var a = kv.Value;
            sb.Append($"faction {kv.Key}: shots {a[Shots]:F0} hits {a[Hits]:F0} misses {a[Misses]:F0} ")
              .Append($"absorbed {a[Absorbed]:F0} dealt {a[Dealt]:F0} meanGraze {(a[Hits] > 0 ? a[Graze] / a[Hits] : 0):F3}\n");
        }
        return sb.ToString();
    }
}

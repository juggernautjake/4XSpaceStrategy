using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// INTERSTELLAR TRADE ROUTES (2026-12-09, outline §1: "Interstellar trade/travel routes (cargo, transport,
// civilians)")
//
// The interstellar tier of the logistics hierarchy (planetary roads are the surface tier, MaterialDelivery
// the local one). A route links two of the player's settled worlds in DIFFERENT star systems.
//   unlock    — Interstellar Trade Routes (SO_TRADE). Capacity: 1 route, +1 per Logistics Networks tech.
//   price     — OpenMetal / OpenEnergy to open; closing refunds nothing (the freighters are sold off).
//   effect    — each world gets +RouteOutput (5%) output per route it is on (cap 15%: SurfaceOutput.Run),
//               and gains extra Labor equal to share% (the road-network share, 10% + Logistics Networks) of
//               its partner's own Labor (SurfaceLabor.Max) — visiting crews and civilians. An addition, not a
//               loan: the partner keeps its own.
//   upkeep    — none in materials; a route whose world is lost or abandoned closes itself.
// Drawn on the galaxy map as a line between the two worlds (TradeRouteRenderer); opened and closed from
// the Inspector's planet Overview. Saved by (system index, body id) pairs in CoreSystemsDTO.
// ============================================================================================
public class TradeRoute
{
    public CelestialBody a, b;
    public CelestialBody Other(CelestialBody w) => w == a ? b : w == b ? a : null;
}

[System.Serializable]
public class TradeRouteDTO { public int sysA, bodyA, sysB, bodyB; }

public static class TradeRoutes
{
    public const int OpenMetal = 120, OpenEnergy = 60;
    public const float RouteOutput = 0.05f, RouteOutputCap = 0.15f;

    static readonly List<TradeRoute> routes = new List<TradeRoute>();
    public static IReadOnlyList<TradeRoute> All => routes;
    public static event System.Action OnChanged;
    public static int Version { get; private set; }

    public static void Reset() { routes.Clear(); Version++; OnChanged?.Invoke(); }

    public static bool Unlocked => TechManager.IsResearched("SO_TRADE") || GameMode.DevMode;

    public static int Capacity
    {
        get
        {
            if (!Unlocked) return 0;
            int n = 1;
            for (int i = 1; i <= 3; i++) if (TechManager.IsResearched("SO_LOGI" + i)) n++;
            return GameMode.DevMode ? 99 : n;
        }
    }

    public static int CountFor(CelestialBody w)
    {
        int n = 0;
        foreach (var r in routes) if (r.a == w || r.b == w) n++;
        return n;
    }

    public static bool Linked(CelestialBody x, CelestialBody y)
    {
        foreach (var r in routes) if ((r.a == x && r.b == y) || (r.a == y && r.b == x)) return true;
        return false;
    }

    static StarSystemData SystemOf(CelestialBody w) => w == null ? null : (w.system ?? SystemPresence.SystemOf(w));

    static bool Eligible(CelestialBody w) => w != null && w.owner == FactionManager.Player && w.settled;

    public static bool CanOpen(CelestialBody x, CelestialBody y, out string why)
    {
        why = null;
        if (!Unlocked) { why = "research Interstellar Trade Routes"; return false; }
        if (!Eligible(x) || !Eligible(y)) { why = "both worlds must be your settled colonies"; return false; }
        if (x == y || SystemOf(x) == SystemOf(y)) { why = "a trade route joins two different star systems"; return false; }
        if (Linked(x, y)) { why = "already linked"; return false; }
        if (routes.Count >= Capacity) { why = $"route capacity {Capacity} reached (Logistics Networks adds more)"; return false; }
        if (!GameMode.DevMode && !PlayerEconomy.CanAfford(OpenMetal, OpenEnergy)) { why = $"need {SpeciesCosts.Words(OpenMetal, OpenEnergy, CostKind.Building)}"; return false; }
        return true;
    }

    public static bool Open(CelestialBody x, CelestialBody y)
    {
        if (!CanOpen(x, y, out _)) return false;
        if (!GameMode.DevMode && !PlayerEconomy.Spend(OpenMetal, OpenEnergy)) return false;
        routes.Add(new TradeRoute { a = x, b = y });
        Changed();
        NotificationManager.Instance?.Push("Trade route opened", $"Freighters now run between {x.name} and {y.name}.", null, NotifKind.Info);
        return true;
    }

    public static void Close(TradeRoute r)
    {
        if (r != null && routes.Remove(r)) Changed();
    }

    static void Changed()
    {
        Version++;
        SurfaceLabor.Invalidate();
        OnChanged?.Invoke();
    }

    /// Output bonus on a world from the routes it is on.
    public static float OutputBonus(CelestialBody w)
    {
        if (w == null || routes.Count == 0) return 0f;
        return Mathf.Min(RouteOutputCap, CountFor(w) * RouteOutput);
    }

    /// Labor borrowed from route partners — a share of THEIR OWN Labor (SurfaceLabor.BaseMax), so two
    /// linked worlds never feed each other in a loop.
    public static float LaborFrom(CelestialBody w)
    {
        if (w == null || routes.Count == 0) return 0f;
        float share = CityLogistics.SharePercent, sum = 0f;
        foreach (var r in routes)
        {
            var other = r.Other(w);
            if (other != null) sum += SurfaceLabor.BaseMax(other) * share;
        }
        return sum;
    }

    /// Close routes whose worlds are no longer yours.
    public static void Tick(float dtDays)
    {
        bool changed = false;
        for (int i = routes.Count - 1; i >= 0; i--)
        {
            var r = routes[i];
            if (Eligible(r.a) && Eligible(r.b)) continue;
            NotificationManager.Instance?.Push("Trade route closed",
                $"The route between {r.a?.name} and {r.b?.name} lost one of its worlds.", null, NotifKind.Info);
            routes.RemoveAt(i);
            changed = true;
        }
        if (changed) Changed();
    }

    // ---- save / load ----
    public static List<TradeRouteDTO> Export()
    {
        var l = new List<TradeRouteDTO>();
        var g = SystemContext.Galaxy;
        if (g == null) return l;
        foreach (var r in routes)
        {
            int sa = g.systems.IndexOf(SystemOf(r.a)), sb = g.systems.IndexOf(SystemOf(r.b));
            if (sa < 0 || sb < 0) continue;
            l.Add(new TradeRouteDTO { sysA = sa, bodyA = r.a.id, sysB = sb, bodyB = r.b.id });
        }
        return l;
    }

    static CelestialBody Find(Galaxy g, int sys, int id)
    {
        if (sys < 0 || sys >= g.systems.Count || g.systems[sys] == null) return null;
        foreach (var b in g.systems[sys].AllBodies()) if (b != null && b.id == id) return b;
        return null;
    }

    public static void Import(List<TradeRouteDTO> list)
    {
        routes.Clear();
        var g = SystemContext.Galaxy;
        if (list != null && g != null)
            foreach (var d in list)
            {
                var x = Find(g, d.sysA, d.bodyA); var y = Find(g, d.sysB, d.bodyB);
                if (x != null && y != null) routes.Add(new TradeRoute { a = x, b = y });
            }
        Changed();
    }
}

/// Draws every trade route as a line between its two worlds, following them as they orbit.
public class TradeRouteRenderer : MonoBehaviour
{
    public static TradeRouteRenderer Instance;
    readonly List<LineRenderer> lines = new List<LineRenderer>();
    Material mat;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("TradeRoutes");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<TradeRouteRenderer>();
    }

    static readonly PerfSection PerfLateUpdate = PerfProbe.Section("TradeRouteRenderer.LateUpdate");   // PerfOverlay / Unity Profiler
    void LateUpdate()
    {
        using var perf = PerfLateUpdate.Measure();
        var all = TradeRoutes.All;
        while (lines.Count < all.Count) lines.Add(MakeLine());
        for (int i = 0; i < lines.Count; i++)
        {
            var lr = lines[i];
            bool show = i < all.Count && all[i].a?.visualObject != null && all[i].b?.visualObject != null;
            if (lr.gameObject.activeSelf != show) lr.gameObject.SetActive(show);
            if (!show) continue;
            lr.SetPosition(0, all[i].a.visualObject.transform.position);
            lr.SetPosition(1, all[i].b.visualObject.transform.position);
        }
    }

    LineRenderer MakeLine()
    {
        if (mat == null) mat = new Material(Shader.Find("Sprites/Default"));
        var go = new GameObject("Route");
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.positionCount = 2;
        lr.widthMultiplier = 0.25f;
        lr.startColor = lr.endColor = new Color(0.95f, 0.80f, 0.35f, 0.55f);
        lr.useWorldSpace = true;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return lr;
    }
}

using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// LAST-KNOWN OWNERS IN FOGGED SPACE (2026-12-09)
//
// A discovered system out of sensor range is a FROZEN picture: planets keep orbiting, but nothing new
// is shown (see VisibilityService / FogGhosts). Ownership rings broke that rule — a rival claiming or
// taking a world far outside your sensors repainted its ring at once, which told you exactly what the
// fog exists to withhold.
//
// So a world's ring now shows the owner the player last SAW. On the core-systems tick (CoreSystemsTicker) every
// world in a discovered system that the player's sensors cover is re-read and its ring brought up to
// date; an unsensed world keeps whatever it showed. The rings themselves are still OrbitController's;
// this only decides WHEN they change. FactionAI's live claim ring goes through ShowIfSensed for the same
// reason.
//
// Not saved: after a load the system renderer draws rings from the true owners, which is the one
// moment a stale picture is refreshed for free. Small, and simpler than persisting a second owner per
// world.
// ============================================================================================
public static class FogOwnerRings
{
    static readonly Dictionary<CelestialBody, Faction> shown = new Dictionary<CelestialBody, Faction>();

    public static void Reset() => shown.Clear();

    static bool Sensed(CelestialBody b)
        => GameMode.DevMode || b.owner == FactionManager.Player
        || (b.visualObject != null && VisibilityService.SensedAt(b.visualObject.transform.position));

    /// Paint the ring now if the player can see this world; otherwise leave the last-known one standing.
    public static void ShowIfSensed(CelestialBody b)
    {
        if (b == null || b.visualObject == null || !Sensed(b)) return;
        Apply(b);
    }

    static void Apply(CelestialBody b)
    {
        shown[b] = b.owner;
        var oc = b.visualObject.GetComponent<OrbitController>();
        if (oc == null) return;
        if (b.owner != null) oc.SetOwnerHighlight(FactionManager.OwnerColor(b.owner), true, Claim.IsMine(b));
        else oc.SetOwnerHighlight(Color.clear, false);
    }

    public static void Tick()
    {
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null) return;
        foreach (var sys in g.systems)
        {
            if (sys == null || !SystemPresence.Known(sys)) continue;
            foreach (var b in sys.AllBodies())
            {
                if (b == null || b.visualObject == null) continue;
                // First look at a world: if the player can see it, paint the true owner (a claim made while
                // the system was undiscovered never painted); otherwise what is drawn now is the picture.
                if (!shown.TryGetValue(b, out var was)) { if (Sensed(b)) Apply(b); else shown[b] = b.owner; continue; }
                if (was == b.owner || !Sensed(b)) continue;
                Apply(b);
            }
        }
    }
}

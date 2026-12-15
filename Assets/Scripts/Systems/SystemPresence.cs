using UnityEngine;

// ============================================================================================
// IS THE EMPIRE IN THIS SYSTEM?
//
// The one question the system-level fog of war turns on. A body is drawn as itself — real textures,
// real type, real name — as soon as the player has ANYTHING in its system: a ship in orbit, a station
// deployed, a world claimed or settled. Take everything out again and the system does not go dark:
// what you have seen, you have seen.
//
// ---- WHY PRESENCE AND NOT A SURVEY ------------------------------------------------------------
// The fog used to be driven by explorationProgress: a world stayed a black sphere, slowly greyed as a
// ship surveyed it, and only became a planet at 100%. That put two different facts on one dial. Being
// able to SEE that the fourth planet is a frozen world is a matter of having a telescope in the same
// solar system; knowing its habitability, its ores and where to build is a matter of having mapped it.
// Merging them meant a fleet could sit in orbit around an obviously banded gas giant and the game
// would insist it was an unidentified black ball.
//
// So they are separate now, and each answers the question it is actually about:
//
//   nothing in the system   — black spheres; only the star is drawn. You know a system is there.
//   a unit in the system    — every body drawn as itself. Type is readable. Nothing else is.
//   survey level 1          — the surface map and habitability.
//   survey level 2          — the index overlays.
//
// DISCOVERY (2026-12-09) is this same flag: a system is discovered the first time a player ship crosses
// its detection circle, the player's sensors reach its star, or the player holds a world in it. From then
// on its worlds are drawn for good — out of sensor range they keep orbiting, but ships, wreckage and
// fights there are no longer shown (VisibilityService.SensedNow, FogGhosts, DebrisManager). `visited` is
// saved per system (SystemDTO.visited), so discovery survives a reload with no migration.
//
// VISITED IS STICKY. `StarSystemData.visited` is set the first time the player has presence and never
// cleared, because the alternative is a system that becomes a mystery again the moment a scout leaves
// — which is not fog of war, it is amnesia.
// ============================================================================================
public static class SystemPresence
{
    /// Does the player have a unit, station or holding anywhere in this system right now?
    ///
    /// MEMOISED FOR A FRACTION OF A SECOND, because this is a scan and it is asked in a loop: every
    /// unidentified world polls it, and a world only stops polling once the answer comes back true. So
    /// on a fresh galaxy — where almost nothing is visited and therefore almost everything is asking —
    /// the uncached version runs the scan hundreds of times a second to produce an answer that changes
    /// when a ship arrives, which is not a per-frame event.
    ///
    /// Short enough that a fleet arriving still lights the system up within a blink.
    const float PresenceMemoSeconds = 0.4f;
    static readonly System.Collections.Generic.Dictionary<StarSystemData, (float at, bool val)> presenceMemo
        = new System.Collections.Generic.Dictionary<StarSystemData, (float, bool)>();

    public static bool HasPresence(StarSystemData sys)
    {
        if (sys == null) return false;

        float now = Time.unscaledTime;
        if (presenceMemo.TryGetValue(sys, out var memo) && now - memo.at < PresenceMemoSeconds)
            return memo.val;

        bool result = Scan(sys);
        presenceMemo[sys] = (now, result);
        return result;
    }

    // ============================================================================================
    // THE DETECTION THRESHOLD — a circle you cross, not a place you land
    //
    // A system gives itself up when a ship gets close enough to look at it properly, which is a
    // DISTANCE, not an arrival. Sitting a scout a hair outside the outermost orbit and learning nothing
    // is the wrong answer; so is having to fly all the way to a planet before the system stops being a
    // row of black spheres.
    //
    // So the radius sits a margin beyond the furthest world's orbit: cross it and everything inside is
    // identified. That also makes the reveal happen while the ship is still MOVING, which is when the
    // player is looking at it.
    // ============================================================================================

    /// A margin past the outermost orbit, so the threshold is comfortably outside the system rather
    /// than sitting on top of its last planet.
    const float DetectionMargin = 1.25f;

    /// A floor, for a system whose worlds all huddle close to their star — and for one with no bodies
    /// at all, where the radius would otherwise be zero and could never be crossed.
    const float DetectionMinRadius = 12f;

    /// How close a ship must come to identify what is in this system.
    public static float DetectionRadius(StarSystemData sys)
    {
        if (sys == null) return 0f;
        if (sys.detectionRadiusOverride > 0f) return sys.detectionRadiusOverride;

        float far = 0f;
        if (sys.bodies != null)
            foreach (var b in sys.bodies)
                if (b != null) far = Mathf.Max(far, b.orbitRadius);

        return Mathf.Max(DetectionMinRadius, far * DetectionMargin);
    }

    /// The default, ignoring any Dev override — what the slider resets to.
    public static float NaturalDetectionRadius(StarSystemData sys)
    {
        if (sys == null) return DetectionMinRadius;
        float far = 0f;
        if (sys.bodies != null)
            foreach (var b in sys.bodies)
                if (b != null) far = Mathf.Max(far, b.orbitRadius);
        return Mathf.Max(DetectionMinRadius, far * DetectionMargin);
    }

    static bool Scan(StarSystemData sys)
    {
        if (sys.owner == FactionManager.Player) return true;

        foreach (var b in sys.AllBodies())
        {
            if (b == null) continue;
            // SETTLED BY WHOM matters (2026-10-11). This read `owner == Player || settled`, and FactionAI
            // sets `settled` on every RIVAL world it plants — so every system holding another civilisation
            // counted as the player's presence, was stamped `visited` (sticky, and saved), and came up
            // fully drawn on turn one. That was the "I can zoom into systems I have never been to" report.
            if (SettledByPlayer(b)) return true;
            if (b.units != null)
                foreach (var u in b.units)
                    if (u != null && u.owner == FactionManager.Player) return true;
        }

        // ...and anything of the player's that has crossed the threshold without having arrived at a
        // body yet: a ship in transit, or one parked in open space inside the system.
        var um = UnitManager.Instance;
        if (um != null && sys.pivot != null)
        {
            float r = DetectionRadius(sys);
            float r2 = r * r;
            Vector3 centre = sys.pivot.position;
            foreach (var u in um.Units)
            {
                if (u == null || u.owner != FactionManager.Player) continue;
                if (u.location != null) continue;              // already counted above
                if ((um.UnitPos(u) - centre).sqrMagnitude <= r2) return true;
            }

            // ...and a system whose STAR the player's sensors reach from outside (2026-12-09: "it enters
            // sensor range"). The same reach FogTint calls "in sensors" and draws untinted, so a system
            // is never shown as seen-right-now while its worlds are still withheld.
            if (VisibilityService.PlayerSensorsSee(centre)) return true;
        }
        return false;
    }

    /// Owned by the player, or settled with no other owner on record (an old save's inferred colony).
    /// A RIVAL's settled world is not the player's presence — see Scan.
    static bool SettledByPlayer(CelestialBody b)
        => b != null && (b.owner == FactionManager.Player || (b.settled && b.owner == null));

    /// ONE-TIME REPAIR FOR SAVES WRITTEN BEFORE THE SETTLED-BY-WHOM FIX (2026-10-11). Called by
    /// GameStateSerializer.Apply once the galaxy, ownership and fleet are all restored.
    ///
    /// The old Scan counted any SETTLED world as the player's presence, so every system holding a rival
    /// civilisation was stamped `visited` and saved that way. A save has no record of where the player's
    /// ships have BEEN, so a real visit cannot be proven in general — but the bug could only ever have
    /// stamped a system that holds a rival-settled world. So only those systems are re-examined, and one
    /// is kept visited if anything saved still shows the player was there:
    ///   * a world there is the player's, or is being claimed by the player;
    ///   * a world there has any survey or deep-survey progress (only the player's ships survey);
    ///   * a player ship is there now (docked, parked or passing inside its detection circle).
    /// Every other system — no rival settlement — is left exactly as saved. The cost of the rule: a rival
    /// system the player genuinely flew through without surveying anything goes back under the fog, and
    /// is revealed again the moment a ship returns. Returns how many systems were reset.
    public static int RepairLegacyVisited(Galaxy g)
    {
        if (g == null || g.systems == null) return 0;
        var player = FactionManager.Player;
        var um = UnitManager.Instance;
        int reset = 0;

        foreach (var sys in g.systems)
        {
            if (sys == null || !sys.visited || sys.isHome || sys.owner == player) continue;

            bool rivalSettled = false, evidence = false;
            foreach (var b in sys.AllBodies())
            {
                if (b == null) continue;
                if (b.settled && b.owner != null && b.owner != player) rivalSettled = true;
                if (b.owner == player || b.claimingFaction == player
                    || b.explorationProgress > 0f || b.deepProgress > 0f || b.researchLevel > 0)
                    evidence = true;
                if (b.units != null)
                    foreach (var u in b.units)
                        if (u != null && u.owner == player) evidence = true;
            }
            if (!rivalSettled || evidence) continue;

            if (um != null)
            {
                float r = DetectionRadius(sys);
                foreach (var u in um.Units)
                    if (u != null && u.owner == player && u.location == null
                        && (um.UnitPos(u) - sys.galaxyPosition).sqrMagnitude <= r * r)
                    { evidence = true; break; }
            }
            if (evidence) continue;

            sys.visited = false;
            reset++;
        }

        if (reset > 0)
        {
            presenceMemo.Clear();
            Debug.Log($"[SystemPresence] Older save: {reset} rival system(s) had been marked visited by the " +
                      "settled-world bug with no record of the player ever being there; returned to the fog.");
        }
        return reset;
    }

    /// Has the player ever had presence here? Sticky — see the header.
    ///
    /// Recomputed rather than only event-driven so that a save written before `visited` existed, and a
    /// system the player is standing in right now, both come out true without needing a migration pass.
    public static bool Known(StarSystemData sys)
    {
        if (sys == null) return false;
        if (GameMode.DevMode) return true;

        // THE HOME SYSTEM IS NEVER A MYSTERY. A civilisation does not reach the space age without having
        // pointed a telescope at its own neighbours: every world around its own star has been catalogued
        // for centuries before the first ship leaves. Stated outright rather than left to fall out of
        // "the player owns a world here", because that inference depends on ownership being assigned
        // before the visuals are built, and it silently was not — which is exactly how the home system
        // came up as black spheres with only the homeworld showing.
        if (sys.isHome) { sys.visited = true; return true; }

        if (sys.visited) return true;
        if (!HasPresence(sys)) return false;
        sys.visited = true;
        // The first time the player is here: a three-note ping (2026-12-14). Stinger itself ignores this
        // while a galaxy is generating and on the title screen, and rate-limits it to once per 20 s.
        MusicDirector.Stinger(MusicStinger.SystemDiscovered);
        return true;
    }

    // ---- body -> system, without walking the galaxy every time ---------------------------------
    //
    // This is asked once per body per BodyFog poll — four times a second for every unidentified world
    // on the map — and the obvious implementation is a nested scan of every system's every body, which
    // makes the whole thing quadratic in the galaxy and allocates an iterator per system per call. On a
    // twelve-system galaxy of three hundred bodies that is hundreds of thousands of steps a second to
    // answer a question whose answer never changes.
    //
    // So it is indexed once and rebuilt only when the galaxy object itself is replaced. Keyed on the
    // Galaxy REFERENCE rather than a version counter: a new game or a load builds a new Galaxy, which
    // is exactly when the map is stale and the only time it is.
    static Galaxy indexedFor;
    static readonly System.Collections.Generic.Dictionary<CelestialBody, StarSystemData> systemOf
        = new System.Collections.Generic.Dictionary<CelestialBody, StarSystemData>();

    static void EnsureIndex()
    {
        var g = SystemContext.Galaxy;
        if (g == null || ReferenceEquals(g, indexedFor)) return;

        systemOf.Clear();
        foreach (var sys in g.systems)
            foreach (var member in sys.AllBodies())
                if (member != null) systemOf[member] = sys;
        indexedFor = g;
    }

    /// Drops the index. For anything that adds or removes bodies inside the CURRENT galaxy — the Dev
    /// sandbox does — where the Galaxy reference is unchanged and so the automatic rebuild would not
    /// fire.
    public static void Invalidate()
    {
        indexedFor = null;
        presenceMemo.Clear();
    }

    /// The system a body belongs to, or null. Walks up through a moon's parent first — a moon's units
    /// are its own, but its SYSTEM is its planet's.
    public static StarSystemData SystemOf(CelestialBody b)
    {
        if (b == null || SystemContext.Galaxy == null) return null;
        EnsureIndex();

        if (systemOf.TryGetValue(b, out var direct)) return direct;

        // A moon added after the index was built, or one whose parent is the thing that is listed.
        var top = b;
        int guard = 0;
        while (top.parentBody != null && guard++ < 8)
        {
            top = top.parentBody;
            if (systemOf.TryGetValue(top, out var viaParent)) return viaParent;
        }
        return null;
    }

    /// Should this body be drawn as itself rather than as an unidentified silhouette?
    ///
    /// Owning or standing on the body is enough on its own, so a world the player holds is never a
    /// black ball because the galaxy list happened to be rebuilt.
    public static bool Revealed(CelestialBody b)
    {
        if (b == null) return false;
        if (GameMode.DevMode) return true;
        if (SettledByPlayer(b) || b.Surveyed) return true;
        if (b.units != null)
            foreach (var u in b.units)
                if (u != null && u.owner == FactionManager.Player) return true;
        return Known(SystemOf(b));
    }
}

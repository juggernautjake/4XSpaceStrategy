using System;
using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// CONCEALMENT: WHY AN OBJECT IS NOT ON SCREEN
//
// Hiding is NOT a developer convenience with a boolean. It is a game mechanic that happens to have a
// developer tool sitting on top of it, and the three ways an object can be off screen are genuinely
// different facts about the world even though they look identical today:
//
//   Dev          — somebody tucked it away from the object panel. No in-fiction meaning at all.
//   Cloaked      — concealed by technology. Late-game tech, and it applies to ships as well as worlds.
//   Undiscovered — it is out there and nobody has found it yet. Generation produces a few of these.
//
// They all render the same (nothing is drawn), and that is deliberate: the reason costs nothing to
// carry now, and when a cloaking tech or a discovery event arrives it is a flag change rather than a
// rewrite. What it must NOT become is one bool, because then "reveal everything the player has found"
// and "drop every cloak" and "un-hide what I hid in the editor" are the same operation, and they are
// not.
//
// CONCEALED IS NOT ABSENT. A concealed body keeps orbiting, keeps being ticked by the colony and
// faction code, keeps its units and its build queue. Only its renderers, colliders and lights go. That
// is the whole reason this does not use GameObject.SetActive: a deactivated body stops running, and a
// cloaked planet that stopped orbiting would be visible by the hole it left in the system.
// ============================================================================================
public enum HideReason
{
    None = 0,
    Dev = 1,
    Cloaked = 2,
    Undiscovered = 3,

    // The fourth reason, and it earns its place rather than being a convenience.
    //
    // The genesis sequence hides the whole galaxy while it is being born and gives it back at the end
    // (see GenesisReveal). "Not arrived yet" is genuinely none of the three above, and the distinction is
    // load-bearing rather than cosmetic: the sequence's final reveal must give back exactly what IT hid
    // and nothing else. Folded into Dev, that reveal would also un-hide anything a developer had tucked
    // away; folded into Undiscovered, it would hand the player the rare hidden world on turn one and
    // there would be nothing left to find.
    Sequence = 4
}

public static class HideReasons
{
    public static string Label(HideReason r) => r switch
    {
        HideReason.Dev => "Hidden",
        HideReason.Cloaked => "Cloaked",
        HideReason.Undiscovered => "Undiscovered",
        HideReason.Sequence => "Not yet arrived",
        _ => "Visible"
    };

    /// Colour for the panel, so the three reasons are told apart at a glance rather than by reading.
    public static Color Tint(HideReason r) => r switch
    {
        HideReason.Dev => new Color(1f, 0.75f, 0.30f),
        HideReason.Cloaked => new Color(0.55f, 0.80f, 1f),
        HideReason.Undiscovered => new Color(0.75f, 0.60f, 1f),
        HideReason.Sequence => new Color(0.55f, 0.62f, 0.70f),
        _ => UITheme.Text
    };
}

// The thing that actually stops an object being drawn, and — just as importantly — puts it back
// EXACTLY as it was.
//
// It records the components it switched off rather than switching everything on again at reveal time.
// Half of this galaxy's renderers are legitimately disabled by somebody else: a ring the player turned
// off, a fog silhouette mid-swap, an atmosphere shell an airless world never got. "Enable everything in
// the subtree" would quietly turn all of those on the first time a body was concealed and revealed.
[DisallowMultipleComponent]
public class ConcealBinding : MonoBehaviour
{
    bool concealed;
    readonly List<Renderer> rends = new List<Renderer>();
    readonly List<Collider> cols = new List<Collider>();
    readonly List<Light> lights = new List<Light>();

    public bool Concealed => concealed;

    /// Is this object concealed right now? For per-frame loops over every body: TryGetComponent does not
    /// allocate when the component is missing (the usual case), where GetComponent does in the Editor.
    public static bool IsConcealed(GameObject go)
        => go != null && go.TryGetComponent<ConcealBinding>(out var b) && b.concealed;

    /// Conceal or reveal a whole object. Safe to call every frame and safe to call on a null object —
    /// a body whose visual has not been built yet is simply not concealed yet, and ApplyAll will catch
    /// it once the visualizer has run.
    public static void Set(GameObject go, bool concealed)
    {
        if (go == null) return;
        var b = go.GetComponent<ConcealBinding>();
        if (b == null)
        {
            // Nothing to restore and nothing to hide: don't litter every visible object in the galaxy
            // with a component it will never use.
            if (!concealed) return;
            b = go.AddComponent<ConcealBinding>();
        }
        b.Apply(concealed);
    }

    void Apply(bool on)
    {
        if (on == concealed)
        {
            // Already concealed, but the subtree may have GROWN since — PlanetAppearance rebuilds a
            // body's atmosphere shell when it is surveyed, BodyFog adds and removes its silhouette, and
            // either would arrive enabled on top of a concealed world. Re-sweeping is what keeps
            // "hidden" true rather than true-at-the-moment-it-was-set.
            if (on) Sweep();
            return;
        }

        concealed = on;
        if (on) { rends.Clear(); cols.Clear(); lights.Clear(); Sweep(); }
        else Restore();
    }

    // Disables everything currently enabled in the subtree and REMEMBERS it. Appends rather than
    // replaces, because what was captured on the first pass is disabled by now and would not be found
    // again — re-capturing from scratch would drop it from the restore list and strand it hidden.
    void Sweep()
    {
        var r = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < r.Length; i++)
            if (r[i] != null && r[i].enabled) { r[i].enabled = false; rends.Add(r[i]); }

        var c = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < c.Length; i++)
            if (c[i] != null && c[i].enabled) { c[i].enabled = false; cols.Add(c[i]); }

        // Lights too, or hiding a star leaves its system lit by a sun that is not there.
        var l = GetComponentsInChildren<Light>(true);
        for (int i = 0; i < l.Length; i++)
            if (l[i] != null && l[i].enabled) { l[i].enabled = false; lights.Add(l[i]); }
    }

    void Restore()
    {
        for (int i = 0; i < rends.Count; i++) if (rends[i] != null) rends[i].enabled = true;
        for (int i = 0; i < cols.Count; i++) if (cols[i] != null) cols[i].enabled = true;
        for (int i = 0; i < lights.Count; i++) if (lights[i] != null) lights[i].enabled = true;
        rends.Clear(); cols.Clear(); lights.Clear();
    }

    // The render ladder switches SystemParent off wholesale at galaxy zoom (GalaxyLOD.ApplyDetail) and
    // back on when you zoom in. Component enable state survives that, so this is belt and braces — but
    // it is also the cheapest possible place to re-assert concealment after anything reparents or
    // reactivates a body, and it costs one branch on an object that is not concealed.
    void OnEnable() { if (concealed) Sweep(); }
}

/// One concealed thing, for the panel and for any gameplay system that wants to ask what is hidden.
public struct HiddenBody
{
    public string label;     // human name, e.g. "Kepler III"
    public string kind;      // "Planet" | "Moon" | "Star" | "Orbit line" | "System"
    public HideReason reason;
    public CelestialBody body;      // null unless this is a body or its orbit line
    public StarData star;           // null unless this is a star
    public StarSystemData system;   // the system it belongs to (or IS, for a system entry)
}

// ============================================================================================
// THE ONE PLACE CONCEALMENT IS DECIDED
//
// Gameplay drives visibility through this and nothing else. A cloaking tech calls Hide(body, Cloaked);
// an exploration event calls Reveal(body); the loading sequence calls HideSystem/RevealAll. None of
// them touch a Renderer, and none of them need to know that a body's orbit ring lives on a different
// GameObject than the body does.
//
// If this game ever goes multiplayer, this is also the chokepoint that has to become server-authoritative:
// a cloaked object's position must never be sent to a client that merely declines to draw it. Keeping the
// decision in one place now is what makes that a change to one file later.
// ============================================================================================
public static class VisibilityService
{
    /// Fired whenever anything's concealment changes, so the object panel can refresh itself.
    public static event Action OnChanged;

    // ---- Queries -------------------------------------------------------------------------------

    /// Is this body concealed, for any reason — including its whole system being concealed?
    public static bool IsHidden(CelestialBody b) => ReasonFor(b) != HideReason.None;

    /// Hidden as a fact about the world (Dev, Cloaked, Undiscovered) rather than only withheld by the
    /// new-game film (Sequence). What FactionAI and AncientClues ask: whether a world may be settled or
    /// seeded cannot depend on how far the loading bar has got.
    public static bool HiddenInWorld(CelestialBody b)
    {
        var r = ReasonFor(b);
        return r != HideReason.None && r != HideReason.Sequence;
    }

    /// The EFFECTIVE reason a body is not drawn. A system-wide conceal outranks the body's own flag,
    /// because that is the one the player has to undo first for anything to reappear.
    public static HideReason ReasonFor(CelestialBody b)
    {
        if (b == null) return HideReason.None;
        if (b.system != null && b.system.hideReason != HideReason.None) return b.system.hideReason;

        // A MOON GOES WITH ITS PLANET.
        //
        // Moons are built as their own visuals (SystemVisualizer builds them in a separate pass) and
        // their orbit rings are re-centred on the planet's transform every frame — so hiding a planet
        // and leaving its moons alone gives you one to three worlds circling a hole in space, each
        // inside a visible ring. That is not concealment, it is an arrow pointing at what was hidden.
        // It is also the exact case generation produces: SeedUndiscoveredWorlds picks from sys.bodies,
        // and a planet there routinely carries moons.
        if (b.parentBody != null)
        {
            var p = ReasonFor(b.parentBody);
            if (p != HideReason.None) return p;
        }

        return b.hideReason;
    }

    public static HideReason ReasonFor(StarData s, StarSystemData sys)
    {
        if (s == null) return HideReason.None;
        if (sys != null && sys.hideReason != HideReason.None) return sys.hideReason;
        return s.hideReason;
    }

    /// The effective reason a body's ORBIT LINE is not drawn. Hiding the body hides its line too — an
    /// orbit ring drawn around nothing is not concealment, it is a label saying "something is here" —
    /// but the line can also be concealed on its own while the world stays visible.
    public static HideReason ReasonForOrbitLine(CelestialBody b)
    {
        if (b == null) return HideReason.None;
        var own = ReasonFor(b);
        return own != HideReason.None ? own : b.ringHideReason;
    }

    // ---- Bodies --------------------------------------------------------------------------------

    public static void Hide(CelestialBody b, HideReason reason = HideReason.Dev)
    {
        if (b == null || reason == HideReason.None) return;
        b.hideReason = reason;
        Apply(b);
        Changed();
    }

    public static void Reveal(CelestialBody b)
    {
        if (b == null) return;
        b.hideReason = HideReason.None;
        Apply(b);
        Changed();
    }

    // ---- Orbit lines ---------------------------------------------------------------------------

    public static void HideOrbitLine(CelestialBody b, HideReason reason = HideReason.Dev)
    {
        if (b == null || reason == HideReason.None) return;
        b.ringHideReason = reason;
        Apply(b);
        Changed();
    }

    public static void RevealOrbitLine(CelestialBody b)
    {
        if (b == null) return;
        b.ringHideReason = HideReason.None;
        Apply(b);
        Changed();
    }

    // ---- Stars (one sun of a cluster, or a black hole) ------------------------------------------

    public static void Hide(StarData s, HideReason reason = HideReason.Dev)
    {
        if (s == null || reason == HideReason.None) return;
        s.hideReason = reason;
        Apply(s, SystemOf(s));
        Changed();
    }

    public static void Reveal(StarData s)
    {
        if (s == null) return;
        s.hideReason = HideReason.None;
        Apply(s, SystemOf(s));
        Changed();
    }

    // ---- Ships ---------------------------------------------------------------------------------
    //
    // The cloaking tech's target. A concealed ship keeps flying, keeps its orders and keeps being ticked
    // — only its model (or its billboard token, depending which renderer owns it) stops being drawn and
    // stops answering the cursor.

    /// A ship is concealed by its own cloak — OR by being parked at a world that is concealed.
    ///
    /// The second half matters as much as the first: hiding a system and leaving the fleet sitting in it
    /// drawn is the same leak the orbit rings and derelict hulls had, and it is a bigger giveaway than
    /// either, because a cluster of ships in empty space is unmistakable.
    public static bool IsHidden(Unit u)
    {
        if (u == null) return false;
        if (u.hideReason != HideReason.None) return true;
        return u.location != null && IsHidden(u.location);
    }

    public static void Hide(Unit u, HideReason reason = HideReason.Cloaked)
    {
        if (u == null || reason == HideReason.None) return;
        u.hideReason = reason;
        Apply(u);
        Changed();
    }

    public static void Reveal(Unit u)
    {
        if (u == null) return;
        u.hideReason = HideReason.None;
        Apply(u);
        Changed();
    }

    /// Push a ship's concealment at whatever is currently drawing it. Called by both unit renderers
    /// whenever they (re)build a visual, because a fresh GameObject knows nothing about the cloak.
    public static void Apply(Unit u)
    {
        if (u == null) return;
        // UnitVisuals is the authority on which of the two renderers owns this ship — asking it rather
        // than either renderer directly is what keeps this correct when a unit graduates from a token to
        // a real mesh.
        var t = UnitVisuals.TransformOf(u);
        // ...and the system fog: a ship the player is not shown (FoggedForPlayer). Kept current for ships
        // moving in open space by SystemFog's poll, which re-applies a ship whenever that answer changes.
        if (t != null) ConcealBinding.Set(t.gameObject, IsHidden(u) || FoggedForPlayer(u));
    }

    // ---- Whole systems -------------------------------------------------------------------------

    /// Conceal an entire solar system in one action: its sun(s), every planet and moon, every orbit
    /// line, and the enlarged star that stands in for it at galaxy zoom. One flag on the system rather
    /// than a flag written onto each of its parts, so revealing it gives every object back exactly the
    /// concealment it had of its own.
    public static void HideSystem(StarSystemData sys, HideReason reason = HideReason.Dev)
    {
        if (sys == null || reason == HideReason.None) return;
        sys.hideReason = reason;
        ApplySystem(sys);
        Changed();
    }

    public static void RevealSystem(StarSystemData sys)
    {
        if (sys == null) return;
        sys.hideReason = HideReason.None;
        ApplySystem(sys);
        Changed();
    }

    // ---- Bulk ----------------------------------------------------------------------------------

    /// Everything in the galaxy, concealed. What the genesis sequence wants at t=0, before it reveals
    /// the home star.
    public static void HideAll(HideReason reason = HideReason.Dev)
    {
        var g = SystemContext.Galaxy;
        if (g == null || reason == HideReason.None) return;

        // Only what is currently VISIBLE. Overwriting an existing concealment would mean a later
        // RevealAll(thisReason) also revealed whatever was hidden for another one — a cloaked system
        // uncloaked by the end of a loading screen. GenesisReveal's guarantee that it gives back exactly
        // what it took depends on this.
        foreach (var sys in g.systems)
            if (sys.hideReason == HideReason.None) sys.hideReason = reason;
        if (g.center != null && g.center.hideReason == HideReason.None) g.center.hideReason = reason;

        ApplyAll();
        Changed();
    }

    /// Drop every concealment of every kind, everywhere. The object panel's escape hatch.
    public static void RevealAll() => RevealAll(HideReason.None);

    /// Reveal only what was hidden for ONE reason, leaving every other concealment alone.
    /// `HideReason.None` means "everything, whatever the reason".
    ///
    /// This is what makes the reason worth carrying. The genesis sequence hides the galaxy as
    /// `Sequence` and gives it back with `RevealAll(Sequence)` — so the rare world that generated
    /// `Undiscovered` stays hidden through it, and so would anything a developer had tucked away. A
    /// blanket reveal would hand the player the one thing in the galaxy there was to find.
    public static void RevealAll(HideReason only)
    {
        var g = SystemContext.Galaxy;
        if (g == null) return;

        bool Match(HideReason r) => r != HideReason.None && (only == HideReason.None || r == only);

        foreach (var sys in g.systems)
        {
            if (Match(sys.hideReason)) sys.hideReason = HideReason.None;
            foreach (var s in sys.stars) if (s != null && Match(s.hideReason)) s.hideReason = HideReason.None;
            // A single-star system's combinedStar IS stars[0], so this is usually the same object twice —
            // harmless, and it is the only thing that covers a black hole and a synthesized cluster star.
            if (sys.combinedStar != null && Match(sys.combinedStar.hideReason))
                sys.combinedStar.hideReason = HideReason.None;
            foreach (var b in sys.AllBodies())
            {
                if (Match(b.hideReason)) b.hideReason = HideReason.None;
                if (Match(b.ringHideReason)) b.ringHideReason = HideReason.None;
            }
        }
        if (g.center != null && Match(g.center.hideReason)) g.center.hideReason = HideReason.None;

        // Ships too. "Drop every concealment, everywhere" has to mean the fleet as well, or a cloaked
        // ship has no way back from the panel — and the panel is the only escape hatch there is.
        var um = UnitManager.Instance;
        if (um != null)
            foreach (var u in um.Units)
                if (u != null && Match(u.hideReason)) { u.hideReason = HideReason.None; Apply(u); }

        ApplyAll();
        Changed();
    }

    /// Everything currently concealed, for a gameplay system that wants to enumerate it (and for the
    /// panel's count). Ordered system by system, the way the panel lists them.
    public static List<HiddenBody> ListHidden()
    {
        var list = new List<HiddenBody>();
        var g = SystemContext.Galaxy;
        if (g == null) return list;

        foreach (var sys in g.systems)
        {
            if (sys.hideReason != HideReason.None)
            {
                list.Add(new HiddenBody { label = sys.name, kind = "System", reason = sys.hideReason, system = sys });
                // A concealed system's contents are concealed BY it; listing every world inside it again
                // would bury the one entry that actually explains why they are gone.
                continue;
            }

            foreach (var s in sys.stars)
                if (s != null && s.hideReason != HideReason.None)
                    list.Add(new HiddenBody { label = s.name, kind = "Star", reason = s.hideReason, star = s, system = sys });

            // A black hole renders from combinedStar — but in a black-hole system combinedStar IS
            // stars[0], and so is the single sun of an ordinary one-star system. Without the Contains
            // guard the loop above and this line report the same object twice, and the panel's "N
            // hidden" count runs one high for every hidden black hole.
            if (sys.combinedStar != null && sys.combinedStar.hideReason != HideReason.None
                && !sys.stars.Contains(sys.combinedStar))
                list.Add(new HiddenBody { label = sys.combinedStar.name, kind = "Star", reason = sys.combinedStar.hideReason, star = sys.combinedStar, system = sys });

            foreach (var b in sys.AllBodies())
            {
                // A moon concealed BY its planet is not its own entry, for the same reason a world
                // inside a concealed system is not: the row that explains it is the one above.
                if (b.parentBody != null && ReasonFor(b.parentBody) != HideReason.None) continue;

                if (b.hideReason != HideReason.None)
                    list.Add(new HiddenBody
                    {
                        label = b.name,
                        kind = b.parentBody != null ? "Moon" : "Planet",
                        reason = b.hideReason, body = b, system = sys
                    });
                else if (b.ringHideReason != HideReason.None)
                    list.Add(new HiddenBody
                    {
                        label = b.name + " orbit", kind = "Orbit line",
                        reason = b.ringHideReason, body = b, system = sys
                    });
            }
        }

        if (g.center != null && g.center.hideReason != HideReason.None)
            list.Add(new HiddenBody { label = g.center.name, kind = "Star", reason = g.center.hideReason, star = g.center });

        return list;
    }

    // ---- Pushing state at the visuals ----------------------------------------------------------

    /// Re-assert every concealment in the galaxy against the visuals as they stand now. Called after
    /// the galaxy is (re)visualized, because a rebuild hands every body a brand new GameObject that
    /// knows nothing about what was hidden.
    public static void ApplyAll()
    {
        var g = SystemContext.Galaxy;
        if (g == null) return;
        foreach (var sys in g.systems) ApplySystem(sys);
        if (g.center != null) ConcealBinding.Set(g.center.visualObject, g.center.hideReason != HideReason.None);
        ApplyUnits();
    }

    /// Re-check the whole fleet.
    ///
    /// A ship inherits the concealment of the world it is parked at (IsHidden(Unit)), so hiding a system
    /// changes what should be drawn for ships that did not themselves change — and nothing else would
    /// ever tell them. Cheap enough to run on every concealment change (see Changed) rather than trying
    /// to work out which ships a given change could possibly have affected.
    public static void ApplyUnits()
    {
        var um = UnitManager.Instance;
        if (um == null) return;
        foreach (var u in um.Units) Apply(u);
    }

    public static void ApplySystem(StarSystemData sys)
    {
        if (sys == null) return;
        foreach (var s in sys.stars) Apply(s, sys);
        // A black-hole system renders from combinedStar rather than from the stars list, so it is not
        // covered by the loop above.
        if (sys.isBlackHole) Apply(sys.combinedStar, sys);
        foreach (var b in sys.AllBodies()) Apply(b);
    }

    public static void Apply(CelestialBody b)
    {
        if (b == null || b.visualObject == null) return;
        // The system fog (see Unexplored) conceals on top of any stored reason, never instead of one.
        bool fog = Unexplored(SystemOfBody(b));
        // The one exception to "only the star": a giant big enough to be seen from outside the system
        // stays as its black silhouette (BodyFog paints it — it is unrevealed by definition here).
        bool silhouette = fog && FogSilhouette(b);
        bool hidden = (fog && !silhouette) || ReasonFor(b) != HideReason.None;
        ConcealBinding.Set(b.visualObject, hidden);

        // A silhouette is something you can SEE, not something you can pick: with its collider on, a click
        // would select it and the selection label would print its name, and hovering would open its card —
        // the name and the identity are exactly what the fog withholds. Only touched while the binding is
        // not concealing (a concealed body's colliders belong to the binding), and switched back on by the
        // same Apply that lifts the fog.
        if (!hidden)
        {
            var pick = b.visualObject.GetComponent<SphereCollider>();
            if (pick != null) pick.enabled = !silhouette;
        }

        // The orbit ring is NOT a child of the body — it hangs off the unscaled system container so it
        // doesn't inherit the body's scale (see OrbitController) — so the subtree sweep above never
        // reaches it. It has to be concealed through its controller. The body flag there also gates the
        // owner and habitable rings, so a silhouette passes `fog`: a coloured ring round a black ball says
        // who lives there.
        var oc = b.visualObject.GetComponent<OrbitController>();
        if (oc != null)
            oc.SetConcealed(hidden || fog, fog || ReasonForOrbitLine(b) != HideReason.None);
    }

    /// The heaviest gas giants a system can roll (MassRules: 10-40 Earth masses in steps of five) are the
    /// worlds big enough to be picked out from outside the system — so they are the one thing an
    /// unexplored system shows besides its star.
    public const float SilhouetteGiantMass = 30f;

    /// Is this body drawn as a black silhouette (no orbit line, no name, not selectable) while its system
    /// is unexplored? Planets only: a moon is lost in its planet's glare, and a belt rock is a rock.
    public static bool FogSilhouette(CelestialBody b)
        => b != null && b.parentBody == null && b.type == CelestialBodyType.GasGiant
           && b.mass >= SilhouetteGiantMass;

    // ---- The system fog of war (2026-10-11) ----------------------------------------------------
    //
    // In the player's game, a system nobody has been to is drawn as its star and nothing else: no
    // worlds, no moons, no orbit lines, no belts, no fleets parked at its planets. It used to draw every
    // body as a black silhouette inside its full set of orbit rings, which hides the KIND of world and
    // gives away everything else — how many there are, where they orbit, which has moons.
    // (2026-12-09) One exception, asked for by name: a very large gas giant (FogSilhouette) is visible
    // from outside, so it stays as a black sphere — no orbit line, no name, no moons, not selectable.
    //
    // The camera is NOT gated any more (2026-12-09). It used to hold the zoom above system view over an
    // unexplored system and resist pans into its circle; now the player can zoom into any system and is
    // simply shown this fogged version of it. Discovery (SystemPresence.Known) is sticky and saved.
    //
    // It is a DERIVED concealment, not a stored HideReason, and that is deliberate. It has its own
    // authority (SystemPresence.Known, sticky once a ship crosses the detection threshold) and its own
    // way back (it simply stops being true), so writing it into `hideReason` would mean it was saved,
    // listed in the object panel, and cleared by the panel's "reveal everything" — none of which is
    // right for fog. It goes through the same ConcealBinding as every other reason, which is what keeps
    // nameplates, labels, the zoom fields and box-select honest without any of them knowing about it.
    //
    // IsHidden / ReasonFor deliberately DO NOT include it: FactionAI and the ancient clues ask those
    // about the world itself ("may a civilisation live here"), and the answer cannot depend on whether
    // the player happens to have looked yet. Fog is about what the PLAYER is shown.

    /// Is this system fogged out for the player right now? Never in Dev Mode, never the home system.
    public static bool Unexplored(StarSystemData sys)
        => sys != null && !GameMode.DevMode && !SystemPresence.Known(sys)
           && !DiplomacyManager.AllyRevealsSystem(sys);   // 2026-12-20: a sensor-sharing ally's territory is not fogged

    /// Is this body fogged out — i.e. in an unexplored system?
    public static bool Unexplored(CelestialBody b) => b != null && Unexplored(SystemOfBody(b));

    /// The unexplored system whose detection circle holds this point, or null. Where circles overlap, the
    /// one the point is deepest inside (relative to its radius) decides — so the edge of an explored
    /// system that happens to brush an unexplored neighbour's circle does not count as fogged.
    public static StarSystemData UnexploredSystemAt(Vector3 point)
    {
        if (GameMode.DevMode) return null;
        var best = SystemAt(point);
        return best != null && Unexplored(best) ? best : null;
    }

    /// The system whose detection circle holds this point (deepest inside, where circles overlap), or null
    /// for open space between systems.
    public static StarSystemData SystemAt(Vector3 point)
    {
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null) return null;

        StarSystemData best = null;
        float bestRatio = float.MaxValue;
        foreach (var sys in g.systems)
        {
            if (sys == null) continue;
            float r = SystemPresence.DetectionRadius(sys);
            if (r <= 0f) continue;
            Vector3 c = sys.pivot != null ? sys.pivot.position : sys.galaxyPosition;
            float dx = point.x - c.x, dz = point.z - c.z;
            float ratio = Mathf.Sqrt(dx * dx + dz * dz) / r;
            if (ratio <= 1f && ratio < bestRatio) { bestRatio = ratio; best = sys; }
        }
        return best;
    }

    /// Do the player's own ships see this point? The game's existing sensor rule, used as-is: the reach a
    /// squadron notices a hostile at (SquadronAI.SensorRange), or a probe's longer sensor radius
    /// (UnitInfo.visionRange), whichever is greater. A rival seen by the player's sensors is shown even
    /// inside a system the player has not entered — that is what sensors are for.
    public static bool PlayerSensorsSee(Vector3 point)
    {
        var um = UnitManager.Instance;
        if (um == null) return false;
        foreach (var p in um.Units)
        {
            if (p == null || p.IsDestroyed) continue;
            // The player's own ships, and — while a sensor-sharing / alliance deal holds — a sharing
            // ally's ships too, so "you see what they can see" (DiplomacyManager, 2026-12-20). The
            // AnyVisionShared gate keeps this at one bool check in the common case of no such deal.
            bool mine = p.owner == FactionManager.Player;
            if (!mine && !(DiplomacyManager.AnyVisionShared && DiplomacyManager.IsVisionPartner(p.owner))) continue;
            var info = p.Info;
            // x the Sensors techs and the Deep Space Array (2026-12-08 outline §6: sensors push back the fog).
            float range = Mathf.Max(SquadronAI.SensorRange, Mathf.Max(info != null ? info.visionRange : 0, p.SensorRange)) * FogTint.SensorRangeMult;
            if ((um.UnitPos(p) - point).sqrMagnitude <= range * range) return true;
        }
        return false;
    }

    /// Is something at this point hidden by the system fog — inside an unexplored system's detection
    /// circle and outside the player's sensors? For things that move through open space: rival ships,
    /// comets.
    public static bool FoggedAt(Vector3 point)
        => !GameMode.DevMode && UnexploredSystemAt(point) != null && !PlayerSensorsSee(point);

    /// Is this ship drawn for the player right now — the question every EFFECT a ship makes has to ask
    /// (its shots, muzzle flashes, the impacts on it, its death). Answered from what is actually on
    /// screen when the ship has a visual, so an effect can never disagree with the hull it belongs to;
    /// from the rules (any concealment reason, or the system fog) when it has none. A null ship — a
    /// round whose shooter has since died — counts as shown.
    public static bool ShownToPlayer(Unit u)
    {
        if (u == null) return true;
        var t = UnitVisuals.TransformOf(u);
        if (t != null)
        {
            var bind = t.GetComponent<ConcealBinding>();
            return bind == null || !bind.Concealed;
        }
        return !IsHidden(u) && !FoggedForPlayer(u);
    }

    /// Is this ship hidden from the player by the system fog?
    ///   * the player's own ships: never (they are the thing that explores);
    ///   * docked at a world: goes with that world, so never left floating over a hidden planet;
    ///   * in open space (in transit or parked): FoggedAt its position.
    public static bool FoggedForPlayer(Unit u)
    {
        if (u == null || GameMode.DevMode || u.owner == FactionManager.Player) return false;
        if (u.location != null && Unexplored(u.location)) return true;
        var um = UnitManager.Instance;
        if (um == null) return false;
        if (u.location == null && FoggedAt(um.UnitPos(u))) return true;
        // EXPLORED but out of sight (2026-12-09 outline §6): a foreign ship is only drawn while the
        // player's sensors cover it, or while it sits in a system where the player holds a world. Where it
        // was last seen, FogGhosts leaves a frozen marker until sensors come back.
        return !SensedNow(u);
    }

    /// Does the player see this ship right now — inside sensor reach, or in a system they hold a world in?
    public static bool SensedNow(Unit u)
    {
        var um = UnitManager.Instance;
        if (u == null || um == null) return false;
        if (u.owner == FactionManager.Player) return true;
        if (PlayerSensorsSee(um.UnitPos(u))) return true;
        // Docked: the world's system. In open space: the system whose space it is flying through — so a
        // hull crossing your home system is seen, matching the untinted fog there (FogTint), instead of
        // staying invisible until one of your ships happened to be near it.
        var sys = u.location != null ? SystemOfBody(u.location) : SystemAt(um.UnitPos(u));
        if (sys != null)
            foreach (var b in sys.AllBodies())
                if (b != null && b.owner == FactionManager.Player) return true;
        return false;
    }

    /// Is this point under the player's eyes right now — inside sensor reach, or in the space of a system
    /// where the player holds a world? The same rule SensedNow applies to ships, for things that are not
    /// ships (debris fields).
    public static bool SensedAt(Vector3 point)
    {
        if (PlayerSensorsSee(point)) return true;
        var sys = SystemAt(point);
        if (sys != null)
            foreach (var b in sys.AllBodies())
                if (b != null && b.owner == FactionManager.Player) return true;
        return false;
    }

    /// The body's system: the back-reference when the generator set one, else the indexed lookup.
    static StarSystemData SystemOfBody(CelestialBody b)
    {
        if (b == null) return null;
        if (b.system != null) return b.system;
        if (b.parentBody != null && b.parentBody.system != null) return b.parentBody.system;
        return SystemPresence.SystemOf(b);
    }

    public static void Apply(StarData s, StarSystemData sys)
    {
        if (s == null) return;
        ConcealBinding.Set(s.visualObject, ReasonFor(s, sys) != HideReason.None);
    }

    // Which system a star belongs to. Stars carry no back-reference (unlike bodies, which have
    // CelestialBody.system), and adding one would mean threading it through every generation path — so
    // for the handful of calls that need it, a scan of at most twelve systems is the cheaper answer.
    static StarSystemData SystemOf(StarData s)
    {
        var g = SystemContext.Galaxy;
        if (g == null || s == null) return null;
        foreach (var sys in g.systems)
        {
            if (sys.combinedStar == s) return sys;
            foreach (var member in sys.stars) if (member == s) return sys;
        }
        return null;
    }

    // Every public mutator ends here, which makes it the one place the fleet can be re-checked without
    // each of them having to remember to.
    static void Changed()
    {
        ApplyUnits();
        OnChanged?.Invoke();
    }
}

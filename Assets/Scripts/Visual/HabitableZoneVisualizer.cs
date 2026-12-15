using System.Collections.Generic;
using UnityEngine;

// Draws the star's Goldilocks (habitable) zone as a green band and, while shown, puts a green ring
// around every body that sits inside it. Toggled from the star info panel / "Show Habitable Zone".
//
// AND THE VIEWING RACE'S OWN BAND (2026-12-15), in the race's colour, for the star(s) actually there.
// The green band is where liquid water can exist; the race's band is where its people are comfortable
// (Habitability.GetZone), and for a Pyrothian or a Cryithn the two are nowhere near each other — the
// furnace band hugs the star, the Cryithn band sits out past the frost line. Showing only the green
// told a Cryithn player to look in exactly the wrong place. Around an O or B giant, which has no
// liquid-water zone, the race's band is all that is drawn.
public class HabitableZoneVisualizer : MonoBehaviour
{
    StarData star;
    Transform starTransform;
    List<CelestialBody> bodies;
    readonly List<LineRenderer> rings = new List<LineRenderer>();
    bool visible;

    const int Segments = 128;
    const int BandRings = 7; // faint concentric rings that read as a filled green band

    public bool IsVisible => visible;
    public bool HasZone => star != null && (star.hasHabitableZone || SpeciesBand(out _, out _));

    /// The viewing race's band around this star, if it has one (a black hole gives none).
    bool SpeciesBand(out float inner, out float outer)
    {
        inner = outer = 0f;
        return star != null && SpeciesManager.Current != null &&
               Habitability.GetZone(star, SpeciesManager.Current, out inner, out outer);
    }

    /// Draw the CURRENT SPECIES' band instead of the star's liquid-water band (2026-10-09). On only while a
    /// new game's starting world is being chosen — "bring the player to the starting solar system with
    /// the species specific habitable zone turned on" — because that is the one moment the question is
    /// "where could MY people live". Everywhere else the band stays a fact about the star.
    bool speciesMode;
    public bool SpeciesMode => speciesMode;

    public void SetSpeciesMode(bool on)
    {
        if (speciesMode == on) return;
        speciesMode = on;
        Rebuild(visible);
    }

    bool InBand(CelestialBody b)
    {
        // Choosing a starting world: the rings mark exactly the worlds on offer, nothing else.
        if (speciesMode && HomeworldOnboarding.Options.Count > 0)
            return HomeworldOnboarding.IsOption(b);
        // A moon shares its planet's distance from the star, so the band alone would ring every moon of
        // an in-zone world. Only one that could actually be settled gets a ring.
        if (b.parentBody != null && b.habitability < Colony.FoundThreshold) return false;
        // In either band drawn — the green one or the race's own (2026-12-15) — so a ring always sits
        // inside a band on screen, and a Cryithn sees its cold worlds ringed.
        bool inSpecies = SpeciesManager.Current != null && Habitability.InZone(star, SpeciesManager.Current, b.distanceFromStar);
        if (speciesMode) return inSpecies;
        return inSpecies || (star.hasHabitableZone && StarDatabase.InZone(star, b.distanceFromStar));
    }

    public void Build(StarData starData, Transform starT, List<CelestialBody> systemBodies)
    {
        star = starData;
        starTransform = starT;
        bodies = systemBodies;
        Rebuild(false);
    }

    // Rebuild the band, preserving visibility.
    public void Refresh() => Rebuild(visible);

    // Point the zone at a different system (e.g. when the player clicks another star).
    public void Retarget(StarData starData, Transform starT, List<CelestialBody> systemBodies)
    {
        // The SAME star again (clicking the sun you are already looking at) keeps the band as it is —
        // it used to switch it off, which hid the species zone mid-way through choosing a homeworld.
        bool same = starData == star;
        bool keep = same && visible;
        // speciesMode is left alone: the opening switches it off itself once a world is chosen.
        star = starData;
        starTransform = starT;
        bodies = systemBodies;
        Rebuild(keep);
    }

    void Rebuild(bool keepVisible)
    {
        ClearRings();
        if (star == null) return;
        // THE STAR'S OWN LIQUID-WATER BAND in green — a fact about the star, the same for every race. It
        // used to draw Habitability.GetZone in its place, so switching species moved the green band.
        bool hasSpecies = SpeciesBand(out float sIn, out float sOut);
        if (!speciesMode && star.hasHabitableZone)
            DrawBand(star.hzInner, star.hzOuter, Green, edgesOnly: false);
        // THE VIEWING RACE'S BAND in its own colour (2026-12-15). While a starting world is chosen it is
        // the only band, drawn filled (the one question then is "where could MY people live"); in play it
        // is drawn as two bright edges over the green, so where they overlap both read.
        if (hasSpecies)
        {
            Color c = SpeciesManager.Current.color;
            if (c.r + c.g + c.b < 0.3f) c = new Color(1f, 0.82f, 0.3f);   // an unset colour: amber, not black
            DrawBand(sIn, sOut, c, edgesOnly: !speciesMode && star.hasHabitableZone);
        }
        SetVisible(keepVisible);
    }

    static readonly Color Green = new Color(0.2f, 1f, 0.35f);

    void DrawBand(float inner, float outer, Color color, bool edgesOnly)
    {
        for (int i = 0; i < BandRings; i++)
        {
            bool edge = (i == 0 || i == BandRings - 1);
            if (edgesOnly && !edge) continue;
            float t = BandRings == 1 ? 0.5f : i / (float)(BandRings - 1);
            float radius = Mathf.Lerp(inner, outer, t);
            rings.Add(MakeRing(radius, color, edge ? 0.9f : 0.28f, edge ? 0.14f : 0.07f));
        }
    }

    LineRenderer MakeRing(float radius, Color color, float alpha, float width)
    {
        var go = new GameObject("HZ_Ring");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.zero;
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.positionCount = Segments;
        lr.material = new Material(Shader.Find("Sprites/Default"));
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        Color tint = new Color(color.r, color.g, color.b, alpha);
        lr.startColor = lr.endColor = tint;
        lr.startWidth = lr.endWidth = width;
        // Held at a minimum on-screen width, like the orbit rings, so the band doesn't break up into a
        // gappy hairline when zoomed out.
        OrbitController.HoldScreenWidth(lr, width, width >= 0.1f ? 0.0018f : 0.0012f);
        for (int i = 0; i < Segments; i++)
        {
            float a = i * Mathf.PI * 2f / Segments;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
        }
        return lr;
    }

    public void Toggle() => SetVisible(!visible);

    public void SetVisible(bool state)
    {
        visible = state && HasZone;
        foreach (var r in rings) if (r != null) r.enabled = visible;

        if (bodies != null)
        {
            foreach (var b in Flatten(bodies))
            {
                if (b.visualObject == null) continue;
                var oc = b.visualObject.GetComponent<OrbitController>();
                // Ringed when it orbits inside the band drawn — the same physical band, so a ring is never
                // drawn round a world sitting outside the green.
                if (oc != null) oc.SetHabitableHighlight(visible && InBand(b));
            }
        }
    }

    static IEnumerable<CelestialBody> Flatten(List<CelestialBody> list)
    {
        foreach (var b in list)
        {
            yield return b;
            foreach (var m in b.moons) yield return m;
        }
    }

    void LateUpdate()
    {
        // Keep the band centred on the star (it sits at the system origin, but stay robust).
        if (starTransform != null) transform.position = starTransform.position;
    }

    void ClearRings()
    {
        foreach (var r in rings) if (r != null) Destroy(r.gameObject);
        rings.Clear();
    }
}

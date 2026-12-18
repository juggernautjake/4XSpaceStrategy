using UnityEngine;

// ============================================================================================
// AN UNIDENTIFIED WORLD: A BLACK SPHERE WHERE A PLANET WILL BE
//
// Something is in that orbit and nobody has been close enough to say what. The body still orbits,
// still casts its shadow, still takes a click — it simply has no face yet.
//
// ---- IT USED TO LIGHTEN AS THE SURVEY RAN, AND THAT WAS THE WRONG DIAL ----------------------
// The silhouette was driven by explorationProgress: dark at 0, grey at 50%, the real textured world at
// 100%. That tied "can I see what kind of world this is" to "have I mapped its surface", and those are
// not the same question. A fleet parked in orbit around a banded gas giant, close enough to read its
// atmosphere from the bridge window, would still be shown an anonymous grey ball because nobody had
// finished charting its coastlines.
//
// So the trigger is PRESENCE now (see SystemPresence): the moment the player has anything in the
// system, every world in it is drawn as itself. What a survey buys is what a survey should buy — the
// surface map, the habitability, and then the indexes — none of which is the planet's face.
//
// And the silhouette no longer greys by degrees, because there are no degrees any more: either you are
// in the system and can see the thing, or you are not and cannot. A dial with two positions should
// look like a switch.
// ============================================================================================
public class BodyFog : MonoBehaviour
{
    CelestialBody body;
    Renderer rend;
    bool revealed;

    /// How often to re-ask whether this body is visible yet. Presence changes when a ship ARRIVES,
    /// which is an event this component does not see, so it polls — but at four times a second rather
    /// than every frame, because the answer walks the system's body list to find out.
    const float PollSeconds = 0.25f;
    float nextPoll;

    // ---- STAGGERED, AND NO MORE THAN A COUPLE OF REVEALS A FRAME (2026-12-14) ----------------
    // Every body used to start at nextPoll = 0, so every fogged world in the galaxy polled in the SAME
    // frame, four times a second — a periodic lump instead of an even trickle. The first poll is now a
    // random point inside the first period, which spreads them across it for good (each then steps by
    // PollSeconds from its own offset).
    //
    // And a reveal is not cheap: PlanetAppearance.Apply builds the world's texture and atmosphere. A
    // fleet arriving in a crowded system revealed every body in it in one frame; a load or a Dev reveal
    // could do the whole galaxy at once. So at most MaxRevealsPerFrame go through in any one frame
    // (counted across all instances); the rest stay fogged and try again next frame — a few frames
    // later, not a quarter-second later, since they already know the answer.
    const int MaxRevealsPerFrame = 2;
    static int revealFrame = -1;
    static int revealsThisFrame;

    /// One section for every instance: the interesting number is what all the fog costs together.
    static readonly PerfSection PerfUpdate = PerfProbe.Section("BodyFog.Update");

    public void Init(CelestialBody b)
    {
        body = b;
        rend = GetComponent<Renderer>();
        nextPoll = Random.Range(0f, PollSeconds);
        ApplyFog();
    }

    /// The name of the unidentified world's rim shell. PlanetAppearance.Apply removes it by this name.
    public const string RimName = "FogRim";

    // THE UNIDENTIFIED LOOK (2026-12-14). A near-black ball read as a hole, or as a rendering fault, at
    // system zoom. It now wears a thin, cool, faint limb (the same rim shader the real atmospheres use,
    // PlanetAppearance.NewRimMaterial): "something is there, catching the light". One colour for every
    // unidentified world, so it says nothing about what kind of world it is. Lit on the star side when
    // the body is in a system, so the silhouette keeps a terminator.
    static readonly Color RimColor = new Color(0.46f, 0.62f, 0.86f, 1f);

    /// Strip a sphere down to an unidentified silhouette.
    ///
    /// STATIC AND SHARED, because there are two places a world is drawn: out in the system, and on the
    /// Inspector's globe. The globe used to apply the real appearance unconditionally, so a world the
    /// player had never been near sat there in the Overview tab wearing its true surface while every
    /// readout beside it said "Unknown" — the panel contradicting itself, and giving away exactly what
    /// the fog exists to withhold. One definition of "featureless" means they cannot disagree.
    public static void PaintSilhouette(GameObject go) => PaintSilhouette(go, null, true);

    /// `body` (optional) aims the rim's lit side at its star; `rim` false for belt rocks, which are too
    /// small and too many for a shell each.
    public static void PaintSilhouette(GameObject go, CelestialBody body, bool rim)
    {
        if (go == null) return;
        var rend = go.GetComponent<Renderer>();
        if (rend == null) return;

        var m = rend.material;
        m.mainTexture = null;
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
        if (m.IsKeywordEnabled("_EMISSION")) m.DisableKeyword("_EMISSION");

        // Not pure black. A body at 0,0,0 disappears into space entirely and the orbit reads as empty;
        // a hair above it keeps the sphere's silhouette against the background and its terminator against
        // the star, which is what says "there is something there" without saying anything else.
        Color c = new Color(0.055f, 0.06f, 0.075f);
        m.color = c;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);

        var atm = go.transform.Find("Atmosphere");
        if (atm != null) atm.gameObject.SetActive(false);
        // The cloud shell is the world's own weather — as much a giveaway as its air (2026-12-14).
        var clouds = go.transform.Find("Clouds");
        if (clouds != null) clouds.gameObject.SetActive(false);

        if (rim && go.transform.Find(RimName) == null)
        {
            var mat = PlanetAppearance.NewRimMaterial(RimColor, 2.6f, 0.55f, 0f);
            if (mat != null)
            {
                var shell = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                shell.name = RimName;
                var col = shell.GetComponent<Collider>();
                if (col != null) Object.Destroy(col);
                shell.transform.SetParent(go.transform, false);
                shell.transform.localScale = Vector3.one * 1.05f;
                var mr = shell.GetComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                if (body != null) PlanetAppearance.SetRimSun(mat, body, shell.transform);

                // Born enabled. If the body is already concealed, re-sweep so the binding owns (and
                // later restores) the new renderer instead of it glowing round a hidden world.
                var bind = go.GetComponent<ConcealBinding>();
                if (bind != null && bind.Concealed) ConcealBinding.Set(go, true);
            }
        }
    }

    void ApplyFog()
        => PaintSilhouette(gameObject, body,
                           body == null || (body.type != CelestialBodyType.Asteroid && body.beltId == 0));

    // ---- A FACE LEFT FOR LATER (2026-12-18, docs/performance-2026-12-18.md) ----------------------
    // A load used to build the face (PlanetAppearance.Apply: textures, atmosphere, clouds) of every
    // revealed world in the galaxy before its first frame, though only the focused system is on screen.
    // SystemVisualizer now leaves the others wearing this silhouette with DeferFace set, and they put
    // their real face on the first time they are at least FacePx across on screen — at that size a
    // silhouette and a face are the same dot — through the same per-frame reveal budget as above. Their
    // system's objects are switched off at galaxy zoom, so a world nobody visits never pays for one.
    // Anything that needs the globe of such a world before then asks EnsureFace (GlobeSurface.Of does).
    bool deferFace;
    bool presence;

    /// Below this many pixels across, a world whose face was deferred keeps its silhouette.
    public const float FacePx = 0.5f;

    /// Leave this revealed world's face until it is seen (SystemVisualizer, at load and rebuild).
    public void DeferFace() { deferFace = true; presence = true; }

    /// The world's real face now, if it is only waiting to be seen. True if it was built.
    public static bool EnsureFace(CelestialBody b)
    {
        if (b == null || b.visualObject == null) return false;
        if (!b.visualObject.TryGetComponent<BodyFog>(out var f) || !f.deferFace || f.revealed) return false;
        if (!SystemPresence.Revealed(b)) return false;
        f.Reveal();
        return true;
    }

    void Reveal()
    {
        revealed = true;
        PlanetAppearance.Apply(body, gameObject);   // full reveal (texture + atmosphere)
        Destroy(this);
    }

    bool TakeRevealSlot()
    {
        if (revealFrame != Time.frameCount) { revealFrame = Time.frameCount; revealsThisFrame = 0; }
        if (revealsThisFrame >= MaxRevealsPerFrame) return false;
        revealsThisFrame++;
        return true;
    }

    void Update()
    {
        if (revealed || body == null) return;

        if (deferFace)
        {
            // Presence is re-asked on the usual poll; being seen is checked every frame (cheap), so the
            // face goes on as the world comes into view rather than up to a quarter-second later.
            nextPoll -= Time.unscaledDeltaTime;
            if (nextPoll <= 0f)
            {
                nextPoll = PollSeconds;
                using (PerfUpdate.Measure()) presence = SystemPresence.Revealed(body);
            }
            if (!presence) return;
            if (LodBand.ScreenPixels(transform.position, transform.lossyScale.x * 0.5f) < FacePx) return;
            if (!TakeRevealSlot()) return;
            Reveal();
            return;
        }

        nextPoll -= Time.unscaledDeltaTime;
        if (nextPoll > 0f) return;
        using var perf = PerfUpdate.Measure();

        if (!SystemPresence.Revealed(body)) { nextPoll = PollSeconds; return; }

        // Over this frame's reveal budget: leave nextPoll at or below zero so the very next frame asks again.
        if (!TakeRevealSlot()) return;
        Reveal();
    }
}

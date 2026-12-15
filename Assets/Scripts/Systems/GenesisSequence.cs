using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// THE GENESIS SEQUENCE — the home system forming, from 0% to 100% (rebuilt 2026-12-13)
//
// What the player watches, in order, on the REAL camera looking at the REAL objects:
//
//   1  The home star appears as a speck and grows to its size, brightening as it grows. It is on
//      screen from the first frame of the load, because the home cluster is rolled before any world.
//   2  The camera eases back to frame the whole home system.
//   3  The planets appear one at a time, MOST MASSIVE FIRST, each growing from nothing to its size.
//   4  Every moon and every asteroid appears at once.
//   5  The orbit lines draw in, and the bar reaches 100%.
//   6  "Choose your homeworld", the rest of the galaxy appears, and the player chooses a cradle.
//
// THE BAR IS THE SEQUENCE. The old loading screen showed nothing until 63%, then spent its second
// half filming one planet's terrain morph — the part that froze. Now each beat owns a stretch of the
// bar, and the bar position IS the sequence's position.
//
// THE REST OF THE GALAXY IS BEING GENERATED UNDERNEATH, a slice per frame (GameManager). The sequence
// can never run ahead of that work: GameManager hands Tick a CAP, the furthest the bar may go given how
// much of the galaxy exists, and a beat waits at its start until the cap lets it through. On a small
// galaxy the cap is never the limit and the sequence plays at its natural pace; on a big one the planets
// arrive as the galaxy fills in behind them. Either way the bar never freezes on a number: something on
// screen is always either growing or about to.
//
// TIME IS PAUSED THROUGHOUT. Every clock here is unscaled. The world does not run until the player has
// chosen a cradle (HomeworldOnboarding.Claim starts it).
//
// Stateful but not a coroutine: GameManager pumps generation on its own stack and calls Tick once per
// frame, which keeps "how far may the bar go" and "how far has the bar gone" in one place.
// ============================================================================================
public class GenesisSequence : MonoBehaviour
{
    public static GenesisSequence Instance;

    /// Kept as the one knob LoadingScreen's title timings scale with.
    public const float Pace = 1.25f;

    // ---- Where each beat ends on the bar ------------------------------------------------------------
    public const float StarEnd = 0.18f;      // the star has formed
    public const float PlanetsEnd = 0.72f;   // every planet is there
    public const float SmallEnd = 0.88f;     // moons and asteroids; the orbit lines take it to 1

    // ---- How long each beat takes when nothing is holding it back (unscaled seconds) ---------------
    const float StarGrow = 3.6f * Pace;
    const float SystemPullBack = 3.0f * Pace;
    const float PlanetGrow = 1.1f * Pace;
    const float PlanetGap = 0.7f * Pace;     // between one planet starting and the next
    const float SmallGrow = 1.4f * Pace;
    const float OrbitFade = 2.0f * Pace;

    // A star starts as a speck, not as nothing: a sphere at scale zero is invisible, and the beat is
    // "a small sphere appears and grows".
    const float SpeckFraction = 0.04f;

    // How much of the screen the grown star fills before the camera pulls back to the whole system.
    const float StarScreenFraction = 0.22f;
    // How much of the screen the whole system fills, under the bar.
    const float SystemScreenFraction = 0.80f;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("GenesisSequence");
        Instance = go.AddComponent<GenesisSequence>();
    }

    void Awake() { Instance = this; }

    /// True for the whole load. The player has no control and nothing should act on input.
    public static bool Running { get; private set; }

    // ---- Skip -------------------------------------------------------------------------------------
    //
    // Skipping collapses every beat to an instant, but it cannot skip the work: the galaxy has to exist
    // before anybody can be handed it. So a skip makes the bar follow the generation cap exactly, and
    // the load ends the moment the galaxy is done.
    static bool skipRequested;
    public static bool SkipRequested => skipRequested;
    public static void RequestSkip() => skipRequested = true;
    /// Cleared when a new galaxy starts generating. See GameManager.GenerateGalaxyAsync.
    public static void ClearSkip() => skipRequested = false;

    void Update()
    {
        // Esc is the keyboard half of the Skip button. EscapeMenu refuses to open while generating.
        if (!Input.GetKeyDown(KeyCode.Escape)) return;
        if (Running || (GameManager.Instance != null && GameManager.Instance.IsGenerating)) RequestSkip();
    }

    // ============================================================================================
    // STATE
    // ============================================================================================

    class Growth
    {
        public Transform t;
        public Vector3 full;
        public float clock, seconds;
        public bool Done => clock >= seconds;
    }

    // The star.
    GameObject starRoot;          // the forming star's pivot (SystemVisualizer.CreateFormingStar)
    Transform starBody;
    Vector3 starFull;
    Light starLight; float starLightFull;
    Material starMat; Color starEmission;
    Material coronaMat; Color coronaColor;
    float starClock;

    // The system, once it exists.
    StarSystemData system;
    readonly List<CelestialBody> planets = new List<CelestialBody>();   // most massive first
    readonly List<CelestialBody> smalls = new List<CelestialBody>();    // moons and belt rocks
    readonly List<Growth> growing = new List<Growth>();
    int planetsStarted;
    bool smallsStarted, orbitsStarted, pulledBack;
    float orbitAlpha;

    // The sequence's own position in seconds along the timeline below, and the bar it maps to.
    float clock;
    public float Bar { get; private set; }

    // ---- The film's matter and light (2026-12-14) ---------------------------------------------------
    // Dust, ignition flash, protoplanetary disc and accretion glows (Visual/GenesisFx). Created in
    // BeginStar, destroyed in Abort, and told about every beat below. Purely visual: nothing in the
    // timeline, the bar or the generation cap reads it, so a missing one changes nothing but the look.
    GenesisFx fx;
    bool ignited;
    public string Caption { get; private set; } = "";

    // ---- The timeline ------------------------------------------------------------------------------
    float TStar => StarGrow;
    float TPlanets => TStar + (planets.Count > 0 ? (planets.Count - 1) * PlanetGap + PlanetGrow : 0.5f);
    float TSmall => TPlanets + (smalls.Count > 0 ? SmallGrow : 0.5f);
    float TEnd => TSmall + OrbitFade;

    /// The bar for a point on the timeline. Piecewise linear: each beat owns its own stretch of bar.
    float BarAt(float c)
    {
        if (c <= TStar) return StarEnd * Mathf.Clamp01(c / TStar);
        if (system == null) return StarEnd;
        if (c <= TPlanets) return Mathf.Lerp(StarEnd, PlanetsEnd, (c - TStar) / Mathf.Max(0.01f, TPlanets - TStar));
        if (c <= TSmall) return Mathf.Lerp(PlanetsEnd, SmallEnd, (c - TPlanets) / Mathf.Max(0.01f, TSmall - TPlanets));
        return Mathf.Lerp(SmallEnd, 1f, Mathf.Clamp01((c - TSmall) / Mathf.Max(0.01f, TEnd - TSmall)));
    }

    /// The furthest point on the timeline whose bar is within `cap`. The inverse of BarAt.
    float ClockAt(float cap)
    {
        if (cap >= 1f) return TEnd;
        if (cap <= StarEnd || system == null) return TStar * Mathf.Clamp01(cap / StarEnd);
        if (cap <= PlanetsEnd) return TStar + (TPlanets - TStar) * (cap - StarEnd) / (PlanetsEnd - StarEnd);
        if (cap <= SmallEnd) return TPlanets + (TSmall - TPlanets) * (cap - PlanetsEnd) / (SmallEnd - PlanetsEnd);
        return TSmall + (TEnd - TSmall) * (cap - SmallEnd) / (1f - SmallEnd);
    }

    /// Every beat has happened and every growth has finished.
    // Not `orbitAlpha >= 1f`: a fade that lands on 0.99999994 would hold the load forever.
    public bool Done => system != null && clock >= TEnd && growing.Count == 0 && orbitAlpha >= 0.999f;

    /// The star's growth has finished — GameManager waits for this before swapping in the real system,
    /// so the swap is never a jump in size.
    public bool StarFormed => starRoot == null || starClock >= StarGrow || skipRequested;

    // ============================================================================================
    // DRIVING IT
    // ============================================================================================

    /// Beat 1. `root` is the forming star from SystemVisualizer.CreateFormingStar; the camera is taken
    /// here and held until Finish.
    public void BeginStar(GameObject root, StarData star)
    {
        ResetState();
        Running = true;

        starRoot = root;
        Caption = string.IsNullOrEmpty(star?.name) ? "A stellar nursery stirs" : $"A cloud collapses into {star.name}";

        // The load's own music: a swelling nebula bed that follows the beats below (2026-12-14).
        MusicDirector.SetContext(MusicContext.Genesis);
        MusicDirector.GenesisCue(GenesisMusicBeat.Nebula);
        if (root == null) return;

        // The visual is the pivot's first child ("Star"), with its light and corona beneath it.
        starBody = root.transform.childCount > 0 ? root.transform.GetChild(0) : root.transform;
        starFull = starBody.localScale;

        var rend = starBody.GetComponent<Renderer>();
        if (rend != null)
        {
            starMat = rend.material;
            starEmission = starMat.HasProperty("_EmissionColor") ? starMat.GetColor("_EmissionColor") : Color.black;
        }
        starLight = starBody.GetComponentInChildren<Light>();
        if (starLight != null) starLightFull = starLight.intensity;
        var corona = starBody.Find("Corona");
        var cr = corona != null ? corona.GetComponent<Renderer>() : null;
        if (cr != null) { coronaMat = cr.material; coronaColor = coronaMat.color; }

        ApplyStar(0f);

        var cam = GenesisCamera.Instance;
        if (cam != null)
        {
            cam.Begin();
            // Framed for the size the star WILL be, so it grows into the shot instead of the camera
            // backing away from it.
            float r = Mathf.Max(0.05f, starFull.x * 0.5f * root.transform.lossyScale.x);
            cam.FrameRadius(root.transform, r, StarScreenFraction, 0.5f);
            // A slow push in while the cloud collapses, so the opening shot is never a still.
            cam.Drift(StarGrow);
        }

        // THE NEBULA (2026-12-14). Sized to the shot: the star will fill StarScreenFraction of the
        // viewport height, so the frame's half-height at the star is about r / StarScreenFraction and a
        // cloud a little wider than that fills the screen. Seeded per load from the clock and the star's
        // name — never from UnityEngine.Random, which generation is drawing from on these same frames.
        {
            float r = Mathf.Max(0.05f, starFull.x * 0.5f * root.transform.lossyScale.x);
            int seed = System.Environment.TickCount ^ (star?.name != null ? star.name.GetHashCode() : 0x5f3759df);
            fx = GenesisFx.Begin(root.transform.position, star != null ? star.color : Color.white,
                                 r, r / StarScreenFraction * 1.2f, seed);
        }
    }

    /// The star is replaced by the real home system (rendered by SystemVisualizer, its worlds concealed
    /// by GenesisReveal.ConcealHomeWorlds). Lines up every beat that follows.
    public void SetSystem(StarSystemData home)
    {
        system = home;
        starRoot = null; starBody = null; starMat = null; coronaMat = null; starLight = null;
        planets.Clear(); smalls.Clear();
        if (home == null) return;
        // No forming star (an unusual scene): the ignition beat still happens, at the swap.
        IgniteOnce(skipRequested);

        foreach (var b in home.bodies)
        {
            if (b == null || b.visualObject == null) continue;
            if (b.beltId != 0) smalls.Add(b); else planets.Add(b);
            if (b.moons != null)
                foreach (var m in b.moons) if (m != null && m.visualObject != null) smalls.Add(m);
        }
        planets.Sort((a, b) => b.mass.CompareTo(a.mass));

        // The ignition ring spreads into a protoplanetary disc across the whole system, laned where the
        // worlds will form. Skipped outright on a skip — there is nothing to watch.
        if (skipRequested) KillFx();
        else if (fx != null && home.pivot != null) fx.SetSystem(home.pivot.position, SystemRadius(), planets);
    }

    /// Advance one frame. `cap` is the furthest the bar may go given the galaxy generated so far.
    /// Returns the bar.
    public float Tick(float dt, float cap)
    {
        GenesisCamera.Instance?.KeepAlive();
        bool skip = skipRequested;

        // The star grows on its own clock: once it has started, it finishes, whatever generation is
        // doing. It is the one thing on screen while the home system is being generated.
        if (starRoot != null && starClock < StarGrow)
        {
            starClock = skip ? StarGrow : starClock + dt;
            ApplyStar(Mathf.Clamp01(starClock / StarGrow));
            fx?.SetStarProgress(starClock / StarGrow);
            // IGNITION: the moment the star reaches its size, a flash over the swap to the real one.
            if (starClock >= StarGrow) IgniteOnce(skip);
        }
        if (skip && fx != null) KillFx();

        float limit = ClockAt(Mathf.Clamp01(cap));
        clock = skip ? limit : Mathf.Min(clock + dt, limit);
        // Never backwards: a beat that has fired stays fired, and the bar does not shrink if a cap is
        // recomputed a hair lower.
        Bar = Mathf.Max(Bar, BarAt(clock));

        if (system != null)
        {
            if (!pulledBack && clock >= TStar)
            {
                pulledBack = true;
                PullBack(skip ? 0.01f : SystemPullBack);
            }

            while (planetsStarted < planets.Count && clock >= TStar + planetsStarted * PlanetGap)
            {
                var p = planets[planetsStarted++];
                // The clump first: it reads the world's full size, which Grow is about to shrink.
                fx?.PlanetStarted(p, PlanetGrow);
                Grow(p, skip ? 0f : PlanetGrow);
                if (!skip) MusicDirector.GenesisCue(GenesisMusicBeat.PlanetFormed);
                Caption = $"{p.name} accretes from the disc";
            }

            if (!smallsStarted && planetsStarted >= planets.Count && clock >= TPlanets)
            {
                smallsStarted = true;
                fx?.SmallsStarted(smalls);
                foreach (var s in smalls) Grow(s, skip ? 0f : SmallGrow);
                if (!skip) MusicDirector.GenesisCue(GenesisMusicBeat.SmallBodies);
                Caption = smalls.Count > 0 ? "Moons and asteroids gather" : "The last of the dust clears";
            }

            if (!orbitsStarted && smallsStarted && clock >= TSmall)
            {
                orbitsStarted = true;
                Caption = "The orbits settle";
            }
            if (orbitsStarted)
            {
                orbitAlpha = skip ? 1f : Mathf.Clamp01((clock - TSmall) / Mathf.Max(0.01f, TEnd - TSmall));
                // Eased so the lines arrive softly rather than at a constant rate.
                OrbitController.SetRevealAlpha(1f - (1f - orbitAlpha) * (1f - orbitAlpha));
            }
        }

        for (int i = growing.Count - 1; i >= 0; i--)
        {
            var g = growing[i];
            if (g.t == null) { growing.RemoveAt(i); continue; }
            g.clock = skip ? g.seconds : g.clock + dt;
            float k = g.seconds > 0f ? Mathf.Clamp01(g.clock / g.seconds) : 1f;
            // Ease out with a whisper of overshoot, so a world "lands" at its size rather than stopping.
            float e = 1f + 2.2f * Mathf.Pow(k - 1f, 3f) + 1.2f * Mathf.Pow(k - 1f, 2f);
            g.t.localScale = g.full * Mathf.Max(SpeckFraction, k >= 1f ? 1f : e);
            if (g.Done) { g.t.localScale = g.full; growing.RemoveAt(i); }
        }

        return Bar;
    }

    /// The load is complete: titles, the galaxy arrives, the camera goes back to the player's rig.
    /// GameManager calls this after Done and after the last of the galaxy's work.
    public System.Collections.IEnumerator Finish(StarSystemData home)
    {
        if (!skipRequested)
        {
            // THE REVEAL (2026-12-14): the dust fades, the music resolves, and the camera eases back a
            // little further while the title card names the system — so the galaxy arriving round it
            // has somewhere to arrive into.
            fx?.FadeOut();
            MusicDirector.GenesisCue(GenesisMusicBeat.Reveal);
            if (system?.pivot != null)
                GenesisCamera.Instance?.EaseToRadius(system.pivot, SystemRadius() * 1.05f * RevealPullBack,
                                                     SystemScreenFraction, 0.5f, LoadingScreen.WelcomeTotal);
            LoadingScreen.Instance?.ShowGenesisTitles(home != null ? home.name : null);
            // The rest of the galaxy arrives under the titles.
            GenesisReveal.Finish();
            for (float e = 0f; e < LoadingScreen.WelcomeTotal; e += Time.unscaledDeltaTime)
            {
                GenesisCamera.Instance?.KeepAlive();
                yield return null;
            }
        }
        Abort();
    }

    /// End wherever it is and hand over a finished, visible galaxy. Idempotent. Leaves time PAUSED — the
    /// player has not chosen a world yet, and HomeworldOnboarding owns the clock from here.
    public void Abort()
    {
        // Anything still mid-growth lands at its full size.
        foreach (var g in growing) if (g.t != null) g.t.localScale = g.full;
        growing.Clear();
        if (starBody != null) ApplyStar(1f);
        KillFx();

        // The film's music hands over to the game's — once, on the way out of a sequence that ran.
        if (Running) MusicDirector.GenesisCue(GenesisMusicBeat.End);
        Running = false;
        GenesisReveal.Finish();
        OrbitController.SetRevealAlpha(1f);
        if (GenesisCamera.Active) GenesisCamera.Instance?.Release(null);
    }

    // ============================================================================================
    // PIECES
    // ============================================================================================

    void ResetState()
    {
        starRoot = null; starBody = null; starMat = null; coronaMat = null; starLight = null;
        starClock = 0f; clock = 0f; Bar = 0f; orbitAlpha = 0f;
        system = null; planets.Clear(); smalls.Clear(); growing.Clear();
        planetsStarted = 0; smallsStarted = orbitsStarted = pulledBack = false;
        Caption = "";
        KillFx();
        ignited = false;
    }

    /// The star lights: the flash, the shock ring, and the music's ignition hit. Once per load.
    void IgniteOnce(bool skip)
    {
        if (ignited) return;
        ignited = true;
        fx?.Ignite();
        if (!skip) MusicDirector.GenesisCue(GenesisMusicBeat.Ignite);
        Caption = "Ignition";
    }

    void KillFx()
    {
        if (fx != null) Destroy(fx.gameObject);
        fx = null;
    }

    void ApplyStar(float k)
    {
        if (starBody == null) return;
        // Size eases out (fast at first, settling); brightness lags it, so the star swells and THEN
        // blazes — "increase in brightness as it increases in size until it meets the required brightness".
        float size = Mathf.Lerp(SpeckFraction, 1f, 1f - (1f - k) * (1f - k));
        float bright = k * k;
        starBody.localScale = starFull * size;
        // While the film's corona is drawn (GenesisFx), the forming star is held at half its emission
        // (2026-12-14 second pass): at full it clipped to a flat white disc filling a fifth of the screen;
        // at half it keeps its colour and the corona's limb glow and halo carry the brightness. The real
        // star that replaces it at ignition (under the flash) is untouched.
        float glowCap = fx != null ? 0.5f : 1f;
        if (starMat != null && starMat.HasProperty("_EmissionColor"))
            starMat.SetColor("_EmissionColor", Color.Lerp(starEmission * 0.15f, starEmission * glowCap, bright));
        if (starLight != null) starLight.intensity = starLightFull * Mathf.Lerp(0.1f, 1f, bright);
        if (coronaMat != null)
        {
            var c = coronaColor; c.a *= bright;
            SpaceMaterials.ApplyColor(coronaMat, c);
        }
    }

    void Grow(CelestialBody b, float seconds)
    {
        if (b?.visualObject == null) return;
        GenesisReveal.RevealBody(b);
        var t = b.visualObject.transform;
        var g = new Growth { t = t, full = t.localScale, clock = 0f, seconds = seconds };
        t.localScale = g.full * SpeckFraction;
        growing.Add(g);
    }

    /// Frame the whole system: its outermost world's distance from the centre, plus that world.
    void PullBack(float seconds)
    {
        var cam = GenesisCamera.Instance;
        if (cam == null || system?.pivot == null) return;
        cam.EaseToRadius(system.pivot, SystemRadius() * 1.05f, SystemScreenFraction, 0.5f, seconds);
    }

    /// How much further out the camera drifts while the title card is up (2026-12-14).
    const float RevealPullBack = 1.18f;

    /// The home system's reach: its outermost world's distance from the centre, plus that world.
    float SystemRadius()
    {
        if (system?.pivot == null) return 1f;
        Vector3 c = system.pivot.position;
        float r = 1f;
        foreach (var b in system.AllBodies())
        {
            if (b?.visualObject == null) continue;
            var t = b.visualObject.transform;
            r = Mathf.Max(r, Vector3.Distance(c, t.position) + t.lossyScale.x * 0.5f);
        }
        return r;
    }
}

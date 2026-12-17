using UnityEngine;

// ============================================================================================
// STARS AND BLACK HOLES BY SCREEN SIZE (2026-12-17, stage 4; docs/lod-and-graphics.md)
//
// FAR is what the game always drew, because it is already the cheap version: a star is an emissive
// sphere plus the Corona billboard (SystemVisualizer.CreateStarVisual); a black hole far away becomes
// ONE warm billboard instead of six LineRenderers rebuilding their beaming gradients every frame.
//
// CLOSE adds, cross-faded in by screen size (LodBand), only when shaderComplexity > 0:
//   * a star:  "StarSurface" — a shell a hair outside the sphere with animated granulation and limb
//              darkening (Space/StarSurface); and "CoronaFx" — a billboard with slowly turning coronal
//              streamers (Space/Corona), inside the same radius as the Corona so it never reaches ring 1.
//   * a black hole: the full BlackHoleVisual (disc, photon ring, halo) as before, plus at close range a
//              lensed-glow billboard (Space/Corona in ring mode) round the horizon.
//
// RULES every LOD component here keeps:
//   * Children are created lazily, the first time they are wanted, and shown/hidden with SetActive —
//     never Renderer.enabled, which belongs to ConcealBinding (a hidden star must stay hidden).
//   * If the base renderer is disabled (concealed, undiscovered) the extras are hidden too.
//   * Nothing here runs during the genesis film, which drives the forming star's look itself.
// ============================================================================================
public class StarLod : MonoBehaviour, LodBand.IClient
{
    StarData star;
    Renderer baseRend;

    GameObject surface; Material surfaceMat;
    GameObject coronaFx; Material coronaMat;
    LodFade surfaceFade, coronaFade;
    float shownSurface = -1f, shownCorona = -1f;

    // Thresholds: biased screen fraction of the star's DIAMETER (0.05 ~ 54 px at 1080p).
    const float SurfaceFrom = 0.05f, SurfaceTo = 0.12f;
    const float CoronaFrom = 0.03f, CoronaTo = 0.08f;
    const float FadeSeconds = 0.25f;

    public static void Attach(GameObject starGo, StarData s)
    {
        if (starGo == null || s == null) return;
        var l = UIFactory.Ensure<StarLod>(starGo);
        if (l == null) return;
        l.star = s;
        l.baseRend = starGo.GetComponent<Renderer>();
    }

    void OnEnable() => LodBand.Register(this);
    void OnDisable() => LodBand.Unregister(this);

    void OnDestroy()
    {
        if (surfaceMat != null) Destroy(surfaceMat);
        if (coronaMat != null) Destroy(coronaMat);
    }

    public void LodTick(float dt)
    {
        if (star == null) return;
        int cx = GraphicsQuality.D.shaderComplexity;
        bool off = cx <= 0 || baseRend == null || !baseRend.enabled || GenesisSequence.Running;

        float size = off ? 0f : LodBand.Size(transform.position, transform.lossyScale.x * 0.5f);
        float ws = surfaceFade.Step(off ? 0f : LodBand.Ramp(size, SurfaceFrom, SurfaceTo), dt, FadeSeconds);
        float wc = coronaFade.Step(off ? 0f : LodBand.Ramp(size, CoronaFrom, CoronaTo), dt, FadeSeconds);
        if (off) { ws = 0f; wc = 0f; }

        ApplySurface(ws, cx);
        ApplyCorona(wc, cx);
    }

    void ApplySurface(float w, int cx)
    {
        bool on = w > 0.003f;
        if (on && surface == null)
        {
            var sh = SpaceShaders.StarSurface;
            if (sh == null) return;
            surfaceMat = new Material(sh) { name = "StarSurface" };
            surface = SpaceMaterials.Primitive(PrimitiveType.Sphere, transform, "StarSurface");
            surface.transform.localPosition = Vector3.zero;
            surface.transform.localScale = Vector3.one * 1.004f;
            surface.GetComponent<Renderer>().sharedMaterial = surfaceMat;
        }
        if (surface == null) return;
        if (surface.activeSelf != on) surface.SetActive(on);
        if (!on) { shownSurface = 0f; return; }

        // Colour every tick while visible: the Inspector's star editor can retint a sun live.
        float emK = StarDatabase.EmissionStrength(star);
        surfaceMat.SetColor(SpaceShaders.ColorId, star.color);
        surfaceMat.SetFloat("_Emission", emK);
        surfaceMat.SetFloat("_Detail", cx);
        if (Mathf.Abs(w - shownSurface) > 0.002f)
        {
            shownSurface = w;
            surfaceMat.SetFloat(SpaceShaders.FadeId, w);
        }
    }

    void ApplyCorona(float w, int cx)
    {
        bool on = w > 0.003f;
        float scale = StarDatabase.CoronaScale(star);   // same reach as the Corona: never over ring 1
        if (on && coronaFx == null)
        {
            var sh = SpaceShaders.Corona;
            if (sh == null) return;
            coronaMat = new Material(sh) { name = "StarCoronaFx" };
            coronaFx = SpaceShaders.Billboard(transform, "CoronaFx", scale, coronaMat);
        }
        if (coronaFx == null) return;
        if (coronaFx.activeSelf != on) coronaFx.SetActive(on);
        if (!on) { shownCorona = 0f; return; }

        coronaFx.transform.localScale = Vector3.one * scale;
        coronaMat.SetFloat("_Limb", Mathf.Clamp(1f / Mathf.Max(1.01f, scale), 0.05f, 0.95f));
        coronaMat.SetFloat("_Streamers", cx >= 2 ? 1f : 0.55f);
        var c = star.color * (1.1f + StarDatabase.EmissionStrength(star) * 0.15f);
        c.a = Mathf.Clamp01(StarDatabase.CoronaAlpha(star) * 1.8f);
        coronaMat.SetColor(SpaceShaders.ColorId, c);
        if (Mathf.Abs(w - shownCorona) > 0.002f)
        {
            shownCorona = w;
            coronaMat.SetFloat(SpaceShaders.FadeId, w);
        }
    }
}

/// A black hole in a rendered system (SystemVisualizer.CreateBlackHole). See the note above StarLod.
/// Not attached to the galaxy-view proxies: those are faded as a whole by GalaxyLOD's FadeGroup, which
/// owns their colours, and they are already scaled to a constant screen size.
public class BlackHoleLod : MonoBehaviour, LodBand.IClient
{
    float scale;
    Renderer horizon;
    GameObject disc, photon, halo;
    LineRenderer photonLr, haloLr;
    Color photonCol, haloCol;
    DiscBeaming[] beamers;

    GameObject far; Material farMat;
    GameObject lens; Material lensMat;
    LodFade detailFade, lensFade;
    float shownDetail = -1f, shownLens = -1f;

    // Biased screen fraction of the WHOLE disc's diameter (outer ring ~1.9 x the horizon scale).
    const float DetailFrom = 0.012f, DetailTo = 0.03f;   // ~13 to ~32 px
    const float LensFrom = 0.08f, LensTo = 0.2f;
    const float FadeSeconds = 0.25f;
    static readonly Color FarColor = new Color(1f, 0.8f, 0.6f, 0.9f);

    public static void Attach(GameObject root, float scale)
    {
        if (root == null) return;
        var l = UIFactory.Ensure<BlackHoleLod>(root);
        if (l == null) return;
        l.scale = Mathf.Max(0.01f, scale);
        var h = root.transform.Find("EventHorizon");
        l.horizon = h != null ? h.GetComponent<Renderer>() : null;
        var d = root.transform.Find("AccretionDisc");
        l.disc = d != null ? d.gameObject : null;
        l.beamers = root.GetComponentsInChildren<DiscBeaming>(true);
        var p = root.transform.Find("PhotonRing");
        l.photon = p != null ? p.gameObject : null;
        l.photonLr = p != null ? p.GetComponent<LineRenderer>() : null;
        if (l.photonLr != null) l.photonCol = l.photonLr.startColor;
        var hl = root.transform.Find("Halo");
        l.halo = hl != null ? hl.gameObject : null;
        l.haloLr = hl != null ? hl.GetComponent<LineRenderer>() : null;
        if (l.haloLr != null) l.haloCol = l.haloLr.startColor;
    }

    void OnEnable() => LodBand.Register(this);
    void OnDisable() => LodBand.Unregister(this);

    void OnDestroy()
    {
        if (farMat != null) Destroy(farMat);
        if (lensMat != null) Destroy(lensMat);
    }

    public void LodTick(float dt)
    {
        bool hidden = horizon == null || !horizon.enabled;
        float discRadius = scale * 1.9f * transform.lossyScale.x;
        float size = hidden ? 0f : LodBand.Size(transform.position, discRadius);

        // Detail: 1 = the full disc, 0 = the single far billboard.
        float wd = detailFade.Step(LodBand.Ramp(size, DetailFrom, DetailTo), dt, FadeSeconds);
        int cx = GraphicsQuality.D.shaderComplexity;
        float wl = lensFade.Step(cx <= 0 || hidden ? 0f : LodBand.Ramp(size, LensFrom, LensTo), dt, FadeSeconds);

        ApplyDetail(wd, hidden);
        ApplyFar(hidden ? 0f : 1f - wd);
        ApplyLens(hidden ? 0f : wl, cx);
    }

    void ApplyDetail(float w, bool hidden)
    {
        if (Mathf.Abs(w - shownDetail) < 0.002f) return;
        shownDetail = w;
        bool on = w > 0.01f || hidden;   // hidden: leave the detail to ConcealBinding, as built
        if (disc != null && disc.activeSelf != on) disc.SetActive(on);
        if (photon != null && photon.activeSelf != on) photon.SetActive(on);
        if (halo != null && halo.activeSelf != on) halo.SetActive(on);
        float k = hidden ? 1f : w;
        if (beamers != null)
            for (int i = 0; i < beamers.Length; i++)
                if (beamers[i] != null) beamers[i].fade = k;
        if (photonLr != null) { var c = photonCol; c.a *= k; photonLr.startColor = photonLr.endColor = c; }
        if (haloLr != null) { var c = haloCol; c.a *= k; haloLr.startColor = haloLr.endColor = c; }
    }

    void ApplyFar(float w)
    {
        bool on = w > 0.003f;
        if (on && far == null)
        {
            farMat = SpaceMaterials.Additive(FarColor);
            farMat.mainTexture = SpaceShaders.HoleGlow();
            // 2 x the outer disc radius across, in the root's local units.
            far = SpaceShaders.Billboard(transform, "FarGlow", scale * 1.9f * 2f, farMat);
        }
        if (far == null) return;
        if (far.activeSelf != on) far.SetActive(on);
        if (on)
        {
            var c = FarColor; c.a *= w;
            SpaceMaterials.ApplyColor(farMat, c);
        }
    }

    void ApplyLens(float w, int cx)
    {
        bool on = w > 0.003f;
        if (on && lens == null)
        {
            var sh = SpaceShaders.Corona;
            if (sh == null) return;
            lensMat = new Material(sh) { name = "BlackHoleLens" };
            lensMat.SetFloat("_Ring", 1f);
            lensMat.SetFloat("_Falloff", 2.6f);
            lensMat.SetFloat("_Speed", 0.12f);
            // Quad = 2.4 x the horizon; the photon ring sits at 0.62 x the horizon scale (BlackHoleVisual).
            lensMat.SetFloat("_Limb", 0.62f / 1.2f);
            lensMat.SetColor(SpaceShaders.ColorId, new Color(1.6f, 1.45f, 1.3f, 0.85f));
            lens = SpaceShaders.Billboard(transform, "LensGlow", scale * 2.4f, lensMat);
        }
        if (lens == null) return;
        if (lens.activeSelf != on) lens.SetActive(on);
        if (!on) { shownLens = 0f; return; }
        lensMat.SetFloat("_Streamers", cx >= 2 ? 1f : 0.5f);
        if (Mathf.Abs(w - shownLens) > 0.002f) { shownLens = w; lensMat.SetFloat(SpaceShaders.FadeId, w); }
    }
}

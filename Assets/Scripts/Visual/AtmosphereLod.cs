using UnityEngine;

// ============================================================================================
// ATMOSPHERE LOD (2026-12-17, stage 4; docs/lod-and-graphics.md)
//
// Lives on the PLANET (PlanetAppearance.AddAtmosphere binds each new "Atmosphere" shell to it), so it
// survives the shell being destroyed and rebuilt on every re-apply.
//
//   FAR   a camera-facing quad ("AtmoGlow") wearing the limb shader's own brightness profile baked into a
//         texture (SpaceShaders.LimbProfile) — one quad instead of a ~760-triangle transparent sphere.
//   CLOSE the shell with Planet/Atmosphere, as before. At atmosphereQuality 2 and close range it also
//         gets the inner haze and the warm terminator band (the shader's _InnerHaze / _TermStrength).
//   Cross-faded by the planet's screen size; the glow is dropped entirely once the world is a pixel or two.
//
// atmosphereQuality 0 (Low) = glow ring only at every distance. 1 (Medium) = the shell from ~12 px up,
// i.e. what was always drawn at any size where it can actually be seen. 2 = shell + haze + terminator.
//
// It stands down — leaves the shell exactly as built — on anything that is not the body's real map
// visual (the Inspector globe, the loading-screen and menu previews, which have their own cameras), and
// whenever someone ELSE has hidden the shell (BodyFog's unidentified silhouette).
// ============================================================================================
public class AtmosphereLod : MonoBehaviour, LodBand.IClient
{
    CelestialBody body;
    Renderer planetRend;
    GameObject shell;
    Material shellMat;
    float thickness = 1.08f;
    bool iHidShell;
    bool fogged;
    float fogPoll;

    GameObject glow; Material glowMat;
    Color glowColor;
    LodFade fade, closeFade;
    float shownFade = -1f, shownClose = -1f;
    int shownQ = -1;

    // Biased screen fraction of the PLANET's diameter (0.006 ~ 6.5 px, 0.014 ~ 15 px at 1080p).
    const float ShellFrom = 0.006f, ShellTo = 0.014f;
    const float CloseFrom = 0.05f, CloseTo = 0.15f;        // haze + terminator (quality 2)
    const float GlowCullFrom = 0.0012f, GlowCullTo = 0.0025f;
    const float FadeSeconds = 0.2f;

    /// Called by PlanetAppearance.AddAtmosphere for every new shell. `mat` must be the Planet/Atmosphere
    /// material (the flat fallback has no _Fade, and is left alone).
    public static void Bind(CelestialBody body, GameObject planet, GameObject shell, Material mat, float thickness)
    {
        if (planet == null || shell == null || mat == null || !mat.HasProperty("_Fade")) return;
        var l = UIFactory.Ensure<AtmosphereLod>(planet);
        if (l == null) return;
        l.body = body;
        l.planetRend = planet.GetComponent<Renderer>();
        l.shell = shell;
        l.shellMat = mat;
        l.thickness = Mathf.Max(1.01f, thickness);
        l.iHidShell = false;
        l.shownFade = -1f; l.shownClose = -1f; l.shownQ = -1;
        l.fade = default; l.closeFade = default;   // the new shell snaps to its right state
        l.fogPoll = 0f;                            // re-ask about the silhouette on the next tick

        // The far stand-in takes the shell's own look: colour, rim power, intensity, haze.
        float power = mat.HasProperty("_Power") ? mat.GetFloat("_Power") : 3f;
        float haze = mat.HasProperty("_Haze") ? mat.GetFloat("_Haze") : 0.04f;
        float intensity = mat.HasProperty("_Intensity") ? mat.GetFloat("_Intensity") : 1f;
        Color c = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
        c.a = Mathf.Clamp01(intensity);
        l.glowColor = c;
        if (l.glowMat == null) l.glowMat = SpaceMaterials.Additive(c);
        l.glowMat.mainTexture = SpaceShaders.LimbProfile(power, haze);
        SpaceMaterials.ApplyColor(l.glowMat, c);
        l.shownGlow = -1f;
        if (l.glow != null) l.glow.transform.localScale = Vector3.one * l.thickness;
    }

    void OnEnable() => LodBand.Register(this);
    void OnDisable() => LodBand.Unregister(this);
    void OnDestroy() { if (glowMat != null) Destroy(glowMat); }

    public void LodTick(float dt)
    {
        if (shell == null || shellMat == null) { SetGlow(0f); return; }   // airless now, or mid-rebuild

        // Not the map's own visual (a preview globe): the shell as built, no glow.
        if (body == null || body.visualObject != gameObject) { RestoreShell(); SetGlow(0f); return; }

        // An unidentified world (BodyFog's silhouette, which hides the shell itself): hands off — and if
        // this hid the shell first, the silhouette owns it now. Polled, it only changes on a reveal.
        fogPoll -= dt;
        if (fogPoll <= 0f)
        {
            fogPoll = 0.25f;
            fogged = GetComponent<BodyFog>() != null || transform.Find(BodyFog.RimName) != null;
        }
        if (fogged) { iHidShell = false; SetGlow(0f); return; }

        // Someone else hid the shell: theirs to show again.
        if (!shell.activeSelf && !iHidShell) { SetGlow(0f); return; }

        bool hidden = planetRend == null || !planetRend.enabled;
        int q = GraphicsQuality.D.atmosphereQuality;
        float size = hidden ? 0f : LodBand.Size(transform.position, transform.lossyScale.x * 0.5f);

        float w = fade.Step(q <= 0 ? 0f : LodBand.Ramp(size, ShellFrom, ShellTo), dt, FadeSeconds);
        float wc = closeFade.Step(q >= 2 ? LodBand.Ramp(size, CloseFrom, CloseTo) : 0f, dt, FadeSeconds);

        // ---- the shell ----
        bool shellOn = w > 0.002f || hidden;   // hidden: leave it to ConcealBinding
        if (shell.activeSelf != shellOn) { shell.SetActive(shellOn); iHidShell = !shellOn; }
        if (Mathf.Abs(w - shownFade) > 0.002f || q != shownQ)
        {
            shownFade = w; shownQ = q;
            shellMat.SetFloat(SpaceShaders.FadeId, hidden ? 1f : w);
        }
        if (Mathf.Abs(wc - shownClose) > 0.002f)
        {
            shownClose = wc;
            float air = body != null ? Mathf.Clamp01(body.atmosphereThickness) : 0.5f;
            shellMat.SetFloat("_InnerHaze", Mathf.Lerp(0.12f, 0.32f, air) * wc);
            shellMat.SetFloat("_TermStrength", 0.55f * wc);
        }

        // ---- the far glow ----
        float g = hidden ? 0f : (1f - w) * LodBand.Ramp(size, GlowCullFrom, GlowCullTo);
        SetGlow(g);
    }

    void RestoreShell()
    {
        if (shell != null && iHidShell && !shell.activeSelf) shell.SetActive(true);
        iHidShell = false;
        if (shellMat != null && shownFade != 1f) { shellMat.SetFloat(SpaceShaders.FadeId, 1f); shownFade = 1f; }
    }

    void SetGlow(float w)
    {
        bool on = w > 0.003f && glowMat != null;
        if (on && glow == null)
        {
            glow = SpaceShaders.Billboard(transform, "AtmoGlow", thickness, glowMat);
            // Born enabled: if the world is concealed right now, re-sweep so the binding owns it.
            var bind = GetComponent<ConcealBinding>();
            if (bind != null && bind.Concealed) ConcealBinding.Set(gameObject, true);
        }
        if (glow == null) return;
        if (glow.activeSelf != on) glow.SetActive(on);
        if (on && Mathf.Abs(w - shownGlow) > 0.002f)
        {
            shownGlow = w;
            var c = glowColor; c.a *= w;
            SpaceMaterials.ApplyColor(glowMat, c);
        }
    }

    float shownGlow = -1f;

    /// The far glow's GameObject name, for code that walks a planet's children.
    public const string GlowName = "AtmoGlow";
}

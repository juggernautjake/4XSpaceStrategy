using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// THE TITLE SCREEN'S SKY (2026-12-14)
//
// "An attractive animated procedural backdrop ... subtle parallax/particles." Everything here is drawn in
// UI on a nested Canvas (so its per-frame motion rebatches only itself, not the game's one big canvas):
//
//   nebula       a domain-warped fBm cloud in one of six palettes, with dark dust lanes; it drifts and
//                breathes slowly (a Ken Burns move on its uvRect).
//   far stars    a tiled star texture scrolling very slowly.
//   galaxy       a procedural spiral (2-4 arms, its own wind, core and HII knots) seen inclined: a square
//                image turning inside a squashed, tilted parent reads as a tilted disc rotating.
//   near stars   a sparser, brighter layer scrolling faster.
//   planet layer the StartMenu's showcase world goes here.
//   motes        a few dozen soft specks drifting across the front.
//
// Every layer follows the mouse a little, nearer layers more (parallax). Every open re-rolls the palette,
// the galaxy's shape and placement; the textures are rebuilt in a coroutine a few rows a frame (≤ 4 ms)
// and fade in when ready, so opening the menu never hitches.
//
// Randomness is System.Random seeded from the clock — never UnityEngine.Random, whose stream galaxy
// generation depends on.
// ============================================================================================
public class MenuBackdrop : MonoBehaviour
{
    const int NebW = 400, NebH = 225;
    const int GalN = 384;
    const int StarTex = 512;
    const int MoteCount = 40;
    const double SliceMs = 4.0;

    static readonly PerfSection PerfTick = PerfProbe.Section("MenuBackdrop.Update");

    // deep, mid, highlight, rim
    static readonly Color[][] Palettes =
    {
        new[] { new Color(0.02f, 0.03f, 0.10f), new Color(0.10f, 0.20f, 0.45f), new Color(0.55f, 0.35f, 0.85f), new Color(0.50f, 0.65f, 1.00f) },
        new[] { new Color(0.06f, 0.02f, 0.05f), new Color(0.42f, 0.10f, 0.22f), new Color(1.00f, 0.55f, 0.35f), new Color(1.00f, 0.55f, 0.45f) },
        new[] { new Color(0.01f, 0.05f, 0.07f), new Color(0.05f, 0.30f, 0.38f), new Color(0.45f, 0.95f, 0.85f), new Color(0.40f, 0.95f, 0.90f) },
        new[] { new Color(0.04f, 0.02f, 0.09f), new Color(0.26f, 0.12f, 0.45f), new Color(0.95f, 0.45f, 0.75f), new Color(0.85f, 0.50f, 1.00f) },
        new[] { new Color(0.03f, 0.04f, 0.04f), new Color(0.12f, 0.28f, 0.22f), new Color(0.85f, 0.85f, 0.45f), new Color(0.70f, 1.00f, 0.60f) },
        new[] { new Color(0.01f, 0.02f, 0.06f), new Color(0.06f, 0.16f, 0.36f), new Color(0.40f, 0.75f, 1.00f), new Color(0.45f, 0.80f, 1.00f) },
    };

    public RectTransform PlanetLayer { get; private set; }
    public Color RimColor { get; private set; } = new Color(0.5f, 0.65f, 1f);

    RectTransform rootRT, galaxyHolder, galaxySpin, moteLayer;
    RawImage nebula, starsFar, starsNear, galaxy;
    readonly RectTransform[] motes = new RectTransform[MoteCount];
    readonly RawImage[] moteImg = new RawImage[MoteCount];
    readonly Vector2[] moteVel = new Vector2[MoteCount];
    readonly float[] motePhase = new float[MoteCount];
    readonly float[] moteAlpha = new float[MoteCount];

    Texture2D nebTex, galTex;
    Color32[] nebPx, galPx;
    static Texture2D farTex, nearTex;

    System.Random rnd = new System.Random(1);
    Coroutine building;
    float nebFadeAt = -1f, galFadeAt = -1f;
    float spinDir = 1f, spinDeg;
    Vector2 galaxyHome;
    Vector2 mouse;   // smoothed, -1..1
    float farScroll, nearScroll;

    public static MenuBackdrop Build(RectTransform parent)
    {
        var go = UIFactory.NewUI(parent, "MenuBackdrop");
        var mb = go.AddComponent<MenuBackdrop>();
        mb.rootRT = go.GetComponent<RectTransform>();
        UIFactory.Stretch(mb.rootRT);
        // Its own canvas: everything in here moves every frame. No raycaster — nothing here is clickable.
        go.AddComponent<Canvas>();
        mb.BuildLayers();
        return mb;
    }

    void BuildLayers()
    {
        nebula = Raw(rootRT, "Nebula");
        UIFactory.Stretch(nebula.rectTransform);
        nebula.color = new Color(1f, 1f, 1f, 0f);

        starsFar = Raw(rootRT, "StarsFar");
        UIFactory.Stretch(starsFar.rectTransform);
        starsFar.texture = FarStars();
        starsFar.color = new Color(1f, 1f, 1f, 0.85f);

        galaxyHolder = UIFactory.NewUI(rootRT, "GalaxyTilt").GetComponent<RectTransform>();
        galaxyHolder.anchorMin = galaxyHolder.anchorMax = new Vector2(0.7f, 0.62f);
        galaxyHolder.sizeDelta = new Vector2(1250f, 1250f);
        var squash = UIFactory.NewUI(galaxyHolder, "GalaxySquash").GetComponent<RectTransform>();
        UIFactory.Stretch(squash);
        squash.localScale = new Vector3(1f, 0.45f, 1f);
        galaxy = Raw(squash, "Galaxy");
        galaxySpin = galaxy.rectTransform;
        UIFactory.Stretch(galaxySpin);
        galaxy.color = new Color(1f, 1f, 1f, 0f);

        starsNear = Raw(rootRT, "StarsNear");
        UIFactory.Stretch(starsNear.rectTransform);
        starsNear.texture = NearStars();

        PlanetLayer = UIFactory.NewUI(rootRT, "PlanetLayer").GetComponent<RectTransform>();
        UIFactory.Stretch(PlanetLayer);

        moteLayer = UIFactory.NewUI(rootRT, "Motes").GetComponent<RectTransform>();
        UIFactory.Stretch(moteLayer);
        var dot = SpaceMaterials.SoftDot();
        for (int i = 0; i < MoteCount; i++)
        {
            var m = Raw(moteLayer, "Mote");
            m.texture = dot;
            var rt = m.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            motes[i] = rt; moteImg[i] = m;
        }
    }

    /// The shade the title column sits on, and a soft vignette. Built by StartMenu AFTER the showcase, so
    /// it lies over the planet's edge too; part of the menu's main canvas (it never moves).
    public void BuildShade(RectTransform parent)
    {
        var shade = Raw(parent, "LeftShade");
        UIFactory.Stretch(shade.rectTransform);
        shade.texture = ShadeTexture();
        var vig = Raw(parent, "Vignette");
        UIFactory.Stretch(vig.rectTransform);
        vig.texture = VignetteTexture();
    }

    static RawImage Raw(Transform parent, string name)
    {
        var img = UIFactory.NewUI(parent, name).AddComponent<RawImage>();
        img.raycastTarget = false;
        return img;
    }

    // ============================================================================================
    // ROLL: a new sky
    // ============================================================================================

    public void Roll()
    {
        rnd = new System.Random(System.Environment.TickCount);
        var pal = Palettes[rnd.Next(Palettes.Length)];
        RimColor = pal[3];

        // The galaxy's place and attitude.
        galaxyHome = new Vector2(Range(0.62f, 0.76f), Range(0.56f, 0.70f));
        galaxyHolder.anchorMin = galaxyHolder.anchorMax = galaxyHome;
        float size = Range(1100f, 1420f);
        galaxyHolder.sizeDelta = new Vector2(size, size);
        galaxyHolder.localRotation = Quaternion.Euler(0f, 0f, Range(-34f, -8f));
        var squash = galaxyHolder.childCount > 0 ? galaxyHolder.GetChild(0) : null;
        if (squash != null) squash.localScale = new Vector3(1f, Range(0.34f, 0.56f), 1f);
        spinDir = rnd.Next(2) == 0 ? -1f : 1f;
        spinDeg = Range(0f, 360f);

        // The motes, scattered.
        var area = rootRT.rect.size;
        if (area.x < 10f) area = new Vector2(1920f, 1080f);
        for (int i = 0; i < MoteCount; i++)
        {
            float s = Range(3f, 10f);
            motes[i].sizeDelta = new Vector2(s, s);
            motes[i].anchoredPosition = new Vector2(Range(-0.5f, 0.5f) * area.x, Range(-0.5f, 0.5f) * area.y);
            moteVel[i] = new Vector2(Range(4f, 16f), Range(2f, 9f)) * (s / 6f);
            motePhase[i] = Range(0f, 6.283f);
            moteAlpha[i] = Range(0.10f, 0.45f);
            var c = Color.Lerp(pal[2], Color.white, Range(0.2f, 0.7f));
            moteImg[i].color = new Color(c.r, c.g, c.b, 0f);
        }

        nebula.color = new Color(1f, 1f, 1f, 0f);
        galaxy.color = new Color(1f, 1f, 1f, 0f);
        nebFadeAt = galFadeAt = -1f;

        if (building != null) StopCoroutine(building);
        building = isActiveAndEnabled ? StartCoroutine(BuildTextures(pal)) : null;
    }

    public void Stop()
    {
        if (building != null) StopCoroutine(building);
        building = null;
    }

    float Range(float a, float b) => a + (float)rnd.NextDouble() * (b - a);

    IEnumerator BuildTextures(Color[] pal)
    {
        var sw = new System.Diagnostics.Stopwatch();
        sw.Start();

        // ---- The nebula: domain-warped fBm, three colours, dust lanes ----------------------------
        if (nebTex == null)
        {
            nebTex = new Texture2D(NebW, NebH, TextureFormat.RGBA32, false)
            { name = "MenuNebula", wrapMode = TextureWrapMode.Mirror, filterMode = FilterMode.Bilinear };
            nebPx = new Color32[NebW * NebH];
        }
        float ox = Range(0f, 500f), oy = Range(0f, 500f);
        float warp = Range(2.0f, 3.6f);
        float scale = Range(2.6f, 3.6f);
        Color deep = pal[0], mid = pal[1], hi = pal[2];
        for (int y = 0; y < NebH; y++)
        {
            for (int x = 0; x < NebW; x++)
            {
                float u = x / (float)NebH * scale, v = y / (float)NebH * scale;
                float qx = FBm(u + ox, v + oy), qy = FBm(u + ox + 5.2f, v + oy + 1.3f);
                float d = FBm(u + warp * qx + 1.7f, v + warp * qy + 9.2f);
                float dens = Smooth(0.30f, 0.82f, d);
                Color c = Color.Lerp(deep, mid, dens);
                c += hi * (dens * dens * dens * 0.75f) * Mathf.Lerp(0.6f, 1.2f, qx);
                float lane = FBm(u * 1.9f + 20f + ox, v * 1.9f + 7f);
                c *= Mathf.Lerp(1f, 0.30f, Smooth(0.56f, 0.74f, lane) * dens);
                nebPx[y * NebW + x] = new Color32((byte)(Mathf.Clamp01(c.r) * 255f), (byte)(Mathf.Clamp01(c.g) * 255f),
                                                  (byte)(Mathf.Clamp01(c.b) * 255f), 255);
            }
            if (sw.Elapsed.TotalMilliseconds > SliceMs) { yield return null; sw.Restart(); }
        }
        nebTex.SetPixels32(nebPx);
        nebTex.Apply(false);
        nebula.texture = nebTex;
        nebFadeAt = Time.unscaledTime;
        yield return null; sw.Restart();

        // ---- The galaxy: log spirals, a core, haze, dust lanes and knots ------------------------
        if (galTex == null)
        {
            galTex = new Texture2D(GalN, GalN, TextureFormat.RGBA32, false)
            { name = "MenuGalaxy", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            galPx = new Color32[GalN * GalN];
        }
        int arms = 2 + rnd.Next(3);
        float wind = Range(3.2f, 5.6f);
        float gox = Range(0f, 300f);
        Color core = new Color(1f, 0.90f, 0.72f);
        Color arm = Color.Lerp(new Color(0.62f, 0.76f, 1f), hi, 0.25f);
        Color knot = Color.Lerp(new Color(1f, 0.45f, 0.68f), hi, 0.35f);
        for (int y = 0; y < GalN; y++)
        {
            for (int x = 0; x < GalN; x++)
            {
                float dx = (x + 0.5f) / GalN * 2f - 1f, dy = (y + 0.5f) / GalN * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                if (r >= 1f) { galPx[y * GalN + x] = default; continue; }
                float th = Mathf.Atan2(dy, dx);
                float n = Mathf.PerlinNoise(dx * 5f + gox, dy * 5f + gox);
                float spiral = arms * (th - Mathf.Log(r + 0.04f) * wind / arms) + n * 1.6f;
                float a = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(spiral), 3f);
                float lane = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(spiral + 0.85f), 8f);
                float fall = Mathf.Exp(-r * 3.1f) * Smooth(0.03f, 0.16f, r) * (1f - Smooth(0.82f, 1f, r));
                float armI = a * fall * (0.55f + 0.9f * n) * (1f - 0.55f * lane);
                float coreI = Mathf.Exp(-r * r * 46f) * 1.25f;
                float haze = Mathf.Exp(-r * 2.4f) * 0.16f * (1f - Smooth(0.85f, 1f, r));
                Color c = core * coreI + arm * (armI * 1.35f + haze);
                float k2 = Mathf.PerlinNoise(dx * 23f + gox * 2f, dy * 23f + 11f);
                if (k2 > 0.72f && a > 0.45f) c += knot * ((k2 - 0.72f) * 3.5f * fall * 2.2f);
                float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                if (m <= 0.002f) { galPx[y * GalN + x] = default; continue; }
                // Normalised colour, brightness carried as alpha: alpha-blended over the nebula, the
                // result is the colour itself (c / m * m), and dark sky stays see-through. Above 1 the
                // hue is kept and the highlight clips at full opacity.
                float inv = 1f / m;
                galPx[y * GalN + x] = new Color32((byte)(Mathf.Clamp01(c.r * inv) * 255f),
                                                  (byte)(Mathf.Clamp01(c.g * inv) * 255f),
                                                  (byte)(Mathf.Clamp01(c.b * inv) * 255f),
                                                  (byte)(Mathf.Clamp01(m * 1.1f) * 255f));
            }
            if (sw.Elapsed.TotalMilliseconds > SliceMs) { yield return null; sw.Restart(); }
        }
        galTex.SetPixels32(galPx);
        galTex.Apply(false);
        galaxy.texture = galTex;
        galFadeAt = Time.unscaledTime;
        building = null;
    }

    static float FBm(float x, float y)
    {
        float s = 0f, a = 0.5f, f = 1f, norm = 0f;
        for (int o = 0; o < 4; o++)
        {
            s += Mathf.PerlinNoise(x * f, y * f) * a;
            norm += a; a *= 0.5f; f *= 2.03f;
        }
        return s / norm;
    }

    static float Smooth(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / (b - a));
        return t * t * (3f - 2f * t);
    }

    // ============================================================================================
    // THE FRAME
    // ============================================================================================

    void Update()
    {
        using var perf = PerfTick.Measure();
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        float t = Time.unscaledTime;

        // Mouse parallax, smoothed so a flick of the cursor is a glide, not a jolt.
        Vector2 m = Vector2.zero;
        if (Screen.width > 0 && Screen.height > 0)
        {
            Vector3 mp = Input.mousePosition;
            m = new Vector2(Mathf.Clamp(mp.x / Screen.width * 2f - 1f, -1f, 1f), Mathf.Clamp(mp.y / Screen.height * 2f - 1f, -1f, 1f));
        }
        mouse = Vector2.Lerp(mouse, m, 1f - Mathf.Exp(-dt * 2.5f));

        // Nebula: a slow breathing zoom and drift (Ken Burns), plus a whisper of parallax.
        float z = 0.84f + 0.05f * Mathf.Sin(t * 0.031f);
        Vector2 drift = new Vector2(0.5f + 0.06f * Mathf.Sin(t * 0.017f), 0.5f + 0.05f * Mathf.Cos(t * 0.013f)) + mouse * 0.006f;
        nebula.uvRect = new Rect(drift.x - z * 0.5f, drift.y - z * 0.5f, z, z);
        if (nebFadeAt >= 0f) nebula.color = new Color(1f, 1f, 1f, Mathf.Clamp01((t - nebFadeAt) / 1.8f));

        // Star layers: tiled, scrolling at two speeds.
        var size = rootRT.rect.size;
        if (size.x < 10f) size = new Vector2(1920f, 1080f);
        farScroll += dt * 0.0035f; nearScroll += dt * 0.011f;
        float fw = size.x / (StarTex * 1.5f), fh = size.y / (StarTex * 1.5f);
        starsFar.uvRect = new Rect(farScroll + mouse.x * 0.004f, mouse.y * 0.004f, fw, fh);
        float nw = size.x / (StarTex * 2.4f), nh = size.y / (StarTex * 2.4f);
        starsNear.uvRect = new Rect(nearScroll + mouse.x * 0.012f, 0.3f + mouse.y * 0.012f, nw, nh);

        // The galaxy turns, and sits a little in front of the nebula.
        spinDeg += dt * 1.4f * spinDir;
        galaxySpin.localRotation = Quaternion.Euler(0f, 0f, spinDeg);
        galaxyHolder.anchoredPosition = -mouse * 16f;
        if (galFadeAt >= 0f) galaxy.color = new Color(1f, 1f, 1f, Mathf.Clamp01((t - galFadeAt) / 2.2f));

        // The planet is nearest of all but the motes.
        if (PlanetLayer != null) PlanetLayer.anchoredPosition = -mouse * 30f;
        moteLayer.anchoredPosition = -mouse * 52f;

        // Motes drift and wrap; their twinkle is re-tinted a quarter at a time (a colour write rebuilds
        // the graphic, and a quarter-rate twinkle is invisible).
        float hx = size.x * 0.5f + 20f, hy = size.y * 0.5f + 20f;
        int slice = Time.frameCount & 3;
        float fadeIn = nebFadeAt >= 0f ? Mathf.Clamp01((t - nebFadeAt) / 1.5f) : 0f;
        for (int i = 0; i < MoteCount; i++)
        {
            var rt = motes[i];
            Vector2 p = rt.anchoredPosition + moteVel[i] * dt;
            if (p.x > hx) p.x = -hx; if (p.y > hy) p.y = -hy;
            rt.anchoredPosition = p;
            if ((i & 3) == slice)
            {
                var c = moteImg[i].color;
                c.a = moteAlpha[i] * fadeIn * (0.55f + 0.45f * Mathf.Sin(t * 1.3f + motePhase[i]));
                moteImg[i].color = c;
            }
        }
    }

    // ============================================================================================
    // STATIC TEXTURES
    // ============================================================================================

    static Texture2D FarStars()
    {
        if (farTex != null) return farTex;
        farTex = StarField(1234, 900, 0.04f);
        return farTex;
    }

    static Texture2D NearStars()
    {
        if (nearTex != null) return nearTex;
        nearTex = StarField(98765, 110, 0.35f);
        return nearTex;
    }

    /// A tileable field of `count` stars; `bigShare` of them get a soft 3x3 body (and the brightest a cross).
    static Texture2D StarField(int seed, int count, float bigShare)
    {
        var r = new System.Random(seed);
        var t = new Texture2D(StarTex, StarTex, TextureFormat.RGBA32, false)
        { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        var px = new Color32[StarTex * StarTex];
        for (int i = 0; i < count; i++)
        {
            int x = r.Next(StarTex), y = r.Next(StarTex);
            float b = (float)r.NextDouble(); b = 0.25f + 0.75f * b * b;
            double tint = r.NextDouble();
            Color c = tint < 0.7 ? Color.white : tint < 0.86 ? new Color(0.72f, 0.82f, 1f) : new Color(1f, 0.84f, 0.66f);
            bool big = r.NextDouble() < bigShare;
            Plot(px, x, y, c, b);
            if (big)
            {
                Plot(px, x + 1, y, c, b * 0.45f); Plot(px, x - 1, y, c, b * 0.45f);
                Plot(px, x, y + 1, c, b * 0.45f); Plot(px, x, y - 1, c, b * 0.45f);
                if (b > 0.8f)
                    for (int k = 2; k <= 4; k++)
                    {
                        float f = b * 0.35f / k;
                        Plot(px, x + k, y, c, f); Plot(px, x - k, y, c, f); Plot(px, x, y + k, c, f); Plot(px, x, y - k, c, f);
                    }
            }
        }
        t.SetPixels32(px);
        t.Apply(false, true);
        return t;
    }

    static void Plot(Color32[] px, int x, int y, Color c, float a)
    {
        x = ((x % StarTex) + StarTex) % StarTex; y = ((y % StarTex) + StarTex) % StarTex;
        int i = y * StarTex + x;
        byte na = (byte)(Mathf.Clamp01(a) * 255f);
        if (na <= px[i].a) return;
        px[i] = new Color32((byte)(c.r * 255f), (byte)(c.g * 255f), (byte)(c.b * 255f), na);
    }

    static Texture2D shadeTex, vignetteTex;

    /// Dark on the left where the title and buttons sit, clear from a little past the middle.
    static Texture2D ShadeTexture()
    {
        if (shadeTex != null) return shadeTex;
        const int W = 256;
        shadeTex = new Texture2D(W, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[W];
        for (int x = 0; x < W; x++)
        {
            float u = x / (float)(W - 1);
            float a = 1f - Smooth(0.05f, 0.58f, u);
            px[x] = new Color32(3, 5, 12, (byte)(a * 0.88f * 255f));
        }
        shadeTex.SetPixels32(px);
        shadeTex.Apply(false, true);
        return shadeTex;
    }

    /// Darkened corners, so the eye stays in the frame.
    static Texture2D VignetteTexture()
    {
        if (vignetteTex != null) return vignetteTex;
        const int W = 128, H = 72;
        vignetteTex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = (x + 0.5f) / W * 2f - 1f, v = (y + 0.5f) / H * 2f - 1f;
                float d = Mathf.Sqrt(u * u * 0.8f + v * v);
                px[y * W + x] = new Color32(0, 0, 0, (byte)(Smooth(0.75f, 1.45f, d) * 0.75f * 255f));
            }
        vignetteTex.SetPixels32(px);
        vignetteTex.Apply(false, true);
        return vignetteTex;
    }

    void OnDestroy()
    {
        if (nebTex != null) Destroy(nebTex);
        if (galTex != null) Destroy(galTex);
    }
}

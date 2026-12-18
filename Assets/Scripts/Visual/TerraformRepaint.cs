using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// TERRAFORMING YOU CAN WATCH, WITHOUT THE HITCH (2026-12-10)
//
// "It seems like terraforming causes a lot of lag really bad."
//
// Every terraform step used to redraw the world's globe from scratch — a new Texture2D, a fresh
// Color[] the size of the grid, a full upload, the old texture destroyed — whether or not anybody could
// see the planet, and the Planet View rebuilt its 2M-texel map, every building drawing, the index
// overlay and the whole side panel on top. Once a second, per world being terraformed.
//
// This is where a step's visuals go now. TerraformVisuals.Advance hands over the step's dirty list
// (PlanetTerrainGenerator.TerrainDelta — only the tiles whose water, biosphere or molten-rock cover
// actually changed) and this:
//
//   * GLOBE — keeps ONE texture and ONE Color32 buffer per world and rewrites only the dirty cells (plus
//     any cell whose elevation-shade band moved with the sea). Nothing is allocated per step.
//   * ONLY WHEN SEEN — a globe whose renderer no camera is drawing keeps its pending cells and is
//     brought up to date the first frame it is visible again. A world across the galaxy costs nothing.
//   * GRADUAL — changed cells blend from their old colour to the new one over FadeSeconds, uploaded at
//     FadeHz, so ice retreats and seas spread as a wash rather than popping once a second.
//   * BUDGETED — at most FrameBudgetMs of globe work per frame; a world that does not fit waits a frame.
//   * PLANET VIEW — gets the same dirty list (PlanetViewWindow.OnTerrainStep), which repaints only those
//     cells of its map texture.
//
// Purely visual: no gameplay reads anything here. The surface itself was already updated, in full and
// exactly as before, before this is told about it.
// ============================================================================================
public class TerraformRepaint : MonoBehaviour
{
    static TerraformRepaint instance;

    /// How long a changed cell takes to blend to its new colour on the globe.
    const float FadeSeconds = 0.9f;
    /// How often a fading globe re-uploads. A grid texture is at most 640x320 (800 KB).
    const float FadeHz = 15f;
    /// Globe work allowed per frame before the rest waits for the next one.
    const double FrameBudgetMs = 2.0;

    sealed class Globe
    {
        public CelestialBody body;
        public Texture2D tex;            // ours, installed on the globe's material
        public Color32[] shown;          // what the texture holds
        public Color32[] from, to;       // per-cell fade endpoints (only meaningful for fading cells)
        public readonly List<int> fading = new List<int>();
        public bool[] isFading;
        public readonly List<int> pending = new List<int>();
        public bool pendingAll;          // re-check every cell (sea moved, or the grid was replaced)
        public float fadeStart = -1f, nextUpload;
        public float paintedSea = -1f;
        public int w, h;
    }

    readonly Dictionary<CelestialBody, Globe> globes = new Dictionary<CelestialBody, Globe>();
    readonly List<CelestialBody> drop = new List<CelestialBody>();
    readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();

    static TerraformRepaint Ensure()
    {
        if (instance != null) return instance;
        var go = new GameObject("TerraformRepaint");
        instance = go.AddComponent<TerraformRepaint>();
        return instance;
    }

    /// A terraform step changed these cells of `b` in place. Visuals catch up from here.
    public static void TerrainChanged(CelestialBody b, PlanetTerrainGenerator.TerrainDelta delta)
    {
        if (b == null || delta == null) return;
        var r = Ensure();
        if (!r.globes.TryGetValue(b, out var g)) { g = new Globe { body = b }; r.globes[b] = g; g.pendingAll = true; }
        if (delta.full) g.pendingAll = true;
        else for (int i = 0; i < delta.cells.Count; i++) g.pending.Add(delta.cells[i]);
        // An unseen globe keeps its pending cells until it is next drawn; past one world's worth of them a
        // full re-check is cheaper than the list, and the list stops growing.
        if (b.surface != null && g.pending.Count > b.surface.width * b.surface.height) { g.pending.Clear(); g.pendingAll = true; }

        GlobeSurface.TerrainChanged(b);   // the sloped corners follow the new grid
        PlanetViewWindow.Instance?.OnTerrainStep(b, delta);
    }

    /// The world's grid was REPLACED (not patched) — redraw whole, the old way.
    public static void SurfaceReplaced(CelestialBody b)
    {
        if (b == null) return;
        if (instance != null) instance.globes.Remove(b);   // its texture is about to be superseded
        PlanetAppearance.RefreshTexture(b, b.visualObject);
        PlanetViewWindow.Instance?.RefreshIfShowing(b);
    }

    void LateUpdate()
    {
        if (globes.Count == 0) return;
        clock.Restart();   // reused: nothing allocated per frame
        float now = Time.unscaledTime;
        drop.Clear();

        foreach (var kv in globes)
        {
            var g = kv.Value;
            var b = g.body;
            if (b == null || b.surface == null || b.visualObject == null) { drop.Add(kv.Key); continue; }
            bool work = g.pendingAll || g.pending.Count > 0 || g.fading.Count > 0;
            if (!work) continue;

            var rend = b.visualObject.GetComponent<Renderer>();
            if (rend == null) { drop.Add(kv.Key); continue; }
            // The genesis sequence owns the globe's texture while a world is forming; leave it alone and
            // pick the changes up afterwards.
            if (b.visualObject.TryGetComponent<TerrainMorph>(out _)) continue;
            // Still wearing its silhouette (a face deferred until the world is seen, BodyFog): pending cells
            // keep, and the face, when it is built, is painted from the current grid anyway.
            if (b.visualObject.TryGetComponent<BodyFog>(out _)) continue;
            // NOT SEEN, NOT DRAWN. Pending cells keep; the first visible frame applies them (without a fade
            // — nobody watched it change).
            if (!rend.isVisible) { if (g.fading.Count > 0) FinishFade(g); continue; }
            if (clock.Elapsed.TotalMilliseconds >= FrameBudgetMs) break;

            Step(g, rend, now);
        }
        for (int i = 0; i < drop.Count; i++)
        {
            // The globe itself is gone (world destroyed, new game, load): the texture we made for it goes
            // with it. A globe that is still standing keeps it — it is what that globe is showing.
            if (globes.TryGetValue(drop[i], out var dg) && dg.tex != null &&
                (dg.body == null || dg.body.visualObject == null))
                Destroy(dg.tex);
            globes.Remove(drop[i]);
        }
    }

    void Step(Globe g, Renderer rend, float now)
    {
        var b = g.body;
        int w = b.surface.width, h = b.surface.height, n = w * h;
        var m = rend.material;

        // A cube-sphere globe NOT on the surface shader (it is missing) wears a lat/long picture, not the
        // per-cell atlas this patches: redraw it whole instead (rare; no fade).
        if (SphereGrid.IsCube(w, h) && !PlanetAppearance.OnGlobeShader(m))
        {
            g.pending.Clear(); g.pendingAll = false; g.fading.Clear();
            g.tex = null;   // RefreshTexture frees the texture on the material, whoever made it
            PlanetAppearance.RefreshTexture(b, b.visualObject);
            return;
        }

        // Our texture must be the one on the globe, the right size; anything else (first step, the
        // appearance re-applied by a remodel, a resize) means start from a full paint.
        if (g.tex == null || g.w != w || g.h != h || m.mainTexture != g.tex)
        {
            InstallFresh(g, m, w, h);
            return;
        }

        float sea = b.terrainParams.SeaLevelOrNeutral;
        bool seaMoved = sea != g.paintedSea;

        if (g.pendingAll || seaMoved || g.pending.Count > 0)
        {
            bool startedFade = false;
            if (g.pendingAll || seaMoved)
            {
                // Every cell's colour re-derived (a cheap per-cell read) but only CHANGED ones touched.
                for (int i = 0; i < n; i++) Retarget(g, i, now, ref startedFade);
            }
            else
            {
                for (int k = 0; k < g.pending.Count; k++)
                    if ((uint)g.pending[k] < (uint)n) Retarget(g, g.pending[k], now, ref startedFade);
            }
            g.pending.Clear();
            g.pendingAll = false;
            g.paintedSea = sea;
            if (startedFade) { g.fadeStart = now; g.nextUpload = 0f; }
        }

        if (g.fading.Count == 0) return;
        if (now < g.nextUpload) return;
        g.nextUpload = now + 1f / FadeHz;

        float t = Mathf.Clamp01((now - g.fadeStart) / FadeSeconds);
        if (t >= 1f) { FinishFade(g); return; }
        float e = t * t * (3f - 2f * t);
        for (int k = 0; k < g.fading.Count; k++)
        {
            int i = g.fading[k];
            g.shown[i] = Color32.Lerp(g.from[i], g.to[i], e);
        }
        g.tex.SetPixels32(g.shown);
        g.tex.Apply(false);
    }

    // Point one cell at its current colour; start (or restart) its fade if that is a change.
    static void Retarget(Globe g, int i, float now, ref bool started)
    {
        var b = g.body;
        int w = g.w;
        // With the cell's coordinates, so the repaint carries the same per-cell variation BuildGrid does (2026-12-14).
        var c = SurfaceTextureRenderer.GridColor32(b, b.surface.tiles[i % w, i / w], i % w, i / w);
        var target = g.isFading[i] ? g.to[i] : g.shown[i];
        if (target.r == c.r && target.g == c.g && target.b == c.b && target.a == c.a) return;
        g.from[i] = g.shown[i];
        g.to[i] = c;
        if (!g.isFading[i]) { g.isFading[i] = true; g.fading.Add(i); }
        // Cells already mid-fade restart from where they are, with everything else, on the new clock.
        if (!started)
        {
            for (int k = 0; k < g.fading.Count; k++) { int j = g.fading[k]; g.from[j] = g.shown[j]; }
            started = true;
        }
    }

    static void FinishFade(Globe g)
    {
        for (int k = 0; k < g.fading.Count; k++)
        {
            int i = g.fading[k];
            g.shown[i] = g.to[i];
            g.isFading[i] = false;
        }
        g.fading.Clear();
        if (g.tex != null) { g.tex.SetPixels32(g.shown); g.tex.Apply(false); }
    }

    void InstallFresh(Globe g, Material m, int w, int h)
    {
        var b = g.body;
        int n = w * h;
        if (g.tex == null || g.w != w || g.h != h)
        {
            if (g.tex != null && m.mainTexture != g.tex) Destroy(g.tex);
            g.tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                // As PlanetAppearance.RefreshTexture sets them: wraps round the longitude, smooth on the sphere.
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            g.shown = new Color32[n];
            g.from = new Color32[n];
            g.to = new Color32[n];
            g.isFading = new bool[n];
            g.w = w; g.h = h;
        }
        g.fading.Clear();
        System.Array.Clear(g.isFading, 0, n);
        g.pending.Clear();
        g.pendingAll = false;

        SurfaceTextureRenderer.FillGrid(b, g.shown);
        g.tex.SetPixels32(g.shown);
        g.tex.Apply(false);
        g.paintedSea = b.terrainParams.SeaLevelOrNeutral;

        // The same hand-over RefreshTexture does: install ours, release the one it replaces (always a
        // texture made for this globe — the surface render — never a shared asset).
        var old = m.mainTexture as Texture2D;
        m.mainTexture = g.tex;
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", g.tex);
        if (old != null && old != g.tex) Destroy(old);
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }
}

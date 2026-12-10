using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// CONSTRUCTION ANIMATION — building sites that look like what is being built (2026-12-10)
//
// "Make the animations make sense with what is being built, dynamic and animated, and make sense for each
// different building tile type for each race."
//
// One component beside BuildingAnimator on the Planet View's map (BuildingAnimator.Attach adds it; that
// animator's old generic crane + weld for jobs steps aside, `Handles`). It watches the world's
// SurfaceBuildQueue and draws every job's site through ConstructionFx's rules: a recipe per CATEGORY
// (ConstructionAnimRecipes.cs), staged by the job's progress (survey → foundation → frame → cladding →
// finishing), in the owner's RACE flavour, with continuous motion (cranes swing, drills spin, sparks fly,
// workers walk) on GAME time — a paused game stands still, a paused job's crane stops.
//
// EVENTS, found by watching rather than hooking (no edit to the build systems):
//   a job leaves the queue finished          → the completion flourish: glow pop, ring, dust puff, lights on
//   a job leaves the queue unfinished        → it is dismantled: a small collapse in dust
//   a standing building disappears           → demolition: collapse, chunks thrown, a long dust cloud
//   a standing building's level/type changes → upgrade: scaffolding wraps it, sparks, a shine, a pop
//
// BUDGET (ConstructionFx: the Combat effects quality caps the counts):
//   * only sites inside the map's viewport are drawn; of those, at most MaxAnimatedSites move (running
//     jobs first); the rest are drawn as a still picture of their stage, no particles;
//   * everything is ONE ConstructionAnimGraphic mesh (plus its seam twin), filled from a fixed quad array;
//     sites, events and particles are pooled; the frame allocates nothing;
//   * nothing below 6 px per tile; below 14 px no particles;
//   * the queue is compared 4x a second; the buildings only when their signature changes. It reads the
//     building and job lists and never the terrain, so it adds nothing to terraforming's cost.
// ============================================================================================
public partial class ConstructionAnim : MonoBehaviour
{
    /// True once a construction animator exists: BuildingAnimator then leaves job sites to it.
    /// A count, not a flag: a rebuilt map attaches its new animator before the old one's deferred
    /// OnDestroy runs, and a flag would be cleared under the live one.
    public static bool Handles => attached > 0;
    static int attached;

    SurfaceFx host;
    RectTransform root;
    RectTransform viewport;
    ConstructionAnimGraphic gfx, twin;
    CelestialBody cur;

    public static ConstructionAnim Attach(SurfaceFx fx, RectTransform root, RectTransform below)
    {
        var a = fx.gameObject.AddComponent<ConstructionAnim>();
        a.host = fx;
        a.root = root;
        a.gfx = ConstructionAnimGraphic.Create(root, "ConstructionAnim");
        // Above the working animations (a crane over smoke is fine; smoke through a crane is not), below
        // SurfaceFx's content — power flow and areas of effect stay on top.
        if (below != null) a.gfx.transform.SetSiblingIndex(below.GetSiblingIndex() + 1);
        a.gfx.gameObject.SetActive(false);
        var mask = root.GetComponentInParent<RectMask2D>();
        a.viewport = mask != null ? mask.rectTransform : null;
        attached++;
        return a;
    }

    void OnDestroy() { if (attached > 0) attached--; }

    // ---- Pools ----------------------------------------------------------------------------------------

    sealed class Site
    {
        public SurfaceBuildJob job;
        public SurfaceBuildingType type;
        public ConstructionCategory cat;
        public int sub, sp;
        public float seed, clock, p;
        public bool paused, delivered, visible, animated;
        public float x0, y0, x1, y1, w, h, cx, cy;
        public readonly List<Vector2Int> cells = new List<Vector2Int>();
        public readonly List<Vector2Int> sweep = new List<Vector2Int>();
        public readonly List<Vector3Int> runs = new List<Vector3Int>();   // (y, x0, x1)
        public readonly Vector2Int[] rigs = new Vector2Int[4];
        public int rigCount;
        public readonly Vector2[] stakes = new Vector2[4];
        public readonly float[] timers = new float[8];
    }

    enum EvKind { Complete, Demolish, Upgrade }

    sealed class Event
    {
        public EvKind kind;
        public int sp;
        public float age, life, seed;
        public float x0, y0, x1, y1;
        public bool puffed;
        public readonly List<Vector2Int> cells = new List<Vector2Int>();
        public readonly float[] timers = new float[8];
    }

    struct Particle
    {
        public float x, y, vx, vy, age, life, s0, s1, grav, rot, spin;
        public Color col;
        public byte spr;
    }

    readonly List<Site> sites = new List<Site>();
    readonly Stack<Site> sitePool = new Stack<Site>();
    readonly List<Event> events = new List<Event>();
    readonly Stack<Event> eventPool = new Stack<Event>();
    readonly Particle[] parts = new Particle[ConstructionFx.ParticlePool];
    int partCount;

    // ---- The frame ------------------------------------------------------------------------------------

    float nextSync, lastSync = -10f;
    int W => cur != null && cur.surface != null ? cur.surface.width : 1;
    int H => cur != null && cur.surface != null ? cur.surface.height : 1;
    float TilePx => root.rect.width / Mathf.Max(1, W);

    void LateUpdate()
    {
        bool visible = host != null && (host.Visible == null || host.Visible());
        var b = host != null && host.Body != null ? host.Body() : null;
        if (!visible || b == null || b.surface == null)
        {
            DropTransient();   // a flourish is not replayed, stale, when the window reopens
            Show(false);
            return;
        }
        if (b != cur) ResetWorld(b);

        float now = Time.unscaledTime;
        if (now >= nextSync)
        {
            // Events only for what changed while we were watching: a job that finished while the window was
            // shut is not celebrated on reopening.
            bool live = now - lastSync < 1f;
            nextSync = now + 0.25f; lastSync = now;
            Sync(live);
        }

        // GAME time: stops when the game is paused; at high speeds the motion is capped at 3x so a
        // ten-times game does not turn a building site into a strobe.
        float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime) * Mathf.Clamp(Time.timeScale, 0f, 3f);

        float px = TilePx;
        if (px < 6f) { DropTransient(); Show(false); return; }   // events only age while drawn: drop, don't freeze them
        if (sites.Count == 0 && events.Count == 0 && partCount == 0) { Show(false); return; }
        Show(true);

        // Nothing moves and nothing changed: the mesh from last frame is still right (a pan or zoom moves
        // or re-lays the same mesh; only a change in what is on screen needs a refill).
        bool fine = px >= 14f;
        if (ViewRect() || fine != lastFine) dirty = true;
        lastFine = fine;
        bool still = dt <= 0f && !dirty;
        dirty = false;
        if (still) { TickSeam(); return; }

        quadCount = 0;
        PickAnimated();
        for (int i = 0; i < sites.Count; i++)
        {
            var s = sites[i];
            if (!s.visible) continue;
            if (s.job != null) s.p = Mathf.Clamp01(s.job.Progress);   // every frame: in step with the art's fill line
            DrawSite(s, dt, s.animated, fine);
        }
        int maxEv = ConstructionFx.MaxEvents;
        for (int i = events.Count - 1; i >= 0; i--)
        {
            var e = events[i];
            e.age += dt;
            if (e.age >= e.life) { events.RemoveAt(i); eventPool.Push(e); continue; }
            if (i < events.Count - maxEv) continue;   // over budget: the oldest run on unseen
            if (Overlaps(e.x0, e.y0, e.x1, e.y1)) DrawEvent(e, dt, fine);
        }
        TickParticles(dt);
        DrawParticles();
        committedThisFrame = gfx.Commit(quadCount, W, H);
        TickSeam();
    }

    bool dirty = true, lastFine;

    void Show(bool on)
    {
        if (gfx != null && gfx.gameObject.activeSelf != on) { gfx.gameObject.SetActive(on); dirty = true; }
        if (!on && twin != null && twin.gameObject.activeSelf) twin.gameObject.SetActive(false);
    }

    void DropTransient()
    {
        if (events.Count == 0 && partCount == 0) return;
        for (int i = 0; i < events.Count; i++) eventPool.Push(events[i]);
        events.Clear();
        partCount = 0;
        dirty = true;
    }

    void ResetWorld(CelestialBody b)
    {
        cur = b;
        for (int i = 0; i < sites.Count; i++) sitePool.Push(sites[i]);
        sites.Clear();
        for (int i = 0; i < events.Count; i++) eventPool.Push(events[i]);
        events.Clear();
        partCount = 0;
        snapValid = false;
        nextSync = 0f;
        dirty = true;
    }

    // ---- Across the seam: the twin draws the same list one world over ------------------------------------

    int lastSide = int.MinValue;

    void TickSeam()
    {
        bool on = gfx.gameObject.activeSelf && host.Wraps != null && host.Wraps();
        if (twin == null)
        {
            if (!on) return;
            twin = ConstructionAnimGraphic.Create(root, "ConstructionAnimSeam", false);
            twin.transform.SetSiblingIndex(gfx.transform.GetSiblingIndex() + 1);
        }
        if (twin.gameObject.activeSelf != on) twin.gameObject.SetActive(on);
        if (!on) return;
        int side = host.WrapSide != null ? host.WrapSide() : 0;
        // Re-laid whenever the source was (the source's Commit dirtied it this frame) or the side moved.
        if (side != lastSide || committedThisFrame) twin.ShareFrom(gfx, side);
        lastSide = side;
        committedThisFrame = false;
    }

    bool committedThisFrame;

    // ---- Which sites are on screen, and which of them move ------------------------------------------------

    static readonly Vector3[] corners = new Vector3[4];
    float vx0, vy0, vx1, vy1;
    bool viewAll;

    /// The viewport in grid units. True when it moved by half a tile or more since the last fill.
    bool ViewRect()
    {
        viewAll = viewport == null;
        if (viewAll) return false;
        viewport.GetWorldCorners(corners);
        var r = root.rect;
        var a = root.InverseTransformPoint(corners[0]);
        var c = root.InverseTransformPoint(corners[2]);
        float w = Mathf.Max(1e-3f, r.width), h = Mathf.Max(1e-3f, r.height);
        vx0 = (Mathf.Min(a.x, c.x) - r.xMin) / w * W; vx1 = (Mathf.Max(a.x, c.x) - r.xMin) / w * W;
        vy0 = (Mathf.Min(a.y, c.y) - r.yMin) / h * H; vy1 = (Mathf.Max(a.y, c.y) - r.yMin) / h * H;
        bool moved = Mathf.Abs(vx0 - lvx0) > 0.5f || Mathf.Abs(vy0 - lvy0) > 0.5f || Mathf.Abs(vx1 - lvx1) > 0.5f || Mathf.Abs(vy1 - lvy1) > 0.5f;
        if (moved) { lvx0 = vx0; lvy0 = vy0; lvx1 = vx1; lvy1 = vy1; }
        return moved;
    }

    float lvx0, lvy0, lvx1, lvy1;

    /// Is this box (grid units, with a margin for cranes and smoke) on screen — here or one world over?
    bool Overlaps(float x0, float y0, float x1, float y1)
    {
        if (viewAll) return true;
        y0 -= 1f; y1 += 2f; x0 -= 1.5f; x1 += 1.5f;
        if (y1 < vy0 || y0 > vy1) return false;
        int w = W;
        for (int k = -1; k <= 1; k++)
            if (x1 + k * w >= vx0 && x0 + k * w <= vx1) return true;
        return false;
    }

    void PickAnimated()
    {
        int cap = ConstructionFx.MaxAnimatedSites, n = 0;
        // Running jobs first (they are the ones whose progress moves), then the rest of what is on screen.
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < sites.Count; i++)
            {
                var s = sites[i];
                if (pass == 0) { s.visible = Overlaps(s.x0, s.y0, s.x1, s.y1); s.animated = false; }
                if (!s.visible || s.animated) continue;
                bool running = !s.paused && s.delivered;
                if ((pass == 0) != running) continue;
                if (n < cap) { s.animated = true; n++; }
            }
    }

    // ---- Following the queue ----------------------------------------------------------------------------

    void Sync(bool live)
    {
        if (cur == null) return;
        if (viewport == null) { var m = root.GetComponentInParent<RectMask2D>(); if (m != null) viewport = m.rectTransform; }
        var jobs = SurfaceBuildQueue.Peek(cur);
        int sp = BuildingArt.SpeciesOf(cur);

        // Sites whose job has left the queue: finished, or cancelled.
        for (int i = sites.Count - 1; i >= 0; i--)
        {
            var s = sites[i];
            bool still = false;
            if (jobs != null) for (int j = 0; j < jobs.Count; j++) if (jobs[j] == s.job) { still = true; break; }
            if (still) continue;
            bool done = live && s.job != null && (s.job.Progress >= 0.999f || BuiltOver(s));
            if (live) AddEvent(done ? EvKind.Complete : EvKind.Demolish, s.sp, s.x0, s.y0, s.x1, s.y1, s.cells, done ? 1.6f : 1.1f);
            sites.RemoveAt(i);
            sitePool.Push(s);
            dirty = true;
        }

        // New jobs, and the live state of the rest.
        if (jobs != null)
            for (int j = 0; j < jobs.Count; j++)
            {
                var job = jobs[j];
                if (job == null || job.cells == null || job.cells.Count == 0) continue;
                Site s = null;
                for (int i = 0; i < sites.Count; i++) if (sites[i].job == job) { s = sites[i]; break; }
                if (s == null) { s = NewSite(job, sp); dirty = true; }
                float p = Mathf.Clamp01(job.Progress);
                if (p != s.p || s.paused != job.paused) dirty = true;
                s.p = p;
                s.paused = job.paused;
                s.delivered = job.deliveryLeft <= 0f;
                s.sp = sp;
            }

        SyncBuildings(live);
    }

    /// A finished building now stands on the site's first cell (Dev Mode's FinishNow completes without
    /// running the clock to the end).
    bool BuiltOver(Site s) => s.cells.Count > 0 && SurfaceBuildManager.At(cur, s.cells[0].x, s.cells[0].y) != null;

    Site NewSite(SurfaceBuildJob job, int sp)
    {
        var s = sitePool.Count > 0 ? sitePool.Pop() : new Site();
        s.job = job; s.type = job.type; s.sp = sp;
        ConstructionFx.TryCategory(job.type, out s.cat, out s.sub);
        s.clock = 0f; s.p = Mathf.Clamp01(job.Progress); s.paused = job.paused; s.delivered = job.deliveryLeft <= 0f;
        for (int i = 0; i < s.timers.Length; i++) s.timers[i] = 0f;
        s.cells.Clear();
        for (int i = 0; i < job.cells.Count; i++) s.cells.Add(job.cells[i]);
        Layout(s);
        sites.Add(s);
        return s;
    }

    static int SerpCompare(Vector2Int a, Vector2Int b)
    {
        if (a.y != b.y) return a.y.CompareTo(b.y);
        return (a.y & 1) != 0 ? b.x.CompareTo(a.x) : a.x.CompareTo(b.x);
    }
    static readonly System.Comparison<Vector2Int> serpCompare = SerpCompare;
    static int RowCompare(Vector2Int a, Vector2Int b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x);
    static readonly System.Comparison<Vector2Int> rowCompare = RowCompare;
    static readonly List<Vector2Int> scratch = new List<Vector2Int>();

    /// The site's geometry, once: bounds, row runs (one slab quad per run), the serpentine sweep, the rig
    /// cells and the survey stakes.
    static void Layout(Site s)
    {
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, sx = 0f, sy = 0f;
        foreach (var c in s.cells)
        {
            x0 = Mathf.Min(x0, c.x); y0 = Mathf.Min(y0, c.y); x1 = Mathf.Max(x1, c.x + 1); y1 = Mathf.Max(y1, c.y + 1);
            sx += c.x + 0.5f; sy += c.y + 0.5f;
        }
        s.x0 = x0; s.y0 = y0; s.x1 = x1; s.y1 = y1; s.w = x1 - x0; s.h = y1 - y0;
        s.cx = sx / s.cells.Count; s.cy = sy / s.cells.Count;
        var o = s.cells[0];
        s.seed = Mathf.Repeat(o.x * 0.37f + o.y * 0.71f + (int)s.type * 0.13f, 1f) * 10f;

        // Row runs.
        s.runs.Clear();
        scratch.Clear(); scratch.AddRange(s.cells); scratch.Sort(rowCompare);
        for (int i = 0; i < scratch.Count;)
        {
            int y = scratch[i].y, a = scratch[i].x, e = a;
            int j = i + 1;
            while (j < scratch.Count && scratch[j].y == y && scratch[j].x == e + 1) { e = scratch[j].x; j++; }
            s.runs.Add(new Vector3Int(y, a, e + 1));
            i = j;
        }

        // The serpentine (farm tilling, solar panels) and the rigs picked evenly along it.
        s.sweep.Clear(); s.sweep.AddRange(s.cells); s.sweep.Sort(serpCompare);
        if (s.cat == ConstructionCategory.Mine && s.sub == ConstructionFx.MineDeepCore)
        {
            s.rigCount = 1;
            s.rigs[0] = s.sweep[s.sweep.Count / 2];
        }
        else
        {
            int nr = Mathf.Min(4, Mathf.Max(1, Mathf.RoundToInt(s.cells.Count / 2f)));
            s.rigCount = nr;
            for (int i = 0; i < nr; i++) s.rigs[i] = s.sweep[Mathf.Min(s.sweep.Count - 1, (int)((i + 0.5f) * s.sweep.Count / nr))];
        }

        // Stakes: the corner of the cell nearest each corner of the box, so an L or a road is staked on itself.
        for (int k = 0; k < 4; k++)
        {
            float bx = (k & 1) != 0 ? x1 : x0, by = (k & 2) != 0 ? y1 : y0;
            var best = s.cells[0]; float bd = float.MaxValue;
            foreach (var c in s.cells)
            {
                float d = Mathf.Abs(c.x + 0.5f - bx) + Mathf.Abs(c.y + 0.5f - by);
                if (d < bd) { bd = d; best = c; }
            }
            s.stakes[k] = new Vector2(best.x + ((k & 1) != 0 ? 1 : 0), best.y + ((k & 2) != 0 ? 1 : 0));
        }
    }

    // ---- Following the standing buildings (demolition, upgrades) ---------------------------------------------

    struct Snap { public int type, level; public float x0, y0, x1, y1; }
    Dictionary<PlacedBuilding, Snap> snap = new Dictionary<PlacedBuilding, Snap>();
    Dictionary<PlacedBuilding, Snap> snapNext = new Dictionary<PlacedBuilding, Snap>();
    bool snapValid;
    long snapSig;
    static readonly List<PlacedBuilding> emptyBuildings = new List<PlacedBuilding>();

    static long Mix(long k, long v) { unchecked { return (k ^ v) * 1099511628211L; } }

    void SyncBuildings(bool live)
    {
        var list = cur.placedBuildings;   // not SurfaceBuildManager.On: that allocates an empty list for a bare world
        if (list == null) list = emptyBuildings;
        long k = 1469598103934665603L;
        k = Mix(k, list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i];
            if (p == null) continue;
            k = Mix(k, p.type); k = Mix(k, p.x * 7919L + p.y); k = Mix(k, p.level); k = Mix(k, p.TileCount);
        }
        if (snapValid && k == snapSig) return;

        // Something changed: take a new snapshot (footprints are read only now, on a change).
        snapNext.Clear();
        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i];
            if (p == null || snapNext.ContainsKey(p)) continue;
            var cells = SurfaceBuildingDatabase.Footprint(p);
            if (cells == null || cells.Count == 0) continue;
            var sn = new Snap { type = p.type, level = p.level, x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue };
            foreach (var c in cells) { sn.x0 = Mathf.Min(sn.x0, c.x); sn.y0 = Mathf.Min(sn.y0, c.y); sn.x1 = Mathf.Max(sn.x1, c.x + 1); sn.y1 = Mathf.Max(sn.y1, c.y + 1); }
            snapNext[p] = sn;
        }

        if (snapValid && live)
        {
            int sp = BuildingArt.SpeciesOf(cur);
            int changes = 0;
            foreach (var kv in snap) if (!snapNext.ContainsKey(kv.Key)) changes++;
            // A load, a world rebuilt by a dev tool, a mass clearing: not a demolition show.
            if (changes <= 12)
            {
                foreach (var kv in snap)
                {
                    var o = kv.Value;
                    if (snapNext.TryGetValue(kv.Key, out var n))
                    {
                        if (n.level > o.level || n.type != o.type)
                            AddEvent(EvKind.Upgrade, sp, n.x0, n.y0, n.x1, n.y1, null, 2.4f);
                        continue;
                    }
                    // Gone. Merged into a neighbour / replaced by a grown town: something new stands on it.
                    bool replaced = false;
                    float mx = o.x0 + 0.5f, my = o.y0 + 0.5f;
                    foreach (var nv in snapNext.Values)
                        if (mx >= nv.x0 && mx <= nv.x1 && my >= nv.y0 && my <= nv.y1) { replaced = true; break; }
                    if (!replaced) AddEvent(EvKind.Demolish, sp, o.x0, o.y0, o.x1, o.y1, null, 1.8f);
                }
            }
        }
        var t = snap; snap = snapNext; snapNext = t;
        snapSig = k;
        snapValid = true;
    }

    void AddEvent(EvKind kind, int sp, float x0, float y0, float x1, float y1, List<Vector2Int> cells, float life)
    {
        if (events.Count >= ConstructionFx.EventPool) { eventPool.Push(events[0]); events.RemoveAt(0); }
        var e = eventPool.Count > 0 ? eventPool.Pop() : new Event();
        e.kind = kind; e.sp = sp; e.age = 0f; e.life = life; e.puffed = false;
        e.x0 = x0; e.y0 = y0; e.x1 = x1; e.y1 = y1;
        e.seed = Mathf.Repeat(x0 * 0.37f + y0 * 0.71f, 1f) * 10f;
        for (int i = 0; i < e.timers.Length; i++) e.timers[i] = 0f;
        e.cells.Clear();
        if (cells != null) e.cells.AddRange(cells);
        else
            for (int y = (int)y0; y < (int)y1 && e.cells.Count < 24; y++)
                for (int x = (int)x0; x < (int)x1 && e.cells.Count < 24; x++) e.cells.Add(new Vector2Int(x, y));
        events.Add(e);
        dirty = true;
    }

    // ---- Particles (a fixed pool) ------------------------------------------------------------------------

    void Emit(float x, float y, float vx, float vy, float life, float s0, float s1, Color col, float grav, int spr = ConstructionAnimGraphic.SoftDot, float spin = 0f)
    {
        if (partCount >= Mathf.Min(parts.Length, ConstructionFx.MaxParticles)) return;
        int i = partCount++;
        parts[i] = new Particle
        {
            x = x, y = y, vx = vx, vy = vy, age = 0f, life = life, s0 = s0, s1 = s1, col = col, grav = grav,
            spr = (byte)spr, rot = Random.Range(0f, 6.28f), spin = spin
        };
    }

    void TickParticles(float dt)
    {
        if (dt <= 0f) return;
        for (int i = partCount - 1; i >= 0; i--)
        {
            parts[i].age += dt;
            if (parts[i].age >= parts[i].life)
            {
                parts[i] = parts[partCount - 1];
                partCount--;
                continue;
            }
            parts[i].vy += parts[i].grav * dt;
            parts[i].x += parts[i].vx * dt;
            parts[i].y += parts[i].vy * dt;
            parts[i].rot += parts[i].spin * dt;
        }
    }

    void DrawParticles()
    {
        for (int i = 0; i < partCount; i++)
        {
            var q = parts[i];
            float k = q.age / q.life;
            float s = Mathf.Lerp(q.s0, q.s1, k);
            float fade = q.spr == ConstructionAnimGraphic.Diamond ? Mathf.Sin(Mathf.PI * k) : 1f - k;
            float rot = q.spr == ConstructionAnimGraphic.Streak ? Mathf.Atan2(q.vy, q.vx) : q.rot;
            RawQuad(q.x, q.y, q.spr == ConstructionAnimGraphic.Streak ? s * 2.6f : s, s, rot, q.spr, A(q.col, fade), false, 1f);
        }
    }

    // ---- The quad list --------------------------------------------------------------------------------------

    int quadCount, siteQuads;
    const int SiteQuadCap = 220;

    /// A quad straight into the overlay (particles and events are not counted against a site's cap).
    void RawQuad(float x, float y, float w, float h, float rot, int spr, Color col, bool pivotLeft, float minPx)
    {
        if (col.a <= 0.01f || quadCount >= ConstructionAnimGraphic.MaxQuads) return;
        var buf = gfx.Buffer;
        buf[quadCount].x = x; buf[quadCount].y = y; buf[quadCount].w = w; buf[quadCount].h = h;
        buf[quadCount].rot = rot; buf[quadCount].minPx = minPx; buf[quadCount].spr = (byte)spr;
        buf[quadCount].pivotLeft = pivotLeft; buf[quadCount].col = col;
        quadCount++;
    }

    void Q(float x, float y, float w, float h, float rot, int spr, Color col, bool pivotLeft, float minPx)
    {
        if (siteQuads >= SiteQuadCap) return;
        siteQuads++;
        RawQuad(x, y, w, h, rot, spr, col, pivotLeft, minPx);
    }

    static Color A(Color c, float a) => new Color(c.r, c.g, c.b, c.a * a);
    static Color Mix(Color x, Color y, float t) => Color.Lerp(x, y, t);
    static float Smooth(float u) { u = Mathf.Clamp01(u); return u * u * (3f - 2f * u); }
    static float Hash(float i) { float s = Mathf.Sin(i * 12.9898f + 78.233f) * 43758.5453f; return s - Mathf.Floor(s); }
}

using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// SPACE BATTLE FX — the space battle sandbox's effects: bolts, beams, impacts, shield hex ripples, hull scars,
// breaches venting, explosions, capital break-up flashes, escape pods and debris (2026-12-18)
//
// Jacob: "I want to be able to have space battles and space station takeovers..." — the A5 look
// (docs/battle-theatres.md §1 "Assets needed", SpaceFx / SpaceFxFamilies) in the sandbox's own arena.
//
// SpaceFx itself is bound to the 4X map (Units, ShipLights, system-view culling), so the sandbox draws the
// same looks from the same parts: FxKit's soft dot, streak, ring and smoke textures and SpaceFx's instanced
// glow shader (FX/SpaceFxInstancedGlow: additive, per-instance colour). EVERYTHING here is a fixed pool of
// structs drawn with Graphics.RenderMeshInstanced — one draw per texture per 1023 quads, no GameObject per
// effect, no allocation per frame:
//
//   glows    billboards (flashes, fireballs, embers, beacons, frost puffs), streaks (bolts, sparks, tracers)
//            and flat quads (shield hex ripples facing out of the bubble, shock rings in a hull's plane).
//            A glow can ride a ship (scars, embers, shield ripples stay on the moving hull).
//   beams    the spinal lance and point-defence tracers: stretched streak quads between two points.
//   bodies   escape pods (lit capsules, blinking amber beacons) and hull debris (lit chunks), instanced with
//            the GroundUnit material.
// Rounds in flight are drawn from SbWorld.rounds each frame (no state of their own).
// Pixel floors (FxKit.WorldPerPixel) keep far bolts and flashes visible as a few pixels.
// ============================================================================================
public sealed class SbFx
{
    enum Tex { Dot, Streak, Ring, Hex, Smoke }
    enum Orient : byte { Billboard, Streak, Flat }

    struct Glow
    {
        public bool on;
        public Tex tex; public Orient orient;
        public Vector3 pos, vel, dir;
        public float drag, age, life, s0, s1, stretch, flicker, minPx;
        public Color c0, c1;
        public SbShip follow; public Vector3 local, localDir;
        public bool bump;
    }

    struct Body { public bool on; public bool pod; public Vector3 pos, vel; public Quaternion rot; public Vector3 spin; public float age, life, size, phase; }

    const int GlowCap = 3000, BodyCap = 320;
    readonly Glow[] glows = new Glow[GlowCap];
    readonly Body[] bodies = new Body[BodyCap];
    int glowNext, bodyNext;
    public int LiveGlows { get; private set; }

    // draw buffers (per texture)
    const int Batch = 1023;
    readonly Matrix4x4[][] mats = new Matrix4x4[5][];
    readonly Vector4[][] cols = new Vector4[5][];
    readonly int[] counts = new int[5];
    readonly Material[] matFor = new Material[5];
    readonly MaterialPropertyBlock[] mpb = new MaterialPropertyBlock[5];
    readonly Matrix4x4[] podMats = new Matrix4x4[Batch], chunkMats = new Matrix4x4[Batch];
    Mesh quad, podMesh, chunkMesh;
    bool ready;
    static readonly int InstColorId = Shader.PropertyToID("_InstColor");
    readonly Transform root;

    public SbFx(Transform root)
    {
        this.root = root;
        for (int i = 0; i < 5; i++) { mats[i] = new Matrix4x4[Batch]; cols[i] = new Vector4[Batch]; mpb[i] = new MaterialPropertyBlock(); }
    }

    void Ensure()
    {
        if (ready) return;
        ready = true;
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad = q.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(q);
        var glow = Resources.Load<Shader>("Shaders/SpaceFxInstancedGlow");
        if (glow == null) glow = Shader.Find("FX/SpaceFxInstancedGlow");
        Texture[] tex = { FxKit.Dot(), FxKit.StreakTex(), FxKit.RingTex(), HexTex(), FxKit.SmokeTex() };
        for (int i = 0; i < 5; i++)
            if (glow != null && glow.isSupported) matFor[i] = new Material(glow) { name = "SbFx " + (Tex)i, enableInstancing = true, mainTexture = tex[i] };
        // Pods: a small capsule with a window band; debris: a bent plate.
        var b = new UnitMeshBuilder();
        b.Cyl(new Vector3(0f, -0.9f, 0f), new Vector3(0f, 0.9f, 0f), 0.55f, UnitPaint.Plain(0.75f, 0.74f, 0.7f), 8);
        b.Ball(new Vector3(0f, 0.9f, 0f), 0.55f, UnitPaint.Plain(0.75f, 0.74f, 0.7f), 6);
        b.Cyl(new Vector3(0f, 0.2f, 0f), new Vector3(0f, 0.45f, 0f), 0.57f, UnitPaint.Glow(new Color(1f, 0.7f, 0.3f)), 8);
        b.Cone(new Vector3(0f, -0.9f, 0f), new Vector3(0f, -1.3f, 0f), 0.45f, UnitPaint.Plain(0.3f, 0.3f, 0.32f), 6);
        podMesh = b.ToMesh("SbPod");
        var c = new UnitMeshBuilder();
        c.Box(Vector3.zero, new Vector3(1f, 0.18f, 0.7f), UnitPaint.Plain(0.32f, 0.32f, 0.34f));
        c.Box(new Vector3(0.35f, 0.2f, 0.1f), new Vector3(0.4f, 0.4f, 0.3f), Quaternion.Euler(0f, 30f, 25f), UnitPaint.Plain(0.22f, 0.21f, 0.2f));
        c.Box(new Vector3(-0.3f, -0.1f, -0.2f), new Vector3(0.3f, 0.12f, 0.5f), UnitPaint.Glow(new Color(1f, 0.45f, 0.15f)));
        chunkMesh = c.ToMesh("SbChunk");
    }

    static Texture2D hexTex;
    /// A hexagon-cell grid that fades out from the centre: the shield ripple (like ShieldBubble's hex shell).
    static Texture2D HexTex()
    {
        if (hexTex != null) return hexTex;
        const int N = 128;
        hexTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "SbHex", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[N * N];
        float cell = 0.16f;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                // Distance to the nearest hex edge (axial coordinates).
                float qx = u / cell, qy = v / cell;
                float hx = qx * 2f / 3f, hy = (-qx / 3f + Mathf.Sqrt(3f) / 3f * qy);
                float hz = -hx - hy;
                float rx = Mathf.Round(hx), ry = Mathf.Round(hy), rz = Mathf.Round(hz);
                float dx = Mathf.Abs(rx - hx), dy = Mathf.Abs(ry - hy), dz = Mathf.Abs(rz - hz);
                float edge = Mathf.Max(dx, Mathf.Max(dy, dz));
                float line = Mathf.Clamp01((edge - 0.36f) / 0.14f);
                float fade = Mathf.Clamp01(1f - r) ;
                float a = (line * 0.85f + 0.15f) * fade * fade;
                float ring = Mathf.Clamp01(1f - Mathf.Abs(r - 0.82f) / 0.12f) * 0.6f;
                a = Mathf.Clamp01(a + ring * fade);
                px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        hexTex.SetPixels32(px); hexTex.Apply();
        return hexTex;
    }

    // =========================================================================================
    // spawning
    // =========================================================================================

    int Alloc()
    {
        for (int k = 0; k < GlowCap; k++)
        {
            int i = (glowNext + k) % GlowCap;
            if (!glows[i].on) { glowNext = (i + 1) % GlowCap; return i; }
        }
        int j = glowNext; glowNext = (glowNext + 1) % GlowCap;   // full: recycle the oldest slot
        return j;
    }

    ref Glow G(Tex tex, Orient o, Vector3 pos, Vector3 vel, float life, float s0, float s1, Color c0, Color c1)
    {
        int i = Alloc();
        ref var g = ref glows[i];
        g = default;
        g.on = true; g.tex = tex; g.orient = o; g.pos = pos; g.vel = vel; g.life = Mathf.Max(0.02f, life);
        g.s0 = s0; g.s1 = s1; g.c0 = c0; g.c1 = c1; g.dir = vel.sqrMagnitude > 1e-6f ? vel.normalized : Vector3.up;
        g.minPx = 1.5f;
        return ref g;
    }

    static Color A(Color c, float a) => new Color(c.r, c.g, c.b, a);

    public void Muzzle(Vector3 at, Vector3 dir, Color c, float size)
    {
        G(Tex.Dot, Orient.Billboard, at, dir * 30f, 0.08f, size * 2.2f, size * 0.8f, A(c, 1f), A(c, 0f));
    }

    public void Tracer(Vector3 from, Vector3 to, Color c, float life)
    {
        ref var g = ref G(Tex.Streak, Orient.Streak, (from + to) * 0.5f, Vector3.zero, life, 0.7f, 0.5f, A(c, 0.9f), A(c, 0f));
        g.dir = (to - from).normalized; g.stretch = (to - from).magnitude / 0.7f; g.minPx = 1f;
    }

    public void Beam(Vector3 from, Vector3 to, Color c, float width, float life)
    {
        ref var g = ref G(Tex.Streak, Orient.Streak, (from + to) * 0.5f, Vector3.zero, life, width, width * 0.3f, A(c, 1f), A(c, 0f));
        g.dir = (to - from).normalized; g.stretch = (to - from).magnitude / width;
        ref var h = ref G(Tex.Streak, Orient.Streak, (from + to) * 0.5f, Vector3.zero, life * 0.7f, width * 0.35f, width * 0.1f, new Color(3f, 3f, 3.2f, 1f), new Color(1f, 1f, 1f, 0f));
        h.dir = g.dir; h.stretch = (to - from).magnitude / (width * 0.35f);
        Flash(to, width * 3f, c, 0.4f);
    }

    public void Flash(Vector3 at, float size, Color c, float life)
    {
        ref var g = ref G(Tex.Dot, Orient.Billboard, at, Vector3.zero, life, size, size * 1.6f, A(c, 1f), A(c, 0f));
        g.minPx = 3f;
    }

    public void Trail(Vector3 at, Color c, float size)
    {
        G(Tex.Smoke, Orient.Billboard, at, Random.insideUnitSphere * 1.5f, 0.9f, size, size * 3f, A(c, 0.35f), A(c, 0f));
    }

    public void Smoke(Vector3 at, Vector3 vel)
    {
        G(Tex.Smoke, Orient.Billboard, at, vel + Random.insideUnitSphere * 3f, 1.4f, 2f, 7f, new Color(0.6f, 0.45f, 0.35f, 0.45f), new Color(0.2f, 0.18f, 0.16f, 0f));
        if (Random.value < 0.35f) G(Tex.Dot, Orient.Billboard, at, vel, 0.25f, 1.6f, 0.6f, new Color(2.4f, 1.1f, 0.3f, 1f), new Color(1f, 0.3f, 0.1f, 0f));
    }

    public void Flare(Vector3 at, Vector3 vel)
    {
        ref var g = ref G(Tex.Dot, Orient.Billboard, at, vel, Random.Range(2f, 3f), 4f, 2f, new Color(3f, 2.2f, 1.4f, 1f), new Color(2f, 0.8f, 0.3f, 0f));
        g.drag = 0.6f; g.flicker = 0.5f; g.minPx = 3f;
        G(Tex.Smoke, Orient.Billboard, at, vel * 0.5f, 2.5f, 2f, 9f, new Color(0.7f, 0.7f, 0.7f, 0.25f), new Color(0.3f, 0.3f, 0.3f, 0f));
    }

    public void Impact(Vector3 at, Vector3 normal, Color c, float size)
    {
        Flash(at, size * 1.6f, c, 0.16f);
        for (int i = 0; i < 4; i++)
        {
            Vector3 v = (normal + Random.insideUnitSphere * 0.8f).normalized * Random.Range(30f, 90f);
            ref var g = ref G(Tex.Streak, Orient.Streak, at, v, Random.Range(0.2f, 0.45f), size * 0.25f, size * 0.1f, new Color(2.6f, 1.8f, 0.9f, 1f), new Color(1.4f, 0.5f, 0.1f, 0f));
            g.stretch = 6f; g.drag = 1.5f;
        }
    }

    public void FlakBurst(Vector3 at, float radius)
    {
        Flash(at, radius * 0.5f, new Color(2.6f, 1.6f, 0.6f), 0.15f);
        G(Tex.Smoke, Orient.Billboard, at, Vector3.zero, 2.2f, radius * 0.35f, radius * 0.9f, new Color(0.35f, 0.3f, 0.28f, 0.55f), new Color(0.15f, 0.14f, 0.13f, 0f));
        for (int i = 0; i < 5; i++)
        {
            ref var g = ref G(Tex.Streak, Orient.Streak, at, Random.onUnitSphere * Random.Range(60f, 140f), 0.35f, 0.6f, 0.2f, new Color(2.4f, 1.5f, 0.6f, 1f), new Color(1f, 0.4f, 0.1f, 0f));
            g.stretch = 5f;
        }
    }

    public void Explosion(Vector3 at, float size, Color c, bool shards)
    {
        Flash(at, size * 1.3f, new Color(3f, 2.6f, 2f), 0.12f);
        int n = size > 30f ? 7 : 4;
        for (int i = 0; i < n; i++)
        {
            ref var g = ref G(Tex.Dot, Orient.Billboard, at + Random.insideUnitSphere * size * 0.3f, Random.insideUnitSphere * size * 0.6f, Random.Range(0.5f, 1.1f), size * 0.4f, size * Random.Range(0.9f, 1.4f), A(c, 1f), new Color(0.6f, 0.15f, 0.05f, 0f));
            g.drag = 1.2f; g.bump = true;
        }
        G(Tex.Smoke, Orient.Billboard, at, Vector3.zero, 2.6f, size * 0.5f, size * 1.8f, new Color(0.5f, 0.35f, 0.25f, 0.35f), new Color(0.1f, 0.1f, 0.1f, 0f));
        ref var ring = ref G(Tex.Ring, Orient.Billboard, at, Vector3.zero, 0.5f, size * 0.4f, size * 2.6f, new Color(2f, 1.6f, 1.2f, 0.8f), new Color(1f, 0.5f, 0.2f, 0f));
        int sparks = shards ? 10 : 6;
        for (int i = 0; i < sparks; i++)
        {
            ref var g = ref G(Tex.Streak, Orient.Streak, at, Random.onUnitSphere * Random.Range(size * 2f, size * 5f), Random.Range(0.4f, 0.9f), Mathf.Max(0.4f, size * 0.06f), size * 0.02f, new Color(2.8f, 2f, 1f, 1f), new Color(1.5f, 0.5f, 0.1f, 0f));
            g.stretch = 7f; g.drag = 0.8f;
        }
    }

    public void ReactorFlash(Vector3 at, float size)
    {
        Flash(at, size * 0.9f, new Color(2.2f, 2.6f, 3.2f), 0.6f);
        ref var e = ref G(Tex.Dot, Orient.Billboard, at, Vector3.zero, 6f, size * 0.25f, size * 0.12f, new Color(1.4f, 1.8f, 3f, 1f), new Color(0.6f, 0.3f, 1f, 0f));
        e.minPx = 4f;
        G(Tex.Ring, Orient.Billboard, at, Vector3.zero, 1.6f, size * 0.2f, size * 2.6f, new Color(1.6f, 2f, 3f, 0.9f), new Color(0.4f, 0.6f, 1.2f, 0f));
        ref var flat = ref G(Tex.Ring, Orient.Flat, at, Vector3.zero, 2.2f, size * 0.3f, size * 3.4f, new Color(1.2f, 1.6f, 2.6f, 0.8f), new Color(0.3f, 0.5f, 1f, 0f));
        flat.dir = Vector3.up;
        for (int i = 0; i < 6; i++)
        {
            ref var g = ref G(Tex.Dot, Orient.Billboard, at + Random.insideUnitSphere * size * 0.3f, Random.insideUnitSphere * size * 0.2f, Random.Range(1.5f, 3f), size * 0.15f, size * 0.5f, new Color(2.6f, 1.4f, 0.5f, 1f), new Color(0.5f, 0.1f, 0.05f, 0f));
            g.bump = true;
        }
    }

    public void ShieldHit(SbShip s, Vector3 at, float strength)
    {
        Color c = s.team == 0 ? new Color(0.5f, 1.4f, 2.6f) : new Color(2.6f, 0.9f, 0.5f);
        Vector3 n = s.Surface(at, out Vector3 sn) < s.boundR ? sn : (at - s.pos).normalized;
        if (s.Small) n = (at - s.pos).normalized;
        float size = s.Small ? s.spec.radius * 1.6f : Mathf.Lerp(18f, 60f, strength);
        ref var g = ref G(Tex.Hex, Orient.Flat, at, Vector3.zero, 0.55f, size * 0.4f, size * (1f + strength), A(c, Mathf.Lerp(0.7f, 1f, strength)), A(c, 0f));
        g.dir = n; g.follow = s; g.local = Quaternion.Inverse(s.rot) * (at - s.pos); g.localDir = Quaternion.Inverse(s.rot) * n;
        Flash(at, size * 0.25f, c, 0.12f);
    }

    public void ShieldBreak(Vector3 at, float r, int team)
    {
        Color c = team == 0 ? new Color(0.6f, 1.5f, 2.8f) : new Color(2.8f, 1f, 0.5f);
        G(Tex.Ring, Orient.Billboard, at, Vector3.zero, 0.7f, r, r * 1.8f, A(c, 1f), A(c, 0f));
        G(Tex.Hex, Orient.Billboard, at, Vector3.zero, 0.5f, r * 1.6f, r * 2.4f, A(c, 0.8f), A(c, 0f));
        for (int i = 0; i < 10; i++)
        {
            ref var g = ref G(Tex.Streak, Orient.Streak, at + Random.onUnitSphere * r, Random.onUnitSphere * r * 1.5f, 0.6f, r * 0.05f, r * 0.02f, A(c, 1f), A(c, 0f));
            g.stretch = 6f;
        }
    }

    /// A molten scar riding the hull: white-orange cooling to a dull red glow.
    public void Scar(SbShip s, Vector3 at, float severity)
    {
        float size = Mathf.Lerp(4f, 14f, severity);
        ref var g = ref G(Tex.Dot, Orient.Billboard, at, Vector3.zero, Mathf.Lerp(12f, 28f, severity), size, size * 0.6f, new Color(3f, 1.9f, 0.9f, 1f), new Color(0.5f, 0.08f, 0.02f, 0.4f));
        g.follow = s; g.local = Quaternion.Inverse(s.rot) * (at - s.pos); g.flicker = 0.15f;
    }

    /// A destroyed subsystem keeps burning.
    public void Ember(SbShip s, Vector3 local, float r)
    {
        ref var g = ref G(Tex.Dot, Orient.Billboard, s.World(local), Vector3.zero, 45f, r * 0.9f, r * 0.7f, new Color(2.6f, 1.1f, 0.35f, 1f), new Color(1.2f, 0.3f, 0.05f, 0.6f));
        g.follow = s; g.local = local; g.flicker = 0.45f; g.minPx = 2f;
    }

    /// A breach: frost venting out of the hull (and, when burning, fire that gutters out in vacuum).
    public void Vent(SbShip s, Vector3 local, bool fire)
    {
        Vector3 at = s.World(local);
        Vector3 n = (at - s.pos); n -= s.Fwd * Vector3.Dot(n, s.Fwd); n = n.sqrMagnitude > 1e-4f ? n.normalized : s.Up;
        for (int i = 0; i < 2; i++)
            G(Tex.Smoke, Orient.Billboard, at, n * Random.Range(8f, 20f) + s.vel + Random.insideUnitSphere * 3f, 1.6f, 3f, 14f, new Color(0.75f, 0.85f, 1f, 0.4f), new Color(0.4f, 0.5f, 0.6f, 0f));
        ref var ice = ref G(Tex.Dot, Orient.Billboard, at, n * 25f + s.vel, 1f, 1f, 0.3f, new Color(1.6f, 1.9f, 2.4f, 1f), new Color(0.8f, 0.9f, 1.2f, 0f));
        ice.flicker = 0.8f;
        if (fire)
        {
            ref var f = ref G(Tex.Dot, Orient.Billboard, at, Vector3.zero, 1.4f, 9f, 4f, new Color(2.6f, 1.2f, 0.3f, 1f), new Color(1f, 0.2f, 0.05f, 0f));
            f.follow = s; f.local = local; f.flicker = 0.5f;
        }
    }

    public void Pods(SbShip s, int n)
    {
        for (int k = 0; k < n; k++)
        {
            int i = bodyNext; bodyNext = (bodyNext + 1) % BodyCap;
            ref var b = ref bodies[i];
            Vector3 local = new Vector3(Random.Range(-1f, 1f) * s.spec.radius * 0.8f, Random.Range(-0.5f, 1f) * s.spec.radius * 0.6f, Random.Range(-0.4f, 0.4f) * s.spec.length);
            Vector3 at = s.World(local);
            Vector3 outDir = (at - s.pos); outDir -= s.Fwd * Vector3.Dot(outDir, s.Fwd);
            outDir = outDir.sqrMagnitude > 1e-3f ? outDir.normalized : Random.onUnitSphere;
            b = new Body { on = true, pod = true, pos = at, vel = s.vel + (outDir + Random.insideUnitSphere * 0.4f).normalized * Random.Range(18f, 40f), rot = Random.rotation, spin = Random.insideUnitSphere * 60f, life = 45f, size = Mathf.Clamp(s.spec.length / 60f, 1.4f, 3.5f), phase = Random.value };
            G(Tex.Dot, Orient.Billboard, at, b.vel, 0.6f, 4f, 2f, new Color(2.4f, 2f, 1.4f, 1f), new Color(2f, 1f, 0.3f, 0f));
        }
    }

    public void Debris(Vector3 at, Vector3 vel, float r, int n)
    {
        for (int k = 0; k < n; k++)
        {
            int i = bodyNext; bodyNext = (bodyNext + 1) % BodyCap;
            bodies[i] = new Body { on = true, pod = false, pos = at + Random.insideUnitSphere * r, vel = vel * 0.6f + Random.onUnitSphere * Random.Range(10f, 40f) * Mathf.Sqrt(r), rot = Random.rotation, spin = Random.insideUnitSphere * 200f, life = Random.Range(6f, 14f), size = Random.Range(0.4f, 1f) * Mathf.Max(1.5f, r * 0.4f) };
        }
    }

    // =========================================================================================
    // step and draw
    // =========================================================================================

    public void Step(float dt)
    {
        int live = 0;
        for (int i = 0; i < GlowCap; i++)
        {
            ref var g = ref glows[i];
            if (!g.on) continue;
            g.age += dt;
            if (g.age >= g.life || (g.follow != null && !g.follow.alive)) { g.on = false; g.follow = null; continue; }
            if (g.follow != null)
            {
                g.pos = g.follow.World(g.local);
                if (g.orient == Orient.Flat) g.dir = g.follow.rot * g.localDir;
            }
            else
            {
                if (g.drag > 0f) g.vel *= Mathf.Exp(-g.drag * dt);
                g.pos += g.vel * dt;
                if (g.orient == Orient.Streak && g.vel.sqrMagnitude > 1e-4f) g.dir = g.vel.normalized;
            }
            live++;
        }
        LiveGlows = live;
        for (int i = 0; i < BodyCap; i++)
        {
            ref var b = ref bodies[i];
            if (!b.on) continue;
            b.age += dt;
            if (b.age > b.life) { b.on = false; continue; }
            b.vel *= Mathf.Exp(-0.05f * dt);
            b.pos += b.vel * dt;
            b.rot = Quaternion.Normalize(b.rot * Quaternion.Euler(b.spin * dt));
        }
    }

    public int Pods() { int n = 0; for (int i = 0; i < BodyCap; i++) if (bodies[i].on && bodies[i].pod) n++; return n; }

    void Push(Tex t, in Matrix4x4 m, Color c)
    {
        int i = (int)t;
        if (counts[i] >= Batch) Flush(t);
        mats[i][counts[i]] = m;
        cols[i][counts[i]] = c;
        counts[i]++;
    }

    void Flush(Tex t)
    {
        int i = (int)t;
        if (counts[i] == 0) return;
        if (matFor[i] != null && quad != null)
        {
            mpb[i].SetVectorArray(InstColorId, cols[i]);
            var rp = new RenderParams(matFor[i]) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = root != null ? root.gameObject.layer : 0, worldBounds = bigBounds, matProps = mpb[i] };
            Graphics.RenderMeshInstanced(rp, quad, 0, mats[i], counts[i]);
        }
        counts[i] = 0;
    }

    Bounds bigBounds;

    /// Draw everything for this frame (call from LateUpdate, after the camera has moved).
    public void Render(SbWorld w)
    {
        var cam = FxKit.Cam;
        if (cam == null) return;
        Ensure();
        bigBounds = new Bounds(cam.transform.position, Vector3.one * 200000f);
        Quaternion camRot = cam.transform.rotation;
        Vector3 camPos = cam.transform.position;
        for (int i = 0; i < 5; i++) counts[i] = 0;

        // Glows.
        for (int i = 0; i < GlowCap; i++)
        {
            ref var g = ref glows[i];
            if (!g.on) continue;
            float t = Mathf.Clamp01(g.age / g.life);
            float s = g.bump ? Mathf.Lerp(g.s0, g.s1, Mathf.Sin(t * Mathf.PI * 0.5f)) : Mathf.Lerp(g.s0, g.s1, t);
            float wpp = FxKit.WorldPerPixel(g.pos);
            s = Mathf.Max(s, g.minPx * wpp);
            Color c = Color.Lerp(g.c0, g.c1, t);
            if (g.flicker > 0f) c *= 1f - g.flicker * Mathf.PerlinNoise(g.age * 18f, i * 0.37f);
            Matrix4x4 m;
            switch (g.orient)
            {
                case Orient.Streak:
                {
                    float len = Mathf.Max(s * Mathf.Max(1f, g.stretch), 3f * wpp);
                    m = Matrix4x4.TRS(g.pos, FxKit.Streak(g.dir), new Vector3(s, len, 1f));
                    break;
                }
                case Orient.Flat:
                    m = Matrix4x4.TRS(g.pos, Quaternion.LookRotation(g.dir.sqrMagnitude > 1e-6f ? g.dir : Vector3.up), new Vector3(s, s, 1f));
                    break;
                default:
                    m = Matrix4x4.TRS(g.pos, camRot, new Vector3(s, s, 1f));
                    break;
            }
            Push(g.tex, m, c);
        }

        // Rounds in flight.
        for (int i = 0; i < SbWorld.MaxRounds; i++)
        {
            ref var r = ref w.rounds[i];
            if (!r.on) continue;
            var sp = r.spec;
            Color c = w.ColourOf(sp, r.team);
            float wpp = FxKit.WorldPerPixel(r.pos);
            float width = Mathf.Max(sp.size * 0.7f, 1.6f * wpp);
            float len = Mathf.Max(sp.length, 6f * wpp);
            Vector3 dir = r.vel.sqrMagnitude > 1e-4f ? r.vel.normalized : Vector3.forward;
            Push(Tex.Streak, Matrix4x4.TRS(r.pos - dir * len * 0.4f, FxKit.Streak(dir), new Vector3(width, len, 1f)), c);
            if (sp.Homing || sp.kind == SbWeaponKind.Torpedo || sp.kind == SbWeaponKind.Missile)
            {
                // Seeker lamp + exhaust.
                float hs = Mathf.Max(sp.size * 1.3f, 3f * wpp);
                Push(Tex.Dot, Matrix4x4.TRS(r.pos, camRot, new Vector3(hs, hs, 1f)), c);
            }
        }

        // Engines and capital running lights.
        for (int k = 0; k < w.ships.Count; k++)
        {
            var s = w.ships[k];
            if (!s.alive || s.dying || s.engines == null) continue;
            float thr = s.spec.maxSpeed > 0f ? Mathf.Clamp01(s.speed / Mathf.Max(1f, s.spec.maxSpeed)) : 0f;
            float boost = s.boosting ? 1.6f : 1f;
            float eng = s.Capital ? s.EngineFactor : 1f;
            // Tinted and soft: a dim core plus a wide faint halo (alpha stays 1: additive SrcAlpha One would
            // square any overbright alpha into a white disc).
            Color c = s.team == 0 ? new Color(0.22f, 0.42f, 0.95f, 1f) : new Color(0.95f, 0.38f, 0.14f, 1f);
            for (int e = 0; e < s.engines.Length; e++)
            {
                Vector3 p = s.World(s.engines[e]);
                float baseSize = s.Capital ? s.spec.radius * 0.35f : s.spec.radius * 0.35f;
                float size = Mathf.Max(baseSize * (0.5f + thr * 0.8f) * boost * eng, 2f * FxKit.WorldPerPixel(p));
                Color core = c * ((0.55f + 0.5f * thr) * eng); core.a = 1f;
                Color halo = c * ((0.18f + 0.15f * thr) * eng); halo.a = 1f;
                Push(Tex.Dot, Matrix4x4.TRS(p, camRot, new Vector3(size, size, 1f)), core);
                Push(Tex.Dot, Matrix4x4.TRS(p, camRot, new Vector3(size * 2.6f, size * 2.6f, 1f)), halo);
                if (s.Small)
                {
                    // A short exhaust plume behind the nozzle.
                    float len = size * (2f + 3f * thr * boost);
                    Color plume = c * 0.35f; plume.a = 1f;
                    Push(Tex.Streak, Matrix4x4.TRS(p - s.Fwd * len * 0.45f, FxKit.Streak(s.Fwd), new Vector3(size * 0.6f, len, 1f)), plume);
                }
            }
        }

        // Pods' beacons.
        int nPods = 0, nChunks = 0;
        for (int i = 0; i < BodyCap; i++)
        {
            ref var b = ref bodies[i];
            if (!b.on) continue;
            float fade = Mathf.Clamp01((b.life - b.age) / 2f);
            if (b.pod)
            {
                float body = Mathf.Max(b.size, 2f * FxKit.WorldPerPixel(b.pos)) * fade;
                if (nPods < Batch) podMats[nPods++] = Matrix4x4.TRS(b.pos, b.rot, new Vector3(body, body, body));
                float blink = Mathf.Repeat(Time.unscaledTime / 1.1f + b.phase, 1f) < 0.2f ? 1f : 0f;
                if (blink > 0f)
                {
                    float bs = Mathf.Max(b.size * 2f, 6f * FxKit.WorldPerPixel(b.pos));
                    Push(Tex.Dot, Matrix4x4.TRS(b.pos + b.rot * Vector3.up * body, camRot, new Vector3(bs, bs, 1f)), new Color(2.6f, 1.3f, 0.3f, fade));
                }
            }
            else
            {
                float sz = b.size * fade;
                if (nChunks < Batch) chunkMats[nChunks++] = Matrix4x4.TRS(b.pos, b.rot, new Vector3(sz, sz, sz));
                if (b.age < 3f) Push(Tex.Dot, Matrix4x4.TRS(b.pos, camRot, Vector3.one * b.size * 0.8f), new Color(2.4f, 1f, 0.3f, 1f - b.age / 3f));
            }
        }

        for (int i = 0; i < 5; i++) Flush((Tex)i);
        var lit = GroundUnitModels.Material;
        if (lit != null)
        {
            var rp = new RenderParams(lit) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = root != null ? root.gameObject.layer : 0, worldBounds = bigBounds };
            if (nPods > 0) Graphics.RenderMeshInstanced(rp, podMesh, 0, podMats, nPods);
            if (nChunks > 0) Graphics.RenderMeshInstanced(rp, chunkMesh, 0, chunkMats, nChunks);
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < GlowCap; i++) { glows[i].on = false; glows[i].follow = null; }
        for (int i = 0; i < BodyCap; i++) bodies[i].on = false;
        for (int i = 0; i < 5; i++) if (matFor[i] != null) Object.Destroy(matFor[i]);
        if (podMesh != null) Object.Destroy(podMesh);
        if (chunkMesh != null) Object.Destroy(chunkMesh);
        ready = false;
    }
}

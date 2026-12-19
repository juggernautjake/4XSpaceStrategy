using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// GROUND COMBAT EFFECTS — pooled, allocation-free (2026-12-18, G6 direct control)
//
// Jacob: "Should feel like helldivers or halo or call of duty or battle field or battlefront."
//
// Everything a fight shows, drawn with the shared FxKit materials (additive HDR for flashes, sparks,
// fire and energy; alpha blend for smoke, dust, debris, water and brass) through a handful of
// ParticleSystems that only ever Emit (EmitParams: no garbage), plus pooled LineRenderers (tracers,
// beams, slow-round streaks) and a few pooled point lights:
//   muzzle flash (cone of fire + light), tracers (a lit streak flying muzzle -> hit), shell ejection
//   (brass with gravity), impacts BY SURFACE (dirt / sand / snow / vegetation puffs, rock and concrete
//   dust + sparks, metal sparks, water splash, flesh, shield shimmer, lava), explosions (flash,
//   fireballs, smoke column, debris, ground dust ring or water column, light), scorch / crater /
//   bullet-hole decals (flat billboards that fade over a minute), rocket and shell trails, smoke
//   clouds, fire patches, healing motes, EMP rings, energy beams.
// Particles run on unscaled time; SetPaused freezes them with the battle.
// ============================================================================================
public sealed class GcFx
{
    readonly Transform root;
    readonly ParticleSystem flash, sparks, fireP, smoke, dust, debris, water, shells, decals, glow;
    readonly List<ParticleSystem> systems = new List<ParticleSystem>();
    ParticleSystem.EmitParams ep;

    struct TracerSlot { public LineRenderer lr; public Vector3 a, b; public float t, life, len; public bool on; }
    readonly TracerSlot[] tracers = new TracerSlot[64];
    int tracerNext;
    readonly Stack<LineRenderer> freeLines = new Stack<LineRenderer>();
    readonly LineRenderer[] beams = new LineRenderer[10];
    int beamsUsed;
    struct Flash { public Light l; public float t, life, peak; }
    readonly Flash[] lights = new Flash[8];
    int lightNext;

    public int Emitted { get; private set; }

    public GcFx(Transform parent)
    {
        root = new GameObject("GcFx").transform;
        root.SetParent(parent, false);
        var add = FxKit.SharedAdditive(FxKit.Dot());
        var addSmoke = FxKit.SharedAdditive(FxKit.SmokeTex());
        var blendSmoke = FxKit.SharedBlend(FxKit.SmokeTex());
        var blendDot = FxKit.SharedBlend(FxKit.Dot());

        flash = Make("Flash", add, 256, 0f, ParticleSystemRenderMode.Billboard, 1f, 1.6f);
        sparks = Make("Sparks", add, 800, 0.8f, ParticleSystemRenderMode.Stretch, 1f, 1f, 0.06f);
        fireP = Make("Fire", addSmoke, 600, -0.15f, ParticleSystemRenderMode.Billboard, 1f, 2.2f);
        smoke = Make("Smoke", blendSmoke, 900, -0.04f, ParticleSystemRenderMode.Billboard, 1f, 3f);
        dust = Make("Dust", blendSmoke, 600, 0.15f, ParticleSystemRenderMode.Billboard, 1f, 2.4f);
        debris = Make("Debris", blendDot, 500, 1.4f, ParticleSystemRenderMode.Billboard, 0.3f, 1f);
        water = Make("Water", blendDot, 500, 1.3f, ParticleSystemRenderMode.Stretch, 0.5f, 1f, 0.05f);
        shells = Make("Shells", blendDot, 300, 1.5f, ParticleSystemRenderMode.Stretch, 0.2f, 1f, 0.02f);
        decals = Make("Decals", blendSmoke, 400, 0f, ParticleSystemRenderMode.HorizontalBillboard, 0.15f, 1f);
        glow = Make("Glow", add, 300, -0.1f, ParticleSystemRenderMode.Billboard, 1f, 0.5f);

        for (int i = 0; i < tracers.Length; i++)
        {
            tracers[i].lr = FxKit.MakeLine(root, "Tracer", FxKit.BeamTex());
        }
        for (int i = 0; i < beams.Length; i++) beams[i] = FxKit.MakeLine(root, "Beam", FxKit.BeamTex());
        for (int i = 0; i < lights.Length; i++)
        {
            var go = new GameObject("FxLight");
            go.transform.SetParent(root, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.shadows = LightShadows.None;
            l.enabled = false;
            lights[i].l = l;
        }
    }

    ParticleSystem Make(string name, Material mat, int max, float gravity, ParticleSystemRenderMode mode, float fadeStart, float grow, float stretch = 0f)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = max;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = gravity;
        main.useUnscaledTime = true;
        main.startSpeed = 0f;
        main.startLifetime = 1f;
        main.startSize = 1f;
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = false;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, Mathf.Clamp(fadeStart, 0f, 0.99f)), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(g);
        if (Mathf.Abs(grow - 1f) > 0.01f)
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, grow < 1f ? 1f : 0.5f, 1f, grow < 1f ? grow : 1f));
            if (grow > 1f) sol.size = new ParticleSystem.MinMaxCurve(grow, new AnimationCurve(new Keyframe(0f, 1f / grow), new Keyframe(0.3f, 0.75f), new Keyframe(1f, 1f)));
        }
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = mode;
        if (mode == ParticleSystemRenderMode.Stretch) { r.velocityScale = stretch; r.lengthScale = 1.5f; }
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.sortingFudge = mode == ParticleSystemRenderMode.HorizontalBillboard ? 50f : 0f;
        ps.Play();
        systems.Add(ps);
        return ps;
    }

    public void Dispose() { if (root != null) Object.Destroy(root.gameObject); }

    public void SetPaused(bool p)
    {
        foreach (var ps in systems) { if (ps == null) continue; if (p) ps.Pause(); else ps.Play(); }
    }

    void Emit(ParticleSystem ps, Vector3 pos, Vector3 vel, float size, float life, Color col, float rot = 0f)
    {
        ep.position = pos;
        ep.velocity = vel;
        ep.startSize = size;
        ep.startLifetime = life;
        ep.startColor = col;
        ep.rotation = rot;
        ps.Emit(ep, 1);
        Emitted++;
    }

    static Vector3 Rnd(float s) => new Vector3(Random.Range(-s, s), Random.Range(-s, s), Random.Range(-s, s));

    public static Color SurfaceColour(GcSurface s)
    {
        switch (s)
        {
            case GcSurface.Sand: return new Color(0.72f, 0.62f, 0.44f, 0.75f);
            case GcSurface.Snow: return new Color(0.93f, 0.95f, 1f, 0.8f);
            case GcSurface.Vegetation: return new Color(0.3f, 0.38f, 0.2f, 0.7f);
            case GcSurface.Rock: return new Color(0.5f, 0.49f, 0.47f, 0.7f);
            case GcSurface.Concrete: return new Color(0.62f, 0.6f, 0.57f, 0.75f);
            case GcSurface.Metal: return new Color(0.35f, 0.35f, 0.37f, 0.6f);
            case GcSurface.Lava: return new Color(0.25f, 0.12f, 0.08f, 0.8f);
            default: return new Color(0.4f, 0.33f, 0.24f, 0.75f);
        }
    }

    // ---- per frame ----------------------------------------------------------------------------

    public void BeginFrame()
    {
        for (int i = 0; i < beamsUsed; i++) beams[i].enabled = false;
        beamsUsed = 0;
    }

    public void Step(float dt)
    {
        for (int i = 0; i < tracers.Length; i++)
        {
            ref var t = ref tracers[i];
            if (!t.on) continue;
            t.t += dt;
            float k = t.t / t.life;
            if (k >= 1f) { t.on = false; t.lr.enabled = false; continue; }
            float total = Vector3.Distance(t.a, t.b);
            float head = Mathf.Min(total, k * total + t.len), tail = Mathf.Max(0f, head - t.len);
            Vector3 dir = total > 1e-4f ? (t.b - t.a) / total : Vector3.forward;
            t.lr.SetPosition(0, t.a + dir * tail);
            t.lr.SetPosition(1, t.a + dir * head);
        }
        for (int i = 0; i < lights.Length; i++)
        {
            ref var f = ref lights[i];
            if (!f.l.enabled) continue;
            f.t += dt;
            if (f.t >= f.life) { f.l.enabled = false; continue; }
            f.l.intensity = f.peak * (1f - f.t / f.life);
        }
    }

    // ---- primitives ---------------------------------------------------------------------------

    public void Light(Vector3 at, Color c, float intensity, float range, float life)
    {
        ref var f = ref lights[lightNext];
        lightNext = (lightNext + 1) % lights.Length;
        f.l.transform.position = at;
        f.l.color = c;
        f.l.range = range;
        f.l.intensity = intensity;
        f.peak = intensity;
        f.t = 0f; f.life = life;
        f.l.enabled = true;
    }

    public void Tracer(Vector3 a, Vector3 b, Color c, float width)
    {
        ref var t = ref tracers[tracerNext];
        tracerNext = (tracerNext + 1) % tracers.Length;
        t.a = a; t.b = b; t.t = 0f;
        float d = Vector3.Distance(a, b);
        t.life = Mathf.Clamp(d / 700f, 0.03f, 0.4f) + 0.02f;
        t.len = Mathf.Clamp(d * 0.25f, 1.5f, 9f);
        t.on = true;
        t.lr.startWidth = width; t.lr.endWidth = width * 0.6f;
        t.lr.startColor = new Color(1f, 1f, 1f, 0.2f); t.lr.endColor = Color.white;
        FxKit.SetColour(t.lr, c * 2.2f);
        t.lr.SetPosition(0, a); t.lr.SetPosition(1, a);
        t.lr.enabled = true;
    }

    public LineRenderer TakeLine(Color c, float width)
    {
        var lr = freeLines.Count > 0 ? freeLines.Pop() : FxKit.MakeLine(root, "Streak", FxKit.BeamTex());
        lr.startWidth = width; lr.endWidth = width * 0.5f;
        lr.startColor = new Color(1f, 1f, 1f, 0.15f); lr.endColor = Color.white;
        FxKit.SetColour(lr, c * 2.5f);
        lr.enabled = true;
        return lr;
    }

    public void ReturnLine(LineRenderer lr) { if (lr == null) return; lr.enabled = false; freeLines.Push(lr); }

    public void Beam(Vector3 a, Vector3 b, Color c, float width)
    {
        if (beamsUsed >= beams.Length) return;
        var lr = beams[beamsUsed++];
        lr.startWidth = width; lr.endWidth = width * 1.4f;
        lr.startColor = Color.white; lr.endColor = Color.white;
        FxKit.SetColour(lr, c * 3f);
        lr.SetPosition(0, a); lr.SetPosition(1, b);
        lr.enabled = true;
    }

    // ---- composite effects --------------------------------------------------------------------

    public void MuzzleFlash(Vector3 at, Vector3 dir, float scale, Color col)
    {
        if (scale <= 0.05f) return;
        Color hot = col * 3f; hot.a = 1f;
        Emit(flash, at + dir * 0.08f * scale, dir * 0.5f, 0.32f * scale, 0.045f, hot, Random.Range(0f, 360f));
        Emit(flash, at + dir * 0.25f * scale, dir * 2f, 0.22f * scale, 0.04f, hot * 0.7f, Random.Range(0f, 360f));
        for (int i = 0; i < 3; i++) Emit(sparks, at, (dir * 18f + Rnd(5f)) * scale, 0.02f, 0.06f, hot);
        Light(at + dir * 0.3f, col, 6f * scale, 6f + 4f * scale, 0.05f);
    }

    public void Shell(Vector3 at, Vector3 vel) => Emit(shells, at, vel, 0.025f, 1.1f, new Color(0.85f, 0.65f, 0.25f, 1f));

    public void Sparks(Vector3 at, Vector3 n, int count, Color c)
    {
        Color hot = c * 2.5f; hot.a = 1f;
        for (int i = 0; i < count; i++) Emit(sparks, at, (n * 4f + Rnd(4f)), 0.03f, Random.Range(0.12f, 0.35f), hot);
    }

    public void Impact(Vector3 at, Vector3 n, GcSurface s, float size)
    {
        switch (s)
        {
            case GcSurface.Water: Splash(at, 0.4f * size); return;
            case GcSurface.Metal:
                Sparks(at, n, 8, new Color(1f, 0.7f, 0.35f));
                Emit(flash, at + n * 0.05f, Vector3.zero, 0.18f * size, 0.05f, new Color(2f, 1.5f, 0.8f, 1f));
                return;
            case GcSurface.Shield:
                Sparks(at, n, 6, new Color(0.3f, 0.7f, 1.2f));
                Emit(glow, at, n * 0.3f, 0.35f * size, 0.15f, new Color(0.4f, 0.9f, 2f, 0.8f));
                return;
            case GcSurface.Flesh:
                for (int i = 0; i < 3; i++) Emit(dust, at, n * 1.2f + Rnd(0.6f), 0.18f * size, 0.35f, new Color(0.35f, 0.05f, 0.04f, 0.8f));
                return;
            case GcSurface.Lava:
                Sparks(at, n, 6, new Color(1f, 0.45f, 0.1f));
                return;
        }
        Color c = SurfaceColour(s);
        for (int i = 0; i < 3; i++) Emit(dust, at + n * 0.05f, n * Random.Range(0.8f, 2.2f) + Rnd(0.5f), Random.Range(0.18f, 0.35f) * size, Random.Range(0.5f, 0.9f), c);
        for (int i = 0; i < 3; i++) Emit(debris, at, n * 3f + Rnd(2.2f), 0.035f, 0.6f, c * 0.6f);
        if (s == GcSurface.Rock || s == GcSurface.Concrete) Sparks(at, n, 2, new Color(1f, 0.8f, 0.5f));
    }

    public void Splash(Vector3 at, float size)
    {
        for (int i = 0; i < 8; i++) Emit(water, at, Vector3.up * Random.Range(2f, 5f) * (0.6f + size) + Rnd(1.2f), 0.06f + 0.05f * size, Random.Range(0.4f, 0.8f), new Color(0.85f, 0.92f, 1f, 0.8f));
        Emit(dust, at + Vector3.up * 0.1f, Vector3.up * 0.5f, 0.6f * (0.5f + size), 0.5f, new Color(0.9f, 0.95f, 1f, 0.5f));
    }

    public void Explosion(Vector3 at, float radius, GcSurface s)
    {
        float r = Mathf.Max(1f, radius);
        Emit(flash, at, Vector3.zero, r * 1.6f, 0.14f, new Color(4f, 2.8f, 1.6f, 1f));
        Emit(flash, at, Vector3.zero, r * 3.2f, 0.08f, new Color(1.5f, 1f, 0.6f, 0.6f));
        int balls = Mathf.Clamp((int)(r * 2.5f), 6, 26);
        for (int i = 0; i < balls; i++)
        {
            Vector3 v = (Rnd(1f) + Vector3.up * 0.6f).normalized * r * Random.Range(1.2f, 2.6f);
            Emit(fireP, at + Rnd(r * 0.2f), v, r * Random.Range(0.45f, 0.8f), Random.Range(0.35f, 0.7f), new Color(3f, 1.4f, 0.4f, 1f), Random.Range(0f, 360f));
        }
        int puffs = Mathf.Clamp((int)(r * 2f), 5, 22);
        for (int i = 0; i < puffs; i++)
        {
            Vector3 v = (Rnd(0.6f) + Vector3.up).normalized * r * Random.Range(0.3f, 0.9f);
            Emit(smoke, at + Rnd(r * 0.3f), v, r * Random.Range(0.6f, 1.1f), Random.Range(2.5f, 5f), new Color(0.12f, 0.11f, 0.1f, 0.75f), Random.Range(0f, 360f));
        }
        int bits = Mathf.Clamp((int)(r * 5f), 10, 50);
        Color dc = SurfaceColour(s);
        for (int i = 0; i < bits; i++) Emit(debris, at, (Rnd(1f) + Vector3.up * 1.4f).normalized * r * Random.Range(2f, 5f), Random.Range(0.05f, 0.14f) * Mathf.Sqrt(r), Random.Range(0.8f, 1.8f), dc * 0.5f);
        for (int i = 0; i < bits / 2; i++) Emit(sparks, at, Rnd(1f).normalized * r * Random.Range(4f, 9f), 0.05f, Random.Range(0.3f, 0.8f), new Color(3f, 1.8f, 0.6f, 1f));
        if (s == GcSurface.Water)
        {
            for (int i = 0; i < 30; i++) Emit(water, at, (Vector3.up * 3f + Rnd(0.6f)).normalized * r * Random.Range(2f, 4.5f), 0.25f * Mathf.Sqrt(r), Random.Range(0.8f, 1.6f), new Color(0.85f, 0.92f, 1f, 0.85f));
        }
        else
        {
            for (int i = 0; i < 14; i++)
            {
                float a = i * Mathf.PI * 2f / 14f;
                Emit(dust, at + Vector3.up * 0.2f, new Vector3(Mathf.Cos(a), 0.15f, Mathf.Sin(a)) * r * 2.2f, r * 0.7f, Random.Range(1.2f, 2.2f), dc);
            }
        }
        Light(at + Vector3.up * r * 0.5f, new Color(1f, 0.65f, 0.35f), 14f + r * 3f, r * 7f, 0.35f);
    }

    public void Decal(Vector3 at, float size, Color c, float life) => Emit(decals, at, Vector3.zero, size * 2f, life, c, Random.Range(0f, 360f));

    public void Trail(Vector3 at, bool hot)
    {
        Emit(smoke, at, Rnd(0.3f), hot ? 1.6f : 0.45f, hot ? 2.5f : 1.4f, new Color(0.55f, 0.55f, 0.55f, 0.55f), Random.Range(0f, 360f));
        Emit(fireP, at, Vector3.zero, hot ? 1.4f : 0.3f, 0.08f, new Color(3f, 1.6f, 0.5f, 1f));
    }

    public void SmokeCloud(Vector3 at, float radius)
    {
        for (int i = 0; i < 3; i++)
        {
            Vector3 p = at + new Vector3(Random.Range(-radius, radius) * 0.7f, Random.Range(0.5f, 2.5f), Random.Range(-radius, radius) * 0.7f);
            Emit(smoke, p, Rnd(0.4f) + Vector3.up * 0.2f, radius * Random.Range(0.55f, 0.85f), Random.Range(3f, 5f), new Color(0.78f, 0.78f, 0.76f, 0.85f), Random.Range(0f, 360f));
        }
    }

    public void Fire(Vector3 at, float radius)
    {
        for (int i = 0; i < 3; i++)
        {
            Vector3 p = at + new Vector3(Random.Range(-radius, radius) * 0.8f, 0.2f, Random.Range(-radius, radius) * 0.8f);
            Emit(fireP, p, Vector3.up * Random.Range(1f, 2.5f), Random.Range(0.6f, 1.2f), Random.Range(0.4f, 0.8f), new Color(3f, 1.2f, 0.3f, 1f), Random.Range(0f, 360f));
        }
        if (Random.value < 0.3f) Emit(smoke, at + Vector3.up * 1.5f, Vector3.up * 1.5f, radius * 0.6f, 2.5f, new Color(0.1f, 0.1f, 0.1f, 0.5f));
    }

    public void Heal(Vector3 at)
    {
        for (int i = 0; i < 10; i++) Emit(glow, at + Rnd(0.4f), Vector3.up * Random.Range(0.5f, 1.5f), 0.12f, 1f, new Color(0.4f, 2f, 0.6f, 1f));
    }

    public void ShieldFlash(Vector3 at) => Emit(glow, at, Vector3.zero, 0.6f, 0.12f, new Color(0.3f, 0.8f, 2.2f, 0.7f));

    public void EmpPulse(Vector3 at, float radius)
    {
        for (int i = 0; i < 40; i++)
        {
            float a = i * Mathf.PI * 2f / 40f;
            Emit(sparks, at + Vector3.up * 0.4f, new Vector3(Mathf.Cos(a), 0.05f, Mathf.Sin(a)) * radius * 3f, 0.08f, 0.35f, new Color(0.5f, 1.2f, 3f, 1f));
        }
        Emit(flash, at, Vector3.zero, radius * 1.4f, 0.2f, new Color(0.6f, 1.2f, 3f, 0.8f));
        Light(at, new Color(0.5f, 0.8f, 1f), 10f, radius * 3f, 0.3f);
    }

    /// A column of light marking a call-in beacon (drawn each frame while it waits).
    public void BeaconColumn(Vector3 at, Color c) => Beam(at, at + Vector3.up * 120f, c, 0.25f);

    public void DustKick(Vector3 at, float size, GcSurface s)
    {
        Color c = SurfaceColour(s);
        for (int i = 0; i < 2; i++) Emit(dust, at, Rnd(0.8f) + Vector3.up * 0.5f, size, 0.8f, c);
    }
}

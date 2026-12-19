using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// VEHICLE EFFECTS — pooled particles and rings for the drivable vehicles (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that."
//
// Weight and hits have to be SEEN: muzzle flashes, blasts, burning wrecks, dust under a gunship, the wake
// and bow spray of a planing boat, bubbles off a sub's screw, flares, smoke screens, sonar rings. All of it
// goes through ONE world-space ParticleSystem per look (FxKind), fed with ParticleSystem.Emit(EmitParams):
// no GameObject per effect, no allocation per shot. The materials are FxKit's shared additive (fire,
// flashes, sparks, flares, bubbles) and alpha-blended (smoke, dust, spray, foam) ones. Rings (sonar pings,
// stomp shockwaves) are eight pooled LineRenderers; the artillery landing marker is one more.
// ============================================================================================

public enum FxKind { Fire, Flash, Smoke, Dust, Spray, Bubbles, Spark, Flare, Foam, Debris }

public static class VehicleFx
{
    static GameObject host;
    static ParticleSystem[] systems;
    static ParticleSystem.EmitParams ep;

    const int RingCount = 8, RingPts = 41;
    static LineRenderer[] rings;
    static float[] ringT, ringDur, ringR;
    static Vector3[] ringAt;
    static Color[] ringCol;
    static readonly Vector3[] pts = new Vector3[RingPts];
    static LineRenderer marker;

    public static Transform Host { get { Ensure(); return host != null ? host.transform : null; } }

    /// True once the application (or Play mode) is closing: nothing may create the effects host then.
    /// 2026-12-18: leaving Play mode logged "Some objects were not cleaned up when closing the scene ...
    /// VehicleFx" — OnDestroy of the vehicle player / vehicles called Marker(null), whose Ensure() built a
    /// fresh host while the scene was being torn down.
    public static bool Quitting { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetQuit() { Quitting = false; host = null; Application.quitting -= OnQuit; Application.quitting += OnQuit; }
    static void OnQuit() { Quitting = true; }

    static bool Ensure()
    {
        if (host != null) return true;
        if (Quitting) return false;
        host = new GameObject("VehicleFx");
        host.AddComponent<VehicleFxHost>();
        var add = FxKit.SharedAdditive(FxKit.Dot());
        var blend = FxKit.SharedBlend(FxKit.SmokeTex());
        int n = System.Enum.GetValues(typeof(FxKind)).Length;
        systems = new ParticleSystem[n];
        systems[(int)FxKind.Fire] = Make("Fire", add, 1500, 0f, Shrink(), Fade(1f, 0.8f));
        systems[(int)FxKind.Flash] = Make("Flash", add, 300, 0f, Shrink(), Fade(1f, 0f));
        systems[(int)FxKind.Smoke] = Make("Smoke", blend, 3000, -0.02f, Grow(3f), Fade(0.8f, 0.6f));
        systems[(int)FxKind.Dust] = Make("Dust", blend, 2000, 0.05f, Grow(2.5f), Fade(0.7f, 0.5f));
        systems[(int)FxKind.Spray] = Make("Spray", blend, 2000, 1f, Grow(1.8f), Fade(0.9f, 0.6f));
        systems[(int)FxKind.Bubbles] = Make("Bubbles", add, 1500, -0.25f, Grow(1.4f), Fade(0.8f, 0.7f));
        systems[(int)FxKind.Spark] = Make("Spark", add, 1500, 1f, Shrink(), Fade(1f, 0.6f));
        systems[(int)FxKind.Flare] = Make("Flare", add, 300, 0.25f, Shrink(), Fade(1f, 0.85f));
        systems[(int)FxKind.Foam] = Make("Foam", blend, 2500, 0f, Grow(3f), Fade(0.7f, 0.5f));
        systems[(int)FxKind.Debris] = Make("Debris", blend, 800, 1.2f, Shrink(), Fade(1f, 0.85f));

        rings = new LineRenderer[RingCount];
        ringT = new float[RingCount]; ringDur = new float[RingCount]; ringR = new float[RingCount];
        ringAt = new Vector3[RingCount]; ringCol = new Color[RingCount];
        for (int i = 0; i < RingCount; i++)
        {
            var lr = FxKit.MakeLine(host.transform, "Ring", FxKit.BeamTex());
            lr.positionCount = RingPts; lr.loop = false; lr.alignment = LineAlignment.View;
            rings[i] = lr; ringDur[i] = 0f;
        }
        marker = FxKit.MakeLine(host.transform, "Marker", FxKit.BeamTex());
        marker.positionCount = RingPts;
        return true;
    }

    static ParticleSystem.MinMaxCurve Shrink() => new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.25f));
    static ParticleSystem.MinMaxCurve Grow(float k) => new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f / k, 1f, 1f));

    static Gradient Fade(float a0, float holdTo)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(a0, 0f), new GradientAlphaKey(a0 * 0.9f, holdTo * 0.6f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    static ParticleSystem Make(string name, Material mat, int max, float gravity, ParticleSystem.MinMaxCurve size, Gradient fade)
    {
        var go = new GameObject(name);
        go.transform.SetParent(host.transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.useUnscaledTime = true;
        main.maxParticles = max;
        main.gravityModifier = gravity;
        main.startSpeed = 0f;
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = false;
        var sol = ps.sizeOverLifetime; sol.enabled = true; sol.size = size;
        var col = ps.colorOverLifetime; col.enabled = true; col.color = new ParticleSystem.MinMaxGradient(fade);
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.maxParticleSize = 4f;
        ps.Play();
        return ps;
    }

    /// Emit `count` particles at `pos` (each `jitter` metres apart at random) moving at `vel` (plus a random
    /// spread of `spreadSpeed` m/s), `size` metres, living `life` seconds.
    public static void Emit(FxKind k, Vector3 pos, Vector3 vel, float size, float life, Color col, int count = 1, float jitter = 0f, float spreadSpeed = 0f)
    {
        if (!Ensure()) return;
        var ps = systems[(int)k];
        for (int i = 0; i < count; i++)
        {
            ep.position = jitter > 0f ? pos + Random.insideUnitSphere * jitter : pos;
            ep.velocity = spreadSpeed > 0f ? vel + Random.insideUnitSphere * spreadSpeed : vel;
            ep.startSize = size * Random.Range(0.75f, 1.25f);
            ep.startLifetime = life * Random.Range(0.8f, 1.2f);
            ep.startColor = col;
            ep.rotation = Random.Range(0f, 360f);
            ep.applyShapeToPosition = false;
            ps.Emit(ep, 1);
        }
    }

    static readonly Color FireCol = new Color(1f, 0.55f, 0.18f, 1f), FlashCol = new Color(1f, 0.92f, 0.7f, 1f),
                          SmokeCol = new Color(0.18f, 0.17f, 0.16f, 0.85f), DustCol = new Color(0.52f, 0.45f, 0.36f, 0.7f),
                          SprayCol = new Color(0.9f, 0.95f, 1f, 0.8f), BubbleCol = new Color(0.6f, 0.85f, 1f, 0.6f),
                          SparkCol = new Color(1f, 0.8f, 0.4f, 1f), DebrisCol = new Color(0.12f, 0.11f, 0.1f, 1f);

    /// A blast of radius `r` metres. Picks the look from where it is: in the air, at the water's surface
    /// (a spray column), or under water (a bubble burst and a dull flash).
    public static void Explosion(Vector3 p, float r)
    {
        r = Mathf.Max(0.5f, r);
        float wy = VehicleWorld.WaterY(p.x, p.z);
        bool wet = !float.IsNaN(wy);
        bool under = wet && p.y < wy - 1.2f;
        bool surface = wet && !under && p.y < wy + 1.5f;
        if (under)
        {
            Emit(FxKind.Flash, p, Vector3.zero, r * 1.5f, 0.15f, new Color(0.6f, 0.9f, 1f, 0.6f));
            Emit(FxKind.Bubbles, p, Vector3.up * 3f, r * 0.45f, 2.5f, BubbleCol, 8 + (int)(r * 4f), r * 0.6f, r * 1.5f);
            Ring(p, r * 2.5f, 0.6f, new Color(0.5f, 0.8f, 1f, 0.6f));
            if (wy - p.y < r * 4f)   // close enough to the surface to throw a dome of spray
                Emit(FxKind.Spray, new Vector3(p.x, wy, p.z), Vector3.up * (6f + r), r * 0.9f, 2.2f, SprayCol, 6 + (int)r, r * 0.5f, r * 0.8f);
            return;
        }
        Emit(FxKind.Flash, p, Vector3.zero, r * 2.4f, 0.12f, FlashCol);
        Emit(FxKind.Fire, p, Vector3.up * 1.5f, r * 0.9f, 0.7f, FireCol, 5 + (int)(r * 2f), r * 0.3f, r * 2.2f);
        Emit(FxKind.Smoke, p + Vector3.up * r * 0.3f, Vector3.up * 2.5f, r * 1.3f, 4f, SmokeCol, 3 + (int)r, r * 0.4f, r * 0.8f);
        Emit(FxKind.Spark, p, Vector3.up * 4f, 0.35f, 0.7f, SparkCol, 6 + (int)(r * 2f), 0.2f, 10f + r * 3f);
        if (surface)
            Emit(FxKind.Spray, new Vector3(p.x, wy, p.z), Vector3.up * (8f + r * 1.5f), r * 0.8f, 2f, SprayCol, 8 + (int)(r * 2f), r * 0.4f, r * 1.2f);
        else if (p.y - VehicleWorld.GroundY(p.x, p.z) < 2f + r * 0.3f)
        {
            Emit(FxKind.Dust, p, Vector3.up * 2f, r * 1.1f, 2.5f, DustCol, 4 + (int)r, r * 0.5f, r * 1.5f);
            Emit(FxKind.Debris, p, Vector3.up * 9f, 0.4f, 1.5f, DebrisCol, 4 + (int)r, 0.3f, 6f + r);
        }
    }

    /// A small hit (bullet on armour, ground or water).
    public static void Impact(Vector3 p, Vector3 n, float size)
    {
        float wy = VehicleWorld.WaterY(p.x, p.z);
        if (!float.IsNaN(wy) && Mathf.Abs(p.y - wy) < 0.8f) { Emit(FxKind.Spray, p, Vector3.up * 5f, size * 1.2f, 1f, SprayCol, 2, 0.1f, 1.5f); return; }
        if (!float.IsNaN(wy) && p.y < wy) { Emit(FxKind.Bubbles, p, Vector3.up, size, 1.5f, BubbleCol, 3, 0.2f, 0.8f); return; }
        Emit(FxKind.Spark, p, n * 4f, size * 0.5f, 0.35f, SparkCol, 3, 0.05f, 5f);
        Emit(FxKind.Dust, p, n * 1.5f, size * 1.5f, 1.2f, DustCol, 1, 0.1f, 0.5f);
    }

    public static void Muzzle(Vector3 p, Vector3 dir, float size, Vector3 carrierVel)
    {
        if (VehicleWorld.Underwater(p))
        {
            Emit(FxKind.Bubbles, p, dir * 2f + Vector3.up, size * 0.6f, 1.2f, BubbleCol, 4, size * 0.3f, 1f);
            return;
        }
        Emit(FxKind.Flash, p + dir * size * 0.3f, carrierVel, size * 1.6f, 0.06f, FlashCol);
        Emit(FxKind.Fire, p + dir * size * 0.4f, carrierVel + dir * 6f, size * 0.7f, 0.12f, FireCol, 2, size * 0.1f, 2f);
        if (size > 0.8f) Emit(FxKind.Smoke, p, carrierVel + dir * 3f + Vector3.up, size * 1.4f, 2.2f, new Color(0.5f, 0.48f, 0.45f, 0.5f), 3, size * 0.3f, 1.2f);
    }

    public static void Burning(Vector3 p, float r, bool fire, Vector3 wind)
    {
        Emit(FxKind.Smoke, p, Vector3.up * 3f + wind, r * 0.9f, 4f, SmokeCol, 1, r * 0.3f, 0.6f);
        if (fire) Emit(FxKind.Fire, p, Vector3.up * 2.5f, r * 0.6f, 0.6f, FireCol, 1, r * 0.3f, 0.8f);
    }

    public static void SmokeScreen(Vector3 p, Vector3 fwd, float width)
    {
        for (int i = -3; i <= 3; i++)
        {
            Vector3 side = Vector3.Cross(Vector3.up, fwd).normalized;
            Vector3 at = p + fwd * 8f + side * (i * width / 6f);
            Emit(FxKind.Smoke, at, fwd * 4f + Vector3.up * 0.8f + side * i * 0.8f, 7f, 14f, new Color(0.75f, 0.75f, 0.72f, 0.9f), 4, 1.5f, 1f);
        }
    }

    public static void Flares(Vector3 p, Vector3 vel)
    {
        for (int i = 0; i < 12; i++)
        {
            float a = i / 12f * Mathf.PI * 2f;
            Vector3 d = new Vector3(Mathf.Cos(a), -0.4f, Mathf.Sin(a));
            Emit(FxKind.Flare, p, vel * 0.4f + d * 14f, 1.2f, 2.6f, new Color(1f, 0.75f, 0.35f, 1f));
            Emit(FxKind.Smoke, p, vel * 0.3f + d * 10f, 1.5f, 3f, new Color(0.9f, 0.9f, 0.88f, 0.5f));
        }
    }

    // ---- rings ----------------------------------------------------------------------------------

    /// An expanding flat ring (sonar ping, stomp shockwave) out to `radius` over `time` seconds.
    public static void Ring(Vector3 p, float radius, float time, Color c)
    {
        if (!Ensure()) return;
        int best = 0; float bestLeft = float.MaxValue;
        for (int i = 0; i < RingCount; i++)
        {
            float left = ringDur[i] - ringT[i];
            if (ringDur[i] <= 0f || left <= 0f) { best = i; break; }
            if (left < bestLeft) { bestLeft = left; best = i; }
        }
        ringAt[best] = p; ringR[best] = radius; ringDur[best] = Mathf.Max(0.05f, time); ringT[best] = 0f; ringCol[best] = c;
        rings[best].enabled = true;
    }

    /// The artillery landing marker (null hides it).
    public static void Marker(Vector3? at, float radius, Color c)
    {
        // Hiding needs no host: never build one just to hide its marker (that was the teardown leak).
        if (!at.HasValue) { if (host != null && marker != null) marker.enabled = false; return; }
        if (!Ensure()) return;
        marker.enabled = true;
        Circle(at.Value, radius, true);
        marker.SetPositions(pts);
        marker.startColor = marker.endColor = c;
        marker.widthMultiplier = Mathf.Max(0.4f, radius * 0.06f);
    }

    static void Circle(Vector3 c, float r, bool hug)
    {
        for (int i = 0; i < RingPts; i++)
        {
            float a = i / (float)(RingPts - 1) * Mathf.PI * 2f;
            Vector3 p = c + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            if (hug) p.y = Mathf.Max(VehicleWorld.SurfaceY(p.x, p.z), c.y - 50f) + 0.6f;
            pts[i] = p;
        }
    }

    internal static void Tick(float dt)
    {
        if (rings == null) return;
        for (int i = 0; i < RingCount; i++)
        {
            if (ringDur[i] <= 0f) continue;
            ringT[i] += dt;
            float k = ringT[i] / ringDur[i];
            if (k >= 1f) { ringDur[i] = 0f; rings[i].enabled = false; continue; }
            Circle(ringAt[i], Mathf.Max(0.5f, ringR[i] * k), false);
            rings[i].SetPositions(pts);
            var c = ringCol[i]; c.a *= 1f - k;
            rings[i].startColor = rings[i].endColor = c;
            rings[i].widthMultiplier = 0.3f + ringR[i] * 0.02f;
        }
    }

    /// A LineRenderer under the effects host (beams).
    public static LineRenderer NewLine(string name) { if (!Ensure()) return null; return FxKit.MakeLine(host.transform, name, FxKit.BeamTex()); }

    /// Throw every particle and ring away (the range closing).
    public static void Clear()
    {
        if (host == null || systems == null) return;
        foreach (var ps in systems) if (ps != null) ps.Clear(true);
        for (int i = 0; i < RingCount; i++) { ringDur[i] = 0f; rings[i].enabled = false; }
        marker.enabled = false;
    }
}

public class VehicleFxHost : MonoBehaviour
{
    void Update() { VehicleFx.Tick(VehicleTime.Dt); }
}

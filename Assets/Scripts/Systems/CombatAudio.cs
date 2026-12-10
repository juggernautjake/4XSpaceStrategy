using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// COMBAT AUDIO — what a fight SOUNDS like, per weapon and per race (2026-12-10)
//
// No audio assets: every cue is synthesised here from the same kind of primitives SimpleAudio and
// ShipVoices use (swept sines, filtered noise, inharmonic metal partials, impulse crackle), at 32 kHz,
// lazily on first use, and cached.
//
//   CUES (one-shots)   Laser zap (pulse laser), Beam hum (beam laser), Ion crackle (ion cannon), Plasma
//                      thrum, Cannon thump (autocannon), Rail crack, Missile whoosh, Torpedo launch (thump +
//                      slow whoosh), PD chatter (a burst of ticks), Hangar launch (clamp clank + whoosh),
//                      Shield hit (shimmer + hum), Hull clang (struck metal), Breach (venting hiss),
//                      Groan (a big hull tearing apart). Booms stay SimpleAudio's (three sizes).
//   RACE TIMBRE        each race plays VARIATIONS of the same generators (Colourise, RaceVfxProfile
//                      sound* fields): Aquarii wobble (watery AM + chorus), Pyrothian grit (impulse crackle,
//                      pitched down), Cryithn glass (ring-modulated shimmer, pitched up), Sylvan soft
//                      (slow attack, low-passed, breath). Terran plays them clean. Cached per (race, cue).
//   LOOPS              the fire on burning hulls (one loop per damage style: crackling flame, vapour hiss,
//                      magma bubbling, crystal tinkle, smouldering sap) and a quiet engine hum per size
//                      class on moving hulls. Ships REPORT (ShipCombatFx, 4×/s); every 0.25 s the most
//                      audible reports win the few loop sources (CombatFx.FireLoops / EngineLoops), whose
//                      volume and pan glide.
//
// MIXING: positional by SimpleAudio.Audibility (silent at galaxy zoom, fading with height and with
// distance from where the camera looks) and panned by the point's place on screen. Per-cue cooldowns
// (Gap), and the voice ring's cap (CombatFx.VoiceCap) bound the number of simultaneous sounds; volume is
// the Settings "Combat sounds" slider (SimpleAudio.CombatVolume) under Master.
// ============================================================================================
public enum CombatCue { Laser, Beam, Ion, Plasma, Cannon, Rail, Missile, Torpedo, Pd, Hangar, ShieldHit, Clang, Breach, Groan }

public class CombatAudio : MonoBehaviour
{
    public static CombatAudio Instance;
    public const int SR = 32000;
    static readonly int CueCount = System.Enum.GetValues(typeof(CombatCue)).Length;

    readonly Dictionary<RaceVfxProfile, AudioClip[]> byRace = new Dictionary<RaceVfxProfile, AudioClip[]>();
    readonly AudioClip[] fireLoops = new AudioClip[5];
    readonly AudioClip[] engineLoops = new AudioClip[3];
    float[] next;   // per-cue cooldown (unscaled time)

    // ---- loops ----
    struct Report { public Vector3 at; public float k; public int clip; public float time; }
    const int Reports = 32;
    readonly Report[] fireReports = new Report[Reports], engineReports = new Report[Reports];
    int fireHead, engineHead;
    AudioSource[] fireSrc, engineSrc;
    float[] fireTarget, engineTarget, firePan, enginePan, enginePitch;
    float pickIn;

    public static void Create(GameObject host)
    {
        if (Instance != null || host == null) return;
        host.AddComponent<CombatAudio>();
    }

    void Awake()
    {
        Instance = this;
        next = new float[CueCount];
        fireSrc = MakeLoops("FireLoops", 4);
        engineSrc = MakeLoops("EngineLoops", 2);
        fireTarget = new float[fireSrc.Length]; firePan = new float[fireSrc.Length];
        engineTarget = new float[engineSrc.Length]; enginePan = new float[engineSrc.Length]; enginePitch = new float[engineSrc.Length];
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        foreach (var kv in byRace) foreach (var c in kv.Value) if (c != null) Destroy(c);
        byRace.Clear();
        for (int i = 0; i < fireLoops.Length; i++) if (fireLoops[i] != null) Destroy(fireLoops[i]);
        for (int i = 0; i < engineLoops.Length; i++) if (engineLoops[i] != null) Destroy(engineLoops[i]);
    }

    AudioSource[] MakeLoops(string name, int n)
    {
        var host = new GameObject(name);
        host.transform.SetParent(transform, false);
        var a = new AudioSource[n];
        for (int i = 0; i < n; i++)
        {
            var s = host.AddComponent<AudioSource>();
            s.playOnAwake = false; s.loop = true; s.spatialBlend = 0f; s.volume = 0f;
            a[i] = s;
        }
        return a;
    }

    // ============================================================================================
    // PLAYING
    // ============================================================================================

    /// Where on screen a point is, as a stereo pan (−0.8 left … 0.8 right).
    public static float PanOf(Vector3 at)
    {
        var cam = FxKit.Cam;
        if (cam == null) return 0f;
        Vector3 vp = cam.WorldToViewportPoint(at);
        if (vp.z < 0f) return 0f;
        return Mathf.Clamp((vp.x - 0.5f) * 1.6f, -0.8f, 0.8f);
    }

    static float Gap(CombatCue c)
    {
        switch (c)
        {
            case CombatCue.Laser: return 0.06f;
            case CombatCue.Beam: return 0.08f;
            case CombatCue.Ion: return 0.1f;
            case CombatCue.Plasma: return 0.08f;
            case CombatCue.Cannon: return 0.05f;
            case CombatCue.Rail: return 0.1f;
            case CombatCue.Missile: return 0.08f;
            case CombatCue.Torpedo: return 0.2f;
            case CombatCue.Pd: return 0.16f;
            case CombatCue.Hangar: return 0.4f;
            case CombatCue.ShieldHit: return 0.07f;
            case CombatCue.Clang: return 0.05f;
            case CombatCue.Breach: return 0.3f;
            default: return 0.5f;
        }
    }

    static float Level(CombatCue c)
    {
        switch (c)
        {
            case CombatCue.Laser: return 0.38f;
            case CombatCue.Beam: return 0.30f;
            case CombatCue.Ion: return 0.36f;
            case CombatCue.Plasma: return 0.42f;
            case CombatCue.Cannon: return 0.40f;
            case CombatCue.Rail: return 0.45f;
            case CombatCue.Missile: return 0.35f;
            case CombatCue.Torpedo: return 0.50f;
            case CombatCue.Pd: return 0.17f;
            case CombatCue.Hangar: return 0.40f;
            case CombatCue.ShieldHit: return 0.24f;
            case CombatCue.Clang: return 0.30f;
            case CombatCue.Breach: return 0.30f;
            default: return 0.70f;
        }
    }

    /// Play a cue at a point, in a race's timbre. `weight` scales the volume (0..1.5).
    public static bool Play(CombatCue cue, Vector3 at, RaceVfxProfile race, float weight = 1f, float pitch = 1f)
    {
        var me = Instance;
        var sa = SimpleAudio.Instance;
        if (me == null || sa == null) return false;
        float gain = SimpleAudio.Audibility(at);
        if (gain <= 0.01f) return true;                 // handled: inaudible, don't spend the slot
        int i = (int)cue;
        float now = Time.unscaledTime;
        if (now < me.next[i]) return true;
        me.next[i] = now + Gap(cue);
        var clip = me.Clip(race, cue);
        if (clip == null) return false;
        float rp = race != null ? Mathf.Clamp(race.soundPitch, 0.5f, 2f) : 1f;
        sa.PlayCombat(clip, Level(cue) * weight * gain, pitch * rp * Random.Range(0.94f, 1.07f), PanOf(at));
        return true;
    }

    /// A round leaving a mount (ProjectileRenderer.Fire). Falls back to SimpleAudio's class cue.
    public static void Weapon(WeaponInfo w, Vector3 at, Unit shooter)
    {
        if (w == null) return;
        CombatCue cue;
        switch (w.cls)
        {
            case WeaponClass.PulseLaser: cue = CombatCue.Laser; break;
            case WeaponClass.BeamLaser: cue = w.ionizes ? CombatCue.Ion : CombatCue.Beam; break;
            case WeaponClass.PlasmaCannon: cue = CombatCue.Plasma; break;
            case WeaponClass.Railgun: cue = CombatCue.Rail; break;
            case WeaponClass.Missile: cue = w.hangar ? CombatCue.Hangar : CombatCue.Missile; break;
            case WeaponClass.Torpedo: cue = CombatCue.Torpedo; break;
            case WeaponClass.PointDefence: cue = CombatCue.Pd; break;
            default: cue = CombatCue.Cannon; break;
        }
        var race = shooter != null && shooter.owner != null ? RaceVfx.For(shooter) : null;
        if (!Play(cue, at, race))
        {
            var sa = SimpleAudio.Instance;
            if (sa != null) sa.PlayWeapon(w.cls, at);
        }
    }

    /// A round getting through to the hull: struck metal in the TARGET's race timbre, heavier and lower
    /// for a hit that hurt; an explosive round adds SimpleAudio's short boom.
    public static void Impact(Vector3 at, float dealt, Unit target, WeaponInfo w)
    {
        float heavy = Mathf.Clamp01(dealt / 60f);
        var race = target != null ? RaceVfx.For(target) : null;
        bool played = Play(CombatCue.Clang, at, race, Mathf.Lerp(0.55f, 1.2f, heavy), Mathf.Lerp(1.2f, 0.8f, heavy));
        var sa = SimpleAudio.Instance;
        if (sa != null && (!played || (w != null && CombatManager.KindOf(w.cls) == DamageKind.Explosive))) sa.PlayImpact(at, dealt);
    }

    public static void Pd(Vector3 at, Unit owner) => Play(CombatCue.Pd, at, owner != null ? RaceVfx.For(owner) : null);
    public static void Breach(Vector3 at, Unit u) => Play(CombatCue.Breach, at, u != null ? RaceVfx.For(u) : null);
    public static void Groan(Vector3 at, float size) => Play(CombatCue.Groan, at, null, Mathf.Clamp(size / 2.5f, 0.5f, 1.3f), Mathf.Lerp(1.15f, 0.8f, Mathf.InverseLerp(1f, 4f, size)));

    // ---- loop reports (ShipCombatFx) ----
    public static void ReportFire(Vector3 at, float intensity, RaceVfxProfile race)
    {
        var me = Instance;
        if (me == null) return;
        int style = race != null ? Mathf.Clamp((int)race.damageStyle, 0, 4) : 0;
        me.fireReports[me.fireHead] = new Report { at = at, k = Mathf.Clamp01(intensity), clip = style, time = Time.unscaledTime };
        me.fireHead = (me.fireHead + 1) % Reports;
    }

    public static void ReportEngine(Vector3 at, float throttle, float worldLength)
    {
        var me = Instance;
        if (me == null) return;
        int size = worldLength > 0.3f ? 2 : worldLength > 0.16f ? 1 : 0;
        me.engineReports[me.engineHead] = new Report { at = at, k = Mathf.Clamp01(throttle), clip = size, time = Time.unscaledTime };
        me.engineHead = (me.engineHead + 1) % Reports;
    }

    void Update()
    {
        float udt = Time.unscaledDeltaTime;
        pickIn -= udt;
        if (pickIn <= 0f)
        {
            pickIn = 0.25f;
            Assign(fireReports, fireSrc, fireTarget, firePan, null, CombatFx.FireLoops, true);
            Assign(engineReports, engineSrc, engineTarget, enginePan, enginePitch, CombatFx.EngineLoops, false);
        }
        var sa = SimpleAudio.Instance;
        float vol = sa != null ? sa.CombatVolume : 1f;
        float paused = Time.timeScale <= 0f ? 0.4f : 1f;
        Glide(fireSrc, fireTarget, firePan, null, vol * paused, udt);
        Glide(engineSrc, engineTarget, enginePan, enginePitch, vol * paused, udt);
    }

    static readonly int[] chosen = new int[8];
    static readonly float[] chosenScore = new float[8];

    void Assign(Report[] reps, AudioSource[] src, float[] target, float[] pan, float[] pitch, int allowed, bool fire)
    {
        allowed = Mathf.Min(allowed, src.Length);
        float now = Time.unscaledTime;
        int n = 0;
        for (int r = 0; r < reps.Length; r++)
        {
            var rep = reps[r];
            if (rep.time <= 0f || now - rep.time > 0.35f) continue;
            float score = SimpleAudio.Audibility(rep.at) * (0.35f + rep.k);
            if (score <= 0.02f) continue;
            // One loop per place.
            bool dup = false;
            for (int q = 0; q < n; q++)
                if ((reps[chosen[q]].at - rep.at).sqrMagnitude < 1e-4f) { dup = true; if (score > chosenScore[q]) { chosen[q] = r; chosenScore[q] = score; } break; }
            if (dup) continue;
            if (n < allowed) { chosen[n] = r; chosenScore[n] = score; n++; continue; }
            int worst = 0;
            for (int q = 1; q < n; q++) if (chosenScore[q] < chosenScore[worst]) worst = q;
            if (n > 0 && score > chosenScore[worst]) { chosen[worst] = r; chosenScore[worst] = score; }
        }
        for (int i = 0; i < src.Length; i++)
        {
            if (i >= n) { target[i] = 0f; continue; }
            var rep = reps[chosen[i]];
            var clip = fire ? FireLoop(rep.clip) : EngineLoop(rep.clip);
            if (src[i].clip != clip)
            {
                // Swap only a quiet source, so nothing clicks; otherwise fade it first.
                if (src[i].volume > 0.01f) { target[i] = 0f; continue; }
                src[i].clip = clip;
                src[i].time = Random.Range(0f, Mathf.Max(0f, clip.length - 0.1f));
            }
            if (!src[i].isPlaying) src[i].Play();
            target[i] = fire ? Mathf.Clamp01(chosenScore[i]) * 0.26f : Mathf.Clamp01(chosenScore[i]) * 0.07f;
            pan[i] = PanOf(rep.at);
            if (pitch != null) pitch[i] = 0.85f + 0.3f * rep.k;
        }
    }

    static void Glide(AudioSource[] src, float[] target, float[] pan, float[] pitch, float master, float udt)
    {
        for (int i = 0; i < src.Length; i++)
        {
            var s = src[i];
            if (s == null) continue;
            float want = target[i] * master;
            s.volume = Mathf.MoveTowards(s.volume, want, udt * 0.6f);
            s.panStereo = Mathf.MoveTowards(s.panStereo, pan[i], udt * 1.5f);
            if (pitch != null) s.pitch = Mathf.MoveTowards(s.pitch, pitch[i] > 0f ? pitch[i] : 1f, udt * 0.5f);
            if (s.volume <= 0.0005f && want <= 0f && s.isPlaying) s.Stop();
        }
    }

    // ============================================================================================
    // CLIPS
    // ============================================================================================
    AudioClip Clip(RaceVfxProfile race, CombatCue cue)
    {
        var key = race ?? Neutral;
        if (!byRace.TryGetValue(key, out var set))
        {
            // Profiles are rebuilt by RaceVfx.Reload (F10): drop clips of stale ones.
            if (byRace.Count >= 8)
            {
                foreach (var kv in byRace) foreach (var c in kv.Value) if (c != null) Destroy(c);
                byRace.Clear();
            }
            set = new AudioClip[CueCount];
            byRace[key] = set;
        }
        int i = (int)cue;
        if (set[i] == null)
        {
            var d = Synth(cue, 1234 + i * 97);
            // The groan is a hull, not a weapon: no race timbre.
            if (race != null && cue != CombatCue.Groan) Colourise(d, race.soundWobble, race.soundGrit, race.soundGlass, race.soundSoft, 777 + i);
            set[i] = Make("combat_" + cue, d);
        }
        return set[i];
    }

    static readonly RaceVfxProfile Neutral = new RaceVfxProfile();

    AudioClip FireLoop(int style)
    {
        style = Mathf.Clamp(style, 0, 4);
        if (fireLoops[style] == null) fireLoops[style] = Make("fire_loop_" + (RaceDamage)style, FireLoopData((RaceDamage)style, 4100 + style));
        return fireLoops[style];
    }

    AudioClip EngineLoop(int size)
    {
        size = Mathf.Clamp(size, 0, 2);
        if (engineLoops[size] == null) engineLoops[size] = Make("engine_loop_" + size, EngineLoopData(size, 5200 + size));
        return engineLoops[size];
    }

    static AudioClip Make(string name, float[] d)
    {
        var c = AudioClip.Create(name, d.Length, 1, SR, false);
        c.SetData(d, 0);
        return c;
    }

    // ---- the generators (pure; mirrored by the offline preview tools/…/combat_sfx.py) ----------------
    public static float[] Synth(CombatCue cue, int seed)
    {
        var rng = new System.Random(seed);
        switch (cue)
        {
            case CombatCue.Laser:
            {
                var d = Sweep(0.11f, 1750f, 640f, 26f, 0.34f);
                Add(d, Sweep(0.11f, 3500f, 1280f, 34f, 0.10f));
                return Fade(d);
            }
            case CombatCue.Beam:
            {
                int n = Len(0.26f); var d = new float[n];
                float ph1 = 0f, ph2 = 0f, lp = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)SR;
                    float vib = 1f + 0.006f * Mathf.Sin(2f * Mathf.PI * 40f * t);
                    ph1 += 2f * Mathf.PI * 880f * vib / SR; ph2 += 2f * Mathf.PI * 1320f * vib / SR;
                    lp += (Noise(rng) - lp) * 0.05f;
                    float env = Mathf.Min(1f, t / 0.01f) * Mathf.Exp(-5f * t);
                    d[i] = (Mathf.Sin(ph1) + 0.4f * Mathf.Sin(ph2) + lp * 0.6f) * env * 0.2f;
                }
                return Fade(d);
            }
            case CombatCue.Ion:
            {
                int n = Len(0.36f); var d = new float[n];
                float ph = 0f, lp = 0f; int burst = 0;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)SR;
                    ph += 2f * Mathf.PI * 110f / SR;
                    float buzz = Mathf.Sign(Mathf.Sin(ph)) * 0.25f + Mathf.Sin(ph * 2f) * 0.2f;
                    lp += (buzz - lp) * 0.2f;
                    if (burst <= 0 && rng.NextDouble() < 0.004) burst = (int)(SR * 0.002f);
                    float crack = burst > 0 ? Noise(rng) * 0.9f : 0f;
                    if (burst > 0) burst--;
                    float zap = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(2400f, 900f, t / 0.36f) * t) * Mathf.Exp(-14f * t) * 0.3f;
                    d[i] = (lp + crack + zap) * Mathf.Exp(-6f * t) * 0.45f;
                }
                return Fade(d);
            }
            case CombatCue.Plasma:
            {
                var d = Sweep(0.32f, 150f, 430f, 9f, 0.38f);
                int n = d.Length;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)SR;
                    d[i] += Mathf.Sin(2f * Mathf.PI * 70f * t) * (1f + 0.5f * Mathf.Sin(2f * Mathf.PI * 28f * t)) * Mathf.Exp(-7f * t) * 0.22f;
                }
                return Fade(d);
            }
            case CombatCue.Cannon:
            {
                var d = Sweep(0.14f, 140f, 55f, 30f, 0.55f);
                float lp = 0f;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)SR;
                    lp += (Noise(rng) - lp) * 0.3f;
                    d[i] += lp * Mathf.Exp(-80f * t) * 0.6f;
                }
                return Fade(d);
            }
            case CombatCue.Rail:
            {
                int n = Len(0.16f); var d = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)SR;
                    float spike = Mathf.Sin(2f * Mathf.PI * 2200f * t) * Mathf.Exp(-160f * t);
                    float ping = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(4000f, 1500f, t / 0.16f) * t) * Mathf.Exp(-30f * t) * 0.25f;
                    d[i] = (Noise(rng) * 0.85f * Mathf.Exp(-48f * t) + spike * 0.5f + ping) * 0.55f;
                }
                return Fade(d);
            }
            case CombatCue.Missile: return Fade(Whoosh(0.45f, 0.02f, 0.34f, rng, 0.5f, 0.18f));
            case CombatCue.Torpedo:
            {
                var d = Whoosh(0.9f, 0.01f, 0.18f, rng, 0.55f, 0f);
                Add(d, Sweep(0.4f, 75f, 45f, 12f, 0.6f));
                return Fade(d);
            }
            case CombatCue.Pd:
            {
                int n = Len(0.22f); var d = new float[n];
                for (int k = 0; k < 6; k++)
                {
                    int s0 = (int)(SR * (k * 0.032f + (float)rng.NextDouble() * 0.006f));
                    for (int j = 0; j < SR * 0.03f && s0 + j < n; j++)
                    {
                        float t = j / (float)SR;
                        d[s0 + j] += (Mathf.Sin(2f * Mathf.PI * 2600f * t) * Mathf.Exp(-120f * t) * 0.5f + Noise(rng) * Mathf.Exp(-300f * t) * 0.4f) * 0.45f;
                    }
                }
                return Fade(d);
            }
            case CombatCue.Hangar:
            {
                int n = Len(0.75f); var d = new float[n];
                Add(d, Clank(0.3f, 420f, 0.5f), 0);
                Add(d, Whoosh(0.55f, 0.02f, 0.28f, rng, 0.45f, 0f), Len(0.12f));
                return Fade(d);
            }
            case CombatCue.ShieldHit:
            {
                var d = Sweep(0.24f, 620f, 1240f, 14f, 0.22f);
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)SR;
                    d[i] += (Mathf.Sin(2f * Mathf.PI * 180f * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * 270f * t)) * Mathf.Exp(-10f * t) * 0.12f;
                }
                return Fade(d);
            }
            case CombatCue.Clang:
            {
                var d = Clank(0.32f, 310f, 0.55f);
                for (int i = 0; i < Len(0.004f) && i < d.Length; i++) d[i] += Noise(rng) * 0.5f;
                return Fade(d);
            }
            case CombatCue.Breach:
            {
                int n = Len(0.7f); var d = new float[n];
                float lp = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)SR;
                    float x = Noise(rng);
                    lp += (x - lp) * 0.08f;
                    d[i] = (x - lp) * Mathf.Min(1f, t / 0.02f) * Mathf.Exp(-4f * t) * 0.5f;
                }
                return Fade(d);
            }
            default: // Groan
            {
                int n = Len(1.8f); var d = new float[n];
                float ph = 0f, lp = 0f, rum = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)SR, k = t / 1.8f;
                    float f = Mathf.Lerp(95f, 38f, k) * (1f + 0.04f * Mathf.Sin(2f * Mathf.PI * 3f * t));
                    ph += f / SR;
                    float saw = (ph - Mathf.Floor(ph)) * 2f - 1f;
                    lp += (saw - lp) * 0.04f;
                    rum += (Noise(rng) - rum) * 0.01f;
                    float creak = Mathf.Sin(2f * Mathf.PI * 300f * t) * Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * 7f * t)) * Mathf.Exp(-2.5f * t) * 0.25f;
                    float env = Mathf.Min(1f, t / 0.1f) * Mathf.Exp(-1.6f * t);
                    d[i] = (lp * 0.8f + rum * 2.2f + creak) * env * 0.6f;
                }
                return Fade(d);
            }
        }
    }

    /// A seamless 2 s loop for a burning hull, by damage style.
    public static float[] FireLoopData(RaceDamage style, int seed)
    {
        var rng = new System.Random(seed);
        float L = 2f, X = 0.2f;
        int n = Len(L + X), loop = Len(L), xf = Len(X);
        var d = new float[n];
        float lp = 0f, lp2 = 0f; int pop = 0; float popAmp = 0f;
        float pingF = 0f; int ping = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            float x = Noise(rng);
            lp += (x - lp) * 0.02f;
            lp2 += (x - lp2) * 0.25f;
            float v;
            switch (style)
            {
                case RaceDamage.Vapour:
                    v = (x - lp2) * 0.22f * (0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * 1.5f * t)) + lp * 0.6f;
                    break;
                case RaceDamage.Magma:
                    if (ping <= 0 && rng.NextDouble() < 0.0004) { ping = Len(0.07f); pingF = 80f + (float)rng.NextDouble() * 90f; }
                    float bl = 0f;
                    if (ping > 0) { float tt = 0.07f - ping / (float)SR; bl = Mathf.Sin(2f * Mathf.PI * pingF * (1f + tt * 6f) * tt) * Mathf.Sin(Mathf.PI * tt / 0.07f) * 0.5f; ping--; }
                    v = lp * 2.4f + bl;
                    break;
                case RaceDamage.Shatter:
                    if (ping <= 0 && rng.NextDouble() < 0.0003) { ping = Len(0.08f); pingF = 2500f + (float)rng.NextDouble() * 2500f; }
                    float gl = 0f;
                    if (ping > 0) { float tt = 0.08f - ping / (float)SR; gl = Mathf.Sin(2f * Mathf.PI * pingF * tt) * Mathf.Exp(-60f * tt) * 0.35f; ping--; }
                    v = gl + Mathf.Sin(2f * Mathf.PI * 240f * t) * 0.03f + lp * 0.3f;
                    break;
                default:   // Burn / Sap
                    bool sap = style == RaceDamage.Sap;
                    if (pop <= 0 && rng.NextDouble() < (sap ? 0.0007 : 0.0015)) { pop = Len(0.005f); popAmp = 0.3f + (float)rng.NextDouble() * 0.5f; }
                    float pp = 0f;
                    if (pop > 0) { pp = Noise(rng) * popAmp; pop--; }
                    v = lp * 1.6f + pp * (sap ? 0.5f : 1f);
                    if (sap) v += Mathf.Sin(2f * Mathf.PI * 140f * t) * Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * 0.5f * t) - 0.85f) * 0.6f;
                    break;
            }
            d[i] = v * 0.5f;
        }
        return Loopify(d, loop, xf);
    }

    /// A seamless 2 s engine hum (0 small … 2 large): a low harmonic stack (integer cycles in 2 s) and rumble.
    public static float[] EngineLoopData(int size, int seed)
    {
        var rng = new System.Random(seed);
        float f0 = size == 2 ? 36f : size == 1 ? 50f : 70f;
        float L = 2f, X = 0.2f;
        int n = Len(L + X), loop = Len(L), xf = Len(X);
        var d = new float[n];
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            lp += (Noise(rng) - lp) * 0.015f;
            float s = Mathf.Sin(2f * Mathf.PI * f0 * t) * 0.5f + Mathf.Sin(2f * Mathf.PI * f0 * 2f * t) * 0.25f
                    + Mathf.Sin(2f * Mathf.PI * f0 * 3f * t) * 0.12f;
            float am = 1f + 0.08f * Mathf.Sin(2f * Mathf.PI * 1.5f * t);
            d[i] = (s * am + lp * 2f) * 0.4f;
        }
        return Loopify(d, loop, xf);
    }

    /// Race timbre: the same sound, coloured. See RaceVfxProfile's sound* fields.
    public static void Colourise(float[] d, float wobble, float grit, float glass, float soft, int seed)
    {
        if (d == null || d.Length == 0) return;
        if (wobble <= 0.001f && grit <= 0.001f && glass <= 0.001f && soft <= 0.001f) return;
        var rng = new System.Random(seed);
        var src = (float[])d.Clone();
        float peak0 = Peak(src);
        float env = 0f, lp = 0f, br = 0f; int burst = 0;
        int attack = Len(0.02f * soft);
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            float x = src[i];
            env += (Mathf.Abs(x) - env) * 0.01f;
            float y = x;
            if (wobble > 0.001f)
            {
                float delay = (0.007f + 0.003f * Mathf.Sin(2f * Mathf.PI * 0.8f * t)) * SR;
                int j = i - (int)delay;
                float ch = j >= 0 ? src[j] : 0f;
                y = y * (1f + 0.35f * wobble * Mathf.Sin(2f * Mathf.PI * 17f * t)) + ch * 0.45f * wobble;
            }
            if (glass > 0.001f)
                y += glass * x * (0.45f * Mathf.Sin(2f * Mathf.PI * 2900f * t) + 0.2f * Mathf.Sin(2f * Mathf.PI * 4630f * t));
            if (grit > 0.001f)
            {
                if (burst <= 0 && rng.NextDouble() < 0.003 * grit) burst = Len(0.003f);
                if (burst > 0) { y += Noise(rng) * env * 1.0f * grit; burst--; }
            }
            if (soft > 0.001f)
            {
                lp += (y - lp) * Mathf.Lerp(1f, 0.25f, soft);
                br += (Noise(rng) - br) * 0.1f;
                y = lp + br * env * 0.6f * soft;
                if (i < attack) y *= i / (float)attack;
            }
            d[i] = y;
        }
        float peak1 = Peak(d);
        if (peak1 > 1e-6f && peak0 > 1e-6f)
        {
            float k = Mathf.Min(1.2f, peak0 / peak1);
            for (int i = 0; i < d.Length; i++) d[i] *= k;
        }
        Fade(d);
    }

    // ---- primitives ----
    static int Len(float seconds) => Mathf.Max(1, (int)(SR * seconds));
    static float Noise(System.Random r) => (float)(r.NextDouble() * 2.0 - 1.0);

    static float Peak(float[] d)
    {
        float p = 0f;
        for (int i = 0; i < d.Length; i++) { float a = Mathf.Abs(d[i]); if (a > p) p = a; }
        return p;
    }

    static float[] Sweep(float dur, float f0, float f1, float decay, float amp)
    {
        int n = Len(dur); var d = new float[n]; float ph = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            ph += 2f * Mathf.PI * Mathf.Lerp(f0, f1, t / dur) / SR;
            d[i] = Mathf.Sin(ph) * Mathf.Exp(-decay * t) * amp;
        }
        return d;
    }

    /// Filtered noise whose low-pass opens then closes (a rocket leaving); `pop` adds an ignition click.
    static float[] Whoosh(float dur, float cutLo, float cutHi, System.Random rng, float amp, float pop)
    {
        int n = Len(dur); var d = new float[n]; float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR, k = t / dur;
            float x = Noise(rng);
            lp += (x - lp) * Mathf.Lerp(cutLo, cutHi, Mathf.Sin(k * Mathf.PI));
            d[i] = lp * Mathf.Sin(k * Mathf.PI) * amp + (pop > 0f ? x * Mathf.Exp(-200f * t) * pop : 0f);
        }
        return d;
    }

    /// Struck metal: inharmonic partials (ratios of a free bar) with their own decays.
    static float[] Clank(float dur, float f0, float amp)
    {
        int n = Len(dur); var d = new float[n];
        float[] ratio = { 1f, 2.73f, 4.41f, 7.13f, 10.2f };
        float[] dec = { 14f, 20f, 26f, 34f, 45f };
        float[] a = { 1f, 0.6f, 0.45f, 0.3f, 0.2f };
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR, s = 0f;
            for (int k = 0; k < ratio.Length; k++) s += Mathf.Sin(2f * Mathf.PI * f0 * ratio[k] * t) * Mathf.Exp(-dec[k] * t) * a[k];
            d[i] = s * amp / 2.55f;
        }
        return d;
    }

    static void Add(float[] d, float[] o, int at = 0)
    {
        for (int i = 0; i < o.Length && at + i < d.Length; i++) d[at + i] += o[i];
    }

    /// 4 ms fade at the end (and a 1 ms one at the start) so no cue clicks.
    static float[] Fade(float[] d)
    {
        int fo = Mathf.Min(d.Length, Len(0.004f)), fi = Mathf.Min(d.Length, Len(0.001f));
        for (int i = 0; i < fo; i++) d[d.Length - 1 - i] *= i / (float)fo;
        for (int i = 0; i < fi; i++) d[i] *= i / (float)fi;
        return d;
    }

    /// Crossfade the tail into the head so the first `loop` samples repeat seamlessly.
    static float[] Loopify(float[] d, int loop, int xf)
    {
        var o = new float[loop];
        for (int i = 0; i < loop; i++)
        {
            if (i < xf && loop + i < d.Length)
            {
                float k = i / (float)xf;
                o[i] = d[i] * k + d[loop + i] * (1f - k);
            }
            else o[i] = d[i];
        }
        return o;
    }
}

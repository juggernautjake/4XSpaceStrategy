using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// GROUND COMBAT AUDIO — named hooks, synthesised placeholders (2026-12-18, G6 direct control)
//
// Jacob: "Should feel like helldivers or halo or call of duty or battle field or battlefront."
//
// The project has no audio assets: SimpleAudio and CombatAudio synthesise every cue. Space combat audio
// is gated by SimpleAudio.Audibility (silent away from the system view), which is the wrong rule far
// below the galaxy, so the ground fight keeps its own small voice pool here. Every sound the fight makes
// goes through ONE NAMED HOOK below (Shot, Impact, Boom, Whizz, Reload, HitMarker, Kill, Hurt, Beacon,
// Incoming ...): swap a hook's clip for a recorded one later and nothing else changes. Clips are
// generated once (noise bursts, sine thumps and sweeps; energy weapons reuse CombatAudio.Synth's plasma,
// beam, missile and shield cues), cached, and played positionally (distance falloff + pan from the
// camera). Volume follows the Settings "Combat sounds" slider and mute.
// ============================================================================================
public static class GcAudio
{
    const int SR = 32000;
    static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
    static AudioSource[] voices;
    static int next;
    static GameObject host;
    static readonly Dictionary<string, float> gap = new Dictionary<string, float>();
    public static int Played { get; private set; }
    public static bool Enabled = true;

    static void EnsureVoices()
    {
        if (host != null) return;
        host = new GameObject("GcAudio");
        Object.DontDestroyOnLoad(host);
        voices = new AudioSource[20];
        for (int i = 0; i < voices.Length; i++)
        {
            var s = host.AddComponent<AudioSource>();
            s.playOnAwake = false; s.spatialBlend = 0f; s.loop = false;
            voices[i] = s;
        }
    }

    public static void Shutdown()
    {
        if (host != null) Object.Destroy(host);
        host = null; voices = null;
    }

    static float Mix
    {
        get
        {
            var sa = SimpleAudio.Instance;
            if (sa == null) return 0.8f;
            return sa.Muted ? 0f : sa.CombatVolume;
        }
    }

    static void Play(string key, System.Func<float[]> synth, Vector3 at, float vol, float pitch = 1f, float minGap = 0f, bool positional = true)
    {
        if (!Enabled) return;
        float now = Time.unscaledTime;
        if (minGap > 0f)
        {
            if (gap.TryGetValue(key, out float t) && now < t) return;
            gap[key] = now + minGap;
        }
        if (!clips.TryGetValue(key, out var clip) || clip == null)
        {
            var d = synth();
            clip = AudioClip.Create("gc_" + key, d.Length, 1, SR, false);
            clip.SetData(d, 0);
            clips[key] = clip;
        }
        EnsureVoices();
        float pan = 0f;
        if (positional)
        {
            var cam = Camera.main;
            if (cam != null)
            {
                Vector3 to = at - cam.transform.position;
                float dist = to.magnitude;
                vol *= 1f / (1f + Mathf.Pow(dist / 18f, 1.4f));
                if (dist > 0.5f) pan = Mathf.Clamp(Vector3.Dot(cam.transform.right, to / dist) * 0.8f, -0.8f, 0.8f);
            }
        }
        vol *= Mix;
        if (vol < 0.01f) return;
        AudioSource pick = null;
        for (int i = 0; i < voices.Length; i++)
        {
            var s = voices[(next + i) % voices.Length];
            if (!s.isPlaying) { pick = s; next = (next + i + 1) % voices.Length; break; }
        }
        if (pick == null) { pick = voices[next]; next = (next + 1) % voices.Length; }
        pick.clip = clip;
        pick.volume = Mathf.Clamp01(vol);
        pick.pitch = pitch;
        pick.panStereo = pan;
        pick.Play();
        Played++;
    }

    // ---- synthesis ----------------------------------------------------------------------------

    static float[] Buf(float seconds) => new float[Mathf.Max(1, (int)(seconds * SR))];

    /// A gunshot: a noise crack, a low-passed body and a sine thump that falls in pitch.
    static float[] Gun(float len, float crack, float crackDecay, float body, float bodyDecay, float lp, float thumpHz, float thump, int seed)
    {
        var d = Buf(len);
        var r = new System.Random(seed);
        float y = 0f, ph = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            float n = (float)(r.NextDouble() * 2.0 - 1.0);
            y += (n - y) * lp;
            float f = thumpHz * (0.45f + 0.55f * Mathf.Exp(-t * 18f));
            ph += f / SR * Mathf.PI * 2f;
            d[i] = n * crack * Mathf.Exp(-t * crackDecay) + y * body * Mathf.Exp(-t * bodyDecay) + Mathf.Sin(ph) * thump * Mathf.Exp(-t * 14f);
        }
        return Norm(d, 0.95f);
    }

    static float[] Tone(float len, float f0, float f1, float decay, float amp, float noise = 0f, int seed = 1)
    {
        var d = Buf(len);
        var r = new System.Random(seed);
        float ph = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR, k = t / len;
            ph += Mathf.Lerp(f0, f1, k) / SR * Mathf.PI * 2f;
            float env = Mathf.Exp(-t * decay) * Mathf.Clamp01(t * 400f);
            d[i] = (Mathf.Sin(ph) * amp + (float)(r.NextDouble() * 2 - 1) * noise) * env;
        }
        return Norm(d, 0.9f);
    }

    static float[] Whoosh(float len, float lp0, float lp1, int seed, float attack = 0.1f)
    {
        var d = Buf(len);
        var r = new System.Random(seed);
        float y = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float k = i / (float)d.Length;
            float n = (float)(r.NextDouble() * 2 - 1);
            y += (n - y) * Mathf.Lerp(lp0, lp1, k);
            d[i] = y * Mathf.Clamp01(k / attack) * (1f - k);
        }
        return Norm(d, 0.9f);
    }

    static float[] Concat(params float[][] parts)
    {
        int n = 0; foreach (var p in parts) n += p.Length;
        var d = new float[n]; int o = 0;
        foreach (var p in parts) { System.Array.Copy(p, 0, d, o, p.Length); o += p.Length; }
        return d;
    }

    static float[] Norm(float[] d, float peak)
    {
        float m = 1e-4f;
        for (int i = 0; i < d.Length; i++) m = Mathf.Max(m, Mathf.Abs(d[i]));
        float k = peak / m;
        for (int i = 0; i < d.Length; i++) d[i] *= k;
        return d;
    }

    static float[] FromCombat(CombatCue c, int seed)
    {
        try { return CombatAudio.Synth(c, seed); } catch { return Tone(0.2f, 600f, 300f, 12f, 0.7f); }
    }

    // ---- the hooks ----------------------------------------------------------------------------

    public static void Shot(WeaponDef w, Vector3 at, bool player)
    {
        float vol = (player ? 0.85f : 0.55f) * w.loud;
        float gp = player ? 0f : 0.035f;
        float pitch = Random.Range(0.95f, 1.06f) * (w.loud < 0.5f ? 1.25f : 1f);
        string sup = w.loud < 0.5f ? "_sup" : "";
        switch (w.sound)
        {
            case GcSound.Rifle: Play("rifle" + sup, () => Gun(0.35f, sup != "" ? 0.2f : 1f, 70f, 0.8f, 14f, 0.25f, 140f, 0.6f, 11), at, vol, pitch, gp); break;
            case GcSound.Carbine: Play("carbine" + sup, () => Gun(0.32f, sup != "" ? 0.2f : 1f, 60f, 0.8f, 15f, 0.3f, 160f, 0.5f, 12), at, vol, pitch, gp); break;
            case GcSound.Smg: Play("smg" + sup, () => Gun(0.22f, sup != "" ? 0.2f : 0.9f, 90f, 0.6f, 22f, 0.35f, 200f, 0.35f, 13), at, vol * 0.85f, pitch, gp); break;
            case GcSound.Shotgun: Play("shotgun", () => Gun(0.6f, 1f, 30f, 1f, 7f, 0.15f, 90f, 0.9f, 14), at, vol * 1.1f, pitch, gp); break;
            case GcSound.Sniper: Play("sniper" + sup, () => Gun(1.1f, 1f, 40f, 1f, 3.5f, 0.12f, 70f, 1f, 15), at, vol * 1.2f, pitch, gp); break;
            case GcSound.Lmg: Play("lmg" + sup, () => Gun(0.32f, 1f, 65f, 0.9f, 13f, 0.2f, 120f, 0.7f, 16), at, vol, pitch * 0.95f, gp); break;
            case GcSound.Pistol: Play("pistol" + sup, () => Gun(0.25f, 1f, 80f, 0.5f, 20f, 0.3f, 220f, 0.3f, 17), at, vol * 0.8f, pitch, gp); break;
            case GcSound.HeavyMg: Play("hmg", () => Gun(0.45f, 1f, 45f, 1f, 9f, 0.15f, 90f, 0.9f, 18), at, vol * 1.1f, pitch * 0.9f, gp); break;
            case GcSound.Rocket: Play("rocket", () => Concat(Gun(0.12f, 0.5f, 40f, 1f, 20f, 0.1f, 70f, 1f, 19), Whoosh(0.7f, 0.05f, 0.25f, 20)), at, vol, pitch, gp); break;
            case GcSound.Thump: Play("thump", () => Gun(0.3f, 0.2f, 60f, 0.5f, 18f, 0.1f, 85f, 1f, 21), at, vol, pitch, gp); break;
            case GcSound.Flak: Play("flak", () => Gun(0.5f, 1f, 35f, 1f, 8f, 0.12f, 75f, 1f, 22), at, vol, pitch, gp); break;
            case GcSound.Cannon: Play("cannon", () => Gun(1.4f, 1f, 25f, 1f, 3f, 0.06f, 45f, 1f, 23), at, vol * 1.3f, pitch, gp); break;
            case GcSound.Plasma: Play("plasma", () => FromCombat(CombatCue.Plasma, 31), at, vol * 0.9f, pitch * 1.25f, gp); break;
            case GcSound.Beam: BeamHum(at, player); break;
            case GcSound.Melee: Play("melee", () => Whoosh(0.25f, 0.3f, 0.6f, 24, 0.3f), at, vol, pitch, 0f); break;
            case GcSound.Throw: Play("throw", () => Whoosh(0.3f, 0.15f, 0.4f, 25, 0.4f), at, vol * 0.6f, pitch, 0f); break;
        }
    }

    public static void BeamHum(Vector3 at, bool player) => Play("beam", () => FromCombat(CombatCue.Beam, 32), at, player ? 0.5f : 0.35f, 1f, 0.11f);
    public static void Impact(GcSurface s, Vector3 at)
    {
        switch (s)
        {
            case GcSurface.Metal: Play("imp_metal", () => Tone(0.18f, 2600f, 2300f, 25f, 0.6f, 0.4f, 3), at, 0.35f, Random.Range(0.9f, 1.15f), 0.03f); break;
            case GcSurface.Water: Play("imp_water", () => Whoosh(0.2f, 0.4f, 0.1f, 4, 0.05f), at, 0.3f, Random.Range(0.9f, 1.2f), 0.04f); break;
            case GcSurface.Shield: ShieldHit(at); break;
            default: Play("imp_dirt", () => Gun(0.09f, 0.6f, 90f, 0.6f, 40f, 0.3f, 300f, 0.1f, 5), at, 0.25f, Random.Range(0.85f, 1.2f), 0.03f); break;
        }
    }
    public static void ShieldHit(Vector3 at) => Play("shieldhit", () => FromCombat(CombatCue.ShieldHit, 33), at, 0.35f, 1.2f, 0.05f);
    public static void ShieldBreak(Vector3 at) => Play("shieldbreak", () => Tone(0.5f, 1800f, 300f, 6f, 0.7f, 0.3f, 6), at, 0.5f, 1f, 0.1f);
    public static void Boom(Vector3 at, float size)
    {
        float s = Mathf.Clamp01(size);
        Play("boom", () => Gun(1.8f, 0.6f, 20f, 1f, 2.6f, 0.05f, 50f, 1f, 7), at, 0.7f + 0.5f * s, Mathf.Lerp(1.2f, 0.7f, s) * Random.Range(0.95f, 1.05f), 0.04f);
    }
    public static void Emp(Vector3 at) => Play("emp", () => FromCombat(CombatCue.Ion, 34), at, 0.7f, 0.8f, 0.1f);
    public static void Pop(Vector3 at) => Play("pop", () => Concat(Gun(0.1f, 0.4f, 60f, 0.4f, 30f, 0.2f, 200f, 0.4f, 8), Whoosh(1.2f, 0.08f, 0.02f, 9, 0.05f)), at, 0.5f, 1f, 0.1f);
    public static void Bounce(Vector3 at) => Play("bounce", () => Tone(0.06f, 900f, 700f, 60f, 0.6f, 0.3f, 10), at, 0.25f, Random.Range(0.9f, 1.2f), 0.05f);
    public static void Whizz(Vector3 at) => Play("whizz", () => Whoosh(0.16f, 0.6f, 0.2f, 26, 0.4f), at, 0.35f, Random.Range(0.8f, 1.3f), 0.06f, false);
    public static void Slide(Vector3 at) => Play("slide", () => Whoosh(0.6f, 0.1f, 0.05f, 27, 0.05f), at, 0.35f, 1f, 0.2f);
    public static void Click() => Play("click", () => Tone(0.04f, 3200f, 2800f, 80f, 0.6f, 0.5f, 28), Vector3.zero, 0.5f, 1f, 0.1f, false);
    public static void Reload(int stage) => Play("reload" + stage, () => Concat(Tone(0.05f, 1600f + stage * 400f, 1200f, 70f, 0.5f, 0.6f, 29 + stage), Buf(0.05f), Tone(0.05f, 900f + stage * 300f, 700f, 70f, 0.5f, 0.6f, 35 + stage)), Vector3.zero, 0.45f, 1f, 0.05f, false);
    public static void Overheat(Vector3 at) => Play("overheat", () => Whoosh(0.9f, 0.6f, 0.2f, 36, 0.02f), at, 0.5f, 1.3f, 0.3f);
    public static void HitMarker(bool head, bool kill)
    {
        if (kill) Play("hm_kill", () => Concat(Tone(0.05f, 1400f, 1400f, 40f, 0.8f), Tone(0.08f, 2100f, 2100f, 30f, 0.8f)), Vector3.zero, 0.45f, 1f, 0f, false);
        else if (head) Play("hm_head", () => Tone(0.07f, 2600f, 2400f, 35f, 0.8f, 0.05f), Vector3.zero, 0.4f, 1f, 0.03f, false);
        else Play("hm", () => Tone(0.04f, 1800f, 1700f, 60f, 0.7f, 0.1f), Vector3.zero, 0.3f, Random.Range(0.97f, 1.03f), 0.03f, false);
    }
    public static void Kill() { }
    public static void Hurt() => Play("hurt", () => Gun(0.25f, 0.1f, 40f, 0.6f, 15f, 0.05f, 70f, 1f, 37), Vector3.zero, 0.5f, 1f, 0.12f, false);
    public static void Downed(Vector3 at, bool player) => Play("downed", () => Tone(0.6f, 400f, 120f, 4f, 0.6f, 0.1f, 38), at, player ? 0.6f : 0.3f, 1f, 0.2f, !player);
    public static void Death(Vector3 at, bool player) => Play("death", () => Gun(0.4f, 0.1f, 30f, 0.8f, 8f, 0.04f, 60f, 0.8f, 39), at, player ? 0.7f : 0.35f, 1f, 0.1f, !player);
    public static void Medkit(Vector3 at) => Play("medkit", () => Concat(Tone(0.12f, 880f, 880f, 10f, 0.5f), Tone(0.18f, 1320f, 1320f, 8f, 0.5f)), at, 0.45f, 1f, 0.2f);
    public static void Beacon(Vector3 at) => Play("beacon", () => Concat(Tone(0.08f, 1500f, 1500f, 5f, 0.6f), Buf(0.06f), Tone(0.08f, 2000f, 2000f, 5f, 0.6f), Buf(0.06f), Tone(0.14f, 2600f, 2600f, 5f, 0.6f)), at, 0.6f, 1f, 0.2f);
    public static void ComboKey(int i) => Play("combo", () => Tone(0.05f, 1200f, 1300f, 30f, 0.6f), Vector3.zero, 0.35f, 1f + i * 0.08f, 0f, false);
    public static void ComboFail() => Play("combofail", () => Tone(0.18f, 300f, 200f, 10f, 0.6f, 0.2f), Vector3.zero, 0.45f, 1f, 0.1f, false);
    public static void Incoming(Vector3 at) => Play("incoming", () => Tone(1.4f, 2400f, 500f, 0.8f, 0.5f, 0.15f, 40), at, 0.9f, 1f, 0.15f);
    public static void Pod(Vector3 at) => Play("pod", () => Gun(1.2f, 0.8f, 18f, 1f, 3f, 0.05f, 40f, 1f, 41), at, 1f, 0.8f, 0.1f);
    public static void Laser(Vector3 at) => Play("orblaser", () => FromCombat(CombatCue.Beam, 42), at, 0.8f, 0.6f, 0.2f);
    public static void Deploy(Vector3 at) => Play("deploy", () => Concat(Tone(0.06f, 700f, 900f, 30f, 0.6f, 0.4f, 43), Tone(0.1f, 1100f, 1400f, 20f, 0.6f, 0.2f, 44)), at, 0.5f, 1f, 0.1f);
    public static void Capture(bool ours) => Play(ours ? "cap_ok" : "cap_lost", () => ours ? Concat(Tone(0.15f, 660f, 660f, 6f, 0.5f), Tone(0.25f, 990f, 990f, 5f, 0.5f)) : Concat(Tone(0.15f, 520f, 520f, 6f, 0.5f), Tone(0.3f, 390f, 390f, 5f, 0.5f)), Vector3.zero, 0.5f, 1f, 0.5f, false);
    public static void Ui() => Play("ui", () => Tone(0.03f, 2000f, 2000f, 80f, 0.4f), Vector3.zero, 0.3f, 1f, 0.02f, false);
}

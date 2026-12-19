using UnityEngine;

// ============================================================================================
// SPACE BATTLE AUDIO — the cockpit's sounds: guns, hits, booms, and the LOCK TONE (2026-12-18)
//
// Jacob: "...fully drivable controllable ... flying vehicles..." — a lock-on you can hear: a slow beep while
// your seeker is locking, a steady tone once it holds, and a fast warble when something has locked YOU.
//
// Every clip is synthesised once (sine chirps, filtered noise), played through two AudioSources on the
// sandbox host: one for one-shots, one looping for the lock / warning tones. Mute while SpaceBattleSandbox
// .Simulate runs (hundreds of shots a second of game time would be noise).
// ============================================================================================
public static class SbAudio
{
    public static bool Mute;
    static AudioSource shots, loop;
    static AudioClip laser, cannon, ion, missile, boom, bigBoom, hurtShield, hurtHull, hit, lockBeep, locked, warning, lance, flare;
    static int loopState = -1;
    static float lastShot;

    public static void Attach(GameObject host)
    {
        shots = host.AddComponent<AudioSource>(); shots.playOnAwake = false; shots.spatialBlend = 0f; shots.volume = 0.55f;
        loop = host.AddComponent<AudioSource>(); loop.playOnAwake = false; loop.loop = true; loop.spatialBlend = 0f; loop.volume = 0.35f;
        loopState = -1;
        if (laser != null) return;
        laser = Chirp("sb_laser", 0.11f, 1900f, 420f, 0.15f, 0.6f);
        cannon = Chirp("sb_cannon", 0.18f, 700f, 120f, 0.5f, 0.8f);
        ion = Chirp("sb_ion", 0.22f, 2600f, 1300f, 0.35f, 0.6f);
        missile = Noise("sb_missile", 0.6f, 0.35f, 0.25f);
        boom = Noise("sb_boom", 0.9f, 0.06f, 0.9f);
        bigBoom = Noise("sb_bigboom", 2.4f, 0.03f, 1f);
        hurtShield = Chirp("sb_hshield", 0.14f, 900f, 2200f, 0.2f, 0.5f);
        hurtHull = Noise("sb_hhull", 0.18f, 0.2f, 0.8f);
        hit = Chirp("sb_hit", 0.04f, 3200f, 3000f, 0f, 0.4f);
        lockBeep = Beeps("sb_lockbeep", 0.5f, 1200f, 0.07f);
        locked = Beeps("sb_locked", 0.5f, 1550f, 0.5f);
        warning = Beeps("sb_warning", 0.3f, 900f, 0.1f, 1400f);
        lance = Chirp("sb_lance", 1.4f, 180f, 60f, 0.6f, 1f);
        flare = Noise("sb_flare", 0.35f, 0.5f, 0.3f);
    }

    static AudioClip Chirp(string name, float len, float f0, float f1, float noise, float gain)
    {
        int rate = 44100, n = (int)(len * rate);
        var d = new float[n];
        float ph = 0f; uint seed = 1234u;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)n;
            float f = Mathf.Lerp(f0, f1, t);
            ph += f / rate * Mathf.PI * 2f;
            seed = seed * 1664525u + 1013904223u;
            float nz = ((seed >> 9) / 8388608f) * 2f - 1f;
            float env = Mathf.Min(1f, t * 40f) * Mathf.Pow(1f - t, 2f);
            d[i] = (Mathf.Sin(ph) * (1f - noise) + nz * noise) * env * gain;
        }
        var c = AudioClip.Create(name, n, 1, rate, false); c.SetData(d, 0); return c;
    }

    static AudioClip Noise(string name, float len, float bright, float gain)
    {
        int rate = 44100, n = (int)(len * rate);
        var d = new float[n];
        uint seed = 987u; float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)n;
            seed = seed * 1664525u + 1013904223u;
            float nz = ((seed >> 9) / 8388608f) * 2f - 1f;
            lp += (nz - lp) * Mathf.Lerp(bright, bright * 0.2f, t);
            float env = Mathf.Min(1f, t * 60f) * Mathf.Pow(1f - t, 1.6f);
            d[i] = lp * env * gain * 2.2f;
        }
        var c = AudioClip.Create(name, n, 1, rate, false); c.SetData(d, 0); return c;
    }

    static AudioClip Beeps(string name, float period, float f, float on, float f2 = 0f)
    {
        int rate = 44100, n = (int)(period * rate);
        var d = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float freq = f2 > 0f && t > period * 0.5f ? f2 : f;
            bool isOn = f2 > 0f ? true : t < on;
            d[i] = isOn ? Mathf.Sin(t * freq * Mathf.PI * 2f) * 0.5f : 0f;
        }
        var c = AudioClip.Create(name, n, 1, rate, false); c.SetData(d, 0); return c;
    }

    static void Play(AudioClip c, float vol, float pitch = 1f)
    {
        if (Mute || shots == null || c == null) return;
        shots.pitch = pitch;
        shots.PlayOneShot(c, vol);
    }

    public static void Shot(SbWeaponKind k)
    {
        if (Time.unscaledTime - lastShot < 0.03f) return;
        lastShot = Time.unscaledTime;
        switch (k)
        {
            case SbWeaponKind.Ion: Play(ion, 0.6f); break;
            case SbWeaponKind.Cannon: case SbWeaponKind.Battery: Play(cannon, 0.7f, Random.Range(0.9f, 1.1f)); break;
            case SbWeaponKind.Missile: case SbWeaponKind.Torpedo: Play(missile, 0.8f); break;
            default: Play(laser, 0.45f, Random.Range(0.95f, 1.08f)); break;
        }
    }

    public static void Boom(float size, float dist)
    {
        float v = Mathf.Clamp01(1.2f - dist / (1500f + size * 4000f)) * Mathf.Clamp(size, 0.3f, 1f);
        if (v < 0.05f) return;
        Play(size > 0.9f ? bigBoom : boom, v, Random.Range(0.85f, 1.1f));
    }

    public static void Hurt(bool shield) => Play(shield ? hurtShield : hurtHull, 0.5f);
    public static void HitMarker() => Play(hit, 0.35f);
    public static void Lance() => Play(lance, 1f);
    public static void Flare() => Play(flare, 0.6f);

    /// 0 silent, 1 locking, 2 locked, 3 incoming missile warning.
    public static void LockState(int s)
    {
        if (loop == null) return;
        if (Mute) s = 0;
        if (s == loopState) return;
        loopState = s;
        loop.Stop();
        loop.clip = s == 1 ? lockBeep : s == 2 ? locked : s == 3 ? warning : null;
        if (loop.clip != null) loop.Play();
    }
}

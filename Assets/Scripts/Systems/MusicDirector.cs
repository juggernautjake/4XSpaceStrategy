using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// THE MUSIC — a small procedural band that plays chill space songs, with a battle layer (2026-12-09)
//
// No audio files. Like AmbientDrone, everything is synthesised live in OnAudioFilterRead on one
// dedicated AudioSource, so there is no clip rendering, no clip memory and no main-thread work beyond
// a handful of field writes per frame. That was chosen over pre-rendering sections into AudioClips
// because (a) AudioClip.Create/SetData are main-thread calls, so pre-rendering minutes of stereo audio
// would either hitch or need a chunked streaming scheme, and (b) a live sequencer can follow battle
// intensity per sixteenth note, which a pre-rendered section cannot.
//
// ---- THREADS ------------------------------------------------------------------------------------
// MAIN thread (Update): decides WHICH song, WHEN (the silence gaps), how loud, and how intense the
//   fighting is. It talks to the audio thread only through the volatile fields below.
// AUDIO thread (OnAudioFilterRead): the sequencer, the voices and the effects. Rules there: no
//   allocation, no Unity API (Mathf is plain maths and is fine), no locks, its own random generator.
//   Every buffer it touches is allocated in Awake.
//
// ---- THE BAND (per sample, at most) ---------------------------------------------------------------
//   pad   — 2 banks x 4 chord voices x 2 detuned oscillators. Chords CROSSFADE between the banks
//           (slow attack in, long release out), so a chord change never bends or clicks.
//   bass  — sine + 2nd harmonic, pattern per song.
//   pulse — the battle ostinato: filtered saw on eighths/sixteenths, faded in with intensity.
//   arp   — plucked triangle over two octaves of the chord.
//   lead  — seeded melodic phrases from the scale (flute / e-piano / soft square per song).
//   bells — 3 FM "glass" voices, sparse.
//   drums — synth kick / noise snare / noise hat; a soft lo-fi beat in some songs, a driving one in
//           battle.
//   fx    — ping-pong delay + a 4-line feedback-delay-network reverb, then a soft clipper.
// Roughly 30 table-lookup oscillators per sample in the worst case: low single-digit % of one core.
//
// ---- SONG SHAPE ---------------------------------------------------------------------------------
// Each song gets a random section plan when it starts (intro, build, full, break, lift, outro...),
// so the same song never plays the same way twice. Layer levels glide toward the section's mix over
// several seconds ("vibe in and out"), phrases are regenerated every section, the intro fades in and
// the outro fades out. Between songs: 20-60s of silence. Order: shuffled bag, no immediate repeat.
//
// ---- BATTLE -------------------------------------------------------------------------------------
// `Intensity` 0..1 comes from CombatManager.InCombat over the unit list, weighted by
// SimpleAudio.Audibility (fights you are looking at count fully; your own fleets count from anywhere,
// a little; other people's fights off screen do not count). It rises in ~2s and falls over ~25s after
// the last shot. On the music it crossfades in the pulse bass, drums, a faster arp, a brighter
// filter, a slightly faster tempo and (above ~0.5) the song's darker battle progression. During a
// silence gap, a battle starts a battle-friendly song at once with a short fade.
//
// ---- ADDING A SONG ------------------------------------------------------------------------------
// Append a MusicSong to Songs below. Everything is data: key/mode, tempo, progression (scale
// degrees, 0-based), battle progression, palette and densities. Keep chords off the scale's
// diminished degree (e.g. degree 6 of Ionian, 3 of Lydian, 5 of Dorian) — it sounds wrong held
// under a pad for bars at a time.
//
// Dev Mode: Ctrl+Shift+N skips to the next song, Ctrl+Shift+J forces battle intensity on/off.
// ============================================================================================

/// One song's definition. Pure data — see the ADDING A SONG note in MusicDirector.
public sealed class MusicSong
{
    public string name;
    public string mood;
    public int root;              // MIDI note of the tonic (only its pitch class matters)
    public int[] scale;           // 7 semitone offsets
    public float bpm;
    public int[] prog;            // scale degrees, one chord per barsPerChord bars
    public int[] battleProg;      // the darker progression used while intensity is high
    public int barsPerChord = 1;
    public bool sevenths;         // 4th pad voice is the 7th (else the octave)
    public bool ninths;           // bells and arp get the 9th
    public int padWave;           // 0 soft saw, 1 hollow triangle, 2 glass (sine + octave)
    public float padBright = 1200f;   // pad low-pass cutoff, Hz
    public float padLevel = 1f;
    public int bassPattern;       // index into MusicDirector.BassPatterns
    public float bassLevel = 1f;
    public int arpPattern;        // 0 up, 1 down, 2 up-down, 3 random, 4 octave ping-pong
    public int arpRate = 2;       // sixteenths per arp note (1, 2 or 4)
    public float arpLevel = 1f;
    public int leadWave;          // 0 flute, 1 e-piano (FM), 2 soft square
    public float leadLevel = 1f;
    public float leadDensity = 0.5f;
    public float bellLevel = 1f;
    public float bellDensity = 0.5f;
    public float drumBase;        // 0 = no drums outside battle
    public float swing;           // 0..0.3 sixteenth swing
    public float reverb = 0.5f;   // 0..1: size and wet
    public float delayMix = 0.3f;
    public bool battleFriendly;   // eligible when a battle starts during silence
}

public class MusicDirector : MonoBehaviour
{
    public static MusicDirector Instance;

    // ============================================================================================
    // SONGS
    // ============================================================================================
    static readonly int[] Ionian     = { 0, 2, 4, 5, 7, 9, 11 };
    static readonly int[] Dorian     = { 0, 2, 3, 5, 7, 9, 10 };
    static readonly int[] Aeolian    = { 0, 2, 3, 5, 7, 8, 10 };
    static readonly int[] Lydian     = { 0, 2, 4, 6, 7, 9, 11 };
    static readonly int[] Mixolydian = { 0, 2, 4, 5, 7, 9, 10 };

    public static readonly MusicSong[] Songs =
    {
        new MusicSong {
            name = "Solar Drift", mood = "Warm, floating Lydian pads; a slow arp and a breathy flute.",
            root = 53, scale = Lydian, bpm = 74f, prog = new[] { 0, 1, 5, 4 }, battleProg = new[] { 5, 2, 1, 4 },
            barsPerChord = 2, sevenths = true, padWave = 0, padBright = 1500f, padLevel = 1f,
            bassPattern = 0, bassLevel = 0.9f, arpPattern = 0, arpRate = 2, arpLevel = 0.8f,
            leadWave = 0, leadLevel = 0.9f, leadDensity = 0.45f, bellLevel = 0.7f, bellDensity = 0.4f,
            drumBase = 0f, reverb = 0.7f, delayMix = 0.35f },

        new MusicSong {
            name = "Nebula Lounge", mood = "Lo-fi Dorian vamp: hollow keys, swung soft beat, e-piano licks.",
            root = 57, scale = Dorian, bpm = 80f, prog = new[] { 0, 3, 6, 4 }, battleProg = new[] { 0, 6, 3, 4 },
            barsPerChord = 1, sevenths = true, ninths = true, padWave = 1, padBright = 1000f, padLevel = 0.9f,
            bassPattern = 2, bassLevel = 1f, arpPattern = 3, arpRate = 4, arpLevel = 0.6f,
            leadWave = 1, leadLevel = 1f, leadDensity = 0.55f, bellLevel = 0.4f, bellDensity = 0.3f,
            drumBase = 0.45f, swing = 0.18f, reverb = 0.45f, delayMix = 0.3f },

        new MusicSong {
            name = "Cold Orbit", mood = "Dark, slow Aeolian; deep pad, sparse glass bells, long echoes.",
            root = 49, scale = Aeolian, bpm = 62f, prog = new[] { 0, 3, 5, 4 }, battleProg = new[] { 0, 5, 6, 0 },
            barsPerChord = 2, sevenths = true, padWave = 0, padBright = 800f, padLevel = 1.05f,
            bassPattern = 0, bassLevel = 1f, arpPattern = 2, arpRate = 4, arpLevel = 0.4f,
            leadWave = 0, leadLevel = 0.6f, leadDensity = 0.3f, bellLevel = 1f, bellDensity = 0.6f,
            drumBase = 0f, reverb = 0.85f, delayMix = 0.5f, battleFriendly = true },

        new MusicSong {
            name = "Starlit Highway", mood = "Synthwave drive: octave bass, sixteenth arp, a square lead.",
            root = 52, scale = Aeolian, bpm = 96f, prog = new[] { 0, 5, 2, 6 }, battleProg = new[] { 0, 6, 5, 4 },
            barsPerChord = 1, sevenths = false, padWave = 0, padBright = 1800f, padLevel = 0.85f,
            bassPattern = 3, bassLevel = 0.8f, arpPattern = 2, arpRate = 1, arpLevel = 0.75f,
            leadWave = 2, leadLevel = 0.8f, leadDensity = 0.5f, bellLevel = 0.3f, bellDensity = 0.25f,
            drumBase = 0.3f, reverb = 0.55f, delayMix = 0.4f, battleFriendly = true },

        new MusicSong {
            name = "Tidewater Moons", mood = "Gentle Mixolydian sway; root-fifth bass and a singing flute.",
            root = 55, scale = Mixolydian, bpm = 70f, prog = new[] { 0, 6, 3, 0 }, battleProg = new[] { 4, 3, 6, 4 },
            barsPerChord = 1, padWave = 1, padBright = 1300f, padLevel = 0.95f,
            bassPattern = 1, bassLevel = 0.9f, arpPattern = 1, arpRate = 2, arpLevel = 0.6f,
            leadWave = 0, leadLevel = 1.1f, leadDensity = 0.6f, bellLevel = 0.6f, bellDensity = 0.35f,
            drumBase = 0.15f, swing = 0.1f, reverb = 0.6f, delayMix = 0.35f },

        new MusicSong {
            name = "Aurora Glass", mood = "Very slow and open; glassy pad, add-9 shimmer, mostly bells.",
            root = 51, scale = Ionian, bpm = 58f, prog = new[] { 0, 4, 5, 3 }, battleProg = new[] { 5, 3, 4, 5 },
            barsPerChord = 2, ninths = true, padWave = 2, padBright = 2200f, padLevel = 1f,
            bassPattern = 0, bassLevel = 0.7f, arpPattern = 3, arpRate = 4, arpLevel = 0.5f,
            leadWave = 0, leadLevel = 0.5f, leadDensity = 0.25f, bellLevel = 1.2f, bellDensity = 0.9f,
            drumBase = 0f, reverb = 0.9f, delayMix = 0.45f },

        new MusicSong {
            name = "Deep Field", mood = "Dorian groove; walking bass, octave arp, e-piano, light beat.",
            root = 59, scale = Dorian, bpm = 86f, prog = new[] { 0, 3, 0, 6 }, battleProg = new[] { 0, 2, 6, 0 },
            barsPerChord = 1, sevenths = true, padWave = 0, padBright = 1100f, padLevel = 0.9f,
            bassPattern = 4, bassLevel = 0.9f, arpPattern = 4, arpRate = 2, arpLevel = 0.75f,
            leadWave = 1, leadLevel = 0.9f, leadDensity = 0.45f, bellLevel = 0.5f, bellDensity = 0.3f,
            drumBase = 0.35f, swing = 0.08f, reverb = 0.5f, delayMix = 0.35f, battleFriendly = true },
    };

    /// Bass patterns: 16 sixteenth steps. -1 rest, 0 root, 1 fifth, 2 octave, 3 third.
    public static readonly int[][] BassPatterns =
    {
        new[] { 0,-1,-1,-1, -1,-1,-1,-1, -1,-1,-1,-1, -1,-1,-1,-1 },   // 0 whole notes
        new[] { 0,-1,-1,-1, -1,-1,-1,-1,  1,-1,-1,-1, -1,-1,-1,-1 },   // 1 root-fifth halves
        new[] { 0,-1,-1,-1, -1,-1, 0,-1, -1,-1, 1,-1, -1,-1, 2,-1 },   // 2 lo-fi syncopation
        new[] { 0,-1, 2,-1,  0,-1, 2,-1,  0,-1, 2,-1,  0,-1, 2,-1 },   // 3 octave eighths
        new[] { 0,-1,-1,-1,  3,-1,-1,-1,  1,-1,-1,-1,  2,-1,-1,-1 },   // 4 walking quarters
    };
    static readonly float[] BassGate = { 14f, 7f, 3f, 1.5f, 3.4f };   // sustain length, in sixteenths

    // ============================================================================================
    // SETTINGS (persisted)
    // ============================================================================================
    const string VolKey = "audio.musicVolume", MuteKey = "audio.musicMuted";
    static bool prefsLoaded;
    static float volume = 0.5f;
    static bool muted;

    public static float Volume { get { LoadPrefs(); return volume; } }
    public static bool Muted { get { LoadPrefs(); return muted; } }

    static void LoadPrefs()
    {
        if (prefsLoaded) return;
        prefsLoaded = true;
        try
        {
            volume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolKey, 0.5f));
            muted = PlayerPrefs.GetInt(MuteKey, 0) != 0;
        }
        catch { }
    }

    public static void SetVolume(float v)
    {
        LoadPrefs();
        volume = Mathf.Clamp01(v);
        try { PlayerPrefs.SetFloat(VolKey, volume); } catch { }
    }

    public static void SetMuted(bool m)
    {
        LoadPrefs();
        muted = m;
        try { PlayerPrefs.SetInt(MuteKey, m ? 1 : 0); PlayerPrefs.Save(); } catch { }
    }

    // ============================================================================================
    // MAIN-THREAD STATE
    // ============================================================================================
    enum Phase { Starting, Playing, Gap }
    Phase phase = Phase.Starting;
    float phaseTimer;
    int lastSong = -1;
    readonly List<int> bag = new List<int>();
    bool shortGapNext;

    /// What is playing now, for the Settings window. Constant strings, so reading it never allocates.
    public static string NowPlaying
    {
        get
        {
            var d = Instance;
            if (d == null) return "-";
            if (d.phase != Phase.Playing || d.lastSong < 0) return "(silence between tracks)";
            return Songs[d.lastSong].name;
        }
    }

    /// Battle intensity 0..1 as the music hears it (main-thread smoothed).
    public static float Intensity => Instance != null ? Instance.intensityMain : 0f;

    float intensityMain, intensityHold, scanTimer, rawBattle;
    bool forceBattle;

    const float BaseGain = 0.55f;   // the whole band, before the Music slider

    // ---- main -> audio ----
    volatile float outTarget;
    volatile float intensityTarget;
    volatile int reqSong, reqSeed;
    volatile bool reqFast;
    volatile int reqSerial;
    volatile int stopSerial = -1;
    // ---- audio -> main ----
    volatile int finishedSerial;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("MusicDirector");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<MusicDirector>();
    }

    /// Fade out the current song and start another after a short pause (or start one now, in silence).
    public static void Skip()
    {
        var d = Instance;
        if (d == null) return;
        if (d.phase == Phase.Playing)
        {
            d.stopSerial = d.reqSerial;
            d.shortGapNext = true;
        }
        else d.phaseTimer = 0f;
    }

    /// Dev: pin battle intensity at full, or release it.
    public static void ToggleForceBattle()
    {
        if (Instance != null) Instance.forceBattle = !Instance.forceBattle;
    }

    public static bool ForcingBattle => Instance != null && Instance.forceBattle;

    void Awake()
    {
        Instance = this;
        LoadPrefs();
        sr = AudioSettings.outputSampleRate;
        if (sr < 8000f) sr = 48000f;
        BuildTables();
        AllocateDsp();

        var src = gameObject.AddComponent<AudioSource>();
        src.playOnAwake = true;
        src.loop = true;
        src.spatialBlend = 0f;
        src.volume = 1f;
        src.priority = 0;   // never culled by the voice limit
        // A stereo clip of silence: OnAudioFilterRead only runs on a source that is actually playing.
        src.clip = AudioClip.Create("musicCarrier", 1024, 2, (int)sr, false);
        src.Play();

        rng = (uint)Random.Range(1, int.MaxValue);
        ready = true;

        // Let the game settle before the first song.
        phase = Phase.Starting;
        phaseTimer = Random.Range(6f, 12f);
    }

    void OnApplicationQuit() { try { PlayerPrefs.Save(); } catch { } }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;

        DevKeys();
        TickIntensity(dt);

        // ---- how loud ----
        float g = BaseGain * volume;
        if (muted) g = 0f;
        var sa = SimpleAudio.Instance;
        if (sa != null && sa.Muted) g = 0f;      // master mute (AudioListener.volume is 0 too; this also saves the CPU)
        if (LoadingFiesta.Active) g = 0f;        // the fiesta brings its own band
        if (TimeControl.IsPaused) g *= 0.7f;     // a gentle duck while paused
        outTarget = g;

        // ---- what plays when ----
        switch (phase)
        {
            case Phase.Starting:
                phaseTimer -= dt;
                if (phaseTimer <= 0f || intensityMain > 0.3f) StartNext(intensityMain > 0.3f);
                break;
            case Phase.Playing:
                if (finishedSerial == reqSerial)
                {
                    phase = Phase.Gap;
                    phaseTimer = shortGapNext ? Random.Range(1.5f, 3f) : Random.Range(20f, 60f);
                    shortGapNext = false;
                }
                break;
            case Phase.Gap:
                phaseTimer -= dt;
                if (phaseTimer <= 0f || intensityMain > 0.3f) StartNext(intensityMain > 0.3f);
                break;
        }
    }

    void StartNext(bool battle)
    {
        int next = battle ? PickBattleSong() : PickFromBag();
        lastSong = next;
        reqSong = next;
        reqSeed = Random.Range(1, int.MaxValue);
        reqFast = battle;
        reqSerial = reqSerial + 1;   // last: the audio thread acts on the serial
        phase = Phase.Playing;
    }

    int PickFromBag()
    {
        if (bag.Count == 0)
        {
            for (int i = 0; i < Songs.Length; i++) bag.Add(i);
            for (int i = bag.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                int t = bag[i]; bag[i] = bag[j]; bag[j] = t;
            }
            // No immediate repeat across a reshuffle.
            if (bag.Count > 1 && bag[0] == lastSong) { int t0 = bag[0]; bag[0] = bag[1]; bag[1] = t0; }
        }
        int pick = bag[0];
        bag.RemoveAt(0);
        return pick;
    }

    int PickBattleSong()
    {
        int count = 0;
        for (int i = 0; i < Songs.Length; i++) if (Songs[i].battleFriendly && i != lastSong) count++;
        if (count == 0) return PickFromBag();
        int k = Random.Range(0, count);
        for (int i = 0; i < Songs.Length; i++)
        {
            if (!Songs[i].battleFriendly || i == lastSong) continue;
            if (k == 0) { bag.Remove(i); return i; }
            k--;
        }
        return PickFromBag();
    }

    // ---- Battle intensity ----
    void TickIntensity(float dt)
    {
        scanTimer -= dt;
        if (scanTimer <= 0f)
        {
            scanTimer = 0.25f;
            rawBattle = forceBattle ? 1f : ScanCombat();
        }

        if (rawBattle > 0.02f) intensityHold = 5f;
        else intensityHold -= dt;

        if (rawBattle > intensityMain)
            intensityMain = Mathf.MoveTowards(intensityMain, rawBattle, dt * 0.5f);      // ~2s to full
        else if (intensityHold <= 0f || rawBattle < intensityMain - 0.3f)
            intensityMain = Mathf.MoveTowards(intensityMain, rawBattle, dt * 0.04f);     // ~25s to settle
        intensityTarget = intensityMain;
    }

    /// How much fighting the player can hear/see right now, 0..1. Every 0.25s, never allocates.
    static float ScanCombat()
    {
        var um = UnitManager.Instance;
        if (um == null) return 0f;
        var units = um.Units;
        if (units == null) return 0f;
        var player = FactionManager.Player;

        float sum = 0f;
        bool playerFighting = false;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u == null || u.IsDestroyed || !CombatManager.InCombat(u)) continue;
            float w = SimpleAudio.Audibility(CombatManager.PosOf(u));
            if (u.owner == player) { playerFighting = true; w = Mathf.Max(w, 0.5f); }
            sum += w;
            if (sum >= 6f) break;
        }
        float k = Mathf.Clamp01(sum / 5f);
        if (playerFighting) k = Mathf.Max(k, 0.55f);   // your own ships are fighting: it matters wherever you look
        return k;
    }

    void DevKeys()
    {
        if (!GameMode.DevMode) return;
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (!ctrl || !shift || UIFactory.IsTypingInField()) return;
        if (Input.GetKeyDown(KeyCode.N))
        {
            Skip();
            DevNotify("Music: next track", "Fading out the current song.");
        }
        if (Input.GetKeyDown(KeyCode.J))
        {
            ToggleForceBattle();
            DevNotify("Music: battle intensity", forceBattle ? "Forced ON (Ctrl+Shift+J to release)." : "Released — follows combat again.");
        }
    }

    static void DevNotify(string title, string body)
    {
        var n = NotificationManager.Instance;
        if (n != null) n.Push(title, body, null, NotifKind.Info);
    }

    // ============================================================================================
    // AUDIO THREAD — everything below runs inside OnAudioFilterRead. No allocation, no Unity API.
    // ============================================================================================
    float sr = 48000f;
    volatile bool ready;
    uint rng = 12345u;

    const int TableSize = 4096;
    static float[] sineTab;
    static float[] midiHz;

    static void BuildTables()
    {
        if (sineTab != null) return;
        var tab = new float[TableSize + 1];
        for (int i = 0; i <= TableSize; i++) tab[i] = Mathf.Sin(i * 2f * Mathf.PI / TableSize);
        var hz = new float[128];
        for (int i = 0; i < 128; i++) hz[i] = 440f * Mathf.Pow(2f, (i - 69) / 12f);
        midiHz = hz;
        sineTab = tab;
    }

    static float Sin01(float p)
    {
        // p in [0,1)
        float x = p * TableSize;
        int i = (int)x;
        if (i < 0) i = 0; else if (i >= TableSize) i = TableSize - 1;
        float f = x - i;
        return sineTab[i] + (sineTab[i + 1] - sineTab[i]) * f;
    }

    static float Wrap(float p) { return p - Mathf.Floor(p); }

    static float Blep(float t, float dt)
    {
        if (t < dt) { t /= dt; return t + t - t * t - 1f; }
        if (t > 1f - dt) { t = (t - 1f) / dt; return t * t + t + t + 1f; }
        return 0f;
    }

    static float Saw(float p, float dt) { return 2f * p - 1f - Blep(p, dt); }

    static float Tri(float p) { return 4f * Mathf.Abs(p - 0.5f) - 1f; }

    static float Square(float p, float dt)
    {
        float s = p < 0.5f ? 1f : -1f;
        s += Blep(p, dt);
        s -= Blep(Wrap(p + 0.5f), dt);
        return s;
    }

    static float SoftClip(float x)
    {
        if (x > 3f) return 1f;
        if (x < -3f) return -1f;
        float x2 = x * x;
        return x * (27f + x2) / (27f + 9f * x2);
    }

    static float Hz(int midi) { return midiHz[midi < 0 ? 0 : (midi > 127 ? 127 : midi)]; }

    uint NextU() { uint x = rng; x ^= x << 13; x ^= x >> 17; x ^= x << 5; rng = x; return x; }
    float Rand() { return (NextU() >> 8) * (1f / 16777216f); }
    int RandInt(int n) { return n <= 1 ? 0 : (int)(Rand() * n) % n; }
    float Noise() { return Rand() * 2f - 1f; }

    static float Smooth(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / (b - a));
        return t * t * (3f - 2f * t);
    }

    // ---- Envelope: linear attack, exponential decay/release. Retriggering starts from the current
    // level, never from zero, so a re-struck note can't click. ----
    sealed class Env
    {
        public float level;
        int stage;          // 0 idle, 1 attack, 2 decay, 3 sustain, 4 release
        float aInc = 1f, dCoef, sus = 1f, rCoef;

        public void Set(float a, float d, float s, float r, float rate)
        {
            aInc = 1f / Mathf.Max(1f, a * rate);
            dCoef = Mathf.Exp(-1f / Mathf.Max(1f, d * rate));
            sus = s;
            rCoef = Mathf.Exp(-1f / Mathf.Max(1f, r * rate));
        }

        public bool Active => stage != 0;
        public void On() { stage = 1; }
        public void Off() { if (stage != 0) stage = 4; }

        public float Next()
        {
            switch (stage)
            {
                case 1:
                    level += aInc;
                    if (level >= 1f) { level = 1f; stage = 2; }
                    break;
                case 2:
                    level = sus + (level - sus) * dCoef;
                    if (level - sus < 0.0005f) { level = sus; stage = sus <= 0.0001f ? 0 : 3; }
                    break;
                case 4:
                    level *= rCoef;
                    if (level < 0.00002f) { level = 0f; stage = 0; }
                    break;
            }
            return level;
        }
    }

    // ---- A monophonic voice: pitch, phases, an envelope, a gate timer and filter state. ----
    sealed class Voice
    {
        public float freq, target, glide = 1f;
        public float p1, p2;
        public readonly Env env = new Env();
        public int gate;
        public float lp1, lp2, mod, pan = 0.5f;

        public void Trigger(float hz, int gateSamples)
        {
            target = hz;
            if (glide >= 1f || env.level < 0.002f) freq = hz;
            gate = gateSamples;
            mod = 1f;
            env.On();
        }

        public float Tick()
        {
            if (gate > 0) { gate--; if (gate == 0) env.Off(); }
            freq += (target - freq) * glide;
            return env.Next();
        }
    }

    // ---- song state ----
    MusicSong song;
    int curSerial;
    bool playing, stopping, fastStart;
    float songGain, songGainTarget, songGainRate;
    float stepLeft, baseStepSamples;
    int stepInBar, barInSection, barInSong, secIdx, secCount;
    readonly int[] secType = new int[16];
    readonly int[] secBars = new int[16];
    const int SecIntro = 0, SecBuild = 1, SecFull = 2, SecBreak = 3, SecLift = 4, SecOutro = 5;
    // pad, bass, arp, lead, bell, drums
    static readonly float[,] SecMix =
    {
        { 0.8f, 0.0f,  0.3f, 0.0f, 0.6f, 0.0f },   // intro
        { 1.0f, 0.8f,  0.6f, 0.35f, 0.5f, 0.5f },  // build
        { 1.0f, 1.0f,  1.0f, 1.0f, 0.6f, 1.0f },   // full
        { 0.9f, 0.25f, 0.2f, 0.7f, 1.0f, 0.0f },   // break
        { 1.0f, 1.0f,  1.0f, 0.8f, 1.0f, 1.0f },   // lift
        { 0.9f, 0.4f,  0.3f, 0.0f, 0.7f, 0.0f },   // outro
    };
    readonly float[] lvl = new float[7];      // current: pad bass arp lead bell drum pulse
    readonly float[] lvlTgt = new float[7];
    float layerCoef;

    int tonic, padLo, bassLo, chordDeg = int.MinValue;
    bool battleBar;
    float intensity;
    float tempoJitter = 1f;

    // pad: 2 banks x 4 voices x 2 oscillators
    readonly float[] padF = new float[8];
    readonly float[] padP = new float[16];
    readonly Env[] padEnv = { new Env(), new Env() };
    int padBank;
    float padLpL1, padLpL2, padLpR1, padLpR2;
    float lfoA, lfoB, lfoC;

    Voice bass, pulse, arp, lead;
    readonly Voice[] bells = new Voice[3];
    int bellNext;

    readonly int[] arpNotes = new int[8];
    int arpPos, arpDir = 1, arpCount;
    readonly int[] bellNotes = new int[5];

    // melody: two 2-bar phrases of sixteenths, as scale degrees above the melody tonic
    const int Rest = -1000;
    readonly int[] phraseA = new int[32], lenA = new int[32];
    readonly int[] phraseB = new int[32], lenB = new int[32];
    int melTonic;

    // drums
    float kickAmp, kickPitch, kickPhase, kickDecay, kickPitchDecay;
    float snAmp, snTone, snPhase, snDecay, snToneDecay, snLp1, snLp2;
    float hatAmp, hatDecay, hatLp;

    // fx
    float[] delL, delR;
    int delPos, delLen;
    float delFbLpL, delFbLpR;
    float[][] revLines;
    readonly int[] revPos = new int[4];
    readonly float[] revDamp = new float[4];
    float[] ap1, ap2;
    int ap1Pos, ap2Pos;
    float revG, revWet;

    float outGain;
    int silentSamples;

    void AllocateDsp()
    {
        bass = new Voice(); pulse = new Voice(); arp = new Voice(); lead = new Voice();
        for (int i = 0; i < bells.Length; i++) bells[i] = new Voice();

        bass.env.Set(0.01f, 0.35f, 0.7f, 0.25f, sr);
        pulse.env.Set(0.004f, 0.12f, 0.35f, 0.07f, sr);
        arp.env.Set(0.004f, 0.28f, 0f, 0.2f, sr);
        lead.env.Set(0.06f, 0.5f, 0.6f, 0.35f, sr);
        for (int i = 0; i < bells.Length; i++) bells[i].env.Set(0.002f, 2.4f, 0f, 1.2f, sr);
        padEnv[0].Set(0.9f, 1f, 1f, 1.4f, sr);
        padEnv[1].Set(0.9f, 1f, 1f, 1.4f, sr);

        int dmax = (int)(sr * 2f) + 2;
        delL = new float[dmax];
        delR = new float[dmax];
        delLen = (int)(sr * 0.5f);

        float k = sr / 44100f;
        int[] lens = { 2203, 2647, 3001, 3469 };
        revLines = new float[4][];
        for (int i = 0; i < 4; i++) revLines[i] = new float[Mathf.Max(16, (int)(lens[i] * k * 1.25f))];
        ap1 = new float[Mathf.Max(8, (int)(347 * k))];
        ap2 = new float[Mathf.Max(8, (int)(113 * k))];

        layerCoef = 1f - Mathf.Exp(-1f / (sr * 2.5f));
        kickDecay = Mathf.Exp(-1f / (sr * 0.16f));
        kickPitchDecay = Mathf.Exp(-1f / (sr * 0.03f));
        snDecay = Mathf.Exp(-1f / (sr * 0.09f));
        snToneDecay = Mathf.Exp(-1f / (sr * 0.05f));
        hatDecay = Mathf.Exp(-1f / (sr * 0.03f));
        revG = 0.86f; revWet = 0.4f;
    }

    // Called on the audio thread when a new serial arrives. Everything here writes preallocated state.
    void BeginSong(int index, int seed, bool fast)
    {
        if (index < 0 || index >= Songs.Length) index = 0;
        song = Songs[index];
        rng = (uint)(seed == 0 ? 1 : seed);
        fastStart = fast;

        tonic = song.root;
        padLo = 50 + (((song.root - 50) % 12) + 12) % 12;
        bassLo = 33 + (((song.root - 33) % 12) + 12) % 12;
        melTonic = padLo + 12;

        tempoJitter = 0.97f + Rand() * 0.06f;
        baseStepSamples = sr * 60f / (song.bpm * tempoJitter * 4f);

        // Delay: a dotted eighth, fixed for the whole song (moving it would bend the echoes).
        delLen = Mathf.Clamp((int)(baseStepSamples * 3f), 64, delL.Length - 2);
        revG = Mathf.Lerp(0.82f, 0.915f, song.reverb);
        revWet = Mathf.Lerp(0.25f, 0.6f, song.reverb);

        // Lead character.
        switch (song.leadWave)
        {
            case 1: lead.env.Set(0.005f, 0.9f, 0.25f, 0.4f, sr); lead.glide = 1f; break;
            case 2: lead.env.Set(0.02f, 0.4f, 0.55f, 0.3f, sr); lead.glide = 1f - Mathf.Exp(-1f / (sr * 0.03f)); break;
            default: lead.env.Set(0.08f, 0.6f, 0.65f, 0.45f, sr); lead.glide = 1f - Mathf.Exp(-1f / (sr * 0.05f)); break;
        }

        PlanSections();
        secIdx = 0; barInSection = 0; barInSong = 0; stepInBar = 0;
        stepLeft = 0f;
        chordDeg = int.MinValue;
        arpPos = 0; arpDir = 1; arpCount = 0;
        battleBar = false;

        playing = true;
        stopping = false;
        songGain = 0f;
        songGainTarget = 1f;
        songGainRate = 1f / (sr * (fast ? 2.5f : 9f));
        GeneratePhrases();
    }

    void PlanSections()
    {
        int n = 0;
        if (!fastStart) { secType[n] = SecIntro; secBars[n] = Rand() < 0.5f ? 4 : 8; n++; }
        secType[n] = SecBuild; secBars[n] = fastStart ? 4 : 8; n++;
        secType[n] = SecFull; secBars[n] = Rand() < 0.5f ? 8 : 16; n++;
        secType[n] = SecBreak; secBars[n] = 8; n++;
        secType[n] = Rand() < 0.5f ? SecLift : SecFull; secBars[n] = Rand() < 0.5f ? 8 : 16; n++;
        if (Rand() < 0.65f)
        {
            secType[n] = SecBreak; secBars[n] = Rand() < 0.5f ? 4 : 8; n++;
            secType[n] = SecFull; secBars[n] = 8; n++;
        }
        if (Rand() < 0.4f) { secType[n] = SecLift; secBars[n] = 8; n++; }
        secType[n] = SecOutro; secBars[n] = 8; n++;
        secCount = n;
    }

    // Two seeded 2-bar phrases. A random walk in the scale with a rhythm vocabulary; strong beats are
    // pulled onto chord tones at play time, so they always fit whatever chord is under them.
    void GeneratePhrases()
    {
        MakePhrase(phraseA, lenA);
        MakePhrase(phraseB, lenB);
    }

    void MakePhrase(int[] notes, int[] lens)
    {
        for (int i = 0; i < 32; i++) { notes[i] = Rest; lens[i] = 0; }
        float dens = song != null ? song.leadDensity : 0.5f;
        int d = 2 + RandInt(5);
        int st = 0;
        while (st < 32)
        {
            if (Rand() > dens) { st += 4 - (st % 4); continue; }   // rest to the next beat

            float r = Rand();
            int len = r < 0.32f ? 4 : r < 0.58f ? 2 : r < 0.78f ? 8 : r < 0.9f ? 6 : 3;
            if (len > 32 - st) len = 32 - st;

            float m = Rand();
            int move = m < 0.24f ? -1 : m < 0.48f ? 1 : m < 0.6f ? -2 : m < 0.72f ? 2 : m < 0.8f ? 0 : m < 0.9f ? 3 : -3;
            d += move;
            if (d < -2) d = -2 + (-2 - d);
            if (d > 10) d = 10 - (d - 10);

            notes[st] = d;
            lens[st] = len;
            st += len;
        }
    }

    int NoteOfDegree(int deg)
    {
        int oct = deg >= 0 ? deg / 7 : -((6 - deg) / 7);
        int idx = deg - oct * 7;
        return tonic + 12 * oct + song.scale[idx];
    }

    static int Fold(int n, int lo)
    {
        while (n < lo) n += 12;
        while (n >= lo + 12) n -= 12;
        return n;
    }

    int MelNote(int deg)
    {
        int oct = deg >= 0 ? deg / 7 : -((6 - deg) / 7);
        int idx = deg - oct * 7;
        return Fold(tonic, melTonic) + 12 * oct + song.scale[idx];
    }

    void SetChord(int deg)
    {
        chordDeg = deg;
        int top = song.sevenths ? deg + 6 : deg + 7;

        // New chord on the other pad bank; the old one releases underneath it.
        int nb = 1 - padBank;
        padEnv[padBank].Off();
        padBank = nb;
        padF[nb * 4 + 0] = Hz(Fold(NoteOfDegree(deg), padLo));
        padF[nb * 4 + 1] = Hz(Fold(NoteOfDegree(deg + 2), padLo));
        padF[nb * 4 + 2] = Hz(Fold(NoteOfDegree(deg + 4), padLo));
        padF[nb * 4 + 3] = Hz(Fold(NoteOfDegree(top), padLo) + (song.sevenths ? 0 : 12));
        padEnv[nb].On();

        // Arp: four chord tones over two octaves, sorted.
        int t0 = Fold(NoteOfDegree(deg), padLo + 12);
        int t1 = Fold(NoteOfDegree(deg + 2), padLo + 12);
        int t2 = Fold(NoteOfDegree(deg + 4), padLo + 12);
        int t3 = Fold(NoteOfDegree(song.ninths ? deg + 8 : top), padLo + 12);
        arpNotes[0] = t0; arpNotes[1] = t1; arpNotes[2] = t2; arpNotes[3] = t3;
        for (int i = 1; i < 4; i++)
        {
            int v = arpNotes[i], j = i - 1;
            while (j >= 0 && arpNotes[j] > v) { arpNotes[j + 1] = arpNotes[j]; j--; }
            arpNotes[j + 1] = v;
        }
        for (int i = 0; i < 4; i++) arpNotes[i + 4] = arpNotes[i] + 12;

        bellNotes[0] = Fold(NoteOfDegree(deg), padLo + 24);
        bellNotes[1] = Fold(NoteOfDegree(deg + 2), padLo + 24);
        bellNotes[2] = Fold(NoteOfDegree(deg + 4), padLo + 24);
        bellNotes[3] = Fold(NoteOfDegree(deg + 8), padLo + 24);
        bellNotes[4] = Fold(NoteOfDegree(deg), padLo + 24) + 12;
    }

    float StepLen(int stepIndex)
    {
        float tempo = 1f + 0.07f * intensity;
        float sw = song.swing * (1f - intensity);
        float k = (stepIndex & 1) == 0 ? 1f + sw : 1f - sw;
        return baseStepSamples * k / tempo;
    }

    // One sixteenth note. Returns false if the song just ended.
    bool Step()
    {
        if (stepInBar == 0 && !BarStart()) return false;
        int s = stepInBar;
        float I = intensity;
        int stepSamples = (int)baseStepSamples;

        // Outro fade follows the position in the outro.
        if (secType[secIdx] == SecOutro && !stopping)
        {
            float total = secBars[secIdx] * 16f;
            float done = barInSection * 16f + s;
            songGainTarget = Mathf.Clamp01(1f - done / total);
            songGainRate = 1f / (sr * 3f);
        }

        // ---- bass ----
        int code = BassPatterns[song.bassPattern][s];
        if (code >= 0 && lvl[1] > 0.01f)
        {
            int deg = code == 1 ? chordDeg + 4 : code == 3 ? chordDeg + 2 : chordDeg;
            int note = Fold(NoteOfDegree(deg), bassLo) + (code == 2 ? 12 : 0);
            bass.Trigger(Hz(note), (int)(BassGate[song.bassPattern] * stepSamples));
        }

        // ---- battle pulse ----
        if (lvl[6] > 0.01f || lvlTgt[6] > 0.01f)
        {
            bool sixteenths = I > 0.8f;
            if (sixteenths || (s & 1) == 0)
            {
                int note = Fold(NoteOfDegree(chordDeg), bassLo) + ((s & 3) == 2 ? 12 : 0);
                pulse.Trigger(Hz(note), (int)(stepSamples * 1.1f));
                pulse.mod = (s & 3) == 0 ? 1f : 0.6f;
            }
        }

        // ---- arp ----
        int rate = song.arpRate;
        if (battleBar && rate > 1) rate /= 2;
        if (rate < 1) rate = 1;
        if (s % rate == 0 && lvl[2] > 0.01f && (battleBar || Rand() > 0.12f))
        {
            int idx;
            switch (song.arpPattern)
            {
                case 1: arpPos = (arpPos + 7) % 8; idx = arpPos; break;
                case 2:
                    arpPos += arpDir;
                    if (arpPos >= 7) { arpPos = 7; arpDir = -1; }
                    else if (arpPos <= 0) { arpPos = 0; arpDir = 1; }
                    idx = arpPos; break;
                case 3: idx = RandInt(8); break;
                case 4: arpCount++; idx = ((arpCount >> 1) & 3) + ((arpCount & 1) * 4); break;
                default: arpPos = (arpPos + 1) % 8; idx = arpPos; break;
            }
            arp.Trigger(Hz(arpNotes[idx]), (int)(rate * stepSamples * 0.6f));
            arp.pan = 0.5f + 0.35f * Sin01(Wrap(lfoB * 3f));
        }

        // ---- lead ----
        if (lvlTgt[3] > 0.02f || lvl[3] > 0.02f)
        {
            int which = (barInSection >> 1) & 3;
            int[] ph = which == 2 ? phraseB : phraseA;
            int[] ln = which == 2 ? lenB : lenA;
            int pi = ((barInSection & 1) * 16) + s;
            int deg = ph[pi];
            if (deg != Rest)
            {
                if ((which == 1 || which == 3) && Rand() < 0.2f) deg += Rand() < 0.5f ? -1 : 1;
                if ((s & 7) == 0)
                {
                    int rel = (((deg - chordDeg) % 7) + 7) % 7;
                    if (rel == 1 || rel == 3 || rel == 5) deg -= 1;
                    else if (rel == 6 && !song.sevenths) deg += 1;
                }
                lead.Trigger(Hz(MelNote(deg)), (int)(ln[pi] * stepSamples * 0.92f));
            }
        }

        // ---- bells ----
        if ((s & 1) == 0 && lvl[4] > 0.02f)
        {
            float p = song.bellDensity * 0.07f * lvlTgt[4] * (1f - 0.5f * I);
            if (Rand() < p)
            {
                var b = bells[bellNext];
                bellNext = (bellNext + 1) % bells.Length;
                b.pan = 0.2f + Rand() * 0.6f;
                b.Trigger(Hz(bellNotes[RandInt(song.ninths ? 5 : 4)]), (int)(stepSamples * 2));
            }
        }

        // ---- drums ----
        if (lvl[5] > 0.01f || lvlTgt[5] > 0.01f)
        {
            bool kick, snare, hat;
            float hatVel;
            if (battleBar)
            {
                kick = I > 0.75f ? (s & 3) == 0 || s == 14 : s == 0 || s == 8 || s == 10;
                snare = s == 4 || s == 12 || (I > 0.7f && barInSection % 4 == 3 && s >= 13);
                hat = true;
                hatVel = (s & 1) == 0 ? 1f : 0.55f;
            }
            else
            {
                kick = s == 0 || s == 10 || (s == 8 && Rand() < 0.3f);
                snare = s == 4 || s == 12;
                hat = (s & 1) == 0;
                hatVel = (s & 3) == 0 ? 0.8f : 0.55f;
            }
            if (kick) { kickAmp = 1f; kickPitch = 1f; kickPhase = 0f; }
            if (snare) { snAmp = battleBar ? 0.9f : 0.45f; snTone = snAmp; }
            if (hat) hatAmp = hatVel * (0.8f + 0.2f * Rand());
        }

        stepInBar++;
        if (stepInBar >= 16) { stepInBar = 0; barInSection++; barInSong++; }
        return true;
    }

    bool BarStart()
    {
        if (barInSection >= secBars[secIdx])
        {
            secIdx++;
            barInSection = 0;
            if (secIdx >= secCount) { EndSong(); return false; }

            // A battle is still going as the song reaches its outro: keep playing instead.
            if (secType[secIdx] == SecOutro && intensity > 0.3f && !stopping)
            {
                secIdx--;
                secType[secIdx] = SecFull;
                secBars[secIdx] = 8;
            }
            GeneratePhrases();
        }

        // Battle latch, with hysteresis so it doesn't flap at the threshold.
        if (!battleBar && intensity > 0.5f) battleBar = true;
        else if (battleBar && intensity < 0.3f) battleBar = false;

        // Section mix + battle overlay.
        int t = secType[secIdx];
        float I = intensity;
        float bt = Smooth(0.2f, 0.65f, I);
        lvlTgt[0] = SecMix[t, 0] * song.padLevel;
        lvlTgt[1] = Mathf.Max(SecMix[t, 1] * song.bassLevel, 0.7f * bt);
        lvlTgt[2] = Mathf.Max(SecMix[t, 2] * song.arpLevel, 0.75f * bt);
        lvlTgt[3] = SecMix[t, 3] * song.leadLevel * (1f - 0.5f * Smooth(0.5f, 1f, I));
        lvlTgt[4] = SecMix[t, 4] * song.bellLevel * (1f - 0.4f * bt);
        lvlTgt[5] = Mathf.Max(SecMix[t, 5] * song.drumBase, Smooth(0.15f, 0.6f, I));
        lvlTgt[6] = Smooth(0.25f, 0.7f, I);

        // Chord.
        int[] prog = battleBar && song.battleProg != null && song.battleProg.Length > 0 ? song.battleProg : song.prog;
        int ci = (barInSong / Mathf.Max(1, song.barsPerChord)) % prog.Length;
        if (prog[ci] != chordDeg) SetChord(prog[ci]);
        return true;
    }

    void EndSong()
    {
        playing = false;
        stopping = false;
        songGain = 0f;
        finishedSerial = curSerial;
        padEnv[0].Off(); padEnv[1].Off();
        bass.env.Off(); pulse.env.Off(); arp.env.Off(); lead.env.Off();
    }

    void OnAudioFilterRead(float[] data, int channels)
    {
        if (!ready || channels < 1) return;

        float target = outTarget;
        if (target <= 0f && outGain < 0.00001f) { outGain = 0f; return; }   // muted: no work at all

        int rs = reqSerial;
        if (rs != curSerial)
        {
            curSerial = rs;
            BeginSong(reqSong, reqSeed, reqFast);
        }
        if (playing && !stopping && stopSerial == curSerial)
        {
            stopping = true;
            songGainTarget = 0f;
            songGainRate = 1f / (sr * 3f);
        }

        // Idle and the tails have died: nothing to do.
        if (!playing && silentSamples > (int)(sr * 10f)) { outGain = target; return; }

        int frames = data.Length / channels;
        float invSr = 1f / sr;
        float intenTgt = intensityTarget;
        float intenCoef = 1f - Mathf.Exp(-1f / (sr * 0.6f));
        float gainCoef = 1f - Mathf.Exp(-1f / (sr * 0.25f));

        // ---- block-rate parameters ----
        float lfoInc = frames * invSr;
        lfoA = Wrap(lfoA + lfoInc * 0.031f);
        lfoB = Wrap(lfoB + lfoInc * 0.11f);
        lfoC = Wrap(lfoC + lfoInc * 0.047f);
        float sA = Sin01(lfoA), sC = Sin01(lfoC);

        MusicSong sg = song;
        int padWave = sg != null ? sg.padWave : 0;
        float padCut = (sg != null ? sg.padBright : 1000f) * (1f + 0.25f * sA) * (1f + 1.3f * intensity);
        float padA = Mathf.Min(0.95f, 6.2831853f * padCut * invSr);
        float detune = 0.0022f + 0.0012f * (sC * 0.5f + 0.5f);
        float breath = 0.88f + 0.12f * Sin01(Wrap(lfoB * 0.5f));
        float arpA = Mathf.Min(0.95f, 6.2831853f * 2200f * (1f + intensity) * invSr);
        float leadA = Mathf.Min(0.95f, 6.2831853f * 2600f * invSr);
        float dlyMix = sg != null ? sg.delayMix : 0.3f;
        float delFb = 0.42f;
        float delDampA = Mathf.Min(0.95f, 6.2831853f * 2500f * invSr);
        float revDampA = Mathf.Min(0.95f, 6.2831853f * 4200f * invSr);
        float rg = revG, rw = revWet;
        float bellModDecay = Mathf.Exp(-1f / (sr * 0.5f));
        float epModDecay = Mathf.Exp(-1f / (sr * 0.25f));
        float kickRange = 95f;
        bool anySound = false;

        for (int i = 0; i < frames; i++)
        {
            outGain += (target - outGain) * gainCoef;
            intensity += (intenTgt - intensity) * intenCoef;

            // ---- sequencer ----
            if (playing && sg != null)
            {
                stepLeft -= 1f;
                if (stepLeft <= 0f)
                {
                    int stepNow = stepInBar;
                    if (Step()) stepLeft += StepLen(stepNow);
                }
                songGain = Mathf.MoveTowards(songGain, songGainTarget, songGainRate);
                if (stopping && songGain <= 0.0001f) EndSong();
            }
            for (int k = 0; k < 7; k++) lvl[k] += (lvlTgt[k] - lvl[k]) * layerCoef;

            float g = songGain;
            float mixL = 0f, mixR = 0f, rev = 0f, dly = 0f;

            // ---- pad ----
            for (int b = 0; b < 2; b++)
            {
                var env = padEnv[b];
                if (!env.Active) continue;
                float e = env.Next() * lvl[0] * g * breath * 0.16f;
                for (int v = 0; v < 4; v++)
                {
                    int vi = b * 4 + v;
                    float f = padF[vi];
                    float dt1 = f * (1f + detune) * invSr, dt2 = f * (1f - detune) * invSr;
                    float pa = padP[vi * 2] + dt1; if (pa >= 1f) pa -= 1f; padP[vi * 2] = pa;
                    float pb = padP[vi * 2 + 1] + dt2; if (pb >= 1f) pb -= 1f; padP[vi * 2 + 1] = pb;
                    float o;
                    if (padWave == 1) o = (Tri(pa) + Tri(pb)) * 0.8f;
                    else if (padWave == 2) o = Sin01(pa) + Sin01(pb) + 0.35f * (Sin01(Wrap(pa * 2f)) + Sin01(Wrap(pb * 2f)));
                    else o = (Saw(pa, dt1) + Saw(pb, dt2)) * 0.6f;
                    o *= e;
                    float pan = (v & 1) == 0 ? 0.3f + v * 0.05f : 0.7f - v * 0.05f;
                    mixL += o * (1f - pan);
                    mixR += o * pan;
                }
            }
            padLpL1 += (mixL - padLpL1) * padA; padLpL2 += (padLpL1 - padLpL2) * padA;
            padLpR1 += (mixR - padLpR1) * padA; padLpR2 += (padLpR1 - padLpR2) * padA;
            mixL = padLpL2; mixR = padLpR2;
            rev += (mixL + mixR) * 0.55f;
            dly += (mixL + mixR) * 0.12f;

            // ---- bass ----
            if (bass.env.Active)
            {
                float e = bass.Tick();
                float d1 = bass.freq * invSr;
                bass.p1 += d1; if (bass.p1 >= 1f) bass.p1 -= 1f;
                float o = Sin01(bass.p1) + 0.28f * Sin01(Wrap(bass.p1 * 2f));
                o = SoftClip(o * 1.2f) * e * lvl[1] * g * 0.3f;
                mixL += o; mixR += o;
                rev += o * 0.05f;
            }

            // ---- battle pulse ----
            if (pulse.env.Active)
            {
                float e = pulse.Tick();
                float d1 = pulse.freq * invSr;
                pulse.p1 += d1; if (pulse.p1 >= 1f) pulse.p1 -= 1f;
                float o = Saw(pulse.p1, d1);
                float cut = 180f + 1600f * e * pulse.mod * (0.4f + 0.6f * intensity);
                float a = Mathf.Min(0.95f, 6.2831853f * cut * invSr);
                pulse.lp1 += (o - pulse.lp1) * a; pulse.lp2 += (pulse.lp1 - pulse.lp2) * a;
                o = pulse.lp2 * e * lvl[6] * g * 0.22f;
                mixL += o; mixR += o;
                rev += o * 0.1f; dly += o * 0.08f;
            }

            // ---- arp ----
            if (arp.env.Active)
            {
                float e = arp.Tick();
                arp.p1 += arp.freq * invSr; if (arp.p1 >= 1f) arp.p1 -= 1f;
                float o = Tri(arp.p1) * 0.6f + Sin01(arp.p1) * 0.4f;
                arp.lp1 += (o - arp.lp1) * arpA;
                o = arp.lp1 * e * lvl[2] * g * 0.11f;
                mixL += o * (1f - arp.pan); mixR += o * arp.pan;
                rev += o * 0.3f; dly += o * 0.6f;
            }

            // ---- lead ----
            if (lead.env.Active)
            {
                float e = lead.Tick();
                lead.p2 += 5.2f * invSr; if (lead.p2 >= 1f) lead.p2 -= 1f;   // vibrato, fading in after the onset
                float vib = 1f + 0.004f * Sin01(lead.p2) * (1f - lead.mod);
                float f = lead.freq * vib;
                float d1 = f * invSr;
                lead.p1 += d1; if (lead.p1 >= 1f) lead.p1 -= 1f;
                float o;
                switch (sg != null ? sg.leadWave : 0)
                {
                    case 1:
                        lead.mod *= epModDecay;
                        o = Sin01(Wrap(lead.p1 + 0.18f * (0.3f + lead.mod) * Sin01(lead.p1)));
                        break;
                    case 2:
                        lead.mod *= epModDecay;
                        o = Square(lead.p1, d1) * 0.45f;
                        lead.lp1 += (o - lead.lp1) * leadA;
                        o = lead.lp1;
                        break;
                    default:
                        lead.mod *= bellModDecay;
                        o = Sin01(lead.p1) + 0.12f * Sin01(Wrap(lead.p1 * 2f)) + 0.015f * Noise();
                        break;
                }
                o *= e * lvl[3] * g * 0.12f;
                mixL += o * 0.55f; mixR += o * 0.45f;
                rev += o * 0.45f; dly += o * 0.35f;
            }

            // ---- bells ----
            for (int b = 0; b < bells.Length; b++)
            {
                var bv = bells[b];
                if (!bv.env.Active) continue;
                float e = bv.Tick();
                bv.mod *= bellModDecay;
                bv.p1 += bv.freq * invSr; if (bv.p1 >= 1f) bv.p1 -= 1f;
                bv.p2 += bv.freq * 3.5f * invSr; if (bv.p2 >= 1f) bv.p2 -= 1f;
                float o = Sin01(Wrap(bv.p1 + 0.3f * bv.mod * Sin01(bv.p2))) * e * lvl[4] * g * 0.06f;
                mixL += o * (1f - bv.pan); mixR += o * bv.pan;
                rev += o * 0.7f; dly += o * 0.5f;
            }

            // ---- drums ----
            float dl = lvl[5] * g;
            if (kickAmp > 0.0001f)
            {
                kickAmp *= kickDecay;
                kickPitch *= kickPitchDecay;
                float f = 45f + kickRange * kickPitch;
                kickPhase += f * invSr; if (kickPhase >= 1f) kickPhase -= 1f;
                float o = Sin01(kickPhase) * kickAmp * dl * 0.32f;
                mixL += o; mixR += o; rev += o * 0.05f;
            }
            if (snAmp > 0.0001f || snTone > 0.0001f)
            {
                snAmp *= snDecay;
                snTone *= snToneDecay;
                float n = Noise();
                snLp1 += (n - snLp1) * 0.45f;
                snLp2 += (n - snLp2) * 0.08f;
                snPhase += 185f * invSr; if (snPhase >= 1f) snPhase -= 1f;
                float o = ((snLp1 - snLp2) * snAmp + Sin01(snPhase) * snTone * 0.5f) * dl * 0.14f;
                mixL += o * 0.48f; mixR += o * 0.52f; rev += o * 0.25f;
            }
            if (hatAmp > 0.0001f)
            {
                hatAmp *= hatDecay;
                float n = Noise();
                hatLp += (n - hatLp) * 0.3f;
                float o = (n - hatLp) * hatAmp * dl * 0.05f;
                mixL += o * 0.4f; mixR += o * 0.6f; rev += o * 0.1f;
            }

            // ---- ping-pong delay ----
            int rd = delPos - delLen; if (rd < 0) rd += delL.Length;
            float yl = delL[rd], yr = delR[rd];
            delFbLpL += (yr - delFbLpL) * delDampA;
            delFbLpR += (yl - delFbLpR) * delDampA;
            delL[delPos] = dly + delFbLpL * delFb;
            delR[delPos] = delFbLpR * delFb;
            delPos++; if (delPos >= delL.Length) delPos = 0;
            mixL += yl * dlyMix; mixR += yr * dlyMix;
            rev += (yl + yr) * 0.15f;

            // ---- reverb: two allpass diffusers into a 4-line FDN ----
            float x = rev * 0.5f;
            float apo = ap1[ap1Pos]; float apy = apo - 0.6f * x; ap1[ap1Pos] = x + 0.6f * apy; ap1Pos++; if (ap1Pos >= ap1.Length) ap1Pos = 0; x = apy;
            apo = ap2[ap2Pos]; apy = apo - 0.6f * x; ap2[ap2Pos] = x + 0.6f * apy; ap2Pos++; if (ap2Pos >= ap2.Length) ap2Pos = 0; x = apy;

            float y0 = revLines[0][revPos[0]], y1 = revLines[1][revPos[1]];
            float y2 = revLines[2][revPos[2]], y3 = revLines[3][revPos[3]];
            revDamp[0] += (y0 - revDamp[0]) * revDampA;
            revDamp[1] += (y1 - revDamp[1]) * revDampA;
            revDamp[2] += (y2 - revDamp[2]) * revDampA;
            revDamp[3] += (y3 - revDamp[3]) * revDampA;
            float ha = revDamp[0] + revDamp[1], hb = revDamp[0] - revDamp[1];
            float hc = revDamp[2] + revDamp[3], hd = revDamp[2] - revDamp[3];
            revLines[0][revPos[0]] = x + rg * 0.5f * (ha + hc);
            revLines[1][revPos[1]] = x + rg * 0.5f * (hb + hd);
            revLines[2][revPos[2]] = -x + rg * 0.5f * (ha - hc);
            revLines[3][revPos[3]] = -x + rg * 0.5f * (hb - hd);
            for (int k = 0; k < 4; k++) { revPos[k]++; if (revPos[k] >= revLines[k].Length) revPos[k] = 0; }
            mixL += (y0 + 0.6f * y2) * rw;
            mixR += (y1 + 0.6f * y3) * rw;

            // ---- master ----
            float L = SoftClip(mixL * 1.1f) * outGain;
            float R = SoftClip(mixR * 1.1f) * outGain;
            if (L > 0.0002f || L < -0.0002f || R > 0.0002f || R < -0.0002f) anySound = true;

            int o0 = i * channels;
            if (channels == 1) data[o0] += (L + R) * 0.5f;
            else { data[o0] += L; data[o0 + 1] += R; }
        }

        if (anySound || playing) silentSamples = 0;
        else silentSamples += frames;
    }
}

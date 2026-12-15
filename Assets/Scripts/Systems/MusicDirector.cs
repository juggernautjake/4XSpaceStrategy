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
// MAIN thread (Update): decides WHICH song, WHEN (silence gaps or a crossfade segue), how loud, and
//   how intense the fighting is. It talks to the audio thread only through the volatile fields below.
// AUDIO thread (OnAudioFilterRead): two BANDS (sequencer + voices + echo each) and a shared reverb.
//   Two bands exist only so one song can crossfade into the next; normally one is idle and costs
//   nothing. Rules there: no allocation, no Unity API (Mathf is plain maths and is fine), no locks,
//   its own random generator per band. Every buffer it touches is allocated in Awake.
//
// ---- ONE BAND (per sample, at most) ---------------------------------------------------------------
//   pad   — 3 banks x 4 chord voices x 2 detuned oscillators. Chords CROSSFADE between the banks.
//           Waves: soft saw, hollow triangle, glass, CHOIR (saw through two moving vowel formants),
//           warm (sine + a little saw), RHODES (FM electric piano that comps in rhythm). Chords are
//           voice-led: each one is folded into a window centred on the last one, and any half-step
//           inside a voicing is opened into a major seventh.
//   bass  — round sine, warm sub, or plucked upright; patterns incl. a drone, a lazy groove, a jazz
//           walk (chord tones on 1 and 3, approach notes into the next chord) and a ballad two-feel.
//   pulse — the battle ostinato: filtered saw on eighths/sixteenths, faded in with intensity.
//   arp   — 2 round-robin voices: soft pluck, glass, kalimba, marimba or a Karplus-Strong string.
//   lead  — seeded call-and-response phrases: flute, e-piano, soft square, plucked string, "ooh"
//           voice or vibraphone.
//   bells — 3 voices: FM glass bells or slow distant metallic swells.
//   air   — breathy noise texture, two narrow band-passes tuned to the chord's root and fifth.
//   drums — synth kick/snare/hat; lo-fi kick/brush/shaker; jazz ride/brush/feathered kick.
//   echo  — a ping-pong delay per band; then one shared 4-line FDN reverb and a soft clipper.
// Worst case (a crossfade, both bands busy) is ~70 cheap oscillators per sample: a few % of one core.
//
// ---- SONG SHAPE ---------------------------------------------------------------------------------
// Each play gets a random length inside the song's lenMin..lenMax (2-5 min) and a random section plan
// to fill it (intro, build, full, break, lift ... outro). Per section, seeded: the arp pattern, whether
// the alternate progression is used (mostly in breaks), whether the last bar drops the drums out, and
// fresh melody phrases (a 2-bar call, a 2-bar answer that echoes it a step or third away, played
// A B A' B'). Layer levels glide toward the section's mix ("vibe in and out").
// Between songs: 20-60 s of silence, or sometimes (always, for segueOut songs) a 12 s crossfade into
// a song in a neighbouring key. Order: shuffled bag, never the same song or the same MOOD twice running.
//
// ---- BATTLE -------------------------------------------------------------------------------------
// `Intensity` 0..1 comes from CombatManager.InCombat over the unit list, weighted by
// SimpleAudio.Audibility. It rises in ~2s and falls over ~25s after the last shot. On the music it
// crossfades in the pulse bass (on the current chord's root, so it is key-aware for every song), drums,
// a faster arp, a brighter filter, a slightly faster tempo, straighter swing and (above ~0.5) the
// song's darker battle progression. During a silence gap, a battle starts a battle-friendly song at once.
//
// ---- ADDING A SONG ------------------------------------------------------------------------------
// Append a MusicSong to Songs below. Everything is data. With `chords == null` the progressions are
// scale degrees (0-based) and chords are stacked thirds in the scale: keep them off the mode's
// diminished degree (6 of Ionian, 3 of Lydian, 5 of Dorian, 4 of Phrygian, 2 of Mixolydian). With
// `chords` set, progressions index that table instead: each chord is { root semitones above the tonic,
// then four voicing intervals above that root } — a rootless jazz voicing; the bass plays the root.
//
// ---- PLAYER CONTROL (2026-12-09) ----------------------------------------------------------------
// Main-thread API for the Settings track list and the HUD mini player (MusicPlayerUI.cs): TrackCount,
// TrackName/TrackMood/TrackDisplay(i), CurrentIndex, Play(i), Next(), Previous(), Paused/SetPaused,
// and ChangeSerial (bumped whenever what the UI shows could change, so the UI polls one int). A chosen
// song goes through the same reqSerial hand-off as an automatic one, with the `fast` start: the other
// band fades over 2 s, the new one fades in over 2.5 s from its build section. Pause sets the output
// target to 0 like mute does, and the audio thread's "target 0: no work at all" early-out then stops
// the sequencer where it is, so the song resumes from the same bar. A request made while paused or
// muted waits in reqSerial and is acted on as soon as there is sound again.
// Hotkeys (anywhere, not while typing): Ctrl+Alt+/eriod next, Ctrl+Alt+Comma previous, Ctrl+Alt+/
// pause/resume.
//
// Dev Mode: Ctrl+Shift+N skips to the next song, Ctrl+Shift+J forces battle intensity on/off.
//
// ---- CONTEXTS (2026-12-14) ----------------------------------------------------------------------
// "The same song played through the start menu, the genesis sequence and gameplay." The music now knows
// which of three scenes it is scoring (SetContext):
//   Menu     — the TITLE THEME ("Starfall Overture"), a dedicated song outside the shuffle bag with a
//              hand-written lead MOTIF (MusicSong.motifA/motifB) that comes back every eight bars. It
//              crossfades into a fresh take of itself at its outro, so it loops with no silence.
//   Genesis  — the GENESIS cue, also outside the bag, played as a "cue song" whose layer mix follows the
//              cinematic's stage (genesisStage: nebula -> ignited -> planets -> small bodies -> reveal)
//              instead of the section plan, and whose last stage resolves onto the tonic. GenesisCue()
//              also fires one-shot FX on the audio thread: the ignition hit (bell cluster + sub drop +
//              noise whoosh), a rising bell per planet, a glitter run for moons/belts, the reveal chord.
//   Gameplay — the shuffle exactly as before. Entering it from Menu/Genesis fades the cue out and starts
//              the shuffle after a short gap — or, if the player picked a track by hand this session,
//              that track. A player-picked track that is playing when Gameplay resumes is left alone.
// Stinger() plays a short motif over whatever is on (homeworld founded, new system discovered).
// One-shots reach the audio thread through a single-producer ring (cueKindBuf/cueArgBuf, volatile
// cueWrite/cueRead) and play on a preallocated FX voice bank (fxBells, fxSub, the whoosh): no allocation.
// ============================================================================================

public enum MusicMood { Light, Dark, Slow, Groovy, Wonder, Jazz }

/// Which scene the music is scoring (2026-12-14). See CONTEXTS in MusicDirector's header.
public enum MusicContext { Gameplay, Menu, Genesis }

/// The new-game cinematic's beats, as the music hears them (MusicDirector.GenesisCue).
public enum GenesisMusicBeat { Nebula, Ignite, PlanetFormed, SmallBodies, Reveal, End }

/// Short motifs played over whatever is on (MusicDirector.Stinger).
public enum MusicStinger { HomeworldFounded, SystemDiscovered }

/// One song's definition. Pure data — see the ADDING A SONG note in MusicDirector.
public sealed class MusicSong
{
    public string name;
    public MusicMood mood;
    public string desc;
    public int root;              // MIDI note of the tonic (only its pitch class matters)
    public int[] scale;           // 7 semitone offsets (the melody's scale)
    public float bpm;
    public int[] prog;            // one chord per barsPerChord bars (scale degrees, or indices into chords)
    public int[] altProg;         // an alternate progression some sections use (mostly breaks); may be null
    public int[] battleProg;      // the darker progression used while intensity is high
    public int[][] chords;        // explicit chord table (jazz); null = diatonic stacked thirds
    public int barsPerChord = 1;
    public bool sevenths;         // 4th pad voice is the 7th (else the octave)
    public bool ninths;           // bells and arp get the 9th
    public int padWave;           // 0 soft saw, 1 hollow triangle, 2 glass, 3 choir, 4 warm, 5 Rhodes (comps)
    public float padBright = 1200f;   // pad low-pass cutoff, Hz
    public float padSweep = 0.25f;    // depth of the slow (~32 s) filter sweep, 0..0.8
    public float padAttack = 0.9f, padRelease = 1.4f;   // seconds (release is a time constant)
    public float padLevel = 1f;
    public int bassWave;          // 0 round, 1 warm sub, 2 plucked upright
    public int bassPattern;       // index into MusicDirector.BassPatterns (5 drone, 7 walk, 8 ballad are special)
    public float bassLevel = 1f;
    public int arpWave;           // 0 soft pluck, 1 glass, 2 kalimba, 3 marimba, 4 plucked string
    public int arpPattern;        // 0 up, 1 down, 2 up-down, 3 random, 4 octave ping-pong
    public int arpRate = 2;       // sixteenths per arp note (1, 2 or 4)
    public float arpLevel = 1f;
    public int leadWave;          // 0 flute, 1 e-piano, 2 soft square, 3 plucked string, 4 "ooh", 5 vibraphone
    public float leadLevel = 1f;
    public float leadDensity = 0.5f;
    public int bellWave;          // 0 FM glass bells, 1 distant metallic swells
    public float bellLevel = 1f;
    public float bellDensity = 0.5f;
    public float airLevel;        // breathy pitched-wind texture, 0 = none
    public int drumKit;           // 0 synth kick/snare/hat, 1 lo-fi kick/brush/shaker, 2 jazz ride/brush
    public float drumBase;        // 0 = no drums outside battle
    public float swing;           // 0..0.3 sixteenth swing
    public float swing8;          // > 0.5: eighth-note jazz swing ratio (0.62 = a relaxed swing)
    public bool jazz;             // melody rhythms on the eighth-note grid
    public float wow;             // tape wobble on keys (0.002 is subtle)
    public float reverb = 0.5f;   // 0..1: size and wet
    public float delayMix = 0.3f;
    public float lenMin = 140f, lenMax = 270f;   // seconds; each play picks a length in between
    public bool segueOut;         // always try to crossfade into the next song instead of a silence
    public bool battleFriendly;   // eligible when a battle starts during silence
    public string display;        // "Name (Mood)", built once in MusicDirector.Awake
    // A FIXED lead motif instead of seeded phrases (2026-12-14, the title theme): pairs of
    // { scale degree, length in sixteenths } filling 32 sixteenths each; a degree <= -100 is a rest.
    // motifA is the call, motifB the answer (null = repeat A). Played verbatim — no variation, no snapping.
    public int[] motifA, motifB;
}

public class MusicDirector : MonoBehaviour
{
    public static MusicDirector Instance;

    // ============================================================================================
    // SONGS
    // ============================================================================================
    static readonly int[] Ionian     = { 0, 2, 4, 5, 7, 9, 11 };
    static readonly int[] Dorian     = { 0, 2, 3, 5, 7, 9, 10 };
    static readonly int[] Phrygian   = { 0, 1, 3, 5, 7, 8, 10 };
    static readonly int[] Aeolian    = { 0, 2, 3, 5, 7, 8, 10 };
    static readonly int[] Lydian     = { 0, 2, 4, 6, 7, 9, 11 };
    static readonly int[] Mixolydian = { 0, 2, 4, 5, 7, 9, 10 };

    // Jazz chord tables: { root above tonic, 4 voicing intervals above the root }.
    static readonly int[][] SaturnChords =     // tonic C
    {
        new[] { 2, 3, 7, 10, 14 },    // 0 Dm9          F A C E
        new[] { 7, 4, 10, 14, 21 },   // 1 G13          B F A E
        new[] { 0, 4, 7, 11, 14 },    // 2 Cmaj9        E G B D
        new[] { 9, 4, 10, 8, 14 },    // 3 A7(9,b13)    C# G F B
        new[] { 1, 4, 10, 14, 18 },   // 4 Db7#11       F B Eb G   (tritone sub for G7)
        new[] { 4, 3, 7, 10, 14 },    // 5 Em9          G B D F#
        new[] { 3, 4, 7, 11, 14 },    // 6 Ebmaj9       G Bb D F
    };
    static readonly int[][] BalladChords =     // tonic Eb
    {
        new[] { 0, 4, 7, 11, 14 },    // 0 Ebmaj9       G Bb D F
        new[] { 9, 3, 7, 10, 14 },    // 1 Cm9          Eb G Bb D
        new[] { 2, 3, 7, 10, 14 },    // 2 Fm9          Ab C Eb G
        new[] { 7, 4, 10, 14, 21 },   // 3 Bb13         D Ab C G
        new[] { 4, 3, 7, 10, 17 },    // 4 Gm7(11)      Bb D F C
        new[] { 3, 4, 10, 14, 18 },   // 5 Gb7#11       Bb Fb Ab C (tritone sub for C7, into Fm)
        new[] { 1, 4, 10, 14, 18 },   // 6 E7#11        G# D F# A# (tritone sub for Bb7, home)
    };

    public static readonly MusicSong[] Songs =
    {
        // ---------------- the original seven (tagged, given alternate progressions) ----------------
        new MusicSong {
            name = "Solar Drift", mood = MusicMood.Wonder, desc = "Warm, floating Lydian pads; a slow arp and a breathy flute.",
            root = 53, scale = Lydian, bpm = 74f, prog = new[] { 0, 1, 5, 4 }, altProg = new[] { 5, 4, 1, 0 }, battleProg = new[] { 5, 2, 1, 4 },
            barsPerChord = 2, sevenths = true, padWave = 0, padBright = 1500f, padSweep = 0.35f, padLevel = 1f,
            bassPattern = 0, bassLevel = 0.9f, arpPattern = 0, arpRate = 2, arpLevel = 0.8f,
            leadWave = 0, leadLevel = 0.9f, leadDensity = 0.45f, bellLevel = 0.7f, bellDensity = 0.4f, airLevel = 0.25f,
            drumBase = 0f, reverb = 0.7f, delayMix = 0.35f },

        new MusicSong {
            name = "Nebula Lounge", mood = MusicMood.Groovy, desc = "Lo-fi Dorian vamp: hollow keys, a brushed swung beat, e-piano licks.",
            root = 57, scale = Dorian, bpm = 80f, prog = new[] { 0, 3, 6, 4 }, altProg = new[] { 2, 6, 3, 3 }, battleProg = new[] { 0, 6, 3, 4 },
            barsPerChord = 1, sevenths = true, ninths = true, padWave = 1, padBright = 1000f, padLevel = 0.9f,
            bassPattern = 2, bassLevel = 1f, arpPattern = 3, arpRate = 4, arpLevel = 0.6f,
            leadWave = 1, leadLevel = 1f, leadDensity = 0.55f, bellLevel = 0.4f, bellDensity = 0.3f,
            drumKit = 1, drumBase = 0.5f, swing = 0.18f, wow = 0.002f, reverb = 0.45f, delayMix = 0.3f },

        new MusicSong {
            name = "Cold Orbit", mood = MusicMood.Dark, desc = "Dark, slow Aeolian; deep pad, sparse glass bells, cold wind, long echoes.",
            root = 49, scale = Aeolian, bpm = 62f, prog = new[] { 0, 3, 5, 4 }, altProg = new[] { 5, 6, 0, 0 }, battleProg = new[] { 0, 5, 6, 0 },
            barsPerChord = 2, sevenths = true, padWave = 0, padBright = 800f, padSweep = 0.4f, padAttack = 1.4f, padRelease = 1.8f, padLevel = 1.05f,
            bassWave = 1, bassPattern = 0, bassLevel = 1f, arpPattern = 2, arpRate = 4, arpLevel = 0.4f,
            leadWave = 0, leadLevel = 0.6f, leadDensity = 0.3f, bellLevel = 1f, bellDensity = 0.6f, airLevel = 0.35f,
            drumBase = 0f, reverb = 0.85f, delayMix = 0.5f, battleFriendly = true },

        new MusicSong {
            name = "Starlit Highway", mood = MusicMood.Dark, desc = "Night-drive synthwave: octave bass, sixteenth arp, a square lead.",
            root = 52, scale = Aeolian, bpm = 96f, prog = new[] { 0, 5, 2, 6 }, altProg = new[] { 3, 5, 6, 6 }, battleProg = new[] { 0, 6, 5, 4 },
            barsPerChord = 1, sevenths = false, padWave = 0, padBright = 1800f, padLevel = 0.85f,
            bassPattern = 3, bassLevel = 0.8f, arpPattern = 2, arpRate = 1, arpLevel = 0.75f,
            leadWave = 2, leadLevel = 0.8f, leadDensity = 0.5f, bellLevel = 0.3f, bellDensity = 0.25f,
            drumBase = 0.3f, reverb = 0.55f, delayMix = 0.4f, lenMin = 130f, lenMax = 230f, battleFriendly = true },

        new MusicSong {
            name = "Tidewater Moons", mood = MusicMood.Light, desc = "Gentle Mixolydian sway; root-fifth bass, a shaker and a singing flute.",
            root = 55, scale = Mixolydian, bpm = 70f, prog = new[] { 0, 6, 3, 0 }, altProg = new[] { 3, 4, 0, 0 }, battleProg = new[] { 4, 3, 6, 4 },
            barsPerChord = 1, padWave = 1, padBright = 1300f, padLevel = 0.95f,
            bassPattern = 1, bassLevel = 0.9f, arpPattern = 1, arpRate = 2, arpLevel = 0.6f,
            leadWave = 0, leadLevel = 1.1f, leadDensity = 0.6f, bellLevel = 0.6f, bellDensity = 0.35f,
            drumKit = 1, drumBase = 0.2f, swing = 0.1f, reverb = 0.6f, delayMix = 0.35f },

        new MusicSong {
            name = "Aurora Glass", mood = MusicMood.Slow, desc = "Very slow and open; glassy pad blooming chord into chord, add-9 shimmer.",
            root = 51, scale = Ionian, bpm = 58f, prog = new[] { 0, 4, 5, 3 }, altProg = new[] { 3, 0, 4, 0 }, battleProg = new[] { 5, 3, 4, 5 },
            barsPerChord = 2, ninths = true, padWave = 2, padBright = 2200f, padSweep = 0.4f, padAttack = 2.5f, padRelease = 2.5f, padLevel = 1f,
            bassWave = 1, bassPattern = 0, bassLevel = 0.7f, arpPattern = 3, arpRate = 4, arpLevel = 0.5f,
            leadWave = 0, leadLevel = 0.5f, leadDensity = 0.25f, bellLevel = 1.2f, bellDensity = 0.9f, airLevel = 0.3f,
            drumBase = 0f, reverb = 0.9f, delayMix = 0.45f, lenMin = 170f, lenMax = 290f },

        new MusicSong {
            name = "Deep Field", mood = MusicMood.Groovy, desc = "Dorian groove; walking bass, octave arp, e-piano, light beat.",
            root = 59, scale = Dorian, bpm = 86f, prog = new[] { 0, 3, 0, 6 }, altProg = new[] { 6, 3, 2, 0 }, battleProg = new[] { 0, 2, 6, 0 },
            barsPerChord = 1, sevenths = true, padWave = 0, padBright = 1100f, padLevel = 0.9f,
            bassPattern = 4, bassLevel = 0.9f, arpPattern = 4, arpRate = 2, arpLevel = 0.75f,
            leadWave = 1, leadLevel = 0.9f, leadDensity = 0.45f, bellLevel = 0.5f, bellDensity = 0.3f,
            drumBase = 0.35f, swing = 0.08f, reverb = 0.5f, delayMix = 0.35f, battleFriendly = true },

        // ---------------- LIGHT ----------------
        new MusicSong {
            name = "Kalimba Sunrise", mood = MusicMood.Light, desc = "Bright D major; kalimba up-and-down, soft shaker, a flute that comes and goes.",
            root = 50, scale = Ionian, bpm = 92f, prog = new[] { 0, 3, 5, 4 }, altProg = new[] { 3, 4, 2, 5 }, battleProg = new[] { 5, 3, 0, 4 },
            barsPerChord = 1, ninths = true, padWave = 1, padBright = 1400f, padLevel = 0.75f,
            bassPattern = 1, bassLevel = 0.8f, arpWave = 2, arpPattern = 2, arpRate = 2, arpLevel = 1f,
            leadWave = 0, leadLevel = 0.7f, leadDensity = 0.35f, bellLevel = 0.5f, bellDensity = 0.3f,
            drumKit = 1, drumBase = 0.25f, swing = 0.06f, reverb = 0.5f, delayMix = 0.3f, lenMin = 140f, lenMax = 230f },

        new MusicSong {
            name = "Comet Tails", mood = MusicMood.Light, desc = "Playful A major; glass sixteenth arps, a plucked-string tune, quick and sparkly.",
            root = 57, scale = Ionian, bpm = 104f, prog = new[] { 3, 0, 4, 5 }, altProg = new[] { 1, 4, 0, 0 }, battleProg = new[] { 5, 3, 4, 4 },
            barsPerChord = 1, padWave = 2, padBright = 2400f, padLevel = 0.7f,
            bassPattern = 2, bassLevel = 0.8f, arpWave = 1, arpPattern = 0, arpRate = 1, arpLevel = 0.55f,
            leadWave = 3, leadLevel = 0.9f, leadDensity = 0.5f, bellLevel = 0.6f, bellDensity = 0.35f,
            drumKit = 1, drumBase = 0.35f, reverb = 0.5f, delayMix = 0.35f, lenMin = 130f, lenMax = 210f },

        // ---------------- GROOVY ----------------
        new MusicSong {
            name = "Marimba Bazaar", mood = MusicMood.Groovy, desc = "C Mixolydian market groove; marimba, lazy bass, swung shaker, string plucks.",
            root = 48, scale = Mixolydian, bpm = 100f, prog = new[] { 0, 3, 6, 3 }, altProg = new[] { 4, 3, 0, 6 }, battleProg = new[] { 0, 6, 4, 0 },
            barsPerChord = 1, sevenths = true, padWave = 1, padBright = 1100f, padLevel = 0.7f,
            bassPattern = 6, bassLevel = 1f, arpWave = 3, arpPattern = 3, arpRate = 2, arpLevel = 1f,
            leadWave = 3, leadLevel = 0.8f, leadDensity = 0.4f, bellLevel = 0.3f, bellDensity = 0.2f,
            drumKit = 1, drumBase = 0.55f, swing = 0.14f, reverb = 0.4f, delayMix = 0.25f, lenMin = 140f, lenMax = 230f },

        new MusicSong {
            name = "Ember Lofi", mood = MusicMood.Groovy, desc = "F Dorian lo-fi beat; warm sub, tape-wobbly e-piano, plucked strings.",
            root = 53, scale = Dorian, bpm = 76f, prog = new[] { 0, 2, 3, 6 }, altProg = new[] { 3, 2, 1, 0 }, battleProg = new[] { 0, 6, 3, 4 },
            barsPerChord = 1, sevenths = true, ninths = true, padWave = 0, padBright = 900f, padSweep = 0.4f, padLevel = 0.85f,
            bassWave = 1, bassPattern = 2, bassLevel = 1f, arpWave = 4, arpPattern = 3, arpRate = 4, arpLevel = 0.6f,
            leadWave = 1, leadLevel = 0.95f, leadDensity = 0.5f, bellLevel = 0.35f, bellDensity = 0.2f,
            drumKit = 1, drumBase = 0.65f, swing = 0.2f, wow = 0.003f, reverb = 0.45f, delayMix = 0.3f,
            lenMin = 150f, lenMax = 240f, battleFriendly = true },

        // ---------------- DARK ----------------
        new MusicSong {
            name = "Abyssal Choir", mood = MusicMood.Dark, desc = "D Phrygian; a slow breathing choir, sub drone, distant metal swells.",
            root = 50, scale = Phrygian, bpm = 56f, prog = new[] { 0, 1, 0, 6 }, altProg = new[] { 5, 1, 3, 0 }, battleProg = new[] { 0, 1, 5, 6 },
            barsPerChord = 2, padWave = 3, padBright = 1600f, padSweep = 0.3f, padAttack = 2f, padRelease = 2.2f, padLevel = 1f,
            bassWave = 1, bassPattern = 5, bassLevel = 0.9f, arpPattern = 2, arpRate = 4, arpLevel = 0.25f,
            leadWave = 4, leadLevel = 0.5f, leadDensity = 0.25f, bellWave = 1, bellLevel = 0.9f, bellDensity = 0.5f, airLevel = 0.5f,
            drumBase = 0f, reverb = 0.85f, delayMix = 0.4f, lenMin = 170f, lenMax = 280f, battleFriendly = true },

        new MusicSong {
            name = "Rust Moon", mood = MusicMood.Dark, desc = "G minor, slow-sweeping dark pad, falling string plucks, a soft brushed pulse.",
            root = 55, scale = Aeolian, bpm = 68f, prog = new[] { 0, 5, 3, 4 }, altProg = new[] { 0, 6, 5, 6 }, battleProg = new[] { 0, 5, 6, 4 },
            barsPerChord = 2, sevenths = true, padWave = 0, padBright = 700f, padSweep = 0.6f, padLevel = 1f,
            bassWave = 1, bassPattern = 1, bassLevel = 0.95f, arpWave = 4, arpPattern = 1, arpRate = 2, arpLevel = 0.8f,
            leadWave = 0, leadLevel = 0.6f, leadDensity = 0.3f, bellWave = 1, bellLevel = 0.7f, bellDensity = 0.35f, airLevel = 0.25f,
            drumKit = 1, drumBase = 0.25f, swing = 0.1f, reverb = 0.7f, delayMix = 0.45f, lenMin = 150f, lenMax = 260f, battleFriendly = true },

        // ---------------- SLOW / BLENDING ----------------
        new MusicSong {
            name = "Glacier Breath", mood = MusicMood.Slow, desc = "E Lydian; glass chords that take seconds to bloom and melt into each other.",
            root = 52, scale = Lydian, bpm = 52f, prog = new[] { 0, 1, 4, 5 }, altProg = new[] { 0, 1, 0, 1 }, battleProg = new[] { 5, 1, 4, 5 },
            barsPerChord = 4, ninths = true, padWave = 2, padBright = 2000f, padSweep = 0.5f, padAttack = 3.5f, padRelease = 3f, padLevel = 1f,
            bassWave = 1, bassPattern = 5, bassLevel = 0.7f, arpWave = 1, arpPattern = 3, arpRate = 4, arpLevel = 0.3f,
            leadWave = 4, leadLevel = 0.45f, leadDensity = 0.18f, bellLevel = 0.8f, bellDensity = 0.45f, airLevel = 0.6f,
            drumBase = 0f, reverb = 0.95f, delayMix = 0.5f, lenMin = 200f, lenMax = 300f, segueOut = true },

        new MusicSong {
            name = "Drifting Continents", mood = MusicMood.Slow, desc = "A-flat major choir pads on long tides; a far kalimba, slow metal swells.",
            root = 56, scale = Ionian, bpm = 50f, prog = new[] { 0, 3, 5, 3 }, altProg = new[] { 5, 4, 3, 0 }, battleProg = new[] { 5, 3, 4, 5 },
            barsPerChord = 4, sevenths = true, padWave = 3, padBright = 1300f, padSweep = 0.5f, padAttack = 4f, padRelease = 3.5f, padLevel = 1f,
            bassWave = 1, bassPattern = 5, bassLevel = 0.75f, arpWave = 2, arpPattern = 3, arpRate = 4, arpLevel = 0.35f,
            leadWave = 0, leadLevel = 0.4f, leadDensity = 0.15f, bellWave = 1, bellLevel = 0.6f, bellDensity = 0.35f, airLevel = 0.45f,
            drumBase = 0f, reverb = 0.9f, delayMix = 0.45f, lenMin = 200f, lenMax = 300f, segueOut = true },

        // ---------------- WONDER ----------------
        new MusicSong {
            name = "First Light", mood = MusicMood.Wonder, desc = "C Lydian discovery: wide swelling pad, glass arps, bells everywhere.",
            root = 48, scale = Lydian, bpm = 66f, prog = new[] { 0, 2, 1, 4 }, altProg = new[] { 5, 1, 0, 4 }, battleProg = new[] { 5, 2, 1, 4 },
            barsPerChord = 2, sevenths = true, ninths = true, padWave = 0, padBright = 2000f, padSweep = 0.45f, padAttack = 1.6f, padRelease = 2f, padLevel = 0.95f,
            bassPattern = 0, bassLevel = 0.85f, arpWave = 1, arpPattern = 2, arpRate = 1, arpLevel = 0.45f,
            leadWave = 0, leadLevel = 0.85f, leadDensity = 0.4f, bellLevel = 1f, bellDensity = 0.6f, airLevel = 0.4f,
            drumBase = 0f, reverb = 0.85f, delayMix = 0.45f, lenMin = 160f, lenMax = 270f },

        new MusicSong {
            name = "Vast Horizon", mood = MusicMood.Wonder, desc = "B-flat major; choir swells rising IV-V-I, plucked strings, a heartbeat drum.",
            root = 58, scale = Ionian, bpm = 60f, prog = new[] { 3, 4, 0, 0 }, altProg = new[] { 5, 3, 0, 4 }, battleProg = new[] { 5, 3, 4, 4 },
            barsPerChord = 2, sevenths = true, padWave = 3, padBright = 1800f, padSweep = 0.35f, padAttack = 2f, padRelease = 2.4f, padLevel = 0.9f,
            bassWave = 1, bassPattern = 1, bassLevel = 0.9f, arpWave = 4, arpPattern = 0, arpRate = 2, arpLevel = 0.55f,
            leadWave = 4, leadLevel = 0.6f, leadDensity = 0.3f, bellWave = 1, bellLevel = 0.7f, bellDensity = 0.4f, airLevel = 0.35f,
            drumKit = 1, drumBase = 0.12f, reverb = 0.9f, delayMix = 0.4f, lenMin = 170f, lenMax = 280f },

        // ---------------- JAZZ ----------------
        new MusicSong {
            name = "Saturn Lounge", mood = MusicMood.Jazz, desc = "Space jazz in C: ii-V-I with a tritone sub, Rhodes comping, walking upright, brushes, vibes.",
            root = 48, scale = Ionian, bpm = 104f, chords = SaturnChords,
            prog = new[] { 0, 1, 2, 3, 0, 4, 2, 3 }, altProg = new[] { 0, 5, 0, 6 }, battleProg = new[] { 0, 4, 0, 4 },
            barsPerChord = 1, padWave = 5, padBright = 2600f, padSweep = 0.15f, padLevel = 0.9f,
            bassWave = 2, bassPattern = 7, bassLevel = 1f, arpLevel = 0f,
            leadWave = 5, leadLevel = 0.9f, leadDensity = 0.45f, bellLevel = 0.35f, bellDensity = 0.2f, airLevel = 0.3f,
            drumKit = 2, drumBase = 0.6f, swing8 = 0.62f, jazz = true, reverb = 0.6f, delayMix = 0.18f, lenMin = 150f, lenMax = 250f },

        new MusicSong {
            name = "Nebula Ballad", mood = MusicMood.Jazz, desc = "Slow jazz ballad in E-flat: lush ninths and tritone subs, sparse Rhodes, vibes, a starry wash.",
            root = 51, scale = Ionian, bpm = 64f, chords = BalladChords,
            prog = new[] { 0, 1, 2, 3, 4, 5, 2, 6 }, altProg = new[] { 2, 6, 0, 0 }, battleProg = new[] { 2, 6, 2, 6 },
            barsPerChord = 1, padWave = 5, padBright = 2000f, padSweep = 0.15f, padLevel = 0.85f,
            bassWave = 2, bassPattern = 8, bassLevel = 0.95f, arpLevel = 0f,
            leadWave = 5, leadLevel = 0.8f, leadDensity = 0.35f, bellLevel = 0.5f, bellDensity = 0.3f, airLevel = 0.45f,
            drumKit = 2, drumBase = 0.35f, swing8 = 0.6f, jazz = true, reverb = 0.8f, delayMix = 0.25f, lenMin = 170f, lenMax = 280f },
    };

    // ============================================================================================
    // CONTEXT SONGS (2026-12-14) — never in the shuffle bag, never in the Settings track list. They sit
    // at the indices just past Songs (TitleIndex, GenesisIndex) so the one reqSong hand-off serves them.
    // ============================================================================================

    /// The title theme. D Lydian (the raised fourth is the "space" colour), choir pad, glass arp, and a
    /// flute motif written out note for note so the menu has a tune you can hum:
    ///   call   A  D' C# A F# | E . . F# A . .      answer  A D' C# D' F#' | E' . . C# D' . .
    /// Over D - E - Bm - A, two bars each. Light lo-fi brush only from the build on.
    public static readonly MusicSong TitleTheme = new MusicSong {
        name = "Starfall Overture", mood = MusicMood.Wonder, display = "Starfall Overture (Title Theme)",
        desc = "The title theme: D Lydian choir and glass, and a flute motif that always comes back.",
        root = 50, scale = Lydian, bpm = 86f, prog = new[] { 0, 1, 5, 4 }, altProg = new[] { 5, 4, 1, 0 }, battleProg = new[] { 5, 1, 4, 0 },
        barsPerChord = 2, ninths = true, padWave = 3, padBright = 1700f, padSweep = 0.35f, padAttack = 1.4f, padRelease = 2f, padLevel = 1f,
        bassWave = 1, bassPattern = 1, bassLevel = 0.8f, arpWave = 1, arpPattern = 2, arpRate = 2, arpLevel = 0.55f,
        leadWave = 0, leadLevel = 1.1f, leadDensity = 0.5f, bellLevel = 0.8f, bellDensity = 0.45f, airLevel = 0.35f,
        drumKit = 1, drumBase = 0.12f, reverb = 0.8f, delayMix = 0.38f, lenMin = 150f, lenMax = 200f,
        motifA = new[] { 4, 4, 7, 4, 6, 2, 4, 2, 2, 4,   1, 6, 2, 2, 4, 8 },
        motifB = new[] { 4, 4, 7, 4, 6, 2, 7, 2, 9, 4,   8, 6, 6, 2, 7, 8 } };

    /// The genesis cue. C Lydian; a choir and wind nebula on Am - D, opening onto Am - D - G - C once the
    /// star ignites, and resolving onto C for the reveal. Its layer mix is driven by genesisStage (CueMix),
    /// not by its section plan, and it is long enough never to reach an outro on its own.
    public static readonly MusicSong GenesisSong = new MusicSong {
        name = "Genesis", mood = MusicMood.Wonder, display = "Genesis (Cue)",
        desc = "The new-galaxy cue: a nebula of choir and wind, a star igniting, worlds ringing in one by one.",
        root = 48, scale = Lydian, bpm = 64f, prog = new[] { 5, 1, 4, 0 }, altProg = new[] { 5, 5, 1, 1 }, battleProg = new[] { 5, 1, 4, 0 },
        barsPerChord = 2, sevenths = true, ninths = true, padWave = 3, padBright = 1000f, padSweep = 0.3f, padAttack = 3f, padRelease = 3f, padLevel = 1f,
        bassWave = 1, bassPattern = 5, bassLevel = 0.9f, arpWave = 1, arpPattern = 0, arpRate = 2, arpLevel = 0.6f,
        leadWave = 4, leadLevel = 0f, leadDensity = 0.2f, bellWave = 1, bellLevel = 0.8f, bellDensity = 0.35f, airLevel = 0.7f,
        drumBase = 0f, reverb = 0.95f, delayMix = 0.45f, lenMin = 900f, lenMax = 900f };

    static readonly MusicSong[] Specials = { TitleTheme, GenesisSong };

    /// Song index of the title theme / the genesis cue (just past the regular Songs).
    public static int TitleIndex => Songs.Length;
    public static int GenesisIndex => Songs.Length + 1;

    /// Any song index, regular or context. Both threads; never allocates. Out of range -> Songs[0].
    static MusicSong SongAt(int i)
    {
        if (i >= 0 && i < Songs.Length) return Songs[i];
        int k = i - Songs.Length;
        if (k >= 0 && k < Specials.Length) return Specials[k];
        return Songs[0];
    }

    static bool IsSpecial(int i) => i >= Songs.Length && i < Songs.Length + Specials.Length;

    // Genesis cue layer mix per stage: pad, bass, arp, lead, bell, air, pad brightness multiplier.
    static readonly float[,] CueMix =
    {
        { 0.75f, 0.45f, 0.00f, 0f, 0.35f, 1.0f, 0.55f },   // 0 nebula: dark choir, wind, a low drone
        { 1.00f, 1.00f, 0.35f, 0f, 0.70f, 0.8f, 1.30f },   // 1 the star has ignited: the pad opens
        { 1.00f, 0.90f, 0.60f, 0f, 0.80f, 0.6f, 1.60f },   // 2 planets accreting
        { 1.00f, 0.90f, 1.00f, 0f, 1.00f, 0.6f, 1.90f },   // 3 moons and belts: shimmering arp
        { 1.10f, 1.00f, 0.45f, 0f, 0.90f, 0.7f, 2.10f },   // 4 the reveal: resolved, wide open
    };

    /// Bass patterns: 16 sixteenth steps. -1 rest, 0 root, 1 fifth, 2 octave, 3 third.
    /// 5 (drone), 7 (walk) and 8 (ballad) are played by code in Band.BassStep; their rows are unused.
    public static readonly int[][] BassPatterns =
    {
        new[] { 0,-1,-1,-1, -1,-1,-1,-1, -1,-1,-1,-1, -1,-1,-1,-1 },   // 0 whole notes
        new[] { 0,-1,-1,-1, -1,-1,-1,-1,  1,-1,-1,-1, -1,-1,-1,-1 },   // 1 root-fifth halves
        new[] { 0,-1,-1,-1, -1,-1, 0,-1, -1,-1, 1,-1, -1,-1, 2,-1 },   // 2 lo-fi syncopation
        new[] { 0,-1, 2,-1,  0,-1, 2,-1,  0,-1, 2,-1,  0,-1, 2,-1 },   // 3 octave eighths
        new[] { 0,-1,-1,-1,  3,-1,-1,-1,  1,-1,-1,-1,  2,-1,-1,-1 },   // 4 walking quarters
        new[] { 0,-1,-1,-1, -1,-1,-1,-1, -1,-1,-1,-1, -1,-1,-1,-1 },   // 5 drone (once per chord)
        new[] { 0,-1,-1,-1, -1,-1,-1, 0, -1,-1, 1,-1, -1,-1,-1,-1 },   // 6 lazy groove
        new[] { 0,-1,-1,-1,  0,-1,-1,-1,  0,-1,-1,-1,  0,-1,-1,-1 },   // 7 jazz walk
        new[] { 0,-1,-1,-1, -1,-1,-1,-1,  1,-1,-1,-1, -1,-1,-1,-1 },   // 8 ballad two-feel
    };
    static readonly float[] BassGate = { 14f, 7f, 3f, 1.5f, 3.4f, 14f, 2.5f, 3.4f, 7f };   // sustain, in sixteenths

    // Rhodes comping rhythms: bit n = strike on sixteenth n (6 and 14 are the swung "and" of 2 and 4).
    static readonly int[] CompSwing = { (1 << 6), (1 << 6) | (1 << 14), (1 << 10), (1 << 4) | (1 << 12), (1 << 0) | (1 << 6), (1 << 14), (1 << 0) | (1 << 10) };
    static readonly int[] CompBallad = { 0, (1 << 0), (1 << 8), (1 << 14), (1 << 10) };

    static string MoodName(MusicMood m)
    {
        switch (m)
        {
            case MusicMood.Light: return "Light";
            case MusicMood.Dark: return "Dark";
            case MusicMood.Slow: return "Slow";
            case MusicMood.Groovy: return "Groovy";
            case MusicMood.Wonder: return "Wonder";
            case MusicMood.Jazz: return "Jazz";
        }
        return "";
    }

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
        changeSerial++;
        try { PlayerPrefs.SetFloat(VolKey, volume); } catch { }
    }

    public static void SetMuted(bool m)
    {
        LoadPrefs();
        muted = m;
        changeSerial++;
        try { PlayerPrefs.SetInt(MuteKey, m ? 1 : 0); PlayerPrefs.Save(); } catch { }
    }

    // ============================================================================================
    // MAIN-THREAD STATE
    // ============================================================================================
    enum Phase { Starting, Playing, Gap }
    Phase phase = Phase.Starting;
    float phaseTimer;
    int lastSong = -1;
    MusicMood lastMood;
    bool haveLastMood;
    readonly List<int> bag = new List<int>();
    bool shortGapNext;
    bool segueArmed;          // this song should crossfade into the next one when its outro starts
    int[] keyMask;            // per song: the 12-bit pitch-class set of its scale

    /// What is playing now ("Name (Mood)"), for the Settings window. Constant strings: never allocates.
    public static string NowPlaying
    {
        get
        {
            var d = Instance;
            if (d == null) return "-";
            if (d.phase != Phase.Playing || d.lastSong < 0) return "(silence between tracks)";
            var s = SongAt(d.lastSong);
            return s.display != null ? s.display : s.name;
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
    volatile bool reqFast, reqSegue;
    volatile int reqSerial;
    volatile int stopSerial = -1;
    volatile float stopSeconds = 3f;   // how long a stopSerial fade takes (2026-12-14: contexts set it)
    volatile int genesisStage = -1;    // the genesis cue's stage, -1 = none (2026-12-14)
    // ---- audio -> main ----
    volatile int finishedSerial;
    volatile int outroSerial = -1;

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
            d.segueArmed = false;
            d.stopSeconds = 3f;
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

    // ============================================================================================
    // CONTEXTS, THE GENESIS CUE AND STINGERS (main thread, 2026-12-14) — see CONTEXTS in the header
    // ============================================================================================
    MusicContext context = MusicContext.Gameplay;
    int playerChoice = -1;       // the last track the player picked by hand this session (-1 none)
    int resumeChoice = -1;       // ...queued to start when a context hands back to Gameplay
    int genesisPlanets;          // PlanetFormed cues so far, for the rising pitch
    float discoverQuietUntil;    // SystemDiscovered rate limit (unscaled time)

    const float DiscoverMinGap = 20f;

    /// The scene the music is scoring now.
    public static MusicContext Context => Instance != null ? Instance.context : MusicContext.Gameplay;

    /// Score a different scene. Menu and Genesis take over from whatever is playing (they are the
    /// scene's music); Gameplay fades a context song out and returns to the shuffle after a short gap,
    /// leaving a track the player chose by hand playing if one is. Same context again: a no-op, except
    /// that a Menu/Genesis context whose song has stopped starts it again.
    public static void SetContext(MusicContext c)
    {
        var d = Instance;
        if (d == null) return;
        d.EnterContext(c);
    }

    /// A beat of the new-game cinematic. Nebula also enters the Genesis context if it is not already.
    public static void GenesisCue(GenesisMusicBeat beat)
    {
        var d = Instance;
        if (d == null) return;
        switch (beat)
        {
            case GenesisMusicBeat.Nebula:
                if (d.context != MusicContext.Genesis) d.EnterContext(MusicContext.Genesis);
                d.genesisStage = 0;
                d.genesisPlanets = 0;
                break;
            case GenesisMusicBeat.Ignite:
                if (d.context != MusicContext.Genesis) return;
                if (d.genesisStage < 1) d.genesisStage = 1;
                d.PostCue(CueIgnite, 0);
                break;
            case GenesisMusicBeat.PlanetFormed:
                if (d.context != MusicContext.Genesis) return;
                if (d.genesisStage < 2) d.genesisStage = 2;
                d.PostCue(CuePlanet, d.genesisPlanets++);
                break;
            case GenesisMusicBeat.SmallBodies:
                if (d.context != MusicContext.Genesis) return;
                if (d.genesisStage < 3) d.genesisStage = 3;
                d.PostCue(CueSmall, 0);
                break;
            case GenesisMusicBeat.Reveal:
                if (d.context != MusicContext.Genesis) return;
                d.genesisStage = 4;
                d.PostCue(CueReveal, 0);
                break;
            case GenesisMusicBeat.End:
                if (d.context == MusicContext.Genesis) d.EnterContext(MusicContext.Gameplay);
                break;
        }
    }

    /// A short motif over whatever is playing (or over silence). Not on the title screen, not while a
    /// galaxy is being generated, silent when muted/paused. SystemDiscovered at most once per 20 s.
    public static void Stinger(MusicStinger s)
    {
        var d = Instance;
        if (d == null || d.context == MusicContext.Menu) return;
        var gm = GameManager.Instance;
        if (gm != null && gm.IsGenerating) return;
        if (s == MusicStinger.SystemDiscovered)
        {
            if (Time.unscaledTime < d.discoverQuietUntil) return;
            d.discoverQuietUntil = Time.unscaledTime + DiscoverMinGap;
            d.PostCue(CueDiscovered, d.phase == Phase.Playing ? d.lastSong : -1);
        }
        else d.PostCue(CueHomeworld, d.phase == Phase.Playing ? d.lastSong : -1);
    }

    void EnterContext(MusicContext c)
    {
        if (c == context)
        {
            if (c != MusicContext.Gameplay && !(phase == Phase.Playing && lastSong == ContextSong(c)))
                StartContextSong(c);
            return;
        }
        var prev = context;
        context = c;
        changeSerial++;
        if (c == MusicContext.Gameplay) LeaveContextSong(prev == MusicContext.Genesis ? 3.5f : 2.5f);
        else StartContextSong(c);
    }

    static int ContextSong(MusicContext c) => c == MusicContext.Menu ? TitleIndex : GenesisIndex;

    void StartContextSong(MusicContext c)
    {
        if (c == MusicContext.Genesis) { genesisStage = 0; genesisPlanets = 0; }
        // Not `fast`: the title theme gets its intro and the genesis nebula swells in over ~9 s.
        StartSong(ContextSong(c), false, false, false);
    }

    void LeaveContextSong(float fadeSeconds)
    {
        genesisStage = -1;
        resumeChoice = playerChoice;
        // A track the player chose (on the menu, say) is still playing: keep it.
        if (phase == Phase.Playing && lastSong >= 0 && !IsSpecial(lastSong)) { resumeChoice = -1; return; }
        if (phase == Phase.Playing)
        {
            segueArmed = false;
            stopSeconds = fadeSeconds;
            stopSerial = reqSerial;
        }
        // STRAIGHT IN (2026-12-14 follow-up). "After genesis, TrackDisplay(CurrentIndex) returned empty right
        // after the reveal — make sure gameplay music actually starts." This used to leave a 3-6 s silent
        // Gap before the shuffle's first song, so the game opened on silence just as the player was handed
        // the galaxy. The first gameplay song now starts at once: the context song fades out under it (the
        // audio thread's StartBand fades the other band) while the new one plays its intro. Only a
        // player-paused director waits, in a short gap, since nothing starts on its own while paused.
        if (!paused)
        {
            StartNext(false);
            return;
        }
        phase = Phase.Gap;
        phaseTimer = 1f;
        changeSerial++;
    }

    /// Menu/Genesis: keep the context song going. The title theme crossfades into a fresh take of
    /// itself when its outro starts; anything that ended (or a player's track that finished) restarts it.
    void TickContext()
    {
        if (paused) return;
        int want = ContextSong(context);
        if (phase != Phase.Playing) { StartContextSong(context); return; }
        if (finishedSerial == reqSerial) { StartContextSong(context); return; }
        if (lastSong == want && outroSerial == reqSerial)
            StartSong(want, false, true, false);   // segue into itself: no silence
    }

    // ---- one-shot cues to the audio thread (single producer: the main thread) ----
    const int CueIgnite = 1, CuePlanet = 2, CueSmall = 3, CueReveal = 4, CueHomeworld = 10, CueDiscovered = 11;
    const int CueRing = 32;   // power of two
    readonly int[] cueKindBuf = new int[CueRing];
    readonly int[] cueArgBuf = new int[CueRing];
    volatile int cueWrite, cueRead;

    void PostCue(int kind, int arg)
    {
        if (outTarget <= 0f) return;   // muted / paused / fiesta: nothing to hear, nothing to queue
        int w = cueWrite;
        if (w - cueRead >= CueRing) return;
        cueKindBuf[w & (CueRing - 1)] = kind;
        cueArgBuf[w & (CueRing - 1)] = arg;
        cueWrite = w + 1;   // last: the volatile write publishes the slot
    }

    // ============================================================================================
    // PLAYER CONTROL (main thread) — the track list, the mini player and the hotkeys
    // ============================================================================================
    const int HistoryLen = 8;
    readonly int[] history = new int[HistoryLen];   // a ring of the songs played before this one
    int historyHead, historyCount;
    bool paused;
    static int changeSerial;

    /// Bumped whenever the current song, pause, mute or volume changes: poll it, refresh on a change.
    public static int ChangeSerial => changeSerial;

    public static int TrackCount => Songs.Length;
    public static string TrackName(int i) => i >= 0 && i < Songs.Length ? Songs[i].name : "";
    public static string TrackMood(int i) => i >= 0 && i < Songs.Length ? MoodName(Songs[i].mood) : "";
    public static MusicMood TrackMoodKind(int i) => i >= 0 && i < Songs.Length ? Songs[i].mood : MusicMood.Light;
    /// "Name (Mood)"; a constant string once Awake has run.
    public static string TrackDisplay(int i)
    {
        // The context songs (2026-12-14) are reported by CurrentIndex too, so the mini player can say
        // "Now playing: Starfall Overture (Title Theme)". They are not rows in the track list.
        if (IsSpecial(i)) return Specials[i - Songs.Length].display;
        if (i < 0 || i >= Songs.Length) return "";
        var s = Songs[i];
        return s.display != null ? s.display : s.name;
    }

    /// The song playing now (also while paused or muted), or -1 in a silence gap / before the first.
    public static int CurrentIndex
    {
        get
        {
            var d = Instance;
            if (d == null || d.phase != Phase.Playing) return -1;
            return d.lastSong;
        }
    }

    /// Paused holds the song where it is (see PLAYER CONTROL at the top). Not persisted.
    public static bool Paused => Instance != null && Instance.paused;

    public static void SetPaused(bool p)
    {
        var d = Instance;
        if (d == null || d.paused == p) return;
        d.paused = p;
        changeSerial++;
    }

    public static void TogglePaused() { SetPaused(!Paused); }

    /// Play song `index` now: a quick crossfade from whatever is playing (or straight in from silence).
    /// Resumes if paused. The shuffle restarts from here, so the next automatic pick follows the mood
    /// rules from this song.
    public static void Play(int index)
    {
        var d = Instance;
        if (d == null || index < 0 || index >= Songs.Length) return;
        d.PlayChosen(index, true);
    }

    /// The next song now (a quick crossfade, no silence gap). Skip() is the older fade-and-pause version.
    public static void Next()
    {
        var d = Instance;
        if (d == null) return;
        d.paused = false;
        bool battle = d.intensityMain > 0.3f;
        int nx = battle ? d.PickBattleSong() : d.PickFromBag();
        d.playerChoice = nx;
        d.StartSong(nx, true, false, true, true);
        d.shortGapNext = false;
    }

    /// Back to the song played before this one (up to 8 back). With no history, restarts the current one.
    public static void Previous()
    {
        var d = Instance;
        if (d == null) return;
        int pv = d.PopHistory();
        if (pv < 0) pv = d.lastSong;
        if (pv < 0 || pv >= Songs.Length) return;
        d.PlayChosen(pv, false);
    }

    void PlayChosen(int index, bool remember)
    {
        paused = false;
        playerChoice = index;   // remembered so Gameplay resumes it after a menu or a genesis (2026-12-14)
        ResetBag(index);
        StartSong(index, true, false, remember, true);
        shortGapNext = false;
    }

    /// A fresh shuffle of every song but `except`.
    void ResetBag(int except)
    {
        bag.Clear();
        for (int i = 0; i < Songs.Length; i++) if (i != except) bag.Add(i);
        for (int i = bag.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            int t = bag[i]; bag[i] = bag[j]; bag[j] = t;
        }
    }

    void PushHistory(int song)
    {
        history[historyHead] = song;
        historyHead = (historyHead + 1) % HistoryLen;
        if (historyCount < HistoryLen) historyCount++;
    }

    int PopHistory()
    {
        if (historyCount == 0) return -1;
        historyHead = (historyHead + HistoryLen - 1) % HistoryLen;
        historyCount--;
        return history[historyHead];
    }

    void PlayerKeys()
    {
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (!ctrl) return;
        bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        if (!alt || UIFactory.IsTypingInField()) return;
        if (Input.GetKeyDown(KeyCode.Period)) Next();
        else if (Input.GetKeyDown(KeyCode.Comma)) Previous();
        else if (Input.GetKeyDown(KeyCode.Slash)) TogglePaused();
    }

    void Awake()
    {
        Instance = this;
        LoadPrefs();
        sr = AudioSettings.outputSampleRate;
        if (sr < 8000f) sr = 48000f;
        BuildTables();
        BuildSongInfo();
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

        ready = true;

        // Let the game settle before the first song.
        phase = Phase.Starting;
        phaseTimer = Random.Range(6f, 12f);
    }

    void BuildSongInfo()
    {
        keyMask = new int[Songs.Length];
        for (int i = 0; i < Songs.Length; i++)
        {
            var s = Songs[i];
            if (s.display == null) s.display = s.name + " (" + MoodName(s.mood) + ")";
            int m = 0;
            for (int k = 0; k < s.scale.Length; k++) m |= 1 << (((s.root + s.scale[k]) % 12 + 12) % 12);
            keyMask[i] = m;
        }
    }

    void OnApplicationQuit() { try { PlayerPrefs.Save(); } catch { } }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;

        // Script reload in Play mode wipes the static tables and the non-serialized DSP state while
        // `ready` survives: rebuild them here on the main thread and restart the current song.
        if (bands == null || revLines == null || fxBells == null)
        {
            ready = false;
            Instance = this;
            LoadPrefs();
            BuildTables();
            BuildSongInfo();
            AllocateDsp();
            curSerial = reqSerial > 0 ? reqSerial - 1 : reqSerial;
            ready = true;
        }

        DevKeys();
        PlayerKeys();
        TickIntensity(dt);

        // ---- how loud ----
        float g = BaseGain * volume;
        if (muted || paused) g = 0f;            // paused: the audio thread's early-out holds the song's place
        var sa = SimpleAudio.Instance;
        if (sa != null && sa.Muted) g = 0f;      // master mute (AudioListener.volume is 0 too; this also saves the CPU)
        if (LoadingFiesta.Active) g = 0f;        // the fiesta brings its own band
        // A gentle duck while paused — in GAMEPLAY only: the title screen and the genesis film hold time
        // at zero by design, and their music is the scene, not a backdrop to a paused game.
        if (TimeControl.IsPaused && context == MusicContext.Gameplay) g *= 0.7f;
        outTarget = g;

        // ---- what plays when ----
        // Menu / Genesis: the context song, looped; no shuffle, no battle start (2026-12-14).
        if (context != MusicContext.Gameplay) { TickContext(); return; }
        switch (phase)
        {
            case Phase.Starting:
                if (paused) break;                // nothing starts on its own while the player has paused
                phaseTimer -= dt;
                if (phaseTimer <= 0f || intensityMain > 0.3f) StartNext(intensityMain > 0.3f);
                break;
            case Phase.Playing:
                if (finishedSerial == reqSerial)
                {
                    phase = Phase.Gap;
                    phaseTimer = shortGapNext ? Random.Range(1.5f, 3f) : Random.Range(20f, 60f);
                    shortGapNext = false;
                    changeSerial++;
                }
                else if (segueArmed && outroSerial == reqSerial)
                {
                    // The outro has begun: crossfade into a song in a neighbouring key, if there is one.
                    segueArmed = false;
                    int nx = PickSegue();
                    if (nx >= 0) StartSong(nx, false, true);
                }
                break;
            case Phase.Gap:
                if (paused) break;
                phaseTimer -= dt;
                if (phaseTimer <= 0f || intensityMain > 0.3f) StartNext(intensityMain > 0.3f);
                break;
        }
    }

    void StartNext(bool battle)
    {
        // Back from a context song: the track the player had picked by hand, if any (2026-12-14).
        if (!battle && resumeChoice >= 0 && resumeChoice < Songs.Length)
        {
            int r = resumeChoice;
            resumeChoice = -1;
            StartSong(r, true, false, true, true);
            return;
        }
        resumeChoice = -1;
        int next = battle ? PickBattleSong() : PickFromBag();
        StartSong(next, battle, false);
    }

    // remember: put the outgoing song on the Previous() history. chosen: the player picked it (a fast
    // start that may still segue at its outro, unlike a battle start).
    void StartSong(int next, bool fast, bool segue, bool remember = true, bool chosen = false)
    {
        var s = SongAt(next);
        bool special = IsSpecial(next);
        // Context songs (2026-12-14) never enter the Previous history, the mood rule or the segue logic.
        if (remember && lastSong >= 0 && !IsSpecial(lastSong) && lastSong != next) PushHistory(lastSong);
        lastSong = next;
        if (!special) { lastMood = s.mood; haveLastMood = true; }
        changeSerial++;
        float segueChance = s.mood == MusicMood.Slow || s.mood == MusicMood.Wonder ? 0.35f : 0.15f;
        // Own stream, not UnityEngine.Random (2026-12-14): the genesis context song starts while a galaxy
        // is being generated, and generation draws from that shared stream on the same frames.
        segueArmed = !special && (!fast || chosen) && (s.segueOut || MusicRand01() < segueChance);
        reqSong = next;
        reqSeed = 1 + (int)(MusicRandU() & 0x7FFFFFFEu);
        reqFast = fast;
        reqSegue = segue;
        reqSerial = reqSerial + 1;   // last: the audio thread acts on the serial
        phase = Phase.Playing;
    }

    uint musicRng = 0x9E3779B9u ^ (uint)System.Environment.TickCount;
    uint MusicRandU() { musicRng ^= musicRng << 13; musicRng ^= musicRng >> 17; musicRng ^= musicRng << 5; return musicRng; }
    float MusicRand01() => (MusicRandU() & 0xFFFFFF) / 16777216f;

    bool MoodOk(int i)
    {
        return i != lastSong && (!haveLastMood || Songs[i].mood != lastMood);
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
        }
        // First song in the shuffled bag that is neither the last song nor the last mood.
        for (int i = 0; i < bag.Count; i++)
        {
            int c = bag[i];
            if (!MoodOk(c)) continue;
            bag.RemoveAt(i);
            return c;
        }
        // The bag's leftovers all share the last mood: borrow any other song (the bag keeps its own).
        int count = 0;
        for (int i = 0; i < Songs.Length; i++) if (MoodOk(i)) count++;
        if (count > 0)
        {
            int k = Random.Range(0, count);
            for (int i = 0; i < Songs.Length; i++)
            {
                if (!MoodOk(i)) continue;
                if (k == 0) return i;
                k--;
            }
        }
        int pick = bag[0];
        bag.RemoveAt(0);
        return pick;
    }

    static int Bits(int m) { int n = 0; while (m != 0) { n += m & 1; m >>= 1; } return n; }

    /// A song that can crossfade over the current one: another mood, and a key sharing at least 6 of 7
    /// notes (the same or a neighbouring key signature), so the overlap never clashes. -1 if none.
    int PickSegue()
    {
        if (lastSong < 0 || lastSong >= keyMask.Length) return -1;
        int km = keyMask[lastSong];
        for (int i = 0; i < bag.Count; i++)
        {
            int c = bag[i];
            if (!MoodOk(c) || Bits(keyMask[c] & km) < 6) continue;
            bag.RemoveAt(i);
            return c;
        }
        int count = 0;
        for (int i = 0; i < Songs.Length; i++) if (MoodOk(i) && Bits(keyMask[i] & km) >= 6) count++;
        if (count == 0) return -1;
        int k = Random.Range(0, count);
        for (int i = 0; i < Songs.Length; i++)
        {
            if (!MoodOk(i) || Bits(keyMask[i] & km) < 6) continue;
            if (k == 0) { bag.Remove(i); return i; }
            k--;
        }
        return -1;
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

    /// Flush values too small to hear to zero, so decaying feedback never reaches denormals.
    static float Dn(float x) { return (x < 1e-15f && x > -1e-15f) ? 0f : x; }

    static float Hz(int midi) { return midiHz[midi < 0 ? 0 : (midi > 127 ? 127 : midi)]; }

    static int Mod(int a, int m) { int r = a % m; return r < 0 ? r + m : r; }

    static int Fold(int n, int lo)
    {
        while (n < lo) n += 12;
        while (n >= lo + 12) n -= 12;
        return n;
    }

    static float Smooth(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / (b - a));
        return t * t * (3f - 2f * t);
    }

    static float Decay(float seconds, float rate) { return Mathf.Exp(-1f / Mathf.Max(1f, seconds * rate)); }
    static float Glide(float seconds, float rate) { return 1f - Mathf.Exp(-1f / Mathf.Max(1f, seconds * rate)); }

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

    // Section kinds and their layer mix: pad, bass, arp, lead, bell, drums, air.
    const int SecIntro = 0, SecBuild = 1, SecFull = 2, SecBreak = 3, SecLift = 4, SecOutro = 5;
    static readonly float[,] SecMix =
    {
        { 0.8f, 0.0f,  0.3f, 0.0f,  0.6f, 0.0f, 1.0f },   // intro
        { 1.0f, 0.8f,  0.6f, 0.35f, 0.5f, 0.5f, 0.7f },   // build
        { 1.0f, 1.0f,  1.0f, 1.0f,  0.6f, 1.0f, 0.5f },   // full
        { 0.9f, 0.25f, 0.2f, 0.7f,  1.0f, 0.0f, 1.0f },   // break
        { 1.0f, 1.0f,  1.0f, 0.8f,  1.0f, 1.0f, 0.8f },   // lift
        { 0.9f, 0.4f,  0.3f, 0.0f,  0.7f, 0.0f, 1.0f },   // outro
    };
    const int Rest = -1000;
    const int NumLayers = 8;   // pad bass arp lead bell drum pulse air

    // ---- director-level audio state ----
    Band[] bands;
    int curSerial;
    float intensity;
    float outGain;
    int silentSamples;

    // shared reverb
    float[][] revLines;
    readonly int[] revPos = new int[4];
    readonly float[] revDamp = new float[4];
    float[] ap1, ap2;
    int ap1Pos, ap2Pos;
    float revG = 0.86f, revWet = 0.4f, revGTgt = 0.86f, revWetTgt = 0.4f;

    void AllocateDsp()
    {
        bands = new Band[2];
        bands[0] = new Band(sr);
        bands[1] = new Band(sr);

        float k = sr / 44100f;
        int[] lens = { 2203, 2647, 3001, 3469 };
        revLines = new float[4][];
        for (int i = 0; i < 4; i++) revLines[i] = new float[Mathf.Max(16, (int)(lens[i] * k * 1.25f))];
        ap1 = new float[Mathf.Max(8, (int)(347 * k))];
        ap2 = new float[Mathf.Max(8, (int)(113 * k))];

        // The one-shot FX bank (2026-12-14). Allocated here, with everything else the audio thread touches.
        fxBells = new Voice[FxVoices];
        fxKind = new int[FxVoices];
        for (int i = 0; i < FxVoices; i++) fxBells[i] = new Voice();
        fxSub = new Voice();
        fxSub.env.Set(0.012f, 2.4f, 0f, 1.2f, sr);
        fxWhoosh = new Env();
        fxWhoosh.Set(0.015f, 1.3f, 0f, 0.8f, sr);
        fxSlotKind = new int[FxSlots];
        fxSlotDelay = new int[FxSlots];
        fxSlotMidi = new int[FxSlots];
        fxSlotVel = new float[FxSlots];
        for (int i = 0; i < FxSlots; i++) fxSlotKind[i] = -1;
        fxModDecay = Decay(0.45f, sr);
        fxSubGlide = Glide(1.3f, sr);
        fxWhGlide = Glide(0.9f, sr);
    }

    // ============================================================================================
    // ONE-SHOT FX (audio thread, 2026-12-14) — the genesis hits and the stingers. A bank of FM bells
    // (kind 0 glass ping, kind 1 slow swell), a sub that drops in pitch, a band-passed noise whoosh,
    // and a scheduler of delayed notes so a cue can be an arpeggio or a staggered chord.
    // ============================================================================================
    const int FxVoices = 8, FxSlots = 24;
    Voice[] fxBells;
    int[] fxKind;
    int fxNext;
    Voice fxSub;
    Env fxWhoosh;
    float whCut = 800f, whCutTgt = 800f, whF, whLo, whBp, whGain;
    int[] fxSlotKind, fxSlotDelay, fxSlotMidi;
    float[] fxSlotVel;
    int fxPending;
    float fxModDecay, fxSubGlide, fxWhGlide, fxSubGain;
    uint fxRng = 0x9E3779B9u;

    float FxRand() { uint x = fxRng; x ^= x << 13; x ^= x >> 17; x ^= x << 5; fxRng = x; return (x >> 8) * (1f / 16777216f); }

    /// A note in this song's scale, `deg` degrees above the tonic folded into the octave from `lo`.
    static int FxScale(MusicSong s, int lo, int deg)
    {
        if (deg < 0) deg = 0;
        int baseNote = lo + Mod(s.root - lo, 12);
        return baseNote + 12 * (deg / 7) + s.scale[deg % 7];
    }

    void FxNote(float delaySec, int midi, float vel, int kind)
    {
        for (int i = 0; i < FxSlots; i++)
        {
            if (fxSlotKind[i] >= 0) continue;
            fxSlotKind[i] = kind;
            fxSlotDelay[i] = (int)(delaySec * sr);
            fxSlotMidi[i] = midi;
            fxSlotVel[i] = vel;
            fxPending++;
            return;
        }
    }

    void FxPlay(int midi, float vel, int kind)
    {
        int i = fxNext;
        fxNext = (fxNext + 1) % FxVoices;
        var v = fxBells[i];
        fxKind[i] = kind;
        if (kind == 1) v.env.Set(0.4f, 5f, 0f, 3f, sr);      // a slow swell, long ring
        else v.env.Set(0.002f, 2.2f, 0f, 1.4f, sr);          // a struck glass bell
        v.lp2 = vel;                                          // the voice's velocity
        v.pan = 0.2f + 0.6f * FxRand();
        v.Trigger(Hz(midi), 0);
    }

    void FxSubDrop(float fromHz, float toHz, float gain)
    {
        fxSub.Trigger(toHz, 0);
        fxSub.freq = fromHz;
        fxSub.glide = fxSubGlide;
        fxSubGain = gain;
    }

    void FxCue(int kind, int arg)
    {
        var g = GenesisSong;
        switch (kind)
        {
            case CueIgnite:
            {
                // The star lights: a bright bell cluster on the tonic, a sub falling away under it and a
                // burst of filtered noise sweeping down from a hiss to a roar.
                int b = 60 + Mod(g.root - 60, 12);
                FxSubDrop(Hz(b - 12), Hz(b - 36), 0.55f);
                fxWhoosh.On(); whCut = 7000f; whCutTgt = 700f; whGain = 0.9f;
                FxNote(0.00f, b + 12, 0.85f, 0);
                FxNote(0.03f, b + 19, 0.75f, 0);
                FxNote(0.06f, b + 24, 0.8f, 0);
                FxNote(0.09f, b + 28, 0.65f, 0);
                FxNote(0.12f, b + 31, 0.6f, 0);
                FxNote(0.16f, b + 36, 0.55f, 0);
                FxNote(0.05f, b, 0.6f, 1);
                break;
            }
            case CuePlanet:
            {
                // Each world rings one step higher up the scale than the last.
                int deg = 2 + (arg < 0 ? 0 : arg % 12);
                int n = FxScale(g, 67, deg);
                FxNote(0f, n, 0.7f, 0);
                FxNote(0.09f, n - 12, 0.32f, 0);
                if ((arg & 1) == 0) FxNote(0.02f, n - 12, 0.25f, 1);
                break;
            }
            case CueSmall:
                // Moons and belts: a quick glittering run up high.
                for (int i = 0; i < 7; i++) FxNote(i * 0.055f, FxScale(g, 79, i), 0.28f + 0.03f * i, 0);
                break;
            case CueReveal:
            {
                // The resolving chord: tonic, fifth, octave, tenth, twelfth and the ninth above, as swells,
                // with one clear ping on top and the sub held (no drop) underneath.
                int b = 48 + Mod(g.root - 48, 12);
                FxSubDrop(Hz(b - 12), Hz(b - 12), 0.4f);
                FxNote(0.00f, b + 12, 0.7f, 1);
                FxNote(0.04f, b + 19, 0.6f, 1);
                FxNote(0.08f, b + 24, 0.6f, 1);
                FxNote(0.12f, b + 28, 0.55f, 1);
                FxNote(0.16f, b + 31, 0.5f, 1);
                FxNote(0.22f, b + 38, 0.45f, 1);
                FxNote(0.30f, b + 36, 0.6f, 0);
                break;
            }
            case CueHomeworld:
            {
                // A warm rising arpeggio in the key of whatever is playing, landing on a held swell.
                var s = arg >= 0 ? SongAt(arg) : TitleTheme;
                int[] degs = FxHomeDegrees;
                for (int i = 0; i < degs.Length; i++) FxNote(i * 0.11f, FxScale(s, 67, degs[i]), 0.5f + 0.06f * i, 0);
                FxNote(0.5f, FxScale(s, 55, 0), 0.55f, 1);
                FxNote(0.55f, FxScale(s, 55, 4), 0.45f, 1);
                break;
            }
            case CueDiscovered:
            {
                // Three rising glass pings.
                var s = arg >= 0 ? SongAt(arg) : TitleTheme;
                FxNote(0f, FxScale(s, 72, 2), 0.42f, 0);
                FxNote(0.15f, FxScale(s, 72, 4), 0.46f, 0);
                FxNote(0.30f, FxScale(s, 72, 7), 0.52f, 0);
                break;
            }
        }
    }

    static readonly int[] FxHomeDegrees = { 0, 2, 4, 7, 9 };

    bool FxBusy()
    {
        if (fxPending > 0 || fxSub.env.Active || fxWhoosh.Active) return true;
        for (int i = 0; i < FxVoices; i++) if (fxBells[i].env.Active) return true;
        return false;
    }

    /// Block-rate FX values (the whoosh's filter coefficient) and denormal flushes.
    void FxBlock()
    {
        whF = 2f * Mathf.Sin(Mathf.PI * Mathf.Min(whCut, sr * 0.12f) / sr);
        whLo = Dn(whLo); whBp = Dn(whBp);
        for (int i = 0; i < FxVoices; i++) fxBells[i].mod = Dn(fxBells[i].mod);
    }

    void FxRender(ref float outL, ref float outR, ref float outRev)
    {
        // The scheduler: delayed notes count down a sample at a time.
        if (fxPending > 0)
        {
            for (int i = 0; i < FxSlots; i++)
            {
                if (fxSlotKind[i] < 0) continue;
                if (--fxSlotDelay[i] > 0) continue;
                FxPlay(fxSlotMidi[i], fxSlotVel[i], fxSlotKind[i]);
                fxSlotKind[i] = -1;
                fxPending--;
            }
        }

        float invSr = 1f / sr;
        float l = 0f, r = 0f, rv = 0f;
        for (int i = 0; i < FxVoices; i++)
        {
            var v = fxBells[i];
            if (!v.env.Active) continue;
            float e = v.Tick();
            bool swell = fxKind[i] == 1;
            v.mod *= fxModDecay;
            v.p1 += v.freq * invSr; if (v.p1 >= 1f) v.p1 -= 1f;
            v.p2 += v.freq * (swell ? 1.41f : 3.5f) * invSr; if (v.p2 >= 1f) v.p2 -= 1f;
            float index = swell ? 0.3f * (0.4f + 0.6f * e) : 0.35f * v.mod;
            float o = Sin01(Wrap(v.p1 + index * Sin01(v.p2))) * e * v.lp2 * (swell ? 0.07f : 0.085f);
            l += o * (1f - v.pan); r += o * v.pan;
            rv += o * 0.8f;
        }
        if (fxSub.env.Active)
        {
            float e = fxSub.Tick();
            fxSub.p1 += fxSub.freq * invSr; if (fxSub.p1 >= 1f) fxSub.p1 -= 1f;
            float o = (Sin01(fxSub.p1) + 0.15f * Sin01(Wrap(fxSub.p1 * 2f))) * e * fxSubGain * 0.3f;
            l += o; r += o; rv += o * 0.1f;
        }
        if (fxWhoosh.Active)
        {
            float e = fxWhoosh.Next();
            whCut += (whCutTgt - whCut) * fxWhGlide;
            float n = FxRand() * 2f - 1f;
            const float q = 0.35f;
            whLo += whF * whBp; float hp = n - whLo - q * whBp; whBp += whF * hp;
            float o = whBp * e * whGain * 0.12f;
            l += o * 0.55f; r += o * 0.45f; rv += o * 0.6f;
        }
        outL += l; outR += r; outRev += rv;
    }

    // Audio thread: a new serial arrived. Put the song on an idle band (or the older one).
    void StartBand(int index, int seed, bool fast, bool segue, int serial)
    {
        var song = SongAt(index);   // regular or context song (2026-12-14)
        bool p0 = bands[0].playing, p1 = bands[1].playing;
        int a;
        // Both busy (a skip mid-crossfade): reuse the quieter one, so the cut is least audible.
        if (p0 && p1) a = bands[0].Gain <= bands[1].Gain ? 0 : 1;
        else if (p0) a = 1;
        else if (p1) a = 0;
        else a = bands[0].quiet >= bands[1].quiet ? 0 : 1;
        var use = bands[a];
        var other = bands[1 - a];
        if (other.playing && !other.stopping) other.Stop(segue ? 12f : 2f);
        use.Begin(song, seed, fast, segue, serial);
        revGTgt = Mathf.Lerp(0.82f, 0.915f, song.reverb);
        revWetTgt = Mathf.Lerp(0.25f, 0.6f, song.reverb);
    }

    void OnAudioFilterRead(float[] data, int channels)
    {
        // bands is null after a script reload in Play mode (the bool survives, the DSP state does not);
        // stay silent until Update rebuilds it.
        var bs = bands;
        if (!ready || channels < 1 || bs == null || bs[0] == null || bs[1] == null || revLines == null || fxBells == null) return;

        float target = outTarget;
        if (target <= 0f && outGain < 0.00001f)
        {
            // Muted: no work at all — and no backlog of stingers waiting to fire on unmute.
            outGain = 0f;
            cueRead = cueWrite;
            return;
        }

        int rs = reqSerial;
        if (rs != curSerial)
        {
            curSerial = rs;
            StartBand(reqSong, reqSeed, reqFast, reqSegue, rs);
        }
        int ss = stopSerial;
        float stopSecs = stopSeconds;
        for (int b = 0; b < 2; b++)
        {
            var bd = bands[b];
            if (bd.playing && !bd.stopping && bd.serial <= ss) bd.Stop(stopSecs);
        }

        // The genesis cue's stage, to whichever band is playing it (2026-12-14).
        int gst = genesisStage;
        bands[0].cueStage = gst;
        bands[1].cueStage = gst;

        // One-shot cues and stingers posted by the main thread.
        {
            int r = cueRead, w = cueWrite;
            while (r != w)
            {
                int slot = r & (CueRing - 1);
                FxCue(cueKindBuf[slot], cueArgBuf[slot]);
                r++;
            }
            cueRead = r;
        }
        bool fxBusy = FxBusy();

        bool anyPlaying = bands[0].playing || bands[1].playing;
        // Idle and the tails have died: nothing to do.
        if (!anyPlaying && !fxBusy && silentSamples > (int)(sr * 10f)) { outGain = target; return; }
        if (fxBusy) FxBlock();

        int frames = data.Length / channels;
        float invSr = 1f / sr;
        float intenTgt = intensityTarget;
        float intenCoef = 1f - Mathf.Exp(-1f / (sr * 0.6f));
        float gainCoef = 1f - Mathf.Exp(-1f / (sr * 0.25f));

        bands[0].Block(frames, intensity);
        bands[1].Block(frames, intensity);
        bool live0 = bands[0].Live, live1 = bands[1].Live;
        var band0 = bands[0];
        var band1 = bands[1];

        revG += (revGTgt - revG) * 0.01f;
        revWet += (revWetTgt - revWet) * 0.01f;
        float revDampA = Mathf.Min(0.95f, 6.2831853f * 4200f * invSr);
        float rg = revG, rw = revWet;
        bool anySound = false;

        for (int i = 0; i < frames; i++)
        {
            outGain += (target - outGain) * gainCoef;
            intensity += (intenTgt - intensity) * intenCoef;

            float mixL = 0f, mixR = 0f, rev = 0f;
            if (live0) band0.Render(intensity, ref mixL, ref mixR, ref rev);
            if (live1) band1.Render(intensity, ref mixL, ref mixR, ref rev);
            if (fxBusy) FxRender(ref mixL, ref mixR, ref rev);

            // ---- reverb: two allpass diffusers into a 4-line FDN ----
            float x = rev * 0.5f;
            float apo = ap1[ap1Pos]; float apy = apo - 0.6f * x; ap1[ap1Pos] = Dn(x + 0.6f * apy); ap1Pos++; if (ap1Pos >= ap1.Length) ap1Pos = 0; x = apy;
            apo = ap2[ap2Pos]; apy = apo - 0.6f * x; ap2[ap2Pos] = Dn(x + 0.6f * apy); ap2Pos++; if (ap2Pos >= ap2.Length) ap2Pos = 0; x = apy;

            float y0 = revLines[0][revPos[0]], y1 = revLines[1][revPos[1]];
            float y2 = revLines[2][revPos[2]], y3 = revLines[3][revPos[3]];
            revDamp[0] += (y0 - revDamp[0]) * revDampA;
            revDamp[1] += (y1 - revDamp[1]) * revDampA;
            revDamp[2] += (y2 - revDamp[2]) * revDampA;
            revDamp[3] += (y3 - revDamp[3]) * revDampA;
            float ha = revDamp[0] + revDamp[1], hb = revDamp[0] - revDamp[1];
            float hc = revDamp[2] + revDamp[3], hd = revDamp[2] - revDamp[3];
            revLines[0][revPos[0]] = Dn(x + rg * 0.5f * (ha + hc));
            revLines[1][revPos[1]] = Dn(x + rg * 0.5f * (hb + hd));
            revLines[2][revPos[2]] = Dn(-x + rg * 0.5f * (ha - hc));
            revLines[3][revPos[3]] = Dn(-x + rg * 0.5f * (hb - hd));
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
        for (int k = 0; k < 4; k++) revDamp[k] = Dn(revDamp[k]);

        // ---- audio -> main: outro reached / song finished (newest serial wins) ----
        for (int b = 0; b < 2; b++)
        {
            var bd = bands[b];
            if (bd.outroFlag) { bd.outroFlag = false; if (bd.serial > outroSerial) outroSerial = bd.serial; }
            if (bd.finishFlag) { bd.finishFlag = false; if (bd.serial > finishedSerial) finishedSerial = bd.serial; }
        }

        if (anySound || anyPlaying || fxBusy) silentSamples = 0;
        else silentSamples += frames;
    }

    // ============================================================================================
    // ONE BAND — a song's sequencer, voices and echo. Audio thread only (Begin/Stop included).
    // ============================================================================================
    sealed class Band
    {
        readonly float sr, invSr;
        uint rng = 12345u;

        public int serial;
        public bool playing, stopping;
        public bool outroFlag, finishFlag;
        public int quiet = int.MaxValue / 2;     // samples since the band last made any sound
        bool voicesActive;
        readonly int quietLimit;

        public bool Live => playing || voicesActive || quiet < quietLimit;
        public float Gain => songGain;

        // ---- song state ----
        MusicSong song;
        bool fastStart;
        float songGain, songGainTarget, songGainRate;
        float stepLeft, baseStepSamples, tempoJitter = 1f;
        int stepInBar, barInSection, barInSong, secIdx, secCount, planBars;
        readonly int[] secType = new int[16];
        readonly int[] secBars = new int[16];
        readonly bool[] secAlt = new bool[16];
        readonly bool[] secDrop = new bool[16];
        readonly int[] secArp = new int[16];
        readonly float[] lvl = new float[NumLayers];
        readonly float[] lvlTgt = new float[NumLayers];
        readonly float layerCoef;
        float inten;
        bool battleBar;

        // ---- the genesis cue (2026-12-14): the director's stage, and what this band last applied ----
        public int cueStage = -1;
        int cueApplied = -2;
        float cueBright = 1f, cueBrightT = 1f;
        bool IsCue => song == GenesisSong;

        int tonic, padLo, bassLo, melTonic;
        int chordCode = int.MinValue;
        bool chordFresh;
        int chRoot, chThirdI = 4, chFifthI = 7, nextRoot;
        readonly int[] chTones = new int[5];     // root + four voicing tones, any octave
        readonly int[] voicing = new int[4];
        float padCenter;
        bool kickVarA, kickVarB;
        int compMask;

        // ---- pad: 3 banks x 4 voices x 2 oscillators ----
        readonly float[] padF = new float[12];
        readonly float[] padP = new float[24];
        readonly Env[] padEnv = { new Env(), new Env(), new Env() };
        readonly float[] padMod = new float[3];
        readonly float[] padVel = { 1f, 1f, 1f };
        readonly float[] padVelT = { 1f, 1f, 1f };
        int padBank;
        float padLpL1, padLpL2, padLpR1, padLpR2;
        float fL1lo, fL1bp, fL2lo, fL2bp, fR1lo, fR1bp, fR2lo, fR2bp;   // choir formants

        // ---- voices ----
        readonly Voice bass = new Voice(), pulse = new Voice(), lead = new Voice();
        readonly Voice[] arps = { new Voice(), new Voice() };
        readonly Voice[] bells = { new Voice(), new Voice(), new Voice() };
        int arpNext, bellNext;
        readonly int[] arpNotes = new int[8];
        int arpPos, arpDir = 1, arpCount;
        readonly int[] bellNotes = new int[5];

        // Karplus-Strong strings: 0, 1 = the two arp voices, 2 = the lead.
        readonly float[][] ksBuf = new float[3][];
        readonly int[] ksW = new int[3];
        readonly float[] ksD = new float[3];
        readonly float[] ksG = new float[3];
        readonly float[] ksPrev = new float[3];

        // ---- melody: a 2-bar call (A) and a 2-bar answer (B), sixteenths, scale degrees ----
        readonly int[] phraseA = new int[32], lenA = new int[32];
        readonly int[] phraseB = new int[32], lenB = new int[32];

        // ---- drums ----
        float kickTgt, kickLvl, kickPitch, kickPhase, kickBase = 45f, kickRange = 95f, kickDecC;
        float snAmp, snTone, snPhase, snLp1, snLp2;
        float hatAmp, hatLp;
        float brTgt, brLvl, brLp1, brLp2;
        float shTgt, shLvl, shLp;
        float rdTgt, rdLvl, rdLp, rdP1, rdP2;
        readonly float kickDecHard, kickDecSoft, kickPitchDec, snDecay, snToneDecay, hatDecay, brDecay, shDecay, rdDecay;
        readonly float atkFast, atkSoft, atkShaker;
        readonly float bellModDecay, epModDecay, glassDecay, kalimbaDecay, marimbaDecay, vibeDecay, uprightDecay, rhodesDecay;

        // ---- air ----
        float airHz1 = 200f, airHz2 = 300f, airT1 = 200f, airT2 = 300f;
        float aF1, aF2, a1lo, a1bp, a2lo, a2bp, brthA, brthB, airSwell, airPan = 0.5f;

        // ---- echo ----
        readonly float[] delL, delR;
        int delPos, delLen;
        float delFbLpL, delFbLpR;

        // ---- block-rate values ----
        float lfoA, lfoB, lfoC, lfoW;
        float padA, detune, breath, arpA, leadA, wowMul = 1f, fF1, fF2, delDampA;

        public Band(float rate)
        {
            sr = rate;
            invSr = 1f / rate;
            quietLimit = (int)(rate * 4f);
            int ksLen = (int)(rate / 25f) + 8;
            for (int i = 0; i < 3; i++) ksBuf[i] = new float[ksLen];
            int dmax = (int)(rate * 2f) + 2;
            delL = new float[dmax];
            delR = new float[dmax];
            delLen = (int)(rate * 0.5f);

            layerCoef = Glide(2.5f, rate);
            kickDecHard = Decay(0.16f, rate);
            kickDecSoft = Decay(0.2f, rate);
            kickDecC = kickDecHard;
            kickPitchDec = Decay(0.03f, rate);
            snDecay = Decay(0.09f, rate);
            snToneDecay = Decay(0.05f, rate);
            hatDecay = Decay(0.03f, rate);
            brDecay = Decay(0.13f, rate);
            shDecay = Decay(0.045f, rate);
            rdDecay = Decay(0.45f, rate);
            atkFast = Glide(0.0012f, rate);
            atkSoft = Glide(0.004f, rate);
            atkShaker = Glide(0.012f, rate);
            bellModDecay = Decay(0.5f, rate);
            epModDecay = Decay(0.25f, rate);
            glassDecay = Decay(0.12f, rate);
            kalimbaDecay = Decay(0.05f, rate);
            marimbaDecay = Decay(0.03f, rate);
            vibeDecay = Decay(0.15f, rate);
            uprightDecay = Decay(0.07f, rate);
            rhodesDecay = Decay(0.3f, rate);

            pulse.env.Set(0.004f, 0.12f, 0.35f, 0.07f, rate);
        }

        uint NextU() { uint x = rng; x ^= x << 13; x ^= x >> 17; x ^= x << 5; rng = x; return x; }
        float Rand() { return (NextU() >> 8) * (1f / 16777216f); }
        int RandInt(int n) { return n <= 1 ? 0 : (int)(Rand() * n) % n; }
        float Noise() { return Rand() * 2f - 1f; }

        // ---------------------------------------------------------------------------------------
        public void Begin(MusicSong s, int seed, bool fast, bool segue, int ser)
        {
            song = s;
            serial = ser;
            rng = (uint)(seed == 0 ? 1 : seed);
            fastStart = fast;
            outroFlag = false;
            finishFlag = false;

            tonic = s.root;
            padLo = 50 + Mod(s.root - 50, 12);
            bassLo = 33 + Mod(s.root - 33, 12);
            melTonic = padLo + 12;
            padCenter = padLo + 6;

            tempoJitter = 0.97f + Rand() * 0.06f;
            baseStepSamples = sr * 60f / (s.bpm * tempoJitter * 4f);

            // Delay: a dotted eighth, fixed for the whole song (moving it would bend the echoes).
            delLen = Mathf.Clamp((int)(baseStepSamples * 3f), 64, delL.Length - 2);

            // Instrument characters.
            if (s.padWave == 5)
            {
                for (int b = 0; b < 3; b++) padEnv[b].Set(0.004f, 1.4f, 0.18f, 0.35f, sr);
            }
            else
            {
                for (int b = 0; b < 3; b++) padEnv[b].Set(s.padAttack, 1f, 1f, s.padRelease, sr);
            }
            switch (s.bassWave)
            {
                case 1: bass.env.Set(0.05f, 0.6f, 0.8f, 0.35f, sr); break;
                case 2: bass.env.Set(0.006f, 0.28f, 0.4f, 0.1f, sr); break;
                default: bass.env.Set(0.01f, 0.35f, 0.7f, 0.25f, sr); break;
            }
            for (int a = 0; a < 2; a++)
            {
                var av = arps[a];
                switch (s.arpWave)
                {
                    case 1: av.env.Set(0.003f, 0.35f, 0f, 0.25f, sr); break;
                    case 2: av.env.Set(0.002f, 1.2f, 0f, 0.5f, sr); break;
                    case 3: av.env.Set(0.002f, 0.5f, 0f, 0.3f, sr); break;
                    case 4: av.env.Set(0.001f, 4f, 0f, 0.3f, sr); break;
                    default: av.env.Set(0.004f, 0.28f, 0f, 0.2f, sr); break;
                }
            }
            switch (s.leadWave)
            {
                case 1: lead.env.Set(0.005f, 0.9f, 0.25f, 0.4f, sr); lead.glide = 1f; break;
                case 2: lead.env.Set(0.02f, 0.4f, 0.55f, 0.3f, sr); lead.glide = Glide(0.03f, sr); break;
                case 3: lead.env.Set(0.001f, 4f, 0f, 0.3f, sr); lead.glide = 1f; break;
                case 4: lead.env.Set(0.15f, 0.8f, 0.7f, 0.6f, sr); lead.glide = Glide(0.08f, sr); break;
                case 5: lead.env.Set(0.003f, 1.6f, 0f, 0.6f, sr); lead.glide = 1f; break;
                default: lead.env.Set(0.08f, 0.6f, 0.65f, 0.45f, sr); lead.glide = Glide(0.05f, sr); break;
            }
            for (int b = 0; b < 3; b++)
            {
                if (s.bellWave == 1) bells[b].env.Set(1.6f, 3.5f, 0f, 2.5f, sr);
                else bells[b].env.Set(0.002f, 2.4f, 0f, 1.2f, sr);
            }

            PlanSections();
            secIdx = 0; barInSection = 0; barInSong = 0; stepInBar = 0;
            stepLeft = 0f;
            chordCode = int.MinValue;
            arpPos = 0; arpDir = 1; arpCount = 0;
            battleBar = false;
            for (int k = 0; k < NumLayers; k++) { lvl[k] = 0f; lvlTgt[k] = 0f; }
            cueApplied = -2;
            cueBright = cueBrightT = 1f;

            playing = true;
            stopping = false;
            songGain = 0f;
            songGainTarget = 1f;
            songGainRate = 1f / (sr * (fast ? 2.5f : segue ? 10f : 9f));
            GeneratePhrases();
        }

        public void Stop(float seconds)
        {
            if (!playing) return;
            stopping = true;
            songGainTarget = 0f;
            songGainRate = 1f / (sr * Mathf.Max(0.5f, seconds));
        }

        void EndSong()
        {
            playing = false;
            stopping = false;
            songGain = 0f;
            finishFlag = true;
            for (int b = 0; b < 3; b++) padEnv[b].Off();
            bass.env.Off(); pulse.env.Off(); lead.env.Off(); arps[0].env.Off(); arps[1].env.Off();
        }

        // ---------------------------------------------------------------------------------------
        // A random plan that fills a random length inside the song's lenMin..lenMax.
        void PlanSections()
        {
            float barSec = 240f / (song.bpm * tempoJitter);
            float tgt = song.lenMin + Rand() * Mathf.Max(0f, song.lenMax - song.lenMin);
            int tgtBars = (int)(tgt / barSec);
            bool longBars = barSec > 3.8f;
            int outroBars = longBars ? 4 : 8;

            secCount = 0;
            planBars = 0;
            if (!fastStart) AddSection(SecIntro, longBars ? 4 : (Rand() < 0.5f ? 4 : 8));
            AddSection(SecBuild, fastStart || longBars ? 4 : 8);
            int prev = SecBuild, run = 0;
            bool hasFull = false;
            while (secCount < 14)
            {
                int type;
                if (prev == SecBuild || prev == SecBreak) type = prev == SecBreak && Rand() < 0.45f ? SecLift : SecFull;
                else if (run >= 2 || Rand() < 0.6f) type = SecBreak;
                else type = Rand() < 0.3f ? SecLift : SecFull;
                int bars = type == SecBreak ? (Rand() < 0.5f ? 4 : 8) : type == SecLift ? 8 : (Rand() < 0.5f ? 8 : 16);
                if (longBars && bars > 8) bars = 8;
                if (hasFull && planBars + bars + outroBars > tgtBars) break;
                AddSection(type, bars);
                if (type != SecBreak) hasFull = true;
                run = type == SecBreak ? 0 : run + 1;
                prev = type;
            }
            AddSection(SecOutro, outroBars);
        }

        void AddSection(int type, int bars)
        {
            int n = secCount;
            secType[n] = type;
            secBars[n] = bars;
            bool hasAlt = song.altProg != null && song.altProg.Length > 0;
            secAlt[n] = hasAlt && (type == SecBreak ? Rand() < 0.7f : type == SecFull && Rand() < 0.2f);
            secDrop[n] = type != SecIntro && type != SecOutro && Rand() < 0.5f;
            secArp[n] = Rand() < 0.3f ? RandInt(5) : song.arpPattern;
            planBars += bars;
            secCount = n + 1;
        }

        // ---------------------------------------------------------------------------------------
        // Melody: A = a call (busy first bar, a breath in the second); B = an answer whose first bar
        // echoes the call a step or a third away and whose second bar resolves on a long note.
        static readonly int[] AnswerShift = { 0, 2, -2, 1, -1, 4 };

        void GeneratePhrases()
        {
            // A written motif (the title theme) is played as written, every time (2026-12-14).
            if (song.motifA != null)
            {
                FillMotif(phraseA, lenA, song.motifA);
                FillMotif(phraseB, lenB, song.motifB != null ? song.motifB : song.motifA);
                return;
            }
            float dens = song.leadDensity;
            int endA = MakePhrase(phraseA, lenA, 0, 16, dens, 2 + RandInt(5));
            MakePhrase(phraseA, lenA, 16, 32, dens * 0.55f, endA);

            int shift = AnswerShift[RandInt(AnswerShift.Length)];
            int lastDeg = 2;
            for (int i = 0; i < 16; i++)
            {
                lenB[i] = lenA[i];
                if (phraseA[i] == Rest) { phraseB[i] = Rest; continue; }
                int dv = phraseA[i] + shift;
                if (dv < -3) dv = -3; else if (dv > 11) dv = 11;
                phraseB[i] = dv;
                lastDeg = dv;
            }
            MakePhrase(phraseB, lenB, 16, 32, dens * 0.7f, lastDeg);
            for (int i = 31; i >= 16; i--)
            {
                if (phraseB[i] == Rest) continue;
                lenB[i] = 32 - i;   // the answer lands and holds
                break;
            }
        }

        static void FillMotif(int[] notes, int[] lens, int[] motif)
        {
            for (int i = 0; i < 32; i++) { notes[i] = Rest; lens[i] = 0; }
            int st = 0;
            for (int k = 0; k + 1 < motif.Length && st < 32; k += 2)
            {
                int deg = motif[k], len = motif[k + 1];
                if (len < 1) len = 1;
                if (len > 32 - st) len = 32 - st;
                if (deg > -100) { notes[st] = deg; lens[st] = len; }
                st += len;
            }
        }

        int MakePhrase(int[] notes, int[] lens, int from, int to, float dens, int startDeg)
        {
            for (int i = from; i < to; i++) { notes[i] = Rest; lens[i] = 0; }
            int d = startDeg;
            int st = from;
            while (st < to)
            {
                if (Rand() > dens) { st += 4 - (st % 4); continue; }   // rest to the next beat

                float r = Rand();
                int len;
                if (song.jazz) len = r < 0.45f ? 2 : r < 0.7f ? 4 : r < 0.85f ? 6 : 8;   // eighths: they swing
                else len = r < 0.32f ? 4 : r < 0.58f ? 2 : r < 0.78f ? 8 : r < 0.9f ? 6 : 3;
                if (len > to - st) len = to - st;

                float m = Rand();
                int move = m < 0.24f ? -1 : m < 0.48f ? 1 : m < 0.6f ? -2 : m < 0.72f ? 2 : m < 0.8f ? 0 : m < 0.9f ? 3 : -3;
                d += move;
                if (d < -2) d = -2 + (-2 - d);
                if (d > 10) d = 10 - (d - 10);

                notes[st] = d;
                lens[st] = len;
                st += len;
            }
            return d;
        }

        int NoteOfDegree(int deg)
        {
            int oct = deg >= 0 ? deg / 7 : -((6 - deg) / 7);
            int idx = deg - oct * 7;
            return tonic + 12 * oct + song.scale[idx];
        }

        int MelNote(int deg)
        {
            int oct = deg >= 0 ? deg / 7 : -((6 - deg) / 7);
            int idx = deg - oct * 7;
            return Fold(tonic, melTonic) + 12 * oct + song.scale[idx];
        }

        int RootOf(int code)
        {
            if (song.chords != null) return tonic + song.chords[Mod(code, song.chords.Length)][0];
            return NoteOfDegree(code);
        }

        /// The nearest chord tone to a melody note (explicit-chord songs, on strong beats).
        int SnapToChord(int note)
        {
            int best = note, bd = 99;
            for (int k = 0; k < 5; k++)
            {
                int up = Mod(chTones[k] - note, 12);
                if (up < bd) { bd = up; best = note + up; }
                if (12 - up < bd) { bd = 12 - up; best = note + up - 12; }
            }
            return best;
        }

        void SetChord(int code)
        {
            chordCode = code;
            int t0, t1, t2, t3, colour;
            bool octaveTop = false;
            if (song.chords != null)
            {
                int[] c = song.chords[Mod(code, song.chords.Length)];
                chRoot = tonic + c[0];
                t0 = chRoot + c[1]; t1 = chRoot + c[2]; t2 = chRoot + c[3]; t3 = chRoot + c[4];
                chThirdI = 4; chFifthI = 7;
                for (int k = 1; k < c.Length; k++)
                {
                    int iv = c[k] % 12;
                    if (iv == 3 || iv == 4) { chThirdI = iv; break; }
                }
                colour = t3;
            }
            else
            {
                chRoot = NoteOfDegree(code);
                t0 = chRoot;
                t1 = NoteOfDegree(code + 2);
                t2 = NoteOfDegree(code + 4);
                t3 = song.sevenths ? NoteOfDegree(code + 6) : chRoot;
                octaveTop = !song.sevenths;
                chThirdI = Mod(t1 - chRoot, 12);
                chFifthI = Mod(t2 - chRoot, 12);
                colour = NoteOfDegree(code + 8);
            }
            chTones[0] = chRoot; chTones[1] = t0; chTones[2] = t1; chTones[3] = t2; chTones[4] = t3;

            // ---- pad voicing: fold into a window centred on the last chord (smooth voice-leading),
            // then open any half-step inside the voicing into a major seventh ----
            int lo = (int)padCenter - 6;
            voicing[0] = Fold(t0, lo); voicing[1] = Fold(t1, lo); voicing[2] = Fold(t2, lo);
            voicing[3] = octaveTop ? Fold(t0, lo) + 12 : Fold(t3, lo);
            for (int pass = 0; pass < 2; pass++)
                for (int k = 0; k < 4; k++)
                    for (int m = 0; m < 4; m++)
                        if (voicing[m] - voicing[k] == 1) voicing[k] += 12;
            float mean = (voicing[0] + voicing[1] + voicing[2] + voicing[3]) * 0.25f;
            padCenter = Mathf.Clamp(mean, padLo + 3f, padLo + 10f);

            // New chord on the next pad bank; the old one releases underneath it.
            int nb = (padBank + 1) % 3;
            padEnv[padBank].Off();
            padBank = nb;
            for (int k = 0; k < 4; k++) padF[nb * 4 + k] = Hz(voicing[k]);
            padVelT[nb] = 0.85f + 0.15f * Rand();
            padMod[nb] = 1f;
            padEnv[nb].On();

            // Arp: four chord tones over two octaves, sorted.
            int a3 = song.chords != null ? t2 : (song.ninths ? colour : t3);
            arpNotes[0] = Fold(chRoot, padLo + 12);
            arpNotes[1] = Fold(song.chords != null ? t0 : t1, padLo + 12);
            arpNotes[2] = Fold(song.chords != null ? t1 : t2, padLo + 12);
            arpNotes[3] = Fold(a3, padLo + 12);
            for (int i = 1; i < 4; i++)
            {
                int v = arpNotes[i], j = i - 1;
                while (j >= 0 && arpNotes[j] > v) { arpNotes[j + 1] = arpNotes[j]; j--; }
                arpNotes[j + 1] = v;
            }
            for (int i = 0; i < 4; i++) arpNotes[i + 4] = arpNotes[i] + 12;

            bellNotes[0] = Fold(chRoot, padLo + 24);
            bellNotes[1] = Fold(song.chords != null ? t0 : t1, padLo + 24);
            bellNotes[2] = Fold(song.chords != null ? t1 : t2, padLo + 24);
            bellNotes[3] = (song.ninths || song.chords != null) ? Fold(colour, padLo + 24) : Fold(t2, padLo + 24) + 12;
            bellNotes[4] = Fold(chRoot, padLo + 24) + 12;

            airT1 = Hz(Fold(chRoot, padLo + 12));
            airT2 = Hz(Fold(chRoot + 7, padLo + 12));
        }

        float StepLen(int stepIndex)
        {
            float tempo = 1f + 0.07f * inten;
            float k;
            if (song.swing8 > 0.5f)
            {
                // Eighth-note swing: the first eighth of each beat gets `ratio` of the beat.
                float ratio = 0.5f + (song.swing8 - 0.5f) * (1f - inten);
                k = (stepIndex & 2) == 0 ? 2f * ratio : 2f * (1f - ratio);
            }
            else
            {
                float sw = song.swing * (1f - inten);
                k = (stepIndex & 1) == 0 ? 1f + sw : 1f - sw;
            }
            return baseStepSamples * k / tempo;
        }

        int[] ProgNow()
        {
            if (battleBar && song.battleProg != null && song.battleProg.Length > 0) return song.battleProg;
            if (secAlt[secIdx] && song.altProg != null && song.altProg.Length > 0) return song.altProg;
            return song.prog;
        }

        int CodeAt(int barSong, int barSec)
        {
            // The genesis cue: the nebula hovers on altProg, the formed system walks prog, and the reveal
            // holds the tonic (2026-12-14).
            if (IsCue)
            {
                if (cueApplied >= 4) return 0;
                int[] cp = cueApplied <= 0 ? song.altProg : song.prog;
                return cp[(barSong / Mathf.Max(1, song.barsPerChord)) % cp.Length];
            }
            int[] pr = ProgNow();
            bool alt = pr == song.altProg;
            int bpc = Mathf.Max(1, song.barsPerChord);
            return pr[((alt ? barSec : barSong) / bpc) % pr.Length];
        }

        // ---------------------------------------------------------------------------------------
        // One sixteenth note. Returns false if the song just ended.
        bool Step()
        {
            if (stepInBar == 0 && !BarStart()) return false;
            int s = stepInBar;
            float I = inten;
            int stepSamples = (int)baseStepSamples;

            // Outro fade follows the position in the outro, reaching zero on its last step.
            if (secType[secIdx] == SecOutro && !stopping)
            {
                float total = secBars[secIdx] * 16f;
                float done = barInSection * 16f + s + 1f;
                songGainTarget = Mathf.Clamp01(1f - done / total);
                songGainRate = 1f / (sr * 3f);
            }

            BassStep(s, stepSamples);

            // ---- battle pulse (on the chord root: key-aware) ----
            if (lvl[6] > 0.01f || lvlTgt[6] > 0.01f)
            {
                bool sixteenths = I > 0.8f;
                if (sixteenths || (s & 1) == 0)
                {
                    int pn = Fold(chRoot, bassLo) + ((s & 3) == 2 ? 12 : 0);
                    pulse.Trigger(Hz(pn), (int)(stepSamples * 1.1f));
                    pulse.mod = (s & 3) == 0 ? 1f : 0.6f;
                }
            }

            // ---- Rhodes comping ----
            if (song.padWave == 5 && ((compMask >> s) & 1) != 0 && !(s == 0 && chordFresh) && lvl[0] > 0.01f)
            {
                padEnv[padBank].On();
                padMod[padBank] = 0.6f + 0.4f * Rand();
                padVelT[padBank] = 0.6f + 0.35f * Rand();
            }

            // ---- arp ----
            int rate = song.arpRate;
            if (battleBar && rate > 1) rate /= 2;
            if (rate < 1) rate = 1;
            if (s % rate == 0 && lvl[2] > 0.01f && (battleBar || Rand() > 0.12f))
            {
                int idx;
                switch (secArp[secIdx])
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
                int ai = arpNext;
                arpNext = 1 - arpNext;
                var av = arps[ai];
                float ahz = Hz(arpNotes[idx]);
                int aw = song.arpWave;
                if (aw == 4) KsPluck(ai, ahz, 0.5f, 1.6f);
                float gateSteps = aw >= 2 ? rate * 3f : rate * 0.6f;
                av.Trigger(ahz, (int)(gateSteps * stepSamples));
                av.pan = 0.5f + 0.35f * Sin01(Wrap(lfoB * 3f));
            }

            // ---- lead: A B A' B' ----
            if (lvlTgt[3] > 0.02f || lvl[3] > 0.02f)
            {
                int which = (barInSection >> 1) & 3;
                bool useB = which == 1 || which == 3;
                int[] ph = useB ? phraseB : phraseA;
                int[] ln = useB ? lenB : lenA;
                int pi = ((barInSection & 1) * 16) + s;
                int deg = ph[pi];
                if (deg != Rest)
                {
                    bool written = song.motifA != null;   // a written motif: no variation, no snapping
                    if (!written && which >= 2 && Rand() < 0.2f) deg += Rand() < 0.5f ? -1 : 1;   // second time round: small variations
                    int note;
                    if (written) note = MelNote(deg);
                    else if (song.chords == null)
                    {
                        if ((s & 7) == 0)
                        {
                            int rel = Mod(deg - chordCode, 7);
                            if (rel == 1 || rel == 3 || rel == 5) deg -= 1;
                            else if (rel == 6 && !song.sevenths) deg += 1;
                        }
                        note = MelNote(deg);
                    }
                    else
                    {
                        note = MelNote(deg);
                        if ((s & 7) == 0 || ((s & 3) == 0 && Rand() < 0.5f)) note = SnapToChord(note);
                    }
                    int lw = song.leadWave;
                    int lsteps = ln[pi];
                    if ((lw == 3 || lw == 5) && lsteps < 6) lsteps = 6;   // plucked / struck: let it ring
                    if (lw == 3) KsPluck(2, Hz(note), 0.35f, 2.2f);
                    lead.Trigger(Hz(note), (int)(lsteps * stepSamples * 0.92f));
                }
            }

            // ---- bells ----
            if ((s & 1) == 0 && lvl[4] > 0.02f)
            {
                float p = song.bellDensity * 0.07f * lvlTgt[4] * (1f - 0.5f * I);
                if (song.bellWave == 1) p *= 0.35f;   // swells are long: fewer of them
                if (Rand() < p)
                {
                    var b = bells[bellNext];
                    bellNext = (bellNext + 1) % bells.Length;
                    b.pan = 0.2f + Rand() * 0.6f;
                    int bn = bellNotes[RandInt(5)];
                    if (song.bellWave == 1) bn -= 12;
                    b.Trigger(Hz(bn), song.bellWave == 1 ? stepSamples * 16 : stepSamples * 2);
                }
            }

            // ---- drums ----
            if (lvl[5] > 0.01f || lvlTgt[5] > 0.01f) DrumStep(s, I);

            stepInBar++;
            if (stepInBar >= 16) { stepInBar = 0; barInSection++; barInSong++; }
            return true;
        }

        int Approach()
        {
            int target = Fold(nextRoot, bassLo);
            float r = Rand();
            if (r < 0.4f) return target - 1;       // chromatic from below
            if (r < 0.75f) return target + 1;      // chromatic from above
            return Fold(target + 7, bassLo);       // its fifth
        }

        void BassStep(int s, int stepSamples)
        {
            if (lvl[1] <= 0.01f) return;
            int pat = song.bassPattern;
            if (pat < 0 || pat >= BassPatterns.Length) pat = 0;
            int bl = Fold(chRoot, bassLo);
            switch (pat)
            {
                case 5:   // drone: once per chord, held to the next
                    if (s == 0 && (chordFresh || !bass.env.Active))
                        bass.Trigger(Hz(bl), (Mathf.Max(1, song.barsPerChord) * 16 - 1) * stepSamples);
                    break;
                case 7:   // jazz walk: chord tones on 1 and 3, passing notes on 2, an approach on 4
                    if ((s & 3) == 0)
                    {
                        int wn;
                        float wr = Rand();
                        if (s == 0) wn = bl;
                        else if (s == 4) wn = wr < 0.45f ? Fold(bl + chThirdI, bassLo) : wr < 0.75f ? bl + 2 : Fold(bl + chFifthI, bassLo);
                        else if (s == 8) wn = wr < 0.6f ? Fold(bl + chFifthI, bassLo) : wr < 0.85f ? bl + 12 : Fold(bl + chThirdI, bassLo);
                        else wn = Approach();
                        bass.Trigger(Hz(wn), (int)(BassGate[7] * stepSamples));
                    }
                    break;
                case 8:   // ballad two-feel, with the odd approach note on the swung "and" of 4
                    if (s == 0) bass.Trigger(Hz(bl), (int)(BassGate[8] * stepSamples));
                    else if (s == 8) bass.Trigger(Hz(Rand() < 0.7f ? Fold(bl + chFifthI, bassLo) : Fold(bl + chThirdI, bassLo)), (int)(5.5f * stepSamples));
                    else if (s == 14 && Rand() < 0.35f) bass.Trigger(Hz(Approach()), (int)(1.6f * stepSamples));
                    break;
                default:
                    int code = BassPatterns[pat][s];
                    if (code >= 0)
                    {
                        int bnote = code == 1 ? Fold(bl + chFifthI, bassLo) : code == 3 ? Fold(bl + chThirdI, bassLo) : bl;
                        if (code == 2) bnote += 12;
                        bass.Trigger(Hz(bnote), (int)(BassGate[pat] * stepSamples));
                    }
                    break;
            }
        }

        void HitKick(float v, bool soft)
        {
            if (v > kickTgt) kickTgt = v;
            kickPitch = 1f;
            kickBase = soft ? 48f : 45f;
            kickRange = soft ? 55f : 95f;
            kickDecC = soft ? kickDecSoft : kickDecHard;
        }

        void DrumStep(int s, float I)
        {
            bool drop = secDrop[secIdx] && barInSection == secBars[secIdx] - 1;   // a drop-out bar
            if (battleBar)
            {
                bool bk = I > 0.75f ? (s & 3) == 0 || s == 14 : s == 0 || s == 8 || s == 10;
                bool bs = s == 4 || s == 12 || (I > 0.7f && barInSection % 4 == 3 && s >= 13);
                if (bk) HitKick(1f, false);
                if (bs) { snAmp = 0.9f; snTone = 0.9f; }
                hatAmp = ((s & 1) == 0 ? 1f : 0.55f) * (0.8f + 0.2f * Rand());
                return;
            }
            switch (song.drumKit)
            {
                case 1:   // lo-fi: soft kick, brush, shaker
                    if (!drop)
                    {
                        if (s == 0 || s == 10 || (s == 7 && kickVarA) || (s == 14 && kickVarB)) HitKick(s == 0 ? 0.9f : 0.7f, true);
                        if (s == 4 || s == 12) brTgt = 0.55f + 0.1f * Rand();
                        else if ((s == 9 || s == 15) && Rand() < 0.25f) brTgt = 0.18f;
                    }
                    if ((s & 1) == 0) shTgt = ((s & 3) == 2 ? 0.7f : 0.4f) * (0.85f + 0.15f * Rand());
                    else if (Rand() < 0.15f) shTgt = 0.22f;
                    break;
                case 2:   // jazz: ride "ding, ding-da", brush on 2 and 4, feathered kick
                    if ((s & 3) == 0) rdTgt = (s == 4 || s == 12 ? 0.8f : 0.62f) * (0.9f + 0.1f * Rand());
                    else if ((s == 6 || s == 14) && (song.bpm >= 80f || Rand() < 0.5f)) rdTgt = 0.5f;
                    if (!drop)
                    {
                        if (s == 4 || s == 12) brTgt = 0.35f + 0.08f * Rand();
                        else if ((s == 10 && Rand() < 0.2f) || (s == 2 && Rand() < 0.1f)) brTgt = 0.14f;
                        if (s == 0) HitKick(0.4f, true);
                        else if (s == 8 && Rand() < 0.6f) HitKick(0.25f, true);
                    }
                    break;
                default:  // synth
                    if (!drop)
                    {
                        if (s == 0 || s == 10 || (s == 8 && Rand() < 0.3f)) HitKick(1f, false);
                        if (s == 4 || s == 12) { snAmp = 0.45f; snTone = 0.45f; }
                    }
                    if ((s & 1) == 0) hatAmp = ((s & 3) == 0 ? 0.8f : 0.55f) * (0.8f + 0.2f * Rand());
                    break;
            }
        }

        bool BarStart()
        {
            if (barInSection >= secBars[secIdx])
            {
                secIdx++;
                barInSection = 0;
                if (secIdx >= secCount) { EndSong(); return false; }

                // A battle is still going as the song reaches its outro: keep playing instead.
                if (secType[secIdx] == SecOutro && inten > 0.3f && !stopping)
                {
                    secIdx--;
                    secType[secIdx] = SecFull;
                    secBars[secIdx] = 8;
                    secDrop[secIdx] = false;
                }
                GeneratePhrases();
                if (secType[secIdx] == SecOutro) outroFlag = true;
            }

            // Battle latch, with hysteresis so it doesn't flap at the threshold.
            if (!battleBar && inten > 0.5f) battleBar = true;
            else if (battleBar && inten < 0.3f) battleBar = false;

            // Section mix + battle overlay.
            int t = secType[secIdx];
            float I = inten;
            float bt = Smooth(0.2f, 0.65f, I);
            lvlTgt[0] = SecMix[t, 0] * song.padLevel;
            lvlTgt[1] = Mathf.Max(SecMix[t, 1] * song.bassLevel, 0.7f * bt);
            lvlTgt[2] = Mathf.Max(SecMix[t, 2] * song.arpLevel, 0.75f * bt);
            lvlTgt[3] = SecMix[t, 3] * song.leadLevel * (1f - 0.5f * Smooth(0.5f, 1f, I));
            lvlTgt[4] = SecMix[t, 4] * song.bellLevel * (1f - 0.4f * bt);
            lvlTgt[5] = Mathf.Max(SecMix[t, 5] * song.drumBase, Smooth(0.15f, 0.6f, I));
            lvlTgt[6] = Smooth(0.25f, 0.7f, I);
            lvlTgt[7] = SecMix[t, 6] * (1f - 0.6f * bt);
            if (IsCue) ApplyCueLevels();

            // Chord.
            int code = CodeAt(barInSong, barInSection);
            chordFresh = false;
            if (code != chordCode) { SetChord(code); chordFresh = true; }
            nextRoot = RootOf(CodeAt(barInSong + 1, barInSection + 1));

            // Per-bar choices.
            kickVarA = Rand() < 0.35f;
            kickVarB = Rand() < 0.2f;
            if (song.padWave == 5)
                compMask = song.bpm < 80f ? CompBallad[RandInt(CompBallad.Length)] : CompSwing[RandInt(CompSwing.Length)];
            return true;
        }

        // ---------------------------------------------------------------------------------------
        // Karplus-Strong: a noise burst circulating in a tuned, gently damped delay line.
        void KsPluck(int k, float hz, float bright, float t60)
        {
            var buf = ksBuf[k];
            int n = buf.Length;
            float f = Mathf.Max(30f, hz);
            float d = sr / f - 0.5f;               // the averaging filter adds half a sample
            if (d > n - 4) d = n - 4;
            if (d < 2f) d = 2f;
            ksD[k] = d;
            ksG[k] = Mathf.Pow(10f, -3f / (f * t60));   // per-trip loss for a T60 of t60 seconds
            int len = (int)d + 2;
            int w = ksW[k];
            float lp = 0f, sum = 0f;
            for (int j = 0; j < len; j++)
            {
                lp += (Noise() - lp) * bright;
                int ix = w - len + j; if (ix < 0) ix += n;
                buf[ix] = buf[ix] * 0.2f + lp;
                sum += lp;
            }
            float mean = sum / len;                  // no DC in the excitation
            for (int j = 0; j < len; j++)
            {
                int ix = w - len + j; if (ix < 0) ix += n;
                buf[ix] -= mean;
            }
        }

        float KsTick(int k)
        {
            var buf = ksBuf[k];
            int n = buf.Length;
            int w = ksW[k];
            float rp = w - ksD[k];
            if (rp < 0f) rp += n;
            int i0 = (int)rp;
            if (i0 >= n) i0 -= n;
            float fr = rp - (int)rp;
            int i1 = i0 + 1; if (i1 >= n) i1 = 0;
            float y = buf[i0] + (buf[i1] - buf[i0]) * fr;
            float outv = Dn(0.5f * (y + ksPrev[k]) * ksG[k]);
            ksPrev[k] = y;
            buf[w] = outv;
            w++; if (w >= n) w = 0;
            ksW[k] = w;
            return outv;
        }

        // ---------------------------------------------------------------------------------------
        // Block-rate parameters, and whether this band still makes any sound.
        /// The genesis cue's mix for the current stage, over the section plan's (drums/pulse untouched).
        void ApplyCueLevels()
        {
            int st = cueApplied < 0 ? 0 : (cueApplied > 4 ? 4 : cueApplied);
            lvlTgt[0] = CueMix[st, 0] * song.padLevel;
            lvlTgt[1] = CueMix[st, 1] * song.bassLevel;
            lvlTgt[2] = CueMix[st, 2] * song.arpLevel;
            lvlTgt[3] = CueMix[st, 3] * song.leadLevel;
            lvlTgt[4] = CueMix[st, 4] * song.bellLevel;
            lvlTgt[7] = CueMix[st, 5];
            cueBrightT = CueMix[st, 6];
        }

        public void Block(int frames, float I)
        {
            if (song == null) return;
            float inc = frames * invSr;

            // A new genesis stage lands at once (not on the next bar, which is ~4 s away at 64 bpm); the
            // reveal also swaps straight onto the tonic chord.
            if (IsCue && playing && cueStage != cueApplied)
            {
                cueApplied = cueStage;
                ApplyCueLevels();
                if (cueApplied >= 4 && chordCode != 0) SetChord(0);
            }
            if (IsCue) cueBright += (cueBrightT - cueBright) * Mathf.Min(1f, inc * 0.8f);
            else cueBright = 1f;
            lfoA = Wrap(lfoA + inc * 0.031f);
            lfoB = Wrap(lfoB + inc * 0.11f);
            lfoC = Wrap(lfoC + inc * 0.047f);
            lfoW = Wrap(lfoW + inc * 0.55f);
            float sA = Sin01(lfoA), sC = Sin01(lfoC);

            float padCut = song.padBright * cueBright * (1f + Mathf.Clamp(song.padSweep, 0f, 0.8f) * sA) * (1f + 1.3f * I);
            padA = Mathf.Min(0.95f, 6.2831853f * padCut * invSr);
            detune = (0.0022f + 0.0012f * (sC * 0.5f + 0.5f)) * (song.padWave == 3 ? 1.8f : song.padWave == 5 ? 0.4f : 1f);
            breath = 0.88f + 0.12f * Sin01(Wrap(lfoB * 0.5f));
            arpA = Mathf.Min(0.95f, 6.2831853f * 2200f * (1f + I) * invSr);
            leadA = Mathf.Min(0.95f, 6.2831853f * (song.leadWave == 4 ? 1800f : 2600f) * invSr);
            delDampA = Mathf.Min(0.95f, 6.2831853f * 2500f * invSr);
            wowMul = 1f + song.wow * Sin01(lfoW);

            // Choir vowels drift between "oo" and "ah".
            float vowel = 0.5f + 0.5f * Sin01(Wrap(lfoA * 1.7f + 0.2f));
            fF1 = 2f * Mathf.Sin(Mathf.PI * Mathf.Lerp(380f, 720f, vowel) * invSr);
            fF2 = 2f * Mathf.Sin(Mathf.PI * Mathf.Lerp(820f, 1180f, vowel) * invSr);

            // Air: band-passes glide to the chord's root and fifth; a slow swell, a slow drift in space.
            airHz1 += (airT1 - airHz1) * 0.05f;
            airHz2 += (airT2 - airHz2) * 0.05f;
            aF1 = 2f * Mathf.Sin(Mathf.PI * airHz1 * invSr);
            aF2 = 2f * Mathf.Sin(Mathf.PI * airHz2 * invSr);
            airSwell = 0.55f + 0.45f * sC;
            airPan = 0.5f + 0.3f * Sin01(Wrap(lfoB * 0.37f + 0.6f));

            bool any = padEnv[0].Active || padEnv[1].Active || padEnv[2].Active || bass.env.Active || pulse.env.Active
                || arps[0].env.Active || arps[1].env.Active || lead.env.Active
                || bells[0].env.Active || bells[1].env.Active || bells[2].env.Active
                || kickTgt > 0.0001f || kickLvl > 0.0001f || snAmp > 0.0001f || hatAmp > 0.0001f
                || brLvl > 0.0001f || shLvl > 0.0001f || rdLvl > 0.0001f || lvl[7] * songGain > 0.0001f;
            voicesActive = any;
            if (playing || any) quiet = 0;
            else if (quiet < int.MaxValue / 2) quiet += frames;

            // Keep decaying filter states out of the denormal range.
            padLpL1 = Dn(padLpL1); padLpL2 = Dn(padLpL2); padLpR1 = Dn(padLpR1); padLpR2 = Dn(padLpR2);
            fL1lo = Dn(fL1lo); fL1bp = Dn(fL1bp); fL2lo = Dn(fL2lo); fL2bp = Dn(fL2bp);
            fR1lo = Dn(fR1lo); fR1bp = Dn(fR1bp); fR2lo = Dn(fR2lo); fR2bp = Dn(fR2bp);
            delFbLpL = Dn(delFbLpL); delFbLpR = Dn(delFbLpR);
            for (int k = 0; k < 3; k++) ksPrev[k] = Dn(ksPrev[k]);
            for (int a = 0; a < 2; a++) { arps[a].lp1 = Dn(arps[a].lp1); arps[a].mod = Dn(arps[a].mod); }
            for (int b = 0; b < 3; b++) { bells[b].mod = Dn(bells[b].mod); padMod[b] = Dn(padMod[b]); }
            lead.lp1 = Dn(lead.lp1); lead.mod = Dn(lead.mod); bass.mod = Dn(bass.mod);
            pulse.lp1 = Dn(pulse.lp1); pulse.lp2 = Dn(pulse.lp2);
        }

        // ---------------------------------------------------------------------------------------
        // One sample: sequencer, voices, echo. Adds into the director's mix and reverb send.
        public void Render(float I, ref float outL, ref float outR, ref float outRev)
        {
            if (song == null) return;
            inten = I;

            // ---- sequencer ----
            if (playing)
            {
                stepLeft -= 1f;
                if (stepLeft <= 0f)
                {
                    int stepNow = stepInBar;
                    if (Step()) stepLeft += StepLen(stepNow);
                }
                if (playing)
                {
                    songGain = Mathf.MoveTowards(songGain, songGainTarget, songGainRate);
                    if (stopping && songGain <= 0.0001f) EndSong();
                }
            }
            for (int k = 0; k < NumLayers; k++) lvl[k] += (lvlTgt[k] - lvl[k]) * layerCoef;

            float g = songGain;
            int pw = song.padWave;

            // ---- pad ----
            float pL = 0f, pR = 0f;
            for (int b = 0; b < 3; b++)
            {
                var env = padEnv[b];
                if (!env.Active) continue;
                padVel[b] += (padVelT[b] - padVel[b]) * atkSoft;
                float pe = env.Next() * lvl[0] * g * breath * 0.16f * padVel[b];
                float pm = 0f;
                if (pw == 5) { padMod[b] *= rhodesDecay; pm = 0.25f + 0.9f * padMod[b]; }
                for (int v = 0; v < 4; v++)
                {
                    int vi = b * 4 + v;
                    float f = padF[vi] * wowMul;
                    float dt1 = f * (1f + detune) * invSr, dt2 = f * (1f - detune) * invSr;
                    float pa = padP[vi * 2] + dt1; if (pa >= 1f) pa -= 1f; padP[vi * 2] = pa;
                    float pb = padP[vi * 2 + 1] + dt2; if (pb >= 1f) pb -= 1f; padP[vi * 2 + 1] = pb;
                    float o;
                    switch (pw)
                    {
                        case 1: o = (Tri(pa) + Tri(pb)) * 0.8f; break;
                        case 2: o = Sin01(pa) + Sin01(pb) + 0.35f * (Sin01(Wrap(pa * 2f)) + Sin01(Wrap(pb * 2f))); break;
                        case 4: o = (Sin01(pa) + Sin01(pb)) * 0.85f + (Saw(pa, dt1) + Saw(pb, dt2)) * 0.22f; break;
                        case 5:
                            o = (Sin01(Wrap(pa + pm * 0.16f * Sin01(pa))) + Sin01(Wrap(pb + pm * 0.16f * Sin01(pb)))) * 0.6f
                                + 0.08f * padMod[b] * Sin01(Wrap(pa * 7f));
                            break;
                        default: o = (Saw(pa, dt1) + Saw(pb, dt2)) * 0.6f; break;   // 0 and the choir's source
                    }
                    o *= pe;
                    float pan = (v & 1) == 0 ? 0.3f + v * 0.05f : 0.7f - v * 0.05f;
                    pL += o * (1f - pan);
                    pR += o * pan;
                }
            }
            if (pw == 3)
            {
                // Choir: two vowel formants per side (Chamberlin state-variable band-passes).
                const float fq = 0.18f;
                fL1lo += fF1 * fL1bp; float hL1 = pL - fL1lo - fq * fL1bp; fL1bp += fF1 * hL1;
                fL2lo += fF2 * fL2bp; float hL2 = pL - fL2lo - fq * fL2bp; fL2bp += fF2 * hL2;
                fR1lo += fF1 * fR1bp; float hR1 = pR - fR1lo - fq * fR1bp; fR1bp += fF1 * hR1;
                fR2lo += fF2 * fR2bp; float hR2 = pR - fR2lo - fq * fR2bp; fR2bp += fF2 * hR2;
                pL = (fL1bp + 0.7f * fL2bp) * fq * 2.5f + pL * 0.15f;
                pR = (fR1bp + 0.7f * fR2bp) * fq * 2.5f + pR * 0.15f;
            }
            padLpL1 += (pL - padLpL1) * padA; padLpL2 += (padLpL1 - padLpL2) * padA;
            padLpR1 += (pR - padLpR1) * padA; padLpR2 += (padLpR1 - padLpR2) * padA;
            float mL = padLpL2, mR = padLpR2;
            float rv = (mL + mR) * (pw == 5 ? 0.35f : 0.55f);
            float dl = (mL + mR) * 0.12f;

            // ---- bass ----
            if (bass.env.Active)
            {
                float be = bass.Tick();
                bass.p1 += bass.freq * invSr; if (bass.p1 >= 1f) bass.p1 -= 1f;
                float bo;
                if (song.bassWave == 2)
                {
                    bass.mod *= uprightDecay;   // the pluck: a brief brightness at the onset
                    bo = Sin01(Wrap(bass.p1 + (0.06f + 0.22f * bass.mod) * Sin01(bass.p1))) + 0.2f * Sin01(Wrap(bass.p1 * 2f));
                }
                else if (song.bassWave == 1) bo = Sin01(bass.p1) + 0.08f * Sin01(Wrap(bass.p1 * 2f));
                else bo = Sin01(bass.p1) + 0.28f * Sin01(Wrap(bass.p1 * 2f));
                bo = SoftClip(bo * 1.2f) * be * lvl[1] * g * 0.3f;
                mL += bo; mR += bo;
                rv += bo * 0.05f;
            }

            // ---- battle pulse ----
            if (pulse.env.Active)
            {
                float ue = pulse.Tick();
                float ud = pulse.freq * invSr;
                pulse.p1 += ud; if (pulse.p1 >= 1f) pulse.p1 -= 1f;
                float uo = Saw(pulse.p1, ud);
                float cut = 180f + 1600f * ue * pulse.mod * (0.4f + 0.6f * I);
                float ua = Mathf.Min(0.95f, 6.2831853f * cut * invSr);
                pulse.lp1 += (uo - pulse.lp1) * ua; pulse.lp2 += (pulse.lp1 - pulse.lp2) * ua;
                uo = pulse.lp2 * ue * lvl[6] * g * 0.22f;
                mL += uo; mR += uo;
                rv += uo * 0.1f; dl += uo * 0.08f;
            }

            // ---- arp (2 voices) ----
            int aw = song.arpWave;
            for (int a = 0; a < 2; a++)
            {
                var av = arps[a];
                if (!av.env.Active) continue;
                float ae = av.Tick();
                float af = av.freq * wowMul;
                av.p1 += af * invSr; if (av.p1 >= 1f) av.p1 -= 1f;
                float ao;
                switch (aw)
                {
                    case 1:   // glass: a sine with a quick shimmer of 4th-harmonic FM
                        av.mod *= glassDecay;
                        ao = Sin01(Wrap(av.p1 + 0.12f * av.mod * Sin01(Wrap(av.p1 * 4f))));
                        break;
                    case 2:   // kalimba: sine + a fast-fading inharmonic tine partial
                        av.mod *= kalimbaDecay;
                        av.p2 += af * 5.4f * invSr; if (av.p2 >= 1f) av.p2 -= 1f;
                        ao = Sin01(av.p1) + 0.22f * av.mod * Sin01(av.p2);
                        break;
                    case 3:   // marimba: sine + a very short 4th-harmonic knock
                        av.mod *= marimbaDecay;
                        ao = Sin01(av.p1) + 0.3f * av.mod * Sin01(Wrap(av.p1 * 4f));
                        break;
                    case 4:   // plucked string
                        ao = KsTick(a) * 2.2f;
                        break;
                    default:
                        ao = Tri(av.p1) * 0.6f + Sin01(av.p1) * 0.4f;
                        av.lp1 += (ao - av.lp1) * arpA;
                        ao = av.lp1;
                        break;
                }
                ao *= ae * lvl[2] * g * 0.11f;
                mL += ao * (1f - av.pan); mR += ao * av.pan;
                rv += ao * 0.3f; dl += ao * 0.6f;
            }

            // ---- lead ----
            if (lead.env.Active)
            {
                float le = lead.Tick();
                int lw = song.leadWave;
                lead.p2 += 5.2f * invSr; if (lead.p2 >= 1f) lead.p2 -= 1f;   // vibrato / tremolo phase
                float vibDepth = lw == 4 ? 0.006f : (lw == 5 || lw == 3) ? 0f : 0.004f;
                float vib = 1f + vibDepth * Sin01(lead.p2) * (1f - lead.mod);
                float lf = lead.freq * vib * wowMul;
                float ld = lf * invSr;
                lead.p1 += ld; if (lead.p1 >= 1f) lead.p1 -= 1f;
                float lo;
                switch (lw)
                {
                    case 1:
                        lead.mod *= epModDecay;
                        lo = Sin01(Wrap(lead.p1 + 0.18f * (0.3f + lead.mod) * Sin01(lead.p1)));
                        break;
                    case 2:
                        lead.mod *= epModDecay;
                        lo = Square(lead.p1, ld) * 0.45f;
                        lead.lp1 += (lo - lead.lp1) * leadA;
                        lo = lead.lp1;
                        break;
                    case 3:
                        lead.mod *= epModDecay;
                        lo = KsTick(2) * 2.2f;
                        break;
                    case 4:   // "ooh": soft harmonics, breath, slower vibrato onset
                        lead.mod *= bellModDecay;
                        lo = Sin01(lead.p1) + 0.3f * Sin01(Wrap(lead.p1 * 2f)) + 0.1f * Sin01(Wrap(lead.p1 * 3f)) + 0.02f * Noise();
                        lead.lp1 += (lo - lead.lp1) * leadA;
                        lo = lead.lp1 * 0.85f;
                        break;
                    case 5:   // vibraphone: bar + a quick 4th partial, motor tremolo
                        lead.mod *= vibeDecay;
                        lo = (Sin01(lead.p1) + 0.25f * lead.mod * Sin01(Wrap(lead.p1 * 4f))) * (0.89f - 0.11f * Sin01(lead.p2));
                        break;
                    default:
                        lead.mod *= bellModDecay;
                        lo = Sin01(lead.p1) + 0.12f * Sin01(Wrap(lead.p1 * 2f)) + 0.015f * Noise();
                        break;
                }
                lo *= le * lvl[3] * g * 0.12f;
                mL += lo * 0.55f; mR += lo * 0.45f;
                rv += lo * 0.45f; dl += lo * 0.35f;
            }

            // ---- bells / swells ----
            bool swell = song.bellWave == 1;
            for (int b = 0; b < 3; b++)
            {
                var bv = bells[b];
                if (!bv.env.Active) continue;
                float ee = bv.Tick();
                bv.mod *= bellModDecay;
                bv.p1 += bv.freq * invSr; if (bv.p1 >= 1f) bv.p1 -= 1f;
                bv.p2 += bv.freq * (swell ? 1.41f : 3.5f) * invSr; if (bv.p2 >= 1f) bv.p2 -= 1f;
                float index = swell ? 0.35f * (0.4f + 0.6f * ee) : 0.3f * bv.mod;
                float eo = Sin01(Wrap(bv.p1 + index * Sin01(bv.p2))) * ee * lvl[4] * g * (swell ? 0.075f : 0.06f);
                mL += eo * (1f - bv.pan); mR += eo * bv.pan;
                rv += eo * 0.7f; dl += eo * 0.5f;
            }

            // ---- air ----
            float airAmt = lvl[7] * g * song.airLevel;
            if (airAmt > 0.00002f)
            {
                float an = Noise();
                const float aq = 0.06f;
                a1lo += aF1 * a1bp; float ah1 = an - a1lo - aq * a1bp; a1bp += aF1 * ah1;
                a2lo += aF2 * a2bp; float ah2 = an - a2lo - aq * a2bp; a2bp += aF2 * ah2;
                brthA += (an - brthA) * 0.2f; brthB += (an - brthB) * 0.03f;
                float xo = ((a1bp + 0.7f * a2bp) * 0.5f + (brthA - brthB) * 0.5f) * airAmt * airSwell * 0.12f;
                mL += xo * (1f - airPan); mR += xo * airPan;
                rv += xo * 0.8f;
            }

            // ---- drums ----
            float dlv = lvl[5] * g;
            if (kickTgt > 0.00005f || kickLvl > 0.00005f)
            {
                kickTgt *= kickDecC;
                kickLvl += (kickTgt - kickLvl) * atkFast;
                kickPitch *= kickPitchDec;
                float kf = kickBase + kickRange * kickPitch;
                kickPhase += kf * invSr; if (kickPhase >= 1f) kickPhase -= 1f;
                float ko = Sin01(kickPhase) * kickLvl * dlv * 0.32f;
                mL += ko; mR += ko; rv += ko * 0.05f;
            }
            if (snAmp > 0.0001f || snTone > 0.0001f)
            {
                snAmp *= snDecay;
                snTone *= snToneDecay;
                float sn = Noise();
                snLp1 += (sn - snLp1) * 0.45f;
                snLp2 += (sn - snLp2) * 0.08f;
                snPhase += 185f * invSr; if (snPhase >= 1f) snPhase -= 1f;
                float so = ((snLp1 - snLp2) * snAmp + Sin01(snPhase) * snTone * 0.5f) * dlv * 0.14f;
                mL += so * 0.48f; mR += so * 0.52f; rv += so * 0.25f;
            }
            if (hatAmp > 0.0001f)
            {
                hatAmp *= hatDecay;
                float hn = Noise();
                hatLp += (hn - hatLp) * 0.3f;
                float ho = (hn - hatLp) * hatAmp * dlv * 0.05f;
                mL += ho * 0.4f; mR += ho * 0.6f; rv += ho * 0.1f;
            }
            if (brTgt > 0.00005f || brLvl > 0.00005f)
            {
                brTgt *= brDecay;
                brLvl += (brTgt - brLvl) * atkSoft;
                float rn = Noise();
                brLp1 += (rn - brLp1) * 0.35f;
                brLp2 += (rn - brLp2) * 0.04f;
                float ro = (brLp1 - brLp2) * brLvl * dlv * 0.12f;
                mL += ro * 0.45f; mR += ro * 0.55f; rv += ro * 0.3f;
            }
            if (shTgt > 0.00005f || shLvl > 0.00005f)
            {
                shTgt *= shDecay;
                shLvl += (shTgt - shLvl) * atkShaker;
                float qn = Noise();
                shLp += (qn - shLp) * 0.55f;
                float qo = (qn - shLp) * shLvl * dlv * 0.05f;
                mL += qo * 0.6f; mR += qo * 0.4f; rv += qo * 0.1f;
            }
            if (rdTgt > 0.00005f || rdLvl > 0.00005f)
            {
                rdTgt *= rdDecay;
                rdLvl += (rdTgt - rdLvl) * atkFast;
                float cn = Noise();
                rdLp += (cn - rdLp) * 0.6f;
                rdP1 += 3170f * invSr; if (rdP1 >= 1f) rdP1 -= 1f;
                rdP2 += 4660f * invSr; if (rdP2 >= 1f) rdP2 -= 1f;
                float ring = Sin01(Wrap(rdP1 + 0.9f * Sin01(rdP2)));
                float co = ((cn - rdLp) * 0.7f + ring * 0.18f) * rdLvl * dlv * 0.045f;
                mL += co * 0.35f; mR += co * 0.65f; rv += co * 0.2f;
            }

            // ---- ping-pong delay ----
            int rd = delPos - delLen; if (rd < 0) rd += delL.Length;
            float yl = delL[rd], yr = delR[rd];
            delFbLpL += (yr - delFbLpL) * delDampA;
            delFbLpR += (yl - delFbLpR) * delDampA;
            delL[delPos] = Dn(dl + delFbLpL * 0.42f);
            delR[delPos] = Dn(delFbLpR * 0.42f);
            delPos++; if (delPos >= delL.Length) delPos = 0;
            float dm = song.delayMix;
            mL += yl * dm; mR += yr * dm;
            rv += (yl + yr) * 0.15f;

            outL += mL; outR += mR; outRev += rv;
        }
    }
}

using UnityEngine;

// ============================================================================================
// SHIP VOICES (2026-12-09) — a short, recognisable sound per kind of ship
//
// Every hull says what it IS when you touch it: a fighter wing answers with a twin laser zap, a bomber
// with a falling whistle and a muffled bomb, a research ship with a bubbly scanner arpeggio, a colony
// ship with a warm swell and an airlock hiss. Like everything else in SimpleAudio, no audio files:
// each voice is synthesised here from a few layered primitives (tones, filtered noise, thumps, metal
// clanks, FM blips, echo) into an AudioClip.
//
// WHICH VOICE. Catalogue ships go by UnitType (Mk II/III share their family's voice, pitched a little
// lower per tier — heavier, same ship). Ships built from a player design go by the design's HULL and
// ROLE, because the model class a design borrows (a Corvette is drawn as a Scout, a Gunship as a
// Fighter III) says nothing about what it does: Fighter + Strike is a bomber, Cruiser + Carrier a
// carrier, and so on.
//
// WHEN (all played by SimpleAudio — see its SHIP VOICES section):
//   selecting a ship      the full voice (most significant type of a multi-selection), 0.35 s gap
//   queueing a build      a quieter, low-passed "order confirmed" cut: the first ~40% of the voice
//   a ship rolling out    the full voice, positional; soft and non-positional for your own ships out
//                         of view; at most one per 0.5 s (the batch's most significant ship speaks)
//
// Clips are built lazily on first use and pre-warmed one per frame in the background, so neither the
// first click nor startup hitches.
// ============================================================================================
public enum ShipVoice
{
    Scout, Probe, Research, Science, Explorer,
    Fighter, Bomber, Colony, Terraformer, Miner, Freighter,
    Corvette, Frigate, MissileBoat, Gunship, Destroyer,
    Cruiser, Carrier, Battleship, Dreadnought, Titan,
    BattleStation, ResearchStation, RelayStation, SupplyStation, MultiStation,
    TerraformStation, DeepSpaceStation, MegaStation, HyperRelay
}

public static class ShipVoices
{
    const int SR = 44100;
    const float TwoPi = 6.2831853f;

    // ---- Which voice a ship gets ----------------------------------------------------------------

    public static ShipVoice For(UnitType t)
    {
        switch (t)
        {
            case UnitType.Scout: case UnitType.ScoutII: case UnitType.ScoutIII: return ShipVoice.Scout;
            case UnitType.Probe: return ShipVoice.Probe;
            case UnitType.ResearchShip: case UnitType.ResearchShipII: case UnitType.ResearchShipIII: return ShipVoice.Research;
            case UnitType.ScienceVessel: return ShipVoice.Science;
            case UnitType.Explorer: return ShipVoice.Explorer;
            case UnitType.Fighter: case UnitType.FighterII: case UnitType.FighterIII: return ShipVoice.Fighter;
            case UnitType.Bomber: return ShipVoice.Bomber;   // the designer's Bomber squadron (2026-12-09)
            case UnitType.ColonyShip: return ShipVoice.Colony;
            case UnitType.Terraformer: return ShipVoice.Terraformer;
            case UnitType.Miner: case UnitType.ConstructionShip: return ShipVoice.Miner;   // industrial clank
            case UnitType.Transport: return ShipVoice.Freighter;
            case UnitType.Frigate: return ShipVoice.Frigate;
            case UnitType.Cruiser: return ShipVoice.Cruiser;
            case UnitType.Carrier: return ShipVoice.Carrier;
            case UnitType.Dreadnought: return ShipVoice.Dreadnought;
            case UnitType.BattleStation: return ShipVoice.BattleStation;
            case UnitType.ResearchStation: return ShipVoice.ResearchStation;
            case UnitType.RelayStation: return ShipVoice.RelayStation;
            case UnitType.SupplyStation: return ShipVoice.SupplyStation;
            case UnitType.MultiStation: return ShipVoice.MultiStation;
            case UnitType.TerraformStation: return ShipVoice.TerraformStation;
            case UnitType.DeepSpaceStation: return ShipVoice.DeepSpaceStation;
            case UnitType.MegaStation: return ShipVoice.MegaStation;
            case UnitType.HyperRelay: return ShipVoice.HyperRelay;
            default: return ShipVoice.Corvette;
        }
    }

    /// A design speaks for its hull and role; a catalogue hull (d null) for its class.
    public static ShipVoice For(UnitType t, ShipDesign d)
    {
        if (d == null || string.IsNullOrEmpty(d.hull)) return For(t);
        switch (d.hull)
        {
            // 2026-12-09: two squadron hulls (a pre-split Fighter + Strike design loads as a Bomber anyway).
            case "Fighter": return d.role == "Strike" ? ShipVoice.Bomber : ShipVoice.Fighter;
            case "Bomber": return ShipVoice.Bomber;
            case "Corvette": return ShipVoice.Corvette;
            case "Scout": return ShipVoice.Scout;   // 2026-12-10: the designer's Scout hull
            case "MissileBoat": return ShipVoice.MissileBoat;
            case "Gunship": return ShipVoice.Gunship;
            case "Destroyer": return ShipVoice.Destroyer;
            case "Cruiser": return d.role == "Carrier" ? ShipVoice.Carrier : ShipVoice.Cruiser;
            case "Battleship": return ShipVoice.Battleship;
            case "Dreadnought": return ShipVoice.Dreadnought;
            case "Titan": return ShipVoice.Titan;
            // Civilian hulls (2026-12-09)
            case "Science": return ShipVoice.Science;
            case "Construction": return ShipVoice.Miner;
            case "Cargo": return ShipVoice.Freighter;
            default: return For(t);
        }
    }

    public static ShipVoice Of(Unit u)
    {
        if (u == null) return ShipVoice.Scout;
        return u.FromDesign ? For(u.type, u.BuiltDesign) : For(u.type);
    }

    /// Mk II / Mk III share their family's voice a little lower: the same ship, heavier.
    public static float Pitch(UnitType t)
    {
        switch (t)
        {
            case UnitType.ScoutII: case UnitType.ResearchShipII: case UnitType.FighterII: return 0.94f;
            case UnitType.ScoutIII: case UnitType.ResearchShipIII: case UnitType.FighterIII: return 0.89f;
            default: return 1f;
        }
    }

    public static float PitchOf(Unit u) => u == null || u.FromDesign ? 1f : Pitch(u.type);

    /// How much a voice outranks the others in a mixed selection or a batch of launches: capital hulls
    /// and big stations speak for the group, a probe never does.
    public static int Rank(ShipVoice v)
    {
        switch (v)
        {
            case ShipVoice.Probe: return 1;
            case ShipVoice.Scout: return 2;
            case ShipVoice.Fighter: return 3;
            case ShipVoice.Bomber: return 4;
            case ShipVoice.Corvette: return 5;
            case ShipVoice.Miner: case ShipVoice.Freighter: return 6;
            case ShipVoice.Research: return 7;
            case ShipVoice.Explorer: return 8;
            case ShipVoice.Science: case ShipVoice.MissileBoat: return 9;
            case ShipVoice.Gunship: case ShipVoice.Frigate: return 10;
            case ShipVoice.Colony: return 11;
            case ShipVoice.Destroyer: case ShipVoice.RelayStation: case ShipVoice.SupplyStation: case ShipVoice.ResearchStation: return 12;
            case ShipVoice.Terraformer: case ShipVoice.TerraformStation: return 13;
            case ShipVoice.Cruiser: case ShipVoice.BattleStation: return 14;
            case ShipVoice.Carrier: case ShipVoice.MultiStation: case ShipVoice.DeepSpaceStation: return 15;
            case ShipVoice.Battleship: return 16;
            case ShipVoice.Dreadnought: return 18;
            case ShipVoice.MegaStation: case ShipVoice.HyperRelay: return 19;
            case ShipVoice.Titan: return 20;
            default: return 5;
        }
    }

    public static string Name(ShipVoice v)
    {
        switch (v)
        {
            case ShipVoice.Research: return "Research ship";
            case ShipVoice.Science: return "Science vessel";
            case ShipVoice.Colony: return "Colony ship";
            case ShipVoice.Freighter: return "Transport";
            case ShipVoice.MissileBoat: return "Missile boat";
            case ShipVoice.BattleStation: return "Battle station";
            case ShipVoice.ResearchStation: return "Research station";
            case ShipVoice.RelayStation: return "Relay station";
            case ShipVoice.SupplyStation: return "Supply station";
            case ShipVoice.MultiStation: return "Multi station";
            case ShipVoice.TerraformStation: return "Terraform station";
            case ShipVoice.DeepSpaceStation: return "Deep-space station";
            case ShipVoice.MegaStation: return "Mega station";
            case ShipVoice.HyperRelay: return "Hyper relay";
            default: return v.ToString();
        }
    }

    // ---- The voices -------------------------------------------------------------------------------

    /// Synthesise one voice. `order` is its "order confirmed" cut (the first ~40%, low-passed and faded).
    public static AudioClip Build(ShipVoice v, out AudioClip order)
    {
        float[] b;
        switch (v)
        {
            case ShipVoice.Scout:
                // Two quick rising radar chirps and an airy flick: small, fast, curious.
                b = Buf(0.5f);
                Tone(b, 0f, 0.07f, 1400f, 2300f, 0.6f, 0.003f, 20f, 3);
                Tone(b, 0.09f, 0.08f, 1600f, 2700f, 0.6f, 0.003f, 18f, 3);
                Noise(b, 11, 0f, 0.35f, 0.18f, 0.15f, 0.5f, 0.04f, 7f, true);
                break;

            case ShipVoice.Probe:
                // "Sputnik": two fixed-pitch beeps over a long thin ring that echoes away.
                b = Buf(0.85f);
                Tone(b, 0f, 0.07f, 1760f, 1760f, 0.45f, 0.002f, 6f, 2);
                Tone(b, 0.18f, 0.07f, 1760f, 1760f, 0.45f, 0.002f, 6f, 2);
                Tone(b, 0f, 0.8f, 1760f, 1745f, 0.22f, 0.002f, 5f, 0);
                Echo(b, 0.24f, 0.35f, 2);
                break;

            case ShipVoice.Research:
                // Bubbly sci-fi arpeggio: FM blips up and down a pentatonic run over a soft rising pad.
                b = Buf(0.85f);
                Tone(b, 0f, 0.85f, 520f, 780f, 0.16f, 0.15f, 2f, 3, 5f, 0.01f);
                Blip(b, 0.000f, 0.09f, 1047f, 0.5f, 2.5f, 2f);
                Blip(b, 0.085f, 0.09f, 1319f, 0.5f, 2.5f, 2f);
                Blip(b, 0.170f, 0.09f, 1568f, 0.5f, 2.5f, 2f);
                Blip(b, 0.255f, 0.09f, 2093f, 0.5f, 2.5f, 2f);
                Blip(b, 0.340f, 0.09f, 1760f, 0.45f, 2.5f, 2f);
                Blip(b, 0.425f, 0.09f, 2637f, 0.45f, 2.5f, 2f);
                Blip(b, 0.510f, 0.12f, 2093f, 0.4f, 2.5f, 2f);
                break;

            case ShipVoice.Science:
                // A whirling scanner sweep that resolves into three high readout blips.
                b = Buf(1.0f);
                Tone(b, 0f, 0.65f, 400f, 2400f, 0.45f, 0.05f, 1.5f, 3, 0f, 0f, 16f, 0.8f);
                Blip(b, 0.62f, 0.08f, 2637f, 0.35f, 3f, 2f);
                Blip(b, 0.72f, 0.08f, 3136f, 0.35f, 3f, 2f);
                Blip(b, 0.82f, 0.12f, 3520f, 0.35f, 3f, 2f);
                Echo(b, 0.11f, 0.25f, 1);
                break;

            case ShipVoice.Explorer:
                // Long-range sonar ping with a hollow fifth, and a doppler chirp heading off.
                b = Buf(1.0f);
                Tone(b, 0f, 1.0f, 880f, 860f, 0.45f, 0.004f, 3.5f, 0);
                Tone(b, 0f, 1.0f, 1320f, 1290f, 0.15f, 0.004f, 4f, 0);
                Tone(b, 0.3f, 0.12f, 600f, 1500f, 0.35f, 0.005f, 8f, 3);
                Echo(b, 0.28f, 0.3f, 2);
                break;

            case ShipVoice.Fighter:
                // Twin laser zaps: bright buzzy falls, two guns slightly apart.
                b = Buf(0.55f);
                Zap(b, 0f);
                Zap(b, 0.12f);
                Noise(b, 13, 0.02f, 0.3f, 0.08f, 0.3f, 0.6f, 0.01f, 9f, true);
                break;

            case ShipVoice.Bomber:
                // A falling bomb whistle, then a muffled thump and the rumble after it.
                b = Buf(1.15f);
                Tone(b, 0f, 0.6f, 2300f, 650f, 0.35f, 0.45f, 0f, 0, 7f, 0.008f);
                Tone(b, 0.6f, 0.5f, 120f, 38f, 0.9f, 0.002f, 6f, 0);
                Noise(b, 23, 0.6f, 0.55f, 0.7f, 0.06f, 0.015f, 0.003f, 5f);
                break;

            case ShipVoice.Colony:
                // An airlock hiss, then a warm, hopeful major chord swelling in.
                b = Buf(1.25f);
                Noise(b, 31, 0f, 0.4f, 0.35f, 0.5f, 0.35f, 0.005f, 6f, true);
                Tone(b, 0.08f, 1.15f, 262f, 262f, 0.22f, 0.35f, 1.2f, 3, 5f, 0.004f);
                Tone(b, 0.08f, 1.15f, 330f, 330f, 0.22f, 0.35f, 1.2f, 3, 5f, 0.004f);
                Tone(b, 0.08f, 1.15f, 392f, 392f, 0.22f, 0.35f, 1.2f, 3, 5f, 0.004f);
                Tone(b, 0.08f, 1.15f, 523f, 523f, 0.22f, 0.35f, 1.2f, 3, 5f, 0.004f);
                Tone(b, 0.5f, 0.7f, 784f, 784f, 0.1f, 0.2f, 2.5f, 0);
                break;

            case ShipVoice.Terraformer:
                // Deep rising engineering rumble, a wind opening up, and a little green chime at the end.
                b = Buf(1.15f);
                Tone(b, 0f, 1.1f, 55f, 110f, 0.45f, 0.3f, 0.8f, 1);
                Noise(b, 41, 0f, 1.1f, 0.4f, 0.01f, 0.12f, 0.4f, 1f);
                Tone(b, 0.75f, 0.4f, 784f, 784f, 0.15f, 0.01f, 5f, 0);
                Tone(b, 0.75f, 0.4f, 1175f, 1175f, 0.1f, 0.01f, 5f, 0);
                break;

            case ShipVoice.Miner:
                // A drill spinning up (rotation flutter + grit), then two clanks of ore.
                b = Buf(0.95f);
                Tone(b, 0f, 0.55f, 170f, 330f, 0.45f, 0.03f, 1f, 1, 0f, 0f, 32f, 0.7f);
                Noise(b, 51, 0f, 0.55f, 0.2f, 0.2f, 0.3f, 0.03f, 2f);
                Clank(b, 0.58f, 520f, 0.5f, 52);
                Clank(b, 0.74f, 470f, 0.35f, 53);
                break;

            case ShipVoice.Freighter:
                // Two cargo clunks, then a steady, unhurried engine hum.
                b = Buf(1.05f);
                Thump(b, 0f, 95f, 48f, 0.3f, 0.7f, 61);
                Clank(b, 0f, 210f, 0.35f, 62);
                Thump(b, 0.2f, 85f, 45f, 0.3f, 0.55f, 63);
                Clank(b, 0.2f, 190f, 0.25f, 64);
                Tone(b, 0.3f, 0.75f, 70f, 72f, 0.3f, 0.25f, 1.2f, 1, 0f, 0f, 6f, 0.3f);
                Tone(b, 0.3f, 0.75f, 105f, 107f, 0.18f, 0.25f, 1.2f, 1);
                break;

            case ShipVoice.Corvette:
                // A quick light whoosh and a bright, short ping: nimble picket.
                b = Buf(0.6f);
                Noise(b, 71, 0f, 0.32f, 0.45f, 0.05f, 0.4f, 0.12f, 4f);
                Tone(b, 0.2f, 0.4f, 1320f, 1320f, 0.35f, 0.003f, 9f, 0);
                Tone(b, 0.2f, 0.4f, 1980f, 1980f, 0.1f, 0.003f, 11f, 0);
                break;

            case ShipVoice.Frigate:
                // Medium engine whoosh with a sonar ping riding on it.
                b = Buf(0.9f);
                Noise(b, 81, 0f, 0.5f, 0.45f, 0.03f, 0.25f, 0.18f, 3f);
                Tone(b, 0f, 0.5f, 120f, 160f, 0.2f, 0.15f, 3f, 1);
                Tone(b, 0.28f, 0.6f, 660f, 650f, 0.4f, 0.004f, 5f, 0);
                Tone(b, 0.28f, 0.6f, 990f, 975f, 0.12f, 0.004f, 6f, 0);
                Echo(b, 0.2f, 0.25f, 1);
                break;

            case ShipVoice.MissileBoat:
                // Lock-on beep-beep, then the hiss of a missile leaving the rail.
                b = Buf(0.95f);
                Tone(b, 0f, 0.05f, 1500f, 1500f, 0.3f, 0.002f, 0f, 2);
                Tone(b, 0.08f, 0.05f, 1500f, 1500f, 0.3f, 0.002f, 0f, 2);
                Noise(b, 91, 0.17f, 0.75f, 0.6f, 0.08f, 0.45f, 0.08f, 2.5f, true);
                Tone(b, 0.17f, 0.7f, 300f, 1100f, 0.12f, 0.1f, 3f, 1);
                break;

            case ShipVoice.Gunship:
                // Two heavy cannon thumps and a spent shell clanking away.
                b = Buf(0.85f);
                Cannon(b, 0f, 1f, 101);
                Cannon(b, 0.24f, 0.9f, 102);
                Clank(b, 0.55f, 900f, 0.2f, 103);
                break;

            case ShipVoice.Destroyer:
                // Torpedo-tube thunk with the tube ringing, then the torpedo running away.
                b = Buf(0.95f);
                Tone(b, 0f, 0.35f, 95f, 40f, 0.8f, 0.002f, 9f, 0);
                Tone(b, 0f, 0.5f, 180f, 178f, 0.3f, 0.003f, 7f, 0);
                Tone(b, 0f, 0.5f, 270f, 267f, 0.18f, 0.003f, 8f, 0);
                Noise(b, 111, 0.02f, 0.06f, 0.4f, 0.5f, 0.1f, 0.001f, 40f);
                Noise(b, 112, 0.2f, 0.7f, 0.4f, 0.02f, 0.15f, 0.1f, 2.5f);
                Tone(b, 0.2f, 0.7f, 420f, 240f, 0.12f, 0.05f, 3f, 3);
                break;

            case ShipVoice.Cruiser:
                // A throbbing engine thrum and one short, firm horn.
                b = Buf(1.05f);
                Tone(b, 0f, 1.0f, 55f, 55f, 0.45f, 0.15f, 1.2f, 1, 0f, 0f, 8f, 0.45f);
                Tone(b, 0f, 1.0f, 82.5f, 82.5f, 0.25f, 0.15f, 1.2f, 1, 0f, 0f, 8f, 0.45f);
                Tone(b, 0.3f, 0.45f, 220f, 220f, 0.3f, 0.06f, 1f, 1);
                Tone(b, 0.3f, 0.45f, 330f, 330f, 0.2f, 0.06f, 1f, 1);
                break;

            case ShipVoice.Carrier:
                // A catapult clank and a launch-bay whoosh, then three fighters zipping out.
                b = Buf(1.15f);
                Clank(b, 0f, 300f, 0.45f, 121);
                Noise(b, 122, 0f, 0.55f, 0.55f, 0.02f, 0.4f, 0.05f, 3f);
                Tone(b, 0.50f, 0.09f, 900f, 2200f, 0.35f, 0.002f, 14f, 3);
                Tone(b, 0.63f, 0.09f, 950f, 2300f, 0.27f, 0.002f, 14f, 3);
                Tone(b, 0.76f, 0.09f, 1000f, 2400f, 0.2f, 0.002f, 14f, 3);
                break;

            case ShipVoice.Battleship:
                // Deeper thrum, and a two-note brass horn falling a fourth: authority.
                b = Buf(1.15f);
                Tone(b, 0f, 1.1f, 44f, 44f, 0.5f, 0.2f, 1f, 1, 0f, 0f, 6f, 0.4f);
                Tone(b, 0f, 1.1f, 66f, 66f, 0.28f, 0.2f, 1f, 1, 0f, 0f, 6f, 0.4f);
                Tone(b, 0.25f, 0.4f, 196f, 196f, 0.3f, 0.08f, 0.8f, 1);
                Tone(b, 0.25f, 0.4f, 294f, 294f, 0.15f, 0.08f, 0.8f, 1);
                Tone(b, 0.62f, 0.5f, 147f, 147f, 0.3f, 0.06f, 1.5f, 1);
                Tone(b, 0.62f, 0.5f, 220f, 220f, 0.15f, 0.06f, 1.5f, 1);
                break;

            case ShipVoice.Dreadnought:
                // A very deep thrum and sub rumble under two blasts of a falling klaxon.
                b = Buf(1.25f);
                Tone(b, 0f, 1.2f, 36f, 36f, 0.5f, 0.2f, 0.8f, 1, 0f, 0f, 4f, 0.35f);
                Tone(b, 0f, 1.2f, 54f, 54f, 0.3f, 0.2f, 0.8f, 1, 0f, 0f, 4f, 0.35f);
                Noise(b, 141, 0f, 1.2f, 0.25f, 0.008f, 0.012f, 0.2f, 1.2f);
                Tone(b, 0.30f, 0.3f, 470f, 380f, 0.28f, 0.02f, 1.5f, 2);
                Tone(b, 0.68f, 0.3f, 470f, 380f, 0.28f, 0.02f, 1.5f, 2);
                break;

            case ShipVoice.Titan:
                // The deepest thrum there is, a groan of metal, and a low beating horn.
                b = Buf(1.3f);
                Tone(b, 0f, 1.3f, 27.5f, 27.5f, 0.4f, 0.3f, 0.6f, 1);
                Tone(b, 0f, 1.3f, 41.2f, 41.2f, 0.3f, 0.3f, 0.6f, 1);
                Tone(b, 0f, 1.3f, 55f, 55f, 0.2f, 0.3f, 0.6f, 0);
                Tone(b, 0.1f, 1.1f, 82f, 74f, 0.2f, 0.3f, 1f, 1, 0.7f, 0.02f);
                Tone(b, 0.35f, 0.85f, 110f, 110f, 0.32f, 0.15f, 1.2f, 1);
                Tone(b, 0.35f, 0.85f, 110.8f, 110.8f, 0.2f, 0.15f, 1.2f, 1);
                Tone(b, 0.35f, 0.85f, 165f, 165f, 0.15f, 0.15f, 1.2f, 1);
                break;

            case ShipVoice.BattleStation:
                // Station hum + docking clamp, then a weapon charging up and discharging.
                b = Buf(1.0f);
                StationHum(b, 100f, 1.0f, 0.3f);
                Clank(b, 0.05f, 360f, 0.45f, 151);
                Tone(b, 0.25f, 0.5f, 300f, 1800f, 0.3f, 0.4f, 0f, 1);
                Tone(b, 0.75f, 0.15f, 2400f, 500f, 0.4f, 0.001f, 20f, 1);
                break;

            case ShipVoice.ResearchStation:
                // Station hum + clamp, then slow, low lab blips (the research ship's sound, grown up).
                b = Buf(1.05f);
                StationHum(b, 120f, 1.05f, 0.3f);
                Clank(b, 0.05f, 420f, 0.4f, 161);
                Blip(b, 0.30f, 0.1f, 784f, 0.35f, 3f, 1.5f);
                Blip(b, 0.42f, 0.1f, 1047f, 0.35f, 3f, 1.5f);
                Blip(b, 0.54f, 0.1f, 1319f, 0.35f, 3f, 1.5f);
                Blip(b, 0.66f, 0.14f, 1047f, 0.35f, 3f, 1.5f);
                break;

            case ShipVoice.RelayStation:
                // Station hum + clamp, then a rigid burst of telemetry: data going out.
                b = Buf(0.95f);
                StationHum(b, 110f, 0.95f, 0.3f);
                Clank(b, 0.05f, 440f, 0.35f, 171);
                for (int i = 0; i < 9; i++)
                    Tone(b, 0.25f + i * 0.06f, 0.035f, RelayNotes[i], RelayNotes[i], 0.3f, 0.002f, 0f, 0);
                break;

            case ShipVoice.SupplyStation:
                // Station hum, two heavy cargo clamps and a pneumatic hiss.
                b = Buf(1.0f);
                StationHum(b, 90f, 1.0f, 0.3f);
                Clank(b, 0.05f, 260f, 0.45f, 181);
                Clank(b, 0.3f, 230f, 0.4f, 182);
                Noise(b, 183, 0.45f, 0.45f, 0.35f, 0.5f, 0.35f, 0.005f, 5f, true);
                break;

            case ShipVoice.MultiStation:
                // Station hum + clamp, then a bright square-wave triad: every system answering.
                b = Buf(1.05f);
                StationHum(b, 105f, 1.05f, 0.3f);
                Clank(b, 0.05f, 380f, 0.4f, 191);
                Tone(b, 0.30f, 0.1f, 523f, 523f, 0.25f, 0.003f, 8f, 2);
                Tone(b, 0.42f, 0.1f, 659f, 659f, 0.25f, 0.003f, 8f, 2);
                Tone(b, 0.54f, 0.1f, 784f, 784f, 0.25f, 0.003f, 8f, 2);
                Tone(b, 0.66f, 0.3f, 1047f, 1047f, 0.25f, 0.003f, 6f, 0);
                break;

            case ShipVoice.TerraformStation:
                // Station hum + clamp under a wind and a slow rising tone: weather being made.
                b = Buf(1.1f);
                StationHum(b, 80f, 1.1f, 0.3f);
                Clank(b, 0.05f, 300f, 0.4f, 201);
                Noise(b, 202, 0.2f, 0.85f, 0.4f, 0.01f, 0.1f, 0.35f, 1.2f);
                Tone(b, 0.2f, 0.85f, 110f, 165f, 0.25f, 0.3f, 1f, 3);
                break;

            case ShipVoice.DeepSpaceStation:
                // A clamp, then a hollow resonance echoing out into nothing.
                b = Buf(1.15f);
                Clank(b, 0f, 330f, 0.4f, 211);
                Tone(b, 0.05f, 1.0f, 130f, 129f, 0.4f, 0.01f, 3f, 0);
                Tone(b, 0.05f, 1.0f, 262.6f, 262f, 0.18f, 0.01f, 4f, 0);
                Echo(b, 0.22f, 0.4f, 2);
                break;

            case ShipVoice.MegaStation:
                // A huge low hum, three clamps locking one after another, and a low chord: a little moon.
                b = Buf(1.3f);
                StationHum(b, 50f, 1.3f, 0.45f);
                Clank(b, 0.05f, 260f, 0.4f, 221);
                Clank(b, 0.25f, 230f, 0.4f, 222);
                Clank(b, 0.45f, 200f, 0.4f, 223);
                Tone(b, 0.5f, 0.8f, 98f, 98f, 0.2f, 0.2f, 1.5f, 1);
                Tone(b, 0.5f, 0.8f, 147f, 147f, 0.2f, 0.2f, 1.5f, 1);
                Tone(b, 0.5f, 0.8f, 196f, 196f, 0.2f, 0.2f, 1.5f, 1);
                break;

            case ShipVoice.HyperRelay:
                // A warp whine winding up, a deep release, and a shimmer.
                b = Buf(1.25f);
                Tone(b, 0f, 0.8f, 180f, 2400f, 0.35f, 0.3f, 0f, 1, 9f, 0.02f);
                Tone(b, 0f, 0.8f, 182f, 2420f, 0.2f, 0.3f, 0f, 1);
                Tone(b, 0.8f, 0.4f, 110f, 40f, 0.6f, 0.002f, 8f, 0);
                Tone(b, 0.82f, 0.43f, 1568f, 1568f, 0.12f, 0.01f, 4f, 0);
                Tone(b, 0.82f, 0.43f, 2349f, 2349f, 0.08f, 0.01f, 4f, 0);
                break;

            default:
                b = Buf(0.3f);
                Tone(b, 0f, 0.3f, 600f, 900f, 0.4f, 0.005f, 8f, 0);
                break;
        }

        Normalise(b, 0.85f);
        order = OrderCut(b, "voice-order");
        return Make(b, "voice");
    }

    static readonly float[] RelayNotes = { 1200f, 1500f, 1200f, 1800f, 1500f, 1200f, 1800f, 1800f, 1500f };
    static readonly float[] MetalRatios = { 1f, 2.76f, 5.40f, 8.93f };

    // ---- Composite layers -------------------------------------------------------------------------

    static void Zap(float[] b, float start)
    {
        Tone(b, start, 0.12f, 2600f, 420f, 0.5f, 0.001f, 22f, 1);
        Tone(b, start, 0.12f, 2650f, 440f, 0.25f, 0.001f, 22f, 2);
    }

    static void Cannon(float[] b, float start, float pitch, int seed)
    {
        Tone(b, start, 0.35f, 150f * pitch, 42f * pitch, 0.9f, 0.001f, 9f, 0);
        Tone(b, start, 0.2f, 300f * pitch, 90f * pitch, 0.3f, 0.001f, 14f, 1);
        Noise(b, seed, start, 0.12f, 0.6f, 0.5f, 0.08f, 0.001f, 25f);
    }

    static void Thump(float[] b, float start, float f0, float f1, float dur, float amp, int seed)
    {
        Tone(b, start, dur, f0, f1, amp, 0.002f, 10f, 0);
        Noise(b, seed, start, Mathf.Min(0.06f, dur), amp * 0.5f, 0.3f, 0.05f, 0.001f, 40f);
    }

    /// Metal: inharmonic partials (a struck bar's ratios) with fast decays and a click of noise.
    static void Clank(float[] b, float start, float baseF, float amp, int seed)
    {
        for (int p = 0; p < MetalRatios.Length; p++)
        {
            float f = baseF * MetalRatios[p];
            Tone(b, start, 0.35f, f, f * 0.995f, amp / (1f + p * 0.8f), 0.001f, 9f + p * 6f, 0);
        }
        Noise(b, seed, start, 0.04f, amp * 0.6f, 0.6f, 0.2f, 0.001f, 60f);
    }

    /// The low hum every station shares: root, fifth and a slightly sharp octave beating against it.
    static void StationHum(float[] b, float f, float dur, float amp)
    {
        Tone(b, 0f, dur, f, f, amp, 0.08f, 1.2f, 0);
        Tone(b, 0f, dur, f * 1.5f, f * 1.5f, amp * 0.5f, 0.08f, 1.2f, 0);
        Tone(b, 0f, dur, f * 2.01f, f * 2.01f, amp * 0.35f, 0.08f, 1.2f, 0);
    }

    // ---- Primitives -------------------------------------------------------------------------------

    static float[] Buf(float dur) => new float[Mathf.Max(1, (int)(SR * dur))];

    /// 0 sine, 1 saw (4 harmonics), 2 square (odd harmonics), 3 soft triangle. Band-limited by
    /// construction, so a high glide never aliases into a whistle.
    static float Wave(int wave, float ph)
    {
        switch (wave)
        {
            case 1: return (Mathf.Sin(ph) + 0.5f * Mathf.Sin(2f * ph) + 0.333f * Mathf.Sin(3f * ph) + 0.25f * Mathf.Sin(4f * ph)) * 0.55f;
            case 2: return (Mathf.Sin(ph) + 0.333f * Mathf.Sin(3f * ph) + 0.2f * Mathf.Sin(5f * ph) + 0.143f * Mathf.Sin(7f * ph)) * 0.75f;
            case 3: return Mathf.Sin(ph) - 0.111f * Mathf.Sin(3f * ph) + 0.04f * Mathf.Sin(5f * ph);
            default: return Mathf.Sin(ph);
        }
    }

    /// A pitched layer gliding f0 -> f1 (exponentially, so the glide sounds even), with a linear attack,
    /// an exponential decay (0 = held), optional vibrato and tremolo, and a short tail fade so it never clicks.
    static void Tone(float[] b, float start, float dur, float f0, float f1, float amp, float attack, float decay,
                     int wave, float vibHz = 0f, float vibDepth = 0f, float amHz = 0f, float amDepth = 0f)
    {
        int s0 = (int)(start * SR), n = (int)(dur * SR);
        if (n <= 0 || f0 <= 0f || f1 <= 0f) return;
        float ratio = f1 / f0;
        float att = Mathf.Max(0.002f, attack);
        float tail = Mathf.Min(0.008f, dur * 0.5f);
        float ph = 0f;
        for (int i = 0; i < n; i++)
        {
            int k = s0 + i;
            if (k < 0) continue;
            if (k >= b.Length) break;
            float t = i / (float)SR, u = i / (float)n;
            float f = ratio == 1f ? f0 : f0 * Mathf.Pow(ratio, u);
            if (vibHz > 0f) f *= 1f + vibDepth * Mathf.Sin(TwoPi * vibHz * t);
            ph += TwoPi * f / SR;
            if (ph > TwoPi) ph -= TwoPi;
            float env = Mathf.Min(1f, t / att);
            if (decay > 0f) env *= Mathf.Exp(-decay * t);
            float rem = dur - t;
            if (rem < tail) env *= rem / tail;
            if (amHz > 0f) env *= 1f - amDepth * 0.5f * (1f - Mathf.Cos(TwoPi * amHz * t));
            b[k] += Wave(wave, ph) * env * amp;
        }
    }

    /// Filtered noise. A one-pole low-pass whose coefficient glides lp0 -> lp1 (small = dark rumble,
    /// large = bright), loudness-compensated so a dark layer is not silently quieter than a bright one.
    /// `hiss` subtracts a slow follower, leaving the upper band: air, steam, a missile's exhaust.
    static void Noise(float[] b, int seed, float start, float dur, float amp, float lp0, float lp1,
                      float attack, float decay, bool hiss = false)
    {
        var rng = new System.Random(seed);
        int s0 = (int)(start * SR), n = (int)(dur * SR);
        if (n <= 0) return;
        float att = Mathf.Max(0.002f, attack);
        float tail = Mathf.Min(0.02f, dur * 0.5f);
        float lp = 0f, slow = 0f;
        for (int i = 0; i < n; i++)
        {
            int k = s0 + i;
            if (k < 0) continue;
            if (k >= b.Length) break;
            float t = i / (float)SR, u = i / (float)n;
            float a = Mathf.Clamp(Mathf.Lerp(lp0, lp1, u), 0.002f, 1f);
            float x = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (x - lp) * a;
            float y = lp / Mathf.Sqrt(a / (2f - a)) * 0.35f;
            if (hiss) { slow += (y - slow) * 0.06f; y -= slow; }
            float env = Mathf.Min(1f, t / att);
            if (decay > 0f) env *= Mathf.Exp(-decay * t);
            float rem = dur - t;
            if (rem < tail) env *= rem / tail;
            b[k] += y * env * amp;
        }
    }

    /// A bubbly FM blip: the modulation index collapses fast and the pitch bends up a touch — "bloop".
    static void Blip(float[] b, float start, float dur, float f, float amp, float index, float ratio)
    {
        int s0 = (int)(start * SR), n = (int)(dur * SR);
        float pc = 0f, pm = 0f;
        float tail = Mathf.Min(0.01f, dur * 0.5f);
        for (int i = 0; i < n; i++)
        {
            int k = s0 + i;
            if (k < 0) continue;
            if (k >= b.Length) break;
            float t = i / (float)SR, u = i / (float)n;
            float fc = f * (1f + 0.15f * u);
            pc += TwoPi * fc / SR; if (pc > TwoPi) pc -= TwoPi;
            pm += TwoPi * fc * ratio / SR; if (pm > TwoPi) pm -= TwoPi;
            float idx = index * Mathf.Exp(-18f * t);
            float env = Mathf.Min(1f, t / 0.003f) * Mathf.Exp(-10f * t);
            float rem = dur - t;
            if (rem < tail) env *= rem / tail;
            b[k] += Mathf.Sin(pc + idx * Mathf.Sin(pm)) * env * amp;
        }
    }

    /// Discrete echoes: each pass adds one delayed copy of what is already there.
    static void Echo(float[] b, float delay, float gain, int repeats)
    {
        int d = (int)(delay * SR);
        if (d <= 0) return;
        for (int r = 0; r < repeats; r++)
            for (int i = b.Length - 1; i >= d; i--) b[i] += b[i - d] * gain;
    }

    static void Normalise(float[] b, float peak)
    {
        float m = 0f;
        for (int i = 0; i < b.Length; i++) { float a = Mathf.Abs(b[i]); if (a > m) m = a; }
        if (m > 1e-5f) { float g = peak / m; for (int i = 0; i < b.Length; i++) b[i] *= g; }
        // 3 ms edges: no click at either end whatever the layers did.
        int e = Mathf.Min(SR * 3 / 1000, b.Length / 2);
        for (int i = 0; i < e; i++) { float k = i / (float)e; b[i] *= k; b[b.Length - 1 - i] *= k; }
    }

    /// The "order confirmed" cut: the first ~40% of the voice (never under 0.18 s), low-passed so it
    /// sits behind the UI, and faded over its last quarter.
    static AudioClip OrderCut(float[] full, string name)
    {
        int n = Mathf.Min(full.Length, Mathf.Max((int)(full.Length * 0.4f), (int)(SR * 0.18f)));
        var o = new float[Mathf.Max(1, n)];
        float lp = 0f;
        int fade = Mathf.Max(1, n / 4);
        for (int i = 0; i < n; i++)
        {
            lp += (full[i] - lp) * 0.3f;
            float env = i >= n - fade ? (n - i) / (float)fade : 1f;
            o[i] = lp * env;
        }
        Normalise(o, 0.7f);
        return Make(o, name);
    }

    static AudioClip Make(float[] b, string name)
    {
        var c = AudioClip.Create(name, Mathf.Max(1, b.Length), 1, SR, false);
        c.SetData(b, 0);
        return c;
    }
}

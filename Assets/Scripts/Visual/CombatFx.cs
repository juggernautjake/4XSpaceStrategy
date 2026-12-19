using UnityEngine;

// ============================================================================================
// COMBAT EFFECTS QUALITY — one switch, every budget (2026-12-10)
//
// Settings → SHIPS → "Combat effects: High / Medium / Low" (PlayerPrefs Graphics.CombatFxQuality,
// default High). Every new combat effect reads its budget here, so a big battle on a slow machine
// can be made cheap in one click and nothing has its own hidden knob:
//
//                              High    Medium   Low
//   beams drawn at once          48      28      14    (ProjectileRenderer: past it, hits still land, unseen)
//   race extras (embers/spores)  all     half    off   (ProjectileRenderer, ShipCombatFx)
//   animated turrets from        36 px   56 px   off   (hull length on screen; ShipCombatFx)
//   fires per hull                3       2       1
//   detached parts in flight     24      10       0    (ShipWrecks.Fling)
//   hulls breaking apart          4       2       0    (else the plain explosion)
//   pieces per wreck              4       3       -
//   combat voices                16      12       8    (SimpleAudio.PlayCombat)
//   fire / engine loops         4 / 2   3 / 1   1 / 0  (CombatAudio)
//
// AUTO (2026-12-18, "graphics settings: particles follow quality"): the default is now AUTO, which follows
// the graphics preset's particles dial (GraphicsQuality.D.particles): below 0.7 -> Low (the Low preset),
// below 1.0 -> Medium, 1.0 and up -> High (Medium, High and Ultra — so a Medium player sees exactly what the
// old default, High, drew). Live: read on every ask. A player who picked a level by hand before keeps it
// (the PlayerPrefs value); the Settings button cycles Auto -> High -> Medium -> Low -> Auto.
// ============================================================================================
public enum CombatFxQuality { Low = 0, Medium = 1, High = 2 }

public static class CombatFx
{
    const string Key = "Graphics.CombatFxQuality";
    /// The stored choice: 0..2 a level picked by hand, AutoValue = follow the graphics preset.
    const int AutoValue = 3;
    static int q = -1;

    static int Stored
    {
        get
        {
            if (q < 0)
            {
                try { q = Mathf.Clamp(PlayerPrefs.GetInt(Key, AutoValue), 0, AutoValue); }
                catch { q = AutoValue; }
            }
            return q;
        }
    }

    /// Following the graphics preset (the default)?
    public static bool Auto => Stored == AutoValue;

    /// The level every budget below reads: the hand-picked one, or (Auto) the graphics preset's.
    public static CombatFxQuality Quality => Auto ? FromGraphics() : (CombatFxQuality)Stored;

    static CombatFxQuality FromGraphics()
    {
        float p = GraphicsQuality.D.particles;
        return p < 0.7f ? CombatFxQuality.Low : p < 1f ? CombatFxQuality.Medium : CombatFxQuality.High;
    }

    public static void SetQuality(CombatFxQuality v) => Store(Mathf.Clamp((int)v, 0, 2));
    public static void SetAuto() => Store(AutoValue);

    static void Store(int v)
    {
        q = v;
        try { PlayerPrefs.SetInt(Key, q); PlayerPrefs.Save(); } catch { }
    }

    /// Auto → High → Medium → Low → Auto (the Settings button).
    public static void Cycle()
    {
        if (Auto) SetQuality(CombatFxQuality.High);
        else if (Stored == (int)CombatFxQuality.High) SetQuality(CombatFxQuality.Medium);
        else if (Stored == (int)CombatFxQuality.Medium) SetQuality(CombatFxQuality.Low);
        else SetAuto();
    }

    public static string Label => Auto ? $"Combat effects: Auto ({Quality})" : "Combat effects: " + Quality;

    static int Q => (int)Quality;
    static int Pick(int low, int mid, int high) { int k = Q; return k == 2 ? high : k == 1 ? mid : low; }
    static float Pick(float low, float mid, float high) { int k = Q; return k == 2 ? high : k == 1 ? mid : low; }

    public static int MaxBeams => Pick(14, 28, 48);
    /// 0..1: how many of the race extras (embers, spores, prism glints, turret vents) are drawn.
    public static float Extras => Pick(0f, 0.5f, 1f);
    /// Hull length on screen, in pixels, above which turrets/dishes/doors animate.
    public static float TurretPx => Pick(float.MaxValue, 56f, 36f);
    public static int MaxFires => Pick(1, 2, 3);
    public static int MaxDebris => Pick(0, 10, 24);
    public static int MaxWrecks => Pick(0, 2, 4);
    public static int WreckPieces => Pick(2, 3, 4);
    public static int VoiceCap => Pick(8, 12, 16);
    public static int FireLoops => Pick(1, 3, 4);
    public static int EngineLoops => Pick(0, 1, 2);
    /// Breach venting and sparks: every N-th puff is skipped on Low.
    public static float BreachRate => Pick(0.4f, 0.75f, 1f);
}

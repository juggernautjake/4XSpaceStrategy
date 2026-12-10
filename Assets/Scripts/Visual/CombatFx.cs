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
// ============================================================================================
public enum CombatFxQuality { Low = 0, Medium = 1, High = 2 }

public static class CombatFx
{
    const string Key = "Graphics.CombatFxQuality";
    static int q = -1;

    public static CombatFxQuality Quality
    {
        get
        {
            if (q < 0)
            {
                try { q = Mathf.Clamp(PlayerPrefs.GetInt(Key, (int)CombatFxQuality.High), 0, 2); }
                catch { q = (int)CombatFxQuality.High; }
            }
            return (CombatFxQuality)q;
        }
    }

    public static void SetQuality(CombatFxQuality v)
    {
        q = Mathf.Clamp((int)v, 0, 2);
        try { PlayerPrefs.SetInt(Key, q); PlayerPrefs.Save(); } catch { }
    }

    /// High → Medium → Low → High (the Settings button).
    public static void Cycle() => SetQuality(Quality == CombatFxQuality.High ? CombatFxQuality.Medium
                                           : Quality == CombatFxQuality.Medium ? CombatFxQuality.Low : CombatFxQuality.High);

    public static string Label => "Combat effects: " + Quality;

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

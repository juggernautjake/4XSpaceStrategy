using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// IONIZED (2026-12-09) — what an Ion Cannon hit does besides damage
//
// The Ion Cannon (ShipComponents "ion", ComponentDef.ionizes) is an energy weapon whose hits overload the
// target's power systems. Every hit (CombatManager.ResolveHit, via the mount's WeaponInfo.ionizes) adds a
// STACK, up to DesignBalance.ionMaxStacks, and refreshes the timer to ionDurationDays; when the timer runs
// out one stack drops every ionDecayStepDays until none are left. While a ship is Ionized:
//
//   * its POWER-FED mounts (WeaponInfo.ammo == Energy: lasers, beams, plasma, ion, point defence) lose
//     ionFireRatePerStack of their fire rate per stack, to ionFireRateCap — their cooldowns stretch
//     (CooldownMult). Ordnance mounts (autocannon, railgun, missiles, torpedoes, hangars) are mechanical
//     and keep firing at full rate;
//   * the ship loses ionSpeedPerStack of its speed per stack, to ionSpeedCap (Unit.Speed reads SlowSpeed,
//     so trips started while Ionized take longer and every readout shows it);
//   * its drive cannot make an FTL trip: UnitManager refuses any move that leaves the system it is in
//     (BlocksFtl: "Drive ionized — FTL offline for N days"). Moves inside the system are fine.
//
// Both slows are scaled by the target's SUSCEPTIBILITY (worked out once, when it is first ionized):
// ionBaseSusceptibility for a hull with no power-hungry systems, rising to 1 with the share of its
// firepower that is energy-fed, plus ionShieldDependence if it carries shields. So a missile boat's guns
// shrug it off and its drives only half notice; a laser-and-shield cruiser takes the full effect. The FTL
// lock applies to every Ionized ship.
//
// Runtime only, never saved (like Magazines' capacitors): a loaded game starts clean. Player, rival and
// unowned ships are all affected the same way. Drawn as a blue crackle on the hull (ShipLights) and a
// status line in UnitInfoPanel and the Inspector (StatIcon.Ion).
// ============================================================================================
public static class Ionization
{
    class State
    {
        public int stacks;
        public float timer;           // days until the next stack drops
        public float susceptibility;  // 0..1, see SusceptibilityOf
    }

    static readonly Dictionary<Unit, State> states = new Dictionary<Unit, State>();
    static readonly List<Unit> expired = new List<Unit>();
    static float nextNotify, nextFtlNotify;   // unscaled time: notifications are throttled, battles hit often

    public static readonly Color IonColour = new Color(0.62f, 0.80f, 1.00f);

    /// Stacks on this ship (0 = not Ionized).
    public static int Stacks(Unit u)
    {
        if (u == null || states.Count == 0) return 0;
        return states.TryGetValue(u, out var s) ? s.stacks : 0;
    }

    public static bool Ionized(Unit u) => Stacks(u) > 0;

    /// Days until the last stack is gone (and the FTL drive is back).
    public static float RemainingDays(Unit u)
    {
        if (u == null || !states.TryGetValue(u, out var s) || s.stacks <= 0) return 0f;
        return Mathf.Max(0f, s.timer) + (s.stacks - 1) * Mathf.Max(0.05f, DesignBalance.Current.ionDecayStepDays);
    }

    /// Share of a power-fed mount's fire rate the ship has lost (0..cap).
    public static float FireRateLoss(Unit u)
    {
        if (u == null || states.Count == 0 || !states.TryGetValue(u, out var s) || s.stacks <= 0) return 0f;
        var b = DesignBalance.Current;
        return Mathf.Clamp(s.stacks * b.ionFireRatePerStack, 0f, Mathf.Clamp(b.ionFireRateCap, 0f, 0.9f)) * s.susceptibility;
    }

    /// Share of its speed the ship has lost (0..cap).
    public static float SpeedLoss(Unit u)
    {
        if (u == null || states.Count == 0 || !states.TryGetValue(u, out var s) || s.stacks <= 0) return 0f;
        var b = DesignBalance.Current;
        return Mathf.Clamp(s.stacks * b.ionSpeedPerStack, 0f, Mathf.Clamp(b.ionSpeedCap, 0f, 0.9f)) * s.susceptibility;
    }

    /// The cooldown multiplier for one mount: > 1 for a power-fed mount on an Ionized ship, else 1.
    public static float CooldownMult(Unit u, WeaponInfo w)
    {
        if (w == null || w.ammo != AmmoKind.Energy || states.Count == 0) return 1f;
        float loss = FireRateLoss(u);
        return loss <= 0.0001f ? 1f : 1f / Mathf.Max(0.1f, 1f - loss);
    }

    /// A speed rating after the ion slow (Unit.Speed). Unchanged for a ship that isn't Ionized.
    public static int SlowSpeed(Unit u, int speed)
    {
        if (states.Count == 0) return speed;
        float loss = SpeedLoss(u);
        if (loss <= 0.0001f) return speed;
        return Mathf.Max(1, Mathf.RoundToInt(speed * (1f - loss)));
    }

    /// An ion round landed on `target` (CombatManager.ResolveHit; it is still alive).
    public static void Apply(Unit target, Unit shooter)
    {
        if (target == null || target.IsDestroyed) return;
        var b = DesignBalance.Current;
        bool fresh = !states.TryGetValue(target, out var s);
        if (fresh)
        {
            s = new State { susceptibility = SusceptibilityOf(target) };
            states[target] = s;
        }
        else if (s.stacks <= 0) s.susceptibility = SusceptibilityOf(target);
        bool wasClear = s.stacks <= 0;
        s.stacks = Mathf.Min(Mathf.Max(1, b.ionMaxStacks), s.stacks + 1);
        s.timer = Mathf.Max(s.timer, Mathf.Max(0.1f, b.ionDurationDays));

        // The player hears about their own ships, once in a while — a battle lands dozens of these.
        if (wasClear && target.owner == FactionManager.Player && Time.unscaledTime >= nextNotify)
        {
            nextNotify = Time.unscaledTime + 8f;
            var nm = NotificationManager.Instance;
            if (nm != null)
                nm.Push($"{target.name} ionized",
                    $"Hit by an ion cannon{(shooter != null ? $" from {shooter.name}" : "")}: its energy weapons fire slower, its drives are sluggish and its FTL drive is offline for about {RemainingDays(target):0} days. Each further hit adds to it.",
                    null, NotifKind.Danger);
        }
    }

    /// How much an Ionized ship suffers (see the header): base, + the energy-fed share of its firepower,
    /// + shields.
    static float SusceptibilityOf(Unit u)
    {
        var b = DesignBalance.Current;
        float baseSus = Mathf.Clamp01(b.ionBaseSusceptibility);
        float energy = 0f;
        var loadout = Weaponry.For(u);
        if (loadout != null)
            for (int k = 0; k < loadout.Length; k++)
            {
                var w = loadout[k];
                if (w != null && w.attackShare > 0f && w.ammo == AmmoKind.Energy) energy += w.attackShare;
            }
        float sus = baseSus + (1f - baseSus) * Mathf.Clamp01(energy);
        if (u.MaxShield > 0) sus += Mathf.Max(0f, b.ionShieldDependence);
        return Mathf.Clamp(sus, baseSus, 1f);
    }

    /// Run the clocks down. Driven from CombatManager.Update on scaled time (a second is a day).
    public static void Tick(float dt)
    {
        if (states.Count == 0 || dt <= 0f) return;
        float step = Mathf.Max(0.05f, DesignBalance.Current.ionDecayStepDays);
        expired.Clear();
        foreach (var kv in states)
        {
            var u = kv.Key; var s = kv.Value;
            if (u.IsDestroyed) { expired.Add(u); continue; }
            s.timer -= dt;
            while (s.timer <= 0f && s.stacks > 0) { s.stacks--; s.timer += step; }
            if (s.stacks <= 0) expired.Add(u);
        }
        for (int i = 0; i < expired.Count; i++) states.Remove(expired[i]);
        expired.Clear();
    }

    /// Forget one ship (it was removed).
    public static void Forget(Unit u) { if (u != null) states.Remove(u); }

    /// Forget every ship (a galaxy is replaced: CombatManager.ResetAll).
    public static void ResetAll() { states.Clear(); expired.Clear(); }

    // ---- FTL -------------------------------------------------------------------------------------

    /// Would this trip need an Ionized ship's FTL drive? A move that leaves the system a ship is in (or
    /// enters one from deep space) does; a move inside its own system does not. `to` = the destination's
    /// system (null = deep space). `why` names the first ship held back and for how long.
    public static bool BlocksFtl(List<Unit> group, StarSystemData to, out string why)
    {
        why = null;
        if (group == null || states.Count == 0) return false;
        foreach (var u in group)
        {
            if (u == null || Stacks(u) <= 0) continue;
            var from = ShipRoster.SystemOf(u);
            if (from == to) continue;
            int days = Mathf.Max(1, Mathf.CeilToInt(RemainingDays(u)));
            why = $"{u.name}: Drive ionized — FTL offline for {days} day{(days == 1 ? "" : "s")}. It can still move inside its system.";
            return true;
        }
        return false;
    }

    /// The system a world belongs to (a moon: its planet's), or null.
    public static StarSystemData SystemOfBody(CelestialBody b)
    {
        if (b == null) return null;
        if (b.system != null) return b.system;
        if (b.parentBody != null && b.parentBody.system != null) return b.parentBody.system;
        return SystemPresence.SystemOf(b);
    }

    /// Say so to the player, throttled (a squadron's AI may ask again soon). Only for the player's ships.
    public static void NotifyFtlBlocked(List<Unit> group, string why)
    {
        if (group == null || string.IsNullOrEmpty(why) || Time.unscaledTime < nextFtlNotify) return;
        bool mine = false;
        foreach (var u in group) if (u != null && u.owner == FactionManager.Player) { mine = true; break; }
        if (!mine) return;
        nextFtlNotify = Time.unscaledTime + 4f;
        var nm = NotificationManager.Instance;
        if (nm != null) nm.Push("FTL offline", why, null, NotifKind.Danger);
    }

    // ---- Readouts ----------------------------------------------------------------------------------

    /// "Ionized ×3: energy weapons −24% fire rate · speed −19% · FTL offline 6 days", with its icon; "" when clear.
    public static string StatusLine(Unit u)
    {
        int n = Stacks(u);
        if (n <= 0) return "";
        return $"{ResourceIcons.Tag(StatIcon.Ion)}<color=#9FCBFF>Ionized ×{n}</color>: energy weapons -{FireRateLoss(u) * 100f:0}% fire rate · speed -{SpeedLoss(u) * 100f:0}% · <color=#FF8A7A>FTL offline {RemainingDays(u):0.#} days</color>";
    }
}

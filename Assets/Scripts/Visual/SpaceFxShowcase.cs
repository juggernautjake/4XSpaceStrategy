using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SPACE FX SHOWCASE — a dev tool to set off every A5 space battle effect on the ships nearest the camera,
// for screenshots (2026-12-18)
//
// Jacob: "Please keep working on the assets and stuff for the space game. Think through the space
// battles..." — docs/battle-theatres.md §6 A5. Static methods, so a test script can drive it through
// `unity command script run` while the game is playing in system view with ships on screen:
//
//   SpaceFxShowcase.Fire("laser")             one round of a family (SpaceFxFamily name) from the 2nd-nearest
//   SpaceFxShowcase.Volley("missile", 6)      ship at the nearest; six, 0.15 s apart
//   SpaceFxShowcase.AllWeapons()              every family in turn, 1.2 s apart
//   SpaceFxShowcase.ShieldHits(8, 0.1f)       hex ripples on the nearest shielded ship (shield refilled first)
//   SpaceFxShowcase.ShieldLow()               the shield at 10%: hexes blink out, the shell stutters
//   SpaceFxShowcase.ShieldCollapse()          the white-out, stutter and shatter
//   SpaceFxShowcase.Scars(8)                  molten scars that cool to char over ~20 s
//   SpaceFxShowcase.Breach(0.3f)              hull set to 30%: breaches vent frost, lights flicker, fires
//   SpaceFxShowcase.Repair()                  hull and shield back to full (scars fade, parts reattach)
//   SpaceFxShowcase.IonArcs() / LockOn() / Flak()
//   SpaceFxShowcase.Pods(6)                   escape pods out of the nearest ship (it is not harmed)
//   SpaceFxShowcase.KillSmall() / KillCapital()   a REAL kill of the nearest small / capital ship (the unit
//                                             is removed); KillCapital(false) plays the death on a live hull
//   SpaceFxShowcase.JumpIn("jump") / JumpOut("hyperlane")   FTL flashes (Jump, Hyperlane, Warp, Wormhole, Fling)
//   SpaceFxShowcase.Tour()                    all of the above on a ~35 s timeline (non-destructive)
//   SpaceFxShowcase.Status()                  live counts against the budgets
//
// Every method returns a one-line string saying what it did (or why it could not), for the script's log.
// DEV ONLY: Breach / Repair / ShieldX write the unit's health and shield; Kill* destroy units; Fire lands
// real (0.01-damage) hits, so an ion round really ionizes its target for a few days.
// ============================================================================================
public static class SpaceFxShowcase
{
    // ---- finding ships ------------------------------------------------------------------------
    static readonly List<(Unit u, ShipLights rig, float d)> scratch = new List<(Unit, ShipLights, float)>();

    /// Drawn ships on screen, nearest the camera first.
    static List<(Unit u, ShipLights rig, float d)> OnScreen(System.Func<Unit, ShipLights, bool> filter = null)
    {
        scratch.Clear();
        var um = UnitManager.Instance;
        var umr = UnitModelRenderer.Instance;
        var cam = FxKit.Cam;
        if (um == null || umr == null || cam == null) return scratch;
        foreach (var u in um.Units)
        {
            if (u == null || u.IsDestroyed) continue;
            var rig = umr.LightsOf(u);
            if (rig == null || !rig.gameObject.activeInHierarchy) continue;
            Vector3 c = rig.CentreWorld;
            Vector3 vp = cam.WorldToViewportPoint(c);
            if (vp.z <= 0f || vp.x < -0.05f || vp.x > 1.05f || vp.y < -0.05f || vp.y > 1.05f) continue;
            if (filter != null && !filter(u, rig)) continue;
            scratch.Add((u, rig, (c - cam.transform.position).sqrMagnitude));
        }
        scratch.Sort((a, b) => a.d.CompareTo(b.d));
        return scratch;
    }

    static bool Nearest(out Unit u, out ShipLights rig, System.Func<Unit, ShipLights, bool> filter = null)
    {
        var l = OnScreen(filter);
        u = l.Count > 0 ? l[0].u : null;
        rig = l.Count > 0 ? l[0].rig : null;
        return u != null;
    }

    /// The nearest ship and a shooter for it: the nearest other ship, preferring another owner.
    static bool Pair(out Unit target, out ShipLights tRig, out Unit shooter, out ShipLights sRig)
    {
        var l = OnScreen();
        target = null; tRig = null; shooter = null; sRig = null;
        if (l.Count == 0) return false;
        target = l[0].u; tRig = l[0].rig;
        for (int i = 1; i < l.Count; i++) if (l[i].u.owner != target.owner) { shooter = l[i].u; sRig = l[i].rig; break; }
        if (shooter == null && l.Count > 1) { shooter = l[1].u; sRig = l[1].rig; }
        if (shooter == null) { shooter = target; sRig = tRig; }
        return true;
    }

    const string NoShips = "SpaceFxShowcase: no drawn ship on screen (system view, zoomed in on a fleet)";

    // ---- weapons ------------------------------------------------------------------------------
    public static string Fire(string family) => TryFamily(family, out var f) ? Fire(f) : $"SpaceFxShowcase: unknown family '{family}' (one of {string.Join(", ", SpaceFxFamilies.All)})";

    public static string Fire(SpaceFxFamily f)
    {
        if (!Pair(out var target, out var tRig, out var shooter, out var sRig)) return NoShips;
        Vector3 tPos = CombatManager.PosOf(target);
        if (f == SpaceFxFamily.PointDefence || f == SpaceFxFamily.Flak)
        {
            // The target's screen catches a round coming in from the shooter's side.
            Vector3 toward = (sRig.CentreWorld - tRig.CentreWorld);
            toward = toward.sqrMagnitude > 1e-6f ? toward.normalized : Vector3.forward;
            Vector3 at = tRig.CentreWorld + toward * Mathf.Max(0.3f, tRig.WorldLength * 2.5f) + Random.insideUnitSphere * tRig.WorldLength * 0.4f;
            var pr0 = ProjectileRenderer.Instance;
            if (pr0 == null) return "SpaceFxShowcase: no ProjectileRenderer";
            pr0.ShowcaseIntercept(target, at, f == SpaceFxFamily.Flak);
            return $"{f}: {target.name}'s screen catches a round";
        }
        var pr = ProjectileRenderer.Instance;
        if (pr == null) return "SpaceFxShowcase: no ProjectileRenderer";
        var w = SpaceFxFamilies.Mount(f);
        if (!sRig.TryMuzzle(tPos, 0, out Vector3 from)) from = sRig.CentreWorld;
        if (shooter == target) from = tRig.CentreWorld + Vector3.right * tRig.WorldLength * 6f;
        pr.Fire(shooter, target, w, from, tPos, 0.01f);
        return $"{f}: {shooter.name} -> {target.name} ({w.name})";
    }

    public static string Volley(string family, int n = 6) => TryFamily(family, out var f) ? Volley(f, n) : Fire(family);

    public static string Volley(SpaceFxFamily f, int n = 6)
    {
        for (int i = 0; i < n; i++) SpaceFx.After(i * 0.15f, () => Fire(f));
        return $"{f}: volley of {n}";
    }

    public static string AllWeapons()
    {
        var all = SpaceFxFamilies.All;
        for (int i = 0; i < all.Length; i++) { var f = all[i]; SpaceFx.After(i * 1.2f, () => Fire(f)); }
        return $"all {all.Length} weapon families, 1.2 s apart";
    }

    static bool TryFamily(string s, out SpaceFxFamily f) => System.Enum.TryParse(s?.Replace(" ", ""), true, out f);

    public static string IonArcs()
    {
        if (!Nearest(out var u, out var rig)) return NoShips;
        Vector3 at = rig.HullContact(rig.CentreWorld + Random.onUnitSphere * rig.WorldLength * 4f);
        SpaceFx.IonHit(rig, at, 0.2f);
        return $"ion arcs on {u.name}";
    }

    public static string LockOn(bool heavy = false)
    {
        if (!Nearest(out var u, out _)) return NoShips;
        SpaceFx.LockOn(u, heavy);
        return $"lock-on brackets on {u.name}";
    }

    public static string Flak(int n = 5)
    {
        if (!Nearest(out var u, out var rig)) return NoShips;
        for (int i = 0; i < n; i++)
        {
            Vector3 at = rig.CentreWorld + Random.onUnitSphere * rig.WorldLength * Random.Range(1.5f, 3f);
            SpaceFx.After(i * 0.18f, () => SpaceFx.FlakBurst(at, 0.5f));
        }
        return $"{n} flak bursts round {u.name}";
    }

    // ---- shields ------------------------------------------------------------------------------
    static bool Shielded(Unit u, ShipLights r) => u.MaxShield > 0;

    public static string ShieldHits(int n = 8, float strength = 0.1f)
    {
        if (!Nearest(out var u, out var rig, Shielded)) return "SpaceFxShowcase: no shielded ship on screen";
        if (u.Shield < u.MaxShield * 0.3f) u.Shield = u.MaxShield;
        var colour = RaceVfx.For(u).shieldColour;
        for (int i = 0; i < n; i++)
        {
            float s = strength * Random.Range(0.3f, 1.6f);
            Vector3 inbound = -Random.onUnitSphere;
            SpaceFx.After(i * 0.14f, () =>
            {
                if (rig == null) return;
                Vector3 at = rig.ShieldStruck(inbound, s, false);
                ExplosionRenderer.Instance?.ShieldSplash(at, colour, Mathf.Clamp01(s * 4f));
            });
        }
        return $"{n} shield hits on {u.name} (strength ~{strength})";
    }

    public static string ShieldLow()
    {
        if (!Nearest(out var u, out var rig, Shielded)) return "SpaceFxShowcase: no shielded ship on screen";
        u.Shield = u.MaxShield * 0.1f;
        rig.ShieldStruck(-Random.onUnitSphere, 0.05f, false);
        return $"{u.name}'s shield at 10% (breaking up; it shows while in a fight or for ~1.3 s after a hit)";
    }

    public static string ShieldCollapse()
    {
        if (!Nearest(out var u, out var rig, Shielded)) return "SpaceFxShowcase: no shielded ship on screen";
        if (u.Shield <= 0.01f) { u.Shield = u.MaxShield * 0.05f; }
        Vector3 inbound = -Random.onUnitSphere;
        // One frame up so the bubble is drawn, then the blow that drops it.
        SpaceFx.After(0.05f, () =>
        {
            if (rig == null) return;
            u.Shield = 0f;
            rig.ShieldStruck(inbound, 0.4f, true);
        });
        return $"{u.name}'s shield collapses";
    }

    // ---- hull ---------------------------------------------------------------------------------
    public static string Scars(int n = 8)
    {
        if (!Nearest(out var u, out var rig)) return NoShips;
        SpaceFxFamily[] fams = { SpaceFxFamily.Laser, SpaceFxFamily.Railgun, SpaceFxFamily.Torpedo, SpaceFxFamily.Plasma };
        for (int i = 0; i < n; i++)
        {
            Vector3 at = rig.HullContact(rig.CentreWorld + Random.onUnitSphere * rig.WorldLength * 4f);
            var fam = fams[i % fams.Length];
            float sev = Random.Range(0.03f, 0.15f);
            SpaceFx.After(i * 0.2f, () =>
            {
                if (rig == null) return;
                SpaceFx.AddScar(u, rig, at, sev, fam);
                ExplosionRenderer.Instance?.Impact(at, new Color(1f, 0.6f, 0.3f), sev, rig.transform, at - rig.CentreWorld, SpaceFxFamilies.Mount(fam));
            });
        }
        return $"{n} scars on {u.name}; they cool from white to dull red over ~10-25 s and leave char";
    }

    static bool NotStation(Unit u, ShipLights r) => u.Info == null || !u.Info.isStation;

    public static string Breach(float hullFraction = 0.3f)
    {
        if (!Nearest(out var u, out var rig, NotStation)) return NoShips;
        u.Health = u.EffectiveHealth * Mathf.Clamp(hullFraction, 0.02f, 1f);
        Vector3 at = rig.HullContact(rig.CentreWorld + Random.onUnitSphere * rig.WorldLength * 4f);
        SpaceFx.BreachFire(rig, at, RaceVfx.For(u));
        for (int i = 0; i < 6; i++) SpaceFx.After(i * 0.25f, () => { if (rig != null) SpaceFx.Frost(at, at - rig.CentreWorld, rig.WorldLength); });
        return $"{u.name} at {Mathf.RoundToInt(hullFraction * 100f)}% hull: breaches vent, lights flicker{(hullFraction < 0.25f ? ", fires" : "")}";
    }

    public static string Repair()
    {
        if (!Nearest(out var u, out _)) return NoShips;
        u.Health = u.EffectiveHealth;
        if (u.MaxShield > 0) u.Shield = u.MaxShield;
        return $"{u.name} repaired";
    }

    // ---- deaths -------------------------------------------------------------------------------
    public static string Pods(int n = 6)
    {
        if (!Nearest(out var u, out var rig)) return NoShips;
        SpaceFx.EscapePods(u, rig.CentreWorld, UnitModelRenderer.VelocityOf(u), n, rig.WorldLength, rig);
        return $"{n} escape pods out of {u.name} (drift ~45 s)";
    }

    static bool Capital(Unit u, ShipLights r) => NotStation(u, r) && CombatManager.HullScale(u) >= 1.3f;
    static bool Small(Unit u, ShipLights r) => NotStation(u, r) && CombatManager.HullScale(u) < 1.0f;

    public static string KillCapital(bool real = true) => Kill(Capital, real, "capital");
    public static string KillSmall(bool real = true) => Kill(Small, real, "small");

    static string Kill(System.Func<Unit, ShipLights, bool> filter, bool real, string what)
    {
        var l = OnScreen(filter);
        if (l.Count == 0) return $"SpaceFxShowcase: no {what} ship on screen";
        var u = l[0].u; var rig = l[0].rig;
        float size = CombatManager.HullScale(u);
        Vector3 at = CombatManager.PosOf(u);
        var cm = CombatManager.Instance;
        if (real && cm != null)
        {
            // Any other ship takes the credit (the nearest); the round is a torpedo big enough for anything.
            var all = OnScreen();
            Unit killer = null;
            for (int i = 0; i < all.Count; i++) if (all[i].u != u) { killer = all[i].u; break; }
            if (killer == null) killer = u;
            cm.ResolveHit(killer, u, Weaponry.Torpedo, 1e7f, at, at + Vector3.right);
            if (!u.IsDestroyed) { u.Health = 0f; cm.ResolveHit(killer, u, Weaponry.Torpedo, 1e7f, at, at + Vector3.right); }
            return $"{u.name} destroyed (hull scale {size:0.00})";
        }
        // Visual only: the death plays round a hull that stays.
        var vel = UnitModelRenderer.VelocityOf(u);
        ExplosionRenderer.Instance?.Death(at, size, false, vel, false);
        SpaceFx.ShipDied(u, at, size, false, vel, false, rig);
        return $"{u.name}: death effects only (hull scale {size:0.00}; the ship is untouched)";
    }

    // ---- jumps --------------------------------------------------------------------------------
    public static string JumpIn(string method) => TryMethod(method, out var m) ? JumpIn(m) : BadMethod(method);
    public static string JumpOut(string method) => TryMethod(method, out var m) ? JumpOut(m) : BadMethod(method);
    public static string JumpIn(FtlMethod m) => JumpAt(m, true);
    public static string JumpOut(FtlMethod m) => JumpAt(m, false);

    static string JumpAt(FtlMethod m, bool arriving)
    {
        if (!Nearest(out var u, out var rig)) return NoShips;
        Vector3 dir = rig.TryHeading(out Vector3 bow, out _) ? bow : Vector3.forward;
        SpaceFx.Jump(m, rig.CentreWorld, dir, arriving, u);
        return $"{m} {(arriving ? "arrival" : "departure")} at {u.name}";
    }

    static bool TryMethod(string s, out FtlMethod m) => System.Enum.TryParse(s?.Replace(" ", ""), true, out m) && m != FtlMethod.Sublight;
    static string BadMethod(string s) => $"SpaceFxShowcase: unknown FTL method '{s}' (Jump, Hyperlane, Warp, Wormhole, Fling)";

    // ---- the lot --------------------------------------------------------------------------------
    /// Everything non-destructive, on a ~35 s timeline (no kills; Breach and Repair touch the nearest hull).
    public static string Tour()
    {
        float t = 0f;
        foreach (var f in SpaceFxFamilies.All) { var ff = f; SpaceFx.After(t, () => Fire(ff)); t += 1.2f; }
        SpaceFx.After(t, () => ShieldHits(8, 0.1f)); t += 2f;
        SpaceFx.After(t, () => ShieldHits(3, 0.6f)); t += 2f;
        SpaceFx.After(t, () => ShieldLow()); t += 2f;
        SpaceFx.After(t, () => ShieldCollapse()); t += 2f;
        SpaceFx.After(t, () => Scars(8)); t += 2.5f;
        SpaceFx.After(t, () => IonArcs()); t += 1f;
        SpaceFx.After(t, () => LockOn()); t += 1f;
        SpaceFx.After(t, () => Flak()); t += 1.5f;
        SpaceFx.After(t, () => Breach(0.2f)); t += 4f;
        SpaceFx.After(t, () => Pods(6)); t += 2f;
        SpaceFx.After(t, () => KillCapital(false)); t += 3f;
        foreach (var m in FtlRules.Methods) { var mm = m; SpaceFx.After(t, () => JumpOut(mm)); t += 1.3f; SpaceFx.After(t, () => JumpIn(mm)); t += 1.3f; }
        SpaceFx.After(t, () => Repair());
        return $"tour started: ~{Mathf.RoundToInt(t)} s";
    }

    public static string Status() => SpaceFx.Stats();
}

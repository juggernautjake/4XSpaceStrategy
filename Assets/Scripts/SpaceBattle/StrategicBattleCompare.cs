using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// STRATEGIC BATTLE — COMPARE: take command vs auto-resolve on the same fleets, headless (2026-12-19)
//
//   StrategicBattle.Compare(seed, runs)            every scenario below, `runs` times each side by side
//   StrategicBattle.Compare(seed, runs, "5v6")     one scenario (name, or a prefix of it)
//   StrategicBattle.Constants()                    the tuning in force (also printed at the top of every report)
//
// Builds both fleets from fresh, detached Units (never added to the galaxy; neutral owner, rank 0, full hull,
// shields, magazines and supply) and runs:
//   (a) ARENA  — the real battle: an SbWorld with no views (SbWorld.headless), both sides AI-controlled (every
//                craft fights freely, nobody retreats), stepped at 50 Hz exactly as StrategicBattle.Simulate
//                does, using the same Spawn / Scale / battle lines as a real battle. Ends when a side has no
//                craft left, or after CompareMaxSeconds, or with no hull damage for 60 s (after 120 s).
//   (b) MAP    — a model of auto-resolve (CombatManager), the same rules with the geometry taken out:
//                every mount of Weaponry.For fires on its own cooldown with Weaponry.ShotDamage while its
//                magazine (Magazines.MagazineScale) or capacitor (Magazines.CapacitorMax, 9 s refill) lasts;
//                each round lands with CombatSpace.HitChance at the shooter's CombatSpace.AccurateRange
//                (where map ships hold, against a target crossing at MapCross u/s; guided rounds and beams
//                always land); interceptable rounds aimed at a side with point defence die (the map's PD,
//                2 a mount every 0.2 s); a hit goes through Shields.VsShield, CombatManager.DesignDefence
//                and ArmouredDamage with the weapon's penetration and the race's firepower; targets are
//                picked by threat (attack + health x 0.05) with coordinated focus (+3 per ally on it), as
//                CombatManager.PickTarget does. No regeneration in combat (as on the map). Not modelled:
//                travel time of rounds, arcs, flight, the distance term in targeting.
//
// REPORT, per scenario: Lanchester odds (Ratio, the prompt's number); for each sim: wins / losses / draws,
// mean ships left a side, mean hull left (share of the side's full hull), mean length; then AGREE: how often
// the two sims' winners match (pairing run i with run i) and the difference in ships lost a side (target: the
// same winner most of the time and within ±1 ship). Then the DELIVERY table: per (shooter size, target size)
// the damage landed per nominal attack-second of exposure (attack of the shooters alive x the target class's
// share of the enemy's hull, integrated over the time the battle was actually being fought), for each sim, and
// the accuracy-table value that would make the arena match the map (current x map / arena). That is the
// number to feed back into AccSmallVsSmall / AccSmallVsCap / AccCapVsSmall / AccCapVsCap.
// ============================================================================================
public static partial class StrategicBattle
{
    public static float CompareMaxSeconds = 480f;   // a run that has not ended by then is a draw
    public static float MapCross = 0.5f;            // map model: crossing speed (u/s) the map's guns aim against (CombatSpace.TypicalCross)
    const float MapDt = 0.05f;
    static readonly Vector3 CompareOrigin = new Vector3(0f, -120000f, 0f);

    sealed class Scenario { public string name; public UnitType[] a, b; }

    static readonly Scenario[] Scenarios =
    {
        new Scenario { name = "fighters 8v8 (Mk II)", a = Rep(UnitType.FighterII, 8), b = Rep(UnitType.FighterII, 8) },
        new Scenario { name = "frigates 4v4", a = Rep(UnitType.Frigate, 4), b = Rep(UnitType.Frigate, 4) },
        new Scenario { name = "capitals vs swarm (2 cruisers v 11 fighters)", a = Rep(UnitType.Cruiser, 2), b = Rep(UnitType.Fighter, 11) },
        new Scenario { name = "5v6 DevStart",
            a = new[] { UnitType.Cruiser, UnitType.Frigate, UnitType.Frigate, UnitType.FighterIII, UnitType.Fighter },
            b = new[] { UnitType.Cruiser, UnitType.Frigate, UnitType.Frigate, UnitType.FighterII, UnitType.FighterII, UnitType.Fighter } },
        new Scenario { name = "10v10 mixed",
            a = new[] { UnitType.Cruiser, UnitType.Cruiser, UnitType.Frigate, UnitType.Frigate, UnitType.Frigate, UnitType.FighterIII, UnitType.FighterIII, UnitType.FighterII, UnitType.FighterII, UnitType.FighterII },
            b = new[] { UnitType.Carrier, UnitType.Cruiser, UnitType.Frigate, UnitType.Frigate, UnitType.Frigate, UnitType.Frigate, UnitType.Bomber, UnitType.Bomber, UnitType.Fighter, UnitType.Fighter } },
    };

    static UnitType[] Rep(UnitType t, int n) { var a = new UnitType[n]; for (int i = 0; i < n; i++) a[i] = t; return a; }

    /// The tuning in force, one line.
    public static string Constants() =>
        $"HpScale {HpScale:0.##} Pace {Pace:0.##} | accuracy table: small>small {AccSmallVsSmall:0.##} small>cap {AccSmallVsCap:0.##} cap>small {AccCapVsSmall:0.##} cap>cap {AccCapVsCap:0.##} | " +
        $"MirrorPointDefence {MirrorPointDefence} | ShieldRegenShare {ShieldRegenShare:0.###}/s | map model: cross {MapCross:0.##} u/s | max {CompareMaxSeconds:0} s";

    // ---- one run's outcome ----
    sealed class Outcome
    {
        public int winner = -1;                         // -1 = draw / timeout
        public readonly int[] left = new int[2], start = new int[2];
        public readonly float[] hull = new float[2];    // share of the side's full hull left
        public float time;
    }

    /// Damage landed and nominal exposure per (shooter small?, target small?) — see the header.
    sealed class Delivery
    {
        public readonly double[,] dealt = new double[2, 2], exposure = new double[2, 2];
        public double Rate(int sc, int tc) => exposure[sc, tc] > 1e-6 ? dealt[sc, tc] / exposure[sc, tc] : double.NaN;
    }

    /// Run every scenario (or the one named) `runs` times in both sims and report. Synchronous; a 10 v 10
    /// arena run takes a few seconds. Mutes the arena audio and restores Unity's random state after.
    public static string Compare(int seed = 1, int runs = 5, string only = null)
    {
        runs = Mathf.Clamp(runs, 1, 100);
        var sb = new StringBuilder(4096);
        sb.AppendLine("COMPARE take command (arena) vs auto-resolve (map model), " + runs + " run(s) each, seed " + seed);
        sb.AppendLine("  " + Constants());
        var dArena = new Delivery(); var dMap = new Delivery();
        var oldState = Random.state;
        bool oldMute = SbAudio.Mute;
        SbAudio.Mute = true;
        float t0 = UnityEngine.Time.realtimeSinceStartup;
        try
        {
            foreach (var sc in Scenarios)
            {
                if (!string.IsNullOrEmpty(only) && !sc.name.StartsWith(only, System.StringComparison.OrdinalIgnoreCase)
                    && sc.name.IndexOf(only, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                var arena = new List<Outcome>(); var map = new List<Outcome>();
                for (int i = 0; i < runs; i++)
                {
                    int s = seed * 7919 + i * 104729 + sc.name.Length;
                    Random.InitState(s);
                    arena.Add(RunArena(Fleet(sc.a, 0), Fleet(sc.b, 1), dArena));
                    map.Add(RunMap(Fleet(sc.a, 0), Fleet(sc.b, 1), new System.Random(s), dMap));
                }
                float odds = Ratio(Fleet(sc.a, 0), Fleet(sc.b, 1));
                sb.AppendLine();
                sb.AppendLine($"[{sc.name}] {sc.a.Length} v {sc.b.Length}, Lanchester odds A x{odds:0.00} ({Odds(odds)})");
                sb.AppendLine("  arena: " + Summary(arena));
                sb.AppendLine("  map:   " + Summary(map));
                sb.AppendLine("  " + Agree(arena, map));
            }
        }
        finally
        {
            Random.state = oldState;
            SbAudio.Mute = oldMute;
        }
        sb.AppendLine();
        sb.AppendLine("DELIVERY (damage landed per nominal attack-second of exposure; map units; arena / HpScale / Pace)");
        string[] cls = { "cap", "small" };
        float[,] k = { { AccCapVsCap, AccCapVsSmall }, { AccSmallVsCap, AccSmallVsSmall } };
        string[,] knob = { { "AccCapVsCap", "AccCapVsSmall" }, { "AccSmallVsCap", "AccSmallVsSmall" } };
        for (int s = 0; s < 2; s++)
            for (int t = 0; t < 2; t++)
            {
                double a = dArena.Rate(s, t), m = dMap.Rate(s, t);
                string sugg = double.IsNaN(a) || double.IsNaN(m) || a <= 1e-6 ? "n/a" : (k[s, t] * Mathf.Clamp((float)(m / a), 0.25f, 4f)).ToString("0.##");
                sb.AppendLine($"  {cls[s],5} > {cls[t],-5}  arena {Fmt(a)}  map {Fmt(m)}  -> {knob[s, t]} now {k[s, t]:0.##}, to match the map ~{sugg}");
            }
        sb.AppendLine($"(took {UnityEngine.Time.realtimeSinceStartup - t0:0.0} s real time)");
        string report = sb.ToString();
        Debug.Log("[StrategicBattle] " + report);
        return report;
    }

    static string Fmt(double v) => double.IsNaN(v) ? "  n/a" : v.ToString("0.000");

    static List<Unit> Fleet(UnitType[] types, int team)
    {
        var list = new List<Unit>();
        for (int i = 0; i < types.Length; i++)
        {
            var info = UnitDatabase.Get(types[i]);
            list.Add(new Unit { id = -100000 - team * 1000 - i, type = types[i], owner = null, name = $"{(team == 0 ? "A" : "B")}{i + 1} {(info != null ? info.name : types[i].ToString())}" });
        }
        return list;
    }

    static string Summary(List<Outcome> o)
    {
        int wa = 0, wb = 0, dr = 0; float la = 0f, lb = 0f, ha = 0f, hb = 0f, t = 0f;
        foreach (var x in o)
        {
            if (x.winner == 0) wa++; else if (x.winner == 1) wb++; else dr++;
            la += x.left[0]; lb += x.left[1]; ha += x.hull[0]; hb += x.hull[1]; t += x.time;
        }
        float n = Mathf.Max(1, o.Count);
        int s0 = o.Count > 0 ? o[0].start[0] : 0, s1 = o.Count > 0 ? o[0].start[1] : 0;
        return $"A wins {wa}, B wins {wb}, draws {dr} | left A {la / n:0.0}/{s0} (hull {ha / n * 100f:0}%), B {lb / n:0.0}/{s1} (hull {hb / n * 100f:0}%) | {t / n:0} s";
    }

    static string Agree(List<Outcome> arena, List<Outcome> map)
    {
        int same = 0; float da = 0f, db = 0f;
        int mA = 0, mB = 0, aA = 0, aB = 0;
        for (int i = 0; i < arena.Count; i++)
        {
            if (arena[i].winner == map[i].winner) same++;
            da += (arena[i].start[0] - arena[i].left[0]) - (map[i].start[0] - map[i].left[0]);
            db += (arena[i].start[1] - arena[i].left[1]) - (map[i].start[1] - map[i].left[1]);
            if (arena[i].winner == 0) aA++; else if (arena[i].winner == 1) aB++;
            if (map[i].winner == 0) mA++; else if (map[i].winner == 1) mB++;
        }
        float n = Mathf.Max(1, arena.Count);
        int arenaFav = aA > aB ? 0 : aB > aA ? 1 : -1, mapFav = mA > mB ? 0 : mB > mA ? 1 : -1;
        bool ok = arenaFav == mapFav && Mathf.Abs(da / n) <= 1f && Mathf.Abs(db / n) <= 1f;
        return $"AGREE: same winner {same}/{arena.Count}; arena loses {da / n:+0.0;-0.0;0.0} ships (A) and {db / n:+0.0;-0.0;0.0} (B) more than the map -> {(ok ? "OK" : "CHECK")}";
    }

    // =========================================================================================
    // (a) ARENA
    // =========================================================================================

    static Outcome RunArena(List<Unit> a, List<Unit> b, Delivery del)
    {
        var host = new GameObject("SbCompare") { hideFlags = HideFlags.HideAndDontSave };
        var w = new SbWorld(host.transform, CompareOrigin) { headless = true, arenaR = ArenaR };
        var o = new Outcome();
        var recs = new List<Rec>();
        try
        {
            foreach (var u in a) recs.Add(NewRec(u, 0, false));
            foreach (var u in b) recs.Add(NewRec(u, 1, false));
            recs.Sort((x, y) => ((int)BattlePrompt.SizeClassOf(y.u)).CompareTo((int)BattlePrompt.SizeClassOf(x.u)));
            for (int team = 0; team < 2; team++)
            {
                var line = new List<Rec>();
                foreach (var r in recs) if (r.team == team && line.Count < UnitCap) line.Add(r);
                PlaceLine(w, line, team);
                o.start[team] = line.Count;
            }
            bool fighting = false;
            w.Dealt += (src, victim, dealt) =>
            {
                fighting = true;
                del.dealt[src.Small ? 1 : 0, victim.Small ? 1 : 0] += dealt / Mathf.Max(0.01f, HpScale * Pace);
            };
            float lastHull = -1f, quiet = 0f, sample = 0f;
            int steps = Mathf.CeilToInt(CompareMaxSeconds / StepDt);
            for (int i = 0; i < steps; i++)
            {
                w.Step(StepDt);
                sample += StepDt;
                if (sample < 0.5f) continue;
                if (fighting) Expose(del, recs, true, sample);
                sample = 0f;
                if (ArenaLeft(recs, 0) == 0 || ArenaLeft(recs, 1) == 0) break;
                float hull = 0f;
                foreach (var r in recs) if (Alive(r)) hull += r.s.hp;
                if (lastHull >= 0f && hull >= lastHull - 0.5f && w.time > 120f) quiet += 0.5f; else quiet = 0f;
                lastHull = hull;
                if (quiet >= 60f) break;
            }
            o.time = w.time;
            for (int team = 0; team < 2; team++)
            {
                o.left[team] = ArenaLeft(recs, team);
                float have = 0f, all = 0f;
                foreach (var r in recs) if (r.team == team && r.s != null) { all += r.s.MaxHp; if (Alive(r)) have += Mathf.Max(0f, r.s.hp); }
                o.hull[team] = all > 0f ? have / all : 0f;
            }
            o.winner = o.left[0] > 0 && o.left[1] == 0 ? 0 : o.left[1] > 0 && o.left[0] == 0 ? 1 : -1;
        }
        finally
        {
            foreach (var r in recs) Magazines.Forget(r.u);   // detached Units: drop their magazine bookkeeping
            w.Clear();
            if (Application.isPlaying) Object.Destroy(host); else Object.DestroyImmediate(host);
        }
        return o;
    }

    static bool Alive(Rec r) => r.s != null && r.s.alive && !r.s.dying && !r.s.jumped;
    static int ArenaLeft(List<Rec> recs, int team) { int n = 0; foreach (var r in recs) if (r.team == team && Alive(r)) n++; return n; }

    /// Exposure for the delivery table: per (shooter class, target class), the attack of the shooters alive x
    /// the target class's share of the enemy's hull left, x dt.
    static void Expose(Delivery del, List<Rec> recs, bool arena, float dt)
    {
        var atk = new float[2, 2]; var hp = new float[2, 2];
        foreach (var r in recs)
        {
            if (!Alive(r)) continue;
            int c = r.s.Small ? 1 : 0;
            atk[r.team, c] += Mathf.Max(0f, r.u.EffectiveAttack);
            hp[r.team, c] += Mathf.Max(0f, r.s.hp);
        }
        AddExposure(del, atk, hp, dt);
    }

    static void AddExposure(Delivery del, float[,] atk, float[,] hp, float dt)
    {
        for (int team = 0; team < 2; team++)
        {
            int foe = 1 - team;
            float tot = hp[foe, 0] + hp[foe, 1];
            if (tot <= 0f) continue;
            for (int sc = 0; sc < 2; sc++)
                for (int tc = 0; tc < 2; tc++)
                    del.exposure[sc, tc] += atk[team, sc] * (hp[foe, tc] / tot) * dt;
        }
    }

    // =========================================================================================
    // (b) MAP — the auto-resolve model (see the header)
    // =========================================================================================

    sealed class MShip
    {
        public Unit u; public int team; public bool small;
        public WeaponInfo[] lo; public float[] cd, rounds;
        public float charge, chargeMax, recharge;
        public float hp, sh, d, threat;
        public int armour, pdMounts;
        public MShip target; public float retarget;
        public bool Dead => hp <= 0f;
    }

    static Outcome RunMap(List<Unit> a, List<Unit> b, System.Random rng, Delivery del)
    {
        var ships = new List<MShip>();
        foreach (var u in a) ships.Add(MapShip(u, 0));
        foreach (var u in b) ships.Add(MapShip(u, 1));
        var o = new Outcome();
        o.start[0] = a.Count; o.start[1] = b.Count;
        float[] pd = new float[2];
        float t = 0f, sample = 0f;
        bool fighting = false;
        var atk = new float[2, 2]; var hpc = new float[2, 2];
        while (t < CompareMaxSeconds)
        {
            t += MapDt;
            int[] pdN = new int[2];
            foreach (var s in ships) if (!s.Dead) pdN[s.team] += s.pdMounts;
            for (int side = 0; side < 2; side++) pd[side] = Mathf.Min(pdN[side] * 2f, pd[side] + pdN[side] * 10f * MapDt);
            foreach (var s in ships)
            {
                if (s.Dead) continue;
                s.charge = Mathf.Min(s.chargeMax, s.charge + s.recharge * MapDt);
                s.retarget -= MapDt;
                if (s.target == null || s.target.Dead || s.retarget <= 0f) { s.target = MapPick(s, ships, rng); s.retarget = 0.35f; }
                var tg = s.target;
                if (tg == null) continue;
                for (int k = 0; k < s.lo.Length; k++)
                {
                    var w = s.lo[k];
                    if (w == null || w.attackShare <= 0f) continue;
                    if (s.cd[k] > 0f) { s.cd[k] -= MapDt; continue; }
                    if (w.range < s.d) continue;
                    int n = Mathf.Max(1, w.salvo);
                    if (w.ammo == AmmoKind.Energy) { if (s.charge < w.energyPerShot * n) continue; s.charge -= w.energyPerShot * n; }
                    else { if (s.rounds[k] < n) continue; s.rounds[k] -= n; }
                    s.cd[k] = w.cooldown;
                    float dmg = Weaponry.ShotDamage(s.u, w);
                    bool catchable = w.interceptable && (w.projectileSpeed > 0f || w.IsGuided);
                    for (int i = 0; i < n && !tg.Dead; i++)
                    {
                        if (catchable && pdN[tg.team] > 0 && pd[tg.team] >= 1f) { pd[tg.team] -= 1f; continue; }
                        if (rng.NextDouble() > CombatSpace.HitChance(w, s.d, MapCross)) continue;
                        float landed = MapHit(s, tg, w, dmg);
                        fighting = true;
                        del.dealt[s.small ? 1 : 0, tg.small ? 1 : 0] += landed;
                    }
                }
            }
            sample += MapDt;
            if (sample >= 0.5f)
            {
                if (fighting)
                {
                    System.Array.Clear(atk, 0, atk.Length); System.Array.Clear(hpc, 0, hpc.Length);
                    foreach (var s in ships) if (!s.Dead) { atk[s.team, s.small ? 1 : 0] += Mathf.Max(0f, s.u.EffectiveAttack); hpc[s.team, s.small ? 1 : 0] += s.hp; }
                    AddExposure(del, atk, hpc, sample);
                }
                sample = 0f;
            }
            if (MapLeft(ships, 0) == 0 || MapLeft(ships, 1) == 0) break;
        }
        o.time = t;
        for (int team = 0; team < 2; team++)
        {
            o.left[team] = MapLeft(ships, team);
            float have = 0f, all = 0f;
            foreach (var s in ships) if (s.team == team) { all += Mathf.Max(1, s.u.EffectiveHealth); if (!s.Dead) have += s.hp; }
            o.hull[team] = all > 0f ? have / all : 0f;
        }
        o.winner = o.left[0] > 0 && o.left[1] == 0 ? 0 : o.left[1] > 0 && o.left[0] == 0 ? 1 : -1;
        return o;
    }

    static int MapLeft(List<MShip> ships, int team) { int n = 0; foreach (var s in ships) if (s.team == team && !s.Dead) n++; return n; }

    static MShip MapShip(Unit u, int team)
    {
        var lo = Weaponry.For(u) ?? System.Array.Empty<WeaponInfo>();
        var s = new MShip
        {
            u = u, team = team, lo = lo, cd = new float[lo.Length], rounds = new float[lo.Length],
            small = !SbSpecs.Hull(HullFor(u)).capital,
            hp = u.Health, sh = u.MaxShield > 0 ? u.Shield : 0f, armour = u.Armor,
            chargeMax = Magazines.CapacitorMax(u),
            d = Mathf.Max(3f, CombatSpace.AccurateRange(lo)),
            threat = u.EffectiveAttack + u.EffectiveHealth * 0.05f + 1f,
        };
        s.charge = s.chargeMax;
        s.recharge = s.chargeMax / 9f;
        float scale = Magazines.MagazineScale(u);
        for (int k = 0; k < lo.Length; k++)
        {
            var w = lo[k];
            if (w == null) continue;
            if (w.cls == WeaponClass.PointDefence) s.pdMounts++;
            if (w.ammo != AmmoKind.Energy) s.rounds[k] = Mathf.Max(1f, w.magazine * scale);
            s.cd[k] = Random.Range(0f, w.cooldown);   // not every gun on the same frame
        }
        return s;
    }

    /// CombatManager.PickTarget without distances: threat, + focus x 6 per ally already on it, + a little noise
    /// standing in for the distance term.
    static MShip MapPick(MShip self, List<MShip> ships, System.Random rng)
    {
        MShip best = null; float bs = float.NegativeInfinity;
        foreach (var o in ships)
        {
            if (o.Dead || o.team == self.team) continue;
            int aiming = 0;
            foreach (var f in ships) if (f != self && !f.Dead && f.team == self.team && f.target == o) aiming++;
            float score = o.threat + CombatManager.DefaultFocus * 6f * aiming - (float)rng.NextDouble() * 3f;
            if (score > bs) { bs = score; best = o; }
        }
        return best;
    }

    /// One round on the map (CombatManager.ResolveHit for catalogue ships). Returns shield + hull damage dealt.
    static float MapHit(MShip s, MShip t, WeaponInfo w, float dmg)
    {
        dmg *= RaceMilitary.Of(s.u).firepower;
        float absorbed = 0f, raw = dmg;
        if (t.sh > 0.01f)
        {
            float k = Shields.VsShield(w);
            float eff = dmg * k;
            absorbed = Mathf.Min(t.sh, eff);
            t.sh -= absorbed;
            raw = Mathf.Max(0f, (eff - absorbed) / Mathf.Max(0.01f, k));
        }
        float dealt = 0f;
        if (raw > 0.001f)
        {
            CombatManager.DesignDefence(t.u, w.cls, out float ev, out float am);
            dealt = CombatManager.ArmouredDamage(raw * ev, t.armour * am, w.penetration);
            t.hp -= dealt;
        }
        return absorbed + dealt;
    }
}

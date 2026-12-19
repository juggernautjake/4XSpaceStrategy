using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SPACE BATTLE MODES — the scripts of the space battle sandbox's fights (2026-12-18)
//
// Jacob: "I want it so that we can do little test battles and stuff in the different settings and
// contexts..." Each mode sets up both sides, runs its waves and judges the objective:
//
//   DOGFIGHT    you and four wingmen against three waves of starfighters, interceptors and gunboats, over a
//               scatter of rocks. Wingmen jump back in while the fight lasts. Win: clear wave 3.
//   FLEET       two battle lines: the cruiser Resolute, a frigate, fighters and bombers against the Iron
//               Verdict and hers (who keeps launching from her hangar). Win: destroy the enemy flagship;
//               lose the Resolute and you lose.
//   ESCORT      three Tallow haulers and a frigate cross to the jump point while raiders strike from the
//               flanks every 30 s (bombers go for the haulers). Win: two or more haulers jump.
//   ASTEROIDS   a dense field round the Deepcut mining rig: rocks are cover and hazard. Win: destroy the rig.
//   SIEGE       (station takeover, phase 1) the Bastion Kor fortress, its frigate and fighters against the
//               Resolute's group. Knock out its shield generators, then its batteries and hangars: the
//               BOARDING WINDOW opens (StationAssault takes over). The station itself cannot be destroyed
//               except by its reactor — the prize is meant to be taken.
//   BOARDING    (station takeover, phase 2) the siege already won: fly a Breacher pod to a breach point
//               (hangar mouths or hull airlocks, marked on the HUD) through the station's surviving point
//               defence. Reaching one fires Boarded(index).
// ============================================================================================
public sealed class SbModes
{
    public SpaceBattleMode mode;
    public string objective = "";
    public string detail = "";
    public int winner = -1;
    public string result = "";
    public int wave;
    public SbShip flagBlue, flagRed, station;
    public readonly List<SbShip> convoy = new List<SbShip>();
    public int convoySaved, convoyLost;
    public bool boardingOpen, boardingRun;
    public int boardedAt = -1;
    public System.Action<int> Boarded;
    public System.Action BoardingOpened;
    float waveT, reinforceT;
    readonly List<SbShip> blueAi = new List<SbShip>();

    public Vector3 BlueSpawn = new Vector3(0f, 0f, -1500f);
    public Quaternion BlueFacing = Quaternion.identity;
    public static readonly Vector3 JumpPoint = new Vector3(0f, 200f, 4300f);

    // =========================================================================================
    // setup
    // =========================================================================================

    public void Setup(SbWorld w, SpaceBattleMode m, bool boarding)
    {
        mode = m;
        w.mode = this;
        switch (m)
        {
            case SpaceBattleMode.Dogfight:
                w.arenaR = 3600f;
                Rocks(w, 77, new Vector3(1800f, 0f, 300f), new Vector3(900f, 400f, 1400f), 160, null);
                Wingmen(w, BlueSpawn, new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Interceptor }, null);
                Wave(w);
                break;
            case SpaceBattleMode.Fleet:
                w.arenaR = 7000f;
                BlueSpawn = new Vector3(0f, 60f, -2000f);
                flagBlue = Capital(w, SbHull.Capital, 0, new Vector3(0f, 0f, -2500f), Quaternion.identity, "Resolute");
                Capital(w, SbHull.Frigate, 0, new Vector3(-700f, 120f, -2300f), Quaternion.identity, null);
                flagRed = Capital(w, SbHull.Capital, 1, new Vector3(0f, 0f, 2500f), Quaternion.Euler(0f, 180f, 0f), "Iron Verdict");
                Capital(w, SbHull.Frigate, 1, new Vector3(700f, -100f, 2300f), Quaternion.Euler(0f, 180f, 0f), null);
                Rocks(w, 91, new Vector3(2600f, 0f, 0f), new Vector3(700f, 300f, 2400f), 220, null);
                Wingmen(w, BlueSpawn, new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Interceptor, SbHull.Bomber, SbHull.Bomber, SbHull.Bomber, SbHull.Gunboat }, null);
                Squadron(w, 1, new Vector3(0f, 100f, 1900f), new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Interceptor, SbHull.Bomber, SbHull.Bomber, SbHull.Bomber, SbHull.Gunboat });
                break;
            case SpaceBattleMode.Escort:
                w.arenaR = 7000f;
                BlueSpawn = new Vector3(0f, 80f, -3600f);
                for (int i = 0; i < 3; i++)
                {
                    var f = Capital(w, SbHull.Freighter, 0, new Vector3((i - 1) * 260f, (i % 2) * 60f, -3900f + Mathf.Abs(i - 1) * -120f), Quaternion.identity, $"Tallow {i + 1}");
                    f.brain.waypoint = w.origin + JumpPoint + new Vector3((i - 1) * 260f, 0f, 0f); f.brain.hasWaypoint = true;
                    convoy.Add(f);
                }
                var fr = Capital(w, SbHull.Frigate, 0, new Vector3(-450f, 40f, -3700f), Quaternion.identity, null);
                fr.brain = new SbBrain(fr, SbBrain.Role.Freighter) { waypoint = w.origin + JumpPoint + new Vector3(-500f, 0f, 0f), hasWaypoint = true };
                Wingmen(w, BlueSpawn, new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Gunboat }, convoy[1]);
                Rocks(w, 33, new Vector3(-2200f, 0f, 0f), new Vector3(800f, 400f, 2600f), 180, null);
                waveT = 12f;
                break;
            case SpaceBattleMode.Asteroids:
                w.arenaR = 5200f;
                BlueSpawn = new Vector3(0f, 0f, -2600f);
                station = Capital(w, SbHull.MiningRig, 1, new Vector3(0f, 0f, 1800f), Quaternion.Euler(0f, 30f, 0f), null);
                station.launchesFighters = true;
                Rocks(w, 1234, new Vector3(0f, 0f, 900f), new Vector3(3200f, 900f, 2600f), 760,
                      new List<Vector4> { new Vector4(w.origin.x, w.origin.y, w.origin.z + 1800f, 360f), new Vector4(w.origin.x, w.origin.y, w.origin.z - 2600f, 500f) });
                Wingmen(w, BlueSpawn, new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Bomber, SbHull.Bomber, SbHull.Gunboat }, null);
                Squadron(w, 1, new Vector3(0f, 150f, 1300f), new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Interceptor, SbHull.Gunboat, SbHull.Gunboat, SbHull.Fighter });
                break;
            case SpaceBattleMode.Siege:
                w.arenaR = 7000f;
                BlueSpawn = new Vector3(0f, 60f, -2000f);
                station = Capital(w, SbHull.Station, 1, new Vector3(0f, 0f, 2600f), Quaternion.identity, null);
                station.immortal = true; station.launchesFighters = true;
                flagBlue = Capital(w, SbHull.Capital, 0, new Vector3(0f, 0f, -2500f), Quaternion.identity, "Resolute");
                Capital(w, SbHull.Frigate, 1, new Vector3(-700f, 150f, 1900f), Quaternion.Euler(0f, 180f, 0f), null);
                Rocks(w, 5, new Vector3(-2400f, 0f, 1600f), new Vector3(900f, 400f, 1500f), 160, null);
                Wingmen(w, BlueSpawn, new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Bomber, SbHull.Bomber, SbHull.Bomber, SbHull.Bomber, SbHull.Gunboat }, null);
                Squadron(w, 1, new Vector3(0f, 200f, 1900f), new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Interceptor, SbHull.Gunboat, SbHull.Fighter });
                if (boarding) OpenBoarding(w, true);
                break;
        }
        UpdateObjective(w);
    }

    void Rocks(SbWorld w, int seed, Vector3 centre, Vector3 half, int count, List<Vector4> keepOut)
    {
        if (w.rocks == null) w.rocks = new SbAsteroids(w.fx);
        var ko = keepOut ?? new List<Vector4>();
        foreach (var s in w.ships) if (s.Capital) ko.Add(new Vector4(s.pos.x, s.pos.y, s.pos.z, s.boundR + 60f));
        ko.Add(new Vector4(w.origin.x + BlueSpawn.x, w.origin.y + BlueSpawn.y, w.origin.z + BlueSpawn.z, 250f));
        w.rocks.Generate(seed, w.origin + centre, half, count, ko, SpaceBattleSandbox.SunPos);
    }

    SbShip Capital(SbWorld w, SbHull h, int team, Vector3 at, Quaternion rot, string name)
    {
        var s = w.Spawn(h, team, at, rot, name);
        s.brain = new SbBrain(s, SbBrain.RoleFor(h));
        s.speed = 0f; s.vel = Vector3.zero;
        s.launchesFighters = s.HasLive(SbSubKind.Hangar);
        return s;
    }

    void Wingmen(SbWorld w, Vector3 at, SbHull[] hulls, SbShip ward)
    {
        for (int i = 0; i < hulls.Length; i++)
        {
            Vector3 p = at + new Vector3((i % 2 == 0 ? -1f : 1f) * (40f + (i / 2) * 35f), (i % 3 - 1) * 12f, -30f - (i / 2) * 25f);
            var s = w.Spawn(hulls[i], 0, p, BlueFacing);
            s.brain = new SbBrain(s, SbBrain.RoleFor(hulls[i]));
            s.ward = ward;
            blueAi.Add(s);
        }
    }

    void Squadron(SbWorld w, int team, Vector3 at, SbHull[] hulls)
    {
        Quaternion face = Quaternion.LookRotation(-at.normalized + Vector3.up * 0.01f);
        for (int i = 0; i < hulls.Length; i++)
        {
            Vector3 p = at + new Vector3((i % 4 - 1.5f) * 60f, (i % 3 - 1) * 30f, (i / 4) * 60f);
            var s = w.Spawn(hulls[i], team, p, face);
            s.brain = new SbBrain(s, SbBrain.RoleFor(hulls[i]));
            s.wave = wave;
        }
    }

    /// The next wave of raiders (dogfight / escort).
    void Wave(SbWorld w)
    {
        wave++;
        if (mode == SpaceBattleMode.Dogfight)
        {
            Vector3 at = new Vector3(Random.Range(-600f, 600f), Random.Range(-200f, 300f), 1900f);
            if (wave == 1) Squadron(w, 1, at, new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Fighter });
            else if (wave == 2) Squadron(w, 1, at, new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Interceptor, SbHull.Interceptor });
            else Squadron(w, 1, at, new[] { SbHull.Fighter, SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Interceptor, SbHull.Gunboat, SbHull.Gunboat, SbHull.Fighter });
            foreach (var s in w.ships) if (s.team == 1 && s.wave == wave - 1 + 1) w.fx.Flash(s.pos, 25f, new Color(1.4f, 1.2f, 2.4f), 0.4f);
            w.Banner($"WAVE {wave} INBOUND", 2.5f);
        }
        else if (mode == SpaceBattleMode.Escort)
        {
            // From a flank, level with the convoy.
            SbShip lead = null; foreach (var c in convoy) if (c.alive && !c.jumped) { lead = c; break; }
            Vector3 cz = lead != null ? lead.pos - w.origin : Vector3.zero;
            float side = wave % 2 == 0 ? 1f : -1f;
            Vector3 at = new Vector3(side * 2200f, Random.Range(-300f, 300f), cz.z + 1200f);
            var hulls = wave < 3 ? new[] { SbHull.Bomber, SbHull.Bomber, SbHull.Fighter, SbHull.Fighter, SbHull.Fighter }
                                 : new[] { SbHull.Bomber, SbHull.Bomber, SbHull.Bomber, SbHull.Fighter, SbHull.Fighter, SbHull.Interceptor, SbHull.Gunboat };
            Squadron(w, 1, at, hulls);
            w.Banner($"RAIDERS INBOUND — {(side > 0 ? "STARBOARD" : "PORT")} FLANK", 2.5f);
        }
    }

    // =========================================================================================
    // per step
    // =========================================================================================

    public void Step(SbWorld w, float dt)
    {
        if (winner >= 0) { UpdateObjective(w); return; }
        switch (mode)
        {
            case SpaceBattleMode.Dogfight:
                if (w.Alive(1) == 0) { if (wave >= 3) End(w, 0, "All three waves destroyed."); else Wave(w); }
                Reinforce(w, dt, 4);
                break;
            case SpaceBattleMode.Fleet:
                Reinforce(w, dt, 6);
                break;
            case SpaceBattleMode.Escort:
                waveT -= dt;
                if (waveT <= 0f && wave < 6) { waveT = 30f; Wave(w); }
                for (int i = 0; i < convoy.Count; i++)
                {
                    var c = convoy[i];
                    if (!c.alive || c.jumped || c.dying) continue;
                    if ((c.pos - c.brain.waypoint).sqrMagnitude < 180f * 180f)
                    {
                        c.jumped = true; convoySaved++;
                        w.fx.Beam(c.pos, c.pos + c.Fwd * 3000f, new Color(1f, 1.4f, 2.6f), 30f, 0.6f);
                        w.fx.Flash(c.pos, 120f, new Color(1.4f, 1.8f, 3f), 0.5f);
                        w.AddFeed($"{c.name} jumped to safety", new Color(0.6f, 1f, 0.6f));
                        c.alive = false;
                    }
                }
                if (convoySaved >= 2 && convoySaved + convoyLost >= convoy.Count) End(w, 0, $"{convoySaved} of {convoy.Count} haulers reached the jump point.");
                else if (convoyLost >= 2) End(w, 1, $"{convoyLost} haulers lost.");
                Reinforce(w, dt, 3);
                break;
            case SpaceBattleMode.Asteroids:
                Reinforce(w, dt, 4);
                break;
            case SpaceBattleMode.Siege:
                if (!boardingOpen && station != null && station.alive && !station.HasLive(SbSubKind.ShieldGen) && !station.HasLive(SbSubKind.Turret) && !station.HasLive(SbSubKind.Hangar))
                    OpenBoarding(w, false);
                if (boardingRun) BoardingCheck(w);
                Reinforce(w, dt, 6);
                break;
        }
        UpdateObjective(w);
    }

    /// Blue's AI wingmen jump back in (one every 20 s) while the fight lasts.
    void Reinforce(SbWorld w, float dt, int keep)
    {
        reinforceT -= dt;
        if (reinforceT > 0f) return;
        reinforceT = 20f;
        int alive = 0;
        for (int i = blueAi.Count - 1; i >= 0; i--) { if (blueAi[i].alive && !blueAi[i].dying) alive++; else blueAi.RemoveAt(i); }
        if (alive >= keep) return;
        var hull = Random.value < 0.3f ? SbHull.Interceptor : (mode == SpaceBattleMode.Fleet || mode == SpaceBattleMode.Siege) && Random.value < 0.35f ? SbHull.Bomber : SbHull.Fighter;
        Vector3 at = BlueSpawn + Random.insideUnitSphere * 120f;
        var s = w.Spawn(hull, 0, at, BlueFacing);
        s.brain = new SbBrain(s, SbBrain.RoleFor(hull)) { leader = w.player };
        s.ward = convoy.Count > 0 ? convoy[Random.Range(0, convoy.Count)] : null;
        if (s.ward != null && !s.ward.alive) s.ward = null;
        blueAi.Add(s);
        w.fx.Flash(s.pos, 40f, new Color(1.2f, 1.6f, 2.6f), 0.5f);
        w.AddFeed($"{s.name} joins the fight", new Color(0.6f, 0.8f, 1f));
    }

    public void ShipKilled(SbWorld w, SbShip v, SbShip killer)
    {
        if (winner >= 0) return;
        if (convoy.Contains(v)) convoyLost++;
        if (mode == SpaceBattleMode.Fleet)
        {
            if (v == flagRed) End(w, 0, "The Iron Verdict is destroyed.");
            else if (v == flagBlue) End(w, 1, "The Resolute is lost.");
        }
        else if (mode == SpaceBattleMode.Asteroids && v == station) End(w, 0, "The Deepcut rig is destroyed.");
        else if (mode == SpaceBattleMode.Siege)
        {
            if (v == station) End(w, 0, "Bastion Kor destroyed (its reactor went) — nothing left to board.");
            else if (v == flagBlue) End(w, 1, "The Resolute is lost.");
        }
    }

    public void SubDestroyed(SbWorld w, SbShip ship, SbSub sub, SbShip src) { }

    public bool AllowLaunch(SbWorld w, SbShip s) => winner < 0;
    public int FighterCap(int team) => team == 0 ? 12 : 14;

    public void OpenBoarding(SbWorld w, bool silentSetup)
    {
        if (boardingOpen) return;
        boardingOpen = true;
        if (station != null)
        {
            // Phase 2 straight away: the siege is over (every gun and generator silent).
            foreach (var s in station.subs)
                if (silentSetup && (s.kind == SbSubKind.ShieldGen || s.kind == SbSubKind.Turret || s.kind == SbSubKind.Hangar)) { s.alive = false; s.hp = 0f; if (s.view != null) s.view.gameObject.SetActive(false); }
            station.shield = 0f; station.shieldBroken = true; station.launchesFighters = false;
        }
        if (!silentSetup) { w.Banner("BOARDING WINDOW OPEN — B: LAUNCH BOARDING CRAFT", 5f); w.AddFeed("Station defences down: boarding window open", new Color(1f, 0.9f, 0.4f)); }
        BoardingOpened?.Invoke();
    }

    void BoardingCheck(SbWorld w)
    {
        var p = w.player;
        if (p == null || !p.alive || p.hull != SbHull.BoardingCraft || station == null || station.breachPoints == null) return;
        for (int i = 0; i < station.breachPoints.Length; i++)
        {
            Vector3 bp = station.World(station.breachPoints[i]);
            if ((p.pos - bp).sqrMagnitude < 75f * 75f && p.speed < 110f)
            {
                boardedAt = i;
                boardingRun = false;
                w.fx.Explosion(bp, 20f, new Color(2.4f, 1.4f, 0.5f), false);
                w.Banner("BREACH! BOARDING PARTY AWAY", 2.5f);
                End(w, 0, $"Breached the station at {BreachName(i)}.");
                Boarded?.Invoke(i);
                return;
            }
        }
    }

    public string BreachName(int i) => station != null && station.hull == SbHull.Station ? (i < 2 ? (i == 0 ? "the east hangar" : "the west hangar") : (i == 2 ? "the south ring airlock" : "the north ring airlock")) : "the hangar";
    public bool BreachIsHangar(int i) => i < 2;

    void End(SbWorld w, int win, string why)
    {
        if (winner >= 0) return;
        winner = win;
        result = (win == 0 ? "VICTORY — " : "DEFEAT — ") + why;
        w.Banner(result, 6f);
        w.AddFeed(result, win == 0 ? new Color(0.6f, 1f, 0.6f) : new Color(1f, 0.5f, 0.4f));
    }

    void UpdateObjective(SbWorld w)
    {
        switch (mode)
        {
            case SpaceBattleMode.Dogfight:
                objective = $"Destroy the raiders — wave {wave}/3";
                detail = $"{w.Alive(1)} enemy craft left";
                break;
            case SpaceBattleMode.Fleet:
                objective = "Destroy the enemy flagship IRON VERDICT";
                detail = flagRed != null && flagRed.alive ? $"Iron Verdict: shield {flagRed.Shield01 * 100f:0}% hull {flagRed.Hull01 * 100f:0}% · generators {flagRed.CountLive(SbSubKind.ShieldGen)}/{flagRed.CountAll(SbSubKind.ShieldGen)}" : "Iron Verdict destroyed";
                if (flagBlue != null) detail += flagBlue.alive ? $" · Resolute hull {flagBlue.Hull01 * 100f:0}%" : " · Resolute LOST";
                break;
            case SpaceBattleMode.Escort:
                objective = "Escort the haulers to the jump point";
                int en = 0; foreach (var c in convoy) if (c.alive && !c.jumped) en++;
                detail = $"{en} en route · {convoySaved} jumped · {convoyLost} lost · wave {wave}";
                break;
            case SpaceBattleMode.Asteroids:
                objective = "Destroy the Deepcut mining rig";
                detail = station != null && station.alive ? $"Rig: shield {station.Shield01 * 100f:0}% hull {station.Hull01 * 100f:0}% · generators {station.CountLive(SbSubKind.ShieldGen)}/{station.CountAll(SbSubKind.ShieldGen)} · reactor {(station.HasLive(SbSubKind.Reactor) ? "intact" : "gone")}" : "Rig destroyed";
                break;
            case SpaceBattleMode.Siege:
                if (station == null) break;
                if (boardingRun) { objective = "Fly the Breacher pod to a breach point"; detail = "Hangar mouths or ring airlocks (yellow markers) · slow below 110 m/s inside 75 m"; }
                else if (!boardingOpen)
                {
                    objective = station.HasLive(SbSubKind.ShieldGen) ? "Knock out Bastion Kor's shield generators" : "Silence the station's batteries and hangars";
                    detail = $"Generators {station.CountLive(SbSubKind.ShieldGen)}/{station.CountAll(SbSubKind.ShieldGen)} · batteries {station.CountLive(SbSubKind.Turret)}/{station.CountAll(SbSubKind.Turret)} · hangars {station.CountLive(SbSubKind.Hangar)}/{station.CountAll(SbSubKind.Hangar)}";
                }
                else { objective = "Boarding window open — press B to launch the boarding craft"; detail = "Or keep fighting; the station's point defence is still live"; }
                break;
        }
    }
}

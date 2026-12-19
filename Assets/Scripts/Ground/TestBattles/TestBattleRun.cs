using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// TEST BATTLE RUN — the referee of a running test battle: modes, score, respawns, the results card
// (2026-12-18)
//
// Jacob: "I want it so that we can do little test battles and stuff in the different settings and
// contexts..."
//
// Lives under the battle's GcWorld (so it goes when the battle goes). Each step it counts deaths (soldiers
// and vehicles) per side and applies the MODE:
//   Conquest        the capture points and bars (GcObjectives) decide it.
//   Team deathmatch first side to the kill limit (a soldier or a vehicle is one kill).
//   Assault         blue must take red's gate and base (and hold both 30 s) before the time limit.
//   Survival waves  red comes in waves from its side (bigger each time, armour from wave 2); clear them all
//                   to win; lose if every blue soldier is down at once.
//   Sandbox         no end: destroyed vehicles come back after 20 s, squads reinforce for ever.
// When a side wins, the results card (IMGUI, the project's dark panel look) shows the winner, kills, the
// player's and each side's accuracy and the time, with Restart, Change setup, Keep playing and Exit.
// Transports that put troops down (landing craft ramp, APC / dropship troop drop) land a real squad.
// ============================================================================================
[DefaultExecutionOrder(10060)]
public class TestBattleRun : MonoBehaviour
{
    public sealed class VehicleSlot
    {
        public VehicleKind kind;
        public int team, index;
        public bool ai, player;
        public VehicleBase vehicle;
        public Vector3 spawnAt;
        public float yaw, deadT;
        public bool counted;
    }

    public static TestBattleRun I { get; private set; }

    public TbSetup setup;
    public GcWorld w;
    public TestBattleBuilder.Layout layout;
    public readonly List<VehicleSlot> slots = new List<VehicleSlot>();
    public readonly int[] kills = new int[2], soldierLosses = new int[2], vehicleLosses = new int[2];
    public float started, endedAt = -1f;
    public int wave, wavesSpawned;
    float waveT;
    readonly Dictionary<Combatant, GcLife> lastLife = new Dictionary<Combatant, GcLife>();
    bool cardHidden;
    int troopN;
    TbMode mode;

    public bool Finished => w != null && w.winner >= 0;
    public TbMode Mode => mode;

    public static TestBattleRun Attach(GcWorld world, TbSetup s, TestBattleBuilder.Layout layout, List<VehicleSlot> slots)
    {
        var go = new GameObject("TestBattleRun");
        go.transform.SetParent(world.Root, false);
        var r = go.AddComponent<TestBattleRun>();
        I = r;
        r.w = world; r.setup = s; r.layout = layout; r.slots.AddRange(slots);
        r.started = world.time;
        bool land = layout != null && layout.hasLand[0] && layout.hasLand[1];
        r.mode = !land && (s.mode == TbMode.Conquest || s.mode == TbMode.Assault) ? TbMode.TeamDeathmatch : s.mode;
        foreach (var c in world.all) r.lastLife[c] = c.life;
        VehicleBase.TroopsDeployed += r.OnTroops;
        if (r.mode == TbMode.Survival) r.waveT = 6f;   // the first wave arrives after a short breather
        return r;
    }

    void OnDestroy()
    {
        if (I == this) I = null;
        VehicleBase.TroopsDeployed -= OnTroops;
    }

    void Update()
    {
        if (w == null || w.paused) return;
        Tick(Mathf.Min(Time.unscaledDeltaTime, 0.05f));
    }

    // ---- the referee ------------------------------------------------------------------------------

    /// One step of the rules (Update calls it; TestBattleLauncher.Simulate calls it after each world step).
    public void Tick(float dt)
    {
        if (w == null) return;
        // Soldier deaths.
        for (int i = 0; i < w.all.Count; i++)
        {
            var c = w.all[i];
            lastLife.TryGetValue(c, out var before);
            if (c.life == GcLife.Dead && before != GcLife.Dead) { soldierLosses[c.team]++; kills[1 - c.team]++; }
            lastLife[c] = c.life;
        }
        // Vehicle losses (and sandbox respawns).
        foreach (var s in slots)
        {
            if (s.vehicle == null) continue;
            if (s.vehicle.Dead && !s.counted) { s.counted = true; vehicleLosses[s.team]++; kills[1 - s.team]++; }
            if (s.vehicle.Dead && mode == TbMode.Sandbox && !s.player)
            {
                s.deadT += dt;
                if (s.deadT > 20f) Respawn(s);
            }
        }
        if (w.winner >= 0) { if (endedAt < 0f) EndNow(); return; }
        float t = w.time - started;
        // The opening push ends on contact (or after OpeningPush s): back to taking the points.
        var push = TestBattleBuilder.Pushing;
        for (int i = push.Count - 1; i >= 0; i--)
        {
            var sq = push[i];
            bool contact = w.time - sq.lastThreatT < 4f;
            if (contact || t > TestBattleBuilder.OpeningPush || sq.order != SquadOrder.Attack)
            {
                if (sq.order == SquadOrder.Attack) sq.SetOrder(SquadOrder.Advance, sq.orderPos);
                push.RemoveAt(i);
            }
        }
        switch (mode)
        {
            case TbMode.TeamDeathmatch:
                for (int k = 0; k < 2; k++)
                    if (kills[k] >= setup.killLimit) { End(k, $"{(k == 0 ? "Blue" : "Red")} reached {setup.killLimit} kills ({kills[0]} - {kills[1]})."); return; }
                if (SideWiped(1) && t > 5f) End(0, "Every red soldier and vehicle is down.");
                else if (SideWiped(0) && t > 5f && w.player.life == GcLife.Dead) End(1, "Every blue soldier and vehicle is down.");
                break;
            case TbMode.Assault:
                if (t >= setup.timeLimit) End(1, $"Red held its base for {setup.timeLimit / 60f:0.#} minutes.");
                break;
            case TbMode.Survival:
                waveT -= dt;
                bool clear = w.Alive(1) == 0 && LiveVehicles(1) == 0;
                if (wavesSpawned >= setup.waves && clear) { End(0, $"Held the line: all {setup.waves} waves beaten."); return; }
                if (wavesSpawned < setup.waves && (waveT <= 0f || (clear && wavesSpawned > 0 && waveT < 40f))) SpawnWave();
                if (BlueAllDown() && t > 8f) End(1, $"Overrun on wave {wavesSpawned}.");
                break;
        }
    }

    bool SideWiped(int team) => w.Alive(team) == 0 && LiveVehicles(team) == 0 && (team != 0 || w.player.life != GcLife.Alive);

    int LiveVehicles(int team)
    {
        int n = 0;
        foreach (var s in slots) if (s.team == team && s.vehicle != null && !s.vehicle.Dead) n++;
        return n;
    }

    bool BlueAllDown()
    {
        foreach (var c in w.all) if (c.team == 0 && c.life == GcLife.Alive) return false;
        return LiveVehicles(0) == 0;
    }

    void End(int winner, string why)
    {
        if (w.winner >= 0) return;
        w.winner = winner;
        w.result = (winner == 0 ? "VICTORY — " : "DEFEAT — ") + why;
        w.AddFeed(w.result, w.teamColor[winner]);
        w.Message(w.result);
        EndNow();
    }

    void EndNow()
    {
        endedAt = w.time;
        cardHidden = false;
        if (GcPlayer.I != null) GcPlayer.I.inputEnabled = false;   // free the cursor for the card
        Debug.Log($"[TestBattle] {setup.name} over: {w.result} | {Summary()}");
    }

    void SpawnWave()
    {
        wave++; wavesSpawned++;
        waveT = 45f;
        int redSp = SpeciesDatabase.All.Count > 2 ? 2 : 0;
        int n = Mathf.Min(6, Mathf.Max(1, setup.red.squads) + (wave - 1) / 2);
        Vector3 B = w.spawn[1], A = w.spawn[0];
        Vector3 side = Vector3.Cross(Vector3.up, (B - A).normalized);
        int rn = wave * 7;
        for (int i = 0; i < n; i++)
        {
            Vector3 at = w.FindStand(B + side * ((i % 2 == 0 ? 1f : -1f) * (20f + 18f * (i / 2))), 40f);
            var sq = GroundCombatSandbox.MakeSquad(w, $"Wave {wave}-{i + 1}", 1, redSp, at, TbSetup.Classes(setup.red.mix, i + wave), TestBattleBuilder.RedNames, ref rn, SquadOrder.Attack);
            sq.noReinforce = true;
            sq.SetOrder(SquadOrder.Attack, A);
            foreach (var m in sq.members) lastLife[m] = m.life;
        }
        // Armour from wave 2: one red vehicle slot per wave, in order.
        if (wave >= 2)
            foreach (var s in slots)
                if (s.team == 1 && s.vehicle == null) { TestBattleBuilder.SpawnSlot(w, s, layout, setup); if (s.vehicle != null) s.vehicle.GetComponent<VehicleAI>().advanceTo = A; break; }
        w.Message($"Wave {wave} of {setup.waves}: {n} squad{(n > 1 ? "s" : "")} incoming");
        w.AddFeed($"Wave {wave} / {setup.waves}", w.teamColor[1]);
    }

    void Respawn(VehicleSlot s)
    {
        var old = s.vehicle;
        if (old != null) { old.Retire(); GroundCombatSandbox.Vehicles.Remove(old); Destroy(old.gameObject); }
        s.vehicle = null; s.counted = false; s.deadT = 0f;
        TestBattleBuilder.SpawnSlot(w, s, layout, setup);
        if (s.vehicle != null) w.AddFeed($"{s.vehicle.DisplayName} back in the fight", w.teamColor[s.team]);
    }

    /// A transport put troops down: make them a real squad of its side.
    void OnTroops(VehicleBase v, Vector3 at, int n)
    {
        if (w == null || v == null || !GroundCombatSandbox.Vehicles.Contains(v)) return;
        // The vehicle code also stands a static "Deployed squad" model there: replace it with soldiers.
        var parent = v.transform.parent;
        if (parent != null && parent.childCount > 0)
        {
            var lastChild = parent.GetChild(parent.childCount - 1);
            if (lastChild != null && lastChild.name == "Deployed squad") Destroy(lastChild.gameObject);
        }
        int team = v.Team;
        int sp = team == 0 ? w.player.loadout.species : (SpeciesDatabase.All.Count > 2 ? 2 : 0);
        var classes = TbSetup.Classes(setup.Side(team).mix, troopN);
        var list = new SoldierClass[Mathf.Clamp(n, 2, 6)];
        for (int i = 0; i < list.Length; i++) list[i] = classes[i % classes.Length];
        int nn = troopN * 5 + team * 3;
        var sq = GroundCombatSandbox.MakeSquad(w, $"Landing party {++troopN}", team, sp, at, list, team == 0 ? TestBattleBuilder.BlueNames : TestBattleBuilder.RedNames, ref nn, SquadOrder.Advance);
        if (w.objectives.points.Count == 0) sq.SetOrder(SquadOrder.Attack, w.spawn[1 - team]);
        foreach (var m in sq.members) lastLife[m] = m.life;
        w.Message($"{sq.members.Count} troops ashore from the {v.DisplayName}");
    }

    // ---- reports --------------------------------------------------------------------------------

    public string Summary()
    {
        var me = w.player;
        float t = (endedAt >= 0f ? endedAt : w.time) - started;
        int ph = w.hitsLanded, ps = w.playerShots;
        return $"time {Mathf.FloorToInt(t / 60f)}:{Mathf.FloorToInt(t % 60f):00} | kills blue {kills[0]} red {kills[1]} | losses blue {soldierLosses[0]} soldiers {vehicleLosses[0]} vehicles, red {soldierLosses[1]} soldiers {vehicleLosses[1]} vehicles" +
               $" | you {me.kills} kills {me.deaths} deaths, accuracy {GroundCombatSandbox.Pct(ph, ps)} ({ph}/{ps}) | soldier accuracy blue {GroundCombatSandbox.Pct(w.hitsBy[0], w.shotsBy[0])} red {GroundCombatSandbox.Pct(w.hitsBy[1], w.shotsBy[1])}" +
               $" | rounds stopped by cover {w.blockedShots}";
    }

    /// Where the two sides are: alive soldiers' centroids and the gap between them, then each squad's order,
    /// distance to its goal and its leader's state (to see why the sides do or do not meet).
    public string Contact()
    {
        var cen = new Vector3[2]; var n = new int[2];
        foreach (var c in w.all) if (c.life == GcLife.Alive && c.team >= 0 && c.team < 2 && c.vehicle == null) { cen[c.team] += c.pos; n[c.team]++; }
        var sb = new StringBuilder();
        for (int k = 0; k < 2; k++) if (n[k] > 0) cen[k] /= n[k];
        sb.Append($"Soldiers: blue {n[0]} at {(n[0] > 0 ? w.Local(cen[0]).ToString() : "-")}, red {n[1]} at {(n[1] > 0 ? w.Local(cen[1]).ToString() : "-")}");
        if (n[0] > 0 && n[1] > 0) sb.Append($", {Vector3.Distance(cen[0], cen[1]):0} m apart");
        sb.Append($" (start {Vector3.Distance(w.spawn[0], w.spawn[1]):0} m apart; opening push {TestBattleBuilder.Pushing.Count} squads)");
        foreach (var sq in w.squads)
        {
            if (sq.AliveCount == 0) continue;
            var l = sq.Leader;
            Vector3 cc = sq.Centroid();
            sb.Append($"\n  {sq.name} [{(sq.team == 0 ? "B" : "R")}] {sq.AliveCount} alive, {sq.order}{(sq.objective >= 0 && sq.objective < w.objectives.points.Count ? " " + w.objectives.points[sq.objective].name : "")}, {Vector3.Distance(cc, sq.orderPos):0} m to goal, path {sq.pathIdx}/{sq.path.Count}, leader {(l == null ? "-" : l.isPlayer ? "you" : l.brain?.state)}");
        }
        return sb.ToString();
    }

    public string ModeLine()
    {
        switch (mode)
        {
            case TbMode.TeamDeathmatch: return $"Team deathmatch to {setup.killLimit}: blue {kills[0]} - red {kills[1]}";
            case TbMode.Assault: return $"Assault: take red's gate and base — {Mathf.Max(0f, setup.timeLimit - (w.time - started)):0} s left";
            case TbMode.Survival: return $"Survival: wave {wavesSpawned} / {setup.waves}, red left {w.Alive(1)} + {LiveVehicles(1)} vehicles";
            case TbMode.Sandbox: return $"Sandbox: kills blue {kills[0]} red {kills[1]} (no end)";
            default: return $"Conquest: points {w.objectives.Owned(0)} blue / {w.objectives.Owned(1)} red of {w.objectives.points.Count}";
        }
    }

    // ---- the results card and the score line (IMGUI) ------------------------------------------------

    GUIStyle title, body, small, btn;
    Texture2D panelTex, lineTex;

    void Styles()
    {
        if (title != null) return;
        panelTex = TestBattleLauncher.Tex(new Color(0.03f, 0.05f, 0.09f, 0.95f));
        lineTex = TestBattleLauncher.Tex(new Color(0.35f, 0.6f, 1f, 0.9f));
        title = new GUIStyle(GUI.skin.label) { fontSize = 28, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, richText = true };
        body = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = true, wordWrap = true };
        body.normal.textColor = new Color(0.92f, 0.95f, 1f);
        small = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true, alignment = TextAnchor.MiddleCenter };
        small.normal.textColor = new Color(0.65f, 0.72f, 0.82f);
        btn = TestBattleLauncher.ButtonStyle(16);
    }

    void OnGUI()
    {
        if (w == null || GcLoadoutScreen.Open) return;
        Styles();
        float s = TestBattleLauncher.UiScale;
        var keep = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
        float W = Screen.width / s, H = Screen.height / s;
        GUI.Label(new Rect(W * 0.5f - 300f, 118f, 600f, 22f), ModeLine(), small);
        if (Finished && !cardHidden)
        {
            var r = new Rect(W * 0.5f - 300f, H * 0.5f - 190f, 600f, 380f);
            GUI.DrawTexture(r, panelTex);
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 3f), lineTex);
            var c = w.winner == 0 ? new Color(0.45f, 0.7f, 1f) : new Color(1f, 0.45f, 0.38f);
            title.normal.textColor = c;
            GUI.Label(new Rect(r.x, r.y + 14f, r.width, 40f), w.winner == 0 ? "BLUE WINS" : "RED WINS", title);
            GUI.Label(new Rect(r.x + 24f, r.y + 58f, r.width - 48f, 40f), w.result, body);
            var me = w.player;
            float t = (endedAt >= 0f ? endedAt : w.time) - started;
            string txt = $"<b>{setup.name}</b> — {setup.theatre}, {mode}\n" +
                         $"Time  {Mathf.FloorToInt(t / 60f)}:{Mathf.FloorToInt(t % 60f):00}\n" +
                         $"Kills  blue {kills[0]}  ·  red {kills[1]}\n" +
                         $"Losses  blue {soldierLosses[0]} soldiers, {vehicleLosses[0]} vehicles  ·  red {soldierLosses[1]} soldiers, {vehicleLosses[1]} vehicles\n" +
                         $"You  {me.kills} kills, {me.deaths} deaths, accuracy {GroundCombatSandbox.Pct(w.hitsLanded, w.playerShots)}\n" +
                         $"Soldier accuracy  blue {GroundCombatSandbox.Pct(w.hitsBy[0], w.shotsBy[0])}  ·  red {GroundCombatSandbox.Pct(w.hitsBy[1], w.shotsBy[1])}";
            GUI.Label(new Rect(r.x + 24f, r.y + 104f, r.width - 48f, 190f), txt, body);
            float by = r.yMax - 58f, bw = 132f;
            if (GUI.Button(new Rect(r.x + 16f, by, bw, 40f), "Restart", btn)) { TestBattleLauncher.Launch(setup); return; }
            if (GUI.Button(new Rect(r.x + 24f + bw, by, bw, 40f), "Change setup", btn)) { var su = setup; TestBattleLauncher.Stop(); TestBattleLauncher.Open(su); return; }
            if (GUI.Button(new Rect(r.x + 32f + bw * 2f, by, bw, 40f), "Keep playing", btn)) { cardHidden = true; if (GcPlayer.I != null) GcPlayer.I.inputEnabled = true; }
            if (GUI.Button(new Rect(r.x + 40f + bw * 3f, by, bw, 40f), "Exit", btn)) { TestBattleLauncher.Stop(); return; }
        }
        GUI.matrix = keep;
    }

    public string StatusLine()
    {
        var sb = new StringBuilder();
        sb.Append($"Test battle '{setup.name}': {setup.theatre}, {mode}{(mode != setup.mode ? $" (asked {setup.mode}; no land on both sides)" : "")}, field {layout?.note}\n");
        sb.Append(ModeLine()).Append('\n');
        int alive0 = LiveVehicles(0), alive1 = LiveVehicles(1);
        sb.Append($"Vehicles: blue {alive0} live, red {alive1} live:");
        foreach (var s in slots)
        {
            if (s.vehicle == null) { sb.Append($" [{(s.team == 0 ? "B" : "R")} {s.kind} not on field]"); continue; }
            var v = s.vehicle;
            var ai = v.GetComponent<VehicleAI>();
            string tgt = ai == null ? (s.player ? "player" : "-") : ai.Target != null ? ai.Target.DisplayName : ai.TargetSoldier != null ? ai.TargetSoldier.name : "-";
            sb.Append($" [{(s.team == 0 ? "B" : "R")} {v.DisplayName} {(v.Dead ? "destroyed" : $"hp {v.Hp:0}")} -> {tgt}]");
        }
        sb.Append('\n').Append(Contact());
        sb.Append('\n').Append(Summary());
        if (Finished) sb.Append('\n').Append(w.result);
        return sb.ToString();
    }
}

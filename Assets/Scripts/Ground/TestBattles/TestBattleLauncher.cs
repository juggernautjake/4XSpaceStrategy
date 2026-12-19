using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// TEST BATTLE LAUNCHER — set up and start a little test battle in any setting (2026-12-18)
//
// Jacob: "I want it so that we can do little test battles and stuff in the different settings and
// contexts... space battles and space station takeovers and underwater battles and land battles...
// different kinds of units that are good at different kinds of things and have different weapons...
// customize our character and have a loadout... fully drivable controllable mechs and tanks and flying
// vehicles and boats and underwater ships... turrets and different types of guns and grenades and medkits
// and ordinance."
//
// A window (IMGUI, drawn in the project's dark-navy panel look) opened from the Sandbox row "Test
// battles…" or F8 (F9 is the camera's zoom report). Pick:
//   THEATRE   Land, Coast / beach landing, Sea surface, Underwater, Urban. Space battle, Station takeover
//             and Asteroid are another agent's work: greyed out "coming next" until a SpaceBattleSandbox /
//             StationAssault / AsteroidAssault type exists, then started through reflection.
//   WORLD     any world with a surface (a sea theatre picks one with open sea), time of day, sea state.
//   SIDES     blue and red: squads, the class mix, vehicles by kind (only the theatre's kinds), static
//             turrets, AI skill.
//   PLAYER    on foot as the class from the loadout screen ("Edit loadout"), or starting in a vehicle.
//   MODE      Conquest, Team deathmatch, Assault, Survival waves, Sandbox.
//   PRESETS   one click: Infantry skirmish, Tank duel, Mech brawl, Combined arms, Air superiority, Beach
//             landing, Sea patrol, Sub hunt, Urban siege, Hold the line, Sandbox.
// Start builds the battle on GroundCombatSandbox (TestBattleBuilder); TestBattleRun referees it and shows
// the results card. The last setup is saved to test-battle-setup.json next to the loadouts.
//
// TEST HOOKS (static; no human needed):
//   TestBattleLauncher.Run("Tank duel")   -> status string (starts the preset, no loadout screen)
//   TestBattleLauncher.Status()           -> the battle, mode, score, vehicles and every side's accuracy
//   TestBattleLauncher.Simulate(20f)      -> steps soldiers, vehicles, their AI and rounds 20 s (50 Hz,
//                                            synchronous), then returns Status()
//   TestBattleLauncher.Stop()
//   TestBattleLauncher.Presets()          -> the preset names
// ============================================================================================
public static class TestBattleLauncher
{
    public static TbSetup Last { get; private set; }
    public static bool Running => GroundCombatSandbox.Active && TestBattleRun.I != null;
    public static float UiScale => Mathf.Clamp(Screen.height / 1080f, 0.75f, 2f);

    // ---- test hooks ------------------------------------------------------------------------------

    public static string Presets() => string.Join(", ", TbPresets.Names);

    public static string Run(string presetName)
    {
        var s = TbPresets.Get(presetName);
        if (s == null) return $"No preset called '{presetName}'. Presets: {Presets()}";
        return Launch(s);
    }

    public static string Status()
    {
        if (!Running) return GroundCombatSandbox.Active ? "Test battle: not running (a plain ground battle is).\n" + GroundCombatSandbox.Status() : "Test battle: not running.";
        return TestBattleRun.I.StatusLine() + "\n" + GroundCombatSandbox.Status();
    }

    /// Step the whole battle `seconds` (soldiers, turrets, vehicles and their crews, vehicle rounds, the
    /// referee) at 50 Hz, synchronously; returns Status().
    public static string Simulate(float seconds)
    {
        if (!Running) return "Test battle: not running.";
        var w = GroundCombatSandbox.World;
        var run = TestBattleRun.I;
        GroundCombatSandbox.Pause(false);
        const float dt = 0.02f;
        int n = Mathf.Clamp(Mathf.CeilToInt(seconds / dt), 1, 60000);
        var vs = new List<VehicleBase>();
        for (int i = 0; i < n && GroundCombatSandbox.Active; i++)
        {
            w.Step(dt);
            vs.Clear(); vs.AddRange(GroundCombatSandbox.Vehicles);
            foreach (var v in vs)
            {
                if (v == null) continue;
                var ai = v.GetComponent<VehicleAI>();
                if (ai != null && ai.enabled) ai.Tick(dt);
                v.SimTick(dt);
            }
            VehicleProjectiles.Step(dt);
            run.Tick(dt);
        }
        return Status();
    }

    public static void Stop()
    {
        if (GroundCombatSandbox.Active) GroundCombatSandbox.Stop();
    }

    // ---- launching -------------------------------------------------------------------------------

    /// Start a battle from a setup. Returns a status line.
    public static string Launch(TbSetup setup)
    {
        if (setup == null) return "No setup.";
        var s = setup.Copy().Fixed();
        if (TbSetup.IsStub(s.theatre)) return LaunchStub(s.theatre);
        s.FitToTheatre();
        TestBattleWindow.Hide();
        if (VehicleSandbox.Running) VehicleSandbox.Stop();   // both own the battlefield
        var b = TestBattleBuilder.PickWorld(s);
        if (b == null) return "No world with a surface to fight on.";
        Last = s;
        TbStore.Save(s);
        VehicleBase playerV = null;
        var slots = new List<TestBattleRun.VehicleSlot>();
        string r = GroundCombatSandbox.Start(b, false,
            body => TestBattleBuilder.OpenField(body, s),
            w => { slots.Clear(); playerV = null; TestBattleBuilder.Build(w, s, out playerV, slots); },
            () => AfterStart(s, slots, playerV));
        if (!GroundCombatSandbox.Active) return "Test battle failed: " + r;
        return $"{s.name}: {s.theatre} / {s.mode} on {BattlefieldViewer.Current?.body?.name}. {r}";
    }

    static void AfterStart(TbSetup s, List<TestBattleRun.VehicleSlot> slots, VehicleBase playerV)
    {
        var w = GroundCombatSandbox.World;
        if (w == null) return;
        BattlefieldViewer.SetHour(s.hour);
        if (s.seaState >= 0f) BattlefieldOcean.SetSeaState(s.seaState);
        TestBattleRun.Attach(w, s, TestBattleBuilder.Last, slots);
        // The closure's playerV is the one this build made (Restart rebuilds through the same closure).
        VehicleBase pv = null;
        foreach (var sl in slots) if (sl.player) pv = sl.vehicle;
        pv = pv ?? playerV;
        if (pv != null && GroundCombatSandbox.Player != null && !GroundCombatSandbox.Player.EnterDrivable(pv))
            Debug.LogWarning($"[TestBattle] could not put the player in the {pv.DisplayName}.");
        w.Message($"{s.name}: {TestBattleRun.I?.ModeLine()}");
    }

    // ---- the stub theatres (another agent's space / station / asteroid battles) ---------------------

    static readonly Dictionary<TbTheatre, string[]> StubTypes = new Dictionary<TbTheatre, string[]>
    {
        { TbTheatre.Space, new[] { "SpaceBattleSandbox" } },
        { TbTheatre.Station, new[] { "StationAssault" } },
        { TbTheatre.Asteroid, new[] { "AsteroidAssault", "AsteroidBattleSandbox", "AsteroidBattle" } },
    };

    static Type FindType(string name)
    {
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type t = null;
            try { t = a.GetType(name, false); } catch { }
            if (t != null) return t;
        }
        return null;
    }

    public static Type StubType(TbTheatre t)
    {
        if (!StubTypes.TryGetValue(t, out var names)) return null;
        foreach (var n in names) { var ty = FindType(n); if (ty != null) return ty; }
        return null;
    }

    public static bool StubAvailable(TbTheatre t) => StubType(t) != null;

    /// Start another agent's battle by reflection: a static Run(string) / Run() / Start() / Start(CelestialBody)
    /// / Open(), whichever exists.
    static string LaunchStub(TbTheatre t)
    {
        // The space / station / asteroid battles exist now (merged 2026-12-18): call them directly.
        TestBattleWindow.Hide();
        switch (t)
        {
            case TbTheatre.Space:
                return SpaceBattleSandbox.Start(SpaceBattleSandbox.SelectedMode == SpaceBattleMode.Siege ? SpaceBattleMode.Fleet : SpaceBattleSandbox.SelectedMode, SpaceBattleSandbox.SelectedCraft)
                    ? $"Space battle: {SpaceBattleSandbox.SelectedMode} as {SpaceBattleSandbox.SelectedCraft}." : "Space battle could not start (see console).";
            case TbTheatre.Station:
                return StationAssault.Start(StationPhase.Siege) ? "Station takeover: siege. Knock out shields and guns, then B to board." : "Station takeover could not start (see console).";
            case TbTheatre.Asteroid:
                return SpaceBattleSandbox.Start(SpaceBattleMode.Asteroids, SpaceBattleSandbox.SelectedCraft == SpaceCraft.Capital ? SpaceCraft.Starfighter : SpaceBattleSandbox.SelectedCraft)
                    ? "Asteroid field battle: defend the mining rig." : "Asteroid battle could not start (see console).";
        }
        return LaunchStubByReflection(t);
    }

    static string LaunchStubByReflection(TbTheatre t)
    {
        var ty = StubType(t);
        if (ty == null) return $"{t} battles are coming next (no {string.Join(" / ", StubTypes[t])} yet).";
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
        object[][] tries = { new object[] { "" }, new object[0], new object[] { PlanetUI.Selected } };
        foreach (var name in new[] { "Run", "Start", "Open", "Toggle" })
            foreach (var m in ty.GetMethods(F))
            {
                if (m.Name != name) continue;
                var ps = m.GetParameters();
                object[] args = null;
                if (ps.Length == 0) args = new object[0];
                else if (ps.Length == 1 && ps[0].ParameterType == typeof(string)) args = new object[] { "" };
                else if (ps.Length == 1 && ps[0].ParameterType == typeof(CelestialBody)) args = new object[] { PlanetUI.Selected };
                else if (ps.Length >= 1 && Array.TrueForAll(ps, p => p.IsOptional)) args = Array.ConvertAll(ps, p => p.DefaultValue);
                if (args == null) continue;
                try
                {
                    TestBattleWindow.Hide();
                    var r = m.Invoke(null, args);
                    return $"{t}: {ty.Name}.{m.Name}() -> {r ?? "ok"}";
                }
                catch (Exception e) { Debug.LogException(e); return $"{t}: {ty.Name}.{m.Name} failed: {e.InnerException?.Message ?? e.Message}"; }
            }
        return $"{t}: {ty.Name} has no static Run / Start / Open to call.";
    }

    // ---- window ------------------------------------------------------------------------------------

    public static void Open(TbSetup s = null) => TestBattleWindow.Show(s);
    public static void Toggle() { if (TestBattleWindow.Visible) TestBattleWindow.Hide(); else TestBattleWindow.Show(null); }

    // IMGUI helpers shared with the results card: the project's dark-navy panels and buttons.
    static readonly Dictionary<Color, Texture2D> texCache = new Dictionary<Color, Texture2D>();
    public static Texture2D Tex(Color c)
    {
        if (texCache.TryGetValue(c, out var t) && t != null) return t;
        t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        t.SetPixel(0, 0, c); t.Apply();
        texCache[c] = t;
        return t;
    }

    public static GUIStyle ButtonStyle(int size, bool selected = false)
    {
        var st = new GUIStyle(GUI.skin.button) { fontSize = size, richText = true, alignment = TextAnchor.MiddleCenter };
        Color bg = selected ? new Color(0.2f, 0.42f, 0.78f, 1f) : new Color(0.1f, 0.16f, 0.26f, 1f);
        st.normal.background = Tex(bg);
        st.hover.background = Tex(selected ? new Color(0.26f, 0.5f, 0.9f, 1f) : new Color(0.15f, 0.25f, 0.4f, 1f));
        st.active.background = Tex(new Color(0.3f, 0.55f, 0.95f, 1f));
        st.onNormal.background = st.normal.background;
        Color ink = new Color(0.92f, 0.95f, 1f);
        st.normal.textColor = st.hover.textColor = st.active.textColor = st.onNormal.textColor = ink;
        st.border = new RectOffset(0, 0, 0, 0);
        st.margin = new RectOffset(3, 3, 3, 3);
        return st;
    }
}

/// The launcher window and the F8 hotkey (one persistent object).
public class TestBattleWindow : MonoBehaviour
{
    static TestBattleWindow inst;
    public static bool Visible => inst != null && inst.open;

    TbSetup s;
    bool open, pausedBattle;
    Vector2 scroll;
    string status = "";
    int worldIndex = -1;
    GUIStyle h1, h2, label, dim, btn, btnOn, btnBig, btnOff;
    Texture2D panelTex, lineTex, sectionTex;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        if (inst != null) return;
        var go = new GameObject("TestBattleLauncher");
        DontDestroyOnLoad(go);
        inst = go.AddComponent<TestBattleWindow>();
    }

    static TestBattleWindow Ensure() { if (inst == null) Install(); return inst; }

    public static void Show(TbSetup setup)
    {
        var w = Ensure();
        w.s = (setup ?? w.s ?? TbStore.Load()).Copy().Fixed();
        w.open = true;
        w.status = TestBattleLauncher.Running ? "A test battle is running (paused): starting another ends it." : "";
        if (GroundCombatSandbox.Active && GroundCombatSandbox.World != null && !GroundCombatSandbox.World.paused) { GroundCombatSandbox.Pause(true); w.pausedBattle = true; }
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    public static void Hide()
    {
        if (inst == null || !inst.open) return;
        inst.open = false;
        if (inst.pausedBattle && GroundCombatSandbox.Active) GroundCombatSandbox.Pause(false);
        inst.pausedBattle = false;
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.F8) && !UIFactory.IsTypingInField()) TestBattleLauncher.Toggle();
        if (open && Input.GetKeyDown(KeyCode.Escape) && !GcLoadoutScreen.Open) Hide();
    }

    // ---- drawing ---------------------------------------------------------------------------------

    void Styles()
    {
        if (h1 != null) return;
        panelTex = TestBattleLauncher.Tex(new Color(0.03f, 0.05f, 0.09f, 0.96f));
        sectionTex = TestBattleLauncher.Tex(new Color(0.06f, 0.09f, 0.15f, 1f));
        lineTex = TestBattleLauncher.Tex(new Color(0.35f, 0.6f, 1f, 0.9f));
        Color ink = new Color(0.92f, 0.95f, 1f), dimC = new Color(0.65f, 0.72f, 0.82f);
        h1 = new GUIStyle(GUI.skin.label) { fontSize = 24, fontStyle = FontStyle.Bold }; h1.normal.textColor = ink;
        h2 = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold }; h2.normal.textColor = new Color(0.55f, 0.75f, 1f);
        label = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true, alignment = TextAnchor.MiddleLeft }; label.normal.textColor = ink;
        dim = new GUIStyle(label) { fontSize = 12, wordWrap = true }; dim.normal.textColor = dimC;
        btn = TestBattleLauncher.ButtonStyle(14);
        btnOn = TestBattleLauncher.ButtonStyle(14, true);
        btnBig = TestBattleLauncher.ButtonStyle(18, true);
        btnOff = TestBattleLauncher.ButtonStyle(13); btnOff.normal.textColor = btnOff.hover.textColor = new Color(0.45f, 0.5f, 0.58f);
    }

    void Section(string title)
    {
        GUILayout.Space(8f);
        GUILayout.Label(title, h2);
    }

    bool Pick(string text, bool on, float w = 0f) => w > 0f ? GUILayout.Button(text, on ? btnOn : btn, GUILayout.Width(w), GUILayout.Height(28f)) : GUILayout.Button(text, on ? btnOn : btn, GUILayout.Height(28f));

    int Stepper(string name, int v, int min, int max, float labelW = 120f)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(name, label, GUILayout.Width(labelW));
        if (GUILayout.Button("-", btn, GUILayout.Width(28f), GUILayout.Height(24f))) v--;
        GUILayout.Label(v.ToString(), label, GUILayout.Width(36f));
        if (GUILayout.Button("+", btn, GUILayout.Width(28f), GUILayout.Height(24f))) v++;
        GUILayout.EndHorizontal();
        return Mathf.Clamp(v, min, max);
    }

    int Cycle(string name, string value, int v, int count, float labelW = 120f, float valueW = 150f)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(name, label, GUILayout.Width(labelW));
        if (GUILayout.Button("<", btn, GUILayout.Width(28f), GUILayout.Height(24f))) v--;
        GUILayout.Label(value, label, GUILayout.Width(valueW));
        if (GUILayout.Button(">", btn, GUILayout.Width(28f), GUILayout.Height(24f))) v++;
        GUILayout.EndHorizontal();
        return (v % count + count) % count;
    }

    void OnGUI()
    {
        if (!open || s == null || GcLoadoutScreen.Open) return;
        Styles();
        float sc = TestBattleLauncher.UiScale;
        var keep = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));
        float W = Screen.width / sc, H = Screen.height / sc;
        float ww = Mathf.Min(900f, W - 40f), hh = Mathf.Min(780f, H - 40f);
        var r = new Rect((W - ww) * 0.5f, (H - hh) * 0.5f, ww, hh);
        GUI.DrawTexture(r, panelTex);
        GUI.DrawTexture(new Rect(r.x, r.y, r.width, 3f), lineTex);
        GUILayout.BeginArea(new Rect(r.x + 18f, r.y + 12f, r.width - 36f, r.height - 24f));

        GUILayout.BeginHorizontal();
        GUILayout.Label("TEST BATTLES", h1);
        GUILayout.FlexibleSpace();
        GUILayout.Label($"<i>{s.name}</i>", label);
        if (GUILayout.Button("Close", btn, GUILayout.Width(80f), GUILayout.Height(28f))) Hide();
        GUILayout.EndHorizontal();

        scroll = GUILayout.BeginScrollView(scroll, GUIStyle.none, GUI.skin.verticalScrollbar);
        DrawPresets();
        DrawTheatre();
        DrawWorld();
        DrawMode();
        DrawSides();
        DrawPlayer();
        GUILayout.EndScrollView();

        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        bool stub = TbSetup.IsStub(s.theatre);
        if (GUILayout.Button(stub ? $"Start {s.theatre} battle" : "START BATTLE", btnBig, GUILayout.Height(44f), GUILayout.Width(260f)))
        {
            string res = TestBattleLauncher.Launch(s);
            status = res;
            if (!TestBattleLauncher.Running && !stub) open = true;   // failed: keep the window up with the reason
            Debug.Log("[TestBattle] " + res);
        }
        if (GUILayout.Button("Save setup", btn, GUILayout.Height(44f), GUILayout.Width(130f))) status = TbStore.Save(s) ? $"Saved to {TbStore.Path}" : "Could not save (see console).";
        if (TestBattleLauncher.Running && GUILayout.Button("End current battle", btn, GUILayout.Height(44f), GUILayout.Width(170f))) { TestBattleLauncher.Stop(); pausedBattle = false; status = "Battle ended."; }
        GUILayout.EndHorizontal();
        GUILayout.Label(status, dim);
        GUILayout.EndArea();
        GUI.matrix = keep;
    }

    void DrawPresets()
    {
        Section("Presets");
        int perRow = 4, i = 0;
        GUILayout.BeginHorizontal();
        foreach (var n in TbPresets.Names)
        {
            if (i > 0 && i % perRow == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
            if (Pick(n, s.name == n, 200f)) { s = TbPresets.Get(n); status = $"Preset: {n}. Edit it below or press Start."; }
            i++;
        }
        GUILayout.EndHorizontal();
    }

    void DrawTheatre()
    {
        Section("Theatre");
        GUILayout.BeginHorizontal();
        foreach (TbTheatre t in Enum.GetValues(typeof(TbTheatre)))
        {
            bool stub = TbSetup.IsStub(t), avail = !stub || TestBattleLauncher.StubAvailable(t);
            string text = t == TbTheatre.Coast ? "Coast / beach" : t == TbTheatre.Sea ? "Sea surface" : t == TbTheatre.Station ? "Station takeover" : t == TbTheatre.Space ? "Space battle" : t.ToString();
            if (!avail) { GUILayout.Button(text + "\n<size=10>coming next</size>", btnOff, GUILayout.Height(40f)); continue; }
            if (GUILayout.Button(text, s.theatre == t ? btnOn : btn, GUILayout.Height(40f))) { s.theatre = t; s.name = "Custom"; if (!stub) s.FitToTheatre(); }
        }
        GUILayout.EndHorizontal();
        string about;
        switch (s.theatre)
        {
            case TbTheatre.Land: about = "Open ground round the world's capital."; break;
            case TbTheatre.Coast: about = "Amphibious: blue lands from the sea (boats, landing craft — open the ramp on the beach to put a squad ashore) against red's beach defences."; break;
            case TbTheatre.Sea: about = "Open water: boats, hovercraft, gunships and subs. No ground for soldiers, so you start in a vehicle."; break;
            case TbTheatre.Underwater: about = "Deep water: attack subs, mini-subs, the seabed crawler and depth-charging boats. Soldiers only swim at the surface, so this one is vehicles only."; break;
            case TbTheatre.Urban: about = "The densest cluster of the world's buildings: close fighting round structures."; break;
            default: about = TestBattleLauncher.StubAvailable(s.theatre) ? $"Runs {TestBattleLauncher.StubType(s.theatre).Name} (another agent's battle)." : "Coming next (another agent is building it)."; break;
        }
        GUILayout.Label(about, dim);
    }

    void DrawWorld()
    {
        if (TbSetup.IsStub(s.theatre)) return;
        Section("World");
        var worlds = TestBattleBuilder.Worlds();
        if (worlds.Count == 0) { GUILayout.Label("No world with a surface in this galaxy.", dim); return; }
        // Option 0 is "the selected world"; option i + 1 is worlds[i].
        worldIndex = worlds.FindIndex(x => x.name == s.world);
        string cur = worldIndex >= 0 ? worlds[worldIndex].name + (TestBattleBuilder.HasSea(worlds[worldIndex]) ? "  (has sea)" : "") : "Selected world";
        int opt = Cycle("World", cur, worldIndex + 1, worlds.Count + 1, 120f, 260f);
        if (opt != worldIndex + 1) { worldIndex = opt - 1; s.world = worldIndex >= 0 ? worlds[worldIndex].name : ""; }
        if (TbSetup.NeedsSea(s.theatre) && worldIndex >= 0 && !TestBattleBuilder.HasSea(worlds[worldIndex]))
            GUILayout.Label("That world has no open sea: the battle will use the wettest world instead.", dim);
        GUILayout.BeginHorizontal();
        GUILayout.Label($"Time of day  {Mathf.FloorToInt(s.hour):00}:{Mathf.FloorToInt(s.hour % 1f * 60f):00}", label, GUILayout.Width(160f));
        s.hour = GUILayout.HorizontalSlider(s.hour, 0f, 23.9f, GUILayout.Width(220f));
        GUILayout.Space(20f);
        GUILayout.Label(s.seaState < 0f ? "Sea  world's own" : $"Sea  {(s.seaState < 0.25f ? "calm" : s.seaState < 0.6f ? "choppy" : s.seaState < 0.85f ? "rough" : "storm")}", label, GUILayout.Width(150f));
        s.seaState = GUILayout.HorizontalSlider(s.seaState, -0.05f, 1f, GUILayout.Width(160f));
        if (s.seaState < 0f) s.seaState = -1f;
        GUILayout.EndHorizontal();
    }

    void DrawMode()
    {
        if (TbSetup.IsStub(s.theatre)) return;
        Section("Mode");
        GUILayout.BeginHorizontal();
        foreach (TbMode m in Enum.GetValues(typeof(TbMode)))
        {
            string text = m == TbMode.TeamDeathmatch ? "Team deathmatch" : m == TbMode.Survival ? "Survival waves" : m.ToString();
            if (Pick(text, s.mode == m)) s.mode = m;
        }
        GUILayout.EndHorizontal();
        switch (s.mode)
        {
            case TbMode.Conquest: GUILayout.Label("Capture points A-D; the side that holds more drains the other's strength bar. Win by holding them all for 30 s or breaking the enemy.", dim); break;
            case TbMode.TeamDeathmatch: s.killLimit = Stepper("Kill limit", s.killLimit, 5, 500); GUILayout.Label("A soldier or a vehicle is one kill. No bars, no points.", dim); break;
            case TbMode.Assault: s.timeLimit = Stepper("Minutes", Mathf.RoundToInt(s.timeLimit / 60f), 1, 60) * 60f; GUILayout.Label("Blue attacks red's gate and base; red wins if it still holds them when time runs out.", dim); break;
            case TbMode.Survival: s.waves = Stepper("Waves", s.waves, 1, 30); GUILayout.Label("Blue holds; red comes in growing waves (armour from wave 2). Beat them all to win.", dim); break;
            default: GUILayout.Label("No win condition: everyone reinforces and destroyed vehicles come back after 20 s.", dim); break;
        }
        if (TbSetup.NeedsSea(s.theatre) && s.theatre != TbTheatre.Coast && (s.mode == TbMode.Conquest || s.mode == TbMode.Assault))
            GUILayout.Label("Out at sea there is no ground to capture: this plays as team deathmatch.", dim);
    }

    void DrawSides()
    {
        if (TbSetup.IsStub(s.theatre)) return;
        Section("Sides");
        GUILayout.BeginHorizontal();
        SideColumn(s.blue, "<color=#7FB2FF>BLUE</color> (you)");
        GUILayout.Space(16f);
        SideColumn(s.red, "<color=#FF8A78>RED</color>");
        GUILayout.EndHorizontal();
    }

    void SideColumn(TbSide sd, string title)
    {
        GUILayout.BeginVertical(GUILayout.Width(400f));
        GUILayout.Label(title, label);
        bool infantry = s.theatre != TbTheatre.Sea && s.theatre != TbTheatre.Underwater;
        if (infantry)
        {
            sd.squads = Stepper("Squads", sd.squads, 0, 6);
            sd.mix = (TbMix)Cycle("Class mix", MixName(sd.mix), (int)sd.mix, Enum.GetValues(typeof(TbMix)).Length);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Static turrets", label, GUILayout.Width(120f));
            if (GUILayout.Button(sd.turrets ? "On" : "Off", sd.turrets ? btnOn : btn, GUILayout.Width(70f), GUILayout.Height(24f))) sd.turrets = !sd.turrets;
            GUILayout.EndHorizontal();
        }
        else GUILayout.Label("No infantry out here (vehicles only).", dim);
        sd.difficulty = Cycle("AI skill", TbSetup.DifficultyNames[Mathf.Clamp(sd.difficulty, 0, 3)], sd.difficulty, 4);
        GUILayout.Label("Vehicles", label);
        foreach (var k in TbSetup.KindsFor(s.theatre))
        {
            var spec = VehicleCatalog.Spec(k);
            sd.SetVehicles(k, Stepper(spec.name, sd.VehicleCount(k), 0, 6, 220f));
        }
        GUILayout.EndVertical();
    }

    static string MixName(TbMix m)
    {
        switch (m)
        {
            case TbMix.AntiArmour: return "Anti-armour";
            case TbMix.Recon: return "Snipers & recon";
            case TbMix.Support: return "Medics & engineers";
            case TbMix.Assault: return "Assault-heavy";
            case TbMix.Riflemen: return "Riflemen";
            default: return "Balanced";
        }
    }

    void DrawPlayer()
    {
        if (TbSetup.IsStub(s.theatre)) return;
        Section("You");
        bool canWalk = s.theatre != TbTheatre.Sea && s.theatre != TbTheatre.Underwater;
        GUILayout.BeginHorizontal();
        if (canWalk && Pick("On foot", s.playerOnFoot, 140f)) s.playerOnFoot = true;
        if (Pick("Start in a vehicle", !s.playerOnFoot || !canWalk, 180f)) s.playerOnFoot = false;
        GUILayout.EndHorizontal();
        if (!canWalk) s.playerOnFoot = false;
        int cls = Cycle("Class", s.PlayerClass.ToString(), s.playerClass, GcClasses.AllClasses.Length);
        if (cls != s.playerClass) s.playerClass = cls;
        GUILayout.BeginHorizontal();
        GUILayout.Space(124f);
        if (GUILayout.Button("Edit loadout", btn, GUILayout.Width(150f), GUILayout.Height(28f)))
        {
            var start = GcLoadoutStore.For(s.PlayerClass, 0);
            GcLoadoutScreen.Show(start, l => { s.playerClass = (int)l.cls; status = $"Loadout saved: {l.cls} ({GcWeapons.Get(l.primaryWeapon).name}, {GcWeapons.Get(l.secondaryWeapon).name})."; }, () => { });
        }
        var cur = GcLoadoutStore.For(s.PlayerClass, 0);
        GUILayout.Label($"{GcWeapons.Get(cur.primaryWeapon).name} · {GcWeapons.Get(cur.secondaryWeapon).name} · {cur.gadget1} / {cur.gadget2} · {GcWeapons.Get(cur.grenade).name}", dim);
        GUILayout.EndHorizontal();
        if (!s.playerOnFoot || !canWalk)
        {
            var kinds = TbSetup.KindsFor(s.theatre);
            int i = Array.IndexOf(kinds, s.PlayerVehicle);
            if (i < 0) i = 0;
            int ni = Cycle("Your vehicle", VehicleCatalog.Spec(kinds[i]).name, i, kinds.Length, 120f, 260f);
            s.playerVehicle = (int)kinds[ni];
            GUILayout.Label(VehicleCatalog.Spec(kinds[ni]).role, dim);
        }
        if (s.playerOnFoot && canWalk) GUILayout.Label("E enters a turret or vehicle near you; F8 reopens this window.", dim);
    }
}

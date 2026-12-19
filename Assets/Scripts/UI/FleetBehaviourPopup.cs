using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// FLEET BEHAVIOUR POPUP (2026-12-18, docs/decisions-2026-12-18.md item 6)
//
// "Give the player an option to be offered a battle only above a ship size, set in Settings or with a fleet
//  behaviour button shown when an owned fleet is selected." [Raptok]
//
// Opened by the BEHAVIOUR button in FleetCommandBar's BATTLE section (uGUI, like the bar and NamePrompt). Two
// choices for the selected ships:
//
//   STANCE         Aggressive / Defensive / Evasive / Hold fire, or "Squadron orders" (= not set: the ships
//                  follow their squadron protocol, as they always have). FleetStance says what each does.
//   BATTLE PROMPT  Game default / Always ask / Ask if the enemy has class X or larger / Never ask. What the
//                  battle instance will read (BattlePrompt.ShouldAsk) when one is built.
//
// WHAT IT WRITES TO. With exactly a whole fleet selected (the FLEET section's Select button, or the roster),
// the fleet's own values (Fleets) — so ships that join it later follow them, and its ships' own values are
// cleared. Any other selection writes each selected ship's own values. The title says which.
//
// It closes when the selection changes, so it never edits ships the player is no longer looking at.
// ============================================================================================
public class FleetBehaviourPopup : MonoBehaviour
{
    public static FleetBehaviourPopup Instance;

    GameObject root;
    RectTransform content;
    TMP_Text titleText;

    readonly List<Unit> ships = new List<Unit>();
    int fleet;            // >= 1: editing this fleet's values; 0: editing each ship's own
    int sizePick = (int)ShipOutlines.SizeClass.Cruiser;   // the size the AtSize choice uses
    bool dirty;

    public static bool IsOpen => Instance != null && Instance.root != null && Instance.root.activeSelf;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("FleetBehaviourPopup");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<FleetBehaviourPopup>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        content = UIFactory.Window(parent, "Behaviour", new Vector2(400, 420), out root, out titleText);
        var rt = root.GetComponent<RectTransform>();
        // Above the command bar's centre, clear of it (the bar is 138 tall at the bottom of the screen).
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, 156f);
        UIFactory.VerticalLayout(content, 5);

        UnitSelection.OnChanged += () => { if (IsOpen) Close(); };
        FleetStance.OnChanged += () => dirty = true;
        Fleets.OnChanged += () => dirty = true;
        root.SetActive(false);
    }

    /// Open for this selection. A selection that is exactly one whole fleet edits the fleet itself.
    public void Open(IReadOnlyList<Unit> selection)
    {
        ships.Clear();
        if (selection != null) foreach (var u in selection) if (u != null && !u.IsDestroyed && u.owner == LocalPlayer.Faction) ships.Add(u);   // owned ships only
        if (ships.Count == 0) return;
        fleet = WholeFleet(ships);

        // Start the size picker at whatever the scope already uses, else Cruiser.
        BattlePromptMode m; int s;
        if (fleet >= 1) { m = Fleets.PromptOf(fleet); s = Fleets.PromptSizeOf(fleet); }
        else { m = ships[0].battlePrompt; s = ships[0].battlePromptSize; }
        if (m != BattlePromptMode.AtSize) { BattlePrompt.Resolve(ships[0], out m, out s); }
        sizePick = m == BattlePromptMode.AtSize ? s : (int)ShipOutlines.SizeClass.Cruiser;

        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
        Rebuild();
    }

    public void Toggle(IReadOnlyList<Unit> selection)
    {
        if (IsOpen) Close(); else Open(selection);
    }

    public void Close() { if (root != null) root.SetActive(false); }

    void Update()
    {
        if (!IsOpen || !dirty) return;
        Rebuild();
    }

    /// The fleet these ships are, all of it and nothing else; 0 when they are not exactly one fleet.
    static int WholeFleet(List<Unit> sel)
    {
        int g = ControlGroups.GroupOf(sel[0]);
        int f = g >= 1 ? Fleets.FleetOf(g) : 0;
        if (f < 1) return 0;
        var all = Fleets.Ships(f);
        if (all.Count != sel.Count) return 0;
        var set = new HashSet<Unit>(all);
        foreach (var u in sel) if (!set.Contains(u)) return 0;
        return f;
    }

    // ============================================================================================
    void Rebuild()
    {
        dirty = false;
        for (int i = content.childCount - 1; i >= 0; i--) Destroy(content.GetChild(i).gameObject);
        ships.RemoveAll(u => u == null || u.IsDestroyed);
        if (ships.Count == 0) { Close(); return; }

        titleText.text = fleet >= 1 ? $"Behaviour — {Fleets.NameOf(fleet)}" : "Behaviour";
        UIFactory.WrapText(content, fleet >= 1
            ? $"<color=#8FA3B5>Setting the whole of <b>{Fleets.NameOf(fleet)}</b> ({ships.Count} ships). Ships that " +
              "join it later follow this too.</color>"
            : $"<color=#8FA3B5>Setting the {ships.Count} selected ship(s). Select a whole fleet to set the fleet " +
              "itself.</color>",
            UITheme.SmallSize, UITheme.SubText);

        // ---- STANCE ----
        UIFactory.Label(content, "STANCE", UITheme.SmallSize, UITheme.Accent, 18);
        var cur = FleetStance.Common(ships, fleet);   // null = the ships differ
        var row = Row(26);
        foreach (var s in new[] { CombatStance.Aggressive, CombatStance.Defensive, CombatStance.Evasive, CombatStance.HoldFire })
        {
            var stance = s;
            var b = UIFactory.Button(row, FleetStance.Name(stance), () => SetStance(stance), 24);
            Mark(b, cur == stance);
            UIFactory.Tooltip(b.gameObject, FleetStance.Tip(stance));
        }
        var inherit = UIFactory.Button(content, "Squadron orders (no stance of its own)", () => SetStance(CombatStance.Inherit), 24);
        Mark(inherit, cur == CombatStance.Inherit);
        UIFactory.Tooltip(inherit.gameObject, FleetStance.Tip(CombatStance.Inherit));
        UIFactory.WrapText(content, "<color=#8FA3B5>Now: " + (cur.HasValue
                ? (cur.Value == CombatStance.Inherit ? $"squadron orders ({FleetStance.Name(FleetStance.Effective(ships[0]))})"
                                                     : FleetStance.Name(cur.Value))
                : "mixed") + ". A stance overrides the squadron protocol's combat behaviour.</color>",
            UITheme.SmallSize, UITheme.SubText);

        // ---- BATTLE PROMPT ----
        UIFactory.Label(content, "BATTLE PROMPT", UITheme.SmallSize, UITheme.Accent, 18);
        var mode = CommonPrompt(out bool mixed);
        row = Row(26);
        var bDef = UIFactory.Button(row, "Default", () => SetPrompt(BattlePromptMode.Inherit), 24);
        Mark(bDef, !mixed && mode == BattlePromptMode.Inherit);
        UIFactory.Tooltip(bDef.gameObject, "Use the game default from Settings > Gameplay: " +
                                           BattlePrompt.Describe(BattlePrompt.GlobalMode, BattlePrompt.GlobalSize) + ".");
        var bAsk = UIFactory.Button(row, "Always ask", () => SetPrompt(BattlePromptMode.AlwaysAsk), 24);
        Mark(bAsk, !mixed && mode == BattlePromptMode.AlwaysAsk);
        UIFactory.Tooltip(bAsk.gameObject, "Every battle these ships are in offers Take command / Auto-resolve.");
        var bNever = UIFactory.Button(row, "Never ask", () => SetPrompt(BattlePromptMode.Never), 24);
        Mark(bNever, !mixed && mode == BattlePromptMode.Never);
        UIFactory.Tooltip(bNever.gameObject, "Always auto-resolve these ships' battles, unless another ship of yours " +
                                             "in the same battle asks.");

        row = Row(26);
        var bSize = UIFactory.Button(row, $"Ask if enemy has {BattlePrompt.ClassName(sizePick)}+", () => SetPrompt(BattlePromptMode.AtSize), 24);
        Mark(bSize, !mixed && mode == BattlePromptMode.AtSize);
        UIFactory.Tooltip(bSize.gameObject, "Only offer the battle when the enemy brings at least one ship of this size " +
                                            "class or larger. Smaller fights auto-resolve. Use < and > to pick the class.");
        Ensure(bSize).flexibleWidth = 3;
        var less = UIFactory.Button(row, "<", () => PickSize(-1), 24);
        Ensure(less).flexibleWidth = 0.6f;
        var more = UIFactory.Button(row, ">", () => PickSize(+1), 24);
        Ensure(more).flexibleWidth = 0.6f;

        UIFactory.WrapText(content, "<color=#8FA3B5>Size classes: Squadron, Light, Medium, Destroyer, Cruiser, Battleship, " +
                                    "Dreadnought, Titan. The battle screen is not built yet: today every fight still " +
                                    "resolves on the map; this is stored and saved for it.</color>",
            UITheme.SmallSize, UITheme.SubText);
    }

    RectTransform Row(float h)
    {
        var go = UIFactory.NewUI(content, "Row");
        UIFactory.AddLayout(go, h);
        var hl = go.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 4;
        hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = true; hl.childForceExpandHeight = true;
        return go.GetComponent<RectTransform>();
    }

    static LayoutElement Ensure(Button b) => UIFactory.Ensure<LayoutElement>(b.gameObject);

    /// Show which choice is current through the ColorBlock, not the Image (see SettingsWindow.SyncDroneStyle:
    /// a ColorTint Selectable rewrites its Image every frame).
    static void Mark(Button b, bool on)
    {
        var c = b.colors;
        c.normalColor = on ? UITheme.ButtonActive : UITheme.ButtonBg;
        c.highlightedColor = c.normalColor;
        c.selectedColor = c.normalColor;
        b.colors = c;
    }

    BattlePromptMode CommonPrompt(out bool mixed)
    {
        mixed = false;
        if (fleet >= 1) return Fleets.PromptOf(fleet);
        var first = ships[0].battlePrompt; int size = ships[0].battlePromptSize;
        foreach (var u in ships)
            if (u.battlePrompt != first || (first == BattlePromptMode.AtSize && u.battlePromptSize != size)) { mixed = true; break; }
        return first;
    }

    void SetStance(CombatStance s)
    {
        if (fleet >= 1) PlayerCommands.SetFleetStance(fleet, s);
        else PlayerCommands.SetShipsStance(ships, s);
        dirty = true;
    }

    void SetPrompt(BattlePromptMode m)
    {
        if (fleet >= 1) PlayerCommands.SetFleetPrompt(fleet, m, sizePick);
        else PlayerCommands.SetShipsPrompt(ships, m, sizePick);
        dirty = true;
    }

    /// Step the size class. If the scope is already on AtSize, the new class applies at once.
    void PickSize(int step)
    {
        sizePick = Mathf.Clamp(sizePick + step, (int)ShipOutlines.SizeClass.Light, (int)ShipOutlines.SizeClass.Titan);
        var m = CommonPrompt(out bool mixed);
        if (!mixed && m == BattlePromptMode.AtSize) SetPrompt(BattlePromptMode.AtSize);
        dirty = true;
    }
}

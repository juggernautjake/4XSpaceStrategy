using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

// ============================================================================================
// THE SHIP DESIGNER (2026-12-08 outline §8) — HUD "Design"
//
//   Left:   name + random name, hull type, role, editable size, the hull's saved designs, New / Save /
//           Copy / Delete. (Dev Mode adds Sandbox and "save as hull defaults".)
//   Middle: the component palette (only unlocked components that fit this hull) above the hull grid.
//           Left-click a cell places the selected component, right-click clears it. Weapon cells that
//           are not exposed to the hull edge are outlined red; the bow edge (right column) is marked.
//   Right:  live stats — power, sensors, HP, armour, shields + regen, speed, evasion, every weapon
//           cluster's damage / accuracy / tracking / fire rate / damage per day, point defense, role
//           bonuses and role extras (Labor, survey, anomaly chance, hangar, command, support capacity).
//
// Rebuilds the grid and stats on every edit — a titan grid is under a hundred buttons, and an edit is
// a click, not a frame.
// ============================================================================================
public class ShipDesignerWindow : MonoBehaviour
{
    public static ShipDesignerWindow Instance;

    GameObject root;
    TMP_InputField nameField;
    TMP_Text hullLabel, roleLabel, sizeLabel, statsText, statusText, limitText;
    RectTransform listHolder, paletteHolder, gridHolder;
    ShipDesign working;          // the design on the bench (a copy until saved)
    ShipDesign source;           // the library design it came from, or null for a new one
    string selectedComponent = "arm_composite";
    GameObject devRow;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("ShipDesignerWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<ShipDesignerWindow>();
        Instance.Build(parent);
    }

    public void Toggle()
    {
        bool show = !root.activeSelf;
        if (show) Open(); else root.SetActive(false);
    }

    public void Open()
    {
        ShipDesignLibrary.EnsureDefaults();
        // A new game or a load replaces the whole library: drop a bench design from the old one.
        if (working == null || (source != null && !ShipDesignLibrary.Contains(source))) LoadFirstUnlocked();
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
        RefreshAll();
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Ship Designer", new Vector2(1180, 680), out root, out _);
        root.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;

        // ---- left column ----
        var left = Column(content, 0f, 0.24f);
        UIFactory.VerticalLayout(left, 4, new RectOffset(4, 4, 4, 4));
        UIFactory.Label(left, "NAME", UITheme.SmallSize, UITheme.Accent, 16);
        nameField = UIFactory.InputField(left, "Design name", "", 28);
        nameField.onEndEdit.AddListener(v => { if (working != null) working.name = v; });
        UIFactory.Button(left, "Random name", () => { if (working == null) return; working.name = ShipDesign.RandomName(); nameField.text = working.name; }, 26);

        UIFactory.Label(left, "HULL TYPE", UITheme.SmallSize, UITheme.Accent, 16);
        hullLabel = Stepper(left, () => StepHull(-1), () => StepHull(1));
        UIFactory.Label(left, "ROLE", UITheme.SmallSize, UITheme.Accent, 16);
        roleLabel = Stepper(left, () => StepRole(-1), () => StepRole(1));
        UIFactory.Label(left, "SIZE", UITheme.SmallSize, UITheme.Accent, 16);
        sizeLabel = Stepper(left, () => StepSize(-1), () => StepSize(1));
        limitText = UIFactory.Label(left, "", UITheme.SmallSize, UITheme.SubText, 18);

        var buttons = Row(left, 28);
        UIFactory.Button(buttons, "New", NewDesign, 26);
        UIFactory.Button(buttons, "Save", SaveDesign, 26);
        UIFactory.Button(buttons, "Copy", CopyDesign, 26);
        UIFactory.Button(buttons, "Delete", DeleteDesign, 26);

        devRow = Row(left, 28).gameObject;
        UIFactory.Button(devRow.transform, "Sandbox", () => SandboxWindow.Instance?.Toggle(), 26);
        UIFactory.Button(devRow.transform, "Save as defaults", () =>
        {
            bool ok = ShipDesignLibrary.SaveDefaultsFile(out string where);
            SetStatus(ok ? $"Saved hull defaults to {where}" : "Could not save the defaults (see console).", ok);
        }, 26);

        statusText = UIFactory.WrapText(left, "", UITheme.SmallSize, UITheme.SubText);
        UIFactory.Label(left, "DESIGNS FOR THIS HULL", UITheme.SmallSize, UITheme.Accent, 16);
        var listBox = UIFactory.NewUI(left, "ListBox");
        UIFactory.AddLayout(listBox, 200).flexibleHeight = 1;
        UIFactory.ScrollView(listBox.transform, out listHolder);

        // ---- middle: palette over grid ----
        var mid = Column(content, 0.25f, 0.70f);
        var palBox = UIFactory.NewUI(mid, "Palette").GetComponent<RectTransform>();
        palBox.anchorMin = new Vector2(0, 0.62f); palBox.anchorMax = new Vector2(1, 1);
        palBox.offsetMin = palBox.offsetMax = Vector2.zero;
        UIFactory.ScrollView(palBox, out paletteHolder);

        gridHolder = UIFactory.NewUI(mid, "Grid").GetComponent<RectTransform>();
        gridHolder.anchorMin = new Vector2(0, 0); gridHolder.anchorMax = new Vector2(1, 0.60f);
        gridHolder.offsetMin = gridHolder.offsetMax = Vector2.zero;
        gridHolder.gameObject.AddComponent<Image>().color = new Color(0.03f, 0.05f, 0.08f, 0.9f);

        // ---- right: stats ----
        var right = Column(content, 0.71f, 1f);
        UIFactory.ScrollView(right, out RectTransform statsCol);
        statsText = UIFactory.WrapText(statsCol, "", UITheme.SmallSize, UITheme.Text);

        GameMode.OnChanged += OnDevChanged;
        TechManager.OnChanged += OnTechChanged;
        DesignBalance.OnChanged += OnDevChanged;       // sandbox sliders change limits and bonuses live
        ShipDesignLibrary.OnChanged += OnLibraryChanged;
        root.SetActive(false);
    }

    void OnDestroy()
    {
        GameMode.OnChanged -= OnDevChanged;
        TechManager.OnChanged -= OnTechChanged;
        DesignBalance.OnChanged -= OnDevChanged;
        ShipDesignLibrary.OnChanged -= OnLibraryChanged;
    }

    void OnLibraryChanged()
    {
        if (root == null || !root.activeSelf) return;
        if (source != null && !ShipDesignLibrary.Contains(source)) LoadFirstUnlocked();
        else RefreshAll();
    }

    Vector2 lastGridSize;
    void Update()
    {
        // The window can be resized by its grip: re-fit the grid when the area really changes.
        if (root == null || !root.activeSelf || working == null || gridHolder == null) return;
        var sz = gridHolder.rect.size;
        if ((sz - lastGridSize).sqrMagnitude > 1f) { lastGridSize = sz; BuildGrid(); }
    }

    void OnDevChanged() { if (root != null && root.activeSelf) RefreshAll(); }
    void OnTechChanged() { if (root != null && root.activeSelf) RefreshAll(); }

    // ---------------------------------------------------------------------------------------------
    static RectTransform Column(RectTransform parent, float x0, float x1)
    {
        var rt = UIFactory.NewUI(parent, "Column").GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(x0, 0); rt.anchorMax = new Vector2(x1, 1);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        return rt;
    }

    static RectTransform Row(Transform parent, float height)
    {
        var go = UIFactory.NewUI(parent, "Row");
        var h = go.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;
        UIFactory.AddLayout(go, height);
        return go.GetComponent<RectTransform>();
    }

    static TMP_Text Stepper(Transform parent, System.Action prev, System.Action next)
    {
        var row = Row(parent, 28);
        // The arrows keep their 30px: a forced-expand row would hand them a share of the label's width.
        row.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = false;
        var a = UIFactory.Button(row, "<", prev, 26);
        a.GetComponent<LayoutElement>().preferredWidth = 30; a.GetComponent<LayoutElement>().flexibleWidth = 0;
        var label = UIFactory.Text(row, "", UITheme.BodySize, UITheme.Text, TextAlignmentOptions.Center);
        var le = label.gameObject.AddComponent<LayoutElement>(); le.flexibleWidth = 1;
        var b = UIFactory.Button(row, ">", next, 26);
        b.GetComponent<LayoutElement>().preferredWidth = 30; b.GetComponent<LayoutElement>().flexibleWidth = 0;
        return label;
    }

    void SetStatus(string text, bool good)
    {
        if (statusText == null) return;
        statusText.text = text;
        statusText.color = good ? UITheme.Good : UITheme.Warn;
    }

    // ---- hull / role / size ----
    List<HullBalance> UnlockedHulls()
    {
        var l = new List<HullBalance>();
        foreach (var h in DesignBalance.Current.hulls) if (ShipDesignLibrary.HullUnlocked(h)) l.Add(h);
        return l;
    }

    void LoadFirstUnlocked()
    {
        var hulls = UnlockedHulls();
        string hull = hulls.Count > 0 ? hulls[0].id : DesignBalance.Current.hulls[0].id;
        foreach (var d in ShipDesignLibrary.ForHull(hull)) { Load(d); return; }
        NewDesignFor(hull);
    }

    void StepHull(int dir)
    {
        var hulls = UnlockedHulls();
        if (hulls.Count == 0 || working == null) return;
        int i = hulls.FindIndex(h => h.id == working.hull);
        i = ((i < 0 ? 0 : i) + dir + hulls.Count) % hulls.Count;
        string id = hulls[i].id;
        foreach (var d in ShipDesignLibrary.ForHull(id)) { Load(d); return; }
        NewDesignFor(id);
    }

    void StepRole(int dir)
    {
        if (working == null) return;
        var roles = new List<RoleBalance>(DesignBalance.RolesFor(working.hull));
        if (roles.Count == 0) return;
        int i = roles.FindIndex(r => r.id == working.role);
        i = ((i < 0 ? 0 : i) + dir + roles.Count) % roles.Count;
        working.role = roles[i].id;
        RefreshAll();
    }

    void StepSize(int dir)
    {
        var h = working?.Hull; if (h == null) return;
        int oldW = working.Width, oldH = working.Height;
        working.size = Mathf.Clamp(working.size + dir, h.minSize, h.maxSize);
        // Parts on the far edges ride with them, so a bow battery stays on the bow when the grid grows.
        int dw = working.Width - oldW, dh = working.Height - oldH;
        var taken = new HashSet<int>();
        var moved = new List<ShipDesignPart>();
        var rest = new List<ShipDesignPart>();
        // Edge parts first, so on a shrink the moved bow/edge part wins the cell it lands on.
        foreach (var p in working.parts)
        {
            bool edge = p.x == oldW - 1 || p.y == oldH - 1;
            if (p.x == oldW - 1) p.x += dw;
            if (p.y == oldH - 1) p.y += dh;
            if (edge) { if (taken.Add(p.x * 1000 + p.y)) moved.Add(p); }
            else rest.Add(p);
        }
        foreach (var p in rest) if (taken.Add(p.x * 1000 + p.y)) moved.Add(p);
        working.parts = moved;
        working.Trim();
        RefreshAll();
    }

    // ---- library actions ----
    void Load(ShipDesign d)
    {
        source = d;
        working = d.Clone();
        working.isDefault = d.isDefault;
        nameField.text = working.name;
        RefreshAll();
    }

    void NewDesignFor(string hull)
    {
        var h = DesignBalance.Hull(hull);
        source = null;
        working = new ShipDesign { hull = hull, size = h != null ? h.size : 1, name = ShipDesign.RandomName() };
        foreach (var r in DesignBalance.RolesFor(hull)) { working.role = r.id; break; }
        nameField.text = working.name;
        RefreshAll();
    }

    void NewDesign() { if (working != null) NewDesignFor(working.hull); }

    void SaveDesign()
    {
        if (working == null) return;
        working.name = nameField.text;
        // Saving over the design it came from keeps the library's object (and its place in the list).
        if (source != null)
        {
            var backup = source.Clone();
            string oldName = source.name;
            CopyInto(working, source);
            if (!ShipDesignLibrary.Save(source, out string why)) { CopyInto(backup, source); SetStatus("Can't save: " + why, false); return; }
            // Ships remember their design by name: a rename takes them (and queued orders) along.
            ShipDesignLibrary.Renamed(oldName, source.name);
        }
        else
        {
            var fresh = working.Clone();
            if (!ShipDesignLibrary.Save(fresh, out string why)) { SetStatus("Can't save: " + why, false); return; }
            source = fresh;
        }
        SetStatus($"Saved \"{working.name}\".", true);
        RefreshAll();
    }

    static void CopyInto(ShipDesign from, ShipDesign to)
    {
        to.name = from.name; to.hull = from.hull; to.role = from.role; to.size = from.size;
        to.parts.Clear();
        foreach (var p in from.parts) to.parts.Add(new ShipDesignPart { x = p.x, y = p.y, id = p.id });
    }

    void CopyDesign()
    {
        if (working == null) return;
        source = null;
        working = working.Clone();
        working.name += " (copy)";
        nameField.text = working.name;
        SetStatus("Copy on the bench — Save to keep it.", true);
        RefreshAll();
    }

    void DeleteDesign()
    {
        if (source == null) { SetStatus("This design isn't saved yet.", false); return; }
        // Read the hull, then let go of the design BEFORE deleting: the library's change event would
        // otherwise see a missing bench design and jump to another hull.
        string hull = source.hull;
        var doomed = source;
        source = null;
        if (!ShipDesignLibrary.Delete(doomed, out string why)) { source = doomed; SetStatus("Can't delete: " + why, false); return; }
        SetStatus("Deleted.", true);
        foreach (var d in ShipDesignLibrary.ForHull(hull)) { Load(d); return; }
    }

    // ---- refresh ----
    void RefreshAll()
    {
        if (working == null) return;
        var h = working.Hull;
        hullLabel.text = h != null ? $"{h.name}  <size=11><color=#9FB4C8>size {h.size}{(h.flagship ? " · flagship" : "")}" +
            $"{(ShipDesignLibrary.CanSupport(h) ? " · support" : "")}</color></size>" : working.hull;
        var r = working.Role;
        roleLabel.text = r != null ? r.name : "(no role)";
        sizeLabel.text = h != null ? $"{working.size}  <size=11><color=#9FB4C8>({h.minSize}–{h.maxSize}) · {working.Width}×{working.Height} grid</color></size>" : working.size.ToString();
        limitText.text = $"Components {working.CountedComponents}/{working.ComponentLimit} (two armour plates fill one slot)";
        devRow.SetActive(GameMode.DevMode);
        BuildList();
        BuildPalette();
        BuildGrid();
        BuildStats();
    }

    void BuildList()
    {
        for (int i = listHolder.childCount - 1; i >= 0; i--) Destroy(listHolder.GetChild(i).gameObject);
        foreach (var d in ShipDesignLibrary.ForHull(working.hull))
        {
            var dd = d;
            string mark = dd == source ? "> " : "";
            UIFactory.Button(listHolder, $"{mark}{dd.name}{(dd.isDefault ? "  (default)" : "")}", () => Load(dd), 24);
        }
    }

    static string KindHex(ComponentKind k)
    {
        switch (k)
        {
            case ComponentKind.Weapon: return "FF7361";
            case ComponentKind.PointDefense: return "FFB070";
            case ComponentKind.Power: return "FFE873";
            case ComponentKind.Thruster: return "F2CC66";
            case ComponentKind.Armor: return "9EC7F2";
            case ComponentKind.Shield: return "66C8FF";
            case ComponentKind.Sensor: return "66B8FF";
            case ComponentKind.Command: return "D98CFF";
            default: return "8CE0A8";
        }
    }

    static string Short(ComponentDef c)
    {
        // Two to four letters from the name: "Railgun" -> "RAIL", "Point Defense Cannon" -> "PDC".
        var words = c.name.Split(' ');
        if (words.Length >= 2)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var w in words) if (w.Length > 0 && char.IsLetter(w[0])) sb.Append(char.ToUpperInvariant(w[0]));
            return sb.Length > 4 ? sb.ToString(0, 4) : sb.ToString();
        }
        return c.name.Length > 4 ? c.name.Substring(0, 4).ToUpperInvariant() : c.name.ToUpperInvariant();
    }

    void BuildPalette()
    {
        for (int i = paletteHolder.childCount - 1; i >= 0; i--) Destroy(paletteHolder.GetChild(i).gameObject);
        var h = working.Hull;
        UIFactory.WrapText(paletteHolder, "<color=#9FB4C8>Pick a component, then left-click cells to place it; right-click clears. " +
            "Weapons must touch the hull edge (or a same-weapon cluster that does); spinal mounts go on the bow (right edge).</color>",
            UITheme.SmallSize, UITheme.SubText);
        RectTransform row = null; int inRow = 0;
        foreach (var c in ShipComponents.All)
        {
            if (!ShipComponents.Unlocked(c) || !ShipComponents.AllowedOn(c, h, out _)) continue;
            if (row == null || inRow >= 3) { row = Row(paletteHolder, 26); inRow = 0; }
            var cc = c;
            bool sel = c.id == selectedComponent;
            var b = UIFactory.Button(row, $"<color=#{KindHex(c.kind)}>{Short(c)}</color> {c.name}", () => { selectedComponent = cc.id; BuildPalette(); }, 24);
            var bt = b.GetComponentInChildren<TMP_Text>();
            bt.fontSize = 11; bt.enableAutoSizing = true; bt.fontSizeMin = 8; bt.fontSizeMax = 11;
            bt.textWrappingMode = TextWrappingModes.NoWrap; bt.overflowMode = TextOverflowModes.Ellipsis;
            if (sel) b.GetComponent<Image>().color = UITheme.ButtonActive;
            UIFactory.Tooltip(b.gameObject, ComponentTip(c));
            inRow++;
        }
    }

    static string ComponentTip(ComponentDef c)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"<b>{c.name}</b> — {c.blurb}\n{c.metal} metal · {c.energy} energy");
        if (c.power > 0) sb.Append($" · draws {c.power:0.#} power"); else if (c.power < 0) sb.Append($" · makes {-c.power:0.#} power");
        if (c.IsWeapon) sb.Append($"\n{c.family}: {c.damage:0.#} dmg × {c.fireRate:0.#}/day · accuracy {c.accuracy * 100f:0}% · tracking {c.tracking * 100f:0}% · range {c.range:0}");
        if (c.pdValue > 0) sb.Append($"\nPoint defense {c.pdValue:0} ({c.pd})");
        if (c.armor > 0) sb.Append($"\nArmour {c.armor:0}, hull {c.hp:0} · vs kinetic ×{c.vsKinetic:0.#} · energy ×{c.vsEnergy:0.#} · explosive ×{c.vsExplosive:0.#}");
        if (c.shield > 0) sb.Append($"\nShields {c.shield:0} (+{c.shieldRegen:0.#}/day)");
        if (c.thrust > 0) sb.Append($"\nThrust {c.thrust:0.#} · evasion +{c.evasion * 100f:0}% · supply {c.supply:0.##}/day");
        if (c.sensor > 0) sb.Append($"\nSensors +{c.sensor:0}");
        if (c.labor > 0) sb.Append($"\nLabor +{c.labor:0.#}");
        if (c.survey > 0) sb.Append($"\nSurvey speed +{c.survey * 100f:0}%");
        if (c.flagshipOnly) sb.Append("\nFlagship hulls only.");
        if (c.hangarOnly) sb.Append("\nCapital and carrier hulls only.");
        if (c.spinal) sb.Append("\nSpinal: bow edge only, one per design, grows with hull size.");
        return sb.ToString();
    }

    void BuildGrid()
    {
        for (int i = gridHolder.childCount - 1; i >= 0; i--) Destroy(gridHolder.GetChild(i).gameObject);
        int w = working.Width, ht = working.Height;
        Vector2 area = gridHolder.rect.size;
        if (area.x < 10f || area.y < 10f) area = new Vector2(500f, 360f);   // first frame, before layout
        float cell = Mathf.Floor(Mathf.Min((area.x - 20f) / w, (area.y - 30f) / ht, 56f));
        float ox = (area.x - cell * w) * 0.5f, oy = (area.y - cell * ht) * 0.5f;

        var caption = UIFactory.Text(gridHolder, "<size=11><color=#9FB4C8>stern</color></size>                                  <size=11><color=#FFB070>bow  ></color></size>",
            UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Center);
        var crt = caption.rectTransform;
        crt.anchorMin = new Vector2(0, 1); crt.anchorMax = new Vector2(1, 1); crt.pivot = new Vector2(0.5f, 1);
        crt.sizeDelta = new Vector2(0, 18); crt.anchoredPosition = Vector2.zero;

        for (int y = 0; y < ht; y++)
            for (int x = 0; x < w; x++)
            {
                int cx = x, cy = y;
                var part = working.At(x, y);
                var c = part != null ? ShipComponents.Get(part.id) : null;
                bool edge = working.OnEdge(x, y);
                Color bg = c != null ? HexColor(KindHex(c.kind), 0.55f)
                         : edge ? new Color(0.13f, 0.18f, 0.26f, 1f) : new Color(0.08f, 0.11f, 0.16f, 1f);
                var img = UIFactory.Panel(gridHolder, "Cell", bg);
                var rt = img.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0, 1);
                rt.sizeDelta = new Vector2(cell - 2f, cell - 2f);
                rt.anchoredPosition = new Vector2(ox + x * cell, -(oy + y * cell));
                if (working.OnBow(x))
                {
                    var o = img.gameObject.AddComponent<Outline>();
                    o.effectColor = new Color(1f, 0.69f, 0.44f, 0.5f);
                }
                if (c != null && c.IsWeapon && !(c.spinal ? working.OnBow(x) : working.Exposed(x, y)))
                {
                    var o = UIFactory.Ensure<Outline>(img.gameObject);
                    o.effectColor = UITheme.Bad; o.effectDistance = new Vector2(2, -2);
                }
                if (c != null)
                {
                    var t = UIFactory.Text(rt, Short(c), cell > 34 ? 12 : 9, UITheme.Text, TextAlignmentOptions.Center);
                    UIFactory.Stretch(t.rectTransform);
                    UIFactory.Tooltip(img.gameObject, ComponentTip(c));
                }
                var click = img.gameObject.AddComponent<DesignerCell>();
                click.onClick = button =>
                {
                    if (button == PointerEventData.InputButton.Right) working.Remove(cx, cy);
                    else if (!working.Place(selectedComponent, cx, cy, out string why)) { SetStatus("Can't place: " + why, false); return; }
                    RefreshAll();
                };
            }
    }

    static Color HexColor(string hex, float a)
    {
        ColorUtility.TryParseHtmlString("#" + hex, out var c);
        c.a = a;
        return c;
    }

    void BuildStats()
    {
        var s = ShipDesignStats.Of(working);
        var h = working.Hull;
        var r = working.Role;
        var sb = new System.Text.StringBuilder();
        sb.Append($"<b>{working.name}</b>\n<color=#9FB4C8>{(h != null ? h.name : working.hull)} · {(r != null ? r.name : "no role")} · size {working.size}</color>\n");
        if (r != null && !string.IsNullOrEmpty(r.blurb)) sb.Append($"<i>{r.blurb}</i>\n");
        sb.Append($"\n<b>Cost</b> {s.metal} metal · {s.energy} energy · supply {s.supply:0.##}/day\n");
        string pc = s.powerGen + 0.01f >= s.powerUse ? "4DFF6E" : "FF6659";
        sb.Append($"<b>Power</b> <color=#{pc}>{s.powerUse:0.#} needed / {s.powerGen:0.#} generated</color>");
        if (s.powerFactor < 0.999f) sb.Append($" <color=#FF6659>(running at {s.powerFactor * 100f:0}%)</color>");
        sb.Append($"\n<b>Sensors</b> {s.sensor:0}\n<b>Hull</b> {s.hp:0} HP · <b>Armour</b> {s.armor:0}");
        sb.Append($"\n<color=#9FB4C8>Armour vs kinetic ×{s.vsKinetic:0.##} · energy ×{s.vsEnergy:0.##} · explosive ×{s.vsExplosive:0.##}</color>");
        sb.Append($"\n<b>Shields</b> {s.shield:0} (+{s.shieldRegen:0.#}/day)");
        sb.Append($"\n<b>Speed</b> {s.speed:0.#} · <b>Evasion</b> {s.evasion * 100f:0}%");
        sb.Append($"\n\n<b>Weapons</b>  ({s.damagePerDay:0} damage/day)\n");
        if (s.weapons.Count == 0) sb.Append("<color=#9FB4C8>none</color>\n");
        foreach (var w in s.weapons)
        {
            sb.Append($"{w.count}× {w.name}{(w.count > 1 ? " cluster" : "")}{(w.exposed ? "" : " <color=#FF6659>(not exposed — won't fire)</color>")}\n");
            sb.Append($"<color=#9FB4C8>  {w.damage:0.#} dmg · {w.fireRate:0.##}/day · acc {w.accuracy * 100f:0}% · track {w.tracking * 100f:0}% · range {w.range:0} · {w.perDay:0}/day</color>\n");
            sb.Append($"<color=#9FB4C8>  hit vs evasion 10% / 30%: {ShipDesignStats.HitChance(w, 0.1f) * 100f:0}% / {ShipDesignStats.HitChance(w, 0.3f) * 100f:0}%</color>\n");
        }
        sb.Append($"\n<b>Point defense</b> tracking {s.pdTracking:0} · flak {s.pdFlak:0} · PDC {s.pdPdc:0}\n");
        sb.Append("\n<b>Role bonuses</b>\n");
        sb.Append(s.roleBonuses.Count > 0 ? string.Join("\n", s.roleBonuses) : "<color=#9FB4C8>none</color>");
        sb.Append("\n\n<b>Role extras</b>\n");
        bool any = false;
        if (s.labor > 0) { sb.Append($"Labor +{s.labor:0.#} (construction)\n"); any = true; }
        if (s.survey > 0 || s.anomaly > 0) { sb.Append($"Survey speed +{s.survey * 100f:0}% · anomaly discovery +{s.anomaly * 100f:0}%\n"); any = true; }
        if (s.mining > 0) { sb.Append($"Mining {s.mining:0.#}\n"); any = true; }
        if (s.hangar > 0) { sb.Append($"Hangar output {s.hangar:0.##} squadrons\n"); any = true; }
        if (s.stealth > 0) { sb.Append("Cloaked\n"); any = true; }
        if (h != null && h.flagship) { sb.Append($"Flagship: leads up to {ShipDesignLibrary.SupportCapacity(working)} support ships\n"); any = true; }
        if (h != null) { sb.Append(ShipDesignLibrary.CanSupport(h) ? "Can serve as a support ship\n" : $"Not yet a support ship{(string.IsNullOrEmpty(h.supportTech) ? "" : $" (needs {TechDatabase.Get(h.supportTech)?.name})")}\n"); any = true; }
        if (!any) sb.Append("<color=#9FB4C8>none</color>\n");
        var problems = working.Problems();
        if (problems.Count > 0)
        {
            sb.Append("\n<b><color=#FFB070>Problems</color></b>\n");
            foreach (var p in problems) sb.Append($"<color=#FFB070>- {p}</color>\n");
        }
        sb.Append($"\n<color=#9FB4C8>Model: drawn with the existing {(h != null ? h.modelType : "?")} model for now.</color>");
        statsText.text = sb.ToString();
    }
}

/// A designer grid cell: tells left from right clicks (Button only hears the left one).
public class DesignerCell : MonoBehaviour, IPointerClickHandler
{
    public System.Action<PointerEventData.InputButton> onClick;
    public void OnPointerClick(PointerEventData e) => onClick?.Invoke(e.button);
}

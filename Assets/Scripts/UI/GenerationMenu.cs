using UnityEngine;
using UnityEngine.UI;
using TMPro;

// New-game wizard: name your faction, pick your species and difficulty, choose how many star systems
// the galaxy holds, then generate. How full each of those systems is is not a setting — it comes from
// the mass of the system's own star (see SolarSystemGenerator). The home system always gets a
// difficulty-appropriate habitable home world your faction owns (with its moons).
public class GenerationMenu : MonoBehaviour
{
    public static GenerationMenu Instance;

    GameObject root;
    TMP_InputField nameInput;
    Slider systemsS;
    TMP_Text shapeLabel;
    TMP_Text summary;

    int selectedSpecies = 0;
    Difficulty selectedDifficulty = Difficulty.Medium;

    // 2026-12-10 layout: wider window so Species and Empire Colours & Mark share a row (see Build).
    const float WindowW = 780f, WindowH = 700f;
    const float SpeciesPad = 18f;        // per side, around the widest species label
    const float TechOptionH = 34f, TechIconSize = 26f;

    Button[] speciesButtons;
    Outline[] speciesFrames;
    NewGameIdentityBlock identity;

    /// One Starting Weapon / Starting FTL option, painted in the colour of the tech it grants.
    struct TechOption
    {
        public Button button;
        public Image icon;
        public Outline frame;
        public TMP_Text label;
        public string techId;
        public Color pool;
    }
    TechOption[] weaponOptions, ftlOptions;
    bool techIconsDrawn;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("GenerationMenu");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<GenerationMenu>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "New Game", new Vector2(WindowW, WindowH), out root, out _);
        root.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;

        // Scrollable wizard fills the window EXCEPT the bottom strip, where Start Game is pinned so it
        // is always visible without needing to scroll or resize.
        var holder = UIFactory.NewUI(content, "Holder").GetComponent<RectTransform>();
        UIFactory.Stretch(holder, 0, 0, 0, 46);
        UIFactory.ScrollView(holder, out RectTransform col);

        UIFactory.Label(col, "FACTION NAME", UITheme.SmallSize, UITheme.Accent, 16);
        nameInput = UIFactory.InputField(col, "Name your empire…", "Your Empire");

        // ---- Species | Empire colours & mark, one row (2026-12-10) -----------------------------------
        // Colours and mark sit right beside the species list, because they are the same decision: who
        // you are, and what that looks like. Species buttons are sized to their text (widest label plus
        // padding) rather than the full width, which is what frees the right-hand side for the identity
        // block (NewGameIdentityBlock: crest, Primary / Secondary swatches with a slide-out palette,
        // mark grid). CivIdentityPanel is the previous, stacked version and is no longer built here.
        var topRow = Row(col, "SpeciesIdentityRow");
        var speciesCol = Column(topRow, "SpeciesColumn");
        UIFactory.Label(speciesCol, "SPECIES", UITheme.SmallSize, UITheme.Accent, 16);
        var all = SpeciesDatabase.All;
        speciesButtons = new Button[all.Count];
        speciesFrames = new Outline[all.Count];
        float widest = 0f;
        for (int i = 0; i < all.Count; i++)
        {
            int idx = i;
            var s = all[i];
            string label = $"{s.name} — {s.signature}";
            var b = UIFactory.Button(speciesCol, label, () => { selectedSpecies = idx; UpdateSummary(); }, 28);
            var bt = b.GetComponentInChildren<TMP_Text>();
            if (bt != null) widest = Mathf.Max(widest, bt.GetPreferredValues(label).x);
            var so = b.gameObject.AddComponent<Outline>();
            so.effectColor = UITheme.Accent;
            so.effectDistance = new Vector2(1.5f, -1.5f);
            so.enabled = false;
            UIFactory.Tooltip(b.gameObject, $"<b>{s.name}</b> — {s.signature}\n{s.description}\n" +
                                            $"<color=#5AD88C>+</color> {s.strengths}\n<color=#FF6B61>-</color> {s.weaknesses}");
            speciesButtons[i] = b;
            speciesFrames[i] = so;
        }
        // Widest label + SpeciesPad each side, so no name ever touches the button edge.
        Fixed(speciesCol.gameObject, Mathf.Max(160f, Mathf.Ceil(widest) + SpeciesPad * 2f));

        identity = NewGameIdentityBlock.Build(topRow, root.GetComponent<RectTransform>(), UpdateSummary);

        // ---- Starting weapon | Starting FTL, side by side (2026-12-08 outline §6) ----------------------
        // Each option wears the icon and research-pool colour of the tech it grants, exactly as the
        // Research window draws that tech (TechIcons + GameHUD.PoolHex), so the choice reads as "this is
        // where that lives in the tree". The tech ids come from EmpireStart.WeaponTech / FtlTech.
        var choiceRow = Row(col, "StartingChoicesRow");
        var weaponCol = Column(choiceRow, "WeaponColumn");
        Flexible(weaponCol.gameObject);
        UIFactory.Label(weaponCol, "STARTING WEAPON", UITheme.SmallSize, UITheme.Accent, 16);
        var weapons = (StartingWeapon[])System.Enum.GetValues(typeof(StartingWeapon));
        weaponOptions = new TechOption[weapons.Length];
        for (int i = 0; i < weapons.Length; i++)
        {
            var wv = weapons[i];
            weaponOptions[i] = MakeTechOption(weaponCol, EmpireStart.WeaponName(wv), EmpireStart.WeaponTech(wv),
                () => { EmpireStart.Weapon = wv; UpdateSummary(); });
        }
        var ftlCol = Column(choiceRow, "FtlColumn");
        Flexible(ftlCol.gameObject);
        UIFactory.Label(ftlCol, "STARTING FTL", UITheme.SmallSize, UITheme.Accent, 16);
        var ftls = (StartingFtl[])System.Enum.GetValues(typeof(StartingFtl));
        ftlOptions = new TechOption[ftls.Length];
        for (int i = 0; i < ftls.Length; i++)
        {
            var fv = ftls[i];
            ftlOptions[i] = MakeTechOption(ftlCol, EmpireStart.FtlName(fv), EmpireStart.FtlTech(fv),
                () => { EmpireStart.Ftl = fv; UpdateSummary(); });
        }

        UIFactory.Label(col, "DIFFICULTY", UITheme.SmallSize, UITheme.Accent, 16);
        // Matches GameConfig.HomeHabitability / SecondOptionChance / SecondOptionMin.
        UIFactory.Button(col, "Easy  (world 95%+, likely a 2nd at 90%+, rich, fast research)", () => { selectedDifficulty = Difficulty.Easy; UpdateSummary(); }, 28);
        UIFactory.Button(col, "Medium  (world 80%+, 50% chance of a 2nd at 70%+)", () => { selectedDifficulty = Difficulty.Medium; UpdateSummary(); }, 28);
        UIFactory.Button(col, "Hard  (one world, 70%+, scarce, slow research)", () => { selectedDifficulty = Difficulty.Hard; UpdateSummary(); }, 28);

        UIFactory.Label(col, "GALAXY", UITheme.SmallSize, UITheme.Accent, 16);
        systemsS = UIFactory.LabeledSlider(col, "Number of systems", 1f, 12f, 5f, _ => UpdateSummary(), "F0");

        // The galaxy's shape: one button that cycles, so the column does not grow by four rows.
        var shapeBtn = UIFactory.Button(col, "", null, 28);
        shapeLabel = shapeBtn.GetComponentInChildren<TMP_Text>();
        shapeBtn.onClick.AddListener(() =>
        {
            var all = (GalaxyGenerator.Shape[])System.Enum.GetValues(typeof(GalaxyGenerator.Shape));
            int next = (System.Array.IndexOf(all, GalaxyGenerator.CurrentShape) + 1) % all.Length;
            GalaxyGenerator.CurrentShape = all[next];
            UpdateSummary();
        });
        UIFactory.Tooltip(shapeBtn.gameObject,
            "<b>Galaxy shape</b>\nHow the star systems are laid out around the core. Click to cycle.");

        // "Average planets per system" USED TO BE HERE, and it is gone rather than hidden.
        //
        // A system's size is decided by its Solar System Mass allowance now — 100 per solar mass of its
        // star or stars, spent outward on planets, their moons and any belts until it runs out (see
        // SolarSystemGenerator). That makes a binary genuinely richer than a red dwarf, which is the
        // point. A slider asking for four planets is a second, contradictory answer to the same
        // question: a dim star that can only afford two either ignores the slider or breaks the ceiling,
        // and there is no version of that where both rules are true.
        //
        // What replaced it as information is the note below — the player still gets told what decides
        // how full their galaxy will be, which is what the slider was really communicating.
        UIFactory.Label(col,
            "<size=10><color=#9FB4C8>Each system's planets, moons and asteroid belts are funded by the " +
            "mass of its own star: brighter suns and multiple-star systems build larger systems.</color></size>",
            UITheme.SmallSize, UITheme.Text, 34);

        summary = UIFactory.Label(col, "", UITheme.SmallSize, UITheme.Text, 56);

        // Start Game pinned to the bottom of the window (outside the scroll), always visible.
        var start = UIFactory.Button(content, "Start Game", StartGame, 40);
        var srt = start.GetComponent<RectTransform>();
        srt.anchorMin = new Vector2(0, 0); srt.anchorMax = new Vector2(1, 0); srt.pivot = new Vector2(0.5f, 0);
        srt.sizeDelta = new Vector2(-8, 40); srt.anchoredPosition = new Vector2(0, 4);
        start.GetComponent<LayoutElement>().ignoreLayout = true;

        root.SetActive(false);
    }

    void UpdateSummary()
    {
        var s = SpeciesDatabase.Get(selectedSpecies);
        summary.text = $"<b>{s.name}</b> · <b>{selectedDifficulty}</b> · " +
                       $"{Mathf.RoundToInt(systemsS.value)} systems · {GalaxyGenerator.ShapeName(GalaxyGenerator.CurrentShape)}\n" +
                       $"{EmpireStart.WeaponName(EmpireStart.Weapon)} · {EmpireStart.FtlName(EmpireStart.Ftl)}";
        if (shapeLabel != null) shapeLabel.text = "Shape: " + GalaxyGenerator.ShapeName(GalaxyGenerator.CurrentShape);
        RefreshSelection();
    }

    public void Open()
    {
        DrawTechIcons();
        if (identity != null) { identity.ClosePopup(); identity.Refresh(); }
        UpdateSummary();
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
    }

    // ---- selection highlight (species, weapon, FTL) ----------------------------------------------

    void RefreshSelection()
    {
        if (speciesButtons != null)
        {
            var selBg = Color.Lerp(UITheme.ButtonBg, UITheme.Accent, 0.30f);
            for (int i = 0; i < speciesButtons.Length; i++)
            {
                bool on = i == selectedSpecies;
                NewGameIdentityBlock.PaintButton(speciesButtons[i], on ? selBg : UITheme.ButtonBg);
                if (speciesFrames[i] != null) speciesFrames[i].enabled = on;
            }
        }
        if (weaponOptions != null)
            for (int i = 0; i < weaponOptions.Length; i++)
                PaintTechOption(weaponOptions[i], weaponOptions[i].techId == EmpireStart.WeaponTech(EmpireStart.Weapon));
        if (ftlOptions != null)
            for (int i = 0; i < ftlOptions.Length; i++)
                PaintTechOption(ftlOptions[i], ftlOptions[i].techId == EmpireStart.FtlTech(EmpireStart.Ftl));
    }

    static void PaintTechOption(TechOption o, bool on)
    {
        if (o.button == null) return;
        // Unselected: a faint wash of the pool colour with a pool-coloured rim. Selected: a strong wash,
        // a white rim and white label — unmistakable next to its neighbours whatever the pool colour.
        NewGameIdentityBlock.PaintButton(o.button, Color.Lerp(UITheme.ButtonBg, o.pool, on ? 0.55f : 0.14f));
        if (o.frame != null)
        {
            o.frame.effectColor = on ? Color.white : new Color(o.pool.r, o.pool.g, o.pool.b, 0.55f);
            o.frame.effectDistance = on ? new Vector2(2f, -2f) : new Vector2(1f, -1f);
        }
        if (o.label != null)
        {
            o.label.color = on ? Color.white : UITheme.Text;
            o.label.fontStyle = on ? FontStyles.Bold : FontStyles.Normal;
        }
    }

    // ---- Starting Weapon / FTL options ----------------------------------------------------------

    TechOption MakeTechOption(Transform parent, string text, string techId, System.Action onClick)
    {
        var tech = TechDatabase.Get(techId);
        var o = new TechOption { techId = techId, pool = tech != null ? PoolColor(tech.Pool) : UITheme.AccentDim };

        o.button = UIFactory.Button(parent, text, onClick, TechOptionH);
        o.label = o.button.GetComponentInChildren<TMP_Text>();
        if (o.label != null)
        {
            o.label.alignment = TextAlignmentOptions.MidlineLeft;
            UIFactory.Stretch(o.label.rectTransform, 14f + TechIconSize + 10f, 8f, 0f, 0f);
        }

        // Pool-colour strip down the left edge, then the tech's own emblem.
        var strip = UIFactory.Panel(o.button.transform, "PoolStrip", o.pool);
        strip.raycastTarget = false;
        var srt = strip.rectTransform;
        srt.anchorMin = new Vector2(0, 0); srt.anchorMax = new Vector2(0, 1); srt.pivot = new Vector2(0, 0.5f);
        srt.sizeDelta = new Vector2(4f, 0f); srt.anchoredPosition = Vector2.zero;

        o.icon = UIFactory.Panel(o.button.transform, "TechIcon", Color.white);
        o.icon.raycastTarget = false;
        o.icon.preserveAspect = true;
        o.icon.enabled = false;   // drawn on first Open (DrawTechIcons) — no icon work at boot
        var irt = o.icon.rectTransform;
        irt.anchorMin = irt.anchorMax = new Vector2(0, 0.5f); irt.pivot = new Vector2(0, 0.5f);
        irt.sizeDelta = new Vector2(TechIconSize, TechIconSize); irt.anchoredPosition = new Vector2(12f, 0f);

        o.frame = o.button.gameObject.AddComponent<Outline>();

        string where = tech != null
            ? $"Starts you with <b>{tech.name}</b> — found in the research tree under {tech.branch}, " +
              $"paid from the {GameHUD.PoolTag(tech.Pool)} pool."
            : "Starts you with this technology.";
        UIFactory.Tooltip(o.button.gameObject, $"<b>{text}</b>\n{where}\nThe others stay researchable.");
        return o;
    }

    /// The emblems are drawn on first Open rather than at boot: TechIcons draws on the CPU, and the
    /// New Game screen is the only place these seven appear before the Research window ever opens.
    void DrawTechIcons()
    {
        if (techIconsDrawn) return;
        techIconsDrawn = true;
        DrawIcons(weaponOptions);
        DrawIcons(ftlOptions);
    }

    static void DrawIcons(TechOption[] options)
    {
        if (options == null) return;
        for (int i = 0; i < options.Length; i++)
        {
            if (options[i].icon == null) continue;
            var sp = TechIcons.GetNow(TechDatabase.Get(options[i].techId));
            options[i].icon.sprite = sp;
            options[i].icon.enabled = sp != null;
        }
    }

    /// The research window's pool colours (ResearchWindow.PoolColor is private; same source, PoolHex).
    static Color PoolColor(ResearchPool p)
        => ColorUtility.TryParseHtmlString("#" + GameHUD.PoolHex(p), out var c) ? c : UITheme.Text;

    // ---- layout helpers ------------------------------------------------------------------------

    /// A horizontal row of columns, top-aligned, each column sized by its own LayoutElement.
    static Transform Row(Transform parent, string name)
    {
        var go = UIFactory.NewUI(parent, name);
        var h = go.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 24f; h.padding = new RectOffset(0, 0, 0, 0);
        h.childAlignment = TextAnchor.UpperLeft;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = false;
        return go.transform;
    }

    static Transform Column(Transform parent, string name)
    {
        var go = UIFactory.NewUI(parent, name);
        var v = go.AddComponent<VerticalLayoutGroup>();
        v.spacing = 6f; v.padding = new RectOffset(0, 0, 0, 0);
        v.childAlignment = TextAnchor.UpperLeft;
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        return go.transform;
    }

    static void Fixed(GameObject go, float width)
    {
        var le = UIFactory.Ensure<LayoutElement>(go);
        le.minWidth = width; le.preferredWidth = width; le.flexibleWidth = 0f;
    }

    static void Flexible(GameObject go)
    {
        var le = UIFactory.Ensure<LayoutElement>(go);
        le.minWidth = 200f; le.flexibleWidth = 1f;
    }

    public void Toggle() { if (root.activeSelf) root.SetActive(false); else Open(); }

    void StartGame()
    {
        SpeciesManager.Select(selectedSpecies);
        GameConfig.CurrentDifficulty = selectedDifficulty;
        string fn = string.IsNullOrWhiteSpace(nameInput.text) ? "Your Empire" : nameInput.text.Trim();
        GameConfig.FactionName = fn;
        if (FactionManager.Player != null) FactionManager.Player.name = fn;

        // Menus close FIRST, so the loading screen covers an empty backdrop rather than the wizard.
        root.SetActive(false);
        StartMenu.Instance?.Close();
        EscapeMenu.Instance?.Close();

        // Time stays paused until the galaxy exists. Resuming here would run the simulation against a
        // half-built world for the frames generation spans — colony ticks and faction AI on a galaxy
        // whose systems are still being added.
        GameManager.Instance?.GenerateGalaxyAsync(Mathf.RoundToInt(systemsS.value));
    }
}

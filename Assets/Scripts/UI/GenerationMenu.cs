using UnityEngine;
using UnityEngine.UI;
using TMPro;

// New-game wizard: name your faction, pick your species and your start, set the rivals, choose how many
// star systems the galaxy holds, then generate. How full each of those systems is is not a setting — it
// comes from the mass of the system's own star (see SolarSystemGenerator).
//
// DIFFICULTY (2026-12-18b, docs/difficulty.md) is two things now:
//   START    one start; its only dial is the starting world's habitability for your species (55 / 70 / 85 /
//            100%, GameConfig.StartLevels). The rating is the difficulty, and HabitabilityYield turns it
//            into the world's output.
//   RIVALS   an Economy slider, an Aggression slider (five snapping nodes each, Normal in the middle) and
//            how many AI empires spawn, with the live "resulting difficulty" (the two sliders' average).
//            Most empires take the chosen pair, the rest vary round Normal (AIDifficulty.Mix).
public class GenerationMenu : MonoBehaviour
{
    public static GenerationMenu Instance;

    GameObject root;
    TMP_InputField nameInput;
    Slider systemsS;
    TMP_Text shapeLabel;
    TMP_Text summary;

    int selectedSpecies = 0;
    // 2026-12-18b difficulty: the start's level (index into GameConfig.StartLevels) and the rivals' sliders.
    int selectedStart = 1;                 // 85%, Normal
    int selectedEconomy = 0, selectedAggression = 0;
    int selectedEmpires = -1;              // -1: every rival in the roster

    // ============================================================================================
    // LAYOUT (2026-12-14). "The New Game wizard is cramped (starting weapon/FTL rows cut off at 720p) —
    // make it fit and look good, with a preview of the chosen species and galaxy settings."
    //
    // The 780x700 window stacked everything in one scrolling column, so at 720p the starting weapon and
    // FTL rows sat below the fold. It is a wide window in THREE columns now, sized for the 1920x1080
    // reference canvas (WindowFit still clamps it to any screen):
    //
    //   WHO YOU ARE              | WHAT YOU LOOK LIKE AND START WITH | PREVIEW
    //   faction name             | colours & mark (identity block)   | species card: colour, signature,
    //   species (5)              | starting weapon | starting FTL    |   description, attribute bars,
    //   start (habitability)     | rivals: economy, aggression,      |   habitat and air
    //   galaxy size + shape      |   empire count, resulting level   | galaxy sketch: shape + systems
    //
    // with a footer bar under all three: the one-line summary and a large START GAME. The scroll view is
    // kept round the columns as a safety net for very small windows; at 720p nothing needs it.
    // ============================================================================================
    const float WindowW = 1340f, WindowH = 830f;
    const float LeftW = 360f, RightW = 400f;
    const float TechOptionH = 36f, TechIconSize = 26f;
    const float FooterH = 62f;

    Button[] speciesButtons;
    Outline[] speciesFrames;
    TMP_Text startNote;
    TMP_Text rivalResult, rivalNote;
    Slider startS, economyS, aggressionS, empiresS;
    NewGameIdentityBlock identity;

    // ---- the preview column ----
    Image speciesHeader;
    TMP_Text speciesName, speciesSig, speciesDesc, speciesHabitat;
    RectTransform[] attrFill;
    TMP_Text[] attrValue;
    RawImage galaxyView;
    Texture2D galaxyTex;
    Color32[] galaxyPx;
    TMP_Text galaxyCaption;
    int drawnCount = -1, drawnShape = -1, drawnSpecies = -1;
    const int GalW = 360, GalH = 190;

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

        // The columns fill the window EXCEPT the footer strip, where the summary and Start Game are pinned
        // so they are always visible.
        var holder = UIFactory.NewUI(content, "Holder").GetComponent<RectTransform>();
        UIFactory.Stretch(holder, 0, 0, 0, FooterH + 6f);
        UIFactory.ScrollView(holder, out RectTransform scroll);

        var row = Row(scroll, "Columns");
        var left = Column(row, "Left");
        Fixed(left.gameObject, LeftW);
        var mid = Column(row, "Middle");
        Flexible(mid.gameObject, 380f);
        var right = Column(row, "Preview");
        Fixed(right.gameObject, RightW);

        // ---- LEFT: who you are ---------------------------------------------------------------------
        Heading(left, "FACTION NAME");
        nameInput = UIFactory.InputField(left, "Name your empire…", "Your Empire");

        Heading(left, "SPECIES");
        var all = SpeciesDatabase.All;
        speciesButtons = new Button[all.Count];
        speciesFrames = new Outline[all.Count];
        for (int i = 0; i < all.Count; i++)
        {
            int idx = i;
            var s = all[i];
            var b = UIFactory.Button(left, $"{s.name}  <color=#9FB4C8>—  {s.signature}</color>", () => { selectedSpecies = idx; UpdateSummary(); }, 34);
            var bt = b.GetComponentInChildren<TMP_Text>();
            if (bt != null) { bt.alignment = TextAlignmentOptions.MidlineLeft; UIFactory.Stretch(bt.rectTransform, 18f, 8f, 0f, 0f); }
            // The species' own colour down the left edge.
            var strip = UIFactory.Panel(b.transform, "SpeciesStrip", s.color);
            strip.raycastTarget = false;
            var srt = strip.rectTransform;
            srt.anchorMin = new Vector2(0, 0); srt.anchorMax = new Vector2(0, 1); srt.pivot = new Vector2(0, 0.5f);
            srt.sizeDelta = new Vector2(5f, 0f); srt.anchoredPosition = Vector2.zero;
            var so = b.gameObject.AddComponent<Outline>();
            so.effectColor = UITheme.Accent;
            so.effectDistance = new Vector2(1.5f, -1.5f);
            so.enabled = false;
            // 2026-12-14: + the race's resource leanings (RaceResources) — where it will want to settle.
            UIFactory.Tooltip(b.gameObject, $"<b>{s.name}</b> — {s.signature}\n{s.description}\n" +
                                            $"<color=#5AD88C>+</color> {s.strengths}\n<color=#FF6B61>-</color> {s.weaknesses}\n" +
                                            $"<color=#9FB4C8>Resources:</color> {RaceResources.AffinityLine(idx)}");
            speciesButtons[i] = b;
            speciesFrames[i] = so;
        }

        // START (2026-12-18b): one start, one dial — the starting world's habitability for the species.
        // Left to right: harshest to kindest (GameConfig.StartLevels is best first, so the index flips).
        Heading(left, "START");
        int nStart = GameConfig.StartLevels.Length;
        startS = NodeSlider(left, "Starting world habitability", nStart, nStart - 1 - selectedStart,
            i => GameConfig.StartLevelNames[nStart - 1 - i] + $" ({GameConfig.StartLevels[nStart - 1 - i]:0}%)",
            i => { selectedStart = nStart - 1 - i; UpdateSummary(); });
        UIFactory.Tooltip(startS.gameObject,
            "<b>Starting world habitability</b>\nHow well your home world suits your species. This is the start's " +
            "difficulty: a kinder world produces more (x0.80 at 55% up to x1.15 at 100%).");
        startNote = UIFactory.WrapText(left, "", UITheme.SmallSize, UITheme.SubText);

        Heading(left, "GALAXY");
        // 2026-12-19 rival audit: the default leaves room for every rival — a system each beside yours plus
        // two spare (AIDifficulty.RecommendedSystems: 8 for 5 rivals). It was 5, and two empires spawned homeless.
        int startEmp = selectedEmpires < 0 ? AIDifficulty.MaxEmpires : selectedEmpires;
        systemsS = UIFactory.LabeledSlider(left, "Number of systems", 1f, 12f,
            Mathf.Min(12, AIDifficulty.RecommendedSystems(startEmp)), _ => OnSystemsChanged(), "F0");

        // The galaxy's shape: one button that cycles, so the column does not grow by four rows.
        var shapeBtn = UIFactory.Button(left, "", null, 32);
        shapeLabel = shapeBtn.GetComponentInChildren<TMP_Text>();
        shapeBtn.onClick.AddListener(() =>
        {
            var shapes = (GalaxyGenerator.Shape[])System.Enum.GetValues(typeof(GalaxyGenerator.Shape));
            int next = (System.Array.IndexOf(shapes, GalaxyGenerator.CurrentShape) + 1) % shapes.Length;
            GalaxyGenerator.CurrentShape = shapes[next];
            UpdateSummary();
        });
        UIFactory.Tooltip(shapeBtn.gameObject,
            "<b>Galaxy shape</b>\nHow the star systems are laid out around the core. Click to cycle.");

        // "Average planets per system" USED TO BE HERE, and it is gone rather than hidden: a system's size
        // is decided by its Solar System Mass allowance (SolarSystemGenerator), so a slider asking for four
        // planets would be a second, contradictory answer to the same question. The note says what decides.
        UIFactory.WrapText(left,
            "<size=11><color=#9FB4C8>Each system's planets, moons and asteroid belts are funded by the " +
            "mass of its own star: brighter suns and multiple-star systems build larger systems.</color></size>",
            UITheme.SmallSize, UITheme.Text);

        // VICTORY (2026-12-20): pick any combination of win conditions. Hover each for what it means.
        // None ticked == an endless game with no victory screen (VictoryConfig.AnyEnabled).
        Heading(left, "VICTORY");
        UIFactory.WrapText(left,
            "<size=11><color=#9FB4C8>How the game can be won. Tick any combination; with none ticked the " +
            "game is endless.</color></size>",
            UITheme.SmallSize, UITheme.Text);
        foreach (VictoryCondition vc in System.Enum.GetValues(typeof(VictoryCondition)))
        {
            var cond = vc;   // capture per-iteration for the closure
            var tg = UIFactory.Toggle(left, Victory.Name(cond), VictoryConfig.IsEnabled(cond),
                on => { VictoryConfig.SetEnabled(cond, on); UpdateSummary(); });
            UIFactory.Tooltip(tg.gameObject, $"<b>{Victory.Name(cond)}</b>\n{Victory.Blurb(cond)}");
        }

        // ---- MIDDLE: what you look like, and what you start with ----------------------------------
        // Colours and mark (NewGameIdentityBlock: crest, Primary / Secondary swatches with a slide-out
        // palette, mark grid), then the two starting choices side by side.
        identity = NewGameIdentityBlock.Build(mid, root.GetComponent<RectTransform>(), UpdateSummary);

        // ---- Starting weapon | Starting FTL, side by side (2026-12-08 outline §6) -------------------
        // Each option wears the icon and research-pool colour of the tech it grants, exactly as the
        // Research window draws that tech (TechIcons + GameHUD.PoolHex), so the choice reads as "this is
        // where that lives in the tree". The tech ids come from EmpireStart.WeaponTech / FtlTech.
        var choiceRow = Row(mid, "StartingChoicesRow");
        choiceRow.GetComponent<HorizontalLayoutGroup>().spacing = 14f;
        var weaponCol = Column(choiceRow, "WeaponColumn");
        Flexible(weaponCol.gameObject, 170f);
        Heading(weaponCol, "STARTING WEAPON");
        var weapons = (StartingWeapon[])System.Enum.GetValues(typeof(StartingWeapon));
        weaponOptions = new TechOption[weapons.Length];
        for (int i = 0; i < weapons.Length; i++)
        {
            var wv = weapons[i];
            weaponOptions[i] = MakeTechOption(weaponCol, EmpireStart.WeaponName(wv), EmpireStart.WeaponTech(wv),
                () => { EmpireStart.Weapon = wv; UpdateSummary(); });
        }
        var ftlCol = Column(choiceRow, "FtlColumn");
        Flexible(ftlCol.gameObject, 170f);
        Heading(ftlCol, "STARTING FTL");
        var ftls = (StartingFtl[])System.Enum.GetValues(typeof(StartingFtl));
        ftlOptions = new TechOption[ftls.Length];
        for (int i = 0; i < ftls.Length; i++)
        {
            var fv = ftls[i];
            ftlOptions[i] = MakeTechOption(ftlCol, EmpireStart.FtlName(fv), EmpireStart.FtlTech(fv),
                () => { EmpireStart.Ftl = fv; UpdateSummary(); });
        }

        // ---- RIVALS (2026-12-18b): economy, aggression, how many -----------------------------------------
        // Each slider snaps to its five nodes while dragged (wholeNumbers), ticks drawn at each node.
        var rivals = Row(mid, "RivalsHeadingRow");
        Heading(rivals, "RIVALS");
        rivalResult = UIFactory.Label(rivals, "", UITheme.SmallSize, UITheme.Text, 18);
        rivalResult.alignment = TextAlignmentOptions.MidlineRight;
        Flexible(rivalResult.gameObject, 120f);
        economyS = NodeSlider(mid, "Economy", AIDifficulty.NodeCount, selectedEconomy - AIDifficulty.MinLevel,
            i => AIDifficulty.LevelNames[i], i => { selectedEconomy = i + AIDifficulty.MinLevel; UpdateSummary(); });
        UIFactory.Tooltip(economyS.gameObject,
            "<b>Rival economy</b>\nHow fast most rival empires research, grow, settle, build ships and develop " +
            "their worlds (x0.55 to x1.5).");
        aggressionS = NodeSlider(mid, "Aggression", AIDifficulty.NodeCount, selectedAggression - AIDifficulty.MinLevel,
            i => AIDifficulty.LevelNames[i], i => { selectedAggression = i + AIDifficulty.MinLevel; UpdateSummary(); });
        UIFactory.Tooltip(aggressionS.gameObject,
            "<b>Rival aggression</b>\nHow soon, how often and how readily most hostile empires send war-bands " +
            "against you.");
        int maxEmp = Mathf.Max(1, AIDifficulty.MaxEmpires);
        empiresS = UIFactory.LabeledSlider(mid, "AI empires", 1f, maxEmp,
            selectedEmpires < 0 ? maxEmp : Mathf.Clamp(selectedEmpires, 1, maxEmp),
            v => OnEmpiresChanged(Mathf.RoundToInt(v)), "F0", 40f);
        empiresS.wholeNumbers = true;
        DrawTicks(empiresS, maxEmp);
        UIFactory.Tooltip(empiresS.gameObject,
            "<b>AI empires</b>\nHow many rival empires spawn. At least one of them is at war with you.");
        rivalNote = UIFactory.WrapText(mid, "", UITheme.SmallSize, UITheme.SubText);

        // ---- RIGHT: the preview ------------------------------------------------------------------------
        BuildSpeciesCard(right);
        BuildGalaxyCard(right);

        // ---- FOOTER: summary + Start Game, pinned ---------------------------------------------------
        var foot = UIFactory.Panel(content, "Footer", new Color(0.03f, 0.05f, 0.09f, 0.9f));
        var frt = foot.rectTransform;
        frt.anchorMin = new Vector2(0, 0); frt.anchorMax = new Vector2(1, 0); frt.pivot = new Vector2(0.5f, 0);
        frt.sizeDelta = new Vector2(0f, FooterH); frt.anchoredPosition = Vector2.zero;
        var rule = UIFactory.Panel(foot.transform, "Rule", new Color(UITheme.Accent.r, UITheme.Accent.g, UITheme.Accent.b, 0.35f));
        rule.raycastTarget = false;
        var rrt = rule.rectTransform;
        rrt.anchorMin = new Vector2(0, 1); rrt.anchorMax = new Vector2(1, 1); rrt.pivot = new Vector2(0.5f, 1);
        rrt.sizeDelta = new Vector2(0, 1); rrt.anchoredPosition = Vector2.zero;

        summary = UIFactory.Text(foot.transform, "", UITheme.BodySize, UITheme.Text, TextAlignmentOptions.MidlineLeft);
        UIFactory.Stretch(summary.rectTransform, 14f, 330f, 4f, 4f);

        var start = UIFactory.Button(foot.transform, "<b>START GAME</b>", StartGame, 46);
        NewGameIdentityBlock.PaintButton(start, Color.Lerp(UITheme.ButtonBg, UITheme.Accent, 0.62f));
        UIFactory.HoverTint(start, Color.Lerp(UITheme.Accent, Color.white, 0.25f));   // after: PaintButton resets hover
        var stt = start.GetComponentInChildren<TMP_Text>();
        if (stt != null) { stt.fontSize = 20; stt.characterSpacing = 6f; stt.color = Color.white; }
        var sbrt = start.GetComponent<RectTransform>();
        sbrt.anchorMin = sbrt.anchorMax = new Vector2(1f, 0.5f); sbrt.pivot = new Vector2(1f, 0.5f);
        sbrt.sizeDelta = new Vector2(300f, 46f); sbrt.anchoredPosition = new Vector2(-8f, 0f);
        UIFactory.Ensure<LayoutElement>(start.gameObject).ignoreLayout = true;

        root.SetActive(false);
    }

    // ---- Node sliders (2026-12-18b) ------------------------------------------------------------------

    /// A slider of `nodes` definite levels (0..nodes-1): it snaps to the nearest node while dragged
    /// (wholeNumbers), draws a tick at each, and its readout names the level rather than the number.
    static Slider NodeSlider(Transform parent, string label, int nodes, int initial,
                             System.Func<int, string> name, System.Action<int> onChanged)
    {
        TMP_Text readout = null;
        var slider = UIFactory.LabeledSlider(parent, label, 0f, nodes - 1, Mathf.Clamp(initial, 0, nodes - 1), v =>
        {
            int i = Mathf.RoundToInt(v);
            if (readout != null) readout.text = name(i);
            onChanged?.Invoke(i);
        }, "F0", 40f);
        slider.wholeNumbers = true;
        // LabeledSlider's second text is its readout (caption first); it writes the number, then calls back.
        var texts = slider.transform.parent.GetComponentsInChildren<TMP_Text>(true);
        if (texts.Length > 1) readout = texts[1];
        if (readout != null) readout.text = name(Mathf.RoundToInt(slider.value));
        DrawTicks(slider, nodes);
        return slider;
    }

    /// Small ticks at each of `nodes` positions, inside the handle's slide area so they line up with
    /// where the handle stops. Behind the handle; not raycast targets.
    static void DrawTicks(Slider slider, int nodes)
    {
        if (slider == null || slider.handleRect == null || nodes < 2) return;
        var area = slider.handleRect.parent;
        for (int i = 0; i < nodes; i++)
        {
            float x = i / (float)(nodes - 1);
            bool mid = (nodes % 2 == 1) && i == nodes / 2;
            var tick = UIFactory.Panel(area, "Tick" + i,
                mid ? new Color(UITheme.Accent.r, UITheme.Accent.g, UITheme.Accent.b, 0.9f) : new Color(0.75f, 0.85f, 0.95f, 0.55f));
            tick.raycastTarget = false;
            var rt = tick.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(x, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(2f, mid ? 16f : 12f);
            rt.anchoredPosition = Vector2.zero;
            tick.transform.SetSiblingIndex(0);   // behind the handle
        }
    }

    static void Heading(Transform parent, string text)
        => UIFactory.Label(parent, text, UITheme.SmallSize, UITheme.Accent, 18).characterSpacing = 3f;

    // ---- The species card --------------------------------------------------------------------------
    static readonly string[] AttrNames = { "Intellect", "Longevity", "Fertility", "Durability", "Adaptability" };

    void BuildSpeciesCard(Transform parent)
    {
        Heading(parent, "PREVIEW");
        var card = UIFactory.Panel(parent, "SpeciesCard", UITheme.RowBg);
        var v = UIFactory.VerticalLayout(card.rectTransform, 4f, new RectOffset(14, 14, 10, 12));
        v.childAlignment = TextAnchor.UpperLeft;
        // No ContentSizeFitter: the column's layout group already sizes the card to its preferred height.

        speciesHeader = UIFactory.Panel(card.transform, "ColourBar", Color.white);
        speciesHeader.raycastTarget = false;
        UIFactory.AddLayout(speciesHeader.gameObject, 4f, 4f);

        speciesName = UIFactory.Label(card.transform, "", 26, Color.white, 34);
        speciesName.fontStyle = FontStyles.Bold;
        speciesName.characterSpacing = 2f;
        speciesSig = UIFactory.Label(card.transform, "", UITheme.SmallSize, UITheme.SubText, 16);
        speciesDesc = UIFactory.WrapText(card.transform, "", UITheme.SmallSize, UITheme.Text);

        attrFill = new RectTransform[AttrNames.Length];
        attrValue = new TMP_Text[AttrNames.Length];
        for (int i = 0; i < AttrNames.Length; i++)
        {
            var row = UIFactory.NewUI(card.transform, "Attr");
            UIFactory.AddLayout(row, 18f, 18f);
            var lbl = UIFactory.Text(row.transform, AttrNames[i], UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.MidlineLeft);
            var nrt = lbl.rectTransform;
            nrt.anchorMin = new Vector2(0, 0); nrt.anchorMax = new Vector2(0, 1); nrt.pivot = new Vector2(0, 0.5f);
            nrt.sizeDelta = new Vector2(96f, 0f); nrt.anchoredPosition = Vector2.zero;

            var track = UIFactory.Panel(row.transform, "Track", UITheme.TrackBg);
            track.raycastTarget = false;
            var trt = track.rectTransform;
            trt.anchorMin = new Vector2(0, 0.5f); trt.anchorMax = new Vector2(1, 0.5f);
            trt.offsetMin = new Vector2(100f, -4f); trt.offsetMax = new Vector2(-30f, 4f);
            var fill = UIFactory.Panel(track.transform, "Fill", UITheme.Accent);
            fill.raycastTarget = false;
            attrFill[i] = fill.rectTransform;
            attrFill[i].anchorMin = Vector2.zero; attrFill[i].anchorMax = new Vector2(0.5f, 1f);
            attrFill[i].offsetMin = attrFill[i].offsetMax = Vector2.zero;

            attrValue[i] = UIFactory.Text(row.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.MidlineRight);
            var vrt = attrValue[i].rectTransform;
            vrt.anchorMin = new Vector2(1, 0); vrt.anchorMax = new Vector2(1, 1); vrt.pivot = new Vector2(1, 0.5f);
            vrt.sizeDelta = new Vector2(26f, 0f); vrt.anchoredPosition = Vector2.zero;
        }
        speciesHabitat = UIFactory.WrapText(card.transform, "", 11, UITheme.SubText);
    }

    void RefreshSpeciesCard()
    {
        var s = SpeciesDatabase.Get(selectedSpecies);
        if (speciesHeader != null) speciesHeader.color = s.color;
        if (speciesName != null) { speciesName.text = s.name.ToUpperInvariant(); speciesName.color = Color.Lerp(s.color, Color.white, 0.25f); }
        if (speciesSig != null) speciesSig.text = "Famed for " + s.signature;
        if (speciesDesc != null) speciesDesc.text = s.description;
        int[] vals = { s.iq, s.longevity, s.fertility, s.durability, s.adaptability };
        for (int i = 0; i < vals.Length && attrFill != null && i < attrFill.Length; i++)
        {
            float k = Mathf.Clamp01(vals[i] / 10f);
            attrFill[i].anchorMax = new Vector2(k, 1f);
            var img = attrFill[i].GetComponent<Image>();
            if (img != null) img.color = Color.Lerp(s.color, Color.white, 0.15f);
            if (attrValue[i] != null) attrValue[i].text = vals[i].ToString();
        }
        if (speciesHabitat != null)
            speciesHabitat.text = $"<b>Home:</b> {s.habitat}\n<b>Air:</b> {s.AtmosphereLine()}";
    }

    // ---- The galaxy sketch -------------------------------------------------------------------------
    //
    // Not the real layout (that is rolled from the galaxy's own seed when it is generated) but the same
    // SHAPE with the chosen number of systems in it: a disc, spiral arms, an ellipse or a ring of dust
    // round a bright core, the systems as stars, and yours marked in your species' colour. Redrawn on
    // the CPU only when the count, the shape or the species changes (360x190: a few hundred microseconds).

    void BuildGalaxyCard(Transform parent)
    {
        var card = UIFactory.Panel(parent, "GalaxyCard", new Color(0.015f, 0.02f, 0.045f, 1f));
        UIFactory.AddLayout(card.gameObject, GalH + 34f, GalH + 34f);
        galaxyView = UIFactory.NewUI(card.transform, "Sketch").AddComponent<RawImage>();
        galaxyView.raycastTarget = false;
        var grt = galaxyView.rectTransform;
        grt.anchorMin = new Vector2(0.5f, 1f); grt.anchorMax = new Vector2(0.5f, 1f); grt.pivot = new Vector2(0.5f, 1f);
        grt.sizeDelta = new Vector2(GalW, GalH); grt.anchoredPosition = new Vector2(0f, -4f);
        galaxyCaption = UIFactory.Text(card.transform, "", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Center);
        var crt = galaxyCaption.rectTransform;
        crt.anchorMin = new Vector2(0, 0); crt.anchorMax = new Vector2(1, 0); crt.pivot = new Vector2(0.5f, 0);
        crt.sizeDelta = new Vector2(0, 26f); crt.anchoredPosition = new Vector2(0, 4f);
    }

    void RefreshGalaxySketch()
    {
        if (galaxyView == null) return;
        int count = Mathf.RoundToInt(systemsS.value);
        int shape = (int)GalaxyGenerator.CurrentShape;
        if (count == drawnCount && shape == drawnShape && selectedSpecies == drawnSpecies) return;
        drawnCount = count; drawnShape = shape; drawnSpecies = selectedSpecies;

        if (galaxyTex == null)
        {
            galaxyTex = new Texture2D(GalW, GalH, TextureFormat.RGBA32, false)
            { name = "NewGameGalaxySketch", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            galaxyPx = new Color32[GalW * GalH];
            galaxyView.texture = galaxyTex;
        }
        for (int i = 0; i < galaxyPx.Length; i++) galaxyPx[i] = new Color32(4, 6, 14, 255);

        var rng = new System.Random(count * 131 + shape * 7);
        float cx = GalW * 0.5f, cy = GalH * 0.5f, R = GalH * 0.46f;
        var gs = GalaxyGenerator.CurrentShape;

        // Dust, then the core, then the systems.
        for (int i = 0; i < 1400; i++)
        {
            Vector2 p = SketchPoint(gs, rng, 0.25f);
            Glow(cx + p.x * R * 1.55f, cy + p.y * R * 0.95f, 1.2f, new Color(0.45f, 0.55f, 0.85f), 0.10f);
        }
        Glow(cx, cy, 18f, new Color(1f, 0.85f, 0.6f), 0.55f);
        Glow(cx, cy, 6f, Color.white, 0.9f);

        var home = SpeciesDatabase.Get(selectedSpecies).color;
        var placed = new System.Collections.Generic.List<Vector2>(count);
        for (int i = 0; i < count; i++)
        {
            Vector2 best = Vector2.zero;
            for (int attempt = 0; attempt < 60; attempt++)
            {
                var p = SketchPoint(gs, rng, 0f);
                var q = new Vector2(cx + p.x * R * 1.55f, cy + p.y * R * 0.95f);
                best = q;
                bool ok = true;
                foreach (var o in placed) if ((o - q).sqrMagnitude < 18f * 18f) { ok = false; break; }
                if (ok) break;
            }
            placed.Add(best);
            bool isHome = i == 0;
            Glow(best.x, best.y, isHome ? 7f : 4.5f, isHome ? home : new Color(0.85f, 0.92f, 1f), 0.95f);
            if (isHome) Ring(best.x, best.y, 9f, home);
        }
        galaxyTex.SetPixels32(galaxyPx);
        galaxyTex.Apply(false);

        if (galaxyCaption != null)
            galaxyCaption.text = $"{count} star system{(count == 1 ? "" : "s")}  ·  {GalaxyGenerator.ShapeName(gs)}  ·  " +
                                 "<color=#" + ColorUtility.ToHtmlStringRGB(home) + ">your home</color>";
    }

    /// A point in the unit disc (x, y in -1..1) distributed like the chosen shape. `jitter` widens it.
    static Vector2 SketchPoint(GalaxyGenerator.Shape shape, System.Random rng, float jitter)
    {
        float U() => (float)rng.NextDouble();
        float G() => Mathf.Sqrt(-2f * Mathf.Log(Mathf.Max(1e-6f, U()))) * Mathf.Cos(2f * Mathf.PI * U());
        float th, r;
        switch (shape)
        {
            case GalaxyGenerator.Shape.Spiral:
            {
                int arm = rng.Next(3);
                r = Mathf.Lerp(0.18f, 1f, Mathf.Sqrt(U()));
                th = arm * (2f * Mathf.PI / 3f) + 2.4f * Mathf.Log(r / 0.18f) + G() * (0.16f + jitter);
                break;
            }
            case GalaxyGenerator.Shape.Elliptical:
                th = U() * 2f * Mathf.PI;
                r = Mathf.Min(1f, 0.15f + Mathf.Abs(G()) * 0.42f);
                return new Vector2(Mathf.Cos(th) * r * 1.0f, Mathf.Sin(th) * r * 0.62f);
            case GalaxyGenerator.Shape.Ring:
                th = U() * 2f * Mathf.PI;
                r = Mathf.Clamp(0.82f + G() * (0.06f + jitter * 0.2f), 0.5f, 1f);
                break;
            default:   // Disc
                th = U() * 2f * Mathf.PI;
                r = Mathf.Lerp(0.2f, 1f, Mathf.Sqrt(U()));
                break;
        }
        return new Vector2(Mathf.Cos(th) * r, Mathf.Sin(th) * r);
    }

    /// Additive soft dot of `radius` pixels.
    void Glow(float x, float y, float radius, Color c, float strength)
    {
        int r = Mathf.CeilToInt(radius * 1.6f);
        int x0 = Mathf.RoundToInt(x), y0 = Mathf.RoundToInt(y);
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                int px = x0 + dx, py = y0 + dy;
                if ((uint)px >= GalW || (uint)py >= GalH) continue;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / Mathf.Max(0.5f, radius);
                float a = Mathf.Clamp01(1f - d * 0.65f);
                a = a * a * strength;
                if (a <= 0.003f) continue;
                int i = py * GalW + px;
                var o = galaxyPx[i];
                galaxyPx[i] = new Color32((byte)Mathf.Min(255f, o.r + c.r * a * 255f),
                                          (byte)Mathf.Min(255f, o.g + c.g * a * 255f),
                                          (byte)Mathf.Min(255f, o.b + c.b * a * 255f), 255);
            }
    }

    void Ring(float x, float y, float radius, Color c)
    {
        for (int k = 0; k < 64; k++)
        {
            float a = k * Mathf.PI * 2f / 64f;
            int px = Mathf.RoundToInt(x + Mathf.Cos(a) * radius), py = Mathf.RoundToInt(y + Mathf.Sin(a) * radius);
            if ((uint)px >= GalW || (uint)py >= GalH) continue;
            galaxyPx[py * GalW + px] = new Color32((byte)(c.r * 255f), (byte)(c.g * 255f), (byte)(c.b * 255f), 255);
        }
    }

    // GALAXY ROOM (2026-12-19 rival audit). Every rival needs a system of its own beside yours: asking for more
    // empires grows the galaxy to the recommended size, and shrinking the galaxy lowers the empire count to
    // what it can home (AIDifficulty.MaxEmpiresFor). `syncing` stops the one the other moved from moving it back.
    bool syncing;

    void OnEmpiresChanged(int empires)
    {
        selectedEmpires = empires;
        if (!syncing && systemsS != null)
        {
            int want = Mathf.Min(12, AIDifficulty.RecommendedSystems(empires));
            if (systemsS.value < want) { syncing = true; systemsS.value = want; syncing = false; }
        }
        UpdateSummary();
    }

    void OnSystemsChanged()
    {
        if (!syncing && empiresS != null && systemsS != null)
        {
            int cur = selectedEmpires < 0 ? AIDifficulty.MaxEmpires : selectedEmpires;
            int cap = AIDifficulty.MaxEmpiresFor(Mathf.RoundToInt(systemsS.value));
            if (cur > cap) { syncing = true; empiresS.value = cap; syncing = false; }
        }
        UpdateSummary();
    }

    /// The room note under the rival sliders: how many systems these rivals want, and what a tight galaxy means.
    string RoomNote(int empires)
    {
        int systems = systemsS != null ? Mathf.RoundToInt(systemsS.value) : 0;
        int rec = AIDifficulty.RecommendedSystems(empires);
        int min = AIDifficulty.MinSystems(empires);
        if (systems < min)   // GameManager raises the count to this floor
            return $"\n<color=#E0A060>A rival needs a system of its own: the galaxy will have {min} systems.</color>";
        if (systems < rec)
            return $"\n<color=#E0A060>Tight galaxy: {empires} rival{(empires == 1 ? "" : "s")} get a home system each, " +
                   $"but little room to expand ({rec}+ systems recommended).</color>";
        return $"\nEvery rival gets a home system of its own ({empires} rival{(empires == 1 ? "" : "s")}: {rec}+ systems).";
    }

    void UpdateSummary()
    {
        var s = SpeciesDatabase.Get(selectedSpecies);
        int empires = selectedEmpires < 0 ? AIDifficulty.MaxEmpires : selectedEmpires;
        string result = AIDifficulty.ResultingName(selectedEconomy, selectedAggression);
        summary.text = $"<b>{s.name}</b>  ·  <b>{GameConfig.StartLevels[selectedStart]:0}%</b> start  ·  " +
                       $"{empires} rival{(empires == 1 ? "" : "s")}, {result}  ·  " +
                       $"{Mathf.RoundToInt(systemsS.value)} systems, {GalaxyGenerator.ShapeName(GalaxyGenerator.CurrentShape)}  ·  " +
                       $"{EmpireStart.WeaponName(EmpireStart.Weapon)}  ·  {EmpireStart.FtlName(EmpireStart.Ftl)}";
        if (shapeLabel != null) shapeLabel.text = "Shape: " + GalaxyGenerator.ShapeName(GalaxyGenerator.CurrentShape);
        if (startNote != null)
        {
            // Matches GameConfig (StartLevelDifficulty, SecondOptionChance / SecondOptionRating) and HabitabilityYield.
            float hab = GameConfig.StartLevels[selectedStart];
            startNote.text = $"<b>{GameConfig.StartLevelDifficulty[selectedStart]}.</b> Home world output " +
                             $"x{HabitabilityYield.ForRating(hab):0.00}. Sometimes a second, poorer world in reach " +
                             "(another planet, or a large gas-giant moon).";
        }
        if (rivalResult != null)
            rivalResult.text = $"<color=#9FB4C8>Resulting difficulty:</color> <b>{result}</b>";
        if (rivalNote != null) rivalNote.text = AIDifficulty.Describe(selectedEconomy, selectedAggression) + RoomNote(empires);
        RefreshSelection();
        RefreshSpeciesCard();
        RefreshGalaxySketch();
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

    static void Flexible(GameObject go, float minWidth = 200f)
    {
        var le = UIFactory.Ensure<LayoutElement>(go);
        le.minWidth = minWidth; le.flexibleWidth = 1f;
    }

    public void Toggle() { if (root.activeSelf) root.SetActive(false); else Open(); }

    void StartGame()
    {
        SpeciesManager.Select(selectedSpecies);
        // 2026-12-18b difficulty: the start's habitability and the rivals' sliders + count.
        GameConfig.StartHabitability = GameConfig.StartLevels[selectedStart];
        AIDifficulty.Set(selectedEconomy, selectedAggression,
                         selectedEmpires < 0 ? AIDifficulty.MaxEmpires : selectedEmpires);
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

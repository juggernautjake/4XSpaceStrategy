using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// LOADOUT AND CUSTOMISATION SCREEN (2026-12-18, G6 direct control)
//
// Jacob: "we need different kinds of units that are good at different kinds of things and have
// different weapons. we need to be able to customize our character and have a loadout and stuff that we
// can customize."
//
// Before you deploy (and whenever you are dead, or from the pause menu) you pick a CLASS and edit its
// loadout: species / body plan, armour kit, primary / secondary / visor colours, helmet, shoulder emblem,
// primary weapon and its four attachments (optic, barrel, magazine, underbarrel), sidearm, two gadgets,
// grenade type, the four ordnance (call-in) slots and the vehicle the vehicle drop brings. Every choice
// is limited to what the class may carry (GcClasses.Validate). A live 3D preview (the real soldier model
// with the real gun, helmet and emblem, turning slowly) renders to a texture on the right; the weapon's
// stats sit under it. Save writes ground-loadouts.json in Application.persistentDataPath (one loadout per
// class); Deploy saves and spawns with it.
// ============================================================================================
public class GcLoadoutScreen : MonoBehaviour
{
    public static GcLoadoutScreen Instance { get; private set; }
    public static bool Open => Instance != null;

    GcLoadout l;
    Action<GcLoadout> onDeploy;
    Action onCancel;
    Canvas canvas;
    RectTransform panel;
    TMP_Text title, classInfo, statsTxt;
    readonly System.Collections.Generic.List<(TMP_Text value, Func<string> get)> rows = new System.Collections.Generic.List<(TMP_Text, Func<string>)>();
    readonly System.Collections.Generic.List<(Image img, SoldierClass c)> classButtons = new System.Collections.Generic.List<(Image, SoldierClass)>();
    // preview
    Camera pcam;
    RenderTexture rt;
    Transform stage;
    Light plight;
    Combatant preview;
    float spin = 200f;
    bool dirty = true;
    static readonly Vector3 StagePos = new Vector3(0f, 52000f, 0f);

    static readonly Color[] Palette =
    {
        new Color(0.25f, 0.45f, 0.9f), new Color(0.85f, 0.85f, 0.8f), new Color(0.2f, 0.22f, 0.24f), new Color(0.45f, 0.5f, 0.3f),
        new Color(0.7f, 0.6f, 0.4f), new Color(0.75f, 0.2f, 0.15f), new Color(0.95f, 0.6f, 0.15f), new Color(1f, 0.85f, 0.25f),
        new Color(0.2f, 0.7f, 0.55f), new Color(0.35f, 0.85f, 1f), new Color(0.55f, 0.3f, 0.8f), new Color(0.9f, 0.4f, 0.7f),
    };
    static readonly string[] PaletteNames = { "Cobalt", "Bone", "Gunmetal", "Olive", "Sand", "Crimson", "Ember", "Gold", "Jade", "Ice", "Violet", "Rose" };

    public static GcLoadoutScreen Show(GcLoadout start, Action<GcLoadout> deploy, Action cancel = null)
    {
        if (Instance != null) Destroy(Instance.gameObject);
        var c = UIFactory.CreateCanvas("GroundLoadout", 80);
        var s = c.gameObject.AddComponent<GcLoadoutScreen>();
        Instance = s;
        s.canvas = c;
        s.l = GcClasses.Validate((start ?? GcLoadoutStore.For(GcLoadoutStore.LastClass, 0)).Copy());
        s.onDeploy = deploy; s.onCancel = cancel;
        s.Build();
        s.BuildPreview();
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        return s;
    }

    public static void Close()
    {
        if (Instance != null) Destroy(Instance.gameObject);
        Instance = null;
    }

    public GcLoadout Current => l;

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        preview?.DestroyView();
        if (stage != null) Destroy(stage.gameObject);
        if (rt != null) { rt.Release(); Destroy(rt); }
    }

    // ---- UI ---------------------------------------------------------------------------------

    static readonly Color Ink = new Color(0.92f, 0.95f, 1f), Dim = new Color(0.65f, 0.72f, 0.82f);

    static RectTransform Place(RectTransform r, Vector2 pos, Vector2 size)
    {
        r.anchorMin = r.anchorMax = new Vector2(0f, 1f); r.pivot = new Vector2(0f, 1f);
        r.anchoredPosition = pos; r.sizeDelta = size;
        return r;
    }

    TMP_Text T(string s, Vector2 pos, Vector2 size, int fs, Color col, TextAlignmentOptions al = TextAlignmentOptions.Left)
    {
        var t = UIFactory.Text(panel, s, fs, col, al);
        Place(t.rectTransform, pos, size);
        return t;
    }

    Button B(string label, Vector2 pos, Vector2 size, Action a)
    {
        var b = UIFactory.Button(panel, label, a, size.y);
        Place((RectTransform)b.transform, pos, size);
        var le = b.GetComponent<LayoutElement>(); if (le != null) le.ignoreLayout = true;
        return b;
    }

    void Row(string label, int col, int line, Func<string> get, Action<int> step)
    {
        float x = 24f + col * 400f, y = -150f - line * 34f;
        T(label, new Vector2(x, y), new Vector2(120f, 30f), 15, Dim, TextAlignmentOptions.MidlineLeft);
        B("<", new Vector2(x + 120f, y), new Vector2(30f, 28f), () => { step(-1); Changed(); });
        var v = T("", new Vector2(x + 154f, y), new Vector2(190f, 30f), 15, Ink, TextAlignmentOptions.Center);
        B(">", new Vector2(x + 346f, y), new Vector2(30f, 28f), () => { step(1); Changed(); });
        rows.Add((v, get));
    }

    static T Cycle<T>(T[] arr, T cur, int d)
    {
        if (arr == null || arr.Length == 0) return cur;
        int i = Array.IndexOf(arr, cur);
        if (i < 0) i = 0; else i = (i + d + arr.Length) % arr.Length;
        return arr[i];
    }

    static int ColourIndex(Color c)
    {
        int best = 0; float bd = float.MaxValue;
        for (int i = 0; i < Palette.Length; i++) { float d = Vector4.SqrMagnitude((Vector4)(Palette[i] - c)); if (d < bd) { bd = d; best = i; } }
        return best;
    }

    void Build()
    {
        var bg = UIFactory.Panel(canvas.transform, "Dim", new Color(0f, 0f, 0f, 0.6f));
        UIFactory.Stretch(bg.rectTransform);
        var p = UIFactory.Panel(canvas.transform, "Loadout", new Color(0.03f, 0.05f, 0.09f, 0.95f));
        panel = p.rectTransform;
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f); panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(1320f, 860f);
        title = T("<b>LOADOUT</b>", new Vector2(24f, -16f), new Vector2(800f, 36f), 28, Ink);

        // Class buttons.
        var classes = GcClasses.AllClasses;
        for (int i = 0; i < classes.Length; i++)
        {
            var c = classes[i];
            var b = B(GcClasses.Get(c).name, new Vector2(24f + i * 112f, -60f), new Vector2(106f, 34f), () => SetClass(c));
            classButtons.Add((b.GetComponent<Image>(), c));
        }
        classInfo = T("", new Vector2(24f, -100f), new Vector2(800f, 44f), 14, Dim);
        classInfo.enableWordWrapping = true;

        var species = SpeciesDatabase.All;
        int nSpecies = Mathf.Max(1, species.Count);
        string SpName() => GcClasses.Species(l.species).name;
        var kits = (InfantryKit[])Enum.GetValues(typeof(InfantryKit));

        // Column 0: the soldier.
        int r = 0;
        Row("Species", 0, r++, () => SpName(), d => l.species = (l.species + d + nSpecies) % nSpecies);
        Row("Armour kit", 0, r++, () => l.kit.ToString(), d => l.kit = Cycle(kits, l.kit, d));
        Row("Primary colour", 0, r++, () => PaletteNames[ColourIndex(l.primary)], d => l.primary = Palette[(ColourIndex(l.primary) + d + Palette.Length) % Palette.Length]);
        Row("Trim colour", 0, r++, () => PaletteNames[ColourIndex(l.secondary)], d => l.secondary = Palette[(ColourIndex(l.secondary) + d + Palette.Length) % Palette.Length]);
        Row("Visor colour", 0, r++, () => PaletteNames[ColourIndex(l.visor)], d => l.visor = Palette[(ColourIndex(l.visor) + d + Palette.Length) % Palette.Length]);
        Row("Helmet", 0, r++, () => GcClasses.Helmets[l.helmet], d => l.helmet = (l.helmet + d + GcClasses.Helmets.Length) % GcClasses.Helmets.Length);
        Row("Emblem", 0, r++, () => GcClasses.Emblems[l.emblem], d => l.emblem = (l.emblem + d + GcClasses.Emblems.Length) % GcClasses.Emblems.Length);
        Row("Grenade", 0, r++, () => GcWeapons.Get(l.grenade).name, d => l.grenade = Cycle(GcClasses.Grenades, l.grenade, d));
        Row("Gadget 1 (3)", 0, r++, () => l.gadget1.ToString(), d => l.gadget1 = Cycle(GadgetsFor(), l.gadget1, d));
        Row("Gadget 2 (4)", 0, r++, () => l.gadget2.ToString(), d => l.gadget2 = Cycle(GadgetsFor(), l.gadget2, d));
        Row("Vehicle drop", 0, r++, () => l.vehicleKind, d => l.vehicleKind = Cycle(GcCallIns.VehicleKinds, l.vehicleKind, d));

        // Column 1: weapons and ordnance.
        r = 0;
        Row("Primary", 1, r++, () => GcWeapons.Get(l.primaryWeapon).name, d => l.primaryWeapon = Cycle(GcClasses.Get(l.cls).primaries, l.primaryWeapon, d));
        Row("  Optic", 1, r++, () => Attachable() ? l.primaryAtt.optic.ToString() : "—", d => { if (Attachable()) l.primaryAtt.optic = Cycle((OpticKind[])Enum.GetValues(typeof(OpticKind)), l.primaryAtt.optic, d); });
        Row("  Barrel", 1, r++, () => Attachable() ? l.primaryAtt.muzzle.ToString() : "—", d => { if (Attachable()) l.primaryAtt.muzzle = Cycle((MuzzleKind[])Enum.GetValues(typeof(MuzzleKind)), l.primaryAtt.muzzle, d); });
        Row("  Magazine", 1, r++, () => Attachable() ? l.primaryAtt.mag.ToString() : "—", d => { if (Attachable()) l.primaryAtt.mag = Cycle((MagKind[])Enum.GetValues(typeof(MagKind)), l.primaryAtt.mag, d); });
        Row("  Underbarrel", 1, r++, () => Attachable() ? l.primaryAtt.under.ToString() : "—", d => { if (Attachable()) l.primaryAtt.under = Cycle((UnderKind[])Enum.GetValues(typeof(UnderKind)), l.primaryAtt.under, d); });
        Row("Secondary", 1, r++, () => GcWeapons.Get(l.secondaryWeapon).name, d => l.secondaryWeapon = Cycle(GcClasses.Get(l.cls).secondaries, l.secondaryWeapon, d));
        for (int i = 0; i < 4; i++)
        {
            int k = i;
            Row($"Ordnance {k + 1}", 1, r++, () => GcCallIns.Def(l.ordnance[k]).name + "  " + GcCallIns.ComboArrows(GcCallIns.Def(l.ordnance[k]).combo), d => l.ordnance[k] = Cycle(GcCallIns.AllKinds, l.ordnance[k], d));
        }

        statsTxt = T("", new Vector2(24f, -560f), new Vector2(780f, 200f), 14, Dim);
        statsTxt.enableWordWrapping = true;

        // Buttons.
        B("Deploy", new Vector2(1080f, -790f), new Vector2(216f, 48f), Deploy);
        B("Save", new Vector2(850f, -790f), new Vector2(110f, 48f), () => { GcLoadoutStore.Put(l); title.text = "<b>LOADOUT</b>  <size=16><color=#7f7>saved</color></size>"; });
        B("Reset class", new Vector2(966f, -790f), new Vector2(110f, 48f), () => { l = GcClasses.Default(l.cls, l.species); Changed(); });
        if (onCancel != null) B("Back", new Vector2(24f, -790f), new Vector2(140f, 48f), () => { var c = onCancel; Close(); c(); });
        Changed();
    }

    GadgetKind[] GadgetsFor()
    {
        var g = GcClasses.Get(l.cls).gadgets;
        var arr = new GadgetKind[g.Length + 1];
        arr[0] = GadgetKind.None;
        Array.Copy(g, 0, arr, 1, g.Length);
        return arr;
    }

    bool Attachable() => GcWeapons.Get(l.primaryWeapon).attachable;

    public void SetClass(SoldierClass c)
    {
        if (c == l.cls) return;
        // Keep the cosmetics, load the class's saved (or default) kit.
        var keep = l;
        l = GcLoadoutStore.For(c, keep.species);
        l.species = keep.species; l.primary = keep.primary; l.secondary = keep.secondary; l.visor = keep.visor; l.helmet = keep.helmet; l.emblem = keep.emblem;
        Changed();
    }

    void Changed()
    {
        l = GcClasses.Validate(l);
        foreach (var (value, get) in rows) value.text = get();
        var cd = GcClasses.Get(l.cls);
        var sp = GcClasses.Species(l.species);
        classInfo.text = $"<b>{cd.name}</b> — {cd.blurb}\n<color=#9cf>{sp.name}:</color> {sp.text}";
        foreach (var (img, c) in classButtons) if (img != null) img.color = c == l.cls ? new Color(0.25f, 0.45f, 0.85f) : new Color(0.16f, 0.2f, 0.27f);
        var w = GcWeapons.Get(l.primaryWeapon).With(l.primaryAtt);
        var s2 = GcWeapons.Get(l.secondaryWeapon);
        statsTxt.text =
            $"<b>{w.name}</b> — {w.blurb}\n" +
            $"damage {(w.pellets > 1 ? $"{w.pellets}×{w.damage:0}" : $"{w.damage:0}")}{(w.mode == GcFireMode.Beam ? "/s" : "")} · {w.rpm:0} rpm · {w.mode} · " +
            (w.UsesHeat ? $"heat {w.heatPerShot:0.##}" : $"mag {w.mag} + {w.reserve} · reload {w.reloadTactical:0.0}/{w.reloadEmpty:0.0}s") +
            $" · spread {w.hipSpread:0.0}°/{w.adsSpread:0.00}° · recoil {w.recoilUp:0.0} · range {w.range:0} m · {(w.speed > 0 ? $"{w.speed:0} m/s" : "hitscan")}\n" +
            $"<b>{s2.name}</b> — {s2.blurb}\n" +
            $"Gadgets: {GcClasses.Describe(l.gadget1)} / {GcClasses.Describe(l.gadget2)}\n" +
            $"Kit {l.kit}: health ×{cd.hpMult:0.##} · speed ×{cd.speedMult:0.##} · grenades {cd.grenades} · medkits {cd.medkits} · revive {cd.reviveTime:0.#}s";
        dirty = true;
    }

    void Deploy()
    {
        GcLoadoutStore.Put(l);
        var d = onDeploy;
        var copy = l.Copy();
        Close();
        d?.Invoke(copy);
    }

    // ---- preview ----------------------------------------------------------------------------

    void BuildPreview()
    {
        rt = new RenderTexture(480, 640, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4, name = "LoadoutPreview" };
        var go = new GameObject("LoadoutStage");
        stage = go.transform;
        stage.position = StagePos;
        var cgo = new GameObject("PreviewCam");
        cgo.transform.SetParent(stage, false);
        pcam = cgo.AddComponent<Camera>();
        pcam.targetTexture = rt;
        pcam.clearFlags = CameraClearFlags.SolidColor;
        pcam.backgroundColor = new Color(0.07f, 0.09f, 0.13f, 1f);
        pcam.fieldOfView = 30f;
        pcam.nearClipPlane = 0.1f; pcam.farClipPlane = 50f;
        cgo.transform.localPosition = new Vector3(0f, 1.25f, 5.6f);
        cgo.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, -0.08f, -1f));
        var lgo = new GameObject("PreviewLight");
        lgo.transform.SetParent(stage, false);
        lgo.transform.localPosition = new Vector3(1.8f, 3f, 3.5f);
        plight = lgo.AddComponent<Light>();
        plight.type = LightType.Point; plight.range = 12f; plight.intensity = 6f; plight.color = new Color(1f, 0.96f, 0.9f);
        // A floor disc.
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        var col = floor.GetComponent<Collider>(); if (col != null) Destroy(col);
        floor.transform.SetParent(stage, false);
        floor.transform.localScale = new Vector3(2.4f, 0.02f, 2.4f);
        floor.transform.localPosition = new Vector3(0f, -0.02f, 0f);
        floor.GetComponent<Renderer>().sharedMaterial = GroundUnitModels.Material;
        GroundUnitModels.SetTint(floor.GetComponent<Renderer>(), new Color(0.2f, 0.23f, 0.28f));

        var img = new GameObject("Preview", typeof(RectTransform)).AddComponent<RawImage>();
        img.transform.SetParent(panel, false);
        img.texture = rt;
        img.raycastTarget = false;
        Place(img.rectTransform, new Vector2(830f, -60f), new Vector2(468f, 624f));
        var hint = T("Your soldier", new Vector2(830f, -690f), new Vector2(468f, 24f), 14, Dim, TextAlignmentOptions.Center);
    }

    void Update()
    {
        if (dirty)
        {
            dirty = false;
            preview?.DestroyView();
            preview = new Combatant { name = "Preview", team = 0, isPlayer = true, loadout = l.Copy(), pos = StagePos, yaw = spin };
            preview.cls = GcClasses.Get(l.cls);
            preview.trait = GcClasses.Species(l.species);
            try
            {
                preview.ApplyKit();
                preview.Equip();
                preview.BuildView(stage, GcWorld.Blue);
            }
            catch (Exception e) { Debug.LogException(e); }
        }
        if (preview != null && preview.go != null)
        {
            spin += Time.unscaledDeltaTime * 22f;
            preview.yaw = spin;
            preview.aimDir = preview.Forward;
            preview.UpdateView(Time.unscaledDeltaTime, Time.unscaledTime, true, float.NaN);
        }
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Deploy();
    }
}

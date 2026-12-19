using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// GROUND COMBAT HUD (2026-12-18, G6 direct control; ground-warfare-design.md §6 bars)
//
// Jacob: "Should feel like helldivers or halo or call of duty or battle field or battlefront." The HUD is
// what tells you the gun landed: our own clean, square, faction-tinted look in the project's uGUI
// (UIFactory canvas + TMP), no copied art.
//
//   top centre     the design's bars: BLUE strength (left) and RED strength (right) with the break-point
//                  tick at 30%, the green SUPPLY bar under each, and the capture points between them
//                  (letter, owner colour, ring progress, "!" when contested).
//   below          compass strip (N/E/S/W + bearings, objective letters, your squad ping).
//   centre         crosshair: four ticks pushed out by spread/bloom; a dot when aiming; hit marker
//                  (white, red-orange on a headshot, a bigger X on a kill); damage direction arcs that
//                  point where the hurt came from; lock-on box for rockets; scope overlay when scoped.
//   bottom left    health (and shield) bars, stance, squad status (each member: name, health, state).
//   bottom right   weapon name, MAG / RESERVE (or heat bar), fire mode, slots 1/2, grenades, gadgets
//                  3/4 with charges, medkits, underbarrel rounds.
//   top right      minimap (the field's heights, water, structures; friends, spotted enemies, points).
//   top left       kill feed. centre-low: messages, interaction prompt with progress.
//   call-in panel  while Left Ctrl is held: the loadout's four call-ins with their arrow codes (keyed
//                  arrows light up), cooldowns and supply cost.
//   screens        downed (bleed-out timer, "hold Space to give up"), dead (respawn: choose class /
//                  loadout), pause (Esc), and the result banner.
// Text is only rewritten when it changes (no per-frame string garbage for the steady parts).
// ============================================================================================
[DefaultExecutionOrder(10200)]
public class GcHud : MonoBehaviour
{
    public static GcHud I { get; private set; }
    GcWorld w;
    GcPlayer p;
    Canvas canvas;
    RectTransform root;

    // crosshair
    RectTransform[] ticks = new RectTransform[4];
    Image dot;
    RectTransform hitMarker; Image[] hitBars = new Image[4]; float hitT; bool hitHead, hitKill;
    RectTransform lockBox; Image lockImg;
    Image[] dmgArcs = new Image[6]; RectTransform[] dmgRT = new RectTransform[6]; float[] dmgT = new float[6]; Vector3[] dmgFrom = new Vector3[6]; int dmgNext;
    GameObject scope; Image vignette;

    // bars
    Image blueFill, redFill, blueSup, redSup;
    TMP_Text blueTxt, redTxt;
    readonly System.Collections.Generic.List<(Image bg, Image fill, TMP_Text t)> pointUI = new System.Collections.Generic.List<(Image, Image, TMP_Text)>();
    // compass
    RectTransform compass; TMP_Text[] compassMarks = new TMP_Text[8]; TMP_Text[] compassPts = new TMP_Text[6]; TMP_Text compassPing; TMP_Text heading;
    // player
    Image hpFill, shFill, hpGhost; TMP_Text hpTxt, stanceTxt;
    TMP_Text weaponTxt, ammoTxt, reserveTxt, modeTxt, slotsTxt, gearTxt;
    Image heatFill, heatBg;
    TMP_Text squadTxt;
    // minimap
    RawImage mapImg; Texture2D mapTex; RectTransform mapRT;
    readonly System.Collections.Generic.List<Image> blips = new System.Collections.Generic.List<Image>();
    // misc
    TMP_Text feedTxt, msgTxt, promptTxt, centreTxt, callTxt, resultTxt, orbitTxt;
    Image promptBar; RectTransform promptBarRT;
    GameObject callPanel, downPanel, deadPanel, pausePanel;
    TMP_Text downTxt, deadTxt;
    float msgT;
    int feedVer = -1;
    string lastAmmo, lastRes, lastWeapon, lastSlots, lastGear, lastSquad, lastHp, lastCall;
    float squadT;

    public static GcHud Create(GcWorld world, GcPlayer player)
    {
        var c = UIFactory.CreateCanvas("GroundCombatHUD", 60);
        var h = c.gameObject.AddComponent<GcHud>();
        I = h;
        h.canvas = c; h.w = world; h.p = player;
        h.root = (RectTransform)c.transform;
        h.Build();
        world.OnPlayerHitConfirm += h.OnHit;
        world.OnPlayerHurt += h.OnHurt;
        world.OnMessage += h.OnMessage;
        return h;
    }

    void OnDestroy()
    {
        if (I == this) I = null;
        if (w != null) { w.OnPlayerHitConfirm -= OnHit; w.OnPlayerHurt -= OnHurt; w.OnMessage -= OnMessage; }
        if (mapTex != null) Destroy(mapTex);
    }

    // ---- building helpers ---------------------------------------------------------------------

    static readonly Color Ink = new Color(0.92f, 0.95f, 1f, 0.95f), Dim = new Color(0.7f, 0.76f, 0.85f, 0.8f), Back = new Color(0.02f, 0.03f, 0.05f, 0.55f);
    static readonly Color Supply = new Color(0.35f, 0.9f, 0.4f), Warn = new Color(1f, 0.55f, 0.2f);

    static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = anchor; rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size;
        return rt;
    }

    Image Box(Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, Color col, string name = "Box")
    {
        var img = UIFactory.Panel(parent, name, col);
        img.raycastTarget = false;
        Place(img.rectTransform, anchor, pivot, pos, size);
        return img;
    }

    TMP_Text Txt(Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, int fs, TextAlignmentOptions al, Color col, string s = "")
    {
        var t = UIFactory.Text(parent, s, fs, col, al);
        Place(t.rectTransform, anchor, pivot, pos, size);
        t.enableWordWrapping = false;
        t.overflowMode = TextOverflowModes.Overflow;
        return t;
    }

    Image Fill(Image bg, Color col)
    {
        var f = UIFactory.Panel(bg.transform, "Fill", col);
        f.raycastTarget = false;
        var rt = f.rectTransform;
        rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0f, 0.5f);
        rt.offsetMin = new Vector2(2f, 2f); rt.offsetMax = new Vector2(-2f, -2f);
        return f;
    }

    static void SetFill(Image f, float v)
    {
        var rt = f.rectTransform;
        rt.anchorMax = new Vector2(Mathf.Clamp01(v), 1f);
    }

    static void SetFillRight(Image f, float v)
    {
        var rt = f.rectTransform;
        rt.anchorMin = new Vector2(1f - Mathf.Clamp01(v), 0f);
    }

    static void SetText(TMP_Text t, ref string last, string s)
    {
        if (s == last) return;
        last = s; t.text = s;
    }

    void Build()
    {
        var c = new Vector2(0.5f, 0.5f);
        // Crosshair.
        for (int i = 0; i < 4; i++)
        {
            bool vert = i % 2 == 0;
            ticks[i] = Box(root, c, c, Vector2.zero, vert ? new Vector2(2.5f, 11f) : new Vector2(11f, 2.5f), Ink, "Tick").rectTransform;
        }
        dot = Box(root, c, c, Vector2.zero, new Vector2(3f, 3f), Ink, "Dot");
        hitMarker = (RectTransform)UIFactory.NewUI(root, "HitMarker").transform;
        Place(hitMarker, c, c, Vector2.zero, new Vector2(40f, 40f));
        for (int i = 0; i < 4; i++)
        {
            var b = Box(hitMarker, c, c, Vector2.zero, new Vector2(3f, 11f), Color.white, "Hit");
            b.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f + 90f * i);
            Vector2 dir = Quaternion.Euler(0f, 0f, 45f + 90f * i) * Vector2.up;
            b.rectTransform.anchoredPosition = dir * 11f;
            hitBars[i] = b;
        }
        hitMarker.gameObject.SetActive(false);
        lockImg = Box(root, c, c, Vector2.zero, new Vector2(70f, 70f), new Color(1f, 0.3f, 0.2f, 0.25f), "Lock");
        lockBox = lockImg.rectTransform;
        lockBox.gameObject.SetActive(false);
        for (int i = 0; i < dmgArcs.Length; i++)
        {
            var holder = UIFactory.NewUI(root, "DmgDir");
            var hrt = (RectTransform)holder.transform;
            Place(hrt, c, c, Vector2.zero, new Vector2(10f, 10f));
            var a = Box(hrt, c, new Vector2(0.5f, 0f), new Vector2(0f, 120f), new Vector2(90f, 10f), new Color(1f, 0.15f, 0.1f, 0.85f), "Arc");
            dmgArcs[i] = a; dmgRT[i] = hrt;
            holder.SetActive(false);
        }
        // Suppression / hurt vignette and scope.
        vignette = Box(root, c, c, Vector2.zero, Vector2.zero, new Color(0.5f, 0f, 0f, 0f), "Vignette");
        UIFactory.Stretch(vignette.rectTransform);
        scope = UIFactory.NewUI(root, "Scope");
        var srt = (RectTransform)scope.transform;
        UIFactory.Stretch(srt);
        // A black frame round a square window, plus a fine cross.
        Box(srt, c, new Vector2(1f, 0.5f), new Vector2(-420f, 0f), new Vector2(2000f, 3000f), Color.black);
        Box(srt, c, new Vector2(0f, 0.5f), new Vector2(420f, 0f), new Vector2(2000f, 3000f), Color.black);
        Box(srt, c, new Vector2(0.5f, 0f), new Vector2(0f, 420f), new Vector2(900f, 2000f), Color.black);
        Box(srt, c, new Vector2(0.5f, 1f), new Vector2(0f, -420f), new Vector2(900f, 2000f), Color.black);
        Box(srt, c, c, Vector2.zero, new Vector2(840f, 1.5f), new Color(0f, 0f, 0f, 0.9f));
        Box(srt, c, c, Vector2.zero, new Vector2(1.5f, 840f), new Color(0f, 0f, 0f, 0.9f));
        Box(srt, c, c, new Vector2(0f, -60f), new Vector2(3f, 3f), new Color(1f, 0.2f, 0.1f, 0.9f));
        Box(srt, c, c, new Vector2(0f, -110f), new Vector2(3f, 3f), new Color(1f, 0.2f, 0.1f, 0.6f));
        scope.SetActive(false);

        // Top bars.
        var top = new Vector2(0.5f, 1f);
        var bb = Box(root, top, new Vector2(1f, 1f), new Vector2(-70f, -14f), new Vector2(340f, 18f), Back, "BlueBar");
        blueFill = Fill(bb, GcWorld.Blue);
        blueFill.rectTransform.pivot = new Vector2(1f, 0.5f);
        Box(bb.transform, new Vector2(1f - GcWorld.BreakPoint / 100f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(2f, 18f), Ink, "Break");
        var bs = Box(root, top, new Vector2(1f, 1f), new Vector2(-70f, -34f), new Vector2(340f, 8f), Back, "BlueSup");
        blueSup = Fill(bs, Supply);
        var rb = Box(root, top, new Vector2(0f, 1f), new Vector2(70f, -14f), new Vector2(340f, 18f), Back, "RedBar");
        redFill = Fill(rb, GcWorld.Red);
        Box(rb.transform, new Vector2(GcWorld.BreakPoint / 100f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(2f, 18f), Ink, "Break");
        var rs = Box(root, top, new Vector2(0f, 1f), new Vector2(70f, -34f), new Vector2(340f, 8f), Back, "RedSup");
        redSup = Fill(rs, Supply);
        blueTxt = Txt(root, top, new Vector2(1f, 1f), new Vector2(-418f, -12f), new Vector2(120f, 22f), 18, TextAlignmentOptions.Right, GcWorld.Blue, "BLUE");
        redTxt = Txt(root, top, new Vector2(0f, 1f), new Vector2(418f, -12f), new Vector2(120f, 22f), 18, TextAlignmentOptions.Left, GcWorld.Red, "RED");
        orbitTxt = Txt(root, top, new Vector2(0.5f, 1f), new Vector2(0f, -100f), new Vector2(500f, 20f), 14, TextAlignmentOptions.Center, Dim);

        // Compass.
        var cb = Box(root, top, new Vector2(0.5f, 1f), new Vector2(0f, -48f), new Vector2(560f, 26f), Back, "Compass");
        compass = cb.rectTransform;
        string[] names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        for (int i = 0; i < 8; i++) compassMarks[i] = Txt(compass, new Vector2(0.5f, 0.5f), c, Vector2.zero, new Vector2(40f, 24f), i % 2 == 0 ? 18 : 13, TextAlignmentOptions.Center, i % 2 == 0 ? Ink : Dim, names[i]);
        for (int i = 0; i < compassPts.Length; i++) compassPts[i] = Txt(compass, new Vector2(0.5f, 0.5f), c, new Vector2(0f, -22f), new Vector2(30f, 20f), 15, TextAlignmentOptions.Center, Ink, "");
        compassPing = Txt(compass, new Vector2(0.5f, 0.5f), c, new Vector2(0f, -22f), new Vector2(30f, 20f), 16, TextAlignmentOptions.Center, new Color(1f, 0.85f, 0.2f), "◆");
        heading = Txt(compass, new Vector2(0.5f, 1f), new Vector2(0.5f, 0f), new Vector2(0f, 0f), new Vector2(60f, 16f), 12, TextAlignmentOptions.Center, Dim, "");
        Box(compass, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(2f, 8f), Ink, "Centre");

        // Player panel, bottom left.
        var bl = new Vector2(0f, 0f);
        Box(root, bl, bl, new Vector2(24f, 24f), new Vector2(360f, 70f), Back, "PlayerPanel");
        var hbg = Box(root, bl, bl, new Vector2(34f, 58f), new Vector2(300f, 18f), new Color(0f, 0f, 0f, 0.6f), "HP");
        hpGhost = Fill(hbg, new Color(1f, 0.85f, 0.6f, 0.6f));
        hpFill = Fill(hbg, new Color(0.9f, 0.95f, 1f));
        var sbg = Box(root, bl, bl, new Vector2(34f, 44f), new Vector2(300f, 9f), new Color(0f, 0f, 0f, 0.6f), "Shield");
        shFill = Fill(sbg, new Color(0.4f, 0.85f, 1f));
        hpTxt = Txt(root, bl, bl, new Vector2(34f, 22f), new Vector2(300f, 20f), 15, TextAlignmentOptions.Left, Ink);
        stanceTxt = Txt(root, bl, bl, new Vector2(340f, 58f), new Vector2(40f, 20f), 14, TextAlignmentOptions.Center, Dim);
        squadTxt = Txt(root, bl, bl, new Vector2(28f, 104f), new Vector2(380f, 140f), 14, TextAlignmentOptions.BottomLeft, Ink);
        squadTxt.enableWordWrapping = true;

        // Weapon panel, bottom right.
        var br = new Vector2(1f, 0f);
        Box(root, br, br, new Vector2(-24f, 24f), new Vector2(380f, 120f), Back, "WeaponPanel");
        weaponTxt = Txt(root, br, br, new Vector2(-36f, 112f), new Vector2(360f, 24f), 18, TextAlignmentOptions.Right, Ink);
        ammoTxt = Txt(root, br, br, new Vector2(-120f, 56f), new Vector2(200f, 56f), 48, TextAlignmentOptions.Right, Ink);
        reserveTxt = Txt(root, br, br, new Vector2(-36f, 62f), new Vector2(84f, 30f), 22, TextAlignmentOptions.Left, Dim);
        modeTxt = Txt(root, br, br, new Vector2(-36f, 90f), new Vector2(84f, 20f), 13, TextAlignmentOptions.Left, Dim);
        heatBg = Box(root, br, br, new Vector2(-36f, 60f), new Vector2(300f, 14f), new Color(0f, 0f, 0f, 0.6f), "Heat");
        heatFill = Fill(heatBg, Warn);
        slotsTxt = Txt(root, br, br, new Vector2(-36f, 32f), new Vector2(360f, 22f), 14, TextAlignmentOptions.Right, Dim);
        gearTxt = Txt(root, br, br, new Vector2(-36f, 150f), new Vector2(380f, 22f), 15, TextAlignmentOptions.Right, Ink);

        // Minimap, top right.
        var tr = new Vector2(1f, 1f);
        Box(root, tr, tr, new Vector2(-20f, -20f), new Vector2(232f, 232f), Back, "MapFrame");
        var mgo = UIFactory.NewUI(root, "Minimap");
        mapImg = mgo.AddComponent<RawImage>();
        mapImg.raycastTarget = false;
        mapRT = Place(mapImg.rectTransform, tr, tr, new Vector2(-26f, -26f), new Vector2(220f, 220f));
        BuildMap();

        // Feed, messages, prompts.
        var tl = new Vector2(0f, 1f);
        feedTxt = Txt(root, tl, tl, new Vector2(24f, -20f), new Vector2(520f, 160f), 15, TextAlignmentOptions.TopLeft, Ink);
        msgTxt = Txt(root, c, c, new Vector2(0f, 170f), new Vector2(900f, 30f), 20, TextAlignmentOptions.Center, new Color(1f, 0.92f, 0.6f));
        promptTxt = Txt(root, c, c, new Vector2(0f, -120f), new Vector2(700f, 24f), 17, TextAlignmentOptions.Center, Ink);
        var pb = Box(root, c, c, new Vector2(0f, -142f), new Vector2(220f, 6f), Back, "PromptBar");
        promptBar = Fill(pb, Supply);
        promptBarRT = pb.rectTransform;
        centreTxt = Txt(root, c, c, new Vector2(0f, -70f), new Vector2(400f, 22f), 15, TextAlignmentOptions.Center, Warn);
        resultTxt = Txt(root, c, c, new Vector2(0f, 260f), new Vector2(1200f, 50f), 34, TextAlignmentOptions.Center, Ink);

        // Call-in panel.
        var cp = Box(root, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(24f, 40f), new Vector2(430f, 250f), new Color(0.02f, 0.04f, 0.08f, 0.82f), "CallIns");
        callPanel = cp.gameObject;
        callTxt = Txt(cp.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(410f, 230f), 16, TextAlignmentOptions.TopLeft, Ink);
        callPanel.SetActive(false);

        // Downed / dead / pause screens.
        var dp = Box(root, c, c, new Vector2(0f, -30f), new Vector2(520f, 90f), new Color(0.3f, 0f, 0f, 0.55f), "Downed");
        downPanel = dp.gameObject;
        downTxt = Txt(dp.transform, c, c, Vector2.zero, new Vector2(500f, 80f), 20, TextAlignmentOptions.Center, Ink);
        downPanel.SetActive(false);
        var dd = Box(root, c, c, new Vector2(0f, 0f), new Vector2(620f, 150f), new Color(0f, 0f, 0f, 0.7f), "Dead");
        deadPanel = dd.gameObject;
        deadTxt = Txt(dd.transform, c, c, Vector2.zero, new Vector2(600f, 140f), 20, TextAlignmentOptions.Center, Ink);
        deadPanel.SetActive(false);
        BuildPause();
    }

    void BuildPause()
    {
        var c = new Vector2(0.5f, 0.5f);
        var pp = UIFactory.Panel(root, "Pause", new Color(0.01f, 0.02f, 0.04f, 0.88f));
        Place(pp.rectTransform, c, c, Vector2.zero, new Vector2(460f, 420f));
        pausePanel = pp.gameObject;
        var v = UIFactory.VerticalLayout(pp.rectTransform, 8f, new RectOffset(24, 24, 20, 20));
        UIFactory.Label(pp.transform, "<b>PAUSED</b>", 26, Ink, 36f);
        UIFactory.Button(pp.transform, "Resume", () => GroundCombatSandbox.Pause(false), 40f);
        UIFactory.Button(pp.transform, "Loadout / change class", () => GroundCombatSandbox.OpenLoadout(), 40f);
        UIFactory.Button(pp.transform, "Toggle first / third person (X)", () => GroundCombatSandbox.SetFirstPerson(!(GcPlayer.I != null && GcPlayer.I.FirstPerson)), 40f);
        UIFactory.Button(pp.transform, "Restart battle", () => GroundCombatSandbox.Restart(), 40f);
        UIFactory.Button(pp.transform, "Leave the battle", () => GroundCombatSandbox.Stop(), 40f);
        UIFactory.WrapText(pp.transform, "WASD move · Shift sprint · C crouch/slide · Z prone/dive · Space jump · LMB fire · RMB aim · R reload · G grenade · V melee · H medkit · 3/4 gadgets · F revive/repair · E vehicle · Q spot · T/Y squad · hold Ctrl call-ins · X view", 13, Dim);
        pausePanel.SetActive(false);
    }

    void BuildMap()
    {
        var d = w.d;
        const int N = 128;
        mapTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[N * N];
        float lo = float.MaxValue, hi = float.MinValue;
        for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                float h = d.HeightAt((x + 0.5f) / N * d.sizeMetres, (z + 0.5f) / N * d.sizeMetres);
                lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
            }
        for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                float lx = (x + 0.5f) / N * d.sizeMetres, lz = (z + 0.5f) / N * d.sizeMetres;
                float h = d.HeightAt(lx, lz);
                float t = Mathf.InverseLerp(lo, hi, h);
                Color col = Color.Lerp(new Color(0.16f, 0.2f, 0.14f), new Color(0.62f, 0.6f, 0.5f), t);
                // Contour lines.
                if (Mathf.Repeat(h, 10f) < 0.9f) col *= 0.82f;
                Vector3 wp = d.World(lx, lz);
                int tile = w.TileOf(wp);
                if (d.Has(tile, BattlefieldData.TileFlag.Water)) col = new Color(0.12f, 0.25f, 0.42f);
                if (d.Has(tile, BattlefieldData.TileFlag.Road)) col = Color.Lerp(col, new Color(0.5f, 0.45f, 0.38f), 0.6f);
                if (d.Has(tile, BattlefieldData.TileFlag.Structure)) col = new Color(0.78f, 0.78f, 0.75f);
                col.a = 0.92f;
                px[z * N + x] = col;
            }
        mapTex.SetPixels32(px);
        mapTex.Apply(false, true);
        mapImg.texture = mapTex;
    }

    Image Blip(int i)
    {
        while (blips.Count <= i)
        {
            var b = UIFactory.Panel(mapRT, "Blip", Color.white);
            b.raycastTarget = false;
            Place(b.rectTransform, Vector2.zero, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(5f, 5f));
            blips.Add(b);
        }
        return blips[i];
    }

    Vector2 MapPos(Vector3 world)
    {
        Vector3 l = world - w.d.origin;
        return new Vector2(l.x / w.d.sizeMetres * 220f, l.z / w.d.sizeMetres * 220f);
    }

    // ---- events -------------------------------------------------------------------------------

    void OnHit(bool head, bool kill) { hitT = kill ? 0.45f : 0.22f; hitHead = head; hitKill = kill; }

    void OnHurt(Vector3 from, float dmg)
    {
        int i = dmgNext++ % dmgArcs.Length;
        dmgT[i] = 1.4f; dmgFrom[i] = from;
    }

    void OnMessage(string s) { msgTxt.text = s; msgT = 3.5f; }

    // ---- per frame ----------------------------------------------------------------------------

    void LateUpdate()
    {
        if (w == null || p == null || p.me == null) return;
        var me = p.me;
        float dt = Time.unscaledDeltaTime;
        var cam = p.cam;
        bool alive = me.life == GcLife.Alive;
        bool driving = p.driving != null;

        // Crosshair.
        var ws = me.Weapon;
        float spread = ws != null ? w.SpreadOf(me, ws) : 1f;
        float px = alive && cam != null ? Mathf.Tan(spread * Mathf.Deg2Rad) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 540f : 20f;
        float gap = Mathf.Clamp(px, 4f, 160f) + 6f;
        bool scoped = p.Scoped;
        bool showCross = alive && !scoped && !p.callMenu && !(me.sprinting && !p.FirstPerson);
        Vector2 aimScreen = Vector2.zero;
        if (driving && cam != null && p.driving is GcStaticTurret tt && tt.IsArtillery)
        {
            Vector3 sp = cam.WorldToViewportPoint(p.aimPoint);
            if (sp.z > 0f) aimScreen = new Vector2((sp.x - 0.5f) * 1920f * Screen.width / Screen.height / (16f / 9f), (sp.y - 0.5f) * 1080f);
        }
        for (int i = 0; i < 4; i++)
        {
            ticks[i].gameObject.SetActive(showCross && !(me.ads && ws != null && ws.def.mode != GcFireMode.Pump));
            Vector2 dir = i == 0 ? Vector2.up : i == 1 ? Vector2.right : i == 2 ? Vector2.down : Vector2.left;
            ticks[i].anchoredPosition = aimScreen + dir * (gap + 5f);
        }
        dot.gameObject.SetActive(showCross || driving);
        dot.rectTransform.anchoredPosition = aimScreen;
        dot.color = p.aimTrace.actor != null && p.aimTrace.actor.team != me.team ? new Color(1f, 0.3f, 0.25f) : Ink;
        scope.SetActive(scoped);

        hitT -= dt;
        hitMarker.gameObject.SetActive(hitT > 0f);
        if (hitT > 0f)
        {
            Color hc = hitKill ? new Color(1f, 0.25f, 0.15f) : hitHead ? new Color(1f, 0.7f, 0.2f) : Color.white;
            float s = hitKill ? 1.5f : 1f;
            hitMarker.localScale = Vector3.one * s * (1f + hitT);
            for (int i = 0; i < 4; i++) hitBars[i].color = new Color(hc.r, hc.g, hc.b, Mathf.Clamp01(hitT * 5f));
        }
        // Lock-on.
        bool lockShow = p.lockProgress > 0f && cam != null && ws != null && ws.def.lockOn;
        lockBox.gameObject.SetActive(lockShow);
        if (lockShow)
        {
            lockBox.sizeDelta = Vector2.one * Mathf.Lerp(140f, 60f, p.lockProgress);
            lockImg.color = p.locked ? new Color(1f, 0.2f, 0.1f, 0.45f) : new Color(1f, 0.8f, 0.2f, 0.25f);
        }
        // Damage direction.
        for (int i = 0; i < dmgArcs.Length; i++)
        {
            dmgT[i] -= dt;
            bool on = dmgT[i] > 0f && cam != null;
            if (dmgRT[i].gameObject.activeSelf != on) dmgRT[i].gameObject.SetActive(on);
            if (!on) continue;
            Vector3 to = dmgFrom[i] - cam.transform.position; to.y = 0f;
            Vector3 f = cam.transform.forward; f.y = 0f;
            float ang = Vector3.SignedAngle(f, to, Vector3.up);
            dmgRT[i].localRotation = Quaternion.Euler(0f, 0f, -ang);
            var col = dmgArcs[i].color; col.a = Mathf.Clamp01(dmgT[i]); dmgArcs[i].color = col;
        }
        float hurt = 1f - me.Health01;
        vignette.color = new Color(0.45f, 0f, 0f, Mathf.Clamp01(hurt * hurt * 0.45f + me.suppression * 0.18f + (me.life == GcLife.Downed ? 0.3f : 0f)));

        // Bars.
        SetFill(blueFill, w.strength[0] / 100f);
        blueFill.rectTransform.anchorMin = new Vector2(1f - Mathf.Clamp01(w.strength[0] / 100f), 0f);
        blueFill.rectTransform.anchorMax = Vector2.one;
        SetFill(redFill, w.strength[1] / 100f);
        SetFill(blueSup, w.supply[0] / 100f);
        blueSup.rectTransform.anchorMin = new Vector2(1f - Mathf.Clamp01(w.supply[0] / 100f), 0f);
        blueSup.rectTransform.anchorMax = Vector2.one;
        SetFill(redSup, w.supply[1] / 100f);
        blueTxt.text = $"BLUE {w.strength[0]:0}";
        redTxt.text = $"{w.strength[1]:0} RED";
        var pts = w.objectives.points;
        while (pointUI.Count < pts.Count)
        {
            int i = pointUI.Count;
            var bg = Box(root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(26f, 26f), Back, "Point");
            var fill = Fill(bg, Color.white);
            var t = Txt(bg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(26f, 26f), 16, TextAlignmentOptions.Center, Ink);
            pointUI.Add((bg, fill, t));
        }
        for (int i = 0; i < pts.Count; i++)
        {
            var pt = pts[i];
            var ui = pointUI[i];
            float x = (i - (pts.Count - 1) * 0.5f) * 32f;
            ui.bg.rectTransform.anchoredPosition = new Vector2(x, pts.Count > 4 ? -60f : -12f);
            ui.bg.rectTransform.sizeDelta = new Vector2(26f, 26f);
            float pr = Mathf.Abs(pt.progress);
            Color oc = pt.progress > 0f ? GcWorld.Blue : GcWorld.Red;
            ui.fill.color = pt.owner >= 0 ? w.teamColor[pt.owner] : new Color(oc.r, oc.g, oc.b, 0.55f);
            ui.fill.rectTransform.anchorMax = new Vector2(1f, pt.owner >= 0 ? 1f : pr);
            ui.t.text = pt.contested ? pt.name + "!" : pt.name;
        }
        orbitTxt.text = w.winner >= 0 ? "" : (w.objectives.holdAllT > 0f ? $"All points held — victory in {GcObjectives.HoldAllToWin - w.objectives.holdAllT:0}s" : "");

        // Compass.
        float yaw = cam != null ? cam.transform.eulerAngles.y : me.yaw;
        heading.text = Mathf.RoundToInt(Mathf.Repeat(yaw, 360f)).ToString("000");
        for (int i = 0; i < 8; i++)
        {
            float off = Mathf.DeltaAngle(yaw, i * 45f);
            bool vis = Mathf.Abs(off) < 70f;
            compassMarks[i].gameObject.SetActive(vis);
            if (vis) compassMarks[i].rectTransform.anchoredPosition = new Vector2(off * 4f, 0f);
        }
        for (int i = 0; i < compassPts.Length; i++)
        {
            bool vis = i < pts.Count;
            if (vis)
            {
                Vector3 to = pts[i].pos - me.pos;
                float off = Mathf.DeltaAngle(yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
                vis = Mathf.Abs(off) < 70f;
                if (vis)
                {
                    compassPts[i].rectTransform.anchoredPosition = new Vector2(off * 4f, -24f);
                    compassPts[i].text = $"{pts[i].name}<size=10> {to.magnitude:0}m</size>";
                    compassPts[i].color = pts[i].owner >= 0 ? w.teamColor[pts[i].owner] : Ink;
                }
            }
            compassPts[i].gameObject.SetActive(vis);
        }
        bool pingOn = p.pingAt.HasValue && w.time < p.pingUntil;
        if (pingOn)
        {
            Vector3 to = p.pingAt.Value - me.pos;
            float off = Mathf.DeltaAngle(yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
            pingOn = Mathf.Abs(off) < 70f;
            compassPing.rectTransform.anchoredPosition = new Vector2(off * 4f, -24f);
        }
        compassPing.gameObject.SetActive(pingOn);

        // Health.
        SetFill(hpFill, me.Health01);
        float ghost = Mathf.MoveTowards(hpGhost.rectTransform.anchorMax.x, me.Health01, dt * 0.4f);
        SetFill(hpGhost, Mathf.Max(ghost, me.Health01));
        hpFill.color = me.Health01 < 0.3f ? new Color(1f, 0.35f, 0.3f) : new Color(0.9f, 0.95f, 1f);
        shFill.transform.parent.gameObject.SetActive(me.maxShield > 0f);
        if (me.maxShield > 0f) SetFill(shFill, me.shield / me.maxShield);
        SetText(hpTxt, ref lastHp, $"{me.name} · {me.cls.name} · {Mathf.CeilToInt(Mathf.Max(0f, me.hp))}/{me.maxHp:0}" + (me.maxShield > 0f ? $"  shield {me.shield:0}" : "") + (me.healLeft > 0f ? "  <color=#7f7>+healing</color>" : ""));
        stanceTxt.text = me.swimming ? "SWIM" : me.stance == GcStance.Prone ? "PRONE" : me.stance == GcStance.Crouch ? "CROUCH" : me.sprinting ? "RUN" : "";

        // Weapon.
        if (driving)
        {
            string dn = SafeName(p.driving);
            SetText(weaponTxt, ref lastWeapon, dn);
            if (p.driving is GcStaticTurret st && st.Weapon != null)
            {
                var sw = st.Weapon;
                SetText(ammoTxt, ref lastAmmo, sw.def.UsesHeat ? "" : sw.reloading ? "--" : sw.mag.ToString());
                SetText(reserveTxt, ref lastRes, sw.def.UsesHeat ? "" : "/ " + sw.reserve);
                heatBg.gameObject.SetActive(sw.def.UsesHeat);
                if (sw.def.UsesHeat) { SetFill(heatFill, sw.heat); heatFill.color = sw.Overheated ? Color.red : Warn; }
                modeTxt.text = st.IsArtillery ? $"impact {Vector3.Distance(st.Muzzle, st.predictedImpact):0}m" : "";
            }
            else { SetText(ammoTxt, ref lastAmmo, ""); SetText(reserveTxt, ref lastRes, ""); heatBg.gameObject.SetActive(false); modeTxt.text = $"hull {SafeHealth(p.driving) * 100f:0}%"; }
            SetText(slotsTxt, ref lastSlots, "E exit · WASD drive · mouse aim · LMB/RMB fire");
        }
        else if (ws != null)
        {
            SetText(weaponTxt, ref lastWeapon, ws.def.name + (ws.def.attachable ? $"  <size=12><color=#9ab>{ws.def.att.optic} · {ws.def.att.muzzle} · {ws.def.att.mag} · {ws.def.att.under}</color></size>" : ""));
            bool heat = ws.def.UsesHeat;
            heatBg.gameObject.SetActive(heat);
            if (heat) { SetFill(heatFill, ws.heat); heatFill.color = ws.Overheated ? new Color(1f, 0.15f, 0.1f) : Color.Lerp(new Color(0.6f, 0.9f, 1f), Warn, ws.heat); }
            string ammo = heat ? "" : ws.def.mode == GcFireMode.Melee ? "" : ws.reloading ? "<size=26>RELOADING</size>" : ws.mag.ToString();
            SetText(ammoTxt, ref lastAmmo, ammo);
            ammoTxt.color = !heat && ws.mag <= ws.def.mag * 0.25f ? Warn : Ink;
            SetText(reserveTxt, ref lastRes, heat || ws.def.mode == GcFireMode.Melee ? "" : "/ " + ws.reserve);
            modeTxt.text = ws.Overheated ? "<color=#f55>OVERHEAT</color>" : ws.def.mode.ToString().ToUpperInvariant();
            string s0 = me.weapons[0] != null ? me.weapons[0].def.name : "-", s1 = me.weapons[1] != null ? me.weapons[1].def.name : "-";
            SetText(slotsTxt, ref lastSlots, (me.current == 0 ? $"<color=#fff>[1] {s0}</color>   [2] {s1}" : $"[1] {s0}   <color=#fff>[2] {s1}</color>"));
        }
        centreTxt.text = ws != null && !driving && alive && ws.Empty && !ws.reloading ? (ws.reserve > 0 ? "R  RELOAD" : "NO AMMO — switch weapon or find a crate") : "";
        string gear = $"G {GcWeapons.Get(me.loadout.grenade).name.Replace(" grenade", "")} ×{me.grenades}   H medkit ×{me.medkits}" +
                      (me.loadout.gadget1 != GadgetKind.None ? $"   3 {me.loadout.gadget1} ×{me.gadgetCharges[0]}" : "") +
                      (me.loadout.gadget2 != GadgetKind.None ? $"   4 {me.loadout.gadget2} ×{me.gadgetCharges[1]}" : "") +
                      (me.loadout.primaryAtt.under == UnderKind.Launcher ? $"   B ×{me.underAmmo}" : "");
        SetText(gearTxt, ref lastGear, gear);

        // Squad.
        squadT -= dt;
        if (squadT <= 0f && me.squad != null)
        {
            squadT = 0.25f;
            var sb = new System.Text.StringBuilder(256);
            sb.Append($"<b>{me.squad.name}</b> <color=#9ab>— {me.squad.order}</color>\n");
            foreach (var m in me.squad.members)
            {
                if (m.isPlayer) continue;
                string st = m.life == GcLife.Dead ? "<color=#888>KIA</color>" : m.life == GcLife.Downed ? "<color=#f84>DOWN — revive (F)</color>" : $"{m.Health01 * 100f:0}%" + (m.brain != null ? $" <color=#9ab>{m.brain.state}</color>" : "");
                sb.Append($"{m.name} <size=12>({m.cls.name})</size>  {st}\n");
            }
            SetText(squadTxt, ref lastSquad, sb.ToString());
        }

        // Minimap.
        int bi = 0;
        Vector2 mePos = MapPos(me.pos);
        foreach (var c in w.all)
        {
            if (c.life == GcLife.Dead) continue;
            bool friend = c.team == me.team;
            if (!friend && !c.Spotted(w.time) && Vector3.Distance(c.pos, me.pos) > 25f) continue;
            if (!friend && !c.Spotted(w.time) && w.time - c.lastFire > 1.5f) continue;
            var b = Blip(bi++);
            b.gameObject.SetActive(true);
            b.rectTransform.anchoredPosition = MapPos(c.pos);
            b.rectTransform.sizeDelta = c == me ? new Vector2(8f, 8f) : new Vector2(5f, 5f);
            b.rectTransform.localRotation = c == me ? Quaternion.Euler(0f, 0f, -yaw + 45f) : Quaternion.identity;
            b.color = c == me ? Color.white : friend ? (c.squad == me.squad ? new Color(0.4f, 1f, 0.5f) : GcWorld.Blue) : GcWorld.Red;
        }
        foreach (var pt in pts)
        {
            var b = Blip(bi++);
            b.gameObject.SetActive(true);
            b.rectTransform.anchoredPosition = MapPos(pt.pos);
            b.rectTransform.sizeDelta = new Vector2(11f, 11f);
            b.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            b.color = pt.owner >= 0 ? w.teamColor[pt.owner] : new Color(0.9f, 0.9f, 0.9f, 0.8f);
        }
        if (pingOn || p.pingAt.HasValue && w.time < p.pingUntil)
        {
            var b = Blip(bi++);
            b.gameObject.SetActive(true);
            b.rectTransform.anchoredPosition = MapPos(p.pingAt.Value);
            b.rectTransform.sizeDelta = new Vector2(7f, 7f);
            b.rectTransform.localRotation = Quaternion.identity;
            b.color = new Color(1f, 0.85f, 0.2f);
        }
        for (int i = bi; i < blips.Count; i++) if (blips[i].gameObject.activeSelf) blips[i].gameObject.SetActive(false);

        // Feed.
        if (feedVer != w.feedVersion)
        {
            feedVer = w.feedVersion;
            var sb = new System.Text.StringBuilder(256);
            for (int k = 0; k < GcWorld.FeedSize; k++)
            {
                int i = (w.feedHead - 1 - k + GcWorld.FeedSize * 2) % GcWorld.FeedSize;
                if (string.IsNullOrEmpty(w.feed[i]) || w.time - w.feedTime[i] > 12f) continue;
                sb.Append($"<color=#{ColorUtility.ToHtmlStringRGB(w.feedColor[i])}>{w.feed[i]}</color>\n");
            }
            feedTxt.text = sb.ToString();
        }
        if (Time.frameCount % 60 == 0) feedVer = -1;   // let old lines age out
        msgT -= dt;
        msgTxt.alpha = Mathf.Clamp01(msgT);

        // Prompt.
        promptTxt.text = alive && !driving ? p.interactLabel : "";
        promptBarRT.gameObject.SetActive(alive && p.interactProgress > 0f && p.interactProgress < 1f && Input.GetKey(KeyCode.F));
        SetFill(promptBar, p.interactProgress);

        // Call-in panel.
        callPanel.SetActive(p.callMenu || p.armed.HasValue);
        if (callPanel.activeSelf)
        {
            var sb = new System.Text.StringBuilder(512);
            int ships = GcCallIns.ShipsInOrbit != null ? GcCallIns.ShipsInOrbit(me.team) : -1;
            sb.Append($"<b>ORBITAL SUPPORT</b>  <color=#9ab>supply {w.supply[me.team]:0}{(ships >= 0 ? $" · {ships} ships overhead" : "")}</color>\n");
            if (p.armed.HasValue) sb.Append($"<color=#ff5>{GcCallIns.Def(p.armed.Value).name} armed — LMB throw beacon, RMB cancel</color>\n");
            for (int i = 0; i < 4; i++)
            {
                var k = me.loadout.ordnance[i];
                var d = GcCallIns.Def(k);
                bool ready = w.callIns.Ready(k, me.team, out string why);
                string code = GcCallIns.ComboArrows(d.combo);
                string typed = "";
                if (p.combo.Length > 0 && d.combo.StartsWith(p.combo)) typed = $"<color=#ff5>{GcCallIns.ComboArrows(p.combo)}</color>{GcCallIns.ComboArrows(d.combo.Substring(p.combo.Length))}";
                else typed = code;
                sb.Append($"{i + 1}  <color=#{ColorUtility.ToHtmlStringRGB(d.colour)}>{d.name}</color>  {typed}\n");
                sb.Append(ready ? $"    <size=12><color=#9ab>{d.blurb} · {d.delay:0}s · supply {d.supply:0}</color></size>\n" : $"    <size=12><color=#f86>{why}</color></size>\n");
            }
            SetText(callTxt, ref lastCall, sb.ToString());
        }

        // Screens.
        downPanel.SetActive(me.life == GcLife.Downed);
        if (me.life == GcLife.Downed) downTxt.text = $"<b>DOWN</b> — bleeding out in {Mathf.Max(0f, me.downT):0}s\nA squadmate can revive you · hold Space to give up {(p.giveUpT > 0f ? $"({2f - p.giveUpT:0.0})" : "")}";
        deadPanel.SetActive(me.life == GcLife.Dead && !GcLoadoutScreen.Open);
        if (me.life == GcLife.Dead)
        {
            float wait = Mathf.Max(0f, GroundCombatSandbox.RespawnDelay - me.deathT);
            deadTxt.text = $"<b>KILLED</b>" + (me.lastAttacker != null ? $" by {me.lastAttacker.name} ({GcWeapons.Get(me.lastWeapon).name})" : "") +
                           (wait > 0f ? $"\nRedeploy in {wait:0}s" : "\n<b>Enter</b> redeploy as " + (GcPlayer.I?.PendingLoadout?.cls.ToString() ?? "?") + " · <b>L</b> change class / loadout") +
                           "\n<size=14><color=#9ab>or call Reinforcements from a squadmate's beacon</color></size>";
        }
        pausePanel.SetActive(w.paused && !GcLoadoutScreen.Open);
        resultTxt.text = w.winner >= 0 ? w.result : "";
        resultTxt.color = w.winner == me.team ? new Color(0.5f, 1f, 0.6f) : new Color(1f, 0.45f, 0.35f);
    }

    static string SafeName(IDrivable d) { try { return d.DisplayName; } catch { return "Vehicle"; } }
    static float SafeHealth(IDrivable d) { try { return d.Health01; } catch { return 1f; } }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// The Inspector's tabs for a STAR (or a binary/ternary cluster, or a black hole).
//
//   Overview — what kind of star it is and what that means to live near
//   Zone     — its habitable band, and which of its worlds sit inside it FOR YOUR SPECIES
//   Worlds   — every body orbiting it, drillable
public partial class InspectorWindow
{
    // Surface-grid thumbnails minted for the Worlds/Zone planet lists. Tracked so we can Destroy them
    // on the next rebuild (a rebuild throws away the RawImages that referenced them) — otherwise every
    // tab switch would leak a handful of little textures.
    readonly List<Texture2D> starThumbs = new List<Texture2D>();

    // Dev star-editor sliders. Size/mass/density are interconnected (density = mass / (size/RefScale)^3),
    // so moving one programmatically moves the dependent one — starSuppress stops that write from
    // recursing back into its own callback.
    Slider starSizeS, starMassS, starDensityS, starIntS, starRS, starGS, starBS;
    bool starSuppress;
    // Which sun of a bound cluster the editor's sliders currently act on (a tab per sun). 0 for a single
    // star. Clamped to the sun count each build, so it survives switching between systems.
    int editSunIndex;

    void CollectStarTabs()
    {
        tabs.Add(new InspectorTab("Overview", BuildStarOverview));
        tabs.Add(new InspectorTab("Zone", BuildStarZone, () => target.star != null && !target.star.isBlackHole));
        tabs.Add(new InspectorTab("Worlds", BuildStarWorlds));
    }

    // A small square surface-grid image for a planet's list row — the same idea as the moon tabs in the
    // Planet View: point-filtered terrain colours, an "unexplored" placeholder until the world's been
    // visited. Square regardless of the world's grid aspect, so the list stays tidy.
    void AddStarThumb(Transform parent, CelestialBody b, float size = 42f)
    {
        var go = UIFactory.NewUI(parent, "Thumb");
        var le = go.AddComponent<LayoutElement>();
        le.preferredWidth = size; le.preferredHeight = size;
        le.minWidth = size; le.minHeight = size;
        le.flexibleWidth = 0; le.flexibleHeight = 0;
        var raw = go.AddComponent<RawImage>();
        raw.raycastTarget = false;
        var tex = b != null && b.Visited ? StarSurfaceThumb(b) : null;
        if (tex != null) { raw.texture = tex; starThumbs.Add(tex); }
        else raw.color = new Color(0.12f, 0.16f, 0.22f, 1f);   // unexplored placeholder
    }

    // Render a body's surface grid to a tiny point-filtered texture using the shared terrain colours —
    // matches AssociatedObjectsWindow.SurfaceThumb so the star list and the Planet View agree.
    static Texture2D StarSurfaceThumb(CelestialBody b)
    {
        var s = b.surface;
        if (s == null || s.tiles == null || s.width <= 0 || s.height <= 0) return null;
        var tex = new Texture2D(s.width, s.height, TextureFormat.RGBA32, false)
        { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[s.width * s.height];
        for (int y = 0; y < s.height; y++)
            for (int x = 0; x < s.width; x++)
            {
                var t = s.tiles[x, y];
                Color c = t != null ? TerrainColorMap.Get(t.type) : new Color(0.10f, 0.10f, 0.12f);
                px[y * s.width + x] = c;
            }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        return tex;
    }

    // A planet list row: [surface thumbnail] [live text] with an Inspect button. Shared by the Zone and
    // Worlds tabs so both show the little square image the request asks for.
    void StarWorldRow(Transform p, CelestialBody cap, System.Func<string> text)
    {
        var card = Card(p);

        var rowGo = UIFactory.NewUI(card, "Row");
        var h = rowGo.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 8; h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = true; h.childForceExpandHeight = false;
        h.childAlignment = TextAnchor.MiddleLeft;
        UIFactory.AddLayout(rowGo, 46f);

        AddStarThumb(rowGo.transform, cap);
        var t = UIFactory.WrapText(rowGo.transform, "", UITheme.SmallSize, UITheme.Text);
        t.raycastTarget = false;
        live.Text(t, text);

        UIFactory.Button(card, "Inspect »", () => PlanetUI.Instance?.Show(cap), 22);
    }

    void ClearStarThumbs()
    {
        foreach (var t in starThumbs) if (t != null) Destroy(t);
        starThumbs.Clear();
    }

    void BuildStarOverview(Transform p)
    {
        var s = target.star;
        // A bound cluster is described as a SYSTEM (its combined light + a per-sun breakdown below), not as
        // a single star of the brightest sun's type — which used to make a binary read as one G/O star and
        // even contradict itself (single-star "no life here" prose next to a valid combined habitable band).
        bool multi = target.system != null && target.system.stars != null && target.system.stars.Count > 1;

        // THE SYSTEM FOG OF WAR (2026-12-09). An unexplored system shows its star from afar: what KIND of
        // star it is and how big — the class, the count of suns, the plain "at a glance" line. Everything
        // measured up close (temperature, luminosity, mass, the habitable band) and everything about the
        // system itself (owner, worlds) reads Unknown until a ship gets there or sensors reach it.
        // Fog is in the Signature, so the panel rebuilds the moment the system is discovered.
        bool fog = VisibilityService.Unexplored(target.system);

        Header(p, multi ? "THE SYSTEM" : "THE STAR");
        var card = Card(p);
        UIFactory.WrapText(card, multi ? ClusterProse(s, target.system.stars.Count, fog) : StarProse(s, fog), UITheme.SmallSize, UITheme.Text);

        var stats = Card(p);
        Stat(stats, "Class", () => s.isBlackHole ? "Black hole" : multi ? StarDatabase.SystemClass(s) : $"{s.type}-type");
        Stat(stats, "Stars in system", () => s.starCount == 1 ? "1 (single)" : s.starCount == 2 ? "2 (binary)" : $"{s.starCount} (ternary)");
        if (!multi) Stat(stats, "Surface temperature", () => fog ? FogUnknown : $"{s.temperatureK:F0} K");   // per-sun for a cluster (listed below)
        // For a cluster this is the HOTTEST sun's — the one the habitable zone is measured from.
        Stat(stats, multi ? "Luminosity (hottest sun)" : "Luminosity", () => fog ? FogUnknown : $"{s.luminosity:F2}× our sun");
        Stat(stats, multi ? "Combined mass" : "Mass", () => fog ? FogUnknown : $"{s.mass:F2} solar masses");
        Stat(stats, "Habitable zone", () => fog ? FogUnknown : s.hasHabitableZone ? $"{s.hzInner:F1} – {s.hzOuter:F1}" : "<color=#FF7A6E>none</color>");
        // Said in words as well as shown on the map. "A-type, 20x luminosity" tells an astronomer
        // everything and a new player nothing; "a giant, blazing star" tells both.
        // Single suns only, for the same reason the temperature row above is single-only: Combine takes
        // visualScale from the LARGEST member, temperature from the BRIGHTEST and luminosity from the
        // SUM, so on an M+B binary this sentence would describe the B alone and call the pair "a giant,
        // blazing deep blue". The per-sun cards below are where a cluster's members are described.
        if (!s.isBlackHole && !multi) Stat(stats, "At a glance", () => StarDatabase.PlainDescription(s));

        // For a bound cluster, break the combined star back into its individual suns and list EACH one's
        // full info in its own card — the map labels only carry the names, so this panel is where the
        // per-sun spectral class, temperature, luminosity and mass live. Ordered most-massive-first to
        // match the A/B/C naming (Star A is the heaviest).
        var suns = target.system != null ? target.system.stars : null;
        if (suns != null && suns.Count > 1)
        {
            Header(p, "SUNS OF THIS SYSTEM");
            Note(p, $"A {StarDatabase.SystemClass(s).ToLower()} — {suns.Count} suns bound together; their worlds feel the " +
                    "combined light. Lettered A–C from most to least massive.");

            // Order by NAME so the A/B/C cards line up with the map labels (names were assigned
            // most-massive-first at generation, so this is also mass order for an unedited system).
            var ordered = new List<StarData>(suns);
            ordered.Sort((a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));

            float total = 0f;
            foreach (var sun in ordered)
            {
                if (sun == null) continue;
                total += sun.mass;
                var cap = sun;
                string hex = ColorUtility.ToHtmlStringRGB(sun.color);
                string nm = string.IsNullOrEmpty(sun.name) ? "Star" : sun.name;
                var sunCard = Card(p);
                UIFactory.WrapText(sunCard, $"<color=#{hex}>•</color> <b>{nm}</b>", UITheme.SmallSize, UITheme.Text);
                Stat(sunCard, "Class", () => $"{cap.type}-type");
                // Per sun, where it is meaningful — the combined card above deliberately omits it.
                Stat(sunCard, "At a glance", () => StarDatabase.PlainDescription(cap));
                Stat(sunCard, "Surface temperature", () => fog ? FogUnknown : $"{cap.temperatureK:F0} K");
                Stat(sunCard, "Luminosity", () => fog ? FogUnknown : $"{cap.luminosity:F2}× our sun");
                Stat(sunCard, "Mass", () => fog ? FogUnknown : $"{cap.mass:F2} solar masses");
            }

            float totCap = total;
            var combinedCard = Card(p);
            Stat(combinedCard, "Combined mass", () => fog ? FogUnknown : $"{totCap:F2} solar masses");
        }

        if (target.system != null)
        {
            Header(p, "SYSTEM");
            var sys = Card(p);
            Stat(sys, "Name", () => target.system.name);
            Stat(sys, "Owner", () =>
            {
                if (fog) return FogUnknown;
                string hex = "#" + ColorUtility.ToHtmlStringRGB(FactionManager.OwnerColor(target.system.owner));
                return $"<color={hex}>{FactionManager.OwnerLabel(target.system.owner)}</color>";
            });
            Stat(sys, "Bodies", () => fog ? FogUnknown : target.system.bodies != null ? target.system.bodies.Count.ToString() : "0");
            if (fog) Note(p, "Unexplored — send a ship into this system, or bring it inside your sensor range, to reveal its worlds.");
        }

        Header(p, "ACTIONS");
        // Focus is offered wherever a thing is selected, not only on right-click: having selected it,
        // "take me to it" shouldn't require finding it on the map again to right-click it.
        var focusBtn = UIFactory.Button(p, "Focus Camera", () =>
        {
            var t = StarInteraction.TransformOf(s);
            if (t != null) CameraController.Instance?.FocusAndZoom(t, t.lossyScale.x, true);
        }, 26);
        live.Button(focusBtn, () => StarInteraction.TransformOf(s) != null
            ? (true, $"Focus on {s.name}")
            : (false, "Focus — this star isn't rendered"));

        UIFactory.Button(p, "Toggle Habitable Zone Rings", () => SystemContext.Zone?.Toggle(), 26);

        // Hide/show every orbit line in this system at once — the request's "select a system's star and
        // turn all its orbits off". Not Dev-gated: it's a view preference, like the habitable-zone rings.
        var orbitBtn = UIFactory.Button(p, "Toggle all orbit rings", ToggleSystemOrbits, 26);
        live.Button(orbitBtn, () => (true, AnySystemRingOn() ? "Hide all orbit rings" : "Show all orbit rings"));

        // Dev-Mode only: put every planet and moon in this system back on the orbit it generated with,
        // undoing whatever the orbit editor moved. Matches "Dev mode bypasses the parameters, dev-off does not".
        if (GameMode.DevMode && target.system != null)
        {
            UIFactory.Button(p, "Reset system orbits (Dev)",
                () => DevReset.ResetSystem(target.system.bodies, target.star), 26);
            // Keeps dev-set radii, only pushing in the ones that would now clip the (edited) star, and
            // re-times every planet from the star's current mass. The counterpart to editing star size/mass:
            // Reset restores the GENERATED orbits, this ADAPTS the current ones to the new star.
            UIFactory.Button(p, "Fit orbits to star size/mass (Dev)",
                () => DevReset.FitOrbitsToStar(target.system.bodies, target.star), 26);
        }

        // Dev-Mode: where this system stops being a row of black spheres.
        if (GameMode.DevMode && target.system != null)
            BuildDetectionEditor(p, target.system);

        // Dev-Mode star editor: size / mass / density (interconnected) and the star's light.
        if (GameMode.DevMode && s != null && !s.isBlackHole)
            BuildStarEditor(p, s);
    }

    // ============================================================================================
    // THE DETECTION THRESHOLD — DEV MODE ONLY
    //
    // The radius a player ship has to cross before this system identifies itself (SystemPresence). It is
    // drawn as an amber ring around the system while Dev Mode is on, and this is the handle on it.
    //
    // A slider rather than a number field because the question it answers is visual — "does that circle
    // sit far enough outside the last planet" — and the ring redraws live as it moves, so the answer is
    // on screen rather than in arithmetic.
    //
    // Writing to `detectionRadiusOverride` rather than to the derived value, so Reset means something:
    // clearing the override hands the system back to the rule that puts the ring a margin beyond its
    // outermost orbit, whatever that orbit becomes later.
    // ============================================================================================
    void BuildDetectionEditor(Transform p, StarSystemData sys)
    {
        Header(p, "DETECTION THRESHOLD (DEV)");
        var card = Card(p);
        Note(card, "How close one of your ships has to come before this system stops being black spheres. " +
                   "Shown as the amber ring while Dev Mode is on.");

        float natural = SystemPresence.NaturalDetectionRadius(sys);
        float current = SystemPresence.DetectionRadius(sys);

        // The range is anchored on what this system would choose for itself, so the slider is useful on a
        // tight red dwarf and on a system whose outermost world orbits ten times further out.
        UIFactory.LabeledSlider(card, "Radius", natural * 0.25f, natural * 3f, current,
            v => sys.detectionRadiusOverride = v, "F0");

        Stat(card, "Default for this system", () => $"{natural:F0}");
        UIFactory.Button(card, "Reset to default", () => { sys.detectionRadiusOverride = 0f; Rebuild(); }, 24);
    }

    // ===== System-wide orbit ring visibility =====

    bool AnySystemRingOn()
    {
        foreach (var b in SystemBodies())
            if (b != null && b.parentBody == null && b.showRing) return true;
        return false;
    }

    void ToggleSystemOrbits()
    {
        bool show = !AnySystemRingOn();
        foreach (var b in SystemBodies())
        {
            if (b == null) continue;
            SetBodyRing(b, show);
            if (b.moons != null) foreach (var m in b.moons) SetBodyRing(m, show);
        }
    }

    static void SetBodyRing(CelestialBody b, bool show)
    {
        if (b == null) return;
        b.showRing = show;
        if (b.visualObject != null)
        {
            var oc = b.visualObject.GetComponent<OrbitController>();
            if (oc != null) oc.SetRingVisible(show);
        }
    }

    // ===== Dev star editor (per-sun, tabbed for bound clusters) =====

    // The suns the editor can act on: a bound cluster's individual members (ordered to match their A/B/C
    // NAMES — i.e. by name, which was assigned most-massive-first at generation), or the lone star. Ordering
    // by name rather than live mass keeps "Sun A" pointing at the star actually named "…A" even after a dev
    // edits masses around, so the tabs never disagree with the map labels.
    List<StarData> EditableSuns()
    {
        if (target.system != null && target.system.stars != null && target.system.stars.Count > 0)
        {
            var list = new List<StarData>(target.system.stars);
            list.Sort((a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
            return list;
        }
        var one = new List<StarData>();
        if (target.star != null) one.Add(target.star);
        return one;
    }

    // The sun the sliders currently drive.
    StarData EditSun()
    {
        var suns = EditableSuns();
        if (suns.Count == 0) return target.star;
        editSunIndex = Mathf.Clamp(editSunIndex, 0, suns.Count - 1);
        return suns[editSunIndex];
    }

    void BuildStarEditor(Transform p, StarData combined)
    {
        var suns = EditableSuns();
        editSunIndex = Mathf.Clamp(editSunIndex, 0, Mathf.Max(0, suns.Count - 1));

        Header(p, "STAR EDITOR (Dev)");

        // A tab per sun for a bound cluster — edit each one individually, live. A single star has no tabs.
        if (suns.Count > 1)
        {
            Note(p, "Bound cluster — edit each sun on its own tab. Growing one won't clip its partner; the " +
                    "cluster re-spaces live.");
            var tabsGo = UIFactory.NewUI(p, "SunTabs");
            UIFactory.AddLayout(tabsGo, 26);
            var htabs = tabsGo.AddComponent<HorizontalLayoutGroup>();
            htabs.spacing = 4; htabs.childControlWidth = true; htabs.childControlHeight = true;
            htabs.childForceExpandWidth = true; htabs.childForceExpandHeight = true;
            for (int i = 0; i < suns.Count; i++)
            {
                int idx = i;
                string tag = i < 3 ? ((char)('A' + i)).ToString() : (i + 1).ToString();
                var tb = UIFactory.Button(tabsGo.transform, $"Sun {tag}", () => { editSunIndex = idx; lastSig = null; }, 22);
                var colors = tb.colors;
                colors.normalColor = idx == editSunIndex ? UITheme.ButtonActive : UITheme.ButtonBg;
                colors.highlightedColor = colors.normalColor;
                colors.selectedColor = colors.normalColor;
                tb.colors = colors;
            }
        }

        var s = suns.Count > 0 ? suns[editSunIndex] : combined;

        Note(p, "Size, mass and density are linked: move size or mass and density follows; move density and " +
                "mass follows. Changing mass re-times this system's planets.");
        // Ranges span the real generated extremes: an O star runs ~30-46 solar masses and ~6-7 density, so
        // the old 20/6 caps clamped it — opening the editor showed a wrong (pinned) value that would have
        // shrunk the star the moment you touched it. These cover every class with headroom to push further.
        var card = Card(p);
        // 45, not 30: stars render 1.5x larger since 2026-10-09 and the biggest O-types now pass 30.
        starSizeS    = UIFactory.LabeledSlider(card, "Size (render scale)", 1f, 45f, Mathf.Clamp(s.visualScale, 1f, 45f), ApplyStarSize, "F1");
        starMassS    = UIFactory.LabeledSlider(card, "Mass (solar)", 0.1f, 50f, Mathf.Clamp(s.mass, 0.1f, 50f), ApplyStarMass, "F2");
        starDensityS = UIFactory.LabeledSlider(card, "Density", 0.05f, 10f, Mathf.Clamp(s.density, 0.05f, 10f), ApplyStarDensity, "F2");

        Header(p, "STAR LIGHT (Dev)");
        var lcard = Card(p);
        starIntS = UIFactory.LabeledSlider(lcard, "Light intensity", 0f, 4f, Mathf.Clamp(s.lightIntensity, 0f, 4f), ApplyStarIntensity, "F2");
        starRS   = UIFactory.LabeledSlider(lcard, "Light Red",   0f, 1f, Mathf.Clamp01(s.color.r), _ => ApplyStarColor(), "F2");
        starGS   = UIFactory.LabeledSlider(lcard, "Light Green", 0f, 1f, Mathf.Clamp01(s.color.g), _ => ApplyStarColor(), "F2");
        starBS   = UIFactory.LabeledSlider(lcard, "Light Blue",  0f, 1f, Mathf.Clamp01(s.color.b), _ => ApplyStarColor(), "F2");
    }

    void ApplyStarSize(float v)
    {
        if (starSuppress) return;
        var s = EditSun(); if (s == null) return;
        s.visualScale = v;
        s.density = StarDatabase.DensityOf(s.mass, v);
        // The corona is re-fitted per member, not just re-parented: its clamp is a function of the star's
        // radius, so a resized star needs a recomputed halo or the clamp is silently bypassed.
        foreach (var t in StarInteraction.MembersOf(s))
        {
            if (t == null) continue;
            t.localScale = Vector3.one * v;
            RefreshCorona(t, s);
        }
        SetSliderQuiet(starDensityS, s.density);
        RelayoutCluster();       // a grown sun re-spaces so it can't clip its partner
        RecombineAndRetime();    // combined size/HZ/cluster reach may have shifted
    }

    void ApplyStarMass(float v)
    {
        if (starSuppress) return;
        var s = EditSun(); if (s == null) return;
        s.mass = v;
        s.density = StarDatabase.DensityOf(v, s.visualScale);
        SetSliderQuiet(starDensityS, s.density);
        RelayoutCluster();       // barycenter shifts with mass — the heavier sun rides the closer circle
        RecombineAndRetime();
    }

    void ApplyStarDensity(float v)
    {
        if (starSuppress) return;
        var s = EditSun(); if (s == null) return;
        s.density = v;
        s.mass = StarDatabase.MassFrom(v, s.visualScale);
        SetSliderQuiet(starMassS, s.mass);
        RelayoutCluster();
        RecombineAndRetime();
    }

    void ApplyStarIntensity(float v)
    {
        if (starSuppress) return;
        var s = EditSun(); if (s == null) return;
        s.lightIntensity = v;
        ApplyStarLight(s);
    }

    void ApplyStarColor()
    {
        if (starSuppress) return;
        var s = EditSun(); if (s == null) return;
        if (starRS == null || starGS == null || starBS == null) return;
        s.color = new Color(starRS.value, starGS.value, starBS.value);
        ApplyStarLight(s);
    }

    // Push ONE sun's colour and intensity onto its own material (glow) and point light — its sisters are
    // left alone. Divides the light by the system's sun count so a cluster isn't over-lit, matching
    // SystemVisualizer.CreateStarVisual.
    void ApplyStarLight(StarData s)
    {
        if (s == null) return;
        int n = (target.system != null && target.system.stars != null && target.system.stars.Count > 0)
            ? target.system.stars.Count : 1;
        float emK = StarDatabase.EmissionStrength(s);   // glow tracks intensity, so the slider is visible
        foreach (var t in StarInteraction.MembersOf(s))
        {
            if (t == null) continue;
            var rend = t.GetComponent<Renderer>();
            if (rend != null)
            {
                rend.material.color = s.color;
                rend.material.EnableKeyword("_EMISSION");
                rend.material.SetColor("_EmissionColor", s.color * emK);
            }
            var light = t.GetComponentInChildren<Light>();
            if (light != null) { light.color = s.color; light.intensity = s.lightIntensity / Mathf.Max(1, n); }

            RefreshCorona(t, s);
        }
    }

    /// Re-fit the corona halo to a star the editor just changed.
    ///
    /// The halo is a CHILD of the star transform, so it inherits visualScale — which means a fixed
    /// multiple grows in absolute world units as the star grows. StarDatabase.CoronaScale exists to clamp
    /// that so the halo can never reach the innermost orbit, and the Size slider was walking straight
    /// past it: dragging a K dwarf from 4.8 to 30 kept the scale computed for 4.8 and swelled the halo to
    /// a 23-unit radius, exactly the "the star's glow ate its own planets" bug the clamp was added for.
    ///
    /// Colour and alpha are re-applied here too, so the intensity and RGB sliders move the halo with the
    /// star instead of leaving it at whatever it was generated with.
    static void RefreshCorona(Transform starT, StarData s)
    {
        if (starT == null || s == null) return;

        var corona = starT.Find("Corona");
        if (corona == null) return;

        corona.localScale = Vector3.one * StarDatabase.CoronaScale(s);

        var cr = corona.GetComponent<Renderer>();
        if (cr != null)
            SpaceMaterials.ApplyColor(cr.material,
                new Color(s.color.r, s.color.g, s.color.b, StarDatabase.CoronaAlpha(s)));
    }

    // Recompute the COMBINED cluster data in place from the current per-sun stats (mass/light/HZ/cluster
    // reach), then re-time the planets, which orbit that combined mass. In place so target.star and every
    // body.hostStar reference stays valid. No-op for a single star (combined already IS the star).
    void RecombineAndRetime()
    {
        RecombineInPlace(target.star, EditableSuns());
        RecomputePlanetSpeeds();
    }

    static void RecombineInPlace(StarData combined, List<StarData> stars)
    {
        if (combined == null || stars == null || stars.Count == 0) return;
        // A single star IS the combined star — but an edit to its luminosity still moves its zone, which
        // this used to skip, leaving the ring where the old luminosity put it.
        if (stars.Count == 1) StarDatabase.ApplyZone(combined);
        else StarDatabase.Recombine(combined, stars);
        // The drawn band follows the edit immediately.
        if (SystemContext.Zone != null) SystemContext.Zone.Refresh();
    }

    // Re-space the suns of a bound cluster after a size/mass edit so nothing clips and the heavier sun rides
    // the closer circle — the same StarCluster layout the renderer used, pushed onto the live orbits.
    void RelayoutCluster()
    {
        var sys = target.system;
        if (sys == null || sys.stars == null || sys.stars.Count <= 1) return;
        var layout = StarCluster.Layout(sys.stars);

        if (layout.hasPair && sys.pivot != null)
        {
            var pb = sys.pivot.Find("PairBarycenter");
            var pbc = pb != null ? pb.GetComponent<OrbitController>() : null;
            if (pbc != null) { pbc.SetRadius(layout.pairRadius); pbc.SetSpeed(layout.pairSpeed); }
        }

        int count = Mathf.Min(sys.stars.Count, layout.orbits.Length);
        for (int i = 0; i < count; i++)
        {
            var o = layout.orbits[i];
            foreach (var t in StarInteraction.MembersOf(sys.stars[i]))
            {
                var oc = t != null ? t.GetComponent<OrbitController>() : null;
                if (oc != null) { oc.SetRadius(o.radius); oc.SetSpeed(o.speed); }
            }
        }
    }

    // Re-time every planet after the star's mass changed — orbital speed follows sqrt(mass)/radius.
    // Moons orbit their planet's mass, not the star's, so they're left alone.
    void RecomputePlanetSpeeds()
    {
        var s = target.star;
        if (s == null || target.system == null || target.system.bodies == null) return;
        foreach (var b in target.system.bodies)
        {
            if (b == null || b.parentBody != null) continue;
            float sp = OrbitalMechanics.PlanetAngularSpeed(s, b.orbitRadius);
            b.orbitSpeed = sp;
            if (b.visualObject != null)
            {
                var oc = b.visualObject.GetComponent<OrbitController>();
                if (oc != null) oc.SetSpeed(sp);
            }
        }
    }

    // Move a linked slider to `value` without letting its onChanged callback fire back into another
    // Apply — the value is already derived, so re-deriving from it would be circular.
    void SetSliderQuiet(Slider s, float value)
    {
        if (s == null) return;
        starSuppress = true;
        s.value = Mathf.Clamp(value, s.minValue, s.maxValue);
        starSuppress = false;
    }

    // Plain-language description of a bound cluster — deliberately does NOT make the single-star claims
    // StarProse does (which are about ONE star of a given type), since a cluster's worlds live by the
    // combined light of several different suns.
    static string ClusterProse(StarData combined, int count, bool fog = false)
    {
        string kind = count >= 3 ? "ternary" : "binary";
        var sb = new System.Text.StringBuilder();
        sb.Append($"A {kind} system — {count} suns bound by gravity, circling their shared centre of mass. ");
        // Unexplored: the suns can be seen from afar, their band and their worlds cannot.
        if (fog) { sb.Append("Nobody has been close enough to say what orbits them."); return sb.ToString(); }
        sb.Append("Its worlds orbit the whole cluster and are lit and warmed by the <b>combined</b> light of every sun");
        if (combined != null && combined.hasHabitableZone)
            sb.Append($", which sets a habitable band from {combined.hzInner:F1} to {combined.hzOuter:F1}. ");
        else
            sb.Append(" — too fierce and unsteady to hold a stable habitable band. ");
        sb.Append("Each sun is its own star with its own type, colour and mass — listed individually below.");
        return sb.ToString();
    }

    // Why this star matters, in plain language rather than a table.
    /// What an unexplored system's figures read (see BuildStarOverview).
    const string FogUnknown = "<color=#7F8C9B>Unknown</color>";

    static string StarProse(StarData s, bool fog = false)
    {
        if (s.isBlackHole)
            return "A black hole. No light, no habitable band, no world here will ever be settled by anything that needs a sun — but the physics around it is worth studying, and the gravity well is a landmark.";

        var parts = new List<string>();
        switch (s.type)
        {
            case StarType.O: parts.Add("A blue supergiant: monstrously hot, blindingly bright, and short-lived. It burns too fiercely and dies too young for life to get started around it."); break;
            case StarType.B: parts.Add("A blue-white giant — enormously luminous and violent, with a lifespan too short for a biosphere to form."); break;
            case StarType.A: parts.Add("A hot white star. Bright and fast-burning, with a habitable band pushed well out past its inner worlds."); break;
            case StarType.F: parts.Add("A yellow-white star, hotter and brighter than our sun, with a comfortably wide habitable band."); break;
            case StarType.G: parts.Add("A yellow main-sequence star — the familiar, forgiving kind. Stable, long-lived, and kind to worlds in its band."); break;
            case StarType.K: parts.Add("An orange dwarf: cooler and dimmer than our sun but astonishingly long-lived. Its habitable band sits close in, and it will stay put for billions of years."); break;
            case StarType.M: parts.Add("A red dwarf — dim, cool, and effectively immortal. Its habitable band hugs the star, so worlds there are usually tidally locked."); break;
        }
        // Unexplored: the kind of star is visible from afar; its band and its worlds are not.
        if (fog) { parts.Add("Nobody has been close enough to say what orbits it."); return string.Join(" ", parts); }
        if (!s.hasHabitableZone) parts.Add("It has no stable habitable zone at all — anything here must be terraformed or built from scratch.");
        else if (s.hzInner < 6f) parts.Add("Its habitable band sits very close in, so worlds in it tend to be tidally locked and need their rotation fixed.");
        if (s.starCount > 1) parts.Add($"It is not alone: {s.starCount} stars orbit each other here, and its habitable zone is set by the hottest of them.");
        return string.Join(" ", parts);
    }

    // The habitable band, read through the CURRENT SPECIES — the whole point being that it moves.
    void BuildStarZone(Transform p)
    {
        ClearStarThumbs();
        var s = target.star;
        var sp = SpeciesManager.Current;

        Header(p, "THE HABITABLE BAND");
        if (VisibilityService.Unexplored(target.system))
        {
            Note(p, "Unknown — this system is unexplored. Its band and the worlds in it are charted once a ship arrives or your sensors reach it.");
            return;
        }
        // A star with no liquid-water zone (an O or B giant) still has a band for each race (2026-12-15):
        // its light still falls off with distance. Only a black hole has none for anyone.
        bool speciesBand = sp != null && Habitability.GetZone(s, sp, out _, out _);
        if (!s.hasHabitableZone)
        {
            UIFactory.WrapText(p, "<color=#FF7A6E>This star has no stable habitable zone.</color>", UITheme.SmallSize, UITheme.Bad);
            Note(p, "Its worlds can still be mined, studied and — with enough engineering — built on. They just won't ever be naturally livable.");
            if (!speciesBand) return;
        }

        var card = Card(p);
        if (s.hasHabitableZone) Stat(card, "Liquid-water band", () => $"{s.hzInner:F1} – {s.hzOuter:F1}");
        Stat(card, $"Band for {sp.name}", () =>
            Habitability.GetZone(s, sp, out float inner, out float outer)
                ? $"<color=#4DFF6E>{inner:F1} – {outer:F1}</color>"
                : "none");
        // Where the band sits, and why (2026-12-15): the species' comfortable temperature (ClimateScale)
        // decides how far out it lies, the star's brightness how far that is in units.
        ClimateScale.BandCelsius(sp, out float coldC, out float hotC);
        Habitability.ZoneRel(sp, out float relIn, out float relOut);
        string where = relOut <= StarDatabase.HzInnerRel + 0.01f ? "inside the liquid-water band, close to the star"
                     : relIn >= StarDatabase.HzOuterRel - 0.01f ? "beyond the liquid-water band, far from the star"
                     : relIn >= 0.85f ? "in the outer part of the liquid-water band"
                     : relOut <= 1.4f ? "in the inner part of the liquid-water band"
                     : "across the liquid-water band";
        Note(card, $"{sp.name} are comfortable on {TempWord(sp.idealTemp)} worlds, {coldC:0} to {hotC:0} °C, so their band sits {where}. " +
                   $"Their tolerance ({sp.tolerance:0.00}×) sets how wide it is; a brighter star pushes it further out and widens it, " +
                   "a dimmer one pulls it close and narrows it.");

        Header(p, "WHICH WORLDS SIT IN IT");
        var bodies = SystemBodies();
        if (bodies.Count == 0) { Note(p, "No known bodies orbit this star."); return; }

        foreach (var b in bodies)
        {
            if (b.parentBody != null) continue;   // moons follow their planet
            var cap = b;
            StarWorldRow(p, cap, () =>
            {
                bool inZone = Habitability.InZone(s, SpeciesManager.Current, cap.distanceFromStar);
                string mark = inZone ? "<color=#4DFF6E>• in band</color>" : "<color=#9FB4C8>· outside</color>";
                return $"{mark}  <b>{cap.name}</b>  <size=10><color=#9FB4C8>{TerraformDiagnosis.Pretty(cap)} · " +
                       $"distance {cap.distanceFromStar:F1} · hab <color={Habitability.ScoreColorHex(cap.habitability)}>{cap.habitability:F0}%</color></color></size>";
            });
        }
    }

    static string TempWord(float idealTemp)
        => idealTemp > 0.7f ? "scorching" : idealTemp > 0.55f ? "warm" : idealTemp < 0.3f ? "frigid" : idealTemp < 0.45f ? "cool" : "temperate";

    void BuildStarWorlds(Transform p)
    {
        ClearStarThumbs();
        Header(p, "WORLDS OF THIS SYSTEM");
        if (VisibilityService.Unexplored(target.system))
        {
            Note(p, "Unknown — this system is unexplored. Send a ship into it, or bring it inside your sensor range, to see what orbits its star.");
            return;
        }
        var bodies = SystemBodies();
        if (bodies.Count == 0) { Note(p, "No known bodies orbit this star."); return; }

        foreach (var b in bodies)
        {
            if (b.parentBody != null) continue;
            var cap = b;
            StarWorldRow(p, cap, () =>
            {
                string owner = cap.owner != null
                    ? $"<color=#{ColorUtility.ToHtmlStringRGB(FactionManager.OwnerColor(cap.owner))}>{FactionManager.OwnerLabel(cap.owner)}</color>"
                    : "<color=#9FB4C8>unclaimed</color>";
                string surveyed = cap.Surveyed ? "" : $"  <color=#FFBF4D>(unsurveyed — {cap.explorationProgress * 100f:F0}%)</color>";
                int moons = cap.moons != null ? cap.moons.Count : 0;
                int ships = cap.units != null ? cap.units.Count : 0;
                return $"<b>{cap.name}</b>{surveyed}\n" +
                       $"<size=10><color=#9FB4C8>{TerraformDiagnosis.Pretty(cap)} · {owner} · " +
                       $"hab <color={Habitability.ScoreColorHex(cap.habitability)}>{cap.habitability:F0}%</color> · " +
                       $"{moons} moon(s) · {ships} ship(s)</color></size>";
            });
        }
    }

    // The bodies belonging to this star: the focused system's own list when we have it, otherwise the
    // current system context.
    List<CelestialBody> SystemBodies()
    {
        if (target.system != null && target.system.bodies != null) return target.system.bodies;
        return SystemContext.Bodies ?? new List<CelestialBody>();
    }
}

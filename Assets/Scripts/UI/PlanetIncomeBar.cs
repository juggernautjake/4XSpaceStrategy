using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// THE PLANET INCOME BAR (2026-12-18, docs/decisions-2026-12-18b.md "Planet income bar").
///
/// A second strip directly under the HUD's empire income strip (GameHUD), built to look the same, shown
/// only while the surface view is down on one of your settled worlds (SurfaceCamera, a world of yours
/// with at least one city). It reads THAT world's books — stock against storage and the net rate per
/// resource, the same figures and the same green "+" / red "-" as the empire strip, which is these
/// worlds added together (WorldEconomy.Empire).
///
/// Clicking it drops down one row per city on the world (CityLogistics): what that city's district
/// makes — every building counts toward its nearest city, exactly as the economy assigns them — and a
/// last row for the world-wide bills no single city owns (the people's drinking water, the factories'
/// metal while something is building, terraforming).
///
/// POPULATION (2026-12-18b, docs/population.md): the bar opens with the world's people and a growth arrow
/// (Population.Arrow: births - losses + migration, per day); hovering it explains every growth factor and
/// the staffing (Population.Explain). Each city row shows its share of the people (Population.OfCity).
///
/// Cheap: the figures are recomputed twice a second while it is showing, and nothing at all runs while
/// it is hidden beyond one visibility test.
public class PlanetIncomeBar : MonoBehaviour
{
    public static PlanetIncomeBar Instance { get; private set; }

    const float Refresh = 0.5f;

    RectTransform bar, drop;
    TMP_Text barText;
    readonly List<TMP_Text> rows = new List<TMP_Text>();
    CelestialBody shownFor;
    bool open;
    float nextRefresh;

    /// Built by GameHUD.Build, beside the strip it copies. `stripColor` / `outlineColor` are the strip's own.
    public static void Create(Transform canvas, Color stripColor, Color outlineColor)
    {
        if (Instance != null) return;
        var go = new GameObject("PlanetIncomeBar");
        go.transform.SetParent(canvas, false);
        Instance = go.AddComponent<PlanetIncomeBar>();
        Instance.Build(canvas, stripColor, outlineColor);
    }

    void Build(Transform canvas, Color stripColor, Color outlineColor)
    {
        // ---- The bar: the HUD strip's twin, one strip lower ----
        var strip = UIFactory.Panel(canvas, "PlanetIncomeStrip", stripColor);
        bar = strip.rectTransform;
        bar.anchorMin = bar.anchorMax = new Vector2(0.5f, 1f);
        bar.pivot = new Vector2(0.5f, 1f);
        bar.anchoredPosition = new Vector2(0, -(40f + GameHUD.StatusStripHeight + 2f));
        bar.sizeDelta = new Vector2(600, GameHUD.StatusStripHeight);
        var ol = strip.gameObject.AddComponent<Outline>();
        ol.effectColor = outlineColor;
        ol.effectDistance = new Vector2(1f, -1f);
        var h = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.padding = new RectOffset(16, 16, 2, 2);
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        h.childAlignment = TextAnchor.MiddleCenter;
        var fit = strip.gameObject.AddComponent<ContentSizeFitter>();
        fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

        barText = UIFactory.Text(strip.transform, "", UITheme.SmallSize + 1, UITheme.SubText, TextAlignmentOptions.Center);
        barText.textWrappingMode = TextWrappingModes.NoWrap;
        var tle = barText.gameObject.AddComponent<LayoutElement>();
        tle.minWidth = 420;

        // The whole strip is the toggle. Colours are left alone (no ColorBlock tint — see UIFactory.Button).
        var btn = strip.gameObject.AddComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        btn.targetGraphic = strip;
        btn.onClick.AddListener(() => { SimpleAudio.Instance?.PlayClick(); open = !open; nextRefresh = 0f; });
        strip.gameObject.AddComponent<ButtonHoverSound>();
        // A live tip (2026-12-18b): the income note, then why the population is doing what it is.
        var tip = strip.gameObject.AddComponent<LiveHoverTip>();
        tip.text = () => shownFor == null ? null
            : "<color=#9FB4C8>This world's own income: stock / storage and net per day. Click for each city.</color>\n\n"
              + Population.Explain(shownFor);

        // ---- The drop-down: one row per city ----
        var dbg = UIFactory.Panel(canvas, "PlanetIncomeCities", new Color(stripColor.r, stripColor.g, stripColor.b, 0.96f));
        drop = dbg.rectTransform;
        drop.anchorMin = drop.anchorMax = new Vector2(0.5f, 1f);
        drop.pivot = new Vector2(0.5f, 1f);
        drop.anchoredPosition = new Vector2(0, -(40f + 2f * GameHUD.StatusStripHeight + 4f));
        drop.sizeDelta = new Vector2(600, 40);
        var dol = dbg.gameObject.AddComponent<Outline>();
        dol.effectColor = outlineColor;
        dol.effectDistance = new Vector2(1f, -1f);
        var v = dbg.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(12, 12, 6, 6); v.spacing = 2;
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        var dfit = dbg.gameObject.AddComponent<ContentSizeFitter>();
        dfit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        dfit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        bar.gameObject.SetActive(false);
        drop.gameObject.SetActive(false);
    }

    /// The world the bar is about right now, or null when it should be hidden.
    static CelestialBody Subject()
    {
        if (!SurfaceCamera.Active) return null;
        var b = SurfaceCamera.Body;
        if (b == null || b.owner != FactionManager.Player || b.owner == null) return null;
        if (HomeworldOnboarding.Choosing) return null;
        return CityLogistics.CitiesOf(b).Count > 0 ? b : null;
    }

    void Update()
    {
        var b = Subject();
        bool show = b != null;
        if (bar.gameObject.activeSelf != show) bar.gameObject.SetActive(show);
        if (!show)
        {
            if (drop.gameObject.activeSelf) drop.gameObject.SetActive(false);
            shownFor = null;
            return;
        }
        if (b != shownFor) { shownFor = b; nextRefresh = 0f; }
        if (drop.gameObject.activeSelf != open) drop.gameObject.SetActive(open);
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + Refresh;
        Fill(b);
    }

    // ---- the figures --------------------------------------------------------------------------------

    void Fill(CelestialBody b)
    {
        var k = WorldEconomy.Of(b);
        var cities = CityLogistics.CitiesOf(b);
        float research = k.research * TechEffects.ResearchRateMult;

        var sb = new StringBuilder();
        sb.Append("<b>").Append(b.name).Append("</b>   ");
        sb.Append(ResourceIcons.Tag(ResourceKind.Population)).Append(Population.Short(b.population))
          .Append(" <size=10>").Append(Population.Arrow(b)).Append("</size>   ");
        sb.Append(One(b, ResourceType.Metal, k.metal - k.metalUpkeep)).Append("   ");
        sb.Append(One(b, ResourceType.Energy, k.EnergyNet)).Append("   ");
        sb.Append(One(b, ResourceType.Water, k.water - k.waterUpkeep)).Append("   ");
        sb.Append(One(b, ResourceType.Food, k.foodBanked));
        if (research > 0.005f)
            sb.Append("   ").Append(ResourceIcons.Tag(ResourceKind.Research))
              .Append("<color=#4DFF6E>+").Append(research.ToString("0.0")).Append("</color><size=10>/day</size>");
        sb.Append("   <size=10><color=#9FB4C8>").Append(cities.Count).Append(cities.Count == 1 ? " city " : " cities ")
          .Append(open ? "[hide]" : "[show]").Append("</color></size>");
        barText.text = sb.ToString();

        if (open) FillCities(b, cities, k);
    }

    /// "[icon] 812/5000 +1.2" — GameHUD's own format, for this world's stock and storage.
    static string One(CelestialBody b, ResourceType t, float net)
    {
        WorldEconomy.Stored(b, t, out float held, out float cap);
        string icon = ResourceIcons.Tag(ResourceIcons.Of(t));
        string rate = Mathf.Abs(net) < 0.05f ? ""
            : net > 0f ? $" <size=10><color=#4DFF6E>+{net:0.0}</color></size>"
                       : $" <size=10><color=#FF6659>{net:0.0}</color></size>";
        bool full = cap > 0f && held >= cap - 0.01f;
        return full
            ? $"{icon}<color=#FFBF4D>{held:F0}/{cap:F0} FULL</color>{rate}"
            : $"{icon}{held:F0}<size=10><color=#7C8CA0>/{cap:F0}</color></size>{rate}";
    }

    class CityBooks
    {
        public float metal, water, research, energyMade, energyUsed, food;
    }

    readonly Dictionary<CityLogistics.City, CityBooks> per = new Dictionary<CityLogistics.City, CityBooks>();

    void FillCities(CelestialBody b, List<CityLogistics.City> cities, WorldEconomy.Books world)
    {
        per.Clear();
        foreach (var c in cities) per[c] = new CityBooks();
        // A city's seat counts toward itself; everything else toward its district (nearest city).
        var seatOf = new Dictionary<PlacedBuilding, CityLogistics.City>();
        foreach (var c in cities) if (c.building != null) seatOf[c.building] = c;

        var sum = new CityBooks();
        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p?.Info == null) continue;
            if (!seatOf.TryGetValue(p, out var city)) city = CityLogistics.DistrictOf(b, p);
            if (city == null || !per.TryGetValue(city, out var cb)) continue;
            float m = SurfaceOutput.Metal(b, p), w = SurfaceOutput.Water(b, p);
            float r = SurfaceOutput.Research(b, p) * TechEffects.ResearchRateMult, e = SurfaceOutput.Energy(b, p);
            float u = p.Info.powerDraw > 0f && PowerGrid.NetOf(b, p) != null ? PowerGrid.DrawOf(b, p) : 0f;
            float f = Carrying.FoodOf(b, p);
            cb.metal += m; cb.water += w; cb.research += r; cb.energyMade += e; cb.energyUsed += u; cb.food += f;
            sum.metal += m; sum.water += w; sum.energyUsed += u;
        }

        // Name the cities: "Town 1", "Town 2" when a world has several of one kind.
        var kinds = new Dictionary<string, int>();
        foreach (var c in cities) { kinds.TryGetValue(c.Name, out int n); kinds[c.Name] = n + 1; }
        var seen = new Dictionary<string, int>();

        int row = 0;
        foreach (var c in cities)
        {
            var cb = per[c];
            seen.TryGetValue(c.Name, out int at); seen[c.Name] = ++at;
            string name = kinds[c.Name] > 1 ? $"{c.Name} {at}" : c.Name;
            var sb = new StringBuilder();
            sb.Append("<b>").Append(name).Append("</b>");
            if (c.isCapital) sb.Append(" <size=10><color=#FFD75A>seat</color></size>");
            sb.Append("   ").Append(ResourceIcons.Tag(ResourceKind.Population))
              .Append(Population.ShortF(Population.OfCity(b, c))).Append("   ");
            Flow(sb, ResourceKind.Metal, cb.metal);
            Flow(sb, ResourceKind.Energy, cb.energyMade - cb.energyUsed);
            Flow(sb, ResourceKind.Water, cb.water);
            if (cb.food > 0.05f) sb.Append(ResourceIcons.Tag(ResourceKind.Food)).Append("<color=#4DFF6E>feeds ").Append(cb.food.ToString("0")).Append("</color>   ");
            if (cb.research > 0.005f) Flow(sb, ResourceKind.Research, cb.research);
            SetRow(row++, sb.ToString());
        }

        // The bills no city owns, so the rows add up to the bar above.
        float metalUp = world.metalUpkeep, waterUp = world.waterUpkeep;
        float energyElse = (world.energyUsed - sum.energyUsed);   // terraforming
        if (metalUp > 0.05f || waterUp > 0.05f || energyElse > 0.05f)
        {
            var sb = new StringBuilder("<color=#9FB4C8>World upkeep</color> <size=10><color=#7E8B9C>(drinking water, factories, terraforming)</color></size>   ");
            if (metalUp > 0.05f) sb.Append(ResourceIcons.Cost(ResourceKind.Metal, metalUp, "0.0")).Append("   ");
            if (energyElse > 0.05f) sb.Append(ResourceIcons.Cost(ResourceKind.Energy, energyElse, "0.0")).Append("   ");
            if (waterUp > 0.05f) sb.Append(ResourceIcons.Cost(ResourceKind.Water, waterUp, "0.0")).Append("   ");
            SetRow(row++, sb.ToString());
        }
        SetRow(row++, $"<size=10><color=#9FB4C8>Workforce: {Workforce.Line(b)}</color></size>");
        SetRow(row++, "<size=10><color=#7E8B9C>Per day. Every building counts toward its nearest city; people live where its housing is.</color></size>");
        for (int i = row; i < rows.Count; i++) if (rows[i].gameObject.activeSelf) rows[i].gameObject.SetActive(false);
    }

    static void Flow(StringBuilder sb, ResourceKind k, float v)
    {
        if (Mathf.Abs(v) < 0.05f) return;
        sb.Append(v > 0f ? ResourceIcons.Gain(k, v, "0.0") : ResourceIcons.Cost(k, -v, "0.0")).Append("   ");
    }

    /// Rows are kept and re-used rather than rebuilt, so the list does not flicker twice a second.
    void SetRow(int i, string text)
    {
        while (rows.Count <= i)
        {
            var t = UIFactory.Text(drop, "", UITheme.SmallSize + 1, UITheme.Text, TextAlignmentOptions.Left);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            var le = t.gameObject.AddComponent<LayoutElement>();
            le.minHeight = 20; le.minWidth = 420;
            rows.Add(t);
        }
        var r = rows[i];
        if (!r.gameObject.activeSelf) r.gameObject.SetActive(true);
        if (r.text != text) r.text = text;
    }

    /// The race accent on both outlines (GameHUD.ApplyRaceAccent re-tints its own strip the same way).
    public void SetAccent(Color outline)
    {
        if (bar != null) { var o = bar.GetComponent<Outline>(); if (o != null) o.effectColor = outline; }
        if (drop != null) { var o = drop.GetComponent<Outline>(); if (o != null) o.effectColor = outline; }
    }

    void OnDestroy() { if (Instance == this) Instance = null; }
}

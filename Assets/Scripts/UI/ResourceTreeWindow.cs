using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// THE RESOURCE CHAIN (2026-12-23, docs/cities-resource-tree.md)
//
// A Star-Ruler-2-style export tree rooted at the empire total:
//
//   Empire  →  System  →  Planet  →  City
//
// Every node shows its per-resource income (net, per day) and what it is holding, and the numbers roll
// up so a mining city visibly feeds its planet, its system and the empire. City numbers live in the tree
// itself — never behind another menu, never more than the one expand it already is (the tree opens fully
// unfolded). Clicking a node flies the camera to the matching map view: System → the solar system,
// Planet → the planet, City → that city on the world surface.
//
// Data: EconomyTree.Get(). UI: the shared clean window chrome (UIFactory / UITheme).
// ============================================================================================
public class ResourceTreeWindow : MonoBehaviour
{
    public static ResourceTreeWindow Instance;

    GameObject root;
    RectTransform list;
    TMP_Text titleText;
    readonly HashSet<string> collapsed = new HashSet<string>();
    float nextBuild;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("ResourceTreeWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<ResourceTreeWindow>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Resource Chain", new Vector2(560, 620), out root, out titleText);
        root.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, 0);

        // Column legend across the top.
        var head = UIFactory.NewUI(content, "Legend");
        var hrt = head.GetComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1);
        hrt.sizeDelta = new Vector2(-16, 22); hrt.anchoredPosition = new Vector2(0, -6);
        var legend = UIFactory.Text(head.transform, Legend(), UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Left);
        var lrt = legend.rectTransform; UIFactory.Stretch(lrt);

        var holder = UIFactory.NewUI(content, "Holder").GetComponent<RectTransform>();
        UIFactory.Stretch(holder, 0, 0, 32, 10);
        UIFactory.ScrollView(holder, out list);
        var vlg = list.GetComponent<VerticalLayoutGroup>();
        if (vlg != null) { vlg.spacing = 3; vlg.padding = new RectOffset(8, 8, 6, 6); vlg.childForceExpandHeight = false; }

        root.SetActive(false);
    }

    static string Legend()
    {
        var sb = new StringBuilder("Income per day · then stored.  ");
        for (int t = 0; t < 4; t++) sb.Append(ResourceIcons.Tag(ResourceIcons.Of((ResourceType)t))).Append(EconomyTree.SlotNames[t]).Append("  ");
        sb.Append(ResourceIcons.Tag(ResourceKind.Research)).Append("Research");
        return sb.ToString();
    }

    public void Toggle()
    {
        if (root == null) return;
        bool show = !root.activeSelf;
        root.SetActive(show);
        if (show) { nextBuild = 0f; root.GetComponent<RectTransform>().SetAsLastSibling(); }
    }

    void Update()
    {
        if (root == null || !root.activeSelf) return;
        if (Time.unscaledTime < nextBuild) return;
        nextBuild = Time.unscaledTime + 0.5f;
        Rebuild();
    }

    void Rebuild()
    {
        for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);
        var tree = EconomyTree.Get();
        if (tree == null) return;
        Emit(tree, 0, "E");
    }

    void Emit(EconomyTree.Node node, int depth, string path)
    {
        Row(node, depth, path);
        if (node.children.Count == 0 || collapsed.Contains(path)) return;
        int i = 0;
        foreach (var c in node.children)
            Emit(c, depth + 1, path + "/" + (i++) + c.label);
    }

    void Row(EconomyTree.Node node, int depth, string path)
    {
        bool hasKids = node.children.Count > 0;
        var panel = UIFactory.Panel(list, "Row", RowColor(node.kind));
        UIFactory.AddLayout(panel.gameObject, RowHeight(node.kind), RowHeight(node.kind));
        var hl = panel.gameObject.AddComponent<HorizontalLayoutGroup>();
        hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = false; hl.childForceExpandHeight = true;
        hl.spacing = 4;
        hl.padding = new RectOffset(6 + depth * 16, 8, 2, 2);

        // Fold toggle (or a spacer to keep columns aligned).
        if (hasKids)
        {
            var fold = UIFactory.Button(panel.transform, collapsed.Contains(path) ? "+" : "\u2013", () => {   // +/en-dash: LiberationSans SDF lacks the triangle glyphs (they render as boxes)
                if (!collapsed.Remove(path)) collapsed.Add(path);
                nextBuild = 0f;
            }, RowHeight(node.kind) - 4);
            UIFactory.AddLayout(fold.gameObject, 22, 22);
            var ft = fold.GetComponentInChildren<TMP_Text>(); if (ft != null) ft.fontSize = UITheme.SmallSize;
        }
        else
        {
            var sp = UIFactory.NewUI(panel.transform, "sp"); UIFactory.AddLayout(sp, 22, 22);
        }

        // Label — clicking it flies the camera there.
        var labelBtn = UIFactory.Button(panel.transform, Label(node), () => Navigate(node), RowHeight(node.kind) - 4);
        var le = UIFactory.Ensure<LayoutElement>(labelBtn.gameObject); le.flexibleWidth = 1f; le.minWidth = 150f;
        var lt = labelBtn.GetComponentInChildren<TMP_Text>();
        if (lt != null) { lt.alignment = TextAlignmentOptions.Left; lt.fontSize = FontFor(node.kind); lt.margin = new Vector4(8, 0, 4, 0); }
        var img = labelBtn.GetComponent<Image>(); if (img != null) img.color = new Color(0, 0, 0, 0);   // flat, no block
        UIFactory.Tooltip(labelBtn.gameObject, NavHint(node));

        // Income + stored, right-aligned.
        var readout = UIFactory.Text(panel.transform, Readout(node), UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Right);
        var re = UIFactory.Ensure<LayoutElement>(readout.gameObject); re.flexibleWidth = 2f; re.minWidth = 230f;
        readout.textWrappingMode = TextWrappingModes.NoWrap;
        readout.overflowMode = TextOverflowModes.Overflow;
    }

    static string Label(EconomyTree.Node node)
    {
        string name = node.label;
        if (node.isCapital) name += " <size=85%><color=#" + ColorUtility.ToHtmlStringRGB(UITheme.Accent) + ">(capital)</color></size>";
        string tag = node.kind switch
        {
            EconomyTree.Kind.Empire => "EMPIRE",
            EconomyTree.Kind.System => "SYSTEM",
            EconomyTree.Kind.Planet => "PLANET",
            _ => "CITY",
        };
        return $"<size=70%><color=#{ColorUtility.ToHtmlStringRGB(UITheme.AccentDim)}>{tag}</color></size>  <b>{name}</b>";
    }

    // income (coloured +/-) then, dim, what it holds against its ceiling.
    static string Readout(EconomyTree.Node node)
    {
        var sb = new StringBuilder();
        for (int t = 0; t < EconomyTree.Count; t++)
        {
            if (Mathf.Abs(node.income[t]) < 0.05f) continue;
            var kind = t < 4 ? ResourceIcons.Of((ResourceType)t) : ResourceKind.Research;
            sb.Append(ResourceIcons.Tag(kind)).Append(WorldEconomy.Signed(node.income[t], "0.0")).Append("  ");
        }
        if (sb.Length == 0) sb.Append("<color=#9FB4C8>—</color>  ");
        sb.Append("\n<size=90%><color=#9FB4C8>held ");
        bool any = false;
        for (int t = 0; t < 4; t++)
        {
            if (node.stored[t] < 0.5f) continue;
            var kind = ResourceIcons.Of((ResourceType)t);
            sb.Append(ResourceIcons.Tag(kind)).Append(node.stored[t].ToString("0")).Append(' ');
            any = true;
        }
        if (!any) sb.Append("nothing ");
        if (node.storageCap > 0.5f) sb.Append("/ ").Append(node.storageCap.ToString("0")).Append(" cap");
        sb.Append("</color></size>");

        // Third line (2026-12-23): people + their net change, then the gross upkeep the income line nets out.
        // Cities show only their slice of the world's people; growth and upkeep live at the world and above.
        bool city = node.kind == EconomyTree.Kind.City;
        bool showUp = HasUpkeep(node);
        if (node.population > 0.01f || showUp)
        {
            sb.Append("\n<size=85%>");
            if (node.population > 0.01f)
            {
                sb.Append("<color=#C9D6E6>pop ").Append(Population.ShortF(node.population));
                if (!city && node.popCap > 0.01f) sb.Append(" / ").Append(Population.ShortF(node.popCap));
                sb.Append("</color>");
                if (!city) sb.Append("  ").Append(GrowthTag(node.popGrowth));
            }
            if (showUp)
            {
                sb.Append("<color=#9FB4C8>  · upkeep ");
                for (int t = 0; t < 4; t++)
                {
                    if (node.upkeep[t] < 0.05f) continue;
                    sb.Append(ResourceIcons.Tag(ResourceIcons.Of((ResourceType)t))).Append(node.upkeep[t].ToString("0.0")).Append(' ');
                }
                sb.Append("</color>");
            }
            sb.Append("</size>");
        }
        return sb.ToString();
    }

    static bool HasUpkeep(EconomyTree.Node n)
    {
        for (int t = 0; t < 4; t++) if (n.upkeep[t] > 0.05f) return true;
        return false;
    }

    // Glyph-safe growth tag (coloured +/- per day), avoiding the triangle glyphs LiberationSans SDF lacks.
    static string GrowthTag(float perDay)
    {
        if (perDay > 0.005f) return $"<color=#4DFF6E>+{Population.ShortF(perDay)}/day</color>";
        if (perDay < -0.005f) return $"<color=#FF6659>-{Population.ShortF(-perDay)}/day</color>";
        return "<color=#9FB4C8>steady</color>";
    }

    static Color RowColor(EconomyTree.Kind k) => k switch
    {
        EconomyTree.Kind.Empire => UITheme.HeaderBg,
        EconomyTree.Kind.System => new Color(0.11f, 0.17f, 0.25f, 0.92f),
        EconomyTree.Kind.Planet => UITheme.RowBg,
        _ => new Color(0.08f, 0.11f, 0.16f, 0.80f),
    };

    static float RowHeight(EconomyTree.Kind k) => k == EconomyTree.Kind.City ? 54f : 58f;   // taller: rows now carry a third (people + upkeep) line
    static int FontFor(EconomyTree.Kind k) => k == EconomyTree.Kind.Empire ? UITheme.HeaderSize : UITheme.BodySize;

    static string NavHint(EconomyTree.Node node) => node.kind switch
    {
        EconomyTree.Kind.Empire => "View the whole galaxy.",
        EconomyTree.Kind.System => "Fly to this solar system.",
        EconomyTree.Kind.Planet => "Fly to this planet.",
        _ => "Land on this city's world surface.",
    };

    // ---- Phase 2: click a node, the camera goes there ----
    void Navigate(EconomyTree.Node node)
    {
        var cam = CameraController.Instance;
        switch (node.kind)
        {
            case EconomyTree.Kind.Empire:
                cam?.ViewWholeGalaxy();
                break;
            case EconomyTree.Kind.System:
                if (node.system != null) { GameManager.Instance?.SetFocus(node.system); cam?.ViewSystem(); }
                break;
            case EconomyTree.Kind.Planet:
                if (node.system != null) GameManager.Instance?.SetFocus(node.system);
                var tf = node.body != null && node.body.visualObject != null ? node.body.visualObject.transform : null;
                if (tf != null && cam != null) cam.FocusAndZoom(tf, Mathf.Max(1, node.body.surfaceSize), true);
                else cam?.ViewSystem();
                break;
            case EconomyTree.Kind.City:
                if (node.body != null && SurfaceCamera.CanLand(node.body)) SurfaceCamera.Enter(node.body);
                else if (node.body != null && node.body.visualObject != null) cam?.FocusAndZoom(node.body.visualObject.transform, Mathf.Max(1, node.body.surfaceSize), true);
                break;
        }
    }
}

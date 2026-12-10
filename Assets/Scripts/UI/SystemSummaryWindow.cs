using System.Collections.Generic;
using System.Text;
using UnityEngine;
using TMPro;

// Opens when you click a system marker in the galaxy view. Lists the system's star and planets, and
// offers a "Go to system" button that flies the camera into that system and restores the detailed view.
public class SystemSummaryWindow : MonoBehaviour
{
    public static SystemSummaryWindow Instance;

    GameObject root;
    TMP_Text titleText, bodyText;
    StarSystemData system;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("SystemSummaryWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<SystemSummaryWindow>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "System", new Vector2(420, 460), out root, out titleText);
        root.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;
        // No layout group on `content`: the holder below is placed by its own anchors (stretched, 42px
        // clear at the bottom for the button). A VerticalLayoutGroup here overrode those anchors and, as
        // the holder reports no preferred height, collapsed the whole scrolling list to zero.

        var holder = UIFactory.NewUI(content, "Holder").GetComponent<RectTransform>();
        UIFactory.Stretch(holder, 0, 0, 0, 42);
        UIFactory.ScrollView(holder, out RectTransform col);
        bodyText = UIFactory.Label(col, "", UITheme.SmallSize, UITheme.Text, 40);
        bodyText.alignment = TextAlignmentOptions.TopLeft;

        var go = UIFactory.Button(content, "Go to system", GoTo, 34);
        UIFactory.HoverTint(go);   // built once, never rebuilt
        var grt = go.GetComponent<RectTransform>();
        grt.anchorMin = new Vector2(0, 0); grt.anchorMax = new Vector2(1, 0); grt.pivot = new Vector2(0.5f, 0);
        grt.sizeDelta = new Vector2(-8, 34); grt.anchoredPosition = new Vector2(0, 4);
        go.GetComponent<UnityEngine.UI.LayoutElement>().ignoreLayout = true;

        root.SetActive(false);
    }

    /// Close if the system on show is no longer in the galaxy.
    ///
    /// A window can outlive its subject now that systems can be deleted (GalaxyTrash). Left open it
    /// keeps reporting a system that does not exist, and its "Go to system" button flies the camera to
    /// the empty coordinates where it used to be.
    public void HideIfGone()
    {
        if (system == null) return;
        var g = SystemContext.Galaxy;
        if (g != null && !g.systems.Contains(system)) Hide();
    }

    /// Close the window. Needed because a double-click on a system proxy opens the full Overview instead,
    /// and leaving this one stacked behind it would show the same system twice.
    public void Hide()
    {
        if (root != null) root.SetActive(false);
    }

    public void Show(StarSystemData sys)
    {
        if (sys == null) return;
        system = sys;
        titleText.text = sys.name;

        var sb = new StringBuilder();
        var star = sys.combinedStar;
        string starDesc = sys.isBlackHole ? "Black hole" : StarDatabase.SystemClass(star);
        sb.AppendLine($"<b>{starDesc}</b>");

        // Mass: each sun listed by its own NAME (A/B/C, ordered to match), with the combined total — or the
        // single star's mass.
        var suns = sys.stars;
        if (!sys.isBlackHole && suns != null && suns.Count > 1)
        {
            var ordered = new List<StarData>(suns);
            ordered.Sort((a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
            float total = 0f;
            foreach (var sun in ordered)
            {
                if (sun == null) continue;
                total += sun.mass;
                sb.AppendLine($"<color=#9FB4C8>{sun.name}:</color> {sun.type}-type · {sun.mass:F2} solar masses");
            }
            sb.AppendLine($"<color=#9FB4C8>Total mass:</color> <b>{total:F2}</b> solar masses");
        }
        else if (star != null)
            sb.AppendLine($"<color=#9FB4C8>Mass:</color> {star.mass:F2} solar masses");

        // THE SYSTEM FOG OF WAR (2026-12-09): an unexplored system is its star and nothing else — who holds
        // it, how many worlds it has and what they are all wait for a ship (or sensors) to get there.
        bool fog = VisibilityService.Unexplored(sys);

        string sysOwner = fog ? "<color=#7F8C9B>Unknown</color>"
                        : sys.owner == FactionManager.Player ? "<color=#4DFF6E>Your empire</color>"
                        : sys.owner != null ? $"<color=#FF9A5C>{FactionManager.OwnerName(sys.owner)}</color>"
                        : "Unclaimed";
        sb.AppendLine($"<color=#9FB4C8>Owner:</color> {sysOwner}");
        string civ = fog ? null : FactionAI.Describe(sys.owner);
        if (civ != null) sb.AppendLine($"<size=11><color=#9FB4C8>{civ}</color></size>");
        if (fog)
        {
            sb.AppendLine("Planets: <color=#7F8C9B>Unknown</color>\n");
            sb.AppendLine("<color=#C8A060>Unexplored</color> — send a ship into this system, or bring it inside your sensor range, to reveal its worlds.");
        }
        else sb.AppendLine($"Planets: {sys.bodies.Count}\n");

        for (int i = 0; i < sys.bodies.Count && !fog; i++)
        {
            var b = sys.bodies[i];
            string owner = b.owner == FactionManager.Player ? "  <color=#4DFF6E>(yours)</color>"
                : (b.owner != null ? $"  <color=#FF9A5C>({FactionManager.OwnerName(b.owner)})</color>" : "");
            string known = b.Surveyed || b.Visited ? $"{b.type}" : "<color=#9FB4C8>unexplored</color>";
            sb.AppendLine($"• <b>{b.name}</b> — {known}{owner}" + (b.moons.Count > 0 ? $"  <size=11><color=#8FA4BE>({b.moons.Count} moon{(b.moons.Count > 1 ? "s" : "")})</color></size>" : ""));
        }

        bodyText.text = sb.ToString();
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
    }

    void GoTo()
    {
        if (system == null) return;
        CameraController.Instance?.JumpTo(system.galaxyPosition, 140f);
        root.SetActive(false);
    }
}

using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Dev Mode: every ship thumbnail at once — one row per hull class, one column per civilization, and
// the 2D fallback silhouette in the last column — so the whole set can be checked by eye. Opened from
// the Sandbox ("Ship thumbnails"). Hover any picture for its tooltip. "Re-render" drops the cache.
public class ShipThumbnailGallery : MonoBehaviour
{
    static ShipThumbnailGallery instance;

    GameObject root;
    RectTransform list;
    TMP_Text status;
    bool filled;
    float nextStatus;

    const float Cell = 76f;

    public static void Toggle(Transform parent)
    {
        if (instance == null)
        {
            if (parent == null) return;
            var go = new GameObject("ShipThumbnailGallery");
            go.transform.SetParent(parent, false);
            instance = go.AddComponent<ShipThumbnailGallery>();
            instance.Build(parent);
            instance.Show();
            return;
        }
        if (instance.root.activeSelf) instance.root.SetActive(false);
        else instance.Show();
    }

    void Build(Transform parent)
    {
        int cols = ShipThumbnails.CivCount + 1;
        var content = UIFactory.Window(parent, "Ship Thumbnails (Dev)", new Vector2(150f + cols * (Cell + 6f) + 60f, 760f), out root, out _);
        UIFactory.ScrollView(content, out list);
        GameMode.OnChanged += OnModeChanged;
        root.SetActive(false);
    }

    void OnDestroy() { GameMode.OnChanged -= OnModeChanged; }
    void OnModeChanged() { if (!GameMode.DevMode && root != null) root.SetActive(false); }

    void Show()
    {
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
        if (!filled) Fill();
    }

    void Fill()
    {
        filled = true;
        int civs = ShipThumbnails.CivCount;

        var top = Row(30f);
        var btn = UIFactory.Button(top, "Re-render all", ShipThumbnails.Invalidate, 26f);
        var ble = btn.GetComponent<LayoutElement>(); ble.preferredWidth = 130f; ble.flexibleWidth = 0f;
        status = UIFactory.Text(top, "", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Left);
        UIFactory.Ensure<LayoutElement>(status.gameObject).flexibleWidth = 1f;

        // Column heads: each civilization, then the 2D fallback.
        var head = Row(22f);
        Label(head, "", 150f);
        for (int c = 0; c < civs; c++) Label(head, $"<b>{ShipThumbnails.CivName(c)}</b>", Cell);
        Label(head, "<b>2D</b>", Cell);

        foreach (UnitType t in System.Enum.GetValues(typeof(UnitType)))
        {
            var row = Row(Cell);
            Label(row, ShipThumbnails.TypeName(t), 150f);
            for (int c = 0; c < civs; c++) ShipThumbnails.Icon(row, t, c, Cell, ShipThumbnails.Tip(t, c, true));
            ShipThumbnails.Icon(row, t, ShipThumbnails.SilhouetteCiv, Cell,
                ShipThumbnails.Tip(t, -1, false) + "\n<size=10><color=#9FB4C8>2D fallback silhouette</color></size>");
        }
    }

    Transform Row(float height)
    {
        var row = UIFactory.NewUI(list, "Row");
        UIFactory.AddLayout(row, height, height);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 6f; h.childAlignment = TextAnchor.MiddleLeft;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = false;
        return row.transform;
    }

    static void Label(Transform parent, string text, float width)
    {
        var t = UIFactory.Text(parent, text, UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Center);
        var le = UIFactory.Ensure<LayoutElement>(t.gameObject);
        le.preferredWidth = width; le.minWidth = width; le.flexibleWidth = 0f;
    }

    void Update()
    {
        if (status == null || root == null || !root.activeSelf || Time.unscaledTime < nextStatus) return;
        nextStatus = Time.unscaledTime + 0.25f;
        int n = ShipThumbnails.Pending;
        status.text = n > 0 ? $"Rendering… {n} to go" : "All rendered. Hover a picture for its tooltip.";
    }
}

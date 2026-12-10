using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// A small right-click popup menu. Shows a list of labelled actions at the cursor and closes when an
// option is chosen or the user clicks elsewhere.
public class ContextMenu : MonoBehaviour
{
    public static ContextMenu Instance;

    public class Option
    {
        public string label; public Action action; public bool enabled;
        public Option(string label, Action action, bool enabled = true) { this.label = label; this.action = action; this.enabled = enabled; }
    }

    GameObject root;
    RectTransform panel;
    RectTransform list;
    bool justOpened;

    public static void Create(Transform canvas)
    {
        if (Instance != null) return;
        var go = new GameObject("ContextMenu");
        go.transform.SetParent(canvas, false);
        Instance = go.AddComponent<ContextMenu>();
        Instance.Build(canvas);
    }

    void Build(Transform canvas)
    {
        var img = UIFactory.Panel(canvas, "ContextMenu", new Color(0.08f, 0.12f, 0.18f, 0.98f));
        root = img.gameObject;
        panel = img.rectTransform;
        panel.pivot = new Vector2(0f, 1f);
        panel.sizeDelta = new Vector2(190, 10);
        var outline = img.gameObject.AddComponent<Outline>();
        outline.effectColor = UITheme.Accent;

        var fitter = img.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        list = img.rectTransform;
        var vlg = img.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(4, 4, 4, 4); vlg.spacing = 3;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;

        root.SetActive(false);
    }

    public void Show(Vector2 screenPos, List<Option> options)
    {
        // Deactivate as well as destroy: Destroy is deferred to end of frame, and the on-screen clamp
        // below measures the menu NOW — the old rows must already be out of the layout.
        for (int i = list.childCount - 1; i >= 0; i--)
        {
            var old = list.GetChild(i).gameObject;
            old.SetActive(false);
            Destroy(old);
        }

        foreach (var o in options)
        {
            var captured = o;
            var btn = UIFactory.Button(list, o.label, () => { Hide(); captured.action?.Invoke(); }, 28);
            btn.interactable = o.enabled;
            UIFactory.HoverTint(btn);   // built once per opening, never rebuilt under the cursor
        }

        root.SetActive(true);
        panel.SetAsLastSibling();

        // Keep the whole menu on screen: open it up and/or to the left of the cursor when a right-click
        // near the bottom or right edge would otherwise put options out of reach.
        LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
        var cv = panel.GetComponentInParent<Canvas>();
        float sf = cv != null && cv.scaleFactor > 0f ? cv.scaleFactor : 1f;
        Vector2 sz = panel.rect.size * sf;
        float px = screenPos.x, py = screenPos.y;
        if (px + sz.x > Screen.width - 4f) px = Mathf.Max(4f, px - sz.x);
        if (py - sz.y < 4f) py = Mathf.Min(Screen.height - 4f, py + sz.y);
        panel.position = new Vector3(px, py, 0);
        justOpened = true;   // don't let the opening click immediately close it
    }

    public void Hide() { if (root != null) root.SetActive(false); }

    public bool IsOpen => root != null && root.activeSelf;

    void Update()
    {
        if (root == null || !root.activeSelf) return;
        if (justOpened) { justOpened = false; return; }
        if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
        {
            if (!RectTransformUtility.RectangleContainsScreenPoint(panel, Input.mousePosition, null))
            {
                Hide();
                // Dismissed without choosing: the lock-on ring the right-click put up promised an order
                // that was never given, so it goes too. (Choosing an option goes through the button's own
                // Hide, which leaves the ring up to mark the order.) A right-click that dismisses one menu
                // and opens the next re-shows the ring for the new spot — that menu's Show sets justOpened.
                if (TargetIndicator.Instance != null) TargetIndicator.Instance.Hide();
            }
        }
    }
}

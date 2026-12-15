using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

// FULL-SCREEN WINDOWS (2026-12-14, Jacob: "make the ship editor a full screen interface ... it should
// automatically take up the full screen, but also be resizable. There should be a full screen button").
//
// A ▢ button in a window's title bar (left of the X), and a double-click on the title bar, toggle between
// filling the whole screen and the window it was before. Filling is done by WindowFit itself (its
// fillScreen flag), so the one component that keeps windows on screen also keeps a full-screen one
// filling it when the resolution changes, with no second rule to fight it.
// Dragging the title bar or the resize grip of a full-screen window turns it back into a normal window
// at the new position or size: the player has taken hold of it, so it is no longer "full screen".
public class WindowMaximise : MonoBehaviour, IPointerClickHandler
{
    RectTransform rt;
    WindowFit fit;
    TMP_Text glyph;
    Vector2 restoreSize, restorePos;
    Vector2 filledSize, filledPos;

    public bool Maximised => fit != null && fit.fillScreen;

    /// Give a UIFactory.Window root the button and the double-click; optionally start it full-screen.
    public static WindowMaximise Add(GameObject root, bool startMaximised)
    {
        if (root == null) return null;
        var bar = root.transform.Find("TitleBar") as RectTransform;
        if (bar == null) return null;
        var m = bar.gameObject.AddComponent<WindowMaximise>();
        m.rt = root.GetComponent<RectTransform>();
        m.fit = root.GetComponent<WindowFit>();
        var b = UIFactory.Button(bar, "▢", m.Toggle);
        var brt = b.GetComponent<RectTransform>();
        brt.anchorMin = brt.anchorMax = new Vector2(1, 0.5f);
        brt.pivot = new Vector2(1, 0.5f); brt.sizeDelta = new Vector2(30, 26);
        brt.anchoredPosition = new Vector2(-38, 0);
        m.glyph = b.GetComponentInChildren<TMP_Text>();
        UIFactory.HoverTint(b);
        UIFactory.Tooltip(b.gameObject, "Full screen / window (or double-click the title bar). Drag the corner grip to resize.");
        if (startMaximised) m.Maximise();
        return m;
    }

    public void Toggle() { if (Maximised) Restore(); else Maximise(); }

    public void Maximise()
    {
        if (rt == null || fit == null || Maximised) return;
        restoreSize = rt.sizeDelta; restorePos = rt.anchoredPosition;
        fit.fillScreen = true;
        fit.Fit();
        filledSize = rt.sizeDelta; filledPos = rt.anchoredPosition;
        SetGlyph();
    }

    public void Restore()
    {
        if (rt == null || fit == null || !Maximised) return;
        fit.fillScreen = false;
        rt.sizeDelta = restoreSize; rt.anchoredPosition = restorePos;
        fit.Fit();
        SetGlyph();
    }

    void SetGlyph() { if (glyph != null) glyph.text = Maximised ? "❐" : "▢"; }

    public void OnPointerClick(PointerEventData e)
    {
        if (e.button == PointerEventData.InputButton.Left && e.clickCount == 2) Toggle();
    }

    void LateUpdate()
    {
        if (!Maximised || rt == null) return;
        // WindowFit re-fills on a resolution change; remember what it filled to.
        if (fit.FilledThisFrame) { filledSize = rt.sizeDelta; filledPos = rt.anchoredPosition; return; }
        // Taken hold of (dragged or resized): a normal window again, where the player left it.
        if ((rt.sizeDelta - filledSize).sqrMagnitude > 1f || (rt.anchoredPosition - filledPos).sqrMagnitude > 1f)
        {
            fit.fillScreen = false;
            restoreSize = rt.sizeDelta; restorePos = rt.anchoredPosition;
            SetGlyph();
        }
    }
}

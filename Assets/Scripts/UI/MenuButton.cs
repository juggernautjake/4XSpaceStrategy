using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

// ============================================================================================
// A TITLE-SCREEN BUTTON (2026-12-14)
//
// The main menu's buttons were the game's ordinary 44px slabs, which made the title screen look like a
// settings dialog. These are borderless: an upper-case, letter-spaced label with a thin accent bar on its
// left. On hover (or keyboard selection) the bar thickens and brightens, a soft accent wash sweeps in
// behind the label, the label slides right and whitens, and a one-line hint fades in under it.
//
// Built once and never rebuilt (the menu is static), so a hover state is safe here — see UIFactory.Button
// for why the windows' buttons must not tint on hover. The animation runs in unscaled time (the menu holds
// timeScale at 0) and only while it is moving: an idle button costs nothing per frame.
// ============================================================================================
public class MenuButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler,
                          IPointerDownHandler, IPointerUpHandler
{
    RectTransform label, hint;
    TMP_Text labelText, hintText;
    Image bar, wash;
    Color accent;
    Vector2 labelHome, hintHome;

    float hover, hoverTarget;   // 0 resting .. 1 hovered
    float press;                // a quick dip on click
    bool pointerIn, selected;
    // Asleep when settled. NOT `enabled = false`: the EventSystem only sends pointer events to enabled
    // behaviours, so a sleeping button would never hear the cursor arrive.
    bool animating;

    static Texture2D washTex;
    static Sprite washSprite;

    public static Button Make(Transform parent, string text, string hintLine, Action onClick, bool danger,
                              float width, float height)
    {
        var go = UIFactory.NewUI(parent, "MenuButton_" + text);
        var rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(width, height);

        // Invisible but hit-testable: the whole row is the button, not just its letters.
        var hit = go.AddComponent<Image>();
        hit.color = new Color(1f, 1f, 1f, 0f);

        var btn = go.AddComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.navigation = new Navigation { mode = Navigation.Mode.Vertical };
        btn.onClick.AddListener(() => SimpleAudio.Instance?.PlayClick());
        if (onClick != null) btn.onClick.AddListener(() => onClick());
        go.AddComponent<ButtonHoverSound>();

        var fx = go.AddComponent<MenuButton>();
        fx.accent = danger ? UITheme.Bad : UITheme.Accent;

        fx.wash = UIFactory.Panel(go.transform, "Wash", new Color(fx.accent.r, fx.accent.g, fx.accent.b, 0f));
        fx.wash.sprite = WashSprite();
        fx.wash.raycastTarget = false;
        UIFactory.Stretch(fx.wash.rectTransform);

        fx.bar = UIFactory.Panel(go.transform, "Bar", fx.accent);
        fx.bar.raycastTarget = false;
        var brt = fx.bar.rectTransform;
        brt.anchorMin = new Vector2(0f, 0.18f); brt.anchorMax = new Vector2(0f, 0.82f);
        brt.pivot = new Vector2(0f, 0.5f);
        brt.sizeDelta = new Vector2(3f, 0f);
        brt.anchoredPosition = Vector2.zero;

        fx.labelText = UIFactory.Text(go.transform, text.ToUpperInvariant(), 27, UITheme.Text, TextAlignmentOptions.MidlineLeft);
        fx.labelText.characterSpacing = 7f;
        fx.labelText.fontStyle = FontStyles.Bold;
        fx.labelText.textWrappingMode = TextWrappingModes.NoWrap;
        fx.label = fx.labelText.rectTransform;
        UIFactory.Stretch(fx.label, 26f, 0f, 0f, 0f);
        fx.labelHome = fx.label.anchoredPosition;

        fx.hintText = UIFactory.Text(go.transform, hintLine ?? "", 14, UITheme.SubText, TextAlignmentOptions.BottomLeft);
        fx.hintText.textWrappingMode = TextWrappingModes.NoWrap;
        fx.hint = fx.hintText.rectTransform;
        UIFactory.Stretch(fx.hint, 42f, 0f, 0f, 3f);
        fx.hintHome = fx.hint.anchoredPosition;

        fx.Apply();
        return btn;
    }

    public void OnPointerEnter(PointerEventData e) { pointerIn = true; Retarget(); }
    public void OnPointerExit(PointerEventData e) { pointerIn = false; Retarget(); }
    public void OnSelect(BaseEventData e) { selected = true; Retarget(); }
    public void OnDeselect(BaseEventData e) { selected = false; Retarget(); }
    public void OnPointerDown(PointerEventData e) { press = 1f; animating = true; }
    public void OnPointerUp(PointerEventData e) { }

    void Retarget()
    {
        hoverTarget = pointerIn || selected ? 1f : 0f;
        animating = true;   // wake the animation
    }

    void OnDisable()
    {
        // Leaving the menu resets the look, so the next open never shows a stale hover.
        pointerIn = selected = false;
        hover = hoverTarget = 0f; press = 0f;
        Apply();
    }

    void Update()
    {
        if (!animating) return;
        float dt = Time.unscaledDeltaTime;
        hover = Mathf.MoveTowards(hover, hoverTarget, dt / 0.16f);
        press = Mathf.MoveTowards(press, 0f, dt / 0.22f);
        Apply();
        // Asleep once settled: no per-frame work for a resting button.
        if (hover == hoverTarget && press <= 0f) animating = false;
    }

    void Apply()
    {
        if (label == null) return;
        float k = hover * hover * (3f - 2f * hover);
        label.anchoredPosition = labelHome + new Vector2(14f * k - 4f * press, 7f * k);
        labelText.color = Color.Lerp(new Color(0.74f, 0.84f, 0.95f, 0.92f), Color.white, k);
        hint.anchoredPosition = hintHome + new Vector2(14f * k, 0f);
        hintText.color = new Color(UITheme.SubText.r, UITheme.SubText.g, UITheme.SubText.b, 0.85f * k);
        bar.rectTransform.sizeDelta = new Vector2(Mathf.Lerp(3f, 6f, k), 0f);
        bar.color = new Color(accent.r, accent.g, accent.b, Mathf.Lerp(0.55f, 1f, k));
        wash.color = new Color(accent.r, accent.g, accent.b, 0.30f * k + 0.25f * press);
    }

    /// A horizontal wash: strong at the bar, fading to nothing across the row.
    static Sprite WashSprite()
    {
        if (washSprite != null) return washSprite;
        const int W = 128;
        washTex = new Texture2D(W, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[W];
        for (int x = 0; x < W; x++)
        {
            float u = x / (float)(W - 1);
            float a = (1f - u) * (1f - u);
            px[x] = new Color32(255, 255, 255, (byte)(a * 255f));
        }
        washTex.SetPixels32(px);
        washTex.Apply(false, true);
        washSprite = Sprite.Create(washTex, new Rect(0, 0, W, 1), new Vector2(0.5f, 0.5f), 100f);
        return washSprite;
    }
}

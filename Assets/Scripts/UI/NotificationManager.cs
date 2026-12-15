using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Transient notifications plus a persistent history window.
// Clicking a notification (toast or history row) runs its action — used to jump the camera to a
// completed research site and show its report.
//
// RIGHT-HAND COLUMN (2026-12-14). "The notification stack covers the centre of the screen during play —
// five kill cards stacked down the middle over the action." Toasts were a 440-wide column at top centre,
// four deep, one card per kill. Now:
//   * they sit in a narrower column on the RIGHT, under the music strip, clear of the action;
//   * at most three are on screen (the oldest bows out early);
//   * a repeat MERGES into the card already showing instead of stacking: every "<unit> destroyed" of the
//     same kind (your losses / your kills) is one card with a ×N counter showing the latest, and an
//     identical title+kind repeat does the same. The merged card's life restarts, and it does not chime
//     again. The history window still lists every one.
//   * the "(click to dismiss)" line is gone (it said the obvious and cost a line per card); a card with an
//     action still says "click to view".
public class NotificationManager : MonoBehaviour
{
    public static NotificationManager Instance;

    class Entry { public string title, message, detail; public Action onClick; public NotifKind kind; }

    static Color KindColor(NotifKind k)
    {
        switch (k)
        {
            case NotifKind.Research: return new Color(0.55f, 0.8f, 1f);
            case NotifKind.Discovery: return UITheme.Good;
            case NotifKind.Danger: return UITheme.Bad;
            case NotifKind.Victory: return new Color(1f, 0.85f, 0.35f);
            case NotifKind.Defeat: return new Color(1f, 0.45f, 0.45f);
            case NotifKind.Ancient: return new Color(0.85f, 0.72f, 0.35f);   // Vael gold
            default: return UITheme.Accent;
        }
    }

    RectTransform toastContainer;
    GameObject historyRoot;
    RectTransform historyList;
    readonly List<Entry> history = new List<Entry>();

    public static void Create(Transform canvas)
    {
        if (Instance != null) return;
        var go = new GameObject("NotificationManager");
        go.transform.SetParent(canvas, false);
        Instance = go.AddComponent<NotificationManager>();
        Instance.Build(canvas);
    }

    void Build(Transform canvas)
    {
        // Toast column (top-RIGHT, 2026-12-14).
        var holder = UIFactory.NewUI(canvas, "Toasts").GetComponent<RectTransform>();
        holder.anchorMin = holder.anchorMax = new Vector2(1f, 1f);
        holder.pivot = new Vector2(1f, 1f);
        holder.sizeDelta = new Vector2(ToastWidth, 0);
        // Below the HUD bar (40), the resource strip / music strip under it (GameHUD.StatusStripHeight,
        // MusicPlayerUI sits at -40 on the right) and a small gap.
        holder.anchoredPosition = new Vector2(-8f, -(40f + GameHUD.StatusStripHeight + 10f));
        var vlg = holder.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 5; vlg.childAlignment = TextAnchor.UpperRight;
        vlg.childControlWidth = true; vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
        toastContainer = holder;

        // History window (hidden until opened).
        var content = UIFactory.Window(canvas, "Notifications", new Vector2(500, 470), out historyRoot, out _);
        historyRoot.GetComponent<RectTransform>().anchoredPosition = new Vector2(300, 0);
        var listHolder = UIFactory.NewUI(content, "Holder").GetComponent<RectTransform>();
        UIFactory.Stretch(listHolder);
        UIFactory.ScrollView(listHolder, out historyList);
        historyRoot.SetActive(false);
    }

    // message = short/simple line shown on the toast; detail = the fuller version shown when the
    // notification is expanded in the history (defaults to the simple message if not provided).
    public void Push(string title, string message, Action onClick, NotifKind kind = NotifKind.Info, string detail = null)
    {
        var e = new Entry { title = title, message = message, detail = string.IsNullOrEmpty(detail) ? message : detail, onClick = onClick, kind = kind };
        history.Insert(0, e);
        // A repeat joins the card already on screen (2026-12-14) — quietly.
        if (TryMerge(e)) { if (historyRoot != null && historyRoot.activeSelf) RefreshHistory(); return; }
        SimpleAudio.Instance?.PlayNotify(kind);
        SpawnToast(e);
        if (historyRoot != null && historyRoot.activeSelf) RefreshHistory();
    }

    // At most this many toasts on screen. A burst (a battle, a wave of survey reports) used to stack
    // toasts down the middle of the screen until they faded; now the oldest bows out early instead.
    const int MaxToasts = 3;
    const float ToastWidth = 330f;

    /// Which toasts a new one may merge into: every "... destroyed" of one kind, or the same title.
    static string MergeKey(Entry e)
    {
        if (string.IsNullOrEmpty(e.title)) return null;
        if (e.title.EndsWith(" destroyed", StringComparison.Ordinal)) return "destroyed|" + (int)e.kind;
        return e.title + "|" + (int)e.kind;
    }

    bool TryMerge(Entry e)
    {
        string key = MergeKey(e);
        if (key == null || toastContainer == null) return false;
        for (int i = toastContainer.childCount - 1; i >= 0; i--)
        {
            var t = toastContainer.GetChild(i).GetComponent<NotificationToast>();
            if (t == null || t.Leaving || t.mergeKey != key) continue;
            t.count++;
            t.click = e.onClick;
            if (t.titleText != null)
                t.titleText.text = $"<b>{e.title}</b>   <color=#FFFFFF><size=+2>×{t.count}</size></color>";
            if (t.messageText != null) t.messageText.text = e.message;
            t.Refresh();
            return true;
        }
        return false;
    }

    void SpawnToast(Entry e)
    {
        int live = 0;
        for (int i = 0; i < toastContainer.childCount; i++)
        {
            var t = toastContainer.GetChild(i).GetComponent<NotificationToast>();
            if (t != null && !t.Leaving) live++;
        }
        for (int i = 0; i < toastContainer.childCount && live >= MaxToasts; i++)
        {
            var t = toastContainer.GetChild(i).GetComponent<NotificationToast>();
            if (t == null || t.Leaving) continue;
            t.Leave();
            live--;
        }

        var panel = UIFactory.Panel(toastContainer, "Toast", new Color(0.08f, 0.13f, 0.20f, 0.97f));
        var outline = panel.gameObject.AddComponent<Outline>();
        outline.effectColor = KindColor(e.kind);
        var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;

        vlg.padding = new RectOffset(9, 9, 6, 6); vlg.spacing = 1;

        var toast = panel.gameObject.AddComponent<NotificationToast>();
        toast.life = 6.5f;
        toast.mergeKey = MergeKey(e);
        toast.click = e.onClick;

        var btn = panel.gameObject.AddComponent<Button>();
        btn.onClick.AddListener(() => { toast.click?.Invoke(); Destroy(panel.gameObject); });

        toast.titleText = UIFactory.WrapText(panel.transform, $"<b>{e.title}</b>", UITheme.BodySize, KindColor(e.kind));
        toast.messageText = UIFactory.WrapText(panel.transform, e.message, UITheme.SmallSize, UITheme.Text);
        if (e.onClick != null)
            UIFactory.WrapText(panel.transform, "<size=10><i>(click to view)</i></size>", UITheme.SmallSize, UITheme.SubText);
    }

    public void ToggleHistory()
    {
        bool show = !historyRoot.activeSelf;
        historyRoot.SetActive(show);
        if (show) { RefreshHistory(); historyRoot.GetComponent<RectTransform>().SetAsLastSibling(); }
    }

    void RefreshHistory()
    {
        for (int i = historyList.childCount - 1; i >= 0; i--) Destroy(historyList.GetChild(i).gameObject);
        if (history.Count == 0) { UIFactory.WrapText(historyList, "No notifications yet.", UITheme.SmallSize, UITheme.SubText); return; }

        foreach (var e in history)
        {
            var row = UIFactory.Panel(historyList, "Row", UITheme.RowBg);
            var fitter = row.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var vlg = row.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6); vlg.spacing = 2;
            vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;

            UIFactory.WrapText(row.transform, $"<b>{e.title}</b>", UITheme.SmallSize, KindColor(e.kind));
            UIFactory.WrapText(row.transform, e.message, UITheme.SmallSize, UITheme.Text);

            // The fuller detail, hidden until you expand the row.
            var detailText = UIFactory.WrapText(row.transform, e.detail, UITheme.SmallSize, UITheme.SubText);
            bool hasExtra = !string.IsNullOrEmpty(e.detail) && e.detail != e.message;
            detailText.gameObject.SetActive(false);

            var hint = UIFactory.WrapText(row.transform,
                (hasExtra ? "<size=10><i>(click for details" : "<size=10><i>(click") + (e.onClick != null ? " · locate)</i></size>" : ")</i></size>"),
                UITheme.SmallSize, UITheme.Accent);

            var btn = row.gameObject.AddComponent<Button>();
            var captured = e;
            var dt = detailText.gameObject;
            var hn = hint.gameObject;
            btn.onClick.AddListener(() =>
            {
                if (hasExtra && !dt.activeSelf) { dt.SetActive(true); hn.SetActive(false); }   // first click expands
                captured.onClick?.Invoke();                                                     // and/or locates
            });
        }
    }
}

// Auto-dismisses a toast after `life` seconds (real time). Fades and settles in, fades out at the end,
// and holds while the cursor is over it so it cannot vanish mid-read or out from under a click.
public class NotificationToast : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
{
    public float life = 6f;
    // Merging (2026-12-14, NotificationManager.TryMerge).
    public string mergeKey;
    public int count = 1;
    public System.Action click;
    public TMP_Text titleText, messageText;
    float age, shown;
    float leaveT = -1f;   // >= 0 once dismissed early (Leave)
    bool hovered;
    CanvasGroup cg;

    const float FadeIn = 0.2f;
    const float FadeOut = 1f;
    const float LeaveTime = 0.3f;

    public bool Leaving => leaveT >= 0f;

    /// Fade out now rather than at the end of its life (the stack is full).
    public void Leave() { if (leaveT < 0f) leaveT = 0f; }

    /// Another notification merged in: a full life again, and a small pulse to say so.
    public void Refresh()
    {
        age = 0f;
        transform.localScale = new Vector3(1.03f, 1.03f, 1f);
    }

    void Awake()
    {
        cg = gameObject.AddComponent<CanvasGroup>();
        cg.alpha = 0f;
        transform.localScale = new Vector3(0.96f, 0.96f, 1f);
    }

    public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e) { hovered = true; }
    public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) { hovered = false; }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        shown += dt;
        if (hovered && !Leaving) { if (age > life - FadeOut) age = life - FadeOut; }   // hold at full
        else age += dt;

        float k = Mathf.Clamp01(shown / FadeIn);
        float a = 1f - (1f - k) * (1f - k);
        float left = life - age;
        if (left < FadeOut) a = Mathf.Min(a, Mathf.Clamp01(left / FadeOut));
        if (Leaving)
        {
            leaveT += dt;
            a *= Mathf.Clamp01(1f - leaveT / LeaveTime);
            if (leaveT >= LeaveTime) { Destroy(gameObject); return; }
        }
        if (cg != null && cg.alpha != a) cg.alpha = a;
        if (transform.localScale.x != 1f)
        {
            float sc = k >= 1f
                ? Mathf.MoveTowards(transform.localScale.x, 1f, dt * 0.25f)   // a merge's pulse settling
                : Mathf.Lerp(0.96f, 1f, 1f - (1f - k) * (1f - k));
            transform.localScale = new Vector3(sc, sc, 1f);
        }
        if (age >= life) Destroy(gameObject);
    }
}

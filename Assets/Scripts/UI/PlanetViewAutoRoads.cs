using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// AUTO-ROADS IN THE PLANET VIEW (2026-12-14) — the per-world switch and the planned route
//
// Slot 6 of the toolbox column, "AR": auto-roads on or off for THIS world (AutoRoads.SetEnabled; the
// default comes from the Settings window). Framed while on. Its tooltip says what is planned.
//
// THE GHOST LINE: every road tile AutoRoads still means to build is a small faint dot on the map, and every
// road it means to upgrade to an Interstate a pale blue one, so the player sees what's coming before any of
// it is queued (once queued, the tile is an ordinary construction ghost). Its own layer under the
// placement ghost; rebuilt only when AutoRoads.PlanVersion changes (a plan, or a tile queued), at most a few
// times a second — never per frame. Not mirrored across the wrap seam (a planned dot there is simply not
// drawn twice).
//
// Kept out of PlanetViewWindow / PlanetViewToolbox on purpose: they are hooked by one call each
// (BuildToolbox -> BuildAutoRoadsToggle, TickToolbox -> TickAutoRoadsView).
// ============================================================================================
public partial class PlanetViewWindow
{
    const int AutoRoadSlot = 6;
    static readonly Color AutoRoadOn = new Color(0.95f, 0.80f, 0.45f);
    static readonly Color AutoRoadDot = new Color(1.00f, 0.92f, 0.70f, 0.55f);
    static readonly Color AutoRoadUpgradeDot = new Color(0.70f, 0.85f, 1.00f, 0.60f);

    TMP_Text autoRoadLabel;
    Image autoRoadFrame;
    RectTransform autoRoadLayer;
    CelestialBody autoRoadDrawnFor;
    int autoRoadDrawnVersion = int.MinValue;
    float autoRoadNextCheck;
    string autoRoadTip;
    readonly List<Vector2Int> autoRoadCells = new List<Vector2Int>();

    void BuildAutoRoadsToggle()
    {
        autoRoadLabel = ToolTextButton(AutoRoadSlot, "AR", Color.white, ToggleAutoRoads,
            "<b>Auto-roads</b>\nThis world lays its own roads between its cities and out to buildings past your Power Infrastructure, " +
            "and upgrades the busiest to Interstates once researched. Click to switch it on or off for this world.",
            out autoRoadFrame);
        autoRoadDrawnVersion = int.MinValue;
        autoRoadTip = null;
    }

    void ToggleAutoRoads()
    {
        if (body == null) return;
        if (body.owner != FactionManager.Player)
        {
            NotificationManager.Instance?.Push("Auto-roads", "Only your own worlds take orders.", null, NotifKind.Info);
            return;
        }
        bool on = !AutoRoads.Enabled(body);
        AutoRoads.SetEnabled(body, on);
        SimpleAudio.Instance?.PlayTick();
        NotificationManager.Instance?.Push("Auto-roads", on
            ? $"On for {body.name}: its cities will be joined by road as the money allows."
            : $"Off for {body.name}: roads are built only where you paint them. Auto-road sites still queued were cancelled and refunded.",
            null, NotifKind.Info);
        autoRoadNextCheck = 0f;
    }

    /// Per frame from TickToolbox, but the work is throttled: the frame, the tooltip and the ghost only
    /// change when the world or its plan does.
    void TickAutoRoadsView()
    {
        bool mine = body != null && body.owner == FactionManager.Player;
        bool on = mine && AutoRoads.Enabled(body);
        SetShortcutFrame(autoRoadFrame, on, AutoRoadOn);
        if (autoRoadLabel != null)
        {
            var want = on ? AutoRoadOn : (mine ? Color.white : new Color(1f, 1f, 1f, 0.35f));
            if (autoRoadLabel.color != want) autoRoadLabel.color = want;
        }

        if (Time.unscaledTime < autoRoadNextCheck && autoRoadDrawnFor == body) return;
        autoRoadNextCheck = Time.unscaledTime + 0.3f;

        if (autoRoadLabel != null && body != null)
        {
            string tip = "<b>Auto-roads</b>  (click to switch for this world)\n" +
                         (mine ? AutoRoads.Status(body) : "Only on your own worlds.");
            if (tip != autoRoadTip) { autoRoadTip = tip; UIFactory.Tooltip(autoRoadLabel.transform.parent.gameObject, tip); }
        }

        if (mapRT == null) return;
        int version = mine ? AutoRoads.PlanVersion(body) : -1;
        if (autoRoadLayer != null && autoRoadDrawnFor == body && autoRoadDrawnVersion == version) return;
        EnsureAutoRoadLayer();
        if (autoRoadLayer == null) return;
        for (int i = autoRoadLayer.childCount - 1; i >= 0; i--) Destroy(autoRoadLayer.GetChild(i).gameObject);
        autoRoadDrawnFor = body;
        autoRoadDrawnVersion = version;
        if (!on || body?.surface == null) return;

        AutoRoads.PlannedRoads(body, autoRoadCells);
        foreach (var c in autoRoadCells) AddAutoRoadDot(c, AutoRoadDot);
        AutoRoads.PlannedUpgrades(body, autoRoadCells);
        foreach (var c in autoRoadCells) AddAutoRoadDot(c, AutoRoadUpgradeDot);
    }

    void EnsureAutoRoadLayer()
    {
        if (autoRoadLayer != null || mapRT == null) return;
        autoRoadLayer = UIFactory.NewUI(mapRT, "AutoRoadPlan").GetComponent<RectTransform>();
        UIFactory.Stretch(autoRoadLayer);
        // Just under the placement ghost, so a held building always reads over the plan.
        if (ghostLayer != null && ghostLayer.parent == mapRT) autoRoadLayer.SetSiblingIndex(ghostLayer.GetSiblingIndex());
    }

    /// A dot in the middle of the cell, anchored in the map's normalised space so it scales with the zoom.
    void AddAutoRoadDot(Vector2Int c, Color col)
    {
        int w = body.surface.width, h = body.surface.height;
        var q = UIFactory.Panel(autoRoadLayer, "p", col);
        q.raycastTarget = false;
        var rt = q.rectTransform;
        rt.anchorMin = new Vector2((c.x + 0.36f) / w, (c.y + 0.36f) / h);
        rt.anchorMax = new Vector2((c.x + 0.64f) / w, (c.y + 0.64f) / h);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}

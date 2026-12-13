using System.Collections.Generic;
using UnityEngine;

// Handles "send fleet" targeting. When armed, it draws a dashed path from the fleet to the hovered
// destination's LIVE position (updating as the destination orbits) and shows the travel time.
// Hold SHIFT to instead preview the PREDICTED INTERCEPT — where the destination will actually be when
// the fleet arrives. Left-click a body to confirm; right-click or Esc to cancel.
public class FleetMovementController : MonoBehaviour
{
    public static FleetMovementController Instance;

    // Travel time comes from UnitManager.TravelTime — there is no local copy of the speed scale any
    // more. There used to be, with a "must match UnitManager" comment over it, and it matched right up
    // until the first relay station went up: the sim multiplies the scale by ShipUpgrades.SpeedMult,
    // which StationEffects raises with the relay network, and the preview did not. Every ETA quoted here
    // ran long from that point on, and by more the bigger the network got — the one number this
    // controller exists to show, wrong precisely for the players who had invested in going faster.
    static readonly KeyCode PredictKey = KeyCode.LeftShift;

    Camera cam;
    LineRenderer line;
    GameObject marker;
    List<Unit> fleet;
    bool targeting;

    public bool IsTargeting => targeting;

    public static void Create()
    {
        if (Instance != null) return;
        new GameObject("FleetMovementController").AddComponent<FleetMovementController>();
    }

    void Awake()
    {
        Instance = this;
        cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();

        var lineGo = new GameObject("PathLine");
        lineGo.transform.SetParent(transform, false);
        line = lineGo.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.widthMultiplier = 0.5f;
        line.numCapVertices = 2;
        line.material = new Material(Shader.Find("Sprites/Default")) { mainTexture = DashTexture() };
        line.textureMode = LineTextureMode.Tile;
        line.material.mainTextureScale = new Vector2(8f, 1f);
        line.startColor = line.endColor = new Color(0.6f, 0.85f, 1f, 0.9f);
        line.enabled = false;

        marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "InterceptMarker";
        var col = marker.GetComponent<Collider>(); if (col != null) Destroy(col);
        marker.transform.SetParent(transform, false);
        marker.transform.localScale = Vector3.one * 1.4f;
        var mr = marker.GetComponent<MeshRenderer>();
        mr.material = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.4f, 1f, 0.6f, 0.8f) };
        marker.SetActive(false);
    }

    public void Arm(List<Unit> selectedFleet)
    {
        if (selectedFleet == null || selectedFleet.Count == 0) return;
        fleet = new List<Unit>(selectedFleet);
        targeting = true;
        line.enabled = true;
    }

    public void Disarm()
    {
        targeting = false;
        line.enabled = false;
        marker.SetActive(false);
        TooltipManager.Instance.Hide();
    }

    static readonly PerfSection PerfUpdate = PerfProbe.Section("FleetMovementController.Update");   // PerfOverlay / Unity Profiler
    void Update()
    {
        using var perf = PerfUpdate.Measure();
        if (!targeting) { PassivePreview(); HandleRightClickMove(); return; }   // deselect handled by BoxSelectController
        if (cam == null) cam = Camera.main;
        if (cam == null || fleet == null || fleet.Count == 0) { Disarm(); return; }

        if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape)) { Disarm(); return; }

        Vector3 origin = FleetPos();
        CelestialBody hovered = RaycastBody();

        if (hovered == null) { line.enabled = false; marker.SetActive(false); return; }
        line.enabled = true;

        int slow = int.MaxValue;
        foreach (var u in fleet) slow = Mathf.Min(slow, Mathf.Max(1, u.Speed));

        Vector3 targetNow = BodyPos(hovered);
        float dist = Vector3.Distance(origin, targetNow);
        // Between the stars the trip is timed as the order will fly it (FtlTravel: the auto-picked method).
        var umA = UnitManager.Instance;
        FtlMethod armedMethod = FtlMethod.Sublight;
        float dur = umA != null ? umA.TripDays(fleet, targetNow, out armedMethod) : UnitManager.TravelTime(dist, slow);

        bool predict = Input.GetKey(PredictKey);
        Vector3 endPoint = targetNow;

        if (predict)
        {
            // Iterate: arrival time depends on where the target will be.
            var oc = hovered.visualObject != null ? hovered.visualObject.GetComponent<OrbitController>() : null;
            if (oc != null)
            {
                float t = dur;
                for (int i = 0; i < 3; i++)
                {
                    Vector3 p = oc.PredictWorldPosition(t);
                    t = umA != null ? umA.TripDays(fleet, p, out _) : UnitManager.TravelTime(Vector3.Distance(origin, p), slow);
                }
                endPoint = oc.PredictWorldPosition(t);
                dur = t;
            }
            marker.SetActive(true);
            marker.transform.position = endPoint;
        }
        else marker.SetActive(false);

        // Colour the path by whether the fleet can reach it (in-system range) and HOW it crosses between stars.
        bool reach = UnitManager.Instance == null || UnitManager.Instance.CanReachQuiet(fleet, UnitManager.Instance.WorldPos(hovered));
        line.startColor = line.endColor = PathColour(reach, fleet, targetNow, armedMethod);

        line.SetPosition(0, origin);
        line.SetPosition(1, endPoint);
        StylePath(origin, endPoint);

        if (Input.GetMouseButtonDown(0) &&
            !(UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()))
        {
            if (!reach)
            {
                string armedWhy = null;
                bool armedNoFtl = false;
                if (UnitManager.Instance != null) UnitManager.Instance.CanReach(fleet, UnitManager.Instance.WorldPos(hovered), out armedWhy, out armedNoFtl);
                var nmA = NotificationManager.Instance;
                if (nmA != null)
                    nmA.Push(armedNoFtl ? $"No FTL — {hovered.name}" : $"Out of range — {hovered.name}",
                        string.IsNullOrEmpty(armedWhy) ? "Your fleet can't reach it yet. Upgrade drives or build a relay to extend your range." : armedWhy,
                        null, NotifKind.Danger);
                return;
            }
            bool queue = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            UnitManager.Instance?.IssueMove(fleet, hovered, queue);
            Disarm();
        }
    }

    // Passive path preview: whenever movable ships are selected (and we're not already armed via the
    // Send button), draw the dashed trajectory from the fleet to whatever the cursor is over and show
    // the travel time — NO key required. Holding Shift additionally previews the predicted intercept
    // point. To actually send, right-click and confirm.
    // Reused every frame — PassivePreview runs each frame ships are selected, and a fresh list per frame
    // was garbage for the collector the whole time.
    readonly List<Unit> previewFleet = new List<Unit>();

    void PassivePreview()
    {
        previewFleet.Clear();
        // Indexed, not foreach: Selected is an IReadOnlyList, whose enumerator is boxed every frame.
        var allSel = UnitSelection.Selected;
        for (int si = 0; si < allSel.Count; si++)
            if (allSel[si].status != UnitStatus.Traveling) previewFleet.Add(allSel[si]);
        var sel = previewFleet;
        if (sel.Count == 0) { line.enabled = false; marker.SetActive(false); return; }
        if (cam == null) cam = Camera.main;
        if (cam == null) { line.enabled = false; marker.SetActive(false); return; }
        if (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
        { line.enabled = false; marker.SetActive(false); return; }

        // Figure out what's under the cursor.
        CelestialBody hovered = null;
        bool overToken = false;
        if (MapPicker.Owns)
        {
            // The same answer the hover ring and a click give (MapPicker).
            if (MapPicker.UnderCursor(out var mp))
            {
                if (mp.kind == MapPickKind.Unit) overToken = true;
                else if (mp.kind == MapPickKind.Well || mp.kind == MapPickKind.Body) hovered = mp.body;
            }
        }
        else
        {
            var ray = cam.ScreenPointToRay(Input.mousePosition);
            if (Physics.Raycast(ray, out RaycastHit hit, 5000f))
            {
                if (hit.collider.GetComponent<UnitToken>() != null) overToken = true;
                var pc = hit.collider.GetComponent<PlanetClick>();
                if (pc != null) hovered = pc.data;
            }
        }
        // Don't fight the ship-token hover tooltip.
        if (overToken) { line.enabled = false; marker.SetActive(false); return; }

        Vector3 origin = FleetPosOf(sel);
        Vector3 targetNow = hovered != null ? BodyPos(hovered) : RaycastPlane();

        int slow = int.MaxValue;
        foreach (var u in sel) slow = Mathf.Min(slow, Mathf.Max(1, u.Speed));
        var umP = UnitManager.Instance;
        FtlMethod passiveMethod = FtlMethod.Sublight;   // FtlTravel: the method the order would auto-pick
        float dur = umP != null ? umP.TripDays(sel, targetNow, out passiveMethod) : UnitManager.TravelTime(Vector3.Distance(origin, targetNow), slow);

        bool predict = Input.GetKey(PredictKey);
        Vector3 endPoint = targetNow;
        if (predict && hovered != null)
        {
            var oc = hovered.visualObject != null ? hovered.visualObject.GetComponent<OrbitController>() : null;
            if (oc != null)
            {
                float t = dur;
                for (int i = 0; i < 3; i++)
                {
                    Vector3 p = oc.PredictWorldPosition(t);
                    t = umP != null ? umP.TripDays(sel, p, out _) : UnitManager.TravelTime(Vector3.Distance(origin, p), slow);
                }
                endPoint = oc.PredictWorldPosition(t);
                dur = t;
            }
            marker.SetActive(true);
            marker.transform.position = endPoint;
        }
        else marker.SetActive(false);

        bool reach = UnitManager.Instance == null || UnitManager.Instance.CanReachQuiet(sel, endPoint);
        line.startColor = line.endColor = PathColour(reach, sel, endPoint, passiveMethod);
        line.enabled = true;
        line.SetPosition(0, origin);
        line.SetPosition(1, endPoint);
        StylePath(origin, endPoint);
        // No cursor-following tooltip: just the dashed trajectory. Right-click brings up the confirm menu.
    }

    // ============================================================================================
    // THE PATH, AT EVERY ZOOM (2026-12-09)
    //
    // The dashed path was a fixed half-unit wide with eight dashes per WORLD unit, and the intercept
    // sphere a fixed 1.4 units — sized for one zoom. Zoomed onto a moon the line was a fat bar wider than
    // the planet; at system and galaxy zoom it thinned to a hairline, and a long path packed thousands of
    // dashes into a shimmering grey smear. Width, dash length and the marker are now held at a constant
    // size ON SCREEN, measured at the path's midpoint, and the dashes march toward the destination so
    // the line reads as a direction at a glance.
    // ============================================================================================
    const float PathWidthPx = 3f;
    const float DashPeriodPx = 22f;
    const float MarkerPx = 14f;
    const float DashMarchPerSec = 1.6f;   // dash periods per second

    void StylePath(Vector3 from, Vector3 to)
    {
        if (cam == null) return;
        Vector3 mid = (from + to) * 0.5f;
        float wpp = WorldPerPixel(mid);
        line.widthMultiplier = wpp * PathWidthPx;
        if (pathMat == null) pathMat = line.material;
        float period = Mathf.Max(0.0001f, wpp * DashPeriodPx);
        pathMat.mainTextureScale = new Vector2(1f / period, 1f);
        pathMat.mainTextureOffset = new Vector2(-Time.unscaledTime * DashMarchPerSec, 0f);
        if (marker.activeSelf)
            marker.transform.localScale = Vector3.one * (WorldPerPixel(marker.transform.position) * MarkerPx);
    }

    Material pathMat;

    /// World units per screen pixel at a point, for this perspective camera.
    float WorldPerPixel(Vector3 at)
    {
        float dist = Mathf.Max(0.01f, Vector3.Distance(cam.transform.position, at));
        return 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height);
    }

    // ============================================================================================
    // THE ATTACK MENU
    //
    // Offered when the cursor is over something that is not yours and at least one selected ship could
    // hostilely engage it. Returns false — and falls through to the ordinary move menu — when neither
    // is true, so right-clicking a neutral trader or an allied freighter still means "go there".
    //
    // Three levels, because the useful order is rarely "these exact ships". A player who has box-
    // selected part of a squadron almost always means the squadron; a player commanding a fleet in a
    // running battle means the fleet. Offering all three costs two menu lines and saves re-selecting.
    // ============================================================================================
    bool ShowAttackMenu(Vector2 mp, List<Unit> group, Unit target)
    {
        if (target == null || group == null || group.Count == 0) return false;

        // Anything in the selection that would actually shoot it. Hostility is the same test combat
        // uses, so the menu can never offer an attack that the guns would then decline.
        var shooters = new List<Unit>();
        foreach (var u in group)
            if (u != null && !u.IsDestroyed && u.Info != null && u.Info.attack > 0 &&
                CombatManager.AreHostile(u, target)) shooters.Add(u);

        if (shooters.Count == 0) return false;

        TargetIndicator.Instance?.Hide();

        string what = target.Info != null ? target.Info.name : "vessel";
        string owner = FactionManager.OwnerName(target.owner);
        var options = new List<ContextMenu.Option>();

        options.Add(new ContextMenu.Option(
            $"{ResourceIcons.Tag(StatIcon.Accuracy)}Concentrate fire: {shooters.Count} ship(s) on {target.name}",
            () => CombatOrders.FocusSelection(shooters, target)));

        // The squadron, when the selection is all of one and there is more of it than is selected.
        int g = SquadronOf(shooters);
        if (g >= 1)
        {
            int n = ControlGroups.Members(g).Count;
            if (n > shooters.Count)
                options.Add(new ContextMenu.Option(
                    $"{ResourceIcons.Tag(StatIcon.Accuracy)}Concentrate fire: all of {Squadrons.NameOf(g)} ({n} ships)",
                    () => CombatOrders.FocusSquadron(g, target)));

            int f = Fleets.FleetOf(g);
            if (f >= 1)
            {
                int fn = Fleets.Ships(f).Count;
                if (fn > n)
                    options.Add(new ContextMenu.Option(
                        $"{ResourceIcons.Tag(StatIcon.Accuracy)}Concentrate fire: all of {Fleets.NameOf(f)} ({fn} ships)",
                        () => CombatOrders.FocusFleet(f, target)));
            }
        }

        // Closing on it is a MOVE, not an attack — combat starts on its own once they are in range.
        // Stopping short by a squadron's engagement standoff rather than flying into the hull.
        options.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Attack)}Move to engage {target.name}", () =>
        {
            var mgr = UnitManager.Instance;
            if (mgr == null) return;
            Vector3 tp = CombatManager.PosOf(target);
            Vector3 from = mgr.UnitPos(shooters[0]);
            Vector3 d = tp - from;
            Vector3 stop = d.magnitude <= 16f ? from : tp - d.normalized * 16f;
            mgr.IssueMovePoint(shooters, stop, false);
            CombatOrders.FocusSelection(shooters, target);
        }));

        options.Add(new ContextMenu.Option("Cancel", () => { }));

        ContextMenu.Instance?.Show(mp, options);

        // Free information, and it is the information the decision needs: what it is, whose it is, and
        // how badly hurt. A player deciding where to concentrate is choosing between targets, and the
        // one already at 20% hull is usually the answer.
        NotificationManager.Instance?.Push($"{target.name}",
            $"{owner} {what} — {ResourceIcons.Tag(StatIcon.Hull)}hull {target.HealthFraction * 100f:F0}%, " +
            $"{ResourceIcons.Tag(StatIcon.Attack)}attack {target.EffectiveAttack}, {ResourceIcons.Tag(StatIcon.Armor)}armour {target.Armor}.",
            null, NotifKind.Info);
        return true;
    }

    /// The squadron every one of these ships belongs to, or 0 when they disagree.
    static int SquadronOf(List<Unit> ships)
    {
        if (ships.Count == 0) return 0;
        int first = ControlGroups.GroupOf(ships[0]);
        if (first == 0) return 0;
        for (int i = 1; i < ships.Count; i++)
            if (ControlGroups.GroupOf(ships[i]) != first) return 0;
        return first;
    }

    List<Unit> SelectableFleet()
    {
        var g = new List<Unit>();
        foreach (var u in UnitSelection.Selected) if (u.status != UnitStatus.Traveling) g.Add(u);
        return g;
    }

    /// The path's colour: red out of range, else by how it crosses between the stars (2026-12-10, FtlTravel) —
    /// amber sublight, violet jump, cyan warp, blue hyperlane, gold gate / beacon — and pale blue inside a system.
    static Color PathColour(bool reach, List<Unit> group, Vector3 to, FtlMethod method)
    {
        if (!reach) return new Color(1f, 0.45f, 0.4f, 0.95f);
        var toSys = ShipRoster.SystemAt(to);
        bool far = false;
        for (int i = 0; i < group.Count; i++) if (group[i] != null && FtlTravel.IsInterstellar(group[i], toSys)) { far = true; break; }
        if (!far) return new Color(0.6f, 0.85f, 1f, 0.9f);
        switch (method)
        {
            case FtlMethod.Jump: return FtlVisuals.JumpColour;
            case FtlMethod.Warp: return FtlVisuals.WarpColour;
            case FtlMethod.Hyperlane: return FtlVisuals.LaneColour;
            case FtlMethod.Wormhole: return FtlVisuals.WormholeColour;
            case FtlMethod.Fling: return FtlVisuals.FlingColour;
            default: return new Color(1f, 0.69f, 0.35f, 0.9f);
        }
    }

    /// Between the stars (2026-12-10, FtlTravel): " — Jump, charge 5 days" for the order's main line (the
    /// method Issue will pick), or "" inside a system.
    static string AutoSuffix(List<Unit> group, Vector3 to)
    {
        var toSys = ShipRoster.SystemAt(to);
        bool far = false;
        for (int i = 0; i < group.Count; i++) if (group[i] != null && FtlTravel.IsInterstellar(group[i], toSys)) { far = true; break; }
        if (!far) return "";
        var m = FtlTravel.AutoMethod(group, to, out float days);
        float charge = FtlTravel.GroupCharge(group, m, to);
        return " <color=#9FB4C8>(" + FtlTravel.Label(m, days, charge) + ")</color>";
    }

    /// One line per way across (sublight and every FTL method the empire has): ETA, how many ships can, or
    /// why none can. Only for a fresh (not queued) order between the stars. When the hyperlane route needs
    /// lanes the player hasn't charted (RouteResearch, 2026-12-10), "Research route" comes first — the ships
    /// wait and set off by hyperlane once it is charted — beside "Go sublight (slow)".
    static void AddMethodOptions(List<ContextMenu.Option> opts, List<Unit> group, Vector3 to, CelestialBody body, bool dock, System.Action<FtlMethod> send)
    {
        var toSys = ShipRoster.SystemAt(to);
        bool far = false;
        for (int i = 0; i < group.Count; i++) if (group[i] != null && FtlTravel.IsInterstellar(group[i], toSys)) { far = true; break; }
        if (!far) return;
        AddRouteOptions(opts, group, to, body, dock);
        foreach (var ch in FtlTravel.Choices(group, to))
        {
            if (ch.method == FtlMethod.Sublight && ch.able > 0)
            {
                opts.Add(new ContextMenu.Option("      Go sublight (slow) — " + GameCalendar.Duration(ch.days), () => send(FtlMethod.Sublight)));
                continue;
            }
            if (ch.able == 0)
            {
                opts.Add(new ContextMenu.Option($"      <color=#8A94A0>by {FtlRules.Name(ch.method)} — {ch.why}</color>", () => { }, false));
                continue;
            }
            string label = "      by " + FtlTravel.Label(ch.method, ch.days, ch.charge);
            if (ch.able < ch.total) label += $" <color=#FFB070>({ch.able}/{ch.total} ships; the rest stay)</color>";
            var pick = ch.method;
            opts.Add(new ContextMenu.Option(label, () => send(pick)));
        }
    }

    /// "Research route" lines for an order whose hyperlane route isn't charted (RouteResearch.OfferFor).
    static void AddRouteOptions(List<ContextMenu.Option> opts, List<Unit> group, Vector3 to, CelestialBody body, bool dock)
    {
        var offer = RouteResearch.OfferFor(group, to);
        if (offer == null) return;
        string research = ResourceIcons.Tag(ResourceKind.Research);
        if (offer.tooFar)
        {
            opts.Add(new ContextMenu.Option($"      <color=#8A94A0>Research route — {offer.lanes.Count} uncharted lanes to {offer.to.name}; chart nearer routes first (at most {RouteResearch.MaxLanesPerOrder})</color>", () => { }, false));
            return;
        }
        string what = offer.newLanes > 0 ? $"{offer.cost:0} RP, about {GameCalendar.Duration(offer.etaDays)}" : $"already being charted, about {GameCalendar.Duration(offer.etaDays)}";
        var go = new List<Unit>(group);
        if (offer.anyDrive)
            opts.Add(new ContextMenu.Option($"      {research}Research route: {offer.Name} — {what}; ships wait, then go",
                () => RouteResearch.Request(offer, go, body, to, dock, true)));
        else
            opts.Add(new ContextMenu.Option($"      <color=#8A94A0>Research route: no ship here has a Hyper Drive to use it</color>", () => { }, false));
        if (offer.newLanes > 0)
            opts.Add(new ContextMenu.Option($"      {research}Research route only: {offer.Name} — {what}",
                () => RouteResearch.Request(offer, go, body, to, dock, false)));
    }

    // Right-click a body or empty space with ships selected -> confirm sending them there.
    void HandleRightClickMove()
    {
        if (!Input.GetMouseButtonDown(1)) return;
        if (OrbitalPlacementTool.Busy) return;   // right-click cancels a structure placement (2026-12-10)
        if (cam == null) cam = Camera.main;
        if (cam == null) return;
        if (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) return;

        // Selected ships that can still take orders (traveling ships CAN be redirected/queued too).
        var group = new List<Unit>(SelectableFleet());
        foreach (var u in UnitSelection.Selected)
            if (u.status == UnitStatus.Traveling && !group.Contains(u)) group.Add(u);

        // NOTHING SELECTED -> right-click is an OBJECT menu instead of an order.
        //
        // The two never collide, because "send my ships there" is only a meaningful thing to say when you
        // have ships selected to send. With none, right-click had no meaning at all and did nothing.
        if (group.Count == 0) { ShowObjectMenu(Input.mousePosition); return; }

        bool queue = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        string verb = queue ? "Queue" : "Send";
        Vector2 mp = Input.mousePosition;
        var mgr = UnitManager.Instance;

        // ============================================================================================
        // A HOSTILE UNDER THE CURSOR IS A TARGET, NOT A DESTINATION
        //
        // Checked FIRST, above the body raycast, and it has to be: an enemy ship in orbit sits inside
        // its world's deliberately oversized pick sphere (see ClickPriority), so asking for the body
        // first would find the planet every time and the enemy would never be offered.
        //
        // This is the only way to designate a target. There is no way to name a specific enemy from a
        // bar of buttons, so picking one is necessarily a thing you do on the map — which is why the
        // Focus control in the command bar reports and clears rather than sets, and teaches this verb
        // in its tooltip.
        // ============================================================================================
        var hostile = ClickPriority.UnitUnderCursor();
        if (hostile != null && hostile.owner != FactionManager.Player && ShowAttackMenu(mp, group, hostile))
            return;

        var body = RaycastBody();

        if (body != null)
        {
            // Lock the pulsing indicator onto the body — it travels with it as it orbits.
            TargetIndicator.Instance?.ShowAtBody(body);
            // Range, and FTL when the world is in another system (2026-12-10, FtlRules): the menu says which.
            string bodyWhy = null;
            bool bodyNoFtl = false;
            bool reach = mgr == null || mgr.CanReach(group, mgr.WorldPos(body), out bodyWhy, out bodyNoFtl);
            var options = new List<ContextMenu.Option>();
            if (reach)
            {
                Vector3 bodyAt = mgr != null ? mgr.WorldPos(body) : BodyPos(body);
                options.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Move)}{verb}: move to {body.name}{AutoSuffix(group, bodyAt)}", () => mgr?.IssueMove(group, body, queue)));
                if (!queue && mgr != null) AddMethodOptions(options, group, bodyAt, body, false, m => mgr.IssueMoveVia(group, body, m));
            }
            else
            {
                string bodyTitle = bodyNoFtl ? $"No FTL — {body.name}" : $"Out of range — {body.name}";
                string bodyText = string.IsNullOrEmpty(bodyWhy) ? "Your fleet can't reach it yet. Upgrade drives or build a relay to extend your range." : bodyWhy;
                options.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Reach)}{bodyTitle}",
                    () => { var nmB = NotificationManager.Instance; if (nmB != null) nmB.Push(bodyTitle, bodyText, null, NotifKind.Danger); }));
            }
            bool canSurvey = reach && !body.Surveyed && Any(group, u => u.Info.canExplore);
            // Any research hull may take an unmapped world too (it maps it first), but not a finished one.
            bool canResearch = reach && Any(group, u => Survey.CanDeepSurvey(body, u, out _));
            bool canColonize = reach && body.owner != FactionManager.Player && Any(group, u => u.Info.canColonize);
            // Sending a terraformer to a world is now a first-class map order (it used to live only in the
            // ship panel). Offered when a terraformer is present, the world isn't already terraforming, and
            // it's a world you can actually work — a gas giant has no surface to grind. ToggleTerraform
            // still has the final say on feasibility when the ship arrives.
            bool canTerraform = reach && body.type != CelestialBodyType.GasGiant && !body.terraforming &&
                                Any(group, u => u.Info.canTerraform);
            if (canSurvey) options.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Survey)}{verb}: survey {body.name} on arrival", () => mgr?.IssueAction(group, OrderKind.Survey, body, queue)));
            if (canResearch) options.Add(new ContextMenu.Option($"{ResourceIcons.Tag(ResourceKind.Research)}{verb}: deep survey {body.name} on arrival", () => mgr?.IssueAction(group, OrderKind.Research, body, queue)));
            if (canColonize) options.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Colonize)}{verb}: colonize {body.name} on arrival", () => mgr?.IssueAction(group, OrderKind.Colonize, body, queue)));
            if (canTerraform) options.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Terraform)}{verb}: terraform {body.name} on arrival", () => mgr?.IssueAction(group, OrderKind.Terraform, body, queue)));
            options.Add(new ContextMenu.Option("Cancel", () => TargetIndicator.Instance?.Hide()));
            ContextMenu.Instance?.Show(mp, options);
        }
        else
        {
            Vector3 pt = RaycastPlane();
            TargetIndicator.Instance?.ShowAtPoint(pt);
            string ptWhy = null;
            bool ptNoFtl = false;
            bool reach = mgr == null || mgr.CanReach(group, pt, out ptWhy, out ptNoFtl);
            var opts = new List<ContextMenu.Option>();
            // ANOTHER STAR, picked from the galaxy map (2026-12-10): "go there" arrives at the near edge of that
            // system — not on top of its sun — and holds position, ready for the next order inside it. Between
            // the stars it lists every way across (FtlTravel: sublight and each FTL method, with ETAs).
            var ptSys = ShipRoster.SystemAt(pt);
            var fleetSys = group.Count > 0 ? ShipRoster.SystemOf(group[0]) : null;
            if (mgr != null && ptSys != null && ptSys != fleetSys && ZoomFieldRules.HostAt(pt) == null)
            {
                Vector3 centre = ptSys.pivot != null ? ptSys.pivot.position : ptSys.galaxyPosition;
                Vector3 fromPos = mgr.UnitPos(group[0]);
                Vector3 dir = fromPos - centre; dir.y = 0f;
                if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
                Vector3 edge = centre + dir.normalized * (SystemPresence.DetectionRadius(ptSys) * 0.6f);
                string sysName = ptSys.name;
                string jumpWhy = null;
                bool jumpNoFtl = false;
                if (mgr.CanReach(group, edge, out jumpWhy, out jumpNoFtl))
                {
                    opts.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Move)}{verb}: go to {sysName}{AutoSuffix(group, edge)}", () => mgr.IssueMovePoint(group, edge, queue, false)));
                    if (!queue) AddMethodOptions(opts, group, edge, null, false, m => mgr.IssueMovePointVia(group, edge, false, m));
                }
                else
                {
                    string jumpTitle = jumpNoFtl ? $"No FTL — {sysName}" : $"Out of jump range — {sysName}";
                    string jumpText = string.IsNullOrEmpty(jumpWhy) ? "Your fleet can't reach it yet." : jumpWhy;
                    opts.Add(new ContextMenu.Option(ResourceIcons.Tag(StatIcon.Reach) + jumpTitle,
                        () => { var nmJ = NotificationManager.Instance; if (nmJ != null) nmJ.Push(jumpTitle, jumpText, null, NotifKind.Danger); }));
                }
            }
            if (reach)
            {
                // Inside a planet's orbital field the point IS that planet's orbit, and the menu says so.
                var orbitOf = ZoomFieldRules.HostAt(pt);
                string where = orbitOf != null ? $"move into {orbitOf.name}'s orbit" : "move here (deep space)";
                opts.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Move)}{verb}: {where}{AutoSuffix(group, pt)}", () => mgr?.IssueMovePoint(group, pt, queue, true)));
                if (!queue && mgr != null && (ptSys == null || ptSys == fleetSys || ZoomFieldRules.HostAt(pt) != null))
                    AddMethodOptions(opts, group, pt, null, true, m => mgr.IssueMovePointVia(group, pt, true, m));
            }
            else
            {
                string ptTitle = ptNoFtl ? "No FTL — deep space" : "Out of range — deep space";
                string ptText = string.IsNullOrEmpty(ptWhy) ? "Your fleet can't reach that far yet. Upgrade drives or build a relay." : ptWhy;
                opts.Add(new ContextMenu.Option(ResourceIcons.Tag(StatIcon.Reach) + ptTitle,
                    () => { var nmP = NotificationManager.Instance; if (nmP != null) nmP.Push(ptTitle, ptText, null, NotifKind.Danger); }));
            }
            opts.Add(new ContextMenu.Option("Cancel", () => TargetIndicator.Instance?.Hide()));
            ContextMenu.Instance?.Show(mp, opts);
        }
    }

    static bool Any(List<Unit> group, System.Func<Unit, bool> pred)
    {
        foreach (var u in group) if (pred(u)) return true;
        return false;
    }

    // Left-clicking empty space (no token, no body) drops the ship selection, so the send menu never
    // lingers on a world you were only inspecting. Clicks on tokens/bodies are handled by their own
    // colliders and leave selection intact (tokens) or inspect (bodies).
    void HandleDeselect()
    {
        if (!Input.GetMouseButtonDown(0)) return;
        if (UnitSelection.Selected.Count == 0) return;
        if (cam == null) cam = Camera.main;
        if (cam == null) return;
        if (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) return;

        var ray = cam.ScreenPointToRay(Input.mousePosition);
        if (!Physics.Raycast(ray, out _, 5000f)) UnitSelection.Clear();   // hit nothing -> deselect
    }

    Vector3 RaycastPlane()
    {
        var ray = cam.ScreenPointToRay(Input.mousePosition);
        if (Mathf.Abs(ray.direction.y) > 0.0001f)
        {
            float t = -ray.origin.y / ray.direction.y;   // intersect the y=0 orbital plane
            if (t > 0f) return ray.origin + ray.direction * t;
        }
        return ray.origin + ray.direction * 100f;
    }

    Vector3 FleetPos() => FleetPosOf(fleet);

    static Vector3 FleetPosOf(List<Unit> f)
    {
        var lead = f[0];
        var b = lead.location;
        if (b != null && b.visualObject != null) return b.visualObject.transform.position;
        if (b != null && b.system != null) return b.system.galaxyPosition;
        // Mid-transit: where the lead ship actually IS, easing included — otherwise the dashed path
        // starts off the ship's nose by however far the burn/coast/brake curve has pulled ahead of a
        // straight lerp, which is most of the way through the crossing.
        return FtlTravel.TravelPoint(lead, UnitManager.FlightEase(lead.TravelProgress));
    }

    static Vector3 BodyPos(CelestialBody b)
    {
        if (b.visualObject != null) return b.visualObject.transform.position;
        if (b.system != null) return b.system.galaxyPosition;
        return Vector3.zero;
    }

    CelestialBody RaycastBody()
    {
        // System view: the map picker's answer, the same tiers as a left click — a closed gravity well is
        // its planet, and inside an open one a moon or the planet only on its own drawn disc.
        if (MapPicker.Owns)
        {
            if (MapPicker.UnderCursor(out var mp) && (mp.kind == MapPickKind.Well || mp.kind == MapPickKind.Body))
                return mp.body;
            return null;
        }
        var ray = cam.ScreenPointToRay(Input.mousePosition);
        if (Physics.Raycast(ray, out RaycastHit hit, 5000f))
        {
            var pc = hit.collider.GetComponent<PlanetClick>();
            if (pc != null) return pc.data;
        }
        return null;
    }

    // ============================================================================================
    // RIGHT-CLICK AN OBJECT (with no ships selected) -> what can I do with this?
    //
    // Works on anything you can see: planets, moons, stars and ships. They're four different components
    // with four different notions of "size", so the menu is built per kind — but Focus is on every one of
    // them, because "take me to this and keep me there" is the thing you want from any of them.
    // ============================================================================================
    void ShowObjectMenu(Vector2 screenPos)
    {
        // System view: the map picker names the object (MapPicker), so the menu is for exactly what a
        // left click there would pick — a closed well offers its planet, never a moon or ship inside it.
        if (MapPicker.Owns)
        {
            ShowPickedObjectMenu(screenPos);
            return;
        }
        var ray = cam.ScreenPointToRay(Input.mousePosition);
        if (!Physics.Raycast(ray, out RaycastHit hit, 5000f)) return;   // empty space: nothing to offer

        var opts = new List<ContextMenu.Option>();

        var token = hit.collider.GetComponent<UnitToken>();
        if (token != null && token.Unit != null)
        {
            var u = token.Unit;
            opts.Add(Focus($"Focus on {u.name}", hit.collider.transform, 3f));
            opts.Add(new ContextMenu.Option($"Select {u.name}", () => UnitSelection.SelectOnly(u)));
            opts.Add(new ContextMenu.Option(ResourceIcons.Tag(StatIcon.Info) + "Ship info", () =>
                InspectorWindow.Instance?.Inspect(InspectorTarget.Of(u), resetTrail: true)));
        }
        else if (hit.collider.GetComponent<PlanetClick>() is PlanetClick pc && pc.data != null)
        {
            var b = pc.data;
            opts.Add(Focus($"Focus on {b.name}", b.visualObject != null ? b.visualObject.transform : hit.collider.transform, b.surfaceSize));
            // The old "info" pop-up (the tabbed body Inspector) is retired — its tabs are folded into the
            // Planet View. Both the info and the build/survey context options now open that one window.
            opts.Add(new ContextMenu.Option($"Planet View — {b.name}",
                () => PlanetViewWindow.Instance?.ShowFor(b)));

            // Claiming is the one action worth offering straight off the map — it's the thing you do to a
            // world you just found, and it's a single click that would otherwise mean opening a panel.
            if (Claim.CanClaim(b, out string whyClaim))
                opts.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Claim)}Claim ({ResourceIcons.Price(Claim.BeaconMetal(b), Claim.BeaconEnergy(b))})",
                    () => Claim.DoClaim(b)));
            else if (!Claim.IsMine(b) && b.owner == null)
                opts.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Claim)}Can't claim — {whyClaim}", null, false));
        }
        else if (hit.collider.GetComponent<StarInteraction>() is StarInteraction si && si.star != null)
        {
            var s = si.star; var sys = si.system;
            opts.Add(Focus($"Focus on {s.name}", hit.collider.transform, hit.collider.transform.lossyScale.x));
            opts.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Info)}{s.name} info", () =>
                InspectorWindow.Instance?.Inspect(InspectorTarget.Of(s, sys), resetTrail: true)));
            if (sys != null)
                opts.Add(new ContextMenu.Option($"Focus system {sys.name}", () => GameManager.Instance?.SetFocus(sys)));
        }

        if (opts.Count == 0) return;
        opts.Add(new ContextMenu.Option("Cancel", null));
        ContextMenu.Instance?.Show(screenPos, opts);
    }

    /// The object menu for whatever the map picker has under the cursor.
    void ShowPickedObjectMenu(Vector2 screenPos)
    {
        if (!MapPicker.UnderCursor(out var pick)) return;   // empty space: nothing to offer
        var opts = new List<ContextMenu.Option>();

        if (pick.kind == MapPickKind.Unit && pick.unit != null)
        {
            var pu = pick.unit;
            opts.Add(new ContextMenu.Option($"Focus on {pu.name}", () =>
            {
                if (CameraController.Instance != null) CameraController.Instance.FocusUnit(pu);
            }));
            if (pu.owner == FactionManager.Player)
                opts.Add(new ContextMenu.Option($"Select {pu.name}", () => UnitSelection.SelectOnly(pu)));
            opts.Add(new ContextMenu.Option(ResourceIcons.Tag(StatIcon.Info) + "Ship info", () =>
            {
                if (InspectorWindow.Instance != null) InspectorWindow.Instance.Inspect(InspectorTarget.Of(pu), resetTrail: true);
            }));
        }
        else if ((pick.kind == MapPickKind.Body || pick.kind == MapPickKind.Well) && pick.body != null)
        {
            var pb = pick.body;
            Transform pbt = pb.visualObject != null ? pb.visualObject.transform : null;
            opts.Add(Focus($"Focus on {pb.name}", pbt, pb.surfaceSize));
            opts.Add(new ContextMenu.Option($"Planet View — {pb.name}", () =>
            {
                if (PlanetViewWindow.Instance != null) PlanetViewWindow.Instance.ShowFor(pb);
            }));
            if (Claim.CanClaim(pb, out string whyNot))
                opts.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Claim)}Claim ({ResourceIcons.Price(Claim.BeaconMetal(pb), Claim.BeaconEnergy(pb))})",
                    () => Claim.DoClaim(pb)));
            else if (!Claim.IsMine(pb) && pb.owner == null)
                opts.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Claim)}Can't claim — {whyNot}", null, false));
        }
        else if (pick.kind == MapPickKind.Star && pick.star != null && pick.star.star != null)
        {
            var ps = pick.star.star; var psys = pick.star.system;
            Transform pst = pick.star.transform;
            opts.Add(Focus($"Focus on {ps.name}", pst, pst.lossyScale.x));
            opts.Add(new ContextMenu.Option($"{ResourceIcons.Tag(StatIcon.Info)}{ps.name} info", () =>
            {
                if (InspectorWindow.Instance != null) InspectorWindow.Instance.Inspect(InspectorTarget.Of(ps, psys), resetTrail: true);
            }));
            if (psys != null)
                opts.Add(new ContextMenu.Option($"Focus system {psys.name}", () =>
                {
                    if (GameManager.Instance != null) GameManager.Instance.SetFocus(psys);
                }));
        }

        if (opts.Count == 0) return;
        opts.Add(new ContextMenu.Option("Cancel", null));
        if (ContextMenu.Instance != null) ContextMenu.Instance.Show(screenPos, opts);
    }

    /// Focus = zoom onto it AND follow it. Following is the point: a planet is a moving target, so a
    /// zoom that doesn't track just watches it drift out of frame.
    static ContextMenu.Option Focus(string label, Transform t, float sizeHint)
        => new ContextMenu.Option(label, () =>
        {
            if (t != null) CameraController.Instance?.FocusAndZoom(t, sizeHint, true);
        }, t != null);

    static Texture2D DashTexture()
    {
        int w = 16;
        var tex = new Texture2D(w, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
        var px = new Color[w];
        for (int i = 0; i < w; i++) px[i] = i < w / 2 ? Color.white : new Color(1, 1, 1, 0);
        tex.SetPixels(px); tex.Apply();
        return tex;
    }
}

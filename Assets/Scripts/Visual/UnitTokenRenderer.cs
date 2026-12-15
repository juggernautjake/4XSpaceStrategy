using System.Collections.Generic;
using UnityEngine;

// Draws a small billboarded token for every ship: its class icon plus a faction emblem. Tokens
// hover by their current body (or home in on a moving destination while travelling). The emblem is
// solid on worlds the owner controls and semi-transparent where the owner merely has a presence.
// Tokens are clickable (select + zoom + stats) and show a tooltip on hover.
// Placed BEFORE the camera (2026-12-10), like UnitModelRenderer: a followed token must be where it is
// this frame when the camera reads it, or it shivers by one frame's travel.
[DefaultExecutionOrder(-50)]
public class UnitTokenRenderer : MonoBehaviour
{
    public static UnitTokenRenderer Instance;

    Camera cam;
    readonly Dictionary<Unit, UnitToken> tokens = new Dictionary<Unit, UnitToken>();
    Texture2D emblem;
    Texture2D redX;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("UnitTokenRenderer");
        go.AddComponent<UnitTokenRenderer>();
        // De-render the tokens at galaxy zoom, same as the 3D hulls. Visuals only — see MapTierVisibility.
        go.AddComponent<MapTierVisibility>();
    }

    /// Where this unit is drawn, or null if it isn't drawn here (it has a mesh instead).
    /// See UnitVisuals.TransformOf.
    public Transform TransformOf(Unit u)
        => u != null && tokens.TryGetValue(u, out var t) && t != null ? t.transform : null;

    void Awake()
    {
        Instance = this;
        cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
        emblem = CircleTexture();
        redX = RedXTexture();
    }

    // Brief red × that lingers ~0.7s at a destroyed unit's position, then vanishes.
    public void FlashDestroy(Vector3 worldPos)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var col = q.GetComponent<Collider>(); if (col != null) Destroy(col);
        q.name = "DestroyFlash";
        q.transform.SetParent(transform, false);
        q.transform.position = worldPos;
        q.transform.localScale = Vector3.one * 3f;
        var mr = q.GetComponent<MeshRenderer>();
        mr.material = new Material(Shader.Find("Sprites/Default")) { mainTexture = redX, color = new Color(1f, 0.2f, 0.2f, 1f) };
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        q.AddComponent<DestroyFlash>().Init(cam, 0.7f);
    }

    void OnEnable()
    {
        if (UnitManager.Instance != null) UnitManager.Instance.OnUnitsChanged += Rebuild;
    }
    void OnDisable()
    {
        if (UnitManager.Instance != null) UnitManager.Instance.OnUnitsChanged -= Rebuild;
    }

    void Start() { Rebuild(); }

    public void Rebuild()
    {
        // Remove tokens for units that no longer exist — or that have graduated to a real 3D model.
        var live = new HashSet<Unit>();
        if (UnitManager.Instance != null)
            foreach (var u in UnitManager.Instance.Units)
                if (!UnitModelRenderer.UsesModel(u)) live.Add(u);

        var toRemove = new List<Unit>();
        foreach (var kv in tokens) if (!live.Contains(kv.Key)) toRemove.Add(kv.Key);
        foreach (var u in toRemove) { if (tokens[u] != null) Destroy(tokens[u].gameObject); tokens.Remove(u); }

        // Add tokens for new units. Anything with a real 3D model is drawn by UnitModelRenderer
        // instead — giving it a billboard too would double-render it.
        if (UnitManager.Instance != null)
            foreach (var u in UnitManager.Instance.Units)
            {
                if (UnitModelRenderer.UsesModel(u)) continue;
                if (!tokens.ContainsKey(u)) tokens[u] = BuildToken(u);
            }

        // A cloaked ship's token is a brand new GameObject that knows nothing about the cloak, so
        // concealment has to be re-asserted here — the same reason SystemVisualizer re-applies it after
        // rebuilding the galaxy. Rebuild is the ONLY place a token comes into being, so this is the only
        // place it has to happen.
        foreach (var kv in tokens) VisibilityService.Apply(kv.Key);
    }

    UnitToken BuildToken(Unit u)
    {
        var go = new GameObject("Token_" + u.name);
        go.transform.SetParent(transform, false);
        go.transform.localScale = Vector3.one * 0.8f;   // ship symbols 50% smaller relative to the view

        // 2026-12-10: a Wormhole Gate / Fling Beacon carries its procedural model instead of the class icon.
        if (u.Info != null && u.Info.proceduralModel) OrbitalStructureVisuals.AttachModel(go.transform, u);
        else MakeQuad(go.transform, UnitIconRenderer.Get(u.type), Color.white, new Vector3(0, 0, 0), 1f);

        // THE PLAYER'S OWN SHIPS WEAR THE PLAYER'S MARK. Everyone else keeps the plain disc tinted to
        // their faction colour, which is what every ship wore before there was a mark to choose — the
        // emblem answers "is this mine", and a galaxy where every empire had a distinct crest would
        // answer it less clearly, not more.
        //
        // The composited symbol already carries the chosen colours (CivEmblem multiplies them through
        // the mask), so its quad is tinted WHITE — tinting it again would multiply the livery by itself.
        Texture2D mark = emblem;
        Color markTint = FactionManager.OwnerColor(u.owner);
        if (u.owner == FactionManager.Player)
        {
            var chosen = CivEmblem.Current;
            if (chosen != null) { mark = chosen; markTint = Color.white; }
        }

        var em = MakeQuad(go.transform, mark, markTint, new Vector3(0.55f, 0.55f, -0.01f), 0.5f);

        var box = go.AddComponent<BoxCollider>();
        box.size = new Vector3(1.2f, 1.2f, 0.2f);

        var t = go.AddComponent<UnitToken>();
        t.Init(u, em.GetComponent<MeshRenderer>());
        return t;
    }

    GameObject MakeQuad(Transform parent, Texture2D tex, Color tint, Vector3 localPos, float scale)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var col = q.GetComponent<Collider>(); if (col != null) Destroy(col);
        q.transform.SetParent(parent, false);
        q.transform.localPosition = localPos;
        q.transform.localScale = Vector3.one * scale;
        var mr = q.GetComponent<MeshRenderer>();
        mr.material = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex, color = tint };
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return q;
    }

    void LateUpdate()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        foreach (var kv in tokens)
        {
            var u = kv.Key; var tok = kv.Value;
            if (tok == null) continue;

            Vector3 pos;
            float emblemAlpha;
            int smoothKey;   // which way of being somewhere (and which anchorage slot): a change eases, see UnitToken.Smooth
            if (u.location != null)
            {
                Vector3 basePos = u.location.visualObject != null ? u.location.visualObject.transform.position
                                : (u.location.system != null ? u.location.system.galaxyPosition : Vector3.zero);
                int idx = u.location.units != null ? Mathf.Max(0, u.location.units.IndexOf(u)) : 0;
                int count = u.location.units != null ? Mathf.Max(1, u.location.units.Count) : 1;
                float ring = (u.location.visualObject != null ? u.location.visualObject.transform.lossyScale.x * 0.7f : 1f) + 1.6f;
                float lift = u.location.visualObject != null ? u.location.visualObject.transform.lossyScale.x * 0.6f + 1.2f : 1.2f;

                // Same growing anchorage the hulls use, at token scale — icons crowding into an
                // unreadable band over a busy world is the same bug seen from further away.
                pos = basePos + Vector3.up * lift + FleetFormation.AnchorOffset(idx, count, ring, 1.1f);
                emblemAlpha = (u.location.owner == u.owner) ? 0.95f : 0.4f;   // transparent = presence, not ownership
                smoothKey = 1000 + idx;
            }
            else if (u.status == UnitStatus.Traveling)
            {
                // In transit: fly the straight intercept line computed at launch — THROUGH THE SAME
                // EASING THE HULL USES. This read the raw progress, which moves at a constant rate while
                // the ship under it burns, coasts and brakes (UnitManager.FlightEase). The token drifted
                // ahead of its own ship on departure and fell behind it on arrival, so the marker and the
                // hull it marks separated by the width of the icon in the middle of every crossing.
                // 2026-12-10: along the leg's real course (FtlTravel.TravelPoint — a hyperlane transit CURVES),
                // the same point UnitManager.UnitPos gives the hull, with the formation set off the curve's
                // tangent. The straight lerp it used drew the token off the lane, apart from its own hull.
                pos = UnitMotionSmoother.CoursePoint(u)
                    + FleetFormation.Offset(u, UnitMotionSmoother.CourseDir(u), u.TravelProgress)
                    + Vector3.up * 1.2f;
                emblemAlpha = 0.85f;
                smoothKey = 1;
            }
            else
            {
                // Parked in deep space.
                pos = u.parkPosition + Vector3.up * 1.2f;
                emblemAlpha = 0.85f;
                smoothKey = 2;
            }

            // 2026-12-14 flight model: a ship CombatFlight is flying is drawn where its pilot has it (combat
            // aims there too), not on its anchorage ring.
            if (CombatFlight.TryPos(u, out Vector3 flown)) { pos = flown + Vector3.up * 1.2f; smoothKey = 3; }

            tok.transform.position = tok.Smooth(pos, smoothKey, Time.unscaledDeltaTime);
            tok.transform.rotation = cam.transform.rotation;   // billboard
            tok.SetEmblemAlpha(emblemAlpha);
            tok.SetSelected(UnitSelection.IsSelected(u));
        }
    }

    static Texture2D RedXTexture()
    {
        int s = 32; var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[s * s];
        for (int i = 0; i < px.Length; i++) px[i] = new Color(1, 1, 1, 0);
        for (int i = 0; i < s; i++)
            for (int t = -2; t <= 2; t++)
            {
                int a = Mathf.Clamp(i + t, 0, s - 1);
                px[i * s + a] = Color.white;             // '\' diagonal
                px[i * s + Mathf.Clamp(s - 1 - i + t, 0, s - 1)] = Color.white;   // '/' diagonal
            }
        tex.SetPixels(px); tex.Apply(); return tex;
    }

    static Texture2D CircleTexture()
    {
        int s = 32; var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[s * s]; Vector2 c = new Vector2(s / 2f, s / 2f);
        for (int y = 0; y < s; y++) for (int x = 0; x < s; x++)
        {
            float d = Vector2.Distance(new Vector2(x, y), c) / (s * 0.5f);
            px[y * s + x] = d < 0.9f ? Color.white : new Color(1, 1, 1, 0);
        }
        tex.SetPixels(px); tex.Apply(); return tex;
    }
}

// The clickable token behaviour.
public class UnitToken : MonoBehaviour
{
    Unit unit;
    MeshRenderer emblem;
    float baseScale;

    /// The ship this token stands for. Exposed so a raycast can identify what it hit — the token is the
    /// only thing in the scene that knows.
    public Unit Unit => unit;

    public void Init(Unit u, MeshRenderer emblem)
    {
        unit = u; this.emblem = emblem; baseScale = transform.localScale.x;
    }

    // ---- easing between ways of being somewhere (2026-12-09 polish) ----
    //
    // Arriving (course -> anchorage slot), leaving (slot -> course) and a slot reshuffle when another
    // ship leaves the world all used to TELEPORT the token. On such a change the gap between where it
    // was drawn and where it now belongs is carried and decays over a few tenths of a second, so the
    // icon glides into place. Only the gap is eased, never the base position, so a token on an orbiting
    // world never lags its world.
    Vector3 carry, lastDrawn;
    int lastKey = int.MinValue;

    public Vector3 Smooth(Vector3 raw, int key, float dt)
    {
        if (lastKey != int.MinValue && key != lastKey)
        {
            carry = lastDrawn - raw;
            if (carry.sqrMagnitude > 400f) carry = Vector3.zero;   // a jump across the map: just go
        }
        lastKey = key;
        carry *= Mathf.Exp(-7f * Mathf.Max(0f, dt));
        if (carry.sqrMagnitude < 1e-6f) carry = Vector3.zero;
        lastDrawn = raw + carry;
        return lastDrawn;
    }

    public void SetEmblemAlpha(float a)
    {
        if (emblem == null) return;
        var c = emblem.material.color; c.a = a; emblem.material.color = c;
    }

    public void SetSelected(bool sel)
    {
        transform.localScale = Vector3.one * (sel ? baseScale * 1.4f : baseScale);
    }

    void OnMouseDown() { if (!BoxSelectController.SwallowsClick) HandleClick(); }   // Ctrl = box-select

    /// Select this ship. Public because a DOCKED ship usually loses Unity's nearest-hit test to the
    /// oversized pick sphere of the world it is parked at, so its own OnMouseDown never fires — the
    /// body's handler resolves the click and calls this instead. See ClickPriority.
    /// Returns whether the click was actually consumed — see ClickPriority.
    public bool HandleClick()
    {
        if (unit == null) return false;
        if (UnityEngine.EventSystems.EventSystem.current != null &&
            UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) return false;
        if (FleetMovementController.Instance != null && FleetMovementController.Instance.IsTargeting) return false;

        // One path for every way of clicking a ship: Shift adds, a double-click takes every ship of the
        // class on screen. It no longer flies the camera — F frames the selection. See ShipSelect.
        return ShipSelect.Click(unit);
    }

    void OnMouseEnter()
    {
        TooltipManager.Instance.ShowAtCursor(unit.HoverText());
    }

    void OnMouseExit()
    {
        TooltipManager.Instance.Hide();
    }
}

// A brief billboarded red × that fades out then self-destructs (unit destruction feedback).
public class DestroyFlash : MonoBehaviour
{
    Camera cam;
    float life, age;

    public void Init(Camera c, float life) { cam = c; this.life = life; }

    void LateUpdate()
    {
        if (cam != null) transform.rotation = cam.transform.rotation;
        age += Time.unscaledDeltaTime;
        var mr = GetComponent<MeshRenderer>();
        if (mr != null) { var c = mr.material.color; c.a = Mathf.Clamp01(1f - age / life); mr.material.color = c; }
        if (age >= life) Destroy(gameObject);
    }
}

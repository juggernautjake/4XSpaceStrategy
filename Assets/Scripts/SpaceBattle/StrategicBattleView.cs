using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// STRATEGIC BATTLE VIEW — the RTS command layer and the battle HUD of a strategic battle (2026-12-18)
//
// Raptok (docs/decisions-2026-12-18.md, extra notes): "A player in a battle can control units directly, or
// command them top-down like an RTS". Item 7: "a big two-colour bar at the top as in War Thunder ... blue
// for your team, red for the enemy ... with a green supply bar under it." Item 11: reinforcements "with a
// notice at the top of the screen".
//
// SbCommand (input + camera, while StrategicBattle.CurrentView == Command):
//   camera   WASD / arrows pan, Q / E turn, wheel zoom, middle-drag orbit, C centre on the selection
//   select   left click a ship of yours (Shift adds / removes), left-drag a box, Ctrl+A all, Tab next
//   orders   right click an enemy = ATTACK it; right click space = MOVE there (formation kept);
//            H = HOLD (fight only near the spot), G = ENGAGE freely, R = RETREAT (off the nearest edge)
//   direct   F = fly the first selected ship (sandbox flight / capital controls; X comes back)
//   other    Space or Esc = pause, Backspace = leave the battle (the rest auto-resolves on the map)
// SbStrategicHud (IMGUI): the two health bars and their supply bars, the notices, ship markers and health
// bars, the selection box, order markers, the selection panel, the help line, pause and the result.
// ============================================================================================
public static class SbCommand
{
    static bool rmb; static Vector2 rmbFrom;
    static bool mmb; static Vector3 mmbLast;
    public static Vector3 Marker; public static float MarkerT; public static bool MarkerAttack;
    public static SbShip Hover;

    public static Vector2 Gui(Vector3 screen) => new Vector2(screen.x, Screen.height - screen.y);
    static bool OverHud(Vector2 g) => g.y < 100f || g.y > Screen.height - 64f;

    public static void Input(SbWorld w, float dt)
    {
        var cam = SpaceBattleSandbox.Cam;
        if (cam == null) return;
        var sel = StrategicBattle.Selection;
        sel.RemoveAll(s => s == null || !s.alive || s.dying || s.jumped);
        MarkerT -= dt;

        if (UnityEngine.Input.GetKeyDown(KeyCode.Space) || UnityEngine.Input.GetKeyDown(KeyCode.Escape)) SpaceBattleSandbox.Paused = !SpaceBattleSandbox.Paused;

        // ---- camera ----
        float pan = StrategicBattle.CamDist * 0.9f * dt;
        Vector3 fwd = Quaternion.Euler(0f, StrategicBattle.CamYaw, 0f) * Vector3.forward, right = Quaternion.Euler(0f, StrategicBattle.CamYaw, 0f) * Vector3.right;
        bool ctrl = UnityEngine.Input.GetKey(KeyCode.LeftControl) || UnityEngine.Input.GetKey(KeyCode.RightControl);
        bool shift = UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
        if (!ctrl)
        {
            if (UnityEngine.Input.GetKey(KeyCode.W) || UnityEngine.Input.GetKey(KeyCode.UpArrow)) StrategicBattle.CamFocus += fwd * pan;
            if (UnityEngine.Input.GetKey(KeyCode.S) || UnityEngine.Input.GetKey(KeyCode.DownArrow)) StrategicBattle.CamFocus -= fwd * pan;
            if (UnityEngine.Input.GetKey(KeyCode.D) || UnityEngine.Input.GetKey(KeyCode.RightArrow)) StrategicBattle.CamFocus += right * pan;
            if (UnityEngine.Input.GetKey(KeyCode.A) || UnityEngine.Input.GetKey(KeyCode.LeftArrow)) StrategicBattle.CamFocus -= right * pan;
        }
        if (UnityEngine.Input.GetKey(KeyCode.Q)) StrategicBattle.CamYaw -= 70f * dt;
        if (UnityEngine.Input.GetKey(KeyCode.E)) StrategicBattle.CamYaw += 70f * dt;
        float wheel = UnityEngine.Input.mouseScrollDelta.y;
        if (Mathf.Abs(wheel) > 0.01f) StrategicBattle.CamDist = Mathf.Clamp(StrategicBattle.CamDist * Mathf.Pow(0.87f, wheel), 250f, 16000f);
        if (UnityEngine.Input.GetMouseButtonDown(2)) { mmb = true; mmbLast = UnityEngine.Input.mousePosition; }
        if (UnityEngine.Input.GetMouseButtonUp(2)) mmb = false;
        if (mmb)
        {
            Vector3 d = UnityEngine.Input.mousePosition - mmbLast; mmbLast = UnityEngine.Input.mousePosition;
            StrategicBattle.CamYaw += d.x * 0.25f;
            StrategicBattle.CamPitch = Mathf.Clamp(StrategicBattle.CamPitch - d.y * 0.2f, 8f, 89f);
        }
        Vector3 off = StrategicBattle.CamFocus - w.origin; off.y = 0f;
        if (off.magnitude > w.arenaR * 1.3f) off = off.normalized * w.arenaR * 1.3f;
        StrategicBattle.CamFocus = w.origin + off;

        // ---- selection ----
        Vector2 g = Gui(UnityEngine.Input.mousePosition);
        Hover = PickAt(cam, w, g);
        if (UnityEngine.Input.GetMouseButtonDown(0) && !OverHud(g)) { StrategicBattle.Dragging = true; StrategicBattle.DragFrom = g; }
        if (UnityEngine.Input.GetMouseButtonUp(0) && StrategicBattle.Dragging)
        {
            StrategicBattle.Dragging = false;
            if ((g - StrategicBattle.DragFrom).magnitude < 6f)
            {
                var p = Hover;
                if (p != null && Mine(p)) { if (shift) { if (!sel.Remove(p)) sel.Add(p); } else { sel.Clear(); sel.Add(p); } }
                else if (p == null && !shift) sel.Clear();
            }
            else
            {
                if (!shift) sel.Clear();
                Rect box = Rect.MinMaxRect(Mathf.Min(g.x, StrategicBattle.DragFrom.x), Mathf.Min(g.y, StrategicBattle.DragFrom.y), Mathf.Max(g.x, StrategicBattle.DragFrom.x), Mathf.Max(g.y, StrategicBattle.DragFrom.y));
                foreach (var s in w.ships)
                {
                    if (!Mine(s) || sel.Contains(s)) continue;
                    Vector3 sp = cam.WorldToScreenPoint(s.pos);
                    if (sp.z > 0f && box.Contains(Gui(sp))) sel.Add(s);
                }
            }
        }
        if (ctrl && UnityEngine.Input.GetKeyDown(KeyCode.A)) { sel.Clear(); foreach (var s in w.ships) if (Mine(s)) sel.Add(s); }
        if (UnityEngine.Input.GetKeyDown(KeyCode.Tab)) CycleSelect(w);
        if (UnityEngine.Input.GetKeyDown(KeyCode.C) && sel.Count > 0) { Vector3 c = Vector3.zero; foreach (var s in sel) c += s.pos; c /= sel.Count; StrategicBattle.CamFocus = new Vector3(c.x, w.origin.y, c.z); }

        // ---- orders ----
        if (UnityEngine.Input.GetMouseButtonDown(1) && !OverHud(g)) { rmb = true; rmbFrom = g; }
        if (UnityEngine.Input.GetMouseButtonUp(1) && rmb)
        {
            rmb = false;
            if ((g - rmbFrom).magnitude < 10f && sel.Count > 0)
            {
                var t = Hover;
                if (t != null && t.team != 0) { StrategicBattle.Command(sel, SbCmd.Attack, default, t); Marker = t.pos; MarkerAttack = true; MarkerT = 1f; }
                else if (Ground(cam, w, out Vector3 at)) { StrategicBattle.Command(sel, SbCmd.Move, at); Marker = at; MarkerAttack = false; MarkerT = 1f; }
            }
        }
        if (sel.Count > 0)
        {
            if (UnityEngine.Input.GetKeyDown(KeyCode.H)) w.AddFeed($"Hold position: {StrategicBattle.Command(sel, SbCmd.Hold)} ships", new Color(0.7f, 0.85f, 1f));
            if (UnityEngine.Input.GetKeyDown(KeyCode.G)) w.AddFeed($"Engage freely: {StrategicBattle.Command(sel, SbCmd.None)} ships", new Color(0.7f, 0.85f, 1f));
            if (UnityEngine.Input.GetKeyDown(KeyCode.R)) w.AddFeed($"Retreat: {StrategicBattle.Command(sel, SbCmd.Retreat)} ships", new Color(1f, 0.85f, 0.5f));
            if (UnityEngine.Input.GetKeyDown(KeyCode.F)) StrategicBattle.Fly(sel[0]);
        }
    }

    static bool Mine(SbShip s) => s != null && s.alive && !s.dying && !s.jumped && s.tag is StrategicBattle.Rec r && r.controllable && !r.done;

    static void CycleSelect(SbWorld w)
    {
        var sel = StrategicBattle.Selection;
        var mine = new List<SbShip>();
        foreach (var s in w.ships) if (Mine(s)) mine.Add(s);
        if (mine.Count == 0) return;
        int i = sel.Count > 0 ? mine.IndexOf(sel[0]) : -1;
        var next = mine[(i + 1) % mine.Count];
        sel.Clear(); sel.Add(next);
        StrategicBattle.CamFocus = new Vector3(next.pos.x, w.origin.y, next.pos.z);
    }

    /// The ship under a GUI point (nearest within its drawn size, at least 16 px).
    public static SbShip PickAt(Camera cam, SbWorld w, Vector2 g)
    {
        SbShip best = null; float bd = float.MaxValue;
        foreach (var s in w.ships)
        {
            if (!s.alive || s.dying || s.jumped) continue;
            Vector3 sp = cam.WorldToScreenPoint(s.pos);
            if (sp.z <= 0f) continue;
            float pr = Mathf.Max(16f, ScreenRadius(cam, s, sp.z));
            float d = (Gui(sp) - g).magnitude;
            if (d <= pr && d < bd) { bd = d; best = s; }
        }
        return best;
    }

    public static float ScreenRadius(Camera cam, SbShip s, float depth)
        => s.boundR / (Mathf.Max(1f, depth) * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) * Screen.height * 0.5f;

    /// Where the mouse points on the battle plane.
    static bool Ground(Camera cam, SbWorld w, out Vector3 at)
    {
        var ray = cam.ScreenPointToRay(UnityEngine.Input.mousePosition);
        at = Vector3.zero;
        if (Mathf.Abs(ray.direction.y) < 1e-4f) return false;
        float t = (w.origin.y - ray.origin.y) / ray.direction.y;
        if (t <= 0f) return false;
        at = ray.origin + ray.direction * t;
        Vector3 off = at - w.origin;
        if (off.magnitude > w.arenaR * 1.1f) at = w.origin + off.normalized * w.arenaR * 1.1f;
        return true;
    }

    public static void Camera(Camera cam, SbWorld w, float dt)
    {
        if (cam == null) return;
        Quaternion rot = Quaternion.Euler(StrategicBattle.CamPitch, StrategicBattle.CamYaw, 0f);
        Vector3 pos = StrategicBattle.CamFocus - rot * Vector3.forward * StrategicBattle.CamDist;
        cam.transform.SetPositionAndRotation(pos, rot);
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, 55f, 1f - Mathf.Exp(-6f * dt));
        SbCamera.Pos = pos;
    }
}

/// The strategic battle's HUD (see the header).
public class SbStrategicHud : MonoBehaviour
{
    GUIStyle label, small, big, centre, title;
    Texture2D white;

    void Style()
    {
        if (label != null) return;
        label = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
        small = new GUIStyle(label) { fontSize = 11 };
        big = new GUIStyle(label) { fontSize = 22, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        centre = new GUIStyle(label) { alignment = TextAnchor.UpperCenter };
        title = new GUIStyle(label) { fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        white = Texture2D.whiteTexture;
    }

    void Box(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = o; }

    void Brackets(Vector2 c, float half, Color col)
    {
        float l = Mathf.Min(8f, half), th = 2f;
        Box(new Rect(c.x - half, c.y - half, l, th), col); Box(new Rect(c.x - half, c.y - half, th, l), col);
        Box(new Rect(c.x + half - l, c.y - half, l, th), col); Box(new Rect(c.x + half - th, c.y - half, th, l), col);
        Box(new Rect(c.x - half, c.y + half - th, l, th), col); Box(new Rect(c.x - half, c.y + half - l, th, l), col);
        Box(new Rect(c.x + half - l, c.y + half - th, l, th), col); Box(new Rect(c.x + half - th, c.y + half - l, th, l), col);
    }

    static readonly Color Blue = new Color(0.3f, 0.6f, 1f), Red = new Color(0.95f, 0.3f, 0.25f), Green = new Color(0.35f, 0.9f, 0.4f), LowRed = new Color(0.9f, 0.35f, 0.28f);

    void OnGUI()
    {
        var w = SpaceBattleSandbox.World;
        var cam = SpaceBattleSandbox.Cam;
        if (w == null || cam == null || !StrategicBattle.Running) return;
        Style();
        float W = Screen.width, H = Screen.height;
        bool command = StrategicBattle.CurrentView == StrategicBattle.View.Command;

        // ---- the War Thunder bars: blue (yours) meets red (enemy) at the centre; green supply under each ----
        float bw = Mathf.Min(420f, W * 0.3f), bh = 16f, top = 12f, gap = 8f;
        float cx = W * 0.5f;
        float h0 = StrategicBattle.SideHull01(0), h1 = StrategicBattle.SideHull01(1);
        float s0 = StrategicBattle.SideSupply(0), s1 = StrategicBattle.SideSupply(1);
        Box(new Rect(cx - gap - bw - 2f, top - 2f, bw * 2f + gap * 2f + 4f, bh + 18f), new Color(0f, 0f, 0f, 0.45f));
        Box(new Rect(cx - gap - bw, top, bw, bh), new Color(0.1f, 0.15f, 0.25f, 0.8f));
        Box(new Rect(cx - gap - bw * h0, top, bw * h0, bh), Blue);
        Box(new Rect(cx + gap, top, bw, bh), new Color(0.25f, 0.1f, 0.1f, 0.8f));
        Box(new Rect(cx + gap, top, bw * h1, bh), Red);
        if (s0 >= 0f) Box(new Rect(cx - gap - bw * s0, top + bh + 3f, bw * s0, 6f), s0 < FleetSupply.LowAt ? LowRed : Green);
        if (s1 >= 0f) Box(new Rect(cx + gap, top + bh + 3f, bw * s1, 6f), s1 < FleetSupply.LowAt ? LowRed : Green);
        GUI.Label(new Rect(cx - gap - bw, top + bh + 10f, bw, 18f), $"<b>YOUR FLEET</b> {h0 * 100f:0}% · {StrategicBattle.InArena(0)} ships{(StrategicBattle.Reserve(0) > 0 ? $" +{StrategicBattle.Reserve(0)} reserve" : "")} · supply {(s0 < 0f ? "-" : (s0 * 100f).ToString("0") + "%")}", small);
        var rs = new GUIStyle(small) { alignment = TextAnchor.UpperRight };
        GUI.Label(new Rect(cx + gap, top + bh + 10f, bw, 18f), $"supply {(s1 < 0f ? "-" : (s1 * 100f).ToString("0") + "%")} · {StrategicBattle.InArena(1)} ships{(StrategicBattle.Reserve(1) > 0 ? $" +{StrategicBattle.Reserve(1)} reserve" : "")} · {h1 * 100f:0}% <b>ENEMY</b>", rs);
        GUI.Label(new Rect(cx - 200f, top + bh + 26f, 400f, 18f), $"Battle of {StrategicBattle.Where} · {Clock(StrategicBattle.Time01)}{(StrategicBattle.CurrentPhase == StrategicBattle.Phase.Rout ? " · ROUT" : "")}", centre);

        // ---- notices (reinforcements, routs) ----
        float ny = top + bh + 48f;
        float now = Time.unscaledTime;
        var notes = StrategicBattle.Notices;
        for (int i = notes.Count - 1, k = 0; i >= 0 && k < 4; i--)
        {
            var n = notes[i];
            if (n.until < now) continue;
            var o = GUI.color; GUI.color = new Color(n.colour.r, n.colour.g, n.colour.b, Mathf.Clamp01(n.until - now));
            GUI.Label(new Rect(cx - 400f, ny + k * 20f, 800f, 20f), $"<b>{n.text}</b>", centre);
            GUI.color = o; k++;
        }

        if (command) CommandOverlay(w, cam, W, H);

        if (SpaceBattleSandbox.Paused) GUI.Label(new Rect(0f, H * 0.4f, W, 40f), "PAUSED — Space / Esc resumes", big);
        if (StrategicBattle.CurrentPhase == StrategicBattle.Phase.Over)
        {
            Box(new Rect(cx - 330f, H * 0.36f, 660f, 90f), new Color(0f, 0f, 0f, 0.7f));
            GUI.Label(new Rect(cx - 320f, H * 0.36f + 10f, 640f, 40f), StrategicBattle.ResultText, title);
            GUI.Label(new Rect(cx - 320f, H * 0.36f + 52f, 640f, 24f), "Enter: back to the galaxy (results are written to your ships)", centre);
        }
    }

    static string Clock(float t) => $"{(int)(t / 60f)}:{(int)(t % 60f):00}";

    void CommandOverlay(SbWorld w, Camera cam, float W, float H)
    {
        var sel = StrategicBattle.Selection;
        // Ship markers: a tick per ship, a small hull bar when it is big enough on screen; brackets on the selection.
        foreach (var s in w.ships)
        {
            if (!s.alive || s.dying || s.jumped) continue;
            Vector3 sp = cam.WorldToScreenPoint(s.pos);
            if (sp.z <= 0f) continue;
            var g = SbCommand.Gui(sp);
            float pr = Mathf.Max(6f, SbCommand.ScreenRadius(cam, s, sp.z));
            bool ally = s.tag is StrategicBattle.Rec r && !r.controllable && r.team == 0;
            Color c = s.team == 0 ? (ally ? new Color(0.5f, 0.9f, 1f) : Blue) : Red;
            bool selected = sel.Contains(s);
            if (selected) Brackets(g, pr + 4f, new Color(0.6f, 1f, 0.6f));
            else Box(new Rect(g.x - 3f, g.y - 3f, 6f, 6f), new Color(c.r, c.g, c.b, 0.85f));
            if (pr > 10f || selected || s.Capital)
            {
                // 2026-12-19: the bar follows the zoom — as wide as the ship on screen (was clamped at 24-90 px, so
                // zoomed in a cruiser filling the screen wore a sliver, zoomed out a speck wore a bar 4x its size),
                // and thicker as it grows.
                float bw = Mathf.Clamp(pr * 1.6f, 12f, 420f);
                float bh = Mathf.Clamp(bw / 22f, 2f, 10f), sh = Mathf.Max(1.5f, bh * 0.5f);
                float by = g.y - pr - bh - 4f;
                Box(new Rect(g.x - bw * 0.5f, by, bw, bh), new Color(0f, 0f, 0f, 0.6f));
                Box(new Rect(g.x - bw * 0.5f, by, bw * s.Hull01, bh), c);
                if (s.maxShield > 0f) Box(new Rect(g.x - bw * 0.5f, by - sh - 1f, bw * s.Shield01, sh), new Color(0.5f, 0.85f, 1f, 0.9f));
            }
            if (s == SbCommand.Hover) GUI.Label(new Rect(g.x + pr + 6f, g.y - 9f, 260f, 18f), $"{s.name}  H {s.Hull01 * 100f:0}%  S {s.Shield01 * 100f:0}%", small);
            // Where a selected ship was sent.
            if (selected && s.brain != null && (s.brain.cmd == SbCmd.Move || s.brain.cmd == SbCmd.Hold))
            {
                Vector3 tp = cam.WorldToScreenPoint(s.brain.cmdPoint);
                if (tp.z > 0f) { var tg = SbCommand.Gui(tp); Box(new Rect(tg.x - 2f, tg.y - 2f, 4f, 4f), new Color(0.6f, 1f, 0.6f, 0.7f)); }
            }
        }
        if (SbCommand.MarkerT > 0f)
        {
            Vector3 mp = cam.WorldToScreenPoint(SbCommand.Marker);
            if (mp.z > 0f) Brackets(SbCommand.Gui(mp), 10f + (1f - SbCommand.MarkerT) * 14f, SbCommand.MarkerAttack ? new Color(1f, 0.4f, 0.3f, SbCommand.MarkerT) : new Color(0.6f, 1f, 0.6f, SbCommand.MarkerT));
        }
        if (StrategicBattle.Dragging)
        {
            Vector2 a = StrategicBattle.DragFrom, b = SbCommand.Gui(Input.mousePosition);
            Rect r = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            Box(r, new Color(0.5f, 1f, 0.5f, 0.12f));
            Box(new Rect(r.x, r.y, r.width, 1f), new Color(0.5f, 1f, 0.5f, 0.7f)); Box(new Rect(r.x, r.yMax, r.width, 1f), new Color(0.5f, 1f, 0.5f, 0.7f));
            Box(new Rect(r.x, r.y, 1f, r.height), new Color(0.5f, 1f, 0.5f, 0.7f)); Box(new Rect(r.xMax, r.y, 1f, r.height), new Color(0.5f, 1f, 0.5f, 0.7f));
        }
        // Selection panel.
        float x = 16f, y = H - 64f - Mathf.Min(sel.Count, 6) * 16f - 20f;
        if (sel.Count > 0)
        {
            GUI.Label(new Rect(x, y, 600f, 18f), $"<b>Selected: {sel.Count}</b>", label);
            for (int i = 0; i < sel.Count && i < 6; i++)
            {
                var s = sel[i];
                var r = s.tag as StrategicBattle.Rec;
                string order = s.brain == null ? "flown" : s.brain.cmd == SbCmd.None ? "engaging" : s.brain.cmd == SbCmd.Attack && s.brain.cmdTarget != null ? "attacking " + s.brain.cmdTarget.name : s.brain.cmd.ToString().ToLowerInvariant();
                GUI.Label(new Rect(x, y + 18f + i * 16f, 700f, 18f), $"{s.name} ({s.spec.role}) hull {s.Hull01 * 100f:0}% shield {s.Shield01 * 100f:0}% supply {(r != null && r.usesSupply ? (r.Supply * 100f).ToString("0") + "%" : "-")} · {order}", small);
            }
            if (sel.Count > 6) GUI.Label(new Rect(x, y + 18f + 6 * 16f, 300f, 18f), $"... and {sel.Count - 6} more", small);
        }
        GUI.Label(new Rect(16f, H - 44f, W - 32f, 40f),
            "<b>Command</b>  LMB select / drag box (Shift adds, Ctrl+A all, Tab next) · RMB space = move, RMB enemy = attack · H hold · G engage · R retreat · F fly selected · " +
            "WASD pan · Q / E turn · wheel zoom · middle-drag orbit · C centre · Space pause · Backspace leave (auto-resolve the rest)", small);
    }
}

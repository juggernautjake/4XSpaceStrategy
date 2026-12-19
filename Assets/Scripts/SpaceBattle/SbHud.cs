using UnityEngine;

// ============================================================================================
// SPACE BATTLE HUD — reticle, lead indicator, target box, lock-on, missile warning, radar, shield / hull /
// boost / heat, objective, kill feed, orders and help (2026-12-18)
//
// Jacob: "...fully drivable controllable ... flying vehicles..." — the read-outs a starfighter pilot needs:
//
//   RETICLE      where the guns converge (the nose, 600 m out), plus the virtual stick's deflection ring.
//   TARGET BOX   brackets round the selected target with its name, range, shield and hull; on a capital ship
//                a diamond on the targeted SUBSYSTEM (Tab cycles them) and its name.
//   LEAD PIP     where to aim so the bolts meet the target; an arrow at the screen edge when it is off-screen.
//   LOCK         brackets that close in while the seeker locks and turn red when it holds; the lock tone.
//   WARNING      "MISSILE" flashing when a seeker is locked on you, with the bearing it comes from.
//   RADAR        a disc under the reticle: blips by side (capitals large, objectives yellow); ticks show
//                above / below.
//   BARS         shield, hull, boost, heat, speed, seekers, flares; on a capital: batteries per side, the
//                lance charge and the escort orders.
// IMGUI (like the battlefield viewer's HUD). Numbers are re-formatted 10 times a second, not every frame.
// ============================================================================================
public class SbHud : MonoBehaviour
{
    public static bool ShowHelp = true;
    GUIStyle label, big, small, centre;
    float refreshT;
    string statusText = "", targetText = "", subText = "", capText = "", helpText = "";
    Texture2D white, ring, dot;

    void Style()
    {
        if (label != null) return;
        label = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
        small = new GUIStyle(label) { fontSize = 11 };
        big = new GUIStyle(label) { fontSize = 22, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        centre = new GUIStyle(label) { alignment = TextAnchor.UpperCenter };
        white = Texture2D.whiteTexture;
        ring = FxKit.RingTex(); dot = FxKit.Dot();
    }

    static Vector2 ToGui(Vector3 sp) => new Vector2(sp.x, Screen.height - sp.y);

    void Box(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = o; }

    void Bar(float x, float y, float w, float v, Color c, string name)
    {
        Box(new Rect(x, y, w, 9), new Color(0f, 0f, 0f, 0.5f));
        Box(new Rect(x + 1, y + 1, (w - 2) * Mathf.Clamp01(v), 7), c);
        GUI.Label(new Rect(x + w + 6, y - 5, 80, 18), name, small);
    }

    void Brackets(Vector2 c, float half, Color col, float len = 8f, float th = 2f)
    {
        float l = Mathf.Min(len, half);
        // four corners
        Box(new Rect(c.x - half, c.y - half, l, th), col); Box(new Rect(c.x - half, c.y - half, th, l), col);
        Box(new Rect(c.x + half - l, c.y - half, l, th), col); Box(new Rect(c.x + half - th, c.y - half, th, l), col);
        Box(new Rect(c.x - half, c.y + half - th, l, th), col); Box(new Rect(c.x - half, c.y + half - l, th, l), col);
        Box(new Rect(c.x + half - l, c.y + half - th, l, th), col); Box(new Rect(c.x + half - th, c.y + half - l, th, l), col);
    }

    void Ring(Vector2 c, float r, Color col) { var o = GUI.color; GUI.color = col; GUI.DrawTexture(new Rect(c.x - r, c.y - r, r * 2f, r * 2f), ring); GUI.color = o; }
    void Dot(Vector2 c, float r, Color col) { var o = GUI.color; GUI.color = col; GUI.DrawTexture(new Rect(c.x - r, c.y - r, r * 2f, r * 2f), dot); GUI.color = o; }

    void Diamond(Vector2 c, float r, Color col)
    {
        var m = GUI.matrix;
        GUIUtility.RotateAroundPivot(45f, c);
        Box(new Rect(c.x - r, c.y - r, r * 2f, 2f), col); Box(new Rect(c.x - r, c.y + r - 2f, r * 2f, 2f), col);
        Box(new Rect(c.x - r, c.y - r, 2f, r * 2f), col); Box(new Rect(c.x + r - 2f, c.y - r, 2f, r * 2f), col);
        GUI.matrix = m;
    }

    void Refresh(SbWorld w, SbShip p)
    {
        refreshT = 0.1f;
        if (p != null)
        {
            var g = p.Guided();
            var rockets = p.Gun(SbWeaponKind.Missile);
            string ammo = g != null ? $"{g.spec.name} {g.ammo}" : rockets != null ? $"{rockets.spec.name} {rockets.ammo}" : "";
            statusText = p.Capital
                ? $"<b>{p.name}</b>  {p.speed:0} m/s  throttle {p.ctl.throttle * 100f:0}%"
                : $"<b>{p.spec.Name(p.team)}</b>  {p.speed:0} m/s{(p.boosting ? " BOOST" : "")}{(p.drifting ? " DRIFT" : "")}   {ammo}   flares {p.flares}";
            var t = p.target;
            if (t != null && t.alive)
            {
                float d = (t.pos - p.pos).magnitude;
                targetText = $"<b>{t.name}</b>\n{(d > 1000f ? (d / 1000f).ToString("0.0") + " km" : d.ToString("0") + " m")}  S {t.Shield01 * 100f:0}%  H {t.Hull01 * 100f:0}%";
                subText = p.targetSub >= 0 && p.targetSub < t.subs.Count ? $"{t.subs[p.targetSub].name} {(t.subs[p.targetSub].hp / Mathf.Max(1f, t.subs[p.targetSub].maxHp) * 100f):0}%{(t.subs[p.targetSub].exposed || t.shield <= 0.5f ? "" : " (shielded)")}" : "";
            }
            else { targetText = ""; subText = ""; }
            if (p.Capital)
            {
                int port = 0, portAll = 0, star = 0, starAll = 0;
                foreach (var gg in p.guns)
                    if (gg.IsTurret && gg.spec.kind == SbWeaponKind.Battery)
                    {
                        bool live = gg.sub < 0 || p.subs[gg.sub].alive;
                        if (gg.side.x < 0f) { portAll++; if (live) port++; } else { starAll++; if (live) star++; }
                    }
                capText = $"Batteries: port {port}/{portAll} · starboard {star}/{starAll} · PD {p.CountLive(SbSubKind.PointDefence)}/{p.CountAll(SbSubKind.PointDefence)} · generators {p.CountLive(SbSubKind.ShieldGen)}/{p.CountAll(SbSubKind.ShieldGen)}\n" +
                          $"Escort orders [{SpaceBattleSandbox.CurrentOrder}]: 1 attack my target · 2 cover me · 3 engage freely · 4 bombers: subsystems";
            }
            else capText = $"Wing orders [{SpaceBattleSandbox.CurrentOrder}]: 1 attack my target · 2 cover me · 3 engage freely · 4 regroup";
        }
        helpText = p != null && p.Capital
            ? "<b>Capital</b>  W/S throttle · A/D turn · R/F pitch · mouse look (batteries aim where you look) · LMB fire broadside · hold RMB charge lance · Tab target · T nearest · 1-4 orders · C change craft · H help · Backspace leave"
            : "<b>Flight</b>  mouse steer · A/D roll · W/S throttle · Shift boost · Ctrl drift · LMB guns · RMB seeker (lock first) · F flares · Tab / T / Y target · G cycle subsystem · V cockpit · 1-4 wing orders · C change craft · B board (siege) · H help · Backspace leave";
        if (SpaceBattleSandbox.Strategic)
            helpText = (p != null && p.Capital ? "<b>Capital</b>  W/S throttle · A/D turn · R/F pitch · mouse look · LMB broadside · hold RMB lance · Tab target"
                                              : "<b>Flight</b>  mouse steer · A/D roll · W/S throttle · Shift boost · Ctrl drift · LMB guns · RMB seeker · F flares · Tab / T / Y target · V cockpit")
                     + " · <b>X back to command view</b> · Esc pause · H help";
    }

    void OnGUI()
    {
        var w = SpaceBattleSandbox.World;
        var cam = Camera.main;
        if (w == null || cam == null) return;
        Style();
        var p = w.player;
        refreshT -= Time.unscaledDeltaTime;
        if (refreshT <= 0f) Refresh(w, p);
        float W = Screen.width, H = Screen.height;

        // Objective.
        var m = w.mode;
        if (m != null)
        {
            GUI.Label(new Rect(W * 0.5f - 400f, 70f, 800f, 22f), $"<b>{m.objective}</b>", centre);
            GUI.Label(new Rect(W * 0.5f - 400f, 90f, 800f, 20f), m.detail, new GUIStyle(centre) { fontSize = 11 });
        }
        if (w.bannerT > 0f && !string.IsNullOrEmpty(w.banner))
        {
            var o = GUI.color; GUI.color = new Color(1f, 0.95f, 0.7f, Mathf.Clamp01(w.bannerT * 2f));
            GUI.Label(new Rect(0f, H * 0.28f, W, 40f), w.banner, big);
            GUI.color = o;
        }
        // Feed.
        for (int i = 0; i < w.feed.Length; i++)
        {
            int k = (w.FeedHead - 1 - i + w.feed.Length * 2) % w.feed.Length;
            if (w.feed[k] == null || w.time - w.feedT[k] > 9f) continue;
            var o = GUI.color; GUI.color = w.feedC[k];
            GUI.Label(new Rect(W - 470f, 70f + i * 17f, 460f, 18f), w.feed[k], small);
            GUI.color = o;
        }

        // A strategic battle's command view has no pilot: its own HUD (SbStrategicHud) draws everything else.
        if (SpaceBattleSandbox.Strategic && (p == null || !p.alive || !p.isPlayer)) return;
        if (p == null || !p.alive)
        {
            GUI.Label(new Rect(0f, H * 0.5f, W, 40f), p != null && p.dying ? "ABANDON SHIP" : "Shot down — R to respawn, C to change craft", big);
            Help(W, H);
            return;
        }

        // Breach markers (boarding run).
        if (m != null && m.boardingRun && m.station != null && m.station.breachPoints != null)
            for (int i = 0; i < m.station.breachPoints.Length; i++)
            {
                Vector3 bp = m.station.World(m.station.breachPoints[i]);
                Vector3 sp = cam.WorldToScreenPoint(bp);
                if (sp.z <= 0f) continue;
                var g = ToGui(sp);
                Diamond(g, 12f, new Color(1f, 0.85f, 0.2f));
                GUI.Label(new Rect(g.x + 14f, g.y - 8f, 220f, 18f), $"{m.BreachName(i)} {(bp - p.pos).magnitude:0} m", small);
            }

        // Reticle: where the guns converge.
        if (!p.Capital)
        {
            Vector3 aim = cam.WorldToScreenPoint(p.pos + p.Fwd * 600f);
            if (aim.z > 0f)
            {
                var c = ToGui(aim);
                Color rc = p.overheatT > 0f ? new Color(1f, 0.4f, 0.2f, 0.9f) : new Color(0.7f, 1f, 0.8f, 0.9f);
                Box(new Rect(c.x - 12f, c.y - 1f, 8f, 2f), rc); Box(new Rect(c.x + 4f, c.y - 1f, 8f, 2f), rc);
                Box(new Rect(c.x - 1f, c.y - 12f, 2f, 8f), rc); Box(new Rect(c.x - 1f, c.y + 4f, 2f, 8f), rc);
                Ring(c, 20f, new Color(rc.r, rc.g, rc.b, 0.35f));
            }
            var stick = SpaceBattleSandbox.Stick;
            Vector2 sc = new Vector2(W * 0.5f, H * 0.5f);
            Ring(sc, 60f, new Color(1f, 1f, 1f, 0.08f));
            Dot(sc + new Vector2(stick.x, -stick.y) * 60f, 4f, new Color(1f, 1f, 1f, 0.5f));
        }
        else
        {
            Vector2 sc = new Vector2(W * 0.5f, H * 0.5f);
            Box(new Rect(sc.x - 10f, sc.y - 1f, 20f, 2f), new Color(1f, 0.9f, 0.6f, 0.8f)); Box(new Rect(sc.x - 1f, sc.y - 10f, 2f, 20f), new Color(1f, 0.9f, 0.6f, 0.8f));
        }

        // Target box, lead pip, lock.
        var t = p.target;
        if (t != null && t.alive && !t.dying)
        {
            Vector3 tc = t.AimPoint(-1);
            Vector3 sp = cam.WorldToScreenPoint(tc);
            if (sp.z > 0f)
            {
                var g = ToGui(sp);
                float pr = Mathf.Clamp(t.boundR / (sp.z * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) * H * 0.5f, 14f, H * 0.4f);
                Color tcCol = t.team == 0 ? new Color(0.5f, 0.8f, 1f) : new Color(1f, 0.45f, 0.35f);
                Brackets(g, pr, tcCol);
                GUI.Label(new Rect(g.x + pr + 6f, g.y - pr, 240f, 40f), targetText, small);
                // Lock brackets.
                var gg = p.Guided();
                if (gg != null && p.lockTarget == t && p.lockT > 0f && gg.ammo != 0)
                {
                    float k = Mathf.Clamp01(p.lockT / gg.spec.lockTime);
                    float lr = Mathf.Lerp(pr * 2.4f + 30f, pr + 4f, k);
                    Brackets(g, lr, p.locked ? new Color(1f, 0.15f, 0.1f) : new Color(1f, 0.8f, 0.2f, 0.8f), 12f, 3f);
                    if (p.locked) GUI.Label(new Rect(g.x - 40f, g.y + lr + 4f, 80f, 18f), "<b>LOCKED</b>", centre);
                }
                // Subsystem.
                if (p.targetSub >= 0 && p.targetSub < t.subs.Count)
                {
                    Vector3 ss = cam.WorldToScreenPoint(t.SubWorld(p.targetSub));
                    if (ss.z > 0f) { var sg = ToGui(ss); Diamond(sg, 9f, new Color(1f, 0.85f, 0.2f)); GUI.Label(new Rect(sg.x + 12f, sg.y - 8f, 260f, 18f), subText, small); }
                }
                // Lead.
                if (!p.Capital)
                {
                    var main = p.Gun(SbWeaponKind.Laser) ?? p.Gun(SbWeaponKind.Cannon);
                    float spd = main != null ? main.spec.speed : 900f;
                    Vector3 lead = SbMath.Lead(p.pos, p.vel, t, p.targetSub, spd);
                    Vector3 ls = cam.WorldToScreenPoint(lead);
                    if (ls.z > 0f && (lead - p.pos).sqrMagnitude < 2500f * 2500f) { var lg = ToGui(ls); Ring(lg, 9f, new Color(1f, 1f, 0.5f, 0.9f)); Dot(lg, 2.5f, new Color(1f, 1f, 0.5f, 1f)); }
                }
            }
            else EdgeArrow(cam, tc, new Color(1f, 0.5f, 0.4f), W, H);
        }

        // Incoming seeker.
        bool warn = false; Vector3 warnFrom = Vector3.zero;
        for (int i = 0; i < SbWorld.MaxRounds; i++)
        {
            ref var r = ref w.rounds[i];
            if (r.on && r.homing == p) { warn = true; warnFrom = r.pos; break; }
        }
        if (warn)
        {
            if (Mathf.Repeat(Time.unscaledTime * 4f, 1f) < 0.6f) { var o = GUI.color; GUI.color = new Color(1f, 0.25f, 0.2f); GUI.Label(new Rect(0f, H * 0.5f + 60f, W, 30f), "MISSILE", big); GUI.color = o; }
            EdgeArrow(cam, warnFrom, new Color(1f, 0.2f, 0.15f), W, H);
        }
        var guided = p.Guided();
        SbAudio.LockState(warn ? 3 : p.locked ? 2 : (guided != null && p.lockT > 0.05f && guided.ammo != 0) ? 1 : 0);

        Radar(w, p, new Vector2(W * 0.5f, H - 95f), 80f);

        // Bars.
        float x = 20f, y = H - 150f;
        GUI.Label(new Rect(x, y - 24f, 600f, 20f), statusText, label);
        Bar(x, y, 220f, p.Shield01, p.shieldBroken ? new Color(0.4f, 0.4f, 0.4f) : new Color(0.35f, 0.75f, 1f), p.shieldBroken ? "SHIELD DOWN" : "SHIELD");
        Bar(x, y + 16f, 220f, p.Hull01, Color.Lerp(new Color(1f, 0.25f, 0.2f), new Color(0.4f, 1f, 0.5f), p.Hull01), "HULL");
        if (!p.Capital)
        {
            Bar(x, y + 32f, 220f, p.boostFuel, new Color(1f, 0.85f, 0.3f), "BOOST");
            Bar(x, y + 48f, 220f, p.heat, p.overheatT > 0f ? new Color(1f, 0.2f, 0.1f) : new Color(1f, 0.55f, 0.2f), p.overheatT > 0f ? "OVERHEAT" : "HEAT");
            Bar(x, y + 64f, 220f, p.ctl.throttle, new Color(0.8f, 0.8f, 0.8f), "THROTTLE");
        }
        else
        {
            Bar(x, y + 32f, 220f, p.lanceCool > 0f ? 1f - p.lanceCool / SbSpecs.Lance.interval : p.lanceCharge, p.lanceCharging ? new Color(0.6f, 0.85f, 1f) : new Color(0.4f, 0.5f, 0.7f), p.lanceCool > 0f ? "LANCE RECHARGING" : p.lanceCharging ? "LANCE CHARGING" : "LANCE READY");
            Bar(x, y + 48f, 220f, p.ctl.throttle, new Color(0.8f, 0.8f, 0.8f), "THROTTLE");
        }
        GUI.Label(new Rect(x, y + 84f, 900f, 40f), capText, small);
        if (m != null && m.winner >= 0) GUI.Label(new Rect(0f, H * 0.38f, W, 30f), "Enter: play again · Backspace: leave", centre);
        Help(W, H);
    }

    void Help(float W, float H)
    {
        if (!ShowHelp) return;
        GUI.Label(new Rect(W - 560f, H - 64f, 550f, 60f), helpText, small);
    }

    void EdgeArrow(Camera cam, Vector3 world, Color c, float W, float H)
    {
        Vector3 local = cam.transform.InverseTransformPoint(world);
        Vector2 d = new Vector2(local.x, local.y);
        if (d.sqrMagnitude < 1e-4f) d = Vector2.down;
        d.Normalize();
        Vector2 ctr = new Vector2(W * 0.5f, H * 0.5f);
        Vector2 at = ctr + new Vector2(d.x, -d.y) * Mathf.Min(W, H) * 0.42f;
        Dot(at, 7f, c);
        Dot(at + new Vector2(d.x, -d.y) * 10f, 4f, c);
    }

    void Radar(SbWorld w, SbShip p, Vector2 c, float r)
    {
        Ring(c, r, new Color(0.5f, 0.8f, 1f, 0.35f));
        Ring(c, r * 0.5f, new Color(0.5f, 0.8f, 1f, 0.15f));
        Box(new Rect(c.x - 1f, c.y - r, 2f, r * 2f), new Color(0.5f, 0.8f, 1f, 0.08f));
        Box(new Rect(c.x - r, c.y - 1f, r * 2f, 2f), new Color(0.5f, 0.8f, 1f, 0.08f));
        float range = p.Capital ? 6000f : 3000f;
        Quaternion inv = Quaternion.Inverse(p.rot);
        for (int i = 0; i < w.ships.Count; i++)
        {
            var o = w.ships[i];
            if (!o.alive || o == p || o.jumped) continue;
            Vector3 l = inv * (o.pos - p.pos);
            Vector2 flat = new Vector2(l.x, l.z) / range;
            if (flat.sqrMagnitude > 1f) flat = flat.normalized;
            Vector2 at = c + new Vector2(flat.x, -flat.y) * r;
            Color col = o.team == 0 ? new Color(0.45f, 0.75f, 1f) : new Color(1f, 0.35f, 0.3f);
            if (w.mode != null && (o == w.mode.station || o == w.mode.flagRed)) col = new Color(1f, 0.85f, 0.25f);
            if (o == p.target) col = Color.white;
            float s = o.Capital ? 5f : 2.5f;
            Dot(at, s, col);
            float vert = Mathf.Clamp(l.y / range * r, -10f, 10f);
            if (Mathf.Abs(vert) > 1.5f) Box(new Rect(at.x - 0.5f, vert > 0f ? at.y - vert : at.y, 1f, Mathf.Abs(vert)), new Color(col.r, col.g, col.b, 0.6f));
        }
        for (int i = 0; i < SbWorld.MaxRounds; i++)
        {
            ref var rd = ref w.rounds[i];
            if (!rd.on || rd.homing != p) continue;
            Vector3 l = inv * (rd.pos - p.pos);
            Vector2 flat = new Vector2(l.x, l.z) / range;
            if (flat.sqrMagnitude > 1f) continue;
            Dot(c + new Vector2(flat.x, -flat.y) * r, 2f, new Color(1f, 1f, 0.3f));
        }
    }
}

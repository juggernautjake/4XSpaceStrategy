using System.Collections.Generic;
using TMPro;
using UnityEngine;

// ============================================================================================
// SHIP DESIGNER — PERFORMANCE (2026-12-10)
//
// Under the totals: every number the design hands to the game's systems, each one a line with a "why"
// tooltip on hover (TMP <link>), plus the design warnings (underpowered, sluggish, no sensors, guns that
// can't track fighters, thrust off-centre, a bare face). The numbers come from ShipDesignStats (ShipLayout /
// ShipPerformance) — what is shown here is what combat, movement and the duty systems read.
// ============================================================================================
public partial class ShipDesignerWindow
{
    TMP_Text perfText;
    readonly Dictionary<string, string> perfTips = new Dictionary<string, string>();
    string perfHover;
    int perfHoverLink = -1;   // the link index under the cursor last frame: GetLinkID allocates, so ask it only on a change

    /// Built with the stats column (BuildUI), under the totals.
    void BuildPerformanceText(RectTransform statsCol)
    {
        perfText = UIFactory.WrapText(statsCol, "", UITheme.SmallSize, UITheme.Text);
    }

    void Line(System.Text.StringBuilder sb, string id, string label, string value, string why)
    {
        perfTips[id] = why;
        sb.Append($"<link=\"{id}\">{L(label)}{value}</link>\n");
    }

    /// Fill the performance block (called at the end of BuildStats).
    void BuildPerformance(ShipDesignStats s)
    {
        if (perfText == null || s == null) return;
        perfTips.Clear();
        perfHoverLink = -1;
        var h = working.Hull;
        var sb = new System.Text.StringBuilder("\n<b>Performance</b>  <size=10><color=#9FB4C8>(hover a line for why)</color></size>\n");
        float massPerSize = DesignBalance.Current.hullMassPerSize;   // x the weighted size below (2026-12-14)

        // ---- movement ----
        Line(sb, "accel", "Acceleration", $"{s.acceleration:0.##}",
            $"Acceleration {s.acceleration:0.##} = thrust {s.thrust:0.#} / mass {s.mass:0.#}.\n" +
            $"Thrust counts only drives with a nozzle on open space, x power {s.powerFactor * 100f:0}%, x thrust line {s.thrustAlign * 100f:0}%.\n" +
            $"Mass = hull {working.WeightedSize * massPerSize:0.#} + every tile (armour heaviest, frame lightest).");
        s.ToUnit(out _, out _, out _, out int uSpeed, out int uSensor);
        Line(sb, "speed", "Top speed", $"{s.speed:0.#}  <size=10><color=#9FB4C8>(ship {uSpeed})</color></size>",
            $"Speed {s.speed:0.#} = hull base {(h != null ? h.baseSpeed : 0f):0.#} x (1 + sqrt {s.acceleration:0.##}) x role.\n" +
            $"As a built ship: {uSpeed} on the map. Drive blocks shot away in battle slow it (down to 40% with none left).");
        string turnCol = s.turnMult >= 1f ? "4DFF6E" : s.turnMult >= 0.8f ? "FFD27A" : "FF8A70";
        Line(sb, "turn", "Turning", $"<color=#{turnCol}>x{s.turnMult:0.##}</color>  <size=10><color=#9FB4C8>(spool-up x{s.spoolMult:0.##})</color></size>",
            $"Turn rate x{s.turnMult:0.##} = agility {s.agility:0.##} x handling {s.handling:0.##}.\n" +
            $"Agility = sqrt(acceleration {s.acceleration:0.##} / {s.refAccel:0.#}, typical for this hull), 0.6..1.5.\n" +
            $"Handling = how compact the mass is (a long thin hull or heavy tips turn slower), 0.8..1.2.\n" +
            $"Spool-up (rest to full speed) x{s.spoolMult:0.##}. Batteries swing onto targets at the same rate.");
        if (s.thrust > 0f)
            Line(sb, "align", "Thrust line", s.thrustAlign >= 0.999f ? "<color=#4DFF6E>on the centre of mass</color>" : $"<color=#FFB070>{s.thrustOffset:0.#} tiles off: -{(1f - s.thrustAlign) * 100f:0}% thrust</color>",
                $"The drives' combined push sits {s.thrustOffset:0.#} tiles off the centre of mass, across the keel.\n" +
                $"Past half a tile, every tile off wastes {ShipLayout.AlignPerTile * 100f:0}% of the thrust into yaw (at most {ShipLayout.AlignCap * 100f:0}%).\nBalance the drives either side of the keel line.");
        Line(sb, "evasion", "Evasion", $"{s.evasion * 100f:0}%",
            $"Evasion {s.evasion * 100f:0}% = (hull {(h != null ? h.baseEvasion * 100f : 0f):0}% + drive evasion / sqrt(mass / {massPerSize:0.#})) x role, at most 75%.\n" +
            "Turns hits into grazes: kinetic rounds lose up to half their damage, explosives 30%, energy 10% — less against a gun that tracks well.");

        // ---- defence ----
        string Pct(float v) => $"{v * 100f:0}%";
        Line(sb, "cover", "Armour cover", $"bow {Pct(s.cover[0])} · stbd {Pct(s.cover[1])} · stern {Pct(s.cover[2])} · port {Pct(s.cover[3])}",
            "Share of each face whose outermost tile is armour plate.\n" +
            $"A hit on that face meets armour x{ShipLayout.CoverLo:0.##} (bare) .. x{ShipLayout.CoverHi:0.##} (fully plated).\n" +
            "Plating outside drives and guns also keeps them working longer: blocks are knocked out from the side being hit, outermost first.");
        if (s.shield > 0.5f)
        {
            float ratio = Mathf.Clamp01(s.shieldRegen / s.shield);
            Line(sb, "shield", "Shield recharge", $"x{1f + 4f * ratio:0.##} quiet · {0.03f * ratio * 100f:0.#}%/day under fire",
                $"Capacity {s.shield:0}, regen {s.shieldRegen:0.#}/day: regen / capacity = {ratio:0.##}.\n" +
                "Out of combat the screen refills x(1 + 4 x that). Under fire it trickles back 3% of that share a day — Shield Capacitors keep a screen alive.\n" +
                (s.shieldTap > 0f ? $"Shield Tap: emitters touching a reactor regen +{s.shieldTap * 100f:0}%." : "Shield Tap: put shield blocks against a reactor for up to +30% regen."));
        }

        // ---- guns ----
        int guns = 0; float minTrack = 1f, maxTrack = 0f;
        foreach (var w in s.weapons)
        {
            if (!w.exposed || w.perDay <= 0f) continue;
            guns++; minTrack = Mathf.Min(minTrack, w.tracking); maxTrack = Mathf.Max(maxTrack, w.tracking);
        }
        if (guns > 0)
        {
            Line(sb, "fire", "Fire control", $"{s.fireControlSystems} / {s.weapons.Count} systems near a sensor",
                $"A weapon system with a tile within {ShipLayout.FireControlReach} tiles (through the hull) of a Sensor tile gets +{ShipLayout.FireControlTracking:0.##} tracking.\n" +
                (s.hasSensor || (h != null && h.squadron) ? "" : $"This design has NO sensor: every gun tracks {ShipLayout.BlindTracking:0.##} worse.\n") +
                "Tracking shrinks the crossing error against fast targets and the evasion graze.");
            Line(sb, "feed", "Reactor feed", $"{s.fedSystems} system{(s.fedSystems == 1 ? "" : "s")} touching a reactor",
                $"Energy guns touching a reactor fire +{ShipLayout.FeedRatePerContact * 100f:0}% faster per contact (cap +{ShipLayout.FeedRateCap * 100f:0}%);\n" +
                $"kinetic guns hit +{ShipLayout.FeedDamagePerContact * 100f:0}% harder per contact (cap +{ShipLayout.FeedDamageCap * 100f:0}%). Already in Damage/Day.");
            Line(sb, "track", "Tracking", $"{minTrack:0.##} .. {maxTrack:0.##}",
                "How well the guns follow a crossing target. In combat a mount's crossing error is x(1 - tracking) / (1 - its reference gun's),\n" +
                "and evasion grazes x(1.3 - tracking). Low-tracking heavy guns miss small fast ships; lasers, missiles and fire control fix it.\n" +
                "Range, accuracy (the dispersion cone) and tracking all fly with the built ship.");
        }
        Line(sb, "sensor", "Sensor reach", $"{uSensor}  <size=10><color=#9FB4C8>(fleet default 74)</color></size>",
            $"Sensors {s.sensor:0} x 1.5 = {uSensor} on the map: how far this ship sees through the fog and how far its squadron reacts to contacts.\n" +
            "Sensor tiles also give fire control to the guns near them.");

        // ---- duties ----
        if (s.labor > 0f)
            Line(sb, "labor", "Construction", $"{s.labor:0.#} labour",
                $"Labour = Construction Bays x 1{(s.fabrication > 0f ? $" x Fabrication Line +{s.fabrication * 100f:0}%" : "")}: how fast it builds stations and sites.\n" +
                "Fabrication Line: a Construction Bay touching a Mining Bay, +25% (cap +50%).");
        if (s.survey > 0f)
            Line(sb, "crew", "Research crew", $"{s.researchCrew:0.#}",
                $"Science Labs: survey {s.survey:0.##} x {ShipLayout.CrewPerSurvey:0} = {s.researchCrew:0.#} crew. Deep surveys run x(1 + crew / 24).\nScan speed itself comes from Sensor and Survey tiles.");
        if (s.mining > 0f)
            Line(sb, "mine", "Mining", $"+{s.miningRate:0.##} metal",
                $"Mining Bays x {ShipLayout.MinePerPoint:0.##}: what it adds to the empire's metal while parked at a world.");
        if (s.needsControl && s.controlRooms > 0)
            Line(sb, "spare", "Spare control", $"{s.spareControl:0}  <size=10><color=#9FB4C8>(+{Mathf.Min(5f, s.spareControl):0}% fleet attack as commander)</color></size>",
                "Control capacity the systems don't use. A flagship's spare control sharpens its fleet: +1% attack per point, at most +5%.");
        perfTips["blocks"] = "In battle, blocks are knocked out as the hull falls (half the tiles at zero hull), from the side being hit, outermost first:\n" +
                             "drives -> slower and slower to turn, gun blocks -> weaker mounts, then silent ones, shield blocks -> a smaller screen, reactors -> a smaller capacitor.\nRepairs give them back.";
        sb.Append("<link=\"blocks\"><size=10><color=#9FB4C8>Battle damage knocks out blocks (hover)</color></size></link>\n");

        AppendSynergies(sb, s);   // 2026-12-14 synergy: the "Synergies" section (ShipDesignerWindow.Synergy.cs)

        // ---- warnings ----
        var warn = new List<string>();
        if (s.powerFactor < 0.999f) warn.Add($"Power: {s.powerFactor * 100f:0}% — weapons, shields and drives throttled");
        if (guns > 0 && !s.hasSensor && (h == null || !h.squadron)) warn.Add("No sensors — every gun tracks worse, no fire control");
        if (guns > 0 && maxTrack < 0.35f) warn.Add($"Guns can't track fighters (best tracking {maxTrack:0.##}) — add lasers, missiles or a sensor near them");
        if (s.thrust > 0f && s.thrustAlign < 0.95f) warn.Add($"Thrust off-centre: -{(1f - s.thrustAlign) * 100f:0}% push");
        if (s.thrust <= 0f) warn.Add("No working drive — it barely moves");
        else if (s.turnMult < 0.8f) warn.Add($"Sluggish: turns at {s.turnMult * 100f:0}% of a typical {(h != null ? h.name : working.hull)}");
        // 2026-12-14: the design's weighted size (Master Outline hull sizes), as FtlRules reads it.
        if (FtlRules.DriveNeeded(working) > 0 && s.ftlDrive > 0f && s.ftlDrive < FtlRules.DriveNeeded(working))
            warn.Add($"FTL drive too small: {s.ftlDrive:0.#} of {FtlRules.DriveNeeded(working)} needed");
        bool plated = false; foreach (var p in working.parts) { var c = ShipComponents.Get(p.id); if (c != null && c.kind == ComponentKind.Armor && c.armor > 0f) { plated = true; break; } }
        if (plated && guns > 0)
            for (int f = 0; f < 4; f++)
                if (s.cover[f] <= 0.001f) { warn.Add($"No armour on the {ShipLayout.FaceName(f)}: hits there meet x{ShipLayout.CoverLo:0.##} armour"); break; }
        if (warn.Count > 0)
        {
            sb.Append("<color=#FFB070>");
            foreach (var w in warn) sb.Append("! ").Append(w).Append('\n');
            sb.Append("</color>");
        }
        perfText.text = sb.ToString();
        L3BuildSynergyLinks();   // 2026-12-14 synergy: the build view's links follow the stats
    }

    /// Hover tooltips on the performance lines (Update).
    void UpdatePerformanceHover()
    {
        if (perfText == null || !perfText.gameObject.activeInHierarchy) { ClearPerfHover(); return; }
        var canvas = perfText.canvas;
        Camera cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        int link = TMP_TextUtilities.FindIntersectingLink(perfText, Input.mousePosition, cam);
        if (link < 0 || link >= perfText.textInfo.linkCount) { ClearPerfHover(); return; }
        if (link == perfHoverLink) return;
        perfHoverLink = link;
        string id = perfText.textInfo.linkInfo[link].GetLinkID();
        if (id == perfHover) return;
        if (!perfTips.TryGetValue(id, out string tip)) { ClearPerfHover(); return; }
        perfHover = id;
        TooltipManager.Instance.ShowAtCursorDelayed(tip);
    }

    void ClearPerfHover()
    {
        perfHoverLink = -1;
        if (perfHover == null) return;
        perfHover = null;
        TooltipManager.HideIfAlive();
    }
}

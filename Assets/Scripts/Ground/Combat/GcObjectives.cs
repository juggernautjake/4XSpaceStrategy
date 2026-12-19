using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// CAPTURE POINTS AND THE BARS (2026-12-18, G6 direct control; ground-warfare-design.md §6)
//
// Design §6: "Blue / Red main bars: each side's total strength. Green bar under each: that side's
// supply. No time limit." A side loses when its strength falls below the BREAK POINT (30%: the units
// rout), when its supply runs out, or when the other side completes the objective. "Capture points are
// taken by standing in them uncontested, and fill a ring."
//
//   capture   standing in a point (radius 14 m) uncontested moves its ring toward your side, faster with
//             more soldiers (up to 3); contested, it freezes. A full ring makes it yours; draining an
//             owned ring through the middle neutralises it first.
//   strength  falls 1.5 per soldier lost (2 for the player); the side holding MORE points drains the
//             other's by 0.12 / s per point of difference (the points "tick the bars").
//   supply    the attacker (blue) spends supply on every round fired and every call-in; supply drops
//             refill it. The defender (red) is supplied from its depot point: lose the depot and its
//             supply drains.
//   victory   below the break point or out of supply = defeat; holding EVERY point for 30 s = victory.
// ============================================================================================
public sealed class GcObjectives
{
    public sealed class Point
    {
        public string name;
        public Vector3 pos;
        public float radius = 14f;
        public int owner = -1;
        public float progress;         // -1 red .. +1 blue
        public bool contested, depot;
        public readonly int[] count = new int[2];
        /// Metres added to this point's score in ChooseFor (0 = as before). A staged battle (StationAssault)
        /// raises it on points whose stage is over, so squads stop doubling back to them.
        public float bias;
    }

    readonly GcWorld w;
    public readonly List<Point> points = new List<Point>();
    public float holdAllT;
    public const float HoldAllToWin = 30f;

    public GcObjectives(GcWorld world) { w = world; }

    public Point Add(string name, Vector3 pos, int owner, bool depot = false)
    {
        var p = new Point { name = name, pos = w.OnGround(pos), owner = owner, progress = owner == 0 ? 1f : owner == 1 ? -1f : 0f, depot = depot };
        points.Add(p);
        return p;
    }

    public int Owned(int team) { int n = 0; foreach (var p in points) if (p.owner == team) n++; return n; }

    public void Tick(float dt)
    {
        foreach (var p in points)
        {
            p.count[0] = p.count[1] = 0;
            foreach (var c in w.all)
            {
                if (c.life != GcLife.Alive) continue;
                Vector3 d = c.pos - p.pos;
                if (Mathf.Abs(d.y) > 8f) continue;
                d.y = 0f;
                if (d.sqrMagnitude <= p.radius * p.radius) p.count[c.team]++;
            }
            p.contested = p.count[0] > 0 && p.count[1] > 0;
            if (p.contested) continue;
            float rate = 0.09f;
            int before = p.owner;
            if (p.count[0] > 0) p.progress = Mathf.Min(1f, p.progress + rate * Mathf.Min(3, p.count[0]) * dt);
            else if (p.count[1] > 0) p.progress = Mathf.Max(-1f, p.progress - rate * Mathf.Min(3, p.count[1]) * dt);
            else continue;
            if (p.progress >= 1f) p.owner = 0;
            else if (p.progress <= -1f) p.owner = 1;
            else if ((p.owner == 0 && p.progress < 0f) || (p.owner == 1 && p.progress > 0f)) p.owner = -1;
            if (p.owner != before)
            {
                string what = p.owner < 0 ? $"{p.name} neutralised" : $"{p.name} captured by {(p.owner == 0 ? "Blue" : "Red")}";
                w.AddFeed(what, p.owner < 0 ? Color.white : w.teamColor[p.owner]);
                if (p.owner >= 0) GcAudio.Capture(p.owner == 0);
                w.Message(what);
            }
        }
        if (w.winner >= 0 || w.barsOff) return;
        // Bars.
        int diff = Owned(0) - Owned(1);
        if (diff > 0) w.strength[1] = Mathf.Max(0f, w.strength[1] - 0.12f * diff * dt);
        else if (diff < 0) w.strength[0] = Mathf.Max(0f, w.strength[0] + 0.12f * diff * dt);
        foreach (var p in points) if (p.depot && p.owner == 0) w.supply[1] = Mathf.Max(0f, w.supply[1] - 0.5f * dt);
        // Victory.
        if (points.Count > 0 && Owned(0) == points.Count) holdAllT += dt; else holdAllT = 0f;
        if (holdAllT >= HoldAllToWin) End(0, "Blue holds every objective.");
        else if (points.Count > 0 && Owned(1) == points.Count && w.Alive(0) == 0) End(1, "Red holds the field.");
        for (int t = 0; t < 2 && w.winner < 0; t++)
        {
            if (w.strength[t] <= GcWorld.BreakPoint) End(1 - t, $"{(t == 0 ? "Blue" : "Red")} broke (strength under {GcWorld.BreakPoint:0}%).");
            else if (w.supply[t] <= 0f) End(1 - t, $"{(t == 0 ? "Blue" : "Red")} ran out of supply.");
        }
    }

    public void End(int winner, string why)
    {
        w.winner = winner;
        w.result = (winner == 0 ? "VICTORY — " : "DEFEAT — ") + why;
        w.AddFeed(w.result, w.teamColor[winner]);
        w.Message(w.result);
        // The losing side routs: AI stops pushing (stays where it is) — the player can keep playing.
    }

    /// The point a squad of `team` should go for: the nearest one it does not hold (contested ones
    /// first), else the one of its own the enemy is taking.
    public int ChooseFor(int team, Vector3 from)
    {
        int best = -1; float bestScore = float.MaxValue;
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i];
            float d = Vector3.Distance(from, p.pos);
            float score;
            if (p.owner != team) score = d * (p.contested ? 0.6f : 1f);
            else
            {
                bool threatened = team == 0 ? p.progress < 0.9f : p.progress > -0.9f;
                score = threatened ? d * 0.8f : d + 2000f;
            }
            score += p.bias;
            score += Random.Range(0f, 60f);   // spread the squads out
            if (score < bestScore) { bestScore = score; best = i; }
        }
        return best;
    }
}

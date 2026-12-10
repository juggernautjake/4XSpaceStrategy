using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// THE SWEEP LINE ON THE MAP (2026-10-11; band survey 2026-12-10)
//
// A survey sweeps the world in BANDS of grid rows (Survey.cs): the equator band first, then outward,
// each band left to right across the whole map. This component sits on a map's content rect (the
// planet's map and each moon's) and draws, per frame, for every band being swept:
//
//   the SWEEP LINE  a bright vertical line at the band's real progress (Block.frac), with a soft glow;
//   the WAKE        a translucent strip just behind the line, as wide as the fog's fade-in, where the
//                   ground is still resolving, with a thin horizontal scanline drifting up and down it
//                   (the "scanline shimmer");
//   the FRAME       the band's outline — on moon panes for level 1 (the host map draws its own band
//                   marker), and always for the level-2 front, in the colour of the index layer.
//
// Everything is in MAP-NORMALISED anchors (0..1 of the content rect), so it pans and zooms with the map.
// The line moves with the game state, and the shimmer runs on SCALED time, so all of it stops when the
// game is paused. POOLED: nothing allocates per frame.
// ============================================================================================
public class SurveyMapScan : MonoBehaviour
{
    Func<CelestialBody> who;
    bool drawGroundFrames;
    RectTransform layer;

    class Mark
    {
        public RectTransform root;
        public Image[] edges = new Image[4];
        public RectTransform line, glow, wake, scan;
        public Image lineImg, glowImg, wakeImg, scanImg;
    }

    readonly List<Mark> marks = new List<Mark>();
    static readonly Survey.Block[] scratch = new Survey.Block[8 * Survey.MaxHeads];

    public static SurveyMapScan Attach(RectTransform mapContent, Func<CelestialBody> who, bool drawGroundFrames)
    {
        if (mapContent == null) return null;
        var go = UIFactory.NewUI(mapContent, "SurveyScan");
        var s = go.AddComponent<SurveyMapScan>();
        s.who = who;
        s.drawGroundFrames = drawGroundFrames;
        s.layer = go.GetComponent<RectTransform>();
        UIFactory.Stretch(s.layer);
        return s;
    }

    Mark Make()
    {
        var m = new Mark();
        m.root = UIFactory.NewUI(layer, "Band").GetComponent<RectTransform>();
        m.root.pivot = new Vector2(0.5f, 0.5f);

        m.wakeImg = UIFactory.Panel(m.root, "Wake", Color.white); m.wakeImg.raycastTarget = false;
        m.scanImg = UIFactory.Panel(m.root, "Scanline", Color.white); m.scanImg.raycastTarget = false;
        m.glowImg = UIFactory.Panel(m.root, "Glow", Color.white); m.glowImg.raycastTarget = false;
        m.lineImg = UIFactory.Panel(m.root, "Line", Color.white); m.lineImg.raycastTarget = false;
        m.wake = m.wakeImg.rectTransform; m.scan = m.scanImg.rectTransform;
        m.glow = m.glowImg.rectTransform; m.line = m.lineImg.rectTransform;

        for (int i = 0; i < 4; i++)
        {
            m.edges[i] = UIFactory.Panel(m.root, "Edge", Color.white);
            m.edges[i].raycastTarget = false;
        }
        Edge(m.edges[0].rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -1), Vector2.zero);
        Edge(m.edges[1].rectTransform, new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, 1));
        Edge(m.edges[2].rectTransform, new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(1, 0));
        Edge(m.edges[3].rectTransform, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-1, 0), Vector2.zero);

        m.root.gameObject.SetActive(false);
        marks.Add(m);
        return m;
    }

    static void Edge(RectTransform e, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        e.anchorMin = aMin; e.anchorMax = aMax; e.offsetMin = oMin; e.offsetMax = oMax;
    }

    void LateUpdate()
    {
        var b = who != null ? who() : null;
        int used = 0;
        if (b != null && b.surface != null && !GameMode.DevMode)
        {
            int w = Mathf.Max(1, MapMetrics.SurfW(b)), h = Mathf.Max(1, MapMetrics.SurfH(b));
            float wake = Mathf.Clamp01(Survey.FadeColumns(b) / w);

            // Scaled time: the shimmer stops with the game.
            float t = Time.time;
            float shimmer = 0.5f + 0.5f * Mathf.Sin(t * 7.3f);
            float scanY = Mathf.PingPong(t * 0.9f, 1f);

            // Level 1: every band a ship is sweeping.
            if (!b.Surveyed)
            {
                int n = Survey.ActiveBlocks(b, scratch);
                var lineCol = new Color(0.92f, 0.98f, 1f, Mathf.Lerp(0.85f, 1f, shimmer));
                var frameCol = new Color(1f, 1f, 1f, drawGroundFrames ? Mathf.Lerp(0.45f, 0.70f, shimmer) : 0f);
                for (int i = 0; i < n; i++)
                {
                    var m = used < marks.Count ? marks[used] : Make();
                    used++;
                    Place(m, scratch[i], w, h, wake, lineCol, frameCol, shimmer, scanY);
                }
            }

            // Level 2: the deep-survey front, in the colour of the index layer the band is reading.
            int d = Survey.DeepFrontBlocks(b, scratch);
            if (d > 0)
            {
                var k = Survey.CurrentIndex(b);
                Color ic = k != SurfaceIndexKind.None ? SurfaceIndex.Outline(k) : UITheme.Good;
                var lineCol = new Color(Mathf.Lerp(ic.r, 1f, 0.5f), Mathf.Lerp(ic.g, 1f, 0.5f), Mathf.Lerp(ic.b, 1f, 0.5f), Mathf.Lerp(0.85f, 1f, shimmer));
                var frameCol = new Color(ic.r, ic.g, ic.b, Mathf.Lerp(0.55f, 0.85f, shimmer));
                for (int i = 0; i < d; i++)
                {
                    var m = used < marks.Count ? marks[used] : Make();
                    used++;
                    Place(m, scratch[i], w, h, wake, lineCol, frameCol, shimmer, scanY);
                }
            }
        }

        for (int i = used; i < marks.Count; i++)
            if (marks[i].root.gameObject.activeSelf) marks[i].root.gameObject.SetActive(false);
    }

    static void Place(Mark m, Survey.Block blk, int w, int h, float wake, Color lineCol, Color frameCol, float shimmer, float scanY)
    {
        if (!m.root.gameObject.activeSelf) m.root.gameObject.SetActive(true);

        // A band is the full map width (x0 = 0), so it never straddles the seam.
        float x0 = blk.x0 / (float)w;
        float x1 = Mathf.Min(1f, (blk.x0 + blk.w) / (float)w);
        float y0 = blk.y0 / (float)h;
        float y1 = Mathf.Min(1f, (blk.y0 + blk.h) / (float)h);
        m.root.anchorMin = new Vector2(x0, y0);
        m.root.anchorMax = new Vector2(x1, y1);
        m.root.offsetMin = Vector2.zero; m.root.offsetMax = Vector2.zero;

        bool frame = frameCol.a > 0f;
        for (int i = 0; i < 4; i++)
        {
            if (m.edges[i].enabled != frame) m.edges[i].enabled = frame;
            if (frame) m.edges[i].color = frameCol;
        }

        float f = Mathf.Clamp01(blk.frac);

        // The line and its glow, centred on the sweep position.
        Vertical(m.line, f, 2f);
        m.lineImg.color = lineCol;
        Vertical(m.glow, f, 8f);
        var gc = lineCol; gc.a *= 0.22f;
        m.glowImg.color = gc;

        // The wake: the strip behind the line where the ground is still fading in.
        float from = Mathf.Max(0f, f - wake);
        m.wake.anchorMin = new Vector2(from, 0f); m.wake.anchorMax = new Vector2(f, 1f);
        m.wake.offsetMin = Vector2.zero; m.wake.offsetMax = Vector2.zero;
        var wc = lineCol; wc.a = Mathf.Lerp(0.07f, 0.14f, shimmer);
        m.wakeImg.color = wc;

        // A one-pixel scanline drifting up and down the wake.
        m.scan.anchorMin = new Vector2(from, scanY); m.scan.anchorMax = new Vector2(f, scanY);
        m.scan.offsetMin = new Vector2(0f, -0.5f); m.scan.offsetMax = new Vector2(0f, 0.5f);
        var sc = lineCol; sc.a *= 0.45f;
        m.scanImg.color = sc;
    }

    static void Vertical(RectTransform rt, float f, float thick)
    {
        rt.anchorMin = new Vector2(f, 0f); rt.anchorMax = new Vector2(f, 1f);
        rt.offsetMin = new Vector2(-thick * 0.5f, 0f); rt.offsetMax = new Vector2(thick * 0.5f, 0f);
    }
}

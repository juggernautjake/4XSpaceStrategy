using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

// ============================================================================================
// SELECTION HIGHLIGHT (2026-12-18, Jacob: "The selection circle doesn't really work whenever we hover over
// planets and stars and stuff. I think we need the object to just kind of have a selection glow all around the
// object whenever we hover the cursor over it, and then if we select it, it gets an outline around it. The
// outlining should work on any object that we select, and regardless of the camera angle and movement, the
// outline should still fit on the ship or object no matter what angle we are seeing it from")
//
// A screen-space silhouette effect, so it fits whatever shape is on screen from any angle:
//   1. MASK   every renderer of the hovered and selected objects is drawn flat into a small R8G8 target
//             (R = selected, G = hovered), with no depth test, so the whole silhouette counts even behind
//             something else.
//   2. COMPOSITE one full-screen triangle reads the mask round each pixel: a crisp accent OUTLINE just outside
//             the selected silhouette, a soft white GLOW fading out round the hovered one (plus a faint sheen
//             over it). Drawn after transparents (over air shells and coronas) and before post, so it blooms.
// Only an object's own solid parts make the silhouette: opaque renderers that are on, not the orbit line, the
// air/cloud shells, coronas, plumes, and nothing belonging to another clickable body nested under it.
//
// Who feeds it: NameplateManager (the hovered world/star/ship from MapPicker, the selected world) via
// SetHover / SetSelectedBody each frame; the selected ships come straight from UnitSelection. Nothing to
// draw = no passes queued, so it costs nothing while idle. Shaders: Resources/Shaders/SelectionMask and
// SelectionComposite. If either is missing the old flat rings stay in charge (Ready = false).
// ============================================================================================
public static class SelectionHighlight
{
    const int MaxSelectedShips = 64;
    const int RefreshFrames = 20;   // re-gather an object's renderers this often (LOD swaps, plumes, damage)

    static readonly List<Transform> hoverRoots = new List<Transform>();
    static Transform selectedBody;
    static int hoverFrame = -1, selectFrame = -1;
    static float selectPopAt = -10f;
    static Transform lastPopTarget;

    internal static readonly List<Renderer> SelRenderers = new List<Renderer>();
    internal static readonly List<Renderer> HovRenderers = new List<Renderer>();

    class Cached { public readonly List<Renderer> list = new List<Renderer>(); public int frame = -999; }
    static readonly Dictionary<Transform, Cached> cache = new Dictionary<Transform, Cached>();

    static bool hooked, failed;
    static SelectionHighlightPass pass;
    static Material maskMat, compMat;

    static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");
    static readonly int GlowColorId = Shader.PropertyToID("_GlowColor");
    static readonly int OutlinePxId = Shader.PropertyToID("_OutlinePx");
    static readonly int GlowPxId = Shader.PropertyToID("_GlowPx");

    /// Test / tool hook: glow this as if hovered, every frame, until cleared (screenshots without a mouse).
    public static Transform ForceHover;

    /// The effect is available (shaders found). When false, callers keep their flat-ring fallback.
    public static bool Ready { get { Ensure(); return !failed; } }

    /// Hover target(s) for this frame (null / empty clears). Called every frame by whoever owns hover.
    public static void SetHover(Transform t)
    {
        hoverRoots.Clear();
        if (t != null) hoverRoots.Add(t);
        hoverFrame = Time.frameCount;
    }

    public static void SetHover(IReadOnlyList<Transform> ts)
    {
        hoverRoots.Clear();
        if (ts != null) for (int i = 0; i < ts.Count; i++) if (ts[i] != null) hoverRoots.Add(ts[i]);
        hoverFrame = Time.frameCount;
    }

    /// The selected world or star this frame (null clears).
    public static void SetSelectedBody(Transform t)
    {
        selectedBody = t;
        selectFrame = Time.frameCount;
    }

    /// True if `t` has at least one solid renderer on screen to outline (else use a flat marker).
    public static bool HasVisible(Transform t)
    {
        if (t == null || !Ready) return false;
        var l = Gather(t);
        for (int i = 0; i < l.Count; i++) if (l[i] != null && l[i].isVisible) return true;
        return false;
    }

    // ---------------------------------------------------------------------------------------------

    static void Ensure()
    {
        if (hooked) return;
        hooked = true;
        var ms = Resources.Load<Shader>("Shaders/SelectionMask");
        var cs = Resources.Load<Shader>("Shaders/SelectionComposite");
        if (ms == null || cs == null || !ms.isSupported || !cs.isSupported)
        {
            failed = true;
            Debug.LogWarning("SelectionHighlight: Resources/Shaders/SelectionMask or SelectionComposite missing - using flat rings.");
            return;
        }
        maskMat = new Material(ms) { name = "Selection Mask", hideFlags = HideFlags.DontSave };
        compMat = new Material(cs) { name = "Selection Composite", hideFlags = HideFlags.DontSave };
        pass = new SelectionHighlightPass { maskMat = maskMat, compMat = compMat };
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        var go = new GameObject("SelectionHighlight");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<SelectionHighlightDriver>();
    }

    /// Gather this frame's renderer lists and the composite's look. Run from the driver's LateUpdate.
    internal static void Collect()
    {
        SelRenderers.Clear();
        HovRenderers.Clear();
        if (failed) return;
        int f = Time.frameCount;

        // Selected: the world/star (if fed this frame or last) and every selected ship whose model is drawn.
        Transform popTarget = null;
        if (selectedBody != null && f - selectFrame <= 1) { AddAll(SelRenderers, selectedBody); popTarget = selectedBody; }
        var ships = UnitSelection.Selected;
        if (ships != null)
        {
            int n = 0;
            for (int i = 0; i < ships.Count && n < MaxSelectedShips; i++)
            {
                var t = UnitVisuals.TransformOf(ships[i]);
                if (t == null) continue;
                AddAll(SelRenderers, t); n++;
                if (popTarget == null) popTarget = t;
            }
        }
        if (popTarget != lastPopTarget) { lastPopTarget = popTarget; if (popTarget != null) selectPopAt = Time.unscaledTime; }

        if (ForceHover != null) AddAll(HovRenderers, ForceHover);
        if (f - hoverFrame <= 1)
            for (int i = 0; i < hoverRoots.Count; i++) if (hoverRoots[i] != null) AddAll(HovRenderers, hoverRoots[i]);

        // Look: the outline pops in wide and settles; it breathes very slightly. Widths scale with resolution.
        float scale = Mathf.Max(1f, Screen.height / 1080f);
        float pop = Mathf.Clamp01((Time.unscaledTime - selectPopAt) / 0.2f);
        float popW = Mathf.Lerp(2.2f, 1f, 1f - (1f - pop) * (1f - pop));
        float breathe = 0.9f + 0.1f * Mathf.Sin(Time.unscaledTime * 3f);
        // Light cyan-green outline with a dark edge behind it (in the shader): it
        // reads on a white star, a blue ocean world and black space. Light blue hover glow.
        compMat.SetColor(OutlineColorId, new Color(0.45f, 1.0f, 0.80f, breathe));
        compMat.SetColor(GlowColorId, new Color(0.40f, 0.72f, 1.0f, 0.95f));
        compMat.SetFloat(OutlinePxId, 4f * scale * popW);
        compMat.SetFloat(GlowPxId, 18f * scale);

        // Forget objects that are gone.
        if ((f & 255) == 0)
        {
            var dead = new List<Transform>();
            foreach (var kv in cache) if (kv.Key == null) dead.Add(kv.Key);
            foreach (var d in dead) cache.Remove(d);
        }
    }

    static void AddAll(List<Renderer> into, Transform root)
    {
        var l = Gather(root);
        for (int i = 0; i < l.Count; i++)
        {
            var r = l[i];
            if (r != null && r.enabled && r.gameObject.activeInHierarchy && !into.Contains(r)) into.Add(r);
        }
    }

    static readonly List<Renderer> scratch = new List<Renderer>();

    static List<Renderer> Gather(Transform root)
    {
        if (!cache.TryGetValue(root, out var c)) { c = new Cached(); cache[root] = c; }
        if (Time.frameCount - c.frame < RefreshFrames) return c.list;
        c.frame = Time.frameCount;
        c.list.Clear();
        scratch.Clear();
        root.GetComponentsInChildren(true, scratch);
        foreach (var r in scratch)
        {
            if (r == null || r is LineRenderer || r is TrailRenderer || r is ParticleSystemRenderer) continue;
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            var m = r.sharedMaterial;
            if (m == null || m.renderQueue > 2500) continue;                 // air, clouds, coronas, plumes, glows
            if (r.gameObject.name == "SelectionGlow") continue;
            if (OwnedByOtherBody(r.transform, root)) continue;                // a moon or station nested under it
            c.list.Add(r);
        }
        return c.list;
    }

    static bool OwnedByOtherBody(Transform t, Transform root)
    {
        for (var p = t; p != null && p != root; p = p.parent)
            if (p.GetComponent<PlanetClick>() != null) return true;
        return false;
    }

    static void OnBeginCamera(ScriptableRenderContext context, Camera cam)
    {
        if (failed || pass == null || cam == null) return;
        if (SelRenderers.Count == 0 && HovRenderers.Count == 0) return;
        if (cam.cameraType != CameraType.Game) return;
        var data = cam.GetUniversalAdditionalCameraData();
        if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null) return;
        data.scriptableRenderer.EnqueuePass(pass);
    }
}

/// Collects the frame's highlight lists after everything has moved and swapped LODs.
public class SelectionHighlightDriver : MonoBehaviour
{
    void LateUpdate() => SelectionHighlight.Collect();
}

/// The two render passes. See SelectionHighlight's header.
public class SelectionHighlightPass : ScriptableRenderPass
{
    public Material maskMat, compMat;

    class MaskData { public List<Renderer> sel, hov; public Material mat; }
    class CompData { public TextureHandle mask; public Material mat; }

    static readonly int MaskId = Shader.PropertyToID("_SelMask");

    public SelectionHighlightPass() { renderPassEvent = RenderPassEvent.AfterRenderingTransparents; }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        var resources = frameData.Get<UniversalResourceData>();
        var cameraData = frameData.Get<UniversalCameraData>();
        if (resources.isActiveTargetBackBuffer) return;   // the mask and the target must share a convention
        int w = Mathf.Max(1, cameraData.scaledWidth), h = Mathf.Max(1, cameraData.scaledHeight);

        var desc = new TextureDesc(w, h)
        {
            format = GraphicsFormat.R8G8_UNorm,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            clearBuffer = true,
            clearColor = Color.clear,
            name = "SelectionMask",
        };
        TextureHandle mask = renderGraph.CreateTexture(desc);

        using (var builder = renderGraph.AddRasterRenderPass<MaskData>("Selection mask", out var data))
        {
            data.sel = SelectionHighlight.SelRenderers;
            data.hov = SelectionHighlight.HovRenderers;
            data.mat = maskMat;
            builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc((MaskData d, RasterGraphContext ctx) =>
            {
                Draw(ctx.cmd, d.sel, d.mat, 0);
                Draw(ctx.cmd, d.hov, d.mat, 1);
            });
        }

        using (var builder = renderGraph.AddRasterRenderPass<CompData>("Selection composite", out var data))
        {
            data.mask = mask;
            data.mat = compMat;
            builder.UseTexture(mask, AccessFlags.Read);
            builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc((CompData d, RasterGraphContext ctx) =>
            {
                d.mat.SetTexture(MaskId, (Texture)d.mask);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, d.mat, 0, MeshTopology.Triangles, 3);
            });
        }
    }

    static void Draw(RasterCommandBuffer cmd, List<Renderer> list, Material mat, int shaderPass)
    {
        for (int i = 0; i < list.Count; i++)
        {
            var r = list[i];
            if (r == null) continue;
            int subs = 1;
            if (r is MeshRenderer)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                subs = mf.sharedMesh.subMeshCount;
            }
            else if (r is SkinnedMeshRenderer smr)
            {
                if (smr.sharedMesh == null) continue;
                subs = smr.sharedMesh.subMeshCount;
            }
            for (int s = 0; s < subs; s++) cmd.DrawRenderer(r, mat, s, shaderPass);
        }
    }
}

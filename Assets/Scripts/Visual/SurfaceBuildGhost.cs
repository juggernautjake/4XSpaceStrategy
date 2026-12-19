using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// PLACEMENT GHOST (2026-12-19).
///
/// While a structure is held for placement in the 3D surface view (SurfaceToolsUI), a translucent copy of
/// its REAL model stands on the cells under the cursor: green when it can go there, red when it can't. It
/// is the same BuildingModels mesh the globe will draw once it is built (the full model, standing on its
/// category apron), placed by the same matrix (SurfaceBuildings3D.CellMatrix: on the cell's patch of the
/// sphere, on the terrain relief, turned by the held rotation, heights × GlobeHeight), with the same
/// per-cell variant and role (anchor / fill / single), so what the ghost shows is what goes up.
///
/// HOW IT IS USED. Immediate mode: SurfaceToolsUI calls Show(...) every frame it wants a ghost (from Update,
/// in Interact); the ghost draws in LateUpdate only on a frame it was asked for, so letting go of the
/// building, leaving the view or moving off the globe simply stops it. Several Show calls in one frame add
/// groups (a painted farm's accepted cells in green plus the hovered cell in red).
///
/// DRAWING. Graphics.RenderMeshInstanced with the Buildings/Ghost shader (Resources/Shaders/BuildingGhost.
/// shader: a depth-only pre-pass, then tinted glass with a rim), the matrices passed through
/// RenderOrigin.ToRender like SurfaceBuildings3D's, and only into the main camera. Nothing is created per
/// frame but the batch lists' contents. A cell's full model is built (BuildingModels.Get, cached for the
/// session) at most MaxBuildsPerFrame a frame, so picking up a big building never hitches; a cell whose
/// model isn't built yet sits that frame out.
///
/// Off switch: SurfaceBuildGhost.Enabled.
public class SurfaceBuildGhost : MonoBehaviour
{
    public static bool Enabled = true;

    static SurfaceBuildGhost instance;
    static Material material;
    static bool shaderMissing;

    const int MaxBuildsPerFrame = 2;
    /// Lifts the ghost a hair off its cell (fraction of the globe radius) so its apron doesn't z-fight the
    /// ground or a building already there.
    const float Lift = 0.0006f;

    static readonly Color OkColour = new Color(0.40f, 1.00f, 0.55f, 0.42f);
    static readonly Color BadColour = new Color(1.00f, 0.32f, 0.26f, 0.42f);

    sealed class Group
    {
        public SurfaceBuildingType type;
        public int rotation;
        public bool ok;
        public readonly List<Vector2Int> cells = new List<Vector2Int>(16);
    }

    static int askedFrame = -1;
    static CelestialBody askedBody;
    static readonly List<Group> groups = new List<Group>();
    static readonly Stack<Group> spare = new Stack<Group>();

    readonly Dictionary<long, Mesh> meshes = new Dictionary<long, Mesh>();
    readonly Dictionary<Mesh, List<Matrix4x4>> okBatches = new Dictionary<Mesh, List<Matrix4x4>>();
    readonly Dictionary<Mesh, List<Matrix4x4>> badBatches = new Dictionary<Mesh, List<Matrix4x4>>();
    MaterialPropertyBlock okProps, badProps;
    int buildsThisFrame;

    /// Ask for a ghost of `t` on these cells this frame (cells = the footprint as SurfaceBuildingDatabase
    /// .Footprint gives it). `ok` picks green or red. Call every frame the ghost should show.
    public static void Show(CelestialBody b, SurfaceBuildingType t, IReadOnlyList<Vector2Int> cells, int rotation, bool ok)
    {
        if (!Enabled || b == null || cells == null || cells.Count == 0) return;
        Ensure();
        int f = Time.frameCount;
        if (askedFrame != f || askedBody != b)
        {
            foreach (var g in groups) spare.Push(g);
            groups.Clear();
            askedFrame = f; askedBody = b;
        }
        var grp = spare.Count > 0 ? spare.Pop() : new Group();
        grp.type = t; grp.rotation = rotation & 3; grp.ok = ok;
        grp.cells.Clear();
        for (int i = 0; i < cells.Count; i++) grp.cells.Add(cells[i]);
        groups.Add(grp);
    }

    /// One cell (a painted building's hovered tile).
    public static void ShowCell(CelestialBody b, SurfaceBuildingType t, Vector2Int cell, bool ok)
    {
        one[0] = cell;
        Show(b, t, one, 0, ok);
    }
    static readonly Vector2Int[] one = new Vector2Int[1];

    static void Ensure()
    {
        if (instance != null) return;
        var go = new GameObject("SurfaceBuildGhost");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<SurfaceBuildGhost>();
    }

    static Material Mat
    {
        get
        {
            if (material != null || shaderMissing) return material;
            var sh = Shader.Find("Buildings/Ghost");
            if (sh == null || !sh.isSupported)
            {
                shaderMissing = true;
                Debug.LogWarning("[SurfaceBuildGhost] shader Buildings/Ghost not found or unsupported; no placement ghost.");
                return null;
            }
            material = new Material(sh) { name = "BuildingGhost", enableInstancing = true, hideFlags = HideFlags.DontSave };
            return material;
        }
    }

    Mesh MeshFor(SurfaceBuildingType t, int variant, BuildingModels.Role role)
    {
        long key = ((long)(int)t << 8) | ((long)(variant & 7) << 4) | (long)role;
        if (meshes.TryGetValue(key, out var m) && m != null) return m;
        if (buildsThisFrame >= MaxBuildsPerFrame) return null;
        buildsThisFrame++;
        m = BuildingModels.Get(t, 1, variant, role, false, 0, true).mesh;   // a new building is level 1
        meshes[key] = m;
        return m;
    }

    void LateUpdate()
    {
        buildsThisFrame = 0;
        if (!Enabled || askedFrame != Time.frameCount || askedBody == null || groups.Count == 0) return;
        var b = askedBody;
        var globe = GlobeSurface.Of(b);
        var cam = Camera.main;
        var mat = Mat;
        if (globe == null || cam == null || mat == null || b.surface == null) return;

        foreach (var l in okBatches.Values) l.Clear();
        foreach (var l in badBatches.Values) l.Clear();

        // In the main camera's render frame (RenderOrigin: the landed world at the origin), like the buildings.
        Matrix4x4 l2w = RenderOrigin.ToRender(globe.transform.localToWorldMatrix);
        foreach (var g in groups)
        {
            var cells = g.cells;
            int anchor = AnchorIndex(cells);
            var into = g.ok ? okBatches : badBatches;
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                // Exactly SurfaceBuildings3D.RebuildModels' choice of model and turn for this cell.
                var role = BuildingModels.RoleFor(i == anchor, i, cells.Count);
                int v = BuildingModels.VariantOf(c.x, c.y, (int)g.type);
                var mesh = MeshFor(g.type, v & 1, role);
                if (mesh == null) continue;
                if (!SurfaceBuildings3D.CellMatrix(b, c.x, c.y, (g.rotation + (v >> 1) * 2) * 90f, 1f, out Matrix4x4 local)) continue;
                local.m03 *= 1f + Lift; local.m13 *= 1f + Lift; local.m23 *= 1f + Lift;   // along the cell's up
                if (!into.TryGetValue(mesh, out var list)) into[mesh] = list = new List<Matrix4x4>(8);
                list.Add(l2w * local);
            }
        }

        // A slow breath on the opacity, so the ghost reads as "not built yet" even when it is green.
        float pulse = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 4f);
        if (okProps == null) { okProps = new MaterialPropertyBlock(); badProps = new MaterialPropertyBlock(); }
        var okc = OkColour; okc.a *= pulse;
        var badc = BadColour; badc.a *= pulse;
        okProps.SetColor(GhostColourId, okc);
        badProps.SetColor(GhostColourId, badc);
        Draw(mat, cam, okProps, okBatches);
        Draw(mat, cam, badProps, badBatches);
    }

    static readonly int GhostColourId = Shader.PropertyToID("_GhostColor");

    static void Draw(Material mat, Camera cam, MaterialPropertyBlock props, Dictionary<Mesh, List<Matrix4x4>> batches)
    {
        var rp = new RenderParams(mat)
        {
            camera = cam,                       // the main camera only: never a thumbnail or a minimap camera
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
            matProps = props,
        };
        foreach (var kv in batches)
        {
            var list = kv.Value;
            if (kv.Key == null || list.Count == 0) continue;
            for (int start = 0; start < list.Count; start += 1023)
                Graphics.RenderMeshInstanced(rp, kv.Key, 0, list, Mathf.Min(1023, list.Count - start), start);
        }
    }

    static int AnchorIndex(List<Vector2Int> fp)
    {
        if (fp.Count <= 1) return 0;
        Vector2 mid = Vector2.zero;
        foreach (var c in fp) mid += c;
        mid /= fp.Count;
        int best = 0; float bd = float.MaxValue;
        for (int i = 0; i < fp.Count; i++) { float d = ((Vector2)fp[i] - mid).sqrMagnitude; if (d < bd) { bd = d; best = i; } }
        return best;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }
}

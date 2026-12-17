using System.Collections.Generic;
using UnityEngine;

/// THE SURFACE, DRAWN ON THE GLOBE (2026-12-17, docs/sphere-surface-spec.md stages 4-8).
///
/// Lives on every world's sphere (PlanetAppearance.Apply installs it). It puts the world's surface
/// grid onto the ball with Resources/Shaders/PlanetSurface.shader, and runs the globe's level of detail:
///   - MESH: Unity's 768-triangle sphere far away, a 64-segment sphere in the middle distance, and the
///     quality setting's segment count up close (GraphicsQuality.D.sphereSegments).
///   - GRID: lines fade in as a cell grows past a few pixels on screen (GraphicsQuality surfaceGridDetail),
///     and the shader itself softens sub-pixel cells into a filtered map so the world still shows its
///     biome regions from orbit.
///   - LIGHT: the system's star position, every frame (the shader lights like the atmosphere shell).
///
/// The surface tools draw through it:
///   - SetLens(colours): one tint per cell (the overlay "lens").
///   - Marks: placement footprints and selections, per cell.
///   - SetHover(cell, valid): the cell under the cursor.
///   - Pick(ray): which world and which cell a screen ray hits.
///
/// All per-cell textures are one texel per cell in SphereGrid's layout: x = longitude, y = latitude
/// from the south.
[DisallowMultipleComponent]
public class GlobeSurface : MonoBehaviour
{
    public const string ShaderName = "Planet/Surface";
    static Shader shader;
    static bool shaderLooked;

    public CelestialBody Body { get; private set; }

    Renderer rend;
    MeshFilter filter;
    Mesh originalMesh;
    int meshLevel = -1;
    Texture2D splitTex, lensTex, markTex;
    Color32[] markPx;
    bool marksDirty, splitsDirty;
    int w, h;
    bool forcedGrid;

    /// Every live globe, for picking.
    public static readonly List<GlobeSurface> All = new List<GlobeSurface>();

    /// Set by the surface view while it is open: grid lines at full strength on this body whatever the
    /// quality setting (you cannot build on a grid you cannot see).
    public static CelestialBody GridForcedOn;

    static Shader GetShader()
    {
        if (!shaderLooked) { shaderLooked = true; shader = Shader.Find(ShaderName); }
        return shader;
    }

    /// Put the surface shader on this globe's material and (re)build the grid textures. Returns false
    /// (and leaves URP/Lit in place) if the shader is missing or the body has no grid.
    public static Material Install(CelestialBody body, GameObject go, Material m)
    {
        if (body == null || go == null || m == null || body.surface == null) return m;
        var sh = GetShader();
        if (sh == null || !sh.isSupported) return m;
        if (m.shader != sh)
        {
            // A FRESH material rather than swapping the shader on URP/Lit's: a swapped material keeps
            // Lit's keyword state, which the Editor asserts on ("incompatible keyword space").
            var rend = go.GetComponent<Renderer>();
            var nm = new Material(sh) { name = "GlobeSurface" };
            if (m.mainTexture != null) nm.mainTexture = m.mainTexture;
            if (rend != null) rend.material = nm;   // the setter marks it as this renderer's own instance
            Object.Destroy(m);
            m = nm;
        }
        var gs = go.GetComponent<GlobeSurface>();
        if (gs == null) gs = go.AddComponent<GlobeSurface>();
        gs.Bind(body, m);
        return m;
    }

    public static GlobeSurface Of(CelestialBody b)
        => b != null && b.visualObject != null ? b.visualObject.GetComponent<GlobeSurface>() : null;

    void Bind(CelestialBody body, Material m)
    {
        Body = body;
        rend = GetComponent<Renderer>();
        filter = GetComponent<MeshFilter>();
        if (filter != null && originalMesh == null) originalMesh = filter.sharedMesh;
        var s = body.surface;
        bool resized = s.width != w || s.height != h;
        w = s.width; h = s.height;
        if (resized)
        {
            Free();
            splitTex = NewTex("GlobeSplits", TextureFormat.R8);
            lensTex = NewTex("GlobeLens", TextureFormat.RGBA32);
            markTex = NewTex("GlobeMarks", TextureFormat.RGBA32);
            markPx = new Color32[w * h];
            lensTex.SetPixels32(markPx); lensTex.Apply(false);
            markTex.SetPixels32(markPx); markTex.Apply(false);
        }
        RebuildSplits();
        m.SetTexture("_SplitTex", splitTex);
        m.SetTexture("_OverlayTex", lensTex);
        m.SetTexture("_MarkTex", markTex);
        m.SetVector("_GridSize", new Vector4(w, h, SphereGrid.CapRows(h), 0));
        m.SetFloat("_GridAlpha", 0f);
        m.SetVector("_Hover", Vector4.zero);
        if (body.type == CelestialBodyType.OceanPlanet) m.SetFloat("_Smoothness", 0.5f);
        meshLevel = -1;
    }

    Texture2D NewTex(string name, TextureFormat fmt)
        => new Texture2D(w, h, fmt, false, true)
        {
            name = name,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };

    void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    void OnDisable() { All.Remove(this); }
    void OnDestroy()
    {
        All.Remove(this);
        Free();
        if (filter != null && originalMesh != null) filter.sharedMesh = originalMesh;
    }

    void Free()
    {
        if (splitTex != null) Destroy(splitTex);
        if (lensTex != null) Destroy(lensTex);
        if (markTex != null) Destroy(markTex);
        splitTex = lensTex = markTex = null;
    }

    // ---- splits ---------------------------------------------------------------------------------

    /// The world's terrain changed: re-derive the sloped corners next frame.
    public static void TerrainChanged(CelestialBody b)
    {
        var g = Of(b);
        if (g != null) g.splitsDirty = true;
    }

    void RebuildSplits()
    {
        splitsDirty = false;
        var s = Body != null ? Body.surface : null;
        if (s == null || splitTex == null || s.width != w || s.height != h) return;
        var px = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var t = s.tiles[x, y];
                px[y * w + x] = t != null ? (byte)((int)t.split * 50) : (byte)0;
            }
        splitTex.SetPixelData(px, 0);
        splitTex.Apply(false);
    }

    // ---- lens, marks, hover ---------------------------------------------------------------------

    /// One tint per cell (index y * W + x), alpha = strength. Null clears the lens.
    public void SetLens(Color32[] perCell)
    {
        if (lensTex == null) return;
        if (perCell == null || perCell.Length != w * h) perCell = new Color32[w * h];
        lensTex.SetPixels32(perCell);
        lensTex.Apply(false);
    }

    public void ClearMarks()
    {
        if (markPx == null) return;
        System.Array.Clear(markPx, 0, markPx.Length);
        marksDirty = true;
    }

    public void Mark(int x, int y, Color32 c)
    {
        if (markPx == null || y < 0 || y >= h) return;
        x = ((x % w) + w) % w;
        markPx[y * w + x] = c;
        marksDirty = true;
    }

    public void SetHover(Vector2Int cell, bool show, bool valid)
    {
        if (rend == null) return;
        rend.sharedMaterial.SetVector("_Hover", new Vector4(cell.x, cell.y, show ? 1 : 0, valid ? 1 : 0));
    }

    /// The world and cell under a screen ray. Uses the globe's real sphere (centre and radius), so it
    /// needs no collider and works on any world, at any zoom.
    public static bool Pick(Ray ray, out GlobeSurface globe, out Vector2Int cell, out Vector3 hitWorld)
    {
        globe = null; cell = default; hitWorld = default;
        float best = float.MaxValue;
        for (int i = 0; i < All.Count; i++)
        {
            var g = All[i];
            if (g == null || g.Body == null || g.Body.surface == null || g.rend == null || !g.rend.isVisible) continue;
            Vector3 c = g.transform.position;
            float r = g.transform.lossyScale.x * 0.5f;
            if (!RaySphere(ray, c, r, out float t) || t >= best) continue;
            best = t;
            globe = g;
            hitWorld = ray.GetPoint(t);
        }
        if (globe == null) return false;
        Vector3 local = globe.transform.InverseTransformPoint(hitWorld);
        cell = SphereGrid.CellAt(globe.Body.surface, local);
        return true;
    }

    public static bool RaySphere(Ray ray, Vector3 c, float r, out float t)
    {
        Vector3 oc = ray.origin - c;
        float b = Vector3.Dot(oc, ray.direction);
        float cc = oc.sqrMagnitude - r * r;
        float disc = b * b - cc;
        t = 0f;
        if (disc < 0f) return false;
        float sq = Mathf.Sqrt(disc);
        t = -b - sq;
        if (t < 0f) t = -b + sq;
        return t >= 0f;
    }

    /// World position of a cell centre on the globe's surface (plus `lift` in world units).
    public Vector3 CellWorld(int x, int y, float lift = 0f)
    {
        Vector3 dir = SphereGrid.CellDir(Body.surface, x, y);
        float r = transform.lossyScale.x * 0.5f;
        return transform.position + transform.rotation * dir * (r + lift);
    }

    /// World-space up (surface normal) at a cell.
    public Vector3 CellUp(int x, int y) => transform.rotation * SphereGrid.CellDir(Body.surface, x, y);

    /// World-space size of one cell at the equator.
    public float CellSizeWorld => w > 0 ? Mathf.PI * transform.lossyScale.x / w : 0f;

    // ---- per frame: light, LOD ------------------------------------------------------------------

    static readonly int AmbientId = Shader.PropertyToID("_Ambient");

    void LateUpdate()
    {
        if (rend == null || Body == null) return;
        if (splitsDirty) RebuildSplits();
        if (marksDirty && markTex != null) { marksDirty = false; markTex.SetPixels32(markPx); markTex.Apply(false); }
        if (!rend.isVisible) return;
        var cam = Camera.main;
        if (cam == null) return;
        var m = rend.sharedMaterial;
        if (m == null || m.shader != shader) return;

        PlanetAppearance.SetRimSun(m, Body, transform);
        // Landed on the surface the player is building, not admiring a terminator: lift the night side
        // enough to read terrain and buildings. From orbit the planet keeps its real day/night look.
        float fill = SurfaceCamera.Active && SurfaceCamera.Body == Body ? Mathf.Lerp(0.42f, 0.16f, Mathf.InverseLerp(0.3f, 1.6f, SurfaceCamera.Altitude)) : 0.16f;
        m.SetFloat(AmbientId, fill);
        m.SetFloat("_Time2", Time.unscaledTime);

        // How big the world and one of its cells are on screen.
        float diameter = transform.lossyScale.x;
        float dist = Mathf.Max(0.0001f, Vector3.Distance(cam.transform.position, transform.position) - diameter * 0.5f);
        float pxPerUnit = cam.pixelHeight / (2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
        float radiusPx = diameter * 0.5f * pxPerUnit;
        float cellPx = CellSizeWorld * pxPerUnit;

        var q = GraphicsQuality.D;
        float grid;
        if (GridForcedOn == Body) grid = 1f;
        else if (q.surfaceGridDetail <= 0 || Body.type == CelestialBodyType.GasGiant) grid = 0f;
        else if (q.surfaceGridDetail == 1) grid = Mathf.SmoothStep(0f, 0.8f, Mathf.InverseLerp(14f, 30f, cellPx));
        else grid = Mathf.SmoothStep(0f, 0.8f, Mathf.InverseLerp(6f, 18f, cellPx));
        m.SetFloat("_GridAlpha", grid);

        // Mesh LOD by on-screen radius, scaled by the quality's LOD distance.
        float lodR = radiusPx / Mathf.Max(0.3f, q.lodDistance);
        int level = lodR < 70f ? 0 : lodR < 350f ? 1 : 2;
        if (level != meshLevel && filter != null)
        {
            meshLevel = level;
            filter.sharedMesh = level == 0 && originalMesh != null ? originalMesh
                : SphereMesh(level == 1 ? 64 : Mathf.Max(64, q.sphereSegments));
        }
    }

    // ---- shared UV-sphere meshes, radius 0.5 like Unity's primitive --------------------------------

    static readonly Dictionary<int, Mesh> meshes = new Dictionary<int, Mesh>();

    public static Mesh SphereMesh(int segments)
    {
        segments = Mathf.Clamp(segments, 16, 256);
        if (meshes.TryGetValue(segments, out var cached) && cached != null) return cached;
        int rings = segments / 2;
        var verts = new Vector3[(segments + 1) * (rings + 1)];
        var norms = new Vector3[verts.Length];
        var uvs = new Vector2[verts.Length];
        int k = 0;
        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            for (int s = 0; s <= segments; s++)
            {
                float u = (float)s / segments;
                Vector3 d = SphereNoise.Dir(u, v);
                verts[k] = d * 0.5f; norms[k] = d; uvs[k] = new Vector2(u, v);
                k++;
            }
        }
        var tris = new int[segments * rings * 6];
        int t = 0;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segments; s++)
            {
                int a = r * (segments + 1) + s, b = a + segments + 1;
                // Outward-facing: Unity treats Cross(v1 - v0, v2 - v0) as the front normal. Longitude runs
                // toward +z and latitude toward +y here, so (a, b, a+1) points out. The reverse order
                // draws the inside of the far hemisphere, with the near side culled.
                tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                tris[t++] = a + 1; tris[t++] = b; tris[t++] = b + 1;
            }
        var mesh = new Mesh { name = "GlobeSphere" + segments };
        if (verts.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = verts; mesh.normals = norms; mesh.uv = uvs; mesh.triangles = tris;
        mesh.RecalculateBounds();
        meshes[segments] = mesh;
        return mesh;
    }
}

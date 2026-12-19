using System.Threading.Tasks;
using UnityEngine;

/// What a world's cloud map is made from (PlanetAppearance.CloudPixels). Two worlds with equal keys have
/// identical cloud maps, so a key that has not changed since the last build means the map can be reused.
public struct CloudKey : System.IEquatable<CloudKey>
{
    public float terrainSeed;
    public float atmosphere;
    public bool greenhouse;
    /// 2026-12-18: map width in texels from the clouds dial (GraphicsQuality.CloudMapWidth); 0 = the standard.
    public int width;
    public int Width => width > 0 ? width : PlanetAppearance.CloudW;

    public static CloudKey Of(CelestialBody b) => new CloudKey
    {
        terrainSeed = b.terrainSeed,
        atmosphere = b.atmosphereThickness,
        greenhouse = AtmosphereRules.IsRunawayGreenhouse(b),
        width = GraphicsQuality.CloudMapWidth,
    };

    public bool Equals(CloudKey o) => terrainSeed == o.terrainSeed && atmosphere == o.atmosphere && greenhouse == o.greenhouse && Width == o.Width;
    public override bool Equals(object o) => o is CloudKey k && Equals(k);
    public override int GetHashCode() => terrainSeed.GetHashCode() ^ (atmosphere.GetHashCode() * 31) ^ (greenhouse ? 1 : 0) ^ (Width << 8);
}

// ============================================================================================
// CLOUD SHELL LOD + LAZY CLOUD MAP (2026-12-18, docs/performance-2026-12-18.md)
//
// A world's cloud map is 384 x 192 texels at ~27 Perlin lookups each, roughly 2 million lookups — the
// single most expensive part of PlanetAppearance.Apply, and a load used to pay it for every cloudy
// revealed world in the galaxy before the first frame, most of them light-years from the camera.
//
// Lives on the PLANET (like AtmosphereLod) so it survives the shell being rebuilt on every re-apply.
//   - The shell is created WITHOUT its map and starts hidden.
//   - The map is built on a worker thread the first time the world gets near to being seen (PrefetchAt,
//     well under a pixel), and uploaded on the main thread when the worker is done. Kept for the next
//     shell if the world's cloud inputs (CloudKey) are unchanged, so a Dev toggle or a reveal no longer
//     rebuilds it. A world that is already big on screen when bound builds it at once (no pop).
//   - The shell is drawn only while the world is at least ~3 px across (biased screen fraction OnAt /
//     OffAt, with hysteresis) — the far range where it was a wasted transparent sphere
//     (docs/lod-and-graphics.md "What remains").
//
// GRAPHICS QUALITY (2026-12-18): the clouds dial (GraphicsQuality.D.clouds) sets the map size and shell
// segments — Light 192 x 96 / 48, Standard 384 x 192 / 96 (Medium; unchanged), Full 512 x 256 / 128 — and Off
// hides every map shell. Live: on GraphicsQuality.Changed the shell mesh is swapped and a new map is built
// on the worker while the old one stays on screen, so a settings change never blinks the clouds.
// Hands off when someone else hides the shell (BodyFog's silhouette), and never touches Renderer.enabled
// (ConcealBinding's). Previews (not the body's map visual) never get one: AddClouds builds their map
// synchronously, exactly as before.
// ============================================================================================
public class CloudLod : MonoBehaviour, LodBand.IClient
{
    /// Off = every cloud map built synchronously in AddClouds, as before. For A/B checks.
    public static bool Enabled = true;

    // Biased screen fraction of the planet's diameter (0.003 ~ 3.2 px at 1080p).
    const float OnAt = 0.003f, OffAt = 0.0024f;
    const float PrefetchAt = 0.0008f;   // start the worker a little before the shell is wanted

    CelestialBody body;
    GameObject shell;
    Material mat;
    LodSwitch sw;
    bool iHidShell;

    CloudKey key;
    Texture2D tex;          // the built map, for `texKey`
    CloudKey texKey;
    Task<Color32[]> job;    // building `jobKey`
    CloudKey jobKey;

    /// Is `t` the map a CloudLod on `planet` keeps? (AddClouds must not destroy it with the old shell.)
    public static bool Owns(GameObject planet, Texture t)
        => planet != null && t != null && planet.TryGetComponent<CloudLod>(out var l) && l.tex == t;

    public static void Bind(CelestialBody body, GameObject planet, GameObject shell, Material mat, CloudKey key)
    {
        var l = UIFactory.Ensure<CloudLod>(planet);
        l.body = body;
        l.shell = shell;
        l.mat = mat;
        l.key = key;
        l.sw = default;

        // No map yet: hidden until there is one (a map-less material would draw a solid white ball).
        shell.SetActive(false);
        l.iHidShell = true;

        float size = LodBand.Size(planet.transform.position, planet.transform.lossyScale.x * 0.5f);
        bool landed = SurfaceCamera.Active && SurfaceCamera.Body == body;
        if (l.tex != null && l.texKey.Equals(key)) mat.mainTexture = l.tex;   // same world, same map
        else if (!GraphicsQuality.CloudsOn) { }                              // clouds off: built when turned on
        else if (size >= OnAt || landed) l.BuildNow();                       // already drawn: no pop
        else if (size >= PrefetchAt || InFocusedSystem(body)) l.Request();   // about to be: start the worker now

        // Shown in the same frame when it is wanted, so a re-apply never blinks the clouds off for a frame.
        if (l.Ready && GraphicsQuality.CloudsOn && (l.sw.Update(size, OnAt, OffAt) || landed)) { shell.SetActive(true); l.iHidShell = false; }
    }

    /// The system the camera is about to show (a load frames it straight after building the visuals).
    static bool InFocusedSystem(CelestialBody b)
    {
        var gm = GameManager.Instance;
        return b != null && b.system != null && gm != null && b.system == gm.FocusedSystem;
    }

    void OnEnable() { LodBand.Register(this); GraphicsQuality.Changed += OnQuality; }
    void OnDisable() { LodBand.Unregister(this); GraphicsQuality.Changed -= OnQuality; }

    /// The clouds dial moved (2026-12-18): new shell mesh now; a new map on the worker when the world is
    /// near being seen (LodTick), the old map staying on screen until it lands.
    void OnQuality()
    {
        if (shell == null || body == null) return;
        if (shell.TryGetComponent<MeshFilter>(out var mf)) mf.sharedMesh = GlobeSurface.SphereMesh(GraphicsQuality.CloudSegments);
        var k = CloudKey.Of(body);
        if (k.Equals(key)) return;
        key = k;
        float size = LodBand.Size(transform.position, transform.lossyScale.x * 0.5f);
        if (GraphicsQuality.CloudsOn && (size >= PrefetchAt || InFocusedSystem(body))) Request();
    }
    void OnDestroy()
    {
        if (tex != null) Destroy(tex);
        tex = null;
        job = null;   // a running worker's result is simply dropped
    }

    public void LodTick(float dt)
    {
        if (shell == null || mat == null) return;   // airless now, or mid-rebuild

        // Every tick (no allocation): a silhouette put on between two polls must never find the shell
        // switched back on by this. A reveal always re-binds through AddClouds.
        if (TryGetComponent<BodyFog>(out _)) return;
        if (!shell.activeSelf && !iHidShell) return; // someone else hid it: theirs to show again

        float size = LodBand.Size(transform.position, transform.lossyScale.x * 0.5f);
        bool landed = SurfaceCamera.Active && SurfaceCamera.Body == body;
        bool want = (sw.Update(size, OnAt, OffAt) || landed) && GraphicsQuality.CloudsOn;

        if (GraphicsQuality.CloudsOn && (size >= PrefetchAt || landed)) Request();
        // Ready, or still showing the previous map while a new one (another clouds size) is built.
        bool ready = Collect() || Stale;

        // Concealed (planet renderer off): shown as far as the LOD goes, and ConcealBinding keeps the
        // renderer off — the same rule AtmosphereLod follows.
        bool on = ready && want;
        if (shell.activeSelf != on) { shell.SetActive(on); iHidShell = !on; }
    }

    bool Ready => tex != null && texKey.Equals(key) && mat.mainTexture == tex;
    /// An older map (another clouds dial size) still bound while the new one is built.
    bool Stale => tex != null && mat.mainTexture == tex && job != null;

    void Request()
    {
        if (Ready) return;
        if (tex != null && texKey.Equals(key)) { mat.mainTexture = tex; return; }
        if (job != null && jobKey.Equals(key)) return;   // already building this map
#if UNITY_WEBGL && !UNITY_EDITOR
        BuildNow();
#else
        var k = key;
        jobKey = k;
        job = Task.Run(() => PlanetAppearance.CloudPixels(k));
#endif
    }

    bool Collect()
    {
        if (job != null && job.IsCompleted)
        {
            var done = job; var k = jobKey;
            job = null;
            if (done.Status == TaskStatus.RanToCompletion && done.Result != null) Upload(done.Result, k);
            else BuildNow();   // a worker failure: build it here rather than never
        }
        return Ready;
    }

    void BuildNow()
    {
        job = null;
        Upload(PlanetAppearance.CloudPixels(key), key);
    }

    void Upload(Color32[] px, CloudKey k)
    {
        if (tex != null && (tex.width != k.Width || px.Length != tex.width * tex.height))
        {
            // The clouds dial changed the map size: a new texture; the old one goes once it is unbound.
            var old = tex;
            tex = null;
            if (mat != null && mat.mainTexture == old) mat.mainTexture = null;
            Destroy(old);
        }
        if (tex == null) tex = PlanetAppearance.NewCloudTexture(k.Width);
        tex.SetPixels32(px);
        tex.Apply(true);
        texKey = k;
        if (k.Equals(key) && mat != null) mat.mainTexture = tex;
    }
}

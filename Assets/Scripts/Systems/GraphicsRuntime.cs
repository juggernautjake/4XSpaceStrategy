using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// ============================================================================================
// GRAPHICS RUNTIME (2026-12-17, stage 4) — puts GraphicsQuality's dials into the renderer, and ticks
// every LodBand client once a frame.
//
//   * URP asset: MSAA, render scale, shadow distance. These are properties of the pipeline ASSET, so
//     in the EDITOR the originals are captured on start and written back on quit — otherwise playing
//     on Low would save a 0.85 render scale into Assets/Settings/PC_RPAsset.asset.
//   * QualitySettings.lodBias = (the bias the project shipped with) x lodDistance. Unity's LODGroups —
//     every ship hull's hi/mid/lo (ShipLOD) — read it directly, so the dial reaches them live without
//     rebuilding a single group. Medium (1.0) leaves the shipped bias (2 on the PC tier) as it was.
//   * Bloom on/off and its cost (PostFxController.ApplyQuality).
//
// Created by GameBootstrap next to PostFxController; LodBand.Register also creates it on demand, so a
// LOD component can never be left un-ticked.
//
// Execution order 1000: CameraController moves the camera in its own LateUpdate, and the LOD must
// measure where the camera ended up this frame, not where it was.
// ============================================================================================
[DefaultExecutionOrder(1000)]
public class GraphicsRuntime : MonoBehaviour
{
    public static GraphicsRuntime Instance;

    static bool captured;
    static int baseMsaa = 1;
    static float baseRenderScale = 1f, baseShadowDistance = 50f, baseLodBias = 1f;

    static readonly PerfSection PerfTick = PerfProbe.Section("LodBand.Tick");

    public static void Create() => Ensure();

    public static void Ensure()
    {
        if (Instance != null) return;
        if (!Application.isPlaying) return;
        var go = new GameObject("GraphicsRuntime");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<GraphicsRuntime>();
    }

    void Awake()
    {
        Instance = this;
        Capture();
        GraphicsQuality.Changed += OnChanged;
        Application.quitting += RestoreAssetDefaults;
        Apply();
    }

    void OnDestroy()
    {
        GraphicsQuality.Changed -= OnChanged;
        Application.quitting -= RestoreAssetDefaults;
        if (Instance == this) Instance = null;
    }

    void OnChanged() => Apply();

    static UniversalRenderPipelineAsset Urp => GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

    static void Capture()
    {
        if (captured) return;
        captured = true;
        baseLodBias = QualitySettings.lodBias;
        var urp = Urp;
        if (urp != null)
        {
            baseMsaa = urp.msaaSampleCount;
            baseRenderScale = urp.renderScale;
            baseShadowDistance = urp.shadowDistance;
        }
    }

    /// Push the current dials into the renderer. Safe to call any time; every write is guarded.
    public static void Apply()
    {
        Capture();
        var d = GraphicsQuality.D;
        try
        {
            QualitySettings.lodBias = Mathf.Max(0.1f, baseLodBias * d.lodDistance);
            var urp = Urp;
            if (urp != null)
            {
                urp.msaaSampleCount = d.msaa;
                urp.renderScale = d.renderScale;
                urp.shadowDistance = d.shadowDistance;
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[Graphics] Could not apply renderer settings: " + e.Message);
        }
        PostFxController.ApplyQuality();
    }

    /// Editor only in effect: the URP asset is a project file, and play mode must not rewrite it.
    static void RestoreAssetDefaults()
    {
        if (!captured) return;
        try
        {
            QualitySettings.lodBias = baseLodBias;
            var urp = Urp;
            if (urp != null)
            {
                urp.msaaSampleCount = baseMsaa;
                urp.renderScale = baseRenderScale;
                urp.shadowDistance = baseShadowDistance;
            }
        }
        catch { }
    }

    // After the camera controller (default order) has moved the camera this frame.
    void LateUpdate()
    {
        using var perf = PerfTick.Measure();
        // The space shaders animate on UNSCALED time (a paused game keeps a living sky and sun).
        Shader.SetGlobalFloat(SpaceShaders.SpaceTimeId, Time.unscaledTime);
        LodBand.TickAll(Time.unscaledDeltaTime);
    }
}

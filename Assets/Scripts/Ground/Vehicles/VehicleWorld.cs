using UnityEngine;

// ============================================================================================
// VEHICLE WORLD — what the drivable vehicles read of the battlefield (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that."
//
// Vehicles are kinematic movers that SAMPLE the ground instead of colliding with a terrain mesh (the
// battlefield has no colliders): BattlefieldData.HeightAt for the ground, WaterYAt / WaterDepthAt for the
// sea, the tile flags for buildings, TileSlope for cliffs. Everything here takes and returns WORLD
// positions. With no battlefield open (a bare test) the ground is flat at BattlefieldScale.WorldOrigin.y
// and there is no water.
//
// WAVES: another agent is adding BattlefieldOcean.HeightAt(x, z, t). It is looked up by reflection once,
// so this compiles with or without it; it is assumed to take field-local metres and return the water
// surface in field metres (like WaterYAt), and its answer is clamped to within 4 m of the still water.
//
// CombatEvents.Hit: every impact (shell, bullet, blast) is announced here so the on-foot soldiers can take
// their share; vehicles take their own damage through IDrivable.TakeDamage, never through this hook.
// ============================================================================================

public static class CombatEvents
{
    /// Raised for every vehicle weapon impact and blast (point, radius, damage, team).
    public static System.Action<CombatHit> Hit;
    public static void Raise(in CombatHit h) { Hit?.Invoke(h); }
}

public static class VehicleTime
{
    /// Unscaled and clamped: vehicles run while the galaxy is paused, and a hitch never tunnels them.
    public static float Dt => Mathf.Min(Time.unscaledDeltaTime, 0.05f);
    public static float Now => Time.unscaledTime;
}

public static class VehicleWorld
{
    public const float G = 9.81f;
    static BattlefieldData D => BattlefieldViewer.Current;
    public static bool HasField => D != null;

    static System.Func<float, float, float, float> wave;
    static bool waveLooked;

    static System.Func<float, float, float, float> Wave
    {
        get
        {
            if (waveLooked) return wave;
            waveLooked = true;
            try
            {
                var t = typeof(BattlefieldData).Assembly.GetType("BattlefieldOcean");
                var m = t?.GetMethod("HeightAt", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null,
                                      new[] { typeof(float), typeof(float), typeof(float) }, null);
                if (m != null && m.ReturnType == typeof(float))
                    wave = (System.Func<float, float, float, float>)System.Delegate.CreateDelegate(typeof(System.Func<float, float, float, float>), m);
            }
            catch (System.Exception e) { Debug.LogWarning($"[Vehicles] BattlefieldOcean.HeightAt not usable: {e.Message}"); }
            return wave;
        }
    }

    public static float BaseY => D != null ? D.origin.y : BattlefieldScale.WorldOrigin.y;
    public static Vector3 Origin => D != null ? D.origin : BattlefieldScale.WorldOrigin;
    public static float Size => D != null ? D.sizeMetres : 2000f;

    /// Ground (or seabed) height in world y under a world point.
    public static float GroundY(Vector3 w) => GroundY(w.x, w.z);
    public static float GroundY(float wx, float wz)
    {
        var d = D;
        if (d == null) return BattlefieldScale.WorldOrigin.y;
        return d.origin.y + d.HeightAt(wx - d.origin.x, wz - d.origin.z);
    }

    /// The water surface in world y (NaN where there is none), with waves if the ocean exists.
    public static float WaterY(float wx, float wz)
    {
        var d = D;
        if (d == null) return float.NaN;
        float lx = wx - d.origin.x, lz = wz - d.origin.z;
        float still = d.WaterYAt(lx, lz);
        if (float.IsNaN(still)) return float.NaN;
        var f = Wave;
        if (f != null)
        {
            float h = f(lx, lz, Time.time);
            if (!float.IsNaN(h) && !float.IsInfinity(h)) still = Mathf.Clamp(h, still - 4f, still + 4f);
        }
        return d.origin.y + still;
    }
    public static float WaterY(Vector3 w) => WaterY(w.x, w.z);

    /// Metres of water over the ground (0 on land).
    public static float WaterDepth(float wx, float wz)
    {
        float wy = WaterY(wx, wz);
        return float.IsNaN(wy) ? 0f : Mathf.Max(0f, wy - GroundY(wx, wz));
    }

    /// The top surface a hover craft rides: the ground or the water, whichever is higher.
    public static float SurfaceY(float wx, float wz)
    {
        float g = GroundY(wx, wz), w = WaterY(wx, wz);
        return float.IsNaN(w) ? g : Mathf.Max(g, w);
    }

    /// True if the point is below the water surface.
    public static bool Underwater(Vector3 w)
    {
        float wy = WaterY(w.x, w.z);
        return !float.IsNaN(wy) && w.y < wy;
    }

    public static Vector3 Normal(float wx, float wz, float e = 1.5f)
    {
        float hx = GroundY(wx + e, wz) - GroundY(wx - e, wz);
        float hz = GroundY(wx, wz + e) - GroundY(wx, wz - e);
        return new Vector3(-hx, 2f * e, -hz).normalized;
    }

    /// Slope in degrees at a world point (from the normal over ~3 m).
    public static float Slope(float wx, float wz) => Vector3.Angle(Normal(wx, wz), Vector3.up);

    /// A building stands on the tile.
    public static bool Structure(float wx, float wz)
    {
        var d = D;
        if (d == null) return false;
        float lx = wx - d.origin.x, lz = wz - d.origin.z;
        if (!d.InField(lx, lz)) return false;
        int tx = Mathf.Clamp((int)(lx / BattlefieldScale.TileMetres), 0, d.tilesX - 1), tz = Mathf.Clamp((int)(lz / BattlefieldScale.TileMetres), 0, d.tilesX - 1);
        return d.Has(tz * d.tilesX + tx, BattlefieldData.TileFlag.Structure);
    }

    /// Inside the field, with a margin (metres).
    public static bool InField(Vector3 w, float margin = 0f)
    {
        var o = Origin; float s = Size;
        return w.x >= o.x + margin && w.z >= o.z + margin && w.x <= o.x + s - margin && w.z <= o.z + s - margin;
    }

    public static Vector3 ClampToField(Vector3 w, float margin)
    {
        var o = Origin; float s = Size;
        w.x = Mathf.Clamp(w.x, o.x + margin, o.x + s - margin);
        w.z = Mathf.Clamp(w.z, o.z + margin, o.z + s - margin);
        return w;
    }

    public static Vector3 Centre => Origin + new Vector3(Size * 0.5f, 0f, Size * 0.5f);

    /// Where a kind's root goes over a world xz point: on the ground, on the water, mid-water for subs,
    /// or up in the air for flyers.
    public static Vector3 SpawnHeight(VehicleSpec s, Vector3 p)
    {
        float g = GroundY(p.x, p.z), w = WaterY(p.x, p.z);
        bool wet = !float.IsNaN(w) && w > g;
        switch (s.mover)
        {
            case VehicleMover.Jet: p.y = Mathf.Max(g, wet ? w : g) + 180f; break;
            case VehicleMover.Heli: p.y = Mathf.Max(g, wet ? w : g) + (s.kind == VehicleKind.Dropship ? 25f : 30f); break;
            case VehicleMover.Boat: p.y = wet ? w : g; break;
            case VehicleMover.Hover: p.y = (wet ? Mathf.Max(w, g) : g) + s.hoverHeight; break;
            case VehicleMover.Sub: p.y = wet ? Mathf.Max(g + 4f, Mathf.Min(w - 12f, (w + g) * 0.5f)) : g; break;
            default: p.y = g; break;
        }
        return p;
    }

    /// The first point where a ray goes under the ground, marching `step` metres then refining. False if
    /// it stays above ground for `maxDist`.
    public static bool RayGround(Vector3 from, Vector3 dir, float maxDist, out Vector3 hit, float step = 4f)
    {
        hit = from + dir * maxDist;
        Vector3 prev = from;
        bool prevAbove = from.y >= GroundY(from.x, from.z);
        for (float t = step; t <= maxDist + step * 0.5f; t += step)
        {
            Vector3 p = from + dir * Mathf.Min(t, maxDist);
            bool above = p.y >= GroundY(p.x, p.z);
            if (prevAbove && !above)
            {
                Vector3 a = prev, b = p;
                for (int i = 0; i < 6; i++)
                {
                    Vector3 m = (a + b) * 0.5f;
                    if (m.y >= GroundY(m.x, m.z)) a = m; else b = m;
                }
                hit = b;
                return true;
            }
            prev = p; prevAbove = above;
        }
        return false;
    }

    /// Clear line of sight over the ground between two points (coarse: 8 m steps).
    public static bool LineOfSight(Vector3 a, Vector3 b)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        if (len < 1f) return true;
        return !RayGround(a, d / len, len - 2f, out _, 8f);
    }
}

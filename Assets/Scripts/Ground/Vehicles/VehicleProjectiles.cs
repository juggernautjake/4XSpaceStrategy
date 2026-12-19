using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// VEHICLE PROJECTILES — one pooled array for every round in flight (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that."
//
// Shells, bullets, rockets, guided missiles, torpedoes and depth charges are structs in one fixed array
// (no GameObjects, no allocation per shot), stepped once a frame and drawn with Graphics.DrawMeshInstanced
// in the shared GroundUnit material (glow-painted meshes: tracers, slugs, rockets, missiles, torpedoes).
//
// Per kind:
//   tracers (MG, autocannon)   fast, light drop; die in the water within a few metres (dart guns don't).
//   cannon / howitzer          full drop; burst on the ground, a hull, or the water's surface.
//   rockets                    straight, a little drop, smoke trail.
//   missiles                   boost to twice their launch speed and home on the locked target (flares
//                              and smoke break the lock); proximity fuse against aircraft; sub-launched
//                              ones climb out of the water first.
//   torpedoes                  drop into the water, then run 2+ m under the surface at a steady speed,
//                              homing on ships and subs; bubble trail.
//   depth charges              fall, then sink at 6 m/s; burst near an underwater hull, on the seabed, or
//                              40 m down.
// Hits: hulls by an oriented-box sweep of every live vehicle (VehicleBase.Live); the ground by sampled
// heights; anything else with a collider (soldiers) by Physics.RaycastNonAlloc. Every impact is announced
// on CombatEvents.Hit; blasts hurt every vehicle in the radius with fall-off.
// ============================================================================================

public static class VehicleProjectiles
{
    struct Proj
    {
        public Vector3 pos, vel;
        public float life, age, trail, launchSpeed;
        public WeaponSpec spec;
        public VehicleBase owner, target;
        public int team;
        public byte vis;
        public bool wet;
    }

    const int Max = 1024;
    static readonly Proj[] ps = new Proj[Max];
    static int count;
    static GameObject host;

    // Draw batches by look.
    const int VisTracer = 0, VisSlug = 1, VisRocket = 2, VisMissile = 3, VisTorpedo = 4, VisCharge = 5, VisCount = 6;
    static Mesh[] meshes;
    static readonly Matrix4x4[][] batch = new Matrix4x4[VisCount][];
    static readonly int[] batchN = new int[VisCount];
    static readonly RaycastHit[] rayHits = new RaycastHit[8];

    /// Set by the soldier battle (GcWorld, 2026-12-18 test battles): the first soldier not on `team` that the
    /// segment a -> b passes through, so vehicle guns can hit infantry (soldiers have no colliders).
    public delegate bool SoldierProbeFn(Vector3 a, Vector3 b, int team, out Vector3 at);
    public static SoldierProbeFn SoldierProbe;

    public static int Active => count;

    static void Ensure()
    {
        if (host != null || VehicleFx.Quitting) return;
        host = new GameObject("VehicleProjectiles");
        host.AddComponent<VehicleProjectilesHost>();
        for (int i = 0; i < VisCount; i++) batch[i] = new Matrix4x4[1023];
        if (meshes == null) BuildMeshes();
    }

    static void BuildMeshes()
    {
        meshes = new Mesh[VisCount];
        var b = new UnitMeshBuilder(false);
        b.Box(new Vector3(0, 0, -0.5f), new Vector3(1f, 1f, 1f), UnitPaint.Glow(new Color(1f, 0.85f, 0.45f)));
        meshes[VisTracer] = b.ToMesh("Proj_Tracer");
        b = new UnitMeshBuilder(false);
        b.Cyl(new Vector3(0, 0, -0.6f), new Vector3(0, 0, 0.3f), 0.5f, UnitPaint.Glow(new Color(1f, 0.6f, 0.25f)), 6);
        b.Cone(new Vector3(0, 0, 0.3f), new Vector3(0, 0, 0.6f), 0.5f, UnitPaint.Glow(new Color(1f, 0.85f, 0.6f)), 6);
        meshes[VisSlug] = b.ToMesh("Proj_Slug");
        b = new UnitMeshBuilder(false);
        b.Cyl(new Vector3(0, 0, -0.6f), new Vector3(0, 0, 0.5f), 0.09f, UnitPaint.Plain(0.35f, 0.36f, 0.36f), 6);
        b.Cone(new Vector3(0, 0, 0.5f), new Vector3(0, 0, 0.75f), 0.09f, UnitPaint.Plain(0.6f, 0.2f, 0.15f), 6);
        b.Cyl(new Vector3(0, 0, -0.95f), new Vector3(0, 0, -0.6f), 0.12f, UnitPaint.Glow(new Color(1f, 0.6f, 0.2f)), 6, 0.04f);
        meshes[VisRocket] = b.ToMesh("Proj_Rocket");
        b = new UnitMeshBuilder(false);
        b.Cyl(new Vector3(0, 0, -1.0f), new Vector3(0, 0, 0.8f), 0.13f, UnitPaint.Plain(0.85f, 0.86f, 0.84f), 8);
        b.Cone(new Vector3(0, 0, 0.8f), new Vector3(0, 0, 1.2f), 0.13f, UnitPaint.Plain(0.3f, 0.3f, 0.32f), 8);
        for (int k = 0; k < 4; k++) b.Box(Quaternion.Euler(0, 0, k * 90f) * new Vector3(0.16f, 0, -0.8f), new Vector3(0.14f, 0.02f, 0.35f), Quaternion.Euler(0, 0, k * 90f), UnitPaint.Plain(0.3f, 0.3f, 0.32f));
        b.Cyl(new Vector3(0, 0, -1.5f), new Vector3(0, 0, -1.0f), 0.16f, UnitPaint.Glow(new Color(1f, 0.75f, 0.4f)), 8, 0.05f);
        meshes[VisMissile] = b.ToMesh("Proj_Missile");
        b = new UnitMeshBuilder(false);
        b.Cyl(new Vector3(0, 0, -1.6f), new Vector3(0, 0, 1.2f), 0.27f, UnitPaint.Plain(0.2f, 0.22f, 0.24f), 10);
        b.Sphere(new Vector3(0, 0, 1.2f), new Vector3(0.27f, 0.27f, 0.35f), UnitPaint.Glow(new Color(0.4f, 1f, 0.7f)), 8);
        b.Cyl(new Vector3(0, 0, -1.9f), new Vector3(0, 0, -1.6f), 0.18f, UnitPaint.Plain(0.4f, 0.4f, 0.4f), 6);
        meshes[VisTorpedo] = b.ToMesh("Proj_Torpedo");
        b = new UnitMeshBuilder(false);
        b.Cyl(new Vector3(0, -0.4f, 0), new Vector3(0, 0.4f, 0), 0.32f, UnitPaint.Plain(0.15f, 0.15f, 0.16f), 10);
        b.Box(new Vector3(0, 0, 0), new Vector3(0.66f, 0.08f, 0.66f), UnitPaint.Glow(new Color(1f, 0.3f, 0.2f)));
        meshes[VisCharge] = b.ToMesh("Proj_Charge");
    }

    static byte VisOf(WeaponKind k)
    {
        switch (k)
        {
            case WeaponKind.MachineGun: case WeaponKind.Autocannon: return VisTracer;
            case WeaponKind.Cannon: case WeaponKind.Shell: return VisSlug;
            case WeaponKind.Rockets: return VisRocket;
            case WeaponKind.Missile: return VisMissile;
            case WeaponKind.Torpedo: return VisTorpedo;
            default: return VisCharge;
        }
    }

    /// Launch one round.
    public static void Fire(WeaponSpec spec, VehicleBase owner, Vector3 pos, Vector3 vel, VehicleBase target)
    {
        Ensure();
        if (count >= Max) return;
        ref var p = ref ps[count++];
        p.pos = pos; p.vel = vel; p.life = spec.life; p.age = 0f; p.trail = 0f; p.launchSpeed = vel.magnitude;
        p.spec = spec; p.owner = owner; p.target = target; p.team = owner != null ? owner.Team : -1;
        p.vis = VisOf(spec.kind);
        p.wet = VehicleWorld.Underwater(pos);
    }

    /// Rounds homing on `v` (the HUD's "MISSILE INCOMING").
    public static int IncomingOn(VehicleBase v)
    {
        int n = 0;
        for (int i = 0; i < count; i++) if (ps[i].target == v) n++;
        return n;
    }

    /// Flares and smoke: everything homing on `v` loses it.
    public static void BreakLocks(VehicleBase v)
    {
        for (int i = 0; i < count; i++) if (ps[i].target == v) ps[i].target = null;
    }

    public static void Clear() { for (int i = 0; i < count; i++) { ps[i].owner = null; ps[i].target = null; ps[i].spec = null; } count = 0; }

    // ---- stepping ------------------------------------------------------------------------------

    public static void Step(float dt)
    {
        if (dt <= 0f) return;
        for (int i = 0; i < count; i++)
        {
            bool dead = StepOne(ref ps[i], dt);
            if (dead)
            {
                ps[i] = ps[count - 1];
                ps[count - 1].owner = null; ps[count - 1].target = null; ps[count - 1].spec = null;
                count--; i--;
            }
        }
    }

    static bool StepOne(ref Proj p, float dt)
    {
        var s = p.spec;
        if (s == null) return true;
        p.age += dt; p.life -= dt;
        Vector3 prev = p.pos;
        float wy = VehicleWorld.WaterY(p.pos.x, p.pos.z);
        bool hasWater = !float.IsNaN(wy);
        bool under = hasWater && p.pos.y < wy;

        switch (s.kind)
        {
            case WeaponKind.Torpedo:
                if (!under) p.vel.y -= VehicleWorld.G * dt;            // dropped from a boat or launcher: falls in
                else
                {
                    if (!p.wet) { p.wet = true; VehicleFx.Emit(FxKind.Spray, new Vector3(p.pos.x, wy, p.pos.z), Vector3.up * 5f, 1.2f, 1.2f, new Color(0.9f, 0.95f, 1f, 0.8f), 5, 0.4f, 2f); }
                    Vector3 dir = p.vel.sqrMagnitude > 0.01f ? p.vel.normalized : Vector3.forward;
                    if (Alive(p.target, p.team))
                    {
                        Vector3 want = (p.target.Centre - p.pos).normalized;
                        dir = Vector3.RotateTowards(dir, want, s.homing * Mathf.Deg2Rad * dt, 0f);
                    }
                    if (p.pos.y > wy - 2.5f && dir.y > -0.05f) dir.y = -0.15f;   // keep under the surface
                    float spd = Mathf.MoveTowards(p.vel.magnitude, s.speed, 20f * dt);
                    p.vel = dir.normalized * spd;
                    Trail(ref p, dt, 0.05f, FxKind.Bubbles, 0.35f);
                }
                if (p.wet && hasWater && p.pos.y > wy + 0.5f) return true;   // left the water
                break;

            case WeaponKind.DepthCharge:
                if (!under) p.vel.y -= VehicleWorld.G * dt;
                else
                {
                    if (!p.wet) { p.wet = true; VehicleFx.Emit(FxKind.Spray, new Vector3(p.pos.x, wy, p.pos.z), Vector3.up * 4f, 1.4f, 1.4f, new Color(0.9f, 0.95f, 1f, 0.8f), 6, 0.5f, 2f); }
                    p.vel = Vector3.MoveTowards(p.vel, new Vector3(0f, -s.speed, 0f), 25f * dt);
                    if (wy - p.pos.y > 40f) { Detonate(ref p, p.pos, Vector3.up, null); return true; }
                    var near = NearestUnderwater(p.pos, 7f, p.owner);
                    if (near != null) { Detonate(ref p, p.pos, Vector3.up, null); return true; }
                    Trail(ref p, dt, 0.1f, FxKind.Bubbles, 0.25f);
                }
                break;

            case WeaponKind.Missile:
                if (under && s.waterOk)
                {
                    // Sub-launched: swim up and break the surface first.
                    Vector3 d = Vector3.RotateTowards(p.vel.sqrMagnitude > 0.01f ? p.vel.normalized : Vector3.up, Vector3.up, 120f * Mathf.Deg2Rad * dt, 0f);
                    p.vel = d * Mathf.Max(18f, p.vel.magnitude);
                    Trail(ref p, dt, 0.04f, FxKind.Bubbles, 0.4f);
                }
                else
                {
                    float spd = Mathf.Min(p.vel.magnitude + s.speed * 1.2f * dt, s.speed * 2f);
                    Vector3 dir = p.vel.sqrMagnitude > 0.01f ? p.vel.normalized : Vector3.forward;
                    if (Alive(p.target, p.team) && p.age > 0.2f)
                    {
                        var t = p.target;
                        float tt = (t.Centre - p.pos).magnitude / Mathf.Max(30f, spd);
                        Vector3 lead = t.Centre + t.Velocity * Mathf.Min(tt, 3f);
                        dir = Vector3.RotateTowards(dir, (lead - p.pos).normalized, s.homing * Mathf.Deg2Rad * dt, 0f);
                        if (t.Spec.Air && (t.Centre - p.pos).sqrMagnitude < 16f) { Detonate(ref p, p.pos, -dir, t); return true; }
                    }
                    p.vel = dir * spd;
                    Trail(ref p, dt, 0.03f, FxKind.Smoke, 0.8f);
                }
                break;

            case WeaponKind.Rockets:
                p.vel.y -= VehicleWorld.G * s.gravity * dt;
                Trail(ref p, dt, 0.04f, FxKind.Smoke, 0.6f);
                break;

            default:
                p.vel.y -= VehicleWorld.G * s.gravity * dt;
                if (under && !s.waterOk) p.vel *= Mathf.Exp(-6f * dt);   // bullets die in the water
                break;
        }

        p.pos += p.vel * dt;

        // ---- hits ----
        Vector3 seg = p.pos - prev;
        float segLen = seg.magnitude;
        if (segLen > 1e-4f)
        {
            // Hulls.
            if (SegmentHit(prev, p.pos, p.owner, out var hitV, out float tHit, out Vector3 hitN))
            {
                Vector3 at = prev + seg * tHit;
                Detonate(ref p, at, hitN, hitV);
                return true;
            }
            // Soldiers on the field (the ground battle's bodies).
            if (SoldierProbe != null && s.kind != WeaponKind.Torpedo && s.kind != WeaponKind.DepthCharge)
            {
                bool hitMan = false; Vector3 manAt = p.pos;
                try { hitMan = SoldierProbe(prev, p.pos, p.team, out manAt); } catch (System.Exception e) { Debug.LogException(e); SoldierProbe = null; }
                if (hitMan) { Detonate(ref p, manAt, -seg / segLen, null); return true; }
            }
            // Other colliders (props with colliders): announce the hit there.
            int n = Physics.RaycastNonAlloc(prev, seg / segLen, rayHits, segLen, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; int bi = -1;
            for (int k = 0; k < n; k++)
            {
                if (rayHits[k].collider != null && rayHits[k].collider.TryGetComponent<VehicleBase>(out _)) continue;
                if (rayHits[k].distance < best) { best = rayHits[k].distance; bi = k; }
            }
            if (bi >= 0)
            {
                Detonate(ref p, rayHits[bi].point, rayHits[bi].normal, null);
                return true;
            }
        }
        // The ground (or seabed).
        float g = VehicleWorld.GroundY(p.pos.x, p.pos.z);
        if (p.pos.y <= g)
        {
            Vector3 a = prev, b = p.pos;
            for (int k = 0; k < 5; k++)
            {
                Vector3 m = (a + b) * 0.5f;
                if (m.y > VehicleWorld.GroundY(m.x, m.z)) a = m; else b = m;
            }
            Detonate(ref p, b, VehicleWorld.Normal(b.x, b.z), null);
            return true;
        }
        // Into the water from above.
        if (hasWater && !p.wet)
        {
            float wNow = VehicleWorld.WaterY(p.pos.x, p.pos.z);
            if (!float.IsNaN(wNow) && p.pos.y < wNow && !s.waterOk)
            {
                p.wet = true;
                Vector3 at = new Vector3(p.pos.x, wNow, p.pos.z);
                if (s.splash > 0f) { Detonate(ref p, at, Vector3.up, null); return true; }
                VehicleFx.Impact(at, Vector3.up, 0.6f);
                p.life = Mathf.Min(p.life, 0.5f);
            }
            else if (!float.IsNaN(wNow) && p.pos.y < wNow) p.wet = true;
        }
        if (p.life <= 0f)
        {
            if (s.splash > 0f && s.kind != WeaponKind.Torpedo) Detonate(ref p, p.pos, Vector3.up, null);   // air burst
            return true;
        }
        if (!VehicleWorld.InField(p.pos, -300f) || p.pos.y > VehicleWorld.BaseY + 3000f) return true;
        return false;
    }

    static void Trail(ref Proj p, float dt, float every, FxKind k, float size)
    {
        p.trail += dt;
        if (p.trail < every) return;
        p.trail = 0f;
        var c = k == FxKind.Bubbles ? new Color(0.6f, 0.85f, 1f, 0.6f) : new Color(0.8f, 0.8f, 0.78f, 0.55f);
        VehicleFx.Emit(k, p.pos - p.vel.normalized * 1.2f, k == FxKind.Bubbles ? Vector3.up * 1.5f : Vector3.up * 0.3f, size, k == FxKind.Bubbles ? 2f : 1.6f, c, 1, 0.1f, 0.3f);
    }

    static bool Alive(VehicleBase v, int team) => v != null && !v.Dead && !v.Flaring && v.Team != team;

    static VehicleBase NearestUnderwater(Vector3 p, float r, VehicleBase skip)
    {
        var live = VehicleBase.Live;
        for (int i = 0; i < live.Count; i++)
        {
            var v = live[i];
            if (v == skip || v.Dead) continue;
            if ((v.Centre - p).sqrMagnitude < (r + v.Radius * 0.5f) * (r + v.Radius * 0.5f) && VehicleWorld.Underwater(v.Centre)) return v;
        }
        return null;
    }

    /// The first live vehicle hull (oriented box) the segment a -> b passes through, skipping `skip`.
    /// t is the fraction along the segment; n the outward face normal (world).
    public static bool SegmentHit(Vector3 a, Vector3 b, VehicleBase skip, out VehicleBase hit, out float t, out Vector3 n)
    {
        hit = null; t = 1f; n = Vector3.up;
        var live = VehicleBase.Live;
        Vector3 mid = (a + b) * 0.5f;
        float half = (b - a).magnitude * 0.5f;
        for (int i = 0; i < live.Count; i++)
        {
            var v = live[i];
            if (v == skip || v.Dead || v == null) continue;
            float reach = half + v.Radius;
            if ((v.Centre - mid).sqrMagnitude > reach * reach) continue;
            var tr = v.transform;
            Vector3 la = tr.InverseTransformPoint(a), lb = tr.InverseTransformPoint(b);
            Vector3 c = new Vector3(0f, v.Spec.centreY, 0f), e = v.Spec.size * 0.5f;
            la -= c; lb -= c;
            Vector3 d = lb - la;
            float t0 = 0f, t1 = 1f; int axis = -1; float sign = 0f; bool ok = true;
            for (int k = 0; k < 3 && ok; k++)
            {
                float o = la[k], dd = d[k], ext = e[k];
                if (Mathf.Abs(dd) < 1e-6f) { if (o < -ext || o > ext) ok = false; continue; }
                float inv = 1f / dd;
                float ta = (-ext - o) * inv, tb = (ext - o) * inv;
                float sgn = -1f;
                if (ta > tb) { float tmp = ta; ta = tb; tb = tmp; sgn = 1f; }
                if (ta > t0) { t0 = ta; axis = k; sign = sgn; }
                if (tb < t1) t1 = tb;
                if (t0 > t1) ok = false;
            }
            if (!ok || t0 >= t) continue;
            t = t0; hit = v;
            Vector3 ln = Vector3.zero;
            if (axis >= 0) ln[axis] = sign; else ln = -d.normalized;
            n = tr.TransformDirection(ln);
        }
        return hit != null;
    }

    static void Detonate(ref Proj p, Vector3 at, Vector3 n, VehicleBase direct)
    {
        var s = p.spec;
        var owner = p.owner;
        float dealt = 0f; bool killed = false;
        if (direct != null)
        {
            var h = new CombatHit { point = at, normal = n, damage = s.damage, armourPierce = s.ap, team = p.team, explosive = s.splash > 0f, radius = 0f };
            bool wasAlive = !direct.Dead;
            dealt += direct.TakeDamageFrom(h, owner);
            killed |= wasAlive && direct.Dead;
        }
        if (s.splash > 0f) dealt += Blast(at, s.splash, s.damage, s.ap, p.team, owner, direct, ref killed);
        CombatEvents.Raise(new CombatHit { point = at, normal = n, damage = s.damage, armourPierce = s.ap, team = p.team, explosive = s.splash > 0f, radius = Mathf.Max(s.splash, 0.6f) });
        if (s.splash > 0f) VehicleFx.Explosion(at, s.splash * 0.45f + 0.4f);
        else VehicleFx.Impact(at, n, 0.5f);
        if (owner != null && dealt > 0f) owner.OnShotHit(dealt, killed);
    }

    /// Blast damage to every vehicle within `radius` of `at` (linear fall-off, half armour-pierce).
    public static float Blast(Vector3 at, float radius, float damage, float ap, int team, VehicleBase owner, VehicleBase skip, ref bool killed)
    {
        float dealt = 0f;
        var live = VehicleBase.Live;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            if (i >= live.Count) continue;
            var v = live[i];
            if (v == null || v == skip || v.Dead) continue;
            float d = Mathf.Max(0f, (v.Centre - at).magnitude - v.Radius * 0.6f);
            if (d >= radius) continue;
            float f = 1f - d / radius;
            bool wasAlive = !v.Dead;
            dealt += v.TakeDamageFrom(new CombatHit { point = at, normal = (v.Centre - at).normalized, damage = damage * 0.7f * f, armourPierce = ap * 0.5f, team = team, explosive = true, radius = radius }, owner);
            killed |= wasAlive && v.Dead;
        }
        return dealt;
    }

    // ---- drawing --------------------------------------------------------------------------------

    public static void Draw()
    {
        if (count == 0 || meshes == null) return;
        for (int k = 0; k < VisCount; k++) batchN[k] = 0;
        for (int i = 0; i < count; i++)
        {
            ref var p = ref ps[i];
            int k = p.vis;
            if (batchN[k] >= 1023) continue;
            Vector3 v = p.vel;
            Quaternion r = v.sqrMagnitude > 0.01f ? Quaternion.LookRotation(v) : Quaternion.identity;
            Vector3 sc;
            switch (k)
            {
                case VisTracer:
                    float w = p.spec.kind == WeaponKind.Autocannon ? 0.2f : 0.11f;
                    sc = new Vector3(w, w, Mathf.Clamp(v.magnitude * 0.025f, 0.6f, 14f));
                    break;
                case VisSlug: sc = Vector3.one * (p.spec.kind == WeaponKind.Shell ? 0.45f : 0.32f); break;
                case VisCharge: r = Quaternion.identity; sc = Vector3.one; break;
                default: sc = Vector3.one; break;
            }
            batch[k][batchN[k]++] = Matrix4x4.TRS(p.pos, r, sc);
        }
        var mat = GroundUnitModels.Material;
        for (int k = 0; k < VisCount; k++)
            if (batchN[k] > 0) Graphics.DrawMeshInstanced(meshes[k], 0, mat, batch[k], batchN[k], null, ShadowCastingMode.Off, false);
    }
}

public class VehicleProjectilesHost : MonoBehaviour
{
    void Update() { VehicleProjectiles.Step(VehicleTime.Dt); }
    void LateUpdate() { VehicleProjectiles.Draw(); }
}

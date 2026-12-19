using UnityEngine;

// ============================================================================================
// INFANTRY MODELS (2026-12-18, docs/battle-theatres.md §6 A2; ground-warfare-design.md §9)
//
// "Please keep working on the assets and stuff for the space game. Think through the space battles and
//  ground battles..." [Jacob, 2026-12-18]
//
// battle-theatres §2: "Infantry by kit (light, medium, heavy, sealed, powered armour) and by species
// silhouette." One soldier = one mesh per pose, built from a BODY PLAN (the species' silhouette), a KIT
// (what armour is drawn over it) and a WEAPON:
//
//   Humanoid   (Terrans)    upright biped.
//   Aquatic    (Aquarii)    biped with a dorsal fin, head crest fin, forearm fins and webbed flipper feet.
//   Reptilian  (Pyrothians) hunched forward 28°, digitigrade legs, a heavy tail, a snout and a row of
//                           glowing ember crystal spikes down the back.
//   Insectoid  (Cryithn)    a centaur-like burrower: four splayed walking legs under a thorax and abdomen,
//                           an upright upper body with two arms, mandibles and antennae.
//   Avian      (Sylvans)    tall (2.3 m) and thin, long neck, beak, long digitigrade legs, a leaf crest
//                           and a leaf train behind.
//   Fallback   (any other)  stocky and short-legged with a dome head and one glowing eye.
//
//   Light    cloth fatigues, a soft cap, webbing; faction-coloured armband and scarf.
//   Medium   chest plate with a faction stripe, dome helmet, knee pads.
//   Heavy    bigger plates, shoulder pads (faction tops), thigh plates and shin guards, a visor.
//   Sealed   white vacuum suit, glass helmet BUBBLE with a collar ring, backpack with two air tanks.
//   Powered  1.22x bigger and much bulkier: huge pauldrons, armoured boots, slit visor that glows,
//            a backpack with glowing exhaust vents.
//
//   Rifle (held at low ready, shouldered to aim), HeavyGun (at the hip, drum fed), Launcher (on the
//   right shoulder).
//
// Poses: Stand, WalkA / WalkB (opposite strides), Aim, Prone (lying flat; the insectoid crouches low with
// its legs splayed instead). Meshes are in metres, +Z forward, feet on y = 0.
// Model space: +X right, +Y up. Vertex colours follow UnitPaint (faction marks, glows).
// ============================================================================================
public static class InfantryModels
{
    struct Dims
    {
        public bool digi;
        public float thigh, shin, meta, hipW, legW;
        public float torsoLen, torsoW, torsoD, lean;
        public float shoulderW, upperArm, foreArm, armW;
        public float neck, neckTilt, headR;
        public float tail, tailW;
    }

    struct Look
    {
        public Color skin, armour, cloth, dark, glass, glow, accent, leaf;
        public float bulk;
        public InfantryKit kit;
    }

    sealed class Ctx
    {
        public UnitMeshBuilder b;
        public Dims d;
        public Look L;
        public BodyPlan plan;
        public InfantryPose pose;
        public InfantryWeapon weapon;
        public bool Low => b.Low;
        public bool Prone => pose == InfantryPose.Prone;
    }

    // G6 direct control (2026-12-18): where the last Build put the weapon, head and left shoulder, so a
    // separately modelled weapon (Ground/Combat/WeaponModels) and helmet / emblem overlays can be hung there.
    static Matrix4x4 lastWeapon = Matrix4x4.identity, lastHead = Matrix4x4.identity, lastShoulder = Matrix4x4.identity;
    public static void LastFrames(out Matrix4x4 weapon, out Matrix4x4 head, out Matrix4x4 shoulderL)
    { weapon = lastWeapon; head = lastHead; shoulderL = lastShoulder; }

    static Quaternion R(float forwardDeg) => Quaternion.Euler(-forwardDeg, 0f, 0f);

    static Dims DimsFor(BodyPlan p)
    {
        switch (p)
        {
            case BodyPlan.Avian:
                return new Dims { digi = true, thigh = 0.40f, shin = 0.55f, meta = 0.30f, hipW = 0.10f, legW = 0.10f,
                    torsoLen = 0.60f, torsoW = 0.30f, torsoD = 0.20f, lean = 8f, shoulderW = 0.36f, upperArm = 0.32f, foreArm = 0.32f, armW = 0.075f,
                    neck = 0.30f, neckTilt = -4f, headR = 0.095f };
            case BodyPlan.Reptilian:
                return new Dims { digi = true, thigh = 0.42f, shin = 0.42f, meta = 0.22f, hipW = 0.14f, legW = 0.17f,
                    torsoLen = 0.70f, torsoW = 0.46f, torsoD = 0.32f, lean = 28f, shoulderW = 0.50f, upperArm = 0.33f, foreArm = 0.31f, armW = 0.12f,
                    neck = 0.14f, neckTilt = -18f, headR = 0.13f, tail = 1.1f, tailW = 0.22f };
            case BodyPlan.Aquatic:
                return new Dims { thigh = 0.43f, shin = 0.43f, hipW = 0.10f, legW = 0.12f,
                    torsoLen = 0.60f, torsoW = 0.34f, torsoD = 0.22f, lean = 6f, shoulderW = 0.40f, upperArm = 0.30f, foreArm = 0.30f, armW = 0.085f,
                    neck = 0.06f, headR = 0.12f };
            case BodyPlan.Fallback:
                return new Dims { thigh = 0.30f, shin = 0.30f, hipW = 0.12f, legW = 0.16f,
                    torsoLen = 0.55f, torsoW = 0.44f, torsoD = 0.32f, lean = 0f, shoulderW = 0.48f, upperArm = 0.28f, foreArm = 0.29f, armW = 0.11f,
                    neck = 0.02f, headR = 0.17f };
            case BodyPlan.Insectoid:
                return new Dims { thigh = 0.45f, shin = 0.6f, hipW = 0.18f, legW = 0.07f,
                    torsoLen = 0.50f, torsoW = 0.30f, torsoD = 0.20f, lean = 0f, shoulderW = 0.36f, upperArm = 0.28f, foreArm = 0.29f, armW = 0.07f,
                    neck = 0.05f, headR = 0.12f };
            default:
                return new Dims { thigh = 0.45f, shin = 0.45f, hipW = 0.10f, legW = 0.13f,
                    torsoLen = 0.62f, torsoW = 0.36f, torsoD = 0.22f, lean = 4f, shoulderW = 0.42f, upperArm = 0.30f, foreArm = 0.31f, armW = 0.09f,
                    neck = 0.08f, headR = 0.11f };
        }
    }

    static Color SkinOf(int species)
    {
        switch (species)
        {
            case 0: return new Color(0.80f, 0.62f, 0.50f);
            case 1: return new Color(0.24f, 0.60f, 0.58f);
            case 2: return new Color(0.26f, 0.21f, 0.20f);
            case 3: return new Color(0.78f, 0.84f, 0.95f);
            case 4: return new Color(0.42f, 0.34f, 0.22f);
            default: return new Color(0.55f, 0.55f, 0.6f);
        }
    }

    static Look LookFor(int species, InfantryKit kit)
    {
        var rc = RacePalette.For(species);
        var grey = new Color(0.46f, 0.47f, 0.50f);
        var L = new Look
        {
            kit = kit,
            skin = SkinOf(species),
            armour = Color.Lerp(rc.hull, grey, 0.35f),
            dark = new Color(0.13f, 0.13f, 0.14f),
            glass = new Color(0.55f, 0.74f, 0.84f),
            glow = rc.emissive,
            accent = rc.accent,
            leaf = new Color(0.36f, 0.70f, 0.28f),
            bulk = 1f,
        };
        L.cloth = Color.Lerp(L.armour * 0.62f, new Color(0.30f, 0.32f, 0.26f), 0.4f);
        L.cloth.a = 1f;
        switch (kit)
        {
            case InfantryKit.Light: L.bulk = 1f; break;
            case InfantryKit.Medium: L.bulk = 1.1f; break;
            case InfantryKit.Heavy: L.bulk = 1.25f; break;
            case InfantryKit.Sealed: L.bulk = 1.15f; L.cloth = new Color(0.80f, 0.82f, 0.84f); break;
            case InfantryKit.Powered: L.bulk = 1.6f; L.armour = Color.Lerp(rc.hull, new Color(0.36f, 0.37f, 0.41f), 0.3f); break;
        }
        return L;
    }

    /// Build one soldier mesh. `species` picks colours (-1 = neutral); `plan` the silhouette.
    public static Mesh Build(BodyPlan plan, int species, InfantryKit kit, InfantryWeapon weapon, InfantryPose pose, bool low)
    {
        var c = new Ctx
        {
            b = new UnitMeshBuilder(low),
            d = DimsFor(plan),
            L = LookFor(species, kit),
            plan = plan, pose = pose, weapon = weapon,
        };
        float scale = kit == InfantryKit.Powered ? 1.22f : 1f;
        c.b.Push(Vector3.zero, Quaternion.identity, scale);
        if (plan == BodyPlan.Insectoid) Insectoid(c);
        else Biped(c);
        c.b.Pop();
        return c.b.ToMesh($"Inf_{plan}_{species}_{kit}_{weapon}_{pose}{(low ? "_L1" : "")}");
    }

    // ---------------------------------------------------------------------------------------
    // Bipeds
    // ---------------------------------------------------------------------------------------

    struct Leg { public Vector3 hip, knee, ankle, toe; }

    static Leg LegChain(Dims d, float side, float swing, float bend)
    {
        var l = new Leg { hip = new Vector3(side * d.hipW, 0f, 0f) };
        if (d.digi)
        {
            l.knee = l.hip + R(swing + 28f) * Vector3.down * d.thigh;
            l.ankle = l.knee + R(swing - 38f - bend) * Vector3.down * d.shin;
            l.toe = l.ankle + R(swing + 12f) * Vector3.down * d.meta;
        }
        else
        {
            l.knee = l.hip + R(swing) * Vector3.down * d.thigh;
            l.ankle = l.knee + R(swing - bend) * Vector3.down * d.shin;
            l.toe = l.ankle;
        }
        return l;
    }

    static void Biped(Ctx c)
    {
        var b = c.b; var d = c.d; var L = c.L;
        float swingL = 0f, swingR = 0f, bendL = 4f, bendR = 4f;
        switch (c.pose)
        {
            case InfantryPose.WalkA: swingL = 26f; swingR = -22f; bendL = 8f; bendR = 32f; break;
            case InfantryPose.WalkB: swingL = -22f; swingR = 26f; bendL = 32f; bendR = 8f; break;
            case InfantryPose.Aim: swingL = 14f; swingR = -12f; bendL = 12f; bendR = 6f; break;
            case InfantryPose.Prone: swingL = -3f; swingR = -3f; bendL = 3f; bendR = 3f; break;
        }
        var legL = LegChain(d, -1f, swingL, bendL);
        var legR = LegChain(d, 1f, swingR, bendR);
        const float footH = 0.07f;

        float pelvisY;
        if (c.Prone)
        {
            // Lie down: the body frame (pelvis at the origin) pitched 90° forward, so body-up is world
            // forward and body-front is world down. Centred over the origin.
            float lift = d.torsoD * 0.5f * L.bulk + 0.03f;
            b.Push(new Vector3(0f, lift, -d.torsoLen * 0.5f), Quaternion.Euler(90f, 0f, 0f));
            pelvisY = 0f;
        }
        else pelvisY = -Mathf.Min(legL.toe.y, legR.toe.y) + footH;

        Vector3 pelvis = new Vector3(0f, pelvisY, 0f);
        DrawLeg(c, Offset(legL, pelvis), -1f);
        DrawLeg(c, Offset(legR, pelvis), 1f);

        float lean = c.Prone ? d.lean * 0.15f : d.lean;
        var torsoRot = Quaternion.Euler(lean, 0f, 0f);
        UpperBody(c, pelvis, torsoRot);

        // Tail: behind and down, resting on the ground when prone.
        if (d.tail > 0f)
        {
            Vector3 dir = c.Prone ? new Vector3(0f, -1f, 0.12f).normalized : new Vector3(0f, -0.35f, -1f).normalized;
            Vector3 a = pelvis + torsoRot * new Vector3(0f, 0.04f, -d.torsoD * 0.35f);
            int n = c.Low ? 2 : 3;
            float seg = d.tail / n, w = d.tailW * L.bulk;
            for (int i = 0; i < n; i++)
            {
                Vector3 bend = c.Prone ? Vector3.zero : new Vector3(0f, 0.12f * i, 0f);
                Vector3 e = a + (dir + bend).normalized * seg;
                b.SegTaper(a, e, w, w, 0.72f, UnitPaint.Plain(L.skin));
                a = e; w *= 0.72f;
            }
        }

        if (c.Prone) b.Pop();
    }

    static Leg Offset(Leg l, Vector3 o) => new Leg { hip = l.hip + o, knee = l.knee + o, ankle = l.ankle + o, toe = l.toe + o };

    static void DrawLeg(Ctx c, Leg l, float side)
    {
        var b = c.b; var d = c.d; var L = c.L;
        float w = d.legW * L.bulk;
        Color trousers = LegColour(c);
        b.SegTaper(l.hip, l.knee, w * 1.1f, w * 1.15f, 0.85f, trousers);
        b.SegTaper(l.knee, l.ankle, w, w, 0.8f, trousers);
        if (d.digi) b.SegTaper(l.ankle, l.toe, w * 0.7f, w * 0.7f, 0.85f, UnitPaint.Plain(L.kit == InfantryKit.Light ? L.skin : L.cloth));

        // Foot (or flipper): a box pointing forward, sole on the ground (prone: toes dug into it).
        bool flipper = c.plan == BodyPlan.Aquatic;
        float fl = flipper ? 0.34f : d.digi ? 0.2f : 0.26f;
        float fw = (flipper ? 0.16f : 0.11f) * Mathf.Sqrt(L.bulk);
        Color boot = L.kit == InfantryKit.Powered ? UnitPaint.Plain(L.armour) : UnitPaint.Plain(L.dark);
        if (flipper && L.kit != InfantryKit.Powered && L.kit != InfantryKit.Sealed) boot = UnitPaint.Plain(L.skin * 0.85f);
        if (c.Prone) b.Seg(l.toe, l.toe + Vector3.forward * fl * 0.6f, fw, 0.07f, boot);
        else
        {
            Vector3 heel = l.toe + new Vector3(0f, -0.035f, -0.05f);
            b.Seg(heel, heel + Vector3.forward * fl, fw, 0.07f, boot);
        }

        if (c.Low) return;
        // Kit on the legs.
        Vector3 kneeFront = l.knee + (c.Prone ? Vector3.zero : new Vector3(0f, 0f, w * 0.55f));
        switch (L.kit)
        {
            case InfantryKit.Medium:
                b.Box(kneeFront, new Vector3(w * 0.9f, w * 0.8f, w * 0.4f), UnitPaint.Plain(L.armour));
                break;
            case InfantryKit.Heavy:
            case InfantryKit.Powered:
                b.SegTaper(Vector3.Lerp(l.hip, l.knee, 0.15f), Vector3.Lerp(l.hip, l.knee, 0.85f), w * 1.35f, w * 1.35f, 0.9f, UnitPaint.Plain(L.armour));
                b.SegTaper(Vector3.Lerp(l.knee, l.ankle, 0.1f), Vector3.Lerp(l.knee, l.ankle, 0.8f), w * 1.2f, w * 1.25f, 0.85f, UnitPaint.Plain(L.armour));
                b.Box(kneeFront, new Vector3(w * 1.1f, w, w * 0.5f), L.kit == InfantryKit.Powered ? UnitPaint.Mark(0.55f) : UnitPaint.Plain(L.armour * 0.85f));
                break;
        }
    }

    static Color LegColour(Ctx c)
    {
        var L = c.L;
        switch (L.kit)
        {
            case InfantryKit.Powered: return UnitPaint.Plain(L.armour * 0.8f);
            case InfantryKit.Sealed: return UnitPaint.Plain(L.cloth);
            default: return UnitPaint.Plain(L.cloth);
        }
    }

    // ---------------------------------------------------------------------------------------
    // Upper body: torso, kit, head, arms and weapon. `pelvis` is the base of the torso.
    // ---------------------------------------------------------------------------------------

    static void UpperBody(Ctx c, Vector3 pelvis, Quaternion torsoRot)
    {
        var b = c.b; var d = c.d; var L = c.L;
        float bulk = L.bulk;
        float tw = d.torsoW * bulk, td = d.torsoD * bulk;
        Vector3 up = torsoRot * Vector3.up, right = torsoRot * Vector3.right, front = torsoRot * Vector3.forward;
        Vector3 mid = pelvis + up * (d.torsoLen * 0.45f);
        Vector3 chestTop = pelvis + up * d.torsoLen;
        Color body = UnitPaint.Plain(L.cloth);

        // Torso: abdomen then chest.
        b.SegTaper(pelvis, mid, tw * 0.86f, td * 0.92f, 1.05f, body, right);
        b.SegTaper(mid, chestTop, tw * 0.95f, td, 1.08f, body, right);
        // Belt.
        b.Seg(pelvis + up * 0.02f, pelvis + up * 0.09f, tw * 0.92f, td * 1.02f, UnitPaint.Plain(L.dark), right);

        Vector3 chestMid = Vector3.Lerp(mid, chestTop, 0.5f);
        switch (L.kit)
        {
            case InfantryKit.Light:
                if (!c.Low)
                {
                    // Webbing straps and a faction scarf at the neck.
                    b.Seg(chestMid + front * td * 0.52f - right * tw * 0.3f, chestTop + front * td * 0.5f + right * tw * 0.3f - up * 0.04f, 0.04f, 0.02f, UnitPaint.Plain(L.dark), right);
                    b.Seg(chestTop - up * 0.06f, chestTop + up * 0.02f, tw * 0.55f, td * 0.8f, UnitPaint.Mark(0.7f), right);
                }
                break;
            case InfantryKit.Medium:
                b.SegTaper(mid + up * 0.03f, chestTop - up * 0.02f, tw * 1.02f, td * 1.12f, 1.05f, UnitPaint.Plain(L.armour), right);
                b.Seg(chestMid - up * 0.03f + front * td * 0.08f, chestMid + up * 0.03f + front * td * 0.08f, tw * 1.05f, td * 1.12f, UnitPaint.Mark(), right);
                break;
            case InfantryKit.Heavy:
                b.SegTaper(pelvis + up * 0.1f, mid, tw * 0.96f, td * 1.08f, 1.05f, UnitPaint.Plain(L.armour * 0.9f), right);
                b.SegTaper(mid, chestTop, tw * 1.08f, td * 1.18f, 1.08f, UnitPaint.Plain(L.armour), right);
                b.Seg(chestMid + front * td * 0.1f, chestMid + up * 0.07f + front * td * 0.1f, tw * 0.5f, td * 1.18f, UnitPaint.Mark(), right);
                break;
            case InfantryKit.Sealed:
                // Backpack with two air tanks, faction-marked pack.
                {
                    Vector3 pc = chestMid - front * (td * 0.5f + 0.09f);
                    b.Box(pc, new Vector3(tw * 0.75f, d.torsoLen * 0.5f, 0.16f), torsoRot, UnitPaint.Mark(0.6f));
                    if (!c.Low)
                        for (int s = -1; s <= 1; s += 2)
                        {
                            Vector3 tc = pc - front * 0.1f + right * (s * tw * 0.2f);
                            b.Cyl(tc - up * d.torsoLen * 0.28f, tc + up * d.torsoLen * 0.3f, 0.065f, UnitPaint.Plain(0.75f, 0.76f, 0.78f), 8);
                        }
                    b.Seg(chestMid - up * 0.04f + front * td * 0.05f, chestMid + up * 0.02f + front * td * 0.05f, tw * 1.02f, td * 1.06f, UnitPaint.Plain(L.dark), right);
                }
                break;
            case InfantryKit.Powered:
                b.SegTaper(pelvis + up * 0.06f, chestTop, tw * 1.12f, td * 1.2f, 1.18f, UnitPaint.Plain(L.armour), right);
                b.Seg(chestMid + front * td * 0.2f, chestMid + up * 0.1f + front * td * 0.2f, tw * 0.62f, td * 1.12f, UnitPaint.Mark(), right);
                {
                    Vector3 pc = chestMid - front * (td * 0.55f + 0.12f) + up * 0.04f;
                    b.Box(pc, new Vector3(tw * 0.9f, d.torsoLen * 0.62f, 0.24f), torsoRot, UnitPaint.Plain(L.armour * 0.8f));
                    if (!c.Low)
                        for (int s = -1; s <= 1; s += 2)
                            b.Cyl(pc - front * 0.12f + right * (s * tw * 0.22f) - up * 0.05f, pc - front * 0.2f + right * (s * tw * 0.22f) - up * 0.05f, 0.06f, UnitPaint.Glow(L.glow * 0.8f), 8);
                }
                break;
        }

        // Species extras on the torso.
        if (c.plan == BodyPlan.Aquatic && !(L.kit == InfantryKit.Sealed || L.kit == InfantryKit.Powered))
        {
            // Dorsal fin along the back.
            Vector3 a = pelvis + up * (d.torsoLen * 0.25f) - front * (td * 0.5f);
            Vector3 t = chestTop - front * (td * 0.5f) - up * 0.05f;
            b.Card(a, a - front * 0.06f, t - front * 0.2f, t, UnitPaint.Plain(L.skin * 0.8f));
        }
        if (c.plan == BodyPlan.Reptilian)
        {
            // Crystal spikes down the back (glowing ember for the Pyrothians).
            int n = c.Low ? 2 : 4;
            for (int i = 0; i < n; i++)
            {
                float f = (i + 0.5f) / n;
                Vector3 baseP = Vector3.Lerp(pelvis, chestTop, f) - front * (td * 0.5f + (L.kit == InfantryKit.Sealed || L.kit == InfantryKit.Powered ? 0.14f : 0f));
                Vector3 tip = baseP + (up * 0.6f - front).normalized * (0.14f + 0.05f * Mathf.Sin(i * 2.1f));
                b.Cone(baseP, tip, 0.05f, UnitPaint.Glow(L.glow * 0.55f), 4);
            }
        }
        if (c.plan == BodyPlan.Avian && !c.Low)
        {
            // A leaf train hanging behind.
            Vector3 a = pelvis + up * 0.12f - front * (td * 0.5f);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 tipP = a + (-front * 0.5f - up * 0.35f + right * (s * 0.12f));
                b.Card(a + right * (s * 0.05f), a + right * (s * 0.12f), tipP, tipP - right * (s * 0.06f), UnitPaint.Plain(L.leaf * 0.85f));
            }
        }

        // Shoulders and pads.
        Vector3 sL = pelvis + torsoRot * new Vector3(-d.shoulderW * 0.5f * Mathf.Sqrt(bulk), d.torsoLen - 0.06f, 0f);
        Vector3 sR = pelvis + torsoRot * new Vector3(d.shoulderW * 0.5f * Mathf.Sqrt(bulk), d.torsoLen - 0.06f, 0f);
        float padK = L.kit == InfantryKit.Powered ? 0.22f : L.kit == InfantryKit.Heavy ? 0.16f : L.kit == InfantryKit.Sealed ? 0.11f : 0f;
        if (padK > 0f)
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 sp = (s < 0 ? sL : sR) + up * 0.04f + right * (s * 0.03f);
                b.Box(sp, new Vector3(padK * 1.1f, padK * 0.6f, padK * 1.2f), torsoRot * Quaternion.Euler(0f, 0f, -s * 18f), UnitPaint.Plain(L.armour));
                b.Box(sp + up * padK * 0.32f, new Vector3(padK * 0.9f, padK * 0.08f, padK * 1.0f), torsoRot * Quaternion.Euler(0f, 0f, -s * 18f), UnitPaint.Mark());
            }

        // Neck and head.
        Quaternion neckRot = Quaternion.Euler(c.Prone ? d.lean * 0.15f : d.lean * 0.4f + d.neckTilt, 0f, 0f);
        if (c.plan == BodyPlan.Reptilian && !c.Prone) neckRot = Quaternion.Euler(d.lean * 0.4f + d.neckTilt, 0f, 0f);
        Vector3 neckTop = chestTop + neckRot * Vector3.up * d.neck;
        if (d.neck > 0.03f) b.SegTaper(chestTop - up * 0.03f, neckTop, d.headR * 0.8f, d.headR * 0.8f, 0.8f, UnitPaint.Plain(L.skin));
        Vector3 headC = neckTop + neckRot * Vector3.up * d.headR * 0.85f;
        // Lying flat, the head tips back to look forward (body-up is world forward there).
        Head(c, headC, c.Prone ? Quaternion.Euler(-65f, 0f, 0f) : neckRot);
        lastHead = b.Frame * Matrix4x4.TRS(headC, c.Prone ? Quaternion.Euler(-65f, 0f, 0f) : neckRot, Vector3.one);
        lastShoulder = b.Frame * Matrix4x4.TRS(sL, torsoRot, Vector3.one);

        // Weapon and arms.
        WeaponAndArms(c, pelvis, torsoRot, sL, sR, chestTop, headC);
    }

    static void Head(Ctx c, Vector3 h, Quaternion rot)
    {
        var b = c.b; var d = c.d; var L = c.L;
        float r = d.headR;
        Vector3 up = rot * Vector3.up, front = rot * Vector3.forward, right = rot * Vector3.right;
        Color skin = UnitPaint.Plain(L.skin);
        switch (c.plan)
        {
            case BodyPlan.Reptilian:
                b.Box(h, new Vector3(r * 1.6f, r * 1.4f, r * 1.7f), rot, skin);
                b.Box(h + front * r * 1.3f - up * r * 0.25f, new Vector3(r * 1.0f, r * 0.8f, r * 1.4f), rot, skin);
                if (!c.Low)
                    for (int s = -1; s <= 1; s += 2)
                        b.Box(h + front * r * 0.85f + up * r * 0.25f + right * (s * r * 0.55f), new Vector3(r * 0.25f, r * 0.18f, r * 0.12f), rot, UnitPaint.Glow(L.glow));
                break;
            case BodyPlan.Avian:
                b.Sphere(h, new Vector3(r, r * 1.05f, r * 1.15f), skin, 10, rot);
                b.Cone(h + front * r * 0.8f, h + front * r * 2.6f - up * r * 0.3f, r * 0.42f, UnitPaint.Plain(0.75f, 0.62f, 0.3f), 6);
                if (!c.Low)
                    for (int i = 0; i < 3; i++)
                    {
                        float a = -30f + i * 30f;
                        Vector3 tip = h + Quaternion.AngleAxis(a, front) * (up * r * 3.2f) - front * r * 1.4f;
                        Vector3 sideV = Quaternion.AngleAxis(a, front) * right * r * 0.35f;
                        b.Card(h + up * r * 0.5f - sideV, h + up * r * 0.5f + sideV, tip + sideV * 0.4f, tip - sideV * 0.4f, UnitPaint.Plain(L.leaf));
                    }
                break;
            case BodyPlan.Aquatic:
                b.Sphere(h + front * r * 0.1f, new Vector3(r * 0.95f, r, r * 1.3f), skin, 10, rot);
                if (!c.Low && c.L.kit != InfantryKit.Sealed && c.L.kit != InfantryKit.Powered)
                    b.Card(h + up * r * 0.7f + front * r * 0.6f, h + up * r * 0.9f - front * r * 0.2f, h + up * r * 0.6f - front * r * 1.8f, h - front * r * 1.2f, UnitPaint.Plain(L.skin * 0.75f));
                if (!c.Low)
                    for (int s = -1; s <= 1; s += 2)
                        b.Box(h + front * r * 0.95f + up * r * 0.2f + right * (s * r * 0.45f), new Vector3(r * 0.3f, r * 0.2f, r * 0.1f), rot, UnitPaint.Plain(0.05f, 0.05f, 0.08f));
                break;
            case BodyPlan.Insectoid:
                b.Sphere(h, new Vector3(r * 1.05f, r * 0.95f, r * 1.1f), skin, 10, rot);
                if (!c.Low)
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        // Mandibles and antennae, and two compound eyes.
                        b.SegTaper(h + front * r * 0.7f + right * (s * r * 0.4f) - up * r * 0.4f, h + front * r * 1.6f + right * (s * r * 0.15f) - up * r * 0.6f, r * 0.22f, r * 0.2f, 0.4f, UnitPaint.Plain(L.skin * 0.6f));
                        b.SegTaper(h + up * r * 0.8f + right * (s * r * 0.3f) + front * r * 0.3f, h + up * r * 2.6f + right * (s * r * 1.0f) + front * r * 1.0f, 0.02f, 0.02f, 0.6f, UnitPaint.Plain(L.skin * 0.7f));
                        b.Sphere(h + front * r * 0.75f + right * (s * r * 0.5f) + up * r * 0.15f, new Vector3(r * 0.3f, r * 0.35f, r * 0.25f), UnitPaint.Glow(L.glow * 0.6f), 6, rot);
                    }
                }
                break;
            case BodyPlan.Fallback:
                b.Sphere(h, new Vector3(r * 1.1f, r * 0.9f, r), skin, 10, rot);
                b.Ball(h + front * r * 0.85f, r * 0.28f, UnitPaint.Glow(L.glow));
                break;
            default:
                b.Sphere(h, new Vector3(r * 0.92f, r * 1.05f, r), skin, 10, rot);
                break;
        }

        // Helmets.
        float hr = c.plan == BodyPlan.Fallback ? r * 1.1f : r;
        switch (L.kit)
        {
            case InfantryKit.Light:
                b.Sphere(h + up * r * 0.15f, new Vector3(hr * 1.08f, hr * 0.9f, hr * 1.1f), UnitPaint.Plain(L.cloth * 0.85f), 10, rot, 0f);
                if (!c.Low) b.Box(h + up * r * 0.2f + front * hr * 0.95f, new Vector3(hr * 1.4f, 0.015f, hr * 0.7f), rot, UnitPaint.Plain(L.cloth * 0.8f));
                break;
            case InfantryKit.Medium:
                b.Sphere(h + up * r * 0.05f, new Vector3(hr * 1.2f, hr * 1.12f, hr * 1.22f), UnitPaint.Plain(L.armour), 10, rot, -0.1f);
                break;
            case InfantryKit.Heavy:
                b.Sphere(h + up * r * 0.05f, new Vector3(hr * 1.25f, hr * 1.18f, hr * 1.28f), UnitPaint.Plain(L.armour), 10, rot, -0.35f);
                b.Box(h + front * hr * 1.05f, new Vector3(hr * 1.6f, hr * 0.45f, hr * 0.35f), rot, UnitPaint.Plain(0.10f, 0.14f, 0.18f));
                break;
            case InfantryKit.Sealed:
                {
                    // The bubble is pushed forward and grown over a snout or a beak so it still encloses the face.
                    bool longFace = c.plan == BodyPlan.Reptilian || c.plan == BodyPlan.Avian;
                    float br = longFace ? r * 2.1f : Mathf.Max(hr, r * 1.2f) * 1.55f;
                    b.Sphere(h + front * (longFace ? r * 0.55f : r * 0.15f), Vector3.one * br, UnitPaint.Plain(L.glass), 12, rot);
                }
                b.Cyl(h - up * r * 1.25f, h - up * r * 0.95f, r * 1.25f, UnitPaint.Plain(0.6f, 0.62f, 0.66f), 10);
                break;
            case InfantryKit.Powered:
                b.Box(h + up * r * 0.1f, new Vector3(hr * 2.3f, hr * 2.3f, hr * 2.4f), rot, UnitPaint.Plain(L.armour));
                b.Box(h + front * hr * 1.22f + up * r * 0.25f, new Vector3(hr * 1.8f, hr * 0.22f, hr * 0.06f), rot, UnitPaint.Glow(L.glow));
                if (!c.Low) b.Box(h + up * hr * 1.35f, new Vector3(hr * 0.35f, hr * 0.3f, hr * 2.0f), rot, UnitPaint.Mark());
                break;
        }
    }

    // ---------------------------------------------------------------------------------------
    // Weapons and arms
    // ---------------------------------------------------------------------------------------

    /// The weapon's two grips (rear = trigger hand, fore = support hand) in its own frame; origin = rear grip.
    static void Grips(InfantryWeapon w, out Vector3 rear, out Vector3 fore)
    {
        rear = Vector3.zero;
        switch (w)
        {
            case InfantryWeapon.HeavyGun: fore = new Vector3(-0.02f, 0.02f, 0.42f); break;
            case InfantryWeapon.Launcher: fore = new Vector3(0f, 0f, 0.32f); break;
            default: fore = new Vector3(0f, -0.01f, 0.3f); break;
        }
    }

    static void DrawWeapon(UnitMeshBuilder b, InfantryWeapon w)
    {
        var gun = UnitPaint.Plain(0.16f, 0.16f, 0.17f);
        var gun2 = UnitPaint.Plain(0.28f, 0.28f, 0.30f);
        switch (w)
        {
            case InfantryWeapon.Rifle:
                b.Box(new Vector3(0f, 0.035f, 0.12f), new Vector3(0.055f, 0.09f, 0.42f), gun2);
                b.Box(new Vector3(0f, 0.02f, -0.17f), new Vector3(0.045f, 0.08f, 0.22f), gun);
                b.Cyl(new Vector3(0f, 0.05f, 0.32f), new Vector3(0f, 0.05f, 0.62f), 0.014f, gun, 6);
                if (!b.Low)
                {
                    b.Box(new Vector3(0f, -0.05f, 0.14f), new Vector3(0.035f, 0.12f, 0.06f), gun);
                    b.Box(new Vector3(0f, -0.04f, 0.0f), new Vector3(0.03f, 0.08f, 0.035f), gun);
                    b.Cyl(new Vector3(0f, 0.1f, 0.04f), new Vector3(0f, 0.1f, 0.2f), 0.018f, gun, 6);
                }
                break;
            case InfantryWeapon.HeavyGun:
                b.Box(new Vector3(0f, 0.04f, 0.2f), new Vector3(0.1f, 0.14f, 0.62f), gun2);
                b.Cyl(new Vector3(0f, 0.05f, 0.5f), new Vector3(0f, 0.05f, 1.02f), 0.03f, gun, 8);
                b.Cyl(new Vector3(0f, 0.05f, 0.5f), new Vector3(0f, 0.05f, 0.8f), 0.05f, gun, 8);
                if (!b.Low)
                {
                    b.Cyl(new Vector3(-0.08f, 0.0f, 0.18f), new Vector3(-0.2f, 0.0f, 0.18f), 0.1f, gun, 10);
                    b.Box(new Vector3(0f, 0.15f, 0.25f), new Vector3(0.03f, 0.06f, 0.2f), gun);
                    b.Box(new Vector3(0f, -0.05f, 0.0f), new Vector3(0.035f, 0.1f, 0.04f), gun);
                }
                break;
            case InfantryWeapon.Launcher:
                b.Cyl(new Vector3(0f, 0.12f, -0.55f), new Vector3(0f, 0.12f, 0.62f), 0.075f, gun2, 10);
                b.Cyl(new Vector3(0f, 0.12f, 0.55f), new Vector3(0f, 0.12f, 0.7f), 0.075f, gun, 10, 0.095f);
                b.Box(new Vector3(0f, 0.04f, 0f), new Vector3(0.03f, 0.1f, 0.04f), gun);
                if (!b.Low)
                {
                    b.Box(new Vector3(0f, 0.04f, 0.32f), new Vector3(0.03f, 0.08f, 0.04f), gun);
                    b.Box(new Vector3(-0.1f, 0.17f, 0.15f), new Vector3(0.05f, 0.07f, 0.12f), gun);
                    b.Box(new Vector3(0f, 0.12f, 0.15f), new Vector3(0.155f, 0.155f, 0.05f), UnitPaint.Mark(0.55f));
                }
                break;
        }
    }

    static void WeaponAndArms(Ctx c, Vector3 pelvis, Quaternion torsoRot, Vector3 sL, Vector3 sR, Vector3 chestTop, Vector3 headC)
    {
        var b = c.b; var d = c.d; var L = c.L;
        float bulk = L.bulk;
        Vector3 front = torsoRot * Vector3.forward, up = torsoRot * Vector3.up;
        float td = d.torsoD * bulk;
        bool aim = c.pose == InfantryPose.Aim;
        Vector3 pos; Quaternion rot;

        if (c.Prone)
        {
            // Body frame: weapon along body-up (world forward), beside the head.
            rot = Quaternion.Euler(-90f, 0f, 0f);
            float y = sR.y + 0.24f;
            pos = new Vector3(0.1f, y, c.weapon == InfantryWeapon.Launcher ? -0.06f : 0.02f);
            if (c.weapon == InfantryWeapon.Launcher) pos.x = 0.2f;
        }
        else
        {
            switch (c.weapon)
            {
                case InfantryWeapon.HeavyGun:
                    rot = aim ? Quaternion.identity : Quaternion.Euler(8f, 0f, 0f);
                    pos = pelvis + up * (d.torsoLen * 0.42f) + torsoRot * new Vector3(0.16f * Mathf.Sqrt(bulk), 0f, 0f) + front * (td * 0.5f + 0.1f) + (aim ? Vector3.up * 0.06f : Vector3.zero);
                    break;
                case InfantryWeapon.Launcher:
                    rot = aim ? Quaternion.identity : Quaternion.Euler(c.pose == InfantryPose.Stand ? -6f : -10f, 0f, 0f);
                    pos = sR + new Vector3(0.03f, 0.03f, 0.1f);
                    break;
                default:
                    if (aim)
                    {
                        rot = Quaternion.identity;
                        pos = sR + new Vector3(-0.1f, -0.01f, 0.16f);
                    }
                    else
                    {
                        rot = Quaternion.Euler(28f, -12f, 0f);
                        pos = pelvis + up * (d.torsoLen * 0.55f) + torsoRot * new Vector3(0.1f, 0f, 0f) + front * (td * 0.5f + 0.06f);
                    }
                    break;
            }
        }

        lastWeapon = b.Frame * Matrix4x4.TRS(pos, rot, Vector3.one);
        if (c.weapon != InfantryWeapon.None)
        {
            b.Push(pos, rot);
            DrawWeapon(b, c.weapon);
            b.Pop();
        }

        Grips(c.weapon, out var gR, out var gF);
        Vector3 hR = pos + rot * gR, hF = pos + rot * gF;
        Vector3 poleR, poleL;
        if (c.Prone) { poleR = new Vector3(0.6f, -0.2f, 1f); poleL = new Vector3(-0.6f, -0.2f, 1f); }
        else { poleR = new Vector3(0.7f, -1f, -0.4f); poleL = new Vector3(-0.7f, -1f, -0.2f); }
        Arm(c, sR, hR, poleR, 1f);
        Arm(c, sL, hF, poleL, -1f);
    }

    static Vector3 Elbow(Vector3 s, Vector3 h, float u, float f, Vector3 pole)
    {
        Vector3 dv = h - s;
        float len = dv.magnitude;
        if (len < 1e-4f) return s + pole.normalized * u;
        Vector3 dir = dv / len;
        len = Mathf.Min(len, (u + f) * 0.999f);
        float a = (u * u - f * f + len * len) / (2f * len);
        float hh = Mathf.Sqrt(Mathf.Max(0f, u * u - a * a));
        Vector3 pp = pole - dir * Vector3.Dot(pole, dir);
        if (pp.sqrMagnitude < 1e-6f) pp = Vector3.down - dir * dir.y;
        pp.Normalize();
        return s + dir * a + pp * hh;
    }

    static void Arm(Ctx c, Vector3 s, Vector3 h, Vector3 pole, float side)
    {
        var b = c.b; var d = c.d; var L = c.L;
        float w = d.armW * L.bulk;
        Vector3 e = Elbow(s, h, d.upperArm, d.foreArm, pole);
        Color sleeve = L.kit == InfantryKit.Powered ? UnitPaint.Plain(L.armour * 0.9f) : UnitPaint.Plain(L.cloth);
        b.SegTaper(s, e, w, w, 0.9f, sleeve);
        Color fore = L.kit == InfantryKit.Light && c.plan != BodyPlan.Humanoid ? UnitPaint.Plain(L.skin) : sleeve;
        b.SegTaper(e, h, w * 0.92f, w * 0.92f, 0.85f, fore);
        Color hand = L.kit == InfantryKit.Light ? UnitPaint.Plain(L.skin) : UnitPaint.Plain(L.dark);
        if (L.kit == InfantryKit.Powered) hand = UnitPaint.Plain(L.armour * 0.7f);
        b.Ball(h, w * 0.62f, hand, 6);

        if (c.Low) return;
        if (L.kit == InfantryKit.Light && side < 0f)
            b.Seg(Vector3.Lerp(s, e, 0.35f), Vector3.Lerp(s, e, 0.6f), w * 1.15f, w * 1.15f, UnitPaint.Mark(0.75f));
        if (L.kit == InfantryKit.Heavy || L.kit == InfantryKit.Powered)
            b.SegTaper(Vector3.Lerp(e, h, 0.1f), Vector3.Lerp(e, h, 0.8f), w * 1.3f, w * 1.3f, 0.85f, UnitPaint.Plain(L.armour));
        if (c.plan == BodyPlan.Aquatic && L.kit != InfantryKit.Powered && L.kit != InfantryKit.Sealed)
        {
            // Forearm fin.
            Vector3 mid = Vector3.Lerp(e, h, 0.4f);
            Vector3 dirF = (h - e).normalized;
            Vector3 outV = Vector3.Cross(dirF, Vector3.up).normalized * side;
            if (outV.sqrMagnitude < 0.5f) outV = Vector3.right * side;
            b.Card(mid - dirF * 0.1f, mid + dirF * 0.1f, mid + outV * 0.05f - Vector3.up * 0.1f + dirF * 0.02f, mid - dirF * 0.14f - Vector3.up * 0.08f, UnitPaint.Plain(L.skin * 0.75f));
        }
    }

    // ---------------------------------------------------------------------------------------
    // Insectoid (Cryithn): four walking legs, thorax and abdomen, an upright upper body.
    // ---------------------------------------------------------------------------------------

    static void Insectoid(Ctx c)
    {
        var b = c.b; var d = c.d; var L = c.L;
        bool crouch = c.Prone;
        float h = crouch ? 0.42f : 0.78f;
        float bulk = Mathf.Sqrt(L.bulk);
        Color chitin = UnitPaint.Plain(L.skin);
        Color dark = UnitPaint.Plain(L.skin * 0.6f);
        bool armoured = L.kit != InfantryKit.Light;
        Color shell = armoured ? UnitPaint.Plain(L.armour) : chitin;

        // Thorax and abdomen.
        Vector3 thorax = new Vector3(0f, h, 0f);
        b.Sphere(thorax, new Vector3(0.2f, 0.17f, 0.26f) * bulk, chitin, 10);
        Vector3 abd = new Vector3(0f, h + 0.06f, -0.55f);
        b.Sphere(abd, new Vector3(0.3f, 0.24f, 0.46f) * bulk, chitin, 12);
        // Carapace plate over the abdomen with a faction stripe.
        if (armoured)
        {
            b.Sphere(abd + new Vector3(0f, 0.04f, 0f), new Vector3(0.31f, 0.22f, 0.44f) * bulk, shell, 12, default, 0f);
            if (!c.Low) b.Box(abd + new Vector3(0f, 0.25f * bulk, 0f), new Vector3(0.09f, 0.03f, 0.6f), UnitPaint.Mark());
        }
        if (L.kit == InfantryKit.Sealed || L.kit == InfantryKit.Powered)
        {
            // Tanks / power pack riding on the abdomen.
            Vector3 pc = abd + new Vector3(0f, 0.3f * bulk, 0.05f);
            b.Box(pc, new Vector3(0.3f, 0.14f, 0.36f), L.kit == InfantryKit.Sealed ? UnitPaint.Mark(0.6f) : UnitPaint.Plain(L.armour * 0.8f));
            if (L.kit == InfantryKit.Powered && !c.Low) b.Cyl(pc + new Vector3(0, 0, -0.18f), pc + new Vector3(0, 0, -0.26f), 0.06f, UnitPaint.Glow(L.glow * 0.8f), 8);
        }

        // Four legs: two pairs, alternating in the walk.
        float[] attachZ = { 0.12f, -0.18f };
        for (int pair = 0; pair < 2; pair++)
            for (int s = -1; s <= 1; s += 2)
            {
                int group = (pair + (s > 0 ? 1 : 0)) % 2;   // diagonal pairs step together
                float swing = 0f, lift = 0f;
                if (c.pose == InfantryPose.WalkA) { swing = group == 0 ? 22f : -18f; lift = group == 0 ? 0.12f : 0f; }
                if (c.pose == InfantryPose.WalkB) { swing = group == 0 ? -18f : 22f; lift = group == 0 ? 0f : 0.12f; }
                float baseYaw = pair == 0 ? 35f : -30f;
                Quaternion yaw = Quaternion.Euler(0f, s * (90f - baseYaw - swing), 0f);
                Vector3 root = new Vector3(s * 0.16f * bulk, h - 0.02f, attachZ[pair]);
                Vector3 outDir = yaw * Vector3.forward;   // horizontal, outward
                float reach = crouch ? 0.62f : 0.42f;
                Vector3 knee = root + outDir * reach + Vector3.up * ((crouch ? 0.32f : 0.26f) + lift);
                Vector3 foot = root + outDir * (reach + (crouch ? 0.28f : 0.22f));
                foot.y = lift * 0.6f;
                float w = d.legW * bulk;
                b.SegTaper(root, knee, w * 1.2f, w * 1.2f, 0.85f, armoured ? shell : chitin, Vector3.up);
                b.SegTaper(knee, foot, w, w, 0.45f, dark, Vector3.up);
                if (!c.Low && (L.kit == InfantryKit.Heavy || L.kit == InfantryKit.Powered))
                    b.SegTaper(Vector3.Lerp(root, knee, 0.2f), Vector3.Lerp(root, knee, 0.85f), w * 1.6f, w * 1.6f, 0.8f, UnitPaint.Plain(L.armour), Vector3.up);
            }

        // The upper body rises from the front of the thorax.
        Vector3 pelvis = thorax + new Vector3(0f, 0.08f, 0.16f);
        var torsoRot = Quaternion.Euler(crouch ? 25f : 8f, 0f, 0f);
        UpperBodyInsect(c, pelvis, torsoRot);
    }

    static void UpperBodyInsect(Ctx c, Vector3 pelvis, Quaternion torsoRot)
    {
        // The shared upper body draws the soldier; prone means crouched here, so aim from the crouch.
        var keep = c.pose;
        if (c.pose == InfantryPose.Prone) c.pose = InfantryPose.Aim;
        UpperBody(c, pelvis, torsoRot);
        c.pose = keep;
    }
}

using System.Collections.Generic;
using UnityEngine;

// One planetary-engineering project under way on a world.
public class TerraformJob
{
    public CelestialBody body;
    public TerraformProjectType type;
    public float elapsed, duration;
    public bool paused;
    public int metalPaid, energyPaid, waterPaid;   // exact refund if cancelled

    // Orbit-migration animation. An orbit-shift project walks the world from orbitStart to the
    // pre-clamped orbitTarget over its duration so you SEE it move. -1 means "not an orbit migration"
    // (or a pre-feature save), which falls back to the old instant jump at completion.
    public float orbitStart = -1f, orbitTarget = -1f;
    public bool IsOrbitShift => orbitTarget >= 0f;

    public TerraformProjectInfo Info => TerraformProjectDatabase.Get(type);
    public float Progress => duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
    public float Remaining => Mathf.Max(0f, duration - elapsed);
}

// Runs the terraforming PROJECTS — the one-off engineering feats that raise a world's habitability
// ceiling (see Terraforming.cs). Terraformer ships then grind habitability up toward that ceiling;
// that half lives in ColonyManager.TickTerraform.
//
// A project needs a friendly presence at the world (you can't melt a world's ice caps from across the
// galaxy), the required research, and a large lump of resources paid up front.
public class TerraformManager : MonoBehaviour
{
    public static TerraformManager Instance;

    readonly List<TerraformJob> jobs = new List<TerraformJob>();
    public IReadOnlyList<TerraformJob> Jobs => jobs;
    public event System.Action OnChanged;

    // Progressive morph throttle. Regenerating a surface is ~12k cells; doing it every frame would melt
    // the CPU, but ~once a second reads as motion, and it matches the cadence the habitability grind
    // (ColonyManager.TickTerraform) already regenerates at.
    const float MorphInterval = 1f;
    float morphTimer;

    public static void Create()
    {
        if (Instance != null) return;
        new GameObject("TerraformManager").AddComponent<TerraformManager>();
    }

    void Awake() { Instance = this; }

    public List<TerraformJob> JobsFor(CelestialBody b)
    {
        var l = new List<TerraformJob>();
        foreach (var j in jobs) if (j.body == b) l.Add(j);
        return l;
    }

    public bool IsRunning(CelestialBody b, TerraformProjectType t)
    {
        foreach (var j in jobs) if (j.body == b && j.type == t) return true;
        return false;
    }

    public bool CanStart(CelestialBody b, TerraformProjectType t, out string reason)
    {
        reason = null;
        var p = TerraformProjectDatabase.Get(t);
        if (p == null || b == null) { reason = "unknown project"; return false; }
        if (TerraformProjects.IsDone(b, t)) { reason = "already completed here"; return false; }
        if (IsRunning(b, t)) { reason = "already under way"; return false; }

        // You have to be there to do the work — EXCEPT in Dev Mode, which disables prerequisites like this
        // (just as it already waives the research and resource-cost gates below) so any project can be
        // triggered for testing without staging a ship at the world first.
        if (!GameMode.DevMode && b.owner != FactionManager.Player && !HasPlayerPresence(b))
        { reason = "send a ship to this world first"; return false; }

        if (!GameMode.DevMode && !string.IsNullOrEmpty(p.requiredTech) && !TechManager.IsResearched(p.requiredTech))
        {
            var tech = TechDatabase.Get(p.requiredTech);
            reason = $"research {(tech != null ? tech.name : p.requiredTech)} first";
            return false;
        }

        var s = SpeciesManager.Current;
        var issues = TerraformDiagnosis.Analyze(b, s);
        if (!TerraformDiagnosis.Has(issues, p.solves))
        { reason = $"this world doesn't have that problem ({TerraformDiagnosis.Describe(p.solves).ToLower()})"; return false; }
        if (p.applies != null && !p.applies(b, s))
        { reason = "not possible on this kind of world"; return false; }

        // The fault is real and this project addresses it — but would it actually ACHIEVE anything here?
        // Air projects on a world that cannot hold air, water projects on one that cannot hold water,
        // seeding on ground that cannot take it. Each refusal names the project that lifts the cap, so a
        // disabled button teaches the chain (shades → processors, core → shield, migration → air) rather
        // than just refusing. See TerraformFeasibility.
        //
        // NOT waived in Dev Mode, unlike the research and resource gates above: those are about what the
        // player has EARNED, and skipping them is the point of a sandbox. This one is about what the
        // world can physically do, and forcing it through would leave the project marked complete having
        // changed nothing — which is exactly the confusing state this check exists to prevent.
        string blocked = TerraformFeasibility.Warning(b, t);
        if (blocked != null) { reason = blocked; return false; }

        int m = TerraformProjects.MetalCost(p, b), e = TerraformProjects.EnergyCost(p, b), w = TerraformProjects.WaterCost(p, b);
        if (!GameMode.DevMode &&
            (PlayerEconomy.Get(ResourceType.Metal) < m || PlayerEconomy.Get(ResourceType.Energy) < e ||
             PlayerEconomy.Get(ResourceType.Water) < w))
        { reason = $"need {m} metal, {e} energy" + (w > 0 ? $", {w} water" : ""); return false; }

        return true;
    }

    // NOT named Start: MonoBehaviour reserves Start/Awake/Update/etc. as magic methods, and Unity
    // reflects over them at load — finding one with parameters logs
    // "Script error (TerraformManager): Start() can not take parameters." and the component is broken.
    public bool Begin(CelestialBody b, TerraformProjectType t)
    {
        CommandBus.NoteDirect("TerraformManager.Begin");   // co-op: player actions go through PlayerCommands
        if (!CanStart(b, t, out _)) return false;
        var p = TerraformProjectDatabase.Get(t);

        int m = TerraformProjects.MetalCost(p, b), e = TerraformProjects.EnergyCost(p, b), w = TerraformProjects.WaterCost(p, b);
        if (!GameMode.DevMode)
        {
            // 2026-12-14: drawn from this world's cities first (CityStock.DrawOrder).
            PlayerEconomy.Add(ResourceType.Metal, -m, b);
            PlayerEconomy.Add(ResourceType.Energy, -e, b);
            if (w > 0) PlayerEconomy.Add(ResourceType.Water, -w, b);
        }

        var job = new TerraformJob
        {
            body = b, type = t,
            duration = TerraformProjects.Duration(p, b),
            metalPaid = GameMode.DevMode ? 0 : m,
            energyPaid = GameMode.DevMode ? 0 : e,
            waterPaid = GameMode.DevMode ? 0 : w
        };
        InitOrbitMigration(job);
        jobs.Add(job);

        NotificationManager.Instance?.Push($"{p.name} begun on {b.name}", p.description, Fly(b), NotifKind.Info);
        OnChanged?.Invoke();
        if (GameMode.DevMode) CompleteDevProjects();   // Dev Mode: instant, like every other build
        return true;
    }

    public void SetPaused(TerraformJob j, bool paused)
    {
        if (j == null || j.paused == paused) return;
        j.paused = paused;
        OnChanged?.Invoke();
        if (!paused && GameMode.DevMode) CompleteDevProjects();
    }

    /// DEV MODE FINISHES TERRAFORMING PROJECTS AT ONCE (2026-10-11). A project is a timed build like a
    /// building or a hull — a cost, a duration and a completion — so Dev Mode, which already makes it
    /// free, now makes it immediate as well. Each goes through Complete, the same finalisation a project
    /// that ran its course gets: an orbit migration snaps to its pre-clamped target, a remodel converts
    /// the type, the world is re-scored and regenerated. Paused projects stay paused (unpausing one in
    /// Dev Mode completes it). What a terraformer SHIP does — grinding habitability toward the ceiling —
    /// is not a build and is untouched.
    public void CompleteDevProjects()
    {
        if (!GameMode.DevMode || jobs.Count == 0) return;
        bool changed = false;
        for (int i = jobs.Count - 1; i >= 0; i--)
        {
            if (i >= jobs.Count) continue;   // a completion may have dropped more than one job
            var j = jobs[i];
            if (j == null || j.paused) continue;
            j.elapsed = j.duration;
            jobs.RemoveAt(i);
            Complete(j);
            changed = true;
        }
        if (changed) OnChanged?.Invoke();
    }

    // Abandoning an unfinished project returns everything that was poured into it.
    /// Drop any job whose world is no longer in the galaxy.
    ///
    /// A job holds a CelestialBody reference, and a deleted world (GalaxyTrash) keeps a perfectly valid
    /// one — so the project goes on ticking, charging upkeep and, for an orbit migration, driving an
    /// OrbitController on a visual that was destroyed. Dropped rather than cancelled: a refund for a
    /// world that no longer exists is not a refund, it is free resources.
    public void DropJobsForMissingBodies()
    {
        var g = SystemContext.Galaxy;
        if (g == null) return;

        var live = new HashSet<CelestialBody>();
        foreach (var sys in g.systems)
            foreach (var b in sys.AllBodies()) live.Add(b);

        for (int i = jobs.Count - 1; i >= 0; i--)
            if (jobs[i] == null || jobs[i].body == null || !live.Contains(jobs[i].body))
                jobs.RemoveAt(i);
    }

    public void Cancel(TerraformJob j)
    {
        if (j == null || !jobs.Remove(j)) return;
        if (j.metalPaid > 0) PlayerEconomy.Add(ResourceType.Metal, j.metalPaid, j.body);
        if (j.energyPaid > 0) PlayerEconomy.Add(ResourceType.Energy, j.energyPaid, j.body);
        if (j.waterPaid > 0) PlayerEconomy.Add(ResourceType.Water, j.waterPaid, j.body);

        // Abandoning a remodel drops the transition: the world keeps its original type and the half-formed
        // new world melts back off the map on the next regen.
        if (j.type == TerraformProjectType.WorldRemodelling && j.body != null)
        {
            j.body.remodelToType = -1; j.body.remodelT = 0f;
            TerraformVisuals.Advance(j.body, SpeciesManager.Current, force: true);
        }

        OnChanged?.Invoke();
    }

    // The type a Planetary Remodelling turns a world INTO. Undirected today (the species' best-fit type);
    // the directed target chooser will store an explicit choice on the job in a later slice.
    static CelestialBodyType ResolveRemodelTarget(TerraformJob j)
    {
        var s = SpeciesManager.Current;
        if (s != null) return s.BestType();
        return j != null && j.body != null ? j.body.type : CelestialBodyType.RockyPlanet;
    }

    static readonly PerfSection PerfUpdate = PerfProbe.Section("TerraformManager.Update");   // PerfOverlay / Unity Profiler
    void Update()
    {
        using var perf = PerfUpdate.Measure();
        float dt = Time.deltaTime;
        if (dt <= 0f || jobs.Count == 0) return;

        bool changed = false;
        for (int i = jobs.Count - 1; i >= 0; i--)
        {
            var j = jobs[i];
            if (j.paused) continue;
            j.elapsed = GameMode.DevMode ? j.duration : j.elapsed + dt;
            if (j.elapsed < j.duration) continue;

            jobs.RemoveAt(i);
            Complete(j);
            changed = true;
        }

        // Animate any orbit-migration jobs smoothly every frame — cheap (orbit ring + habitability
        // rescore, no surface regen). This is what makes a migrating world visibly spiral in or out.
        //
        // Collision safety: the radius is re-clamped against the neighbours' CURRENT positions every
        // frame, not just against where they sat when the project began. So even two worlds migrating in
        // the same system at once can never overlap mid-animation — each simply stops at the other's band
        // edge rather than passing through it, and resumes when the other moves on. A lone migrator is
        // unaffected (its lerp already lies inside the allowed band).
        for (int i = 0; i < jobs.Count; i++)
        {
            var j = jobs[i];
            if (j == null || j.paused || !j.IsOrbitShift || j.body == null) continue;
            if (Mathf.Approximately(j.orbitStart, j.orbitTarget)) continue;   // no room to move: nothing to animate

            float r = Mathf.Lerp(j.orbitStart, j.orbitTarget, j.Progress);
            var sys = j.body.system != null ? j.body.system.bodies : null;
            if (sys != null && OrbitSafety.ClampRadius(sys, j.body, j.body.hostStar, r, out float rSafe)) r = rSafe;
            SetOrbitRadiusLive(j.body, r);
        }

        // Keep each directed-remodel transition current every frame so the generator can dither the world
        // from its old type toward the target as the project loads, and Compose can walk the climate to
        // match. Cheap (two field writes per remodel job); completion/cancel clear it.
        for (int i = 0; i < jobs.Count; i++)
        {
            var j = jobs[i];
            if (j == null || j.type != TerraformProjectType.WorldRemodelling || j.body == null) continue;
            j.body.remodelToType = (int)ResolveRemodelTarget(j);
            // Unconditional (not gated on !paused): j.Progress is already frozen while paused — elapsed
            // stops advancing — so this holds the transition during a pause in live play AND correctly
            // rebuilds remodelT (which is NonSerialized) from the resumed job after a load, including a
            // load of a remodel that was PAUSED when saved. The old !paused guard silently left a
            // paused-then-saved remodel rendering at 0% until it was unpaused.
            j.body.remodelT = j.Progress;
        }

        // Progressive morph: while projects load, walk each affected world's climate toward the sum of
        // what its projects will do — previewed by their loading bars via TerraformClimate/Compose — so
        // water fills WHILE a Water Convoy runs and the seas recede WHILE Hydrosphere Venting runs.
        // Throttled to MorphInterval across ALL jobs (not per job) to protect the frame budget.
        morphTimer += dt;
        if (morphTimer >= MorphInterval)
        {
            morphTimer = 0f;
            MorphActiveWorlds();
        }

        if (changed) OnChanged?.Invoke();
    }

    // Recompose + regenerate every distinct world that has an unpaused job, once per throttle tick. A
    // paused job contributes nothing to the preview (TerraformClimate.Accumulated skips it), so a world
    // whose only jobs are paused is left alone.
    void MorphActiveWorlds()
    {
        var s = SpeciesManager.Current;
        for (int i = 0; i < jobs.Count; i++)
        {
            var j = jobs[i];
            if (j == null || j.paused || j.body == null) continue;

            // Only the first unpaused job per body triggers the regen — the regen already reflects every
            // running job on that world through Compose, so a second pass would just repaint the same map.
            bool firstForBody = true;
            for (int k = 0; k < i; k++)
                if (jobs[k] != null && !jobs[k].paused && jobs[k].body == j.body) { firstForBody = false; break; }
            if (firstForBody) TerraformVisuals.Advance(j.body, s, force: true);
        }
    }

    void Complete(TerraformJob j)
    {
        var b = j.body;
        var p = j.Info;
        TerraformProjects.MarkDone(b, j.type);

        // Orbit migrations were animated over the project's duration (see Update). Finalize by snapping
        // to the pre-clamped target and re-asserting system spacing. A pre-feature job that never
        // animated (orbitTarget < 0) falls back to the old instant jump so old saves still complete.
        if (j.type == TerraformProjectType.OrbitShiftOut || j.type == TerraformProjectType.OrbitShiftIn)
        {
            float factor = j.type == TerraformProjectType.OrbitShiftOut ? 1.45f : 0.68f;
            MigrateTo(b, j.IsOrbitShift ? j.orbitTarget : b.orbitRadius * factor);
        }

        // Planetary Remodelling: the surface has been dithering toward the target type as the project ran
        // (see Update + PlanetTerrainGenerator). Finalize by clearing the transition (so the generator
        // stops dithering — the world simply IS the new type now) and actually converting the world's
        // TYPE. Its NEW natural baseline becomes the target type's climate, so the ongoing habitability
        // grind blends from there, not from the world's long-gone original, and it doesn't visibly revert
        // the instant the project finishes.
        if (j.type == TerraformProjectType.WorldRemodelling)
        {
            var target = ResolveRemodelTarget(j);
            b.remodelToType = -1; b.remodelT = 0f;
            b.naturalParams = TerraformVisuals.TypeClimate(target);
            Reshape(b, target);
        }

        // Some projects physically change the world, so the model has to change with them — otherwise
        // the diagnosis would keep reporting the same fault forever.
        ApplyPhysicalEffect(b, j.type);

        // Bake the finished project's climate into the world. The running-job preview was pulling the
        // world most of the way there already (delta × progress, progress ≈ 1 at the end); now the job
        // leaves the list and its FULL delta is counted as completed instead, so recomposing here makes
        // the hand-off seamless rather than a snap. (Reshape already regenerated for type changes; this
        // just re-asserts terrainParams from the completed-project set.)
        TerraformVisuals.Advance(b, SpeciesManager.Current, force: true);

        float ceiling = Colony.TerraformCeiling(b);
        SimpleAudio.Instance?.PlayNotify(NotifKind.Discovery);
        NotificationManager.Instance?.Push($"{p.name} complete on {b.name}",
            $"{TerraformDiagnosis.Describe(p.solves)} resolved. {b.name}'s habitability ceiling is now {ceiling:F0}% for {SpeciesManager.Current.name}" +
            (b.terraforming ? " — terraforming continues toward it." : " — send a terraformer to raise it."),
            Fly(b), NotifKind.Discovery);
        OnChanged?.Invoke();
    }

    // The world itself changes: melting the caps really does give it water, scrubbing the sky really
    // does clear the poison. Without this the fault would be "fixed" but still diagnosed.
    static void ApplyPhysicalEffect(CelestialBody b, TerraformProjectType t)
    {
        // AIR FIRST, for every project that moves it. This is the half that was missing: Core Ignition's
        // description has always promised "it raises the roof, and the atmosphere projects fill the room",
        // but nothing anywhere wrote b.atmospheres outside generation — so the roof went up, the room
        // stayed empty, and the standing caps (no field, close orbit) capped a number terraforming could
        // never move in the first place. Now they bite.
        ApplyAirChange(b, t);

        switch (t)
        {
            case TerraformProjectType.HaulWater:
                // 2026-12-08: the convoy carries REAL water from a source world (PlanetProfile.ConvoySource),
                // so moving water between worlds takes it from one and gives it to the other.
                {
                    string moved = PlanetProfile.ConvoyArrived(b);
                    if (!string.IsNullOrEmpty(moved)) Debug.Log($"[Terraform] Water Convoy to {b.name}: {moved}");
                }
                if (b.resources != null) b.resources.Add(ResourceType.Water, 220f);
                PlanetHealth.InvalidateWater(b);
                break;
            case TerraformProjectType.MeltIceCaps:
            case TerraformProjectType.TapAquifers:
            case TerraformProjectType.CometBombardment:
                if (b.resources != null) b.resources.Add(ResourceType.Water, 220f);
                break;

            // SPINNING A WORLD UP NOW STARTS ITS DYNAMO — which is not a bonus bolted on, it is the same
            // rule every other body follows (RotationRules). A magnetic field is a consequence of
            // rotation, so a project whose entire purpose is to change a world's rotation has to
            // re-derive it, or the project would visibly speed the world up and the Overview beside it
            // would go on reporting no magnetosphere.
            //
            // It also cuts the other way, and deliberately: SpinDown on a world that was only just over
            // the threshold costs it the field, halves its atmosphere ceiling, and the air above that
            // ceiling is lost. Slowing a planet's day down is a serious thing to do to it.
            case TerraformProjectType.SpinUp:
                b.spinSpeed = Mathf.Max(b.spinSpeed, RotationRules.MagneticFieldSpin + 4f);
                // A world that turns is no longer tidally locked: the night side gets its sun back, so the
                // Solar Index has to be re-read.
                bool wasLocked = b.tidallyLocked;
                b.tidallyLocked = false;
                RefreshSpin(b);
                ApplyRotationConsequences(b);
                // ...and the frozen far side and baked near side even out, so the ground itself is redrawn.
                // Not through RebuildAfterGeologyChange: that rescores habitability, which would throw away
                // the terraforming progress the colony has been building toward its ceiling.
                if (wasLocked)
                {
                    b.surface = PlanetTerrainGenerator.GenerateSurface(b);
                    SurfaceIndex.InvalidateStats(b);
                    OreGenerator.Populate(b);
                    if (b.visualObject != null) PlanetAppearance.Apply(b, b.visualObject);
                }
                break;
            case TerraformProjectType.SpinDown:
                b.spinSpeed = Mathf.Min(b.spinSpeed, 20f);
                RefreshSpin(b);
                ApplyRotationConsequences(b);
                break;
            case TerraformProjectType.AxialCorrection:
            case TerraformProjectType.CaptureMoon:
            case TerraformProjectType.RemoveMoon:
                b.inclination = Mathf.Clamp(b.inclination, -12f, 12f);
                RefreshOrbit(b);
                break;

            // The orbital migrations genuinely move the planet, which re-scores its habitability from
            // scratch — that is the entire point of spending this much on one world. They are also the
            // only thing in the game that moves an orbit at RUNTIME, so they're the one place a planet
            // could be walked straight into a neighbour: the move is clamped to the room its neighbours
            // leave (see MigrateTo).
            // OrbitShiftOut / OrbitShiftIn are handled in Complete (animated over the project's duration
            // and finalized there), so they intentionally do nothing here.

            // Stripping a world's oceans really does dry it out — and an ocean world without an ocean
            // is a rocky one. The recovered water is shipped home rather than thrown away.
            case TerraformProjectType.HydrosphereVenting:
                if (b.resources != null)
                {
                    float had = b.resources.Get(ResourceType.Water);
                    float recovered = had * 0.45f;
                    b.resources.Add(ResourceType.Water, -had * 0.9f);
                    PlayerEconomy.Add(ResourceType.Water, recovered, b);
                }
                if (b.type == CelestialBodyType.OceanPlanet) Reshape(b, CelestialBodyType.RockyPlanet);
                else RescoreType(b);
                break;

            case TerraformProjectType.CrustalSequestration:
                if (b.resources != null) b.resources.Add(ResourceType.Water, -b.resources.Get(ResourceType.Water) * 0.7f);
                if (b.type == CelestialBodyType.OceanPlanet) Reshape(b, CelestialBodyType.RockyPlanet);
                else RescoreType(b);
                break;

            // The first step for a world that didn't generate with one — see BiosphereRules. Meeting the
            // water/temperature band alone was never enough (CanStart already checked it was, here), this
            // is what actually switches the world on.
            case TerraformProjectType.MicrobialSeeding:
                b.biosphereActive = true;
                break;

            // ---- Magnetosphere: the ceiling doubles ----
            //
            // These two projects existed long before anything tracked a magnetic field, so their whole
            // description ("every atmosphere you build is eventually stripped away") was a promise
            // nothing enforced and nothing delivered. Now the flag is real: setting it removes the
            // NoFieldPenalty, which DOUBLES this world's maximum atmosphere. A mass-6 world capped at 3
            // becomes a mass-6 world capped at 6.
            //
            // It does not add air by itself — it raises the roof, and the atmosphere projects fill the
            // room. That ordering is the point: a shield on a world you have not thickened yet changes
            // nothing you can see today, and everything you can do tomorrow.
            case TerraformProjectType.CoreIgnition:
            case TerraformProjectType.MagneticShield:
                b.hasMagneticField = true;
                // Core Ignition restarts the world's core, which is also what drives plate tectonics. A
                // dead world that gets its dynamo back gets its geology back with it — and the tectonic
                // bonus lifts the ceiling a little further still.
                //
                // GATED ON `Possible` rather than on two hand-written type tests, so it cannot drift from
                // the rule generation uses — and, in particular, so it stops granting plates to a moon
                // too small to have them, which the old pair of tests let through.
                //
                // AND THE GROUND IS REBUILT, which it was not. Setting this flag gives the world plates,
                // and plates are what its continents are made of; the old code set it and called
                // RescoreType, so the world kept a baked surface with no plates in it while every live
                // sampler read the new flag. See RebuildAfterGeologyChange.
                if (t == TerraformProjectType.CoreIgnition && !b.hasTectonics
                    && TectonicsRules.Possible(b.type, b.mass))
                {
                    b.hasTectonics = true;
                    RebuildAfterGeologyChange(b);   // ...which ends in RescoreType
                }
                else RescoreType(b);
                break;

            // WorldRemodelling is handled in Complete (dithered over the project's duration and finalized
            // there — see the remodel block), so it intentionally does nothing here.
        }
    }

    // Move a world's ATMOSPHERE, for the projects whose job that is. The amount is a fraction of what
    // this world can sustainably hold (TerraformFeasibility.AirGainFraction), so one project reads the
    // same on a thin world as on a heavy one.
    //
    // The clamp is where the whole atmosphere model finally closes: air can never be pushed past
    // SustainableCeiling, which folds in mass, the magnetic field, tectonic outgassing, the inner-orbit
    // stellar-wind cut and the heat the world is currently at. Every one of those is something a
    // different project lifts — which is what turns a list of independent projects into an order you
    // have to work out (cool it, restart its core, move it out, THEN build the air).
    static void ApplyAirChange(CelestialBody b, TerraformProjectType t)
    {
        if (b == null || !TerraformFeasibility.ChangesAir(t)) return;
        // Neither has an atmosphere in the sense these projects mean: an asteroid holds nothing at all,
        // and a gas giant IS its atmosphere — there is no surface envelope to thicken or bleed.
        if (b.type == CelestialBodyType.Asteroid || b.type == CelestialBodyType.GasGiant) return;

        float frac = TerraformFeasibility.AirGainFraction(t);
        float cap = AtmosphereRules.SustainableCeiling(b);
        float target = b.atmospheres + cap * frac;

        // Never past the cap when adding. The Max against what the world already HAS matters for the
        // world that is over its own sustainable cap — one that has since heated up, or drifted inward —
        // where a bare Min would have an air-BUILDING project quietly strip air instead. A project that
        // cannot help must do nothing, not harm; CanStart has already refused it in that state anyway.
        if (frac > 0f) target = Mathf.Min(target, Mathf.Max(cap, b.atmospheres));

        float before = b.atmospheres;
        b.atmospheres = AtmosphereRules.Quantize(Mathf.Max(0f, target));
        if (Mathf.Approximately(before, b.atmospheres)) return;

        // Thin air cannot hold surface water or life. Bleeding a world below the 0.6 floor really does
        // cost it its oceans and whatever was living in them — the same rule generation applies, reused
        // rather than restated so the two can never disagree about where the line is.
        AtmosphereRules.ApplyWaterLoss(b);

        // Air is a greenhouse term (PlanetTemperature reads atmosphereThickness), so changing it changes
        // the world's temperature, and temperature is half of what habitability is scored on.
        RescoreType(b);
    }

    // Physically convert a world to another type and re-score everything that depends on it. Also
    // regenerates the surface so the map matches the new world, and refreshes its 3D appearance.
    static void Reshape(CelestialBody b, CelestialBodyType to)
    {
        if (b == null || b.type == to) { RescoreType(b); return; }
        var was = b.type;
        b.type = to;
        // ATMOSPHERE IS NO LONGER RECOMPUTED HERE, and that is the point.
        //
        // It used to be derived from Type + Size, so remodelling a world implicitly rewrote its air. Air
        // now comes from MASS, a magnetic field and tectonic outgassing — none of which a remodelling
        // project changes. Reshaping a barren rock into a Rocky planet rearranges its surface; it does
        // not conjure four atmospheres out of nothing. Getting air onto a thin world is what the
        // atmosphere projects are FOR, and having Reshape silently hand it over would make them
        // pointless. Tectonics is re-rolled below and legitimately shifts the ceiling, which is the one
        // channel by which a remodel can still move a world's air at all.
        //
        // ---- TECTONICS: CHANGED ONLY WHEN THE NEW TYPE FORCES IT ----
        //
        // This used to be an unconditional `Roll()` under the new type, on the reasoning that a flag the
        // old type earned should not carry over. That reasoning was sound when `hasTectonics` was a
        // modifier on a noise field. It is not sound now, because the flag stopped being a modifier and
        // became the SEED OF THE SURFACE: TectonicsMap builds a world's plate layout from it, and
        // PlanetTerrainGenerator derives continents, mountains and rift basins from that layout at
        // sample time (SampleNormalized reads TectonicsMap.Active live).
        //
        // So an unconditional re-roll rearranged the planet. Remodelling between two terrestrial types
        // flips the flag about a third of the time, and on every one of those the world's landmasses,
        // coastlines and Geothermal Index were replaced wholesale — under the player's standing
        // buildings, which are stored by grid coordinate and do not move. A structure sited off the red
        // could silently end up on it, which quietly breaks the one promise the earthquake system makes.
        // The comment three lines below, promising "same continents, new climate", was describing a
        // guarantee the code had stopped providing.
        //
        // The original concern survives intact, because it was only ever about IMPOSSIBILITY: a world
        // turned into a gas giant or an asteroid has no business keeping its plates, and one turned OUT
        // of those types has never had a real roll and deserves one. Both are handled; the case in
        // between — rock to volcanic, ice to ocean — keeps what it had, which is what "the same world,
        // remodelled" has to mean.
        bool couldBefore = TectonicsRules.Possible(was, b.mass);
        bool canNow = TectonicsRules.Possible(to, b.mass);
        if (!canNow) b.hasTectonics = false;
        else if (!couldBefore) b.hasTectonics = TectonicsRules.Roll(to, b.mass);

        // The surface is derived from the body type, so it has to be rebuilt — deterministically, from
        // the same terrain seed AND the same plates, so the world keeps its identity: same continents,
        // new climate. (When the type change does force the plates to change, the continents genuinely
        // do go with them — becoming a gas giant is not a reskin.)
        RebuildAfterGeologyChange(b);
    }

    // ============================================================================================
    // THE WORLD'S GEOLOGY JUST CHANGED — rebuild everything derived from the ground
    //
    // Shared by Reshape and by Core Ignition, because they are the same event wearing two names. The
    // thing that makes them the same is `hasTectonics`: TectonicsMap builds a world's plate layout from
    // it, and PlanetTerrainGenerator derives that world's continents, mountains and rift basins from the
    // layout AT SAMPLE TIME — SampleNormalized reads TectonicsMap.Active live, on every call.
    //
    // So flipping that flag without coming through here leaves the BAKED grid — the thing drawn as
    // terrain and built on — describing a world that no longer exists, while every live sampler
    // describes the new one. The map would show a plate-less world with fault lines drawn on top of it
    // by the survey overlay, and the earthquake system would damage buildings standing on ground the
    // terrain does not show as active. Core Ignition did exactly that: it set the flag and called
    // RescoreType, which re-scores habitability and touches nothing about the ground.
    //
    // Ore is repopulated because GenerateSurface builds fresh TerrainTiles and ore lives on them — skip
    // it and the world comes back stripped of every deposit rather than merely rearranged.
    static void RebuildAfterGeologyChange(CelestialBody b)
    {
        if (b == null) return;

        b.surface = PlanetTerrainGenerator.GenerateSurface(b);
        // The survey indexes are derived from the terrain field and their per-world distributions are
        // cached; this also drops the geothermal field's plume intensity and plate motion. Both now
        // describe the planet this used to be — drop them or the overlays lie.
        SurfaceIndex.InvalidateStats(b);
        OreGenerator.Populate(b);

        RescoreType(b);

        if (b.visualObject != null) PlanetAppearance.Apply(b, b.visualObject);
    }

    // Re-score habitability/terraformability after the world itself has changed.
    static void RescoreType(CelestialBody b)
    {
        var star = b != null ? b.hostStar : null;
        var s = SpeciesManager.Current;
        if (b == null || star == null || s == null) return;
        if (!b.habitabilityLocked)
        {
            b.habitability = Habitability.Rate(star, s, b);
            b.isHabitable = Habitability.IsHabitable(star, s, b.type, b.distanceFromStar);
        }
        b.terraformability = Habitability.Terraformability(star, s, b);
    }

    // Walk a planet to a new orbit, but never through one of its neighbours. If the neighbours leave no
    // room at all the planet stays put — the project still counts as done (it raised the ceiling), it
    // just couldn't move as far as it wanted. Better a short migration than two worlds sharing an orbit.
    // Work out where an orbit-shift project will end up, ONCE, when it begins — the desired 45% out / 32%
    // in, clamped into the room the neighbours actually leave (OrbitSafety). Storing start+target on the
    // job lets Update animate a straight, collision-free walk between them, and lets a mid-migration save
    // resume exactly. If there's no room at all, target == the current radius and the world simply doesn't
    // move (the project still completes and still raised the ceiling — same as the old MigrateTo).
    static void InitOrbitMigration(TerraformJob j)
    {
        if (j == null) return;
        if (j.type != TerraformProjectType.OrbitShiftOut && j.type != TerraformProjectType.OrbitShiftIn) return;
        var b = j.body;
        if (b == null) return;

        float desired = j.type == TerraformProjectType.OrbitShiftOut ? b.orbitRadius * 1.45f : b.orbitRadius * 0.68f;
        float target = b.orbitRadius;
        var sys = b.system != null ? b.system.bodies : null;
        if (sys != null) OrbitSafety.ClampRadius(sys, b, b.hostStar, desired, out target);

        j.orbitStart = b.orbitRadius;
        j.orbitTarget = target;
    }

    // Move a world to a radius RIGHT NOW without re-clamping or re-asserting the whole system — the
    // per-frame step of an animated migration, whose endpoints were already made safe. Keeps moons on the
    // planet's solar distance and refreshes the orbit ring + habitability (RescoreOrbit).
    static void SetOrbitRadiusLive(CelestialBody b, float r)
    {
        if (b == null) return;
        float was = b.distanceFromStar;
        b.orbitRadius = r;
        b.distanceFromStar = r;
        if (b.parentBody == null) InsolationRules.ApplyOrbitalHeat(b, b.hostStar, was);
        if (b.moons != null)
            foreach (var m in b.moons) if (m != null) m.distanceFromStar = r;
        // Not settled: the heat and rating follow every frame, but the ground is only redrawn once the
        // world arrives (MigrateTo) — regenerating a surface sixty times a second would stall the game.
        RescoreOrbit(b, settled: false);
    }

    static void MigrateTo(CelestialBody b, float desiredRadius)
    {
        var sys = b.system;
        var siblings = sys != null ? sys.bodies : null;

        float final = desiredRadius;
        if (siblings != null &&
            !OrbitSafety.ClampRadius(siblings, b, b.hostStar, desiredRadius, out final))
        {
            NotificationManager.Instance?.Push($"{b.name} could not be moved",
                "Its neighbours leave no room to migrate into. The engineering still paid off — the " +
                "world's habitability ceiling rose — but its orbit stays where it is.", null, NotifKind.Info);
            RescoreOrbit(b);
            return;
        }

        float was = b.distanceFromStar;
        b.orbitRadius = final;
        b.distanceFromStar = final;
        if (b.parentBody == null) InsolationRules.ApplyOrbitalHeat(b, b.hostStar, was);
        if (b.moons != null)
            foreach (var m in b.moons) if (m != null) m.distanceFromStar = final;

        RescoreOrbit(b);

        // Re-assert the whole system afterwards: moving one body can only ever have made it tighter.
        if (siblings != null)
        {
            OrbitSafety.EnforceSystem(siblings, b.hostStar);
            RingRules.Fit(siblings, b.hostStar);   // a ring may not reach a world that moved closer (2026-12-17)
            RockField.MarkDirty();
        }
    }

    static void RefreshSpin(CelestialBody b)
    {
        var oc = b.visualObject != null ? b.visualObject.GetComponent<OrbitController>() : null;
        oc?.SetSpin(b.spinSpeed);
        oc?.SetSpinDirection(b.rotationDirection);
    }

    /// Re-derive everything that hangs off a world's rotation, after something has changed it.
    ///
    /// One place, because there are two callers (SpinUp and SpinDown) and the consequences have to be
    /// identical in both directions. The Magnetospheric Shield project sets `hasMagneticField` directly
    /// and is deliberately NOT routed through here: an artificial shield is exactly the case where a
    /// world HAS a field without turning fast enough to earn one, and re-deriving would switch it off
    /// again the moment it was installed.
    static void ApplyRotationConsequences(CelestialBody b)
    {
        if (b == null) return;
        // A world that already carries a project-granted field keeps it — nothing about slowing down
        // dismantles a shield somebody built.
        if (b.terraformProjects != null &&
            (b.terraformProjects.Contains((int)TerraformProjectType.MagneticShield) ||
             b.terraformProjects.Contains((int)TerraformProjectType.CoreIgnition))) return;

        bool field = RotationRules.GeneratesField(b);
        if (field == b.hasMagneticField) return;

        b.hasMagneticField = field;
        // Losing the field halves the ceiling (AtmosphereRules), so the air above the new ceiling goes
        // with it — the same consequence the Dev sandbox's magnetic-field button applies.
        if (!field) b.atmospheres = Mathf.Min(b.atmospheres, AtmosphereRules.Ceiling(b));
    }

    static void RefreshOrbit(CelestialBody b)
    {
        var oc = b.visualObject != null ? b.visualObject.GetComponent<OrbitController>() : null;
        if (oc != null) { oc.SetInclination(b.inclination); oc.ForceRingRedraw(); }
    }

    // Moving a world changes how much starlight it gets, so its natural habitability and its
    // terraformability both have to be recomputed for the current species.
    static void RescoreOrbit(CelestialBody b, bool settled = true)
    {
        var oc = b.visualObject != null ? b.visualObject.GetComponent<OrbitController>() : null;
        // SetRadius already redraws the ring; the extra ForceRingRedraw drew it twice, every frame of a
        // migration (2026-12-10).
        if (oc != null) oc.SetRadius(b.orbitRadius);

        var star = b.hostStar;
        var s = SpeciesManager.Current;
        if (star == null || s == null) return;
        // The new orbit's starlight, then the ground redrawn for it — a world moved inward really does
        // thaw, and one moved out really does freeze. Before this the rating below read the old climate.
        // (The starlight itself is shifted by the callers that move the world — they know where it was.)
        if (b.parentBody == null && settled)
        {
            b.surface = PlanetTerrainGenerator.GenerateSurface(b);
            SurfaceIndex.InvalidateStats(b);
            OreGenerator.Populate(b);
            if (b.visualObject != null) PlanetAppearance.Apply(b, b.visualObject);
        }
        if (!b.habitabilityLocked)
        {
            b.habitability = Habitability.Rate(star, s, b);
            b.isHabitable = Habitability.IsHabitable(star, s, b.type, b.distanceFromStar);
        }
        b.terraformability = Habitability.Terraformability(star, s, b);
    }

    static bool HasPlayerPresence(CelestialBody b)
    {
        if (b == null || b.units == null) return false;
        foreach (var u in b.units) if (u.owner == FactionManager.Player) return true;
        return false;
    }

    System.Action Fly(CelestialBody b) => () =>
    {
        if (b != null && b.visualObject != null)
            CameraController.Instance?.FocusAndZoom(b.visualObject.transform, b.surfaceSize, true);
        PlanetUI.Instance?.Show(b);
    };

    // ---- Save / load ----
    public List<TerraformJobDTO> Export()
    {
        var l = new List<TerraformJobDTO>();
        foreach (var j in jobs)
            l.Add(new TerraformJobDTO
            {
                bodyId = j.body != null ? j.body.id : -1, type = (int)j.type,
                elapsed = j.elapsed, duration = j.duration, paused = j.paused,
                metalPaid = j.metalPaid, energyPaid = j.energyPaid, waterPaid = j.waterPaid,
                orbitStart = j.orbitStart, orbitTarget = j.orbitTarget
            });
        return l;
    }

    public void Import(List<TerraformJobDTO> dtos, Dictionary<int, CelestialBody> byId)
    {
        jobs.Clear();
        if (dtos != null)
            foreach (var d in dtos)
            {
                if (byId == null || !byId.TryGetValue(d.bodyId, out var b) || b == null) continue;
                jobs.Add(new TerraformJob
                {
                    body = b, type = (TerraformProjectType)d.type,
                    elapsed = d.elapsed, duration = d.duration, paused = d.paused,
                    metalPaid = d.metalPaid, energyPaid = d.energyPaid, waterPaid = d.waterPaid,
                    orbitStart = d.orbitStart, orbitTarget = d.orbitTarget
                });
            }
        OnChanged?.Invoke();
    }
}

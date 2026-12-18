using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// TECH HOOKS (2026-12-10, tech tree v2 phases A3 + B5: "make sure the techs actually affect things")
//
// The in-place ship upgrades, read PER OWNER: the player's from TechManager (TechContent.Has, twins count),
// a rival's from FactionResearch (ShipComponents.OwnerHas). Rivals never get the player's upgrades, and get
// their own. Ownerless hulls (derelicts, ancient platforms) get none.
//
//   Kinetic    EN_KINETIC2 Hardened Penetrators x1.15, EN_KINETIC3 Depleted-Core Rounds x1.15
//   Energy     PH_LASER2 Focused Lasers x1.15, PH_LASER3 X-Ray Lasers x1.15, HID_LUMEN Lumen Hulls x1.10
//   Explosive  EN_WARHEAD2 Shaped Warheads x1.15, W5 Antimatter Warheads x1.20
//   Plating    EN_ARMOR_HARD1 / EN_ARMOR_HARD2 Hardened Plating +10% armour each (additive: +20% with both)
//   Reactor    PH_PWR_CONTAIN Containment Fields +10% reactor output
//   Repair     W6 Adaptive Damage Control: +2%/day field repair (ShipRepair)
//   PD         PH_PD Tracking Point Defense (carries W4 Point-Defence Grids): a ship with point defence takes
//              1/1.25 of the damage strike craft (fighters, bombers) deal it — "+25% PD vs squadrons"
// (These mirror the families of ShipComponents.UpgradeTechs, which only decide the drawn tier.)
//
// CIV BLOCK TECHS on CATALOGUE ships (2026-12-10, tech tree v2 A4). A species' block techs (TechContentSpecies)
// give a DESIGN their block; a catalogue ship — every rival fleet — can't carry blocks, so it gets a small
// stand-in instead, +5% per tech, only in combat (HitMult / ArmourMult) and only for the owner's OWN species:
//   Kinetic    TR_COILGUN            Energy    CR_ICELASER, PY_RESONANCE     Explosive  SY_SEEDPOD
//   Plating    TR_MODULAR, AQ_HYDRAULICS, PY_SLAG, PY_CARAPACE, SY_BARK
// Designs never get it (they have the block itself), so nothing counts twice.
//
// WHERE THEY APPLY. A DESIGNED ship's stats are a snapshot from the day it was laid down (UnitManager's
// refit comment): ShipDesignStats.Of(d, owner) bakes weapons, plating, reactors in, and Outdated() offers a
// refit when research improves them. A CATALOGUE ship has no snapshot, so its upgrades apply live in combat:
// CombatManager.ResolveHit x HitMult (weapons, PD vs strike craft) and x ArmourMult (plating).
//
// PROPULSION / FTL BUFFS (2026-12-18, docs/tech-tree-v2.md §2.9): small stacking research buffs, per owner —
// every tech with Tech.HasMobility is summed (additively, like Hardened Plating) for the owner who has it:
//   sublight  Tech.sublightSpeed  -> SublightMult   -> Unit.TravelSpeed (every sublight travel time)
//   lanes     Tech.laneSpeed      -> LaneSpeedMult  -> FtlRules.LaneSpeed
//   warp      Tech.warpSpeed      -> WarpSpeedMult  -> FtlRules.WarpSpeed
//   fling     Tech.flingSpeed     -> FlingSpeedMult -> FtlTravel.FlingSpeed
//   charge    Tech.ftlChargeCut (Jump and Warp, the methods that charge) -> ChargeCut -> FtlRules.ChargeDays
// Jump has no transit (charge only), Hyperlane and Fling no charge (transit only), Warp both, Wormhole neither.
// These ride ON TOP of the FTL II..V tiers (FtlRules.ChargeMult / SpeedMult); base speeds are unchanged.
//
// Cached per owner and re-read only when research changes (Version: TechManager.Recompute and every
// FactionResearch change call MarkDirty), so the per-hit reads are a dictionary lookup and a few floats.
// Main thread only.
// ============================================================================================
public static class TechHooks
{
    public const float WeaponStep = 0.15f, LumenStep = 0.10f, AntimatterStep = 0.20f;
    public const float PlatingStep = 0.10f, ReactorStep = 0.10f;
    /// Damage a point-defence-carrying ship takes from strike craft, once PH_PD is researched (1 / 1.25).
    public const float PdVsCraftTaken = 0.8f;
    /// Sensor / targeting reach against a cloaked hull: x(1 - StealthCut x stealth), stealth clamped 0..1.
    public const float StealthCut = 0.5f;
    /// Catalogue-ship stand-in per researched civ block tech of the owner's own species (see the header).
    public const float CivStep = 0.05f;
    static readonly string[] CivKinetic = { "TR_COILGUN" };
    static readonly string[] CivEnergy = { "CR_ICELASER", "PY_RESONANCE" };
    static readonly string[] CivExplosive = { "SY_SEEDPOD" };
    static readonly string[] CivPlating = { "TR_MODULAR", "AQ_HYDRAULICS", "PY_SLAG", "PY_CARAPACE", "SY_BARK" };

    struct Ups
    {
        public int ver;
        public float kinetic, energy, explosive, plating, reactor;
        public bool fieldRepair, pdVsCraft;
        // Catalogue ships only (civ block techs): HitMult / ArmourMult, never the design stats.
        public float civKinetic, civEnergy, civExplosive, civPlating;
        // Propulsion / FTL research (§2.9). Speeds are multipliers (1 = none); cuts are fractions off (0 = none).
        public float sublight, lane, warp, fling, chargeCut;
    }

    static int version;
    static Ups player = new Ups { ver = -1 };
    static readonly Dictionary<int, Ups> rivals = new Dictionary<int, Ups>();
    static readonly Ups Neutral = new Ups { ver = -1, kinetic = 1f, energy = 1f, explosive = 1f, plating = 1f, reactor = 1f,
        civKinetic = 1f, civEnergy = 1f, civExplosive = 1f, civPlating = 1f,
        sublight = 1f, lane = 1f, warp = 1f, fling = 1f };
    /// Research cuts to charge time sum to at most this (the old TechEffects.FtlChargeCut cap).
    public const float MaxChargeCut = 0.75f;
    static List<Tech> mobilityTechs;

    /// Research changed somewhere (the player's or a rival's): every owner's upgrades are re-read on next use.
    public static void MarkDirty() { version++; }
    /// 2026-12-14 synergy: the research version, so ShipSynergy can re-read a catalogue ship's race strength when
    /// research changes (its stand-in cache keys on it).
    public static int Version => version;

    static bool Has(bool isPlayer, Faction f, string id)
        => isPlayer ? TechContent.Has(id) : ShipComponents.OwnerHas(f, id);

    static Ups Compute(bool isPlayer, Faction f)
    {
        var u = new Ups { ver = version };
        u.kinetic = (Has(isPlayer, f, "EN_KINETIC2") ? 1f + WeaponStep : 1f) * (Has(isPlayer, f, "EN_KINETIC3") ? 1f + WeaponStep : 1f);
        u.energy = (Has(isPlayer, f, "PH_LASER2") ? 1f + WeaponStep : 1f) * (Has(isPlayer, f, "PH_LASER3") ? 1f + WeaponStep : 1f)
                 * (Has(isPlayer, f, "HID_LUMEN") ? 1f + LumenStep : 1f);
        u.explosive = (Has(isPlayer, f, "EN_WARHEAD2") ? 1f + WeaponStep : 1f) * (Has(isPlayer, f, "W5") ? 1f + AntimatterStep : 1f);
        u.plating = 1f + (Has(isPlayer, f, "EN_ARMOR_HARD1") ? PlatingStep : 0f) + (Has(isPlayer, f, "EN_ARMOR_HARD2") ? PlatingStep : 0f);
        u.reactor = Has(isPlayer, f, "PH_PWR_CONTAIN") ? 1f + ReactorStep : 1f;
        u.fieldRepair = Has(isPlayer, f, "W6");
        u.pdVsCraft = Has(isPlayer, f, "PH_PD");
        int sp = ShipComponents.SpeciesIndexOf(isPlayer ? null : f);
        u.civKinetic = 1f + CivStep * CivCount(isPlayer, f, sp, CivKinetic);
        u.civEnergy = 1f + CivStep * CivCount(isPlayer, f, sp, CivEnergy);
        u.civExplosive = 1f + CivStep * CivCount(isPlayer, f, sp, CivExplosive);
        u.civPlating = 1f + CivStep * CivCount(isPlayer, f, sp, CivPlating);
        // Propulsion / FTL research (§2.9): summed over the techs that carry any of it.
        if (mobilityTechs == null)
        {
            mobilityTechs = new List<Tech>();
            foreach (var t in TechDatabase.All) if (t.HasMobility && !t.deprecated) mobilityTechs.Add(t);
        }
        float sub = 0f, lane = 0f, warp = 0f, fling = 0f, cut = 0f;
        foreach (var t in mobilityTechs)
        {
            if (!Has(isPlayer, f, t.id)) continue;
            sub += t.sublightSpeed; lane += t.laneSpeed; warp += t.warpSpeed; fling += t.flingSpeed;
            cut += t.ftlChargeCut;
        }
        u.sublight = 1f + Mathf.Max(0f, sub);
        u.lane = 1f + Mathf.Max(0f, lane);
        u.warp = 1f + Mathf.Max(0f, warp);
        u.fling = 1f + Mathf.Max(0f, fling);
        u.chargeCut = Mathf.Clamp(cut, 0f, MaxChargeCut);
        return u;
    }

    /// Researched civ techs among `ids` that belong to species `sp` (a Dev Mode player holding another race's
    /// techs gets nothing from them here).
    static int CivCount(bool isPlayer, Faction f, int sp, string[] ids)
    {
        if (sp < 0) return 0;
        int n = 0;
        foreach (var id in ids)
        {
            var t = TechDatabase.Get(id);
            if (t != null && t.species == sp && Has(isPlayer, f, id)) n++;
        }
        return n;
    }

    static float CivByKind(Ups u, DamageKind k)
        => k == DamageKind.Energy ? u.civEnergy : k == DamageKind.Explosive ? u.civExplosive : u.civKinetic;

    /// nullIsPlayer: the designer's convention (a design with no owner is the player's). Combat passes false,
    /// so an ownerless hull gets nobody's research.
    static Ups For(Faction f, bool nullIsPlayer)
    {
        bool isPlayer = f == null ? nullIsPlayer : f.relation == FactionRelation.Player;
        if (isPlayer)
        {
            if (player.ver != version) player = Compute(true, f);
            return player;
        }
        if (f == null) return Neutral;
        if (!rivals.TryGetValue(f.id, out var u) || u.ver != version) { u = Compute(false, f); rivals[f.id] = u; }
        return u;
    }

    static float ByFamily(Ups u, WeaponFamily fam)
    {
        switch (fam)
        {
            case WeaponFamily.Kinetic: return u.kinetic;
            case WeaponFamily.Energy: return u.energy;
            case WeaponFamily.Explosive: return u.explosive;
            default: return 1f;
        }
    }

    static float ByKind(Ups u, DamageKind k)
        => k == DamageKind.Energy ? u.energy : k == DamageKind.Explosive ? u.explosive : u.kinetic;

    // ---- design stats (ShipDesignStats.Of; owner null = the player) ----
    public static float WeaponMult(Faction owner, WeaponFamily fam) => ByFamily(For(owner, true), fam);
    public static float PlatingMult(Faction owner) => For(owner, true).plating;
    public static float ReactorMult(Faction owner) => For(owner, true).reactor;

    // ---- propulsion / FTL research, per owner (§2.9; null owner = nobody's research) ----
    /// x sublight travel speed (Unit.TravelSpeed).
    public static float SublightMult(Faction owner) => For(owner, false).sublight;
    /// x hyperlane transit speed (FtlRules.LaneSpeed).
    public static float LaneSpeedMult(Faction owner) => For(owner, false).lane;
    /// x warp transit speed (FtlRules.WarpSpeed).
    public static float WarpSpeedMult(Faction owner) => For(owner, false).warp;
    /// x fling throw speed (FtlTravel.FlingSpeed).
    public static float FlingSpeedMult(Faction owner) => For(owner, false).fling;
    /// Fraction off this method's charge time (FtlRules.ChargeDays). Only Jump and Warp charge; else 0.
    public static float ChargeCut(Faction owner, FtlMethod m)
    {
        return m == FtlMethod.Jump || m == FtlMethod.Warp ? For(owner, false).chargeCut : 0f;
    }

    // ---- live, per ship ----
    /// W6 Adaptive Damage Control, for this ship's owner (ShipRepair.RatePerDay).
    public static bool FieldRepair(Unit u) => u != null && For(u.owner, false).fieldRepair;

    /// x on a hit's raw damage (CombatManager.ResolveHit): a catalogue shooter's weapon upgrades (a designed
    /// one has them in its snapshot), and the target's point defence against strike craft (PH_PD).
    public static float HitMult(Unit shooter, Unit target, WeaponInfo w)
    {
        float m = 1f;
        if (shooter != null && w != null && !shooter.FromDesign)
        {
            var su = For(shooter.owner, false);
            var kind = CombatManager.KindOf(w.cls);
            m *= ByKind(su, kind) * CivByKind(su, kind);   // + the owner's civ weapon techs (catalogue stand-in)
        }
        if (shooter != null && target != null && IsStrikeCraft(shooter.type)
            && For(target.owner, false).pdVsCraft && CarriesPd(target))
            m *= PdVsCraftTaken;
        return m;
    }

    /// x on a catalogue target's armour (Hardened Plating, and its owner's civ plating techs; a designed hull has
    /// the first in its snapshot and its civ plates as blocks).
    public static float ArmourMult(Unit target)
    {
        if (target == null || target.FromDesign) return 1f;
        var u = For(target.owner, false);
        return u.plating * u.civPlating;
    }

    /// x on the reach at which a hostile can pick this ship out (CombatManager.PickTarget, SquadronAI): a
    /// design carrying a Phase Cloak (HID_STEALTH) is only acquired at half range. 1 for everything else.
    public static float DetectMult(Unit target)
    {
        if (target == null || !target.FromDesign) return 1f;
        var st = target.BuiltStats;
        if (st == null || st.stealth <= 0f) return 1f;
        return 1f - StealthCut * Mathf.Clamp01(st.stealth);
    }

    public static bool IsStrikeCraft(UnitType t)
        => t == UnitType.Fighter || t == UnitType.FighterII || t == UnitType.FighterIII || t == UnitType.Bomber;

    static bool[] typeHasPd;

    /// Does this ship carry point defence? A design: its screening PD value; a catalogue class: its loadout
    /// (cached once per class — LoadoutFor builds a fresh array each call).
    public static bool CarriesPd(Unit u)
    {
        if (u == null) return false;
        if (u.FromDesign)
        {
            var st = u.BuiltStats;
            return st != null && st.pdTracking + st.pdFlak + st.pdPdc > 0f;
        }
        if (typeHasPd == null)
        {
            var types = (UnitType[])System.Enum.GetValues(typeof(UnitType));
            int max = 0;
            foreach (var t in types) max = Mathf.Max(max, (int)t);
            typeHasPd = new bool[max + 1];
            foreach (var t in types)
            {
                var lo = Weaponry.LoadoutFor(t);
                if (lo == null) continue;
                foreach (var w in lo) if (w != null && w.cls == WeaponClass.PointDefence) { typeHasPd[(int)t] = true; break; }
            }
        }
        int i = (int)u.type;
        return i >= 0 && i < typeHasPd.Length && typeHasPd[i];
    }

    /// A new game: forget every owner (faction ids are reused).
    public static void Reset() { rivals.Clear(); MarkDirty(); ShipSynergy.ResetCaches(); }   // 2026-12-14 synergy: + the stand-in caches
}

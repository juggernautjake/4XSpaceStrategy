using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// DIPLOMACY MANAGER (2026-12-20, Jacob's request)
//
// Holds every active deal between the player and a rival, applies their per-year effects, expires them
// when their term runs out, and answers the vision-sharing questions the fog of war asks. Modelled on
// TradeRoutes (static manager, OnChanged/Version, Reset/Tick/Export/Import, saved in CoreSystemsDTO).
//
// Effects, all cheap and measured off live data:
//   ResourceFlow  — moves `amountPerYear` of one resource to/from the player's ledger each tick.
//   SensorShare   — the player gains the partner's vision (see IsVisionPartner, read by Visibility).
//   ResearchPact  — the player gains research points over time while it holds.
//   Alliance      — sets the partner to Ally (non-aggression) and shares vision; reverts on end.
// ============================================================================================
public static class DiplomacyManager
{
    // ---- tunables ------------------------------------------------------------------------------
    public const int MaxDurationYears = 30;
    public const float ResearchPactPointsPerYear = 60f;   // added to the player's research while a pact holds

    static readonly List<DiplomaticDeal> deals = new List<DiplomaticDeal>();
    static int nextId = 1;
    static float researchAccrual;      // fractional research points waiting to be banked
    static bool anyVisionShared;       // fast-path flag so the fog hot path pays nothing when no deals share vision

    public static IReadOnlyList<DiplomaticDeal> All => deals;
    public static event System.Action OnChanged;
    public static int Version { get; private set; }

    // ---- lifecycle -----------------------------------------------------------------------------
    public static void Reset()
    {
        // Undo any alliance relation changes this session made before throwing the deals away, so a new
        // game does not inherit the last game's alliances (FactionManager's roster is a session static).
        foreach (var d in deals) if (d.kind == DealKind.Alliance) RevertAlliance(d);
        deals.Clear();
        nextId = 1;
        researchAccrual = 0f;
        Recache();
        Changed();
    }

    // ---- who can deal --------------------------------------------------------------------------
    /// A rival that is actually in this game (has an AI profile) and is not the player.
    public static bool InPlay(Faction f) => f != null && f != FactionManager.Player && FactionAI.ProfileFor(f) != null;

    public static List<Faction> Partners()
    {
        var l = new List<Faction>();
        foreach (var f in FactionManager.All) if (InPlay(f)) l.Add(f);
        return l;
    }

    public static DiplomaticDeal Find(int id)
    {
        foreach (var d in deals) if (d.id == id) return d;
        return null;
    }

    static bool Exists(int partnerId, DealKind kind, ResourceType res, bool playerGives)
    {
        foreach (var d in deals)
            if (d.partnerId == partnerId && d.kind == kind)
            {
                if (kind != DealKind.ResourceFlow) return true;
                if (d.resource == res && d.playerGives == playerGives) return true;
            }
        return false;
    }

    // ---- proposing (player -> partner) ---------------------------------------------------------
    /// Offer a deal. The partner's AI decides. Returns true and adds the deal on acceptance; otherwise
    /// returns false and sets `message` to why.
    public static bool Propose(Faction partner, DealKind kind, ResourceType resource, float amountPerYear,
                               bool playerGives, int durationYears, bool indefinite, out string message)
    {
        message = null;
        if (!InPlay(partner)) { message = "no such empire to deal with"; return false; }
        if (Exists(partner.id, kind, resource, playerGives)) { message = "you already have that agreement"; return false; }
        if (!WouldAccept(partner, kind, playerGives, out string why)) { message = $"{partner.name} declines — {why}"; return false; }

        double start = GameCalendar.TotalDays;
        double end = indefinite ? -1.0 : start + Mathf.Clamp(durationYears, 1, MaxDurationYears) * GameCalendar.DaysPerYear;

        var deal = new DiplomaticDeal
        {
            id = nextId++,
            partnerId = partner.id,
            kind = kind,
            resource = resource,
            amountPerYear = Mathf.Max(0f, amountPerYear),
            playerGives = playerGives,
            startDay = start,
            endDay = end,
            prevRelation = partner.relation,
        };
        deals.Add(deal);
        if (kind == DealKind.Alliance) ApplyAlliance(deal);
        Recache();
        Changed();

        NotificationManager.Instance?.Push("Agreement signed",
            $"{partner.name} accepted: {Describe(deal)}.", null, NotifKind.Info);
        message = $"{partner.name} accepted.";
        return true;
    }

    /// The partner's decision. No numeric opinion exists, so this reads off FactionRelation: the enemy
    /// refuses everything; gifts are always welcome; being paid by the player, or a formal alliance,
    /// takes real goodwill.
    public static bool WouldAccept(Faction partner, DealKind kind, bool playerGives, out string reason)
    {
        reason = null;
        var rel = partner.relation;
        if (rel == FactionRelation.Enemy) { reason = "they are hostile"; return false; }

        switch (kind)
        {
            case DealKind.Alliance:
                if (rel == FactionRelation.Ally || rel == FactionRelation.Neutral) return true;
                reason = "they are not ready to ally"; return false;

            case DealKind.ResourceFlow:
                if (playerGives) return true;                 // free resources — anyone non-hostile accepts
                if (rel == FactionRelation.Ally) return true; // paying the player takes a true friend
                reason = "they will not pay tribute"; return false;

            case DealKind.SensorShare:
            case DealKind.ResearchPact:
                if (rel == FactionRelation.Ally || rel == FactionRelation.Neutral) return true;
                reason = "they do not trust you enough"; return false;
        }
        return false;
    }

    // ---- cancelling ----------------------------------------------------------------------------
    public static void Cancel(DiplomaticDeal deal)
    {
        if (deal == null || !deals.Remove(deal)) return;
        if (deal.kind == DealKind.Alliance) RevertAlliance(deal);
        Recache();
        Changed();
        var p = FactionManager.Get(deal.partnerId);
        NotificationManager.Instance?.Push("Agreement ended",
            $"Your agreement with {(p != null ? p.name : "an empire")} was cancelled.", null, NotifKind.Info);
    }

    // ---- per-day tick: pay flows, bank research, expire terms ----------------------------------
    public static void Tick(float dtDays)
    {
        if (dtDays <= 0f || deals.Count == 0) return;
        float years = dtDays / GameCalendar.DaysPerYear;
        double now = GameCalendar.TotalDays;

        float researchThisTick = 0f;
        for (int i = 0; i < deals.Count; i++)
        {
            var d = deals[i];
            switch (d.kind)
            {
                case DealKind.ResourceFlow:
                    float delta = d.amountPerYear * years * (d.playerGives ? -1f : 1f);
                    PlayerEconomy.Add(d.resource, delta);
                    break;
                case DealKind.ResearchPact:
                    researchThisTick += ResearchPactPointsPerYear * years;
                    break;
            }
        }
        if (researchThisTick > 0f)
        {
            researchAccrual += researchThisTick;
            int whole = Mathf.FloorToInt(researchAccrual);
            if (whole > 0) { ResearchManager.AddPoints(whole); researchAccrual -= whole; }
        }

        // Expire finished terms (indefinite deals have endDay < 0 and never match).
        bool removed = false;
        for (int i = deals.Count - 1; i >= 0; i--)
        {
            var d = deals[i];
            if (d.endDay < 0.0 || now < d.endDay) continue;
            if (d.kind == DealKind.Alliance) RevertAlliance(d);
            var p = FactionManager.Get(d.partnerId);
            NotificationManager.Instance?.Push("Agreement expired",
                $"Your {KindName(d.kind)} with {(p != null ? p.name : "an empire")} has run its term.", null, NotifKind.Info);
            deals.RemoveAt(i);
            removed = true;
        }
        if (removed) { Recache(); Changed(); }
    }

    // ---- alliance relation bookkeeping ---------------------------------------------------------
    static void ApplyAlliance(DiplomaticDeal d)
    {
        var p = FactionManager.Get(d.partnerId);
        if (p != null) p.relation = FactionRelation.Ally;
    }

    static void RevertAlliance(DiplomaticDeal d)
    {
        var p = FactionManager.Get(d.partnerId);
        // Only undo if WE set it — if something else has changed the relation since, leave it be.
        if (p != null && p.relation == FactionRelation.Ally) p.relation = d.prevRelation;
    }

    // ---- vision sharing (read by Visibility) ---------------------------------------------------
    static void Recache()
    {
        anyVisionShared = false;
        foreach (var d in deals) if (d.GrantsVision) { anyVisionShared = true; break; }
    }

    /// Fast path for the fog hot loop: almost always false, so the loop pays one bool check.
    public static bool AnyVisionShared => anyVisionShared;

    /// Does an active deal grant the player this faction's vision?
    public static bool IsVisionPartner(Faction f)
    {
        if (!anyVisionShared || f == null) return false;
        foreach (var d in deals) if (d.GrantsVision && d.partnerId == f.id) return true;
        return false;
    }

    /// A vision-sharing partner owns a world in this system, so the player sees into it.
    public static bool AllyRevealsSystem(StarSystemData sys)
    {
        if (!anyVisionShared || sys == null) return false;
        foreach (var b in sys.AllBodies())
            if (b != null && b.owner != null && b.owner != FactionManager.Player && IsVisionPartner(b.owner))
                return true;
        return false;
    }

    // ---- descriptions for the UI ---------------------------------------------------------------
    public static string KindName(DealKind k) => k switch
    {
        DealKind.ResourceFlow => "resource deal",
        DealKind.SensorShare => "sensor-sharing pact",
        DealKind.ResearchPact => "research agreement",
        DealKind.Alliance => "alliance",
        _ => k.ToString(),
    };

    public static string Describe(DiplomaticDeal d)
    {
        var p = FactionManager.Get(d.partnerId);
        string pname = p != null ? p.name : "empire";
        string term = d.Indefinite ? "indefinite" : GameCalendar.Duration(
            GameCalendar.SecondsFromDays((float)(d.endDay - d.startDay)));
        return d.kind switch
        {
            DealKind.ResourceFlow => d.playerGives
                ? $"You send {pname} {d.amountPerYear:0.#} {d.resource}/yr ({term})"
                : $"{pname} sends you {d.amountPerYear:0.#} {d.resource}/yr ({term})",
            DealKind.SensorShare => $"{pname} shares sensor vision ({term})",
            DealKind.ResearchPact => $"Research agreement with {pname} ({term})",
            DealKind.Alliance => $"Alliance with {pname} ({term})",
            _ => KindName(d.kind),
        };
    }

    static void Changed() { Version++; OnChanged?.Invoke(); }

    // ---- save / load ---------------------------------------------------------------------------
    public static List<DiplomaticDealDTO> Export()
    {
        var l = new List<DiplomaticDealDTO>();
        foreach (var d in deals)
            l.Add(new DiplomaticDealDTO
            {
                id = d.id, partnerId = d.partnerId, kind = (int)d.kind,
                resource = (int)d.resource, amountPerYear = d.amountPerYear, playerGives = d.playerGives,
                startDay = d.startDay, endDay = d.endDay, prevRelation = (int)d.prevRelation,
            });
        return l;
    }

    public static void Import(List<DiplomaticDealDTO> list)
    {
        Reset();   // clears + reverts any session alliances first
        if (list != null)
            foreach (var d in list)
            {
                var deal = new DiplomaticDeal
                {
                    id = d.id, partnerId = d.partnerId, kind = (DealKind)d.kind,
                    resource = (ResourceType)d.resource, amountPerYear = d.amountPerYear, playerGives = d.playerGives,
                    startDay = d.startDay, endDay = d.endDay, prevRelation = (FactionRelation)d.prevRelation,
                };
                deals.Add(deal);
                if (deal.kind == DealKind.Alliance) ApplyAlliance(deal);
                if (deal.id >= nextId) nextId = deal.id + 1;
            }
        Recache();
        Changed();
    }
}

// ============================================================================================
// DIPLOMACY — deal model (2026-12-20, Jacob's request)
//
// A deal is always between the PLAYER and one rival empire (the "partner"). The player proposes from
// the Diplomacy window; the partner's AI accepts or rejects (DiplomacyManager.WouldAccept). Deals last
// a set number of years or run indefinitely until cancelled.
//
// Design calls forced by the live model (see docs + the diplomacy map):
//   - Rivals have NO resource stockpile (only an abstract AI budget), so a resource deal moves the
//     PLAYER's resources only; the partner's side is narrative. Energy is the empire's main stored
//     resource, so it is the default traded good.
//   - Fog of war is player-only, so SensorShare means "you gain the partner's vision" — exactly the
//     experience asked for ("you can see everything they can see"). The reverse has no representation
//     because the AI keeps no fog map of its own.
//   - There is no numeric opinion value, so acceptance is read off FactionRelation + the deal's balance
//     + the partner's AI profile.
//
// DealKind is APPEND-ONLY (deals are saved by int kind).
// ============================================================================================
public enum DealKind
{
    ResourceFlow = 0,  // a per-year transfer of one resource, one direction
    SensorShare = 1,   // the partner shares its sensor vision with the player
    ResearchPact = 2,  // a research agreement: both sides research faster while it holds
    Alliance = 3,      // non-aggression + shared vision; counts toward a Diplomatic victory
}

public class DiplomaticDeal
{
    public int id;             // unique within the game, for the UI and cancellation
    public int partnerId;      // the rival faction (the player is always the other side)
    public DealKind kind;

    // ResourceFlow only:
    public ResourceType resource;
    public float amountPerYear;
    public bool playerGives;   // true = the player pays the partner; false = the partner pays the player

    public double startDay;
    public double endDay;      // < 0 == indefinite (runs until cancelled)

    // Alliance only: the relation to put back when the alliance ends.
    public FactionRelation prevRelation;

    public bool Indefinite => endDay < 0.0;
    public bool GrantsVision => kind == DealKind.SensorShare || kind == DealKind.Alliance;
}

[System.Serializable]
public class DiplomaticDealDTO
{
    public int id;
    public int partnerId;
    public int kind;
    public int resource;
    public float amountPerYear;
    public bool playerGives;
    public double startDay;
    public double endDay;
    public int prevRelation;
}

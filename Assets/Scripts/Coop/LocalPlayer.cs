// ============================================================================================
// LOCAL PLAYER — "who is sitting at this screen", kept apart from "who owns things" (co-op step 1)
//
// FactionManager.Player answers a SIMULATION question: which faction is the human empire (the one with an
// economy, research, a build queue). LocalPlayer answers a PRESENTATION question: whose fog, notifications,
// selection filters and command buttons this machine shows, and which player id its commands carry.
//
// Today they are the same thing, one human and one faction. In shared-empire co-op (docs/coop-plan.md
// stage 2) every player has their own LocalPlayer.Id and the SAME faction; with separate empires
// (stage 5) the faction differs per machine. Code that means "the person at this screen" should read
// LocalPlayer; code that means "the human empire's economy" keeps FactionManager.Player until stage 5.
// ============================================================================================
public static class LocalPlayer
{
    /// This machine's player slot. The host (and single player) is 0. Set by the session layer later.
    public static int Id = 0;

    /// The player id of the host. Host-only commands (game speed, pause) are refused from anyone else.
    public const int HostId = 0;

    public static bool IsHost => Id == HostId;

    /// -1 = follow FactionManager.Player (today). A co-op session sets the faction this player commands.
    static int factionOverride = -1;

    public static Faction Faction => factionOverride >= 0 ? FactionManager.Get(factionOverride) : FactionManager.Player;

    public static int FactionId => Faction != null ? Faction.id : 0;

    public static void SetFaction(int factionId) => factionOverride = factionId;

    /// Does the local player command things owned by `f`?
    public static bool Owns(Faction f) => f != null && f == Faction;

    public static bool Owns(Unit u) => u != null && Owns(u.owner);

    public static bool Owns(CelestialBody b) => b != null && Owns(b.owner);
}

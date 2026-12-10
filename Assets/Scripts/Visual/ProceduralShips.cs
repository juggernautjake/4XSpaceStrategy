// ============================================================================================
// PROCEDURAL SHIPS — retired (2026-12-10). The cube-per-block path this file used to build has been
// replaced by the design-driven generator (Visual/ShipModelGen: ShipModelGen, ShipModelCache). This
// shim keeps the Sandbox switch working: it now toggles the same setting as Settings → "Designed ship
// looks: Generated / Class art".
// ============================================================================================
public static class ProceduralShips
{
    public static bool Enabled => ShipModelGen.Generated;

    public static void SetEnabled(bool on) => ShipModelGen.SetGenerated(on);
}

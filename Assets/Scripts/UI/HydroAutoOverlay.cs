// ============================================================================================
// THE HYDRO OVERLAY COMES UP WITH A CITY IN HAND (2026-12-09)
//
// A Terran city must be founded near water (WaterSupply.SiteOk), so while the player holds a Planet
// Capitol, a Colony Ship landing, a City Center or a Town in the build tray, the Hydro Index overlay is
// switched on for that world — through IndexToggles.Set, the same switch the map's IndexIconBar uses, so
// its icon lights as if clicked. When the piece is put down, placed for good or cancelled, the overlay goes
// back to how it was — UNLESS the player changed any overlay meanwhile (IndexToggles.Version moved), in
// which case their choice stands.
//
// Polled once a frame by PlanetViewWindow (Sync), which early-outs when nothing changed: no allocation.
// Only for a species the water rule binds (WaterSupply.SeatRuleApplies); everyone else is left alone.
// ============================================================================================
public static class HydroAutoOverlay
{
    static CelestialBody lastBody;
    static int lastHeld = -1;

    static CelestialBody autoBody;   // the world we switched Hydro on for, or null
    static bool wasOn;               // was it already on before we touched it?
    static int setVersion;           // IndexToggles.Version right after our change

    /// The classes that found a city, and so bring the Hydro overlay up.
    public static bool Triggers(SurfaceBuildingType t) => WaterSupply.IsSeat(t);

    /// `b` = the world whose build tray is open (null when the window is shut or off the Build tab);
    /// `held` = the piece in hand, or null.
    public static void Sync(CelestialBody b, SurfaceBuildingType? held)
    {
        int h = held.HasValue ? (int)held.Value : -1;
        if (b == lastBody && h == lastHeld) return;
        lastBody = b; lastHeld = h;

        bool want = b != null && held.HasValue && Triggers(held.Value) && WaterSupply.SeatRuleApplies(b);
        if (autoBody != null && (!want || autoBody != b)) Restore();
        if (want && autoBody == null)
        {
            wasOn = IndexToggles.IsOn(b, SurfaceIndexKind.Water);
            if (!wasOn) IndexToggles.Set(b, SurfaceIndexKind.Water, true);
            autoBody = b;
            setVersion = IndexToggles.Version;
        }
    }

    static void Restore()
    {
        // Only undo our own change, and only if nothing else moved since.
        if (!wasOn && IndexToggles.Version == setVersion)
            IndexToggles.Set(autoBody, SurfaceIndexKind.Water, false);
        autoBody = null;
    }
}

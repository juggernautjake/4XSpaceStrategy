using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// GROUND WAR — the G1 invasion loop's hub (2026-12-18, ground warfare stage G1)
//
// "I want you to start working on the ground warfare too. How would that work?" [Jacob, 2026-12-18]
// Stage G1 of docs/ground-warfare-design.md §12: "Troop Bay component; division templates per race;
// garrison and militia per world; Invade order with landing-zone pick; orbital-control check;
// auto-resolved ground battles over regions; conquest changes a world's owner, with occupation unrest.
// Playable end to end with auto-resolve." No battle scene: that is G3 (the battlefield builder) and G4.
//
// THE LOOP, END TO END
//   1. Raise a division at one of your settled worlds (right-click the world with a troop ship selected:
//      "Raise ... and embark"; Invasion.Raise). It costs metal, energy and people.
//   2. It embarks onto a ship with free Troop Bay slots docked there (Invasion.Embark).
//   3. Fly the transports to an enemy world. Clear its orbit of armed hostiles (ordinary space combat).
//   4. Right-click the world: "Invade <world>..." lists its regions (capital first, then the nearest);
//      pick one. Everything the docked ships carry lands there (StartBattle).
//   5. The battle runs over game days (GroundAutoResolve.Step, from CoreSystemsTicker via Tick). Start
//      and result are notified. BattlePrompt.ShouldAsk is consulted for the player: Take command is not
//      built yet, so a battle the player would be asked about is logged as auto-resolved.
//   6. Win and the region is yours and your divisions hold it; lose badly enough and it is contested;
//      lose and the survivors re-embark (if their ship is still there) or are captured.
//   7. Hold the capital district while the world's garrison + militia are below 60% of full and it
//      surrenders (Conquest.Conquer): the world is yours, damaged and in occupation unrest for a time.
//
// State here: every division, per-world ground state (WorldGround: garrison, militia, regions), the
// battles in progress. Saved as one GroundWarDTO on SaveGame; GroundWar.Reset on a new game.
// The STATIC TEST API is at the bottom (raise, embark, invade, fast-resolve, read control and garrison).
// ============================================================================================

public static class GroundWar
{
    static readonly List<Division> divisions = new List<Division>();
    static readonly Dictionary<CelestialBody, WorldGround> worlds = new Dictionary<CelestialBody, WorldGround>();
    static readonly Dictionary<CelestialBody, GroundBattle> battles = new Dictionary<CelestialBody, GroundBattle>();
    static readonly Dictionary<int, int> serials = new Dictionary<int, int>();
    static int nextId = 1;
    static float dayAccum;

    public static IReadOnlyList<Division> Divisions => divisions;
    public static IEnumerable<GroundBattle> Battles => battles.Values;

    public static void Reset()
    {
        divisions.Clear(); worlds.Clear(); battles.Clear(); serials.Clear();
        nextId = 1; dayAccum = 0f;
        GroundRegions.Reset();
        Occupation.Reset();
    }

    public static Division NewDivision(DivisionKind k, int speciesIndex, Faction owner)
    {
        int fid = owner != null ? owner.id : -1;
        serials.TryGetValue(fid, out int n);
        serials[fid] = ++n;
        var d = DivisionTemplates.Make(k, speciesIndex, owner, nextId++, n);
        divisions.Add(d);
        return d;
    }

    static void Remove(Division d)
    {
        if (d == null) return;
        if (d.carrier?.troops != null) d.carrier.troops.Remove(d);
        d.carrier = null; d.world = null; d.battle = null;
        divisions.Remove(d);
    }

    /// The world's ground state, created at full strength on first need; regions cut / refreshed.
    public static WorldGround World(CelestialBody b)
    {
        if (b == null) return null;
        if (!worlds.TryGetValue(b, out var g))
        {
            g = new WorldGround { body = b, garrison = Garrison.MaxGarrison(b), militia = Garrison.MaxMilitia(b) };
            worlds[b] = g;
        }
        Garrison.EnsureRegions(g);
        return g;
    }

    public static bool BattleAt(CelestialBody b) => b != null && battles.ContainsKey(b);
    public static GroundBattle BattleOn(CelestialBody b) => b != null && battles.TryGetValue(b, out var bt) ? bt : null;

    /// Divisions standing on `b` (any owner), not aboard a ship and not fighting.
    public static List<Division> DivisionsOn(CelestialBody b)
    {
        var list = new List<Division>();
        foreach (var d in divisions) if (d.world == b && d.carrier == null && d.battle == null) list.Add(d);
        return list;
    }

    /// Strength of the world owner's own raised divisions standing on it (they count toward not surrendering).
    public static float OwnerDivisionStrength(CelestialBody b)
    {
        float s = 0f;
        foreach (var d in divisions) if (d.world == b && d.carrier == null && d.owner == b.owner) s += d.strength;
        return s;
    }

    // ============================================================================================
    // STARTING A BATTLE
    // ============================================================================================

    /// Land everything `group`'s ships docked at `b` carry (plus the invader's divisions already on `b`) in
    /// `region` (-1 = Invasion.DefaultRegion). Null with `why` when it can't.
    public static GroundBattle StartBattle(IReadOnlyList<Unit> group, CelestialBody b, int region, out string why)
    {
        if (!Invasion.CanInvade(group, b, out var invader, out why)) return null;
        var g = World(b);
        if (region < 0) region = Invasion.DefaultRegion(g);
        if (region < 0 || region >= g.regions.Count) { why = "no region left to attack"; return null; }
        var reg = g.regions[region];
        if (reg.holder == invader && !reg.contested) { why = $"you already hold {reg.name}"; return null; }

        var bt = new GroundBattle { body = b, region = region, attacker = invader, defender = b.owner };
        var loaded = Invasion.LoadedAt(group, b);
        foreach (var u in loaded)
        {
            if (u.owner != invader) continue;
            foreach (var d in u.troops.ToArray())
            {
                u.troops.Remove(d);
                d.carrier = null; d.world = b;
                d.battle = bt;
                bt.divisions.Add(d);
                bt.fromCarrier[d] = u.id;
            }
        }
        foreach (var d in DivisionsOn(b))
            if (d.owner == invader) { d.battle = bt; bt.divisions.Add(d); bt.fromCarrier[d] = -1; }
        if (bt.divisions.Count == 0) { why = "no troops to land"; return null; }

        bt.attackStart = bt.AttackNow;
        float supply = 0f, w = 0f;
        foreach (var d in bt.divisions) { supply += d.supply * d.strength; w += d.strength; }
        bt.supplyDays = w > 0f ? supply / w : 10f;
        bt.defenders = g.Total * Garrison.ShareOf(g, region);
        bt.defendStart = bt.defenders;
        bt.bombard = BombardSupport(b, invader);
        battles[b] = bt;

        bool player = invader == FactionManager.Player;
        if (player)
        {
            // The battle instance's question (decisions item 6). Take command is not built: say so, auto-resolve.
            bool ask = BattlePrompt.ShouldAsk(loaded, new List<Unit>());
            bt.asked = ask;
            if (ask) Debug.Log($"[GroundWar] Battle for {reg.name} on {b.name}: Take command isn't available yet " +
                               "(the ground battle screen is coming, stages G3/G4) — auto-resolving.");
        }
        if (player || b.owner == FactionManager.Player)
            NotificationManager.Instance?.Push($"Ground battle: {b.name}",
                $"{FactionManager.OwnerName(invader)} landed {bt.divisions.Count} division{(bt.divisions.Count == 1 ? "" : "s")} " +
                $"({bt.attackStart:0} strength) in {reg.name} ({reg.terrain}{(reg.urban ? ", urban" : "")}) against about {bt.defenders:0} defenders." +
                (bt.bombard > 0f ? " Ships in orbit are bombarding in support." : "") +
                (bt.asked ? " The battle screen isn't built yet, so it is auto-resolved." : ""),
                () => PlanetViewWindow.Instance?.ShowFor(b), NotifKind.Danger);
        return bt;
    }

    /// Bombard weapons' damage per day of `invader`'s ships docked at `b` (Bombardment's own read).
    static float BombardSupport(CelestialBody b, Faction invader)
    {
        var um = UnitManager.Instance;
        if (um == null) return 0f;
        float bomb = 0f;
        foreach (var u in um.Units)
        {
            if (u == null || u.owner != invader || u.location != b || !u.FromDesign || u.IsDestroyed) continue;
            bomb += Bombardment.WeaponsOf(u).bombard;
        }
        return bomb;
    }

    // ============================================================================================
    // THE TICK (CoreSystemsTicker, game days)
    // ============================================================================================

    static readonly List<GroundBattle> stepScratch = new List<GroundBattle>();
    static readonly HashSet<Unit> liveScratch = new HashSet<Unit>();

    public static void Tick(float dtDays)
    {
        if (dtDays <= 0f) return;
        if (divisions.Count == 0 && worlds.Count == 0 && battles.Count == 0) { Occupation.Prune(); return; }

        // Divisions whose ship is gone went down with it.
        var um = UnitManager.Instance;
        if (um != null)
        {
            liveScratch.Clear();
            foreach (var u in um.Units) if (u != null && !u.IsDestroyed) liveScratch.Add(u);
            for (int i = divisions.Count - 1; i >= 0; i--)
            {
                var d = divisions[i];
                if (d.carrier == null || liveScratch.Contains(d.carrier)) continue;
                if (d.owner == FactionManager.Player)
                    NotificationManager.Instance?.Push($"{d.name} lost", $"It went down with {d.carrier.name}.", null, NotifKind.Defeat);
                Remove(d);
            }
        }

        // Garrisoned divisions heal at their own worlds.
        foreach (var d in divisions)
            if (d.carrier == null && d.battle == null && d.world != null && d.world.owner == d.owner)
                d.strength = Mathf.Min(d.maxStrength, d.strength + d.maxStrength * 0.05f * dtDays);

        // Battles.
        stepScratch.Clear();
        stepScratch.AddRange(battles.Values);
        foreach (var bt in stepScratch)
        {
            var g = World(bt.body);
            if (bt.body.owner != bt.defender) { EndWithoutResult(bt); continue; }   // the world changed hands some other way
            if (GroundAutoResolve.Step(bt, g, dtDays, out var res)) Finish(bt, g, res);
        }

        // Once a day: garrisons regenerate, worlds whose capital has fallen may surrender, unrest fades.
        dayAccum += dtDays;
        if (dayAccum >= 1f)
        {
            float days = dayAccum; dayAccum = 0f;
            var list = new List<WorldGround>(worlds.Values);
            foreach (var g in list)
            {
                if (g.body == null || g.body.owner == null) continue;
                Garrison.Regenerate(g, days);
                if (!BattleAt(g.body) && Conquest.ShouldSurrender(g, out var to)) Surrender(g.body, to, 0);
            }
            Occupation.Prune();
        }
    }

    static void EndWithoutResult(GroundBattle bt)
    {
        battles.Remove(bt.body);
        foreach (var d in bt.divisions) if (d != null) { d.battle = null; d.region = -1; }
    }

    static void Finish(GroundBattle bt, WorldGround g, GroundBattleResult res)
    {
        battles.Remove(bt.body);
        var b = bt.body;
        var reg = g.regions[bt.region];
        var um = UnitManager.Instance;

        if (res.attackerWon) { reg.holder = bt.attacker; reg.contested = false; }
        else if (res.contested) reg.contested = true;

        foreach (var d in bt.divisions.ToArray())
        {
            if (d == null) continue;
            d.battle = null;
            if (d.strength < 1f) { Remove(d); continue; }
            if (res.attackerWon) { d.world = b; d.region = bt.region; continue; }
            // Lost: carried troops go back aboard if their ship is still docked here with room; troops that
            // were already holding ground fall back to their region; the rest are captured.
            bt.fromCarrier.TryGetValue(d, out int shipId);
            if (shipId < 0 && d.region >= 0 && d.region < g.regions.Count && g.regions[d.region].holder == d.owner) continue;
            Unit ship = null;
            if (um != null && shipId >= 0) foreach (var u in um.Units) if (u != null && u.id == shipId) { ship = u; break; }
            if (ship != null && !ship.IsDestroyed && ship.location == b && Invasion.Free(ship) >= d.size)
            {
                d.world = null; d.region = -1; d.carrier = ship;
                ship.troops.Add(d);
            }
            else Remove(d);
        }

        // Did that break the world?
        if (Conquest.ShouldSurrender(g, out var to))
        {
            res.conquered = true;
            Surrender(b, to, res.populationLost);
        }

        if (bt.attacker == FactionManager.Player || bt.defender == FactionManager.Player)
        {
            bool good = (bt.attacker == FactionManager.Player) == res.attackerWon;
            NotificationManager.Instance?.Push(res.attackerWon ? $"{reg.name} taken on {b.name}" : $"Landing on {b.name} {(res.contested ? "held to a draw" : "repulsed")}",
                res.Summary(), () => PlanetViewWindow.Instance?.ShowFor(b), good ? NotifKind.Victory : NotifKind.Defeat);
        }
        LastResult = res;
        Debug.Log("[GroundWar] " + res.Summary());
    }

    /// The most recent battle result (tests read it).
    public static GroundBattleResult LastResult { get; private set; }

    static void Surrender(CelestialBody b, Faction to, int peopleLost)
    {
        var old = Conquest.Conquer(b, to, peopleLost);
        if (to == FactionManager.Player || old == FactionManager.Player)
            NotificationManager.Instance?.Push(to == FactionManager.Player ? $"{b.name} has surrendered!" : $"{b.name} has fallen",
                to == FactionManager.Player
                    ? $"{FactionManager.OwnerName(old)} gave up {b.name}. It is yours, damaged, and its people are restless: output is halved and recovers over the coming months."
                    : $"{FactionManager.OwnerName(to)} has taken {b.name}.",
                () => PlanetViewWindow.Instance?.ShowFor(b), to == FactionManager.Player ? NotifKind.Victory : NotifKind.Defeat);
    }

    /// Conquest.Conquer's ground half: the loser's divisions there are captured, the winner's become its
    /// garrison, every region is the winner's, a token garrison and no militia.
    public static void OnConquered(CelestialBody b, Faction old, Faction conqueror)
    {
        if (battles.TryGetValue(b, out var bt)) EndWithoutResult(bt);
        foreach (var d in divisions.ToArray())
        {
            if (d.world != b || d.carrier != null) continue;
            if (d.owner == conqueror) d.region = -1;   // garrisoned at its own world now
            else Remove(d);
        }
        var g = World(b);
        foreach (var r in g.regions) { r.holder = conqueror; r.contested = false; }
        g.garrison = Garrison.MaxGarrison(b) * 0.25f;
        g.militia = 0f;
    }

    // ============================================================================================
    // SAVE / LOAD
    // ============================================================================================

    static int Sys1(CelestialBody b) => UnitManager.SysKey(b);

    static CelestialBody Resolve(int id, int sys1)
    {
        var gx = SystemContext.Galaxy;
        if (id < 0 || gx == null || sys1 <= 0 || sys1 - 1 >= gx.systems.Count || gx.systems[sys1 - 1] == null) return null;
        foreach (var b in gx.systems[sys1 - 1].AllBodies()) if (b != null && b.id == id) return b;
        return null;
    }

    public static GroundWarDTO Export()
    {
        var dto = new GroundWarDTO { present = true, nextDivisionId = nextId };
        foreach (var kv in serials) { dto.serialFaction.Add(kv.Key); dto.serialCount.Add(kv.Value); }
        foreach (var d in divisions)
            dto.divisions.Add(new DivisionDTO
            {
                id = d.id, kind = (int)d.kind, species = d.species, ownerId = d.owner != null ? d.owner.id : -1, name = d.name,
                strength = d.strength, maxStrength = d.maxStrength, attack = d.attack, defence = d.defence, supply = d.supply, size = d.size,
                carrierUnitId = d.carrier != null ? d.carrier.id : -1,
                bodyId = d.world != null ? d.world.id : -1, bodySys1 = Sys1(d.world), region = d.region,
            });
        foreach (var g in worlds.Values)
        {
            if (g.body == null) continue;
            var w = new WorldGroundDTO { bodyId = g.body.id, bodySys1 = Sys1(g.body), garrison = g.garrison, militia = g.militia };
            foreach (var r in g.regions)
            {
                w.seedX.Add(r.seed.x); w.seedY.Add(r.seed.y); w.kind.Add((int)r.kind); w.names.Add(r.name ?? "");
                w.holderId.Add(r.holder != null ? r.holder.id : -1); w.contested.Add(r.contested ? 1 : 0);
            }
            dto.worlds.Add(w);
        }
        foreach (var bt in battles.Values)
        {
            var x = new GroundBattleDTO
            {
                bodyId = bt.body.id, bodySys1 = Sys1(bt.body), region = bt.region,
                attackerId = bt.attacker != null ? bt.attacker.id : -1, defenderId = bt.defender != null ? bt.defender.id : -1,
                days = bt.days, attackStart = bt.attackStart, defendStart = bt.defendStart, defenders = bt.defenders,
                supplyDays = bt.supplyDays, dryDays = bt.dryDays, bombard = bt.bombard,
            };
            foreach (var d in bt.divisions)
            {
                if (d == null) continue;
                x.divisionIds.Add(d.id);
                x.fromCarrier.Add(bt.fromCarrier.TryGetValue(d, out int s) ? s : -1);
            }
            dto.battles.Add(x);
        }
        foreach (var kv in Occupation.All)
            if (kv.Key != null)
                dto.occupations.Add(new OccupationDTO { bodyId = kv.Key.id, bodySys1 = Sys1(kv.Key), start = kv.Value.start, days = kv.Value.days });
        return dto;
    }

    /// After the galaxy and the units are back (GameStateSerializer.Apply). An older save: nothing to read.
    public static void Import(GroundWarDTO dto)
    {
        Reset();
        if (dto == null || !dto.present) return;
        nextId = Mathf.Max(1, dto.nextDivisionId);
        for (int i = 0; i < dto.serialFaction.Count && i < dto.serialCount.Count; i++) serials[dto.serialFaction[i]] = dto.serialCount[i];

        var unitsById = new Dictionary<int, Unit>();
        if (UnitManager.Instance != null)
            foreach (var u in UnitManager.Instance.Units) if (u != null) { unitsById[u.id] = u; u.troops?.Clear(); }

        var byId = new Dictionary<int, Division>();
        foreach (var x in dto.divisions)
        {
            var d = new Division
            {
                id = x.id, kind = (DivisionKind)x.kind, species = x.species, owner = FactionManager.Get(x.ownerId), name = x.name,
                strength = x.strength, maxStrength = x.maxStrength, attack = x.attack, defence = x.defence, supply = x.supply, size = Mathf.Max(1, x.size),
                region = x.region,
            };
            if (x.carrierUnitId >= 0 && unitsById.TryGetValue(x.carrierUnitId, out var ship))
            {
                d.carrier = ship;
                if (ship.troops == null) ship.troops = new List<Division>();
                ship.troops.Add(d);
            }
            else d.world = Resolve(x.bodyId, x.bodySys1);
            if (d.carrier == null && d.world == null) continue;   // its ship or world is gone
            divisions.Add(d);
            byId[d.id] = d;
        }
        foreach (var w in dto.worlds)
        {
            var b = Resolve(w.bodyId, w.bodySys1);
            if (b == null) continue;
            var g = new WorldGround { body = b, garrison = w.garrison, militia = w.militia };
            for (int i = 0; i < w.seedX.Count; i++)
                g.regions.Add(new GroundRegion
                {
                    seed = new Vector2Int(w.seedX[i], i < w.seedY.Count ? w.seedY[i] : 0),
                    kind = i < w.kind.Count ? (RegionKind)w.kind[i] : RegionKind.Countryside,
                    name = i < w.names.Count ? w.names[i] : $"Region {i}",
                    holder = i < w.holderId.Count ? FactionManager.Get(w.holderId[i]) : b.owner,
                    contested = i < w.contested.Count && w.contested[i] != 0,
                });
            g.seatKey = GroundRegions.SeatKey(b);   // as saved: don't re-cut a world just because it loaded
            worlds[b] = g;
        }
        foreach (var x in dto.battles)
        {
            var b = Resolve(x.bodyId, x.bodySys1);
            if (b == null || !worlds.ContainsKey(b)) continue;
            var bt = new GroundBattle
            {
                body = b, region = x.region, attacker = FactionManager.Get(x.attackerId), defender = FactionManager.Get(x.defenderId),
                days = x.days, attackStart = x.attackStart, defendStart = x.defendStart, defenders = x.defenders,
                supplyDays = x.supplyDays, dryDays = x.dryDays, bombard = x.bombard,
            };
            for (int i = 0; i < x.divisionIds.Count; i++)
                if (byId.TryGetValue(x.divisionIds[i], out var d))
                {
                    d.battle = bt; bt.divisions.Add(d);
                    bt.fromCarrier[d] = i < x.fromCarrier.Count ? x.fromCarrier[i] : -1;
                }
            if (bt.divisions.Count > 0) battles[b] = bt;
        }
        foreach (var o in dto.occupations)
        {
            var b = Resolve(o.bodyId, o.bodySys1);
            if (b != null) Occupation.Restore(b, o.start, o.days);
        }
    }

    // ============================================================================================
    // STATIC TEST API (Editor: call from an evaluate-C# console, or use the Dev "invade test" menu entry)
    // ============================================================================================

    /// Raise a division at `b` for its owner. free = no metal/energy (people are still taken).
    public static Division RaiseDivision(CelestialBody b, DivisionKind kind = DivisionKind.Infantry, bool free = true)
    {
        var d = Invasion.Raise(b, kind, free, out string why);
        if (d == null) Debug.LogWarning($"[GroundWar] Can't raise at {b?.name}: {why}");
        return d;
    }

    /// Embark one division onto a ship docked where it stands.
    public static bool EmbarkDivision(Division d, Unit ship)
    {
        bool ok = Invasion.Embark(d, ship, out string why);
        if (!ok) Debug.LogWarning($"[GroundWar] Can't embark {d?.name} on {ship?.name}: {why}");
        return ok;
    }

    /// Embark every division of the ship's owner standing at the ship's world that fits. Returns how many.
    public static int EmbarkAll(Unit ship)
    {
        if (ship?.location == null) return 0;
        int n = 0;
        foreach (var d in DivisionsOn(ship.location))
            if (d.owner == ship.owner && d.region < 0 && Invasion.Embark(d, ship, out _)) n++;
        return n;
    }

    /// Invade `b` with the given ships (docked there, loaded). region -1 = the default target.
    public static GroundBattle Invade(IReadOnlyList<Unit> ships, CelestialBody b, int region = -1)
    {
        var bt = StartBattle(ships, b, region, out string why);
        if (bt == null) Debug.LogWarning($"[GroundWar] Can't invade {b?.name}: {why}");
        return bt;
    }

    /// Run the battle on `b` to its end right now (in 0.25-day steps, at most 400 days). Null if none.
    public static GroundBattleResult FastResolve(CelestialBody b)
    {
        var bt = BattleOn(b);
        if (bt == null) return null;
        var g = World(b);
        for (int i = 0; i < 1600; i++)
            if (GroundAutoResolve.Step(bt, g, 0.25f, out var res)) { Finish(bt, g, res); return res; }
        return null;
    }

    public static float GarrisonOf(CelestialBody b) => World(b)?.garrison ?? 0f;
    public static float MilitiaOf(CelestialBody b) => World(b)?.militia ?? 0f;
    public static int RegionCount(CelestialBody b) => World(b)?.regions.Count ?? 0;
    public static Faction RegionHolder(CelestialBody b, int region)
    {
        var g = World(b);
        return g != null && region >= 0 && region < g.regions.Count ? g.regions[region].holder : null;
    }
    public static bool RegionContested(CelestialBody b, int region)
    {
        var g = World(b);
        return g != null && region >= 0 && region < g.regions.Count && g.regions[region].contested;
    }

    /// A readable dump of a world's ground state (garrison, militia, every region and who holds it).
    public static string Describe(CelestialBody b)
    {
        var g = World(b);
        if (g == null) return "no world";
        var sb = new StringBuilder();
        sb.AppendLine($"{b.name} ({FactionManager.OwnerName(b.owner)}): garrison {g.garrison:0}/{Garrison.MaxGarrison(b):0}, " +
                      $"militia {g.militia:0}/{Garrison.MaxMilitia(b):0}, pop {b.population}, occupation x{Occupation.OutputMult(b):0.00}" +
                      (BattleAt(b) ? $", BATTLE in region {BattleOn(b).region}" : ""));
        for (int i = 0; i < g.regions.Count; i++)
        {
            var r = g.regions[i];
            sb.AppendLine($"  [{i}] {r.name} {r.kind} {r.terrain}{(r.urban ? " urban" : "")} cells {r.cells} seed {r.seed} — " +
                          $"{FactionManager.OwnerName(r.holder)}{(r.contested ? " (contested)" : "")}, defenders {g.Total * Garrison.ShareOf(g, i):0}");
        }
        foreach (var d in divisions) if (d.world == b || d.carrier?.location == b) sb.AppendLine("  " + d.Describe() + (d.carrier != null ? $" aboard {d.carrier.name}" : $" region {d.region}"));
        return sb.ToString();
    }

    /// Spawn a catalogue Transport (4 bay slots) for `owner` at `at`. Dev / tests.
    public static Unit DevSpawnTransport(CelestialBody at, Faction owner = null)
        => UnitManager.Instance?.CreateUnit(UnitType.Transport, owner ?? FactionManager.Player, at);

    /// End-to-end Dev test against `target` (an enemy world): spawns `transports` Transports there, fills them
    /// with free player divisions (raised abstractly, without a home world), invades the default region and,
    /// if `fast`, resolves it at once. Returns the battle's result text or why it couldn't start.
    public static string DevInvadeTest(CelestialBody target, int transports = 2, bool fast = true)
    {
        if (target == null) return "no target";
        var ships = new List<Unit>();
        var player = FactionManager.Player;
        for (int i = 0; i < transports; i++)
        {
            var u = DevSpawnTransport(target, player);
            if (u == null) return "no UnitManager";
            ships.Add(u);
            while (Invasion.Free(u) >= 2)
            {
                var d = NewDivision(DivisionKind.Infantry, SpeciesManager.CurrentIndex, player);
                d.carrier = u;
                if (u.troops == null) u.troops = new List<Division>();
                u.troops.Add(d);
            }
        }
        var bt = StartBattle(ships, target, -1, out string why);
        if (bt == null)
        {
            // Don't leave the test's transports and troops behind when the landing is refused.
            foreach (var u in ships) { if (u.troops != null) foreach (var d in u.troops) divisions.Remove(d); UnitManager.Instance.RemoveUnit(u); }
            return "Invade refused: " + why;
        }
        if (!fast) return $"Battle started for region {bt.region} on {target.name}.";
        var res = FastResolve(target);
        return (res != null ? res.Summary() : "no result") + "\n" + Describe(target);
    }
}

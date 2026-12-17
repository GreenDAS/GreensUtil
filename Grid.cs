// Grid: one object per game grid (ship or station), found by the game's own ids.
// This file holds only the Grid class (Dan's rule, 2026-12-15).
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Multiplayer.SecureIds;

namespace GreensUtil;

/// <summary>
/// One grid. Make one from something that identifies it, and it works out which grid that is,
/// then fills in its own information:
///   - <see cref="FromEntity"/>: the grid entity itself, or any block entity on it;
///   - <see cref="FromTerminalId"/>: a terminal (Control Panel) grid id, on the server (host / single player);
///   - <see cref="FromSeatOf"/>: the grid a player is seated on, by their player id (server);
///   - <see cref="FromLocalSeat"/>: the grid the local player is seated on (client, every build).
/// Each returns null with the reason when it can't find the grid. Wrap the call in a
/// <see cref="Lookup{T}"/> to get Dan's retry rule (5 tries, every failure logged, then a status message).
///
/// The information (<see cref="Name"/>, <see cref="BlockCount"/>, <see cref="ThrusterCount"/>,
/// <see cref="Pcu"/>, <see cref="EmptyMassKg"/>, <see cref="TotalMassKg"/>) is read when the Grid is
/// made; call <see cref="Refresh"/> to read it again. Read it on the thread of the scene the entity
/// belongs to (client scene tick for a client copy, server scene tick for a server copy).
///
/// A Grid works on either copy of a grid: the client's own copy (what every player sees, guests
/// included) or the in-process server's copy (host / single player). <see cref="Entity"/> says which.
/// </summary>
public sealed class Grid
{
    /// <summary>The game's grid entity this object reads.</summary>
    public Entity Entity { get; }

    /// <summary>The grid's name as the terminal shows it.</summary>
    public string Name { get; private set; } = "";

    /// <summary>How many blocks the grid has.</summary>
    public int BlockCount { get; private set; }

    /// <summary>How many thrusters the grid has (any state: on, off, unpowered).</summary>
    public int ThrusterCount { get; private set; }

    /// <summary>The grid's PCU: the sum of its blocks' definition PCU.</summary>
    public int Pcu { get; private set; }

    /// <summary>Empty (dry) mass in kg: the sum of every block's own mass, without cargo or crew.</summary>
    public float EmptyMassKg { get; private set; }

    /// <summary>Total mass in kg (blocks, cargo and crew), the figure the terminal's Mass shows, or null
    /// when the game hasn't sent it to this copy yet.</summary>
    public float? TotalMassKg { get; private set; }

    private Grid(Entity grid)
    {
        Entity = grid;
        Refresh();
    }

    // ======================= finding a grid =======================

    /// <summary>The grid an entity belongs to: the entity itself if it is a grid, else the grid of its
    /// block. Null (with the reason) for anything else, such as a character.</summary>
    public static Grid? FromEntity(Entity? entity, out string why)
    {
        why = "";
        if (entity == null)
        {
            why = "no entity given";
            return null;
        }
        if (First<CubeGridComponent>(entity) != null)
            return new Grid(entity);
        var block = First<CubeBlockComponent>(entity);
        if (block == null)
        {
            why = "the entity is neither a grid nor a block";
            return null;
        }
        var grid = block.Grid?.Entity;
        if (grid == null)
        {
            why = "the block isn't on a grid any more";
            return null;
        }
        return new Grid(grid);
    }

    /// <summary>
    /// Server thread (host / single player): the grid behind a terminal grid id. The server makes these
    /// ids for each player's terminal and keeps one table of all of them (ISecureEntityIds), so a guest's
    /// id resolves here too. Null (with the reason) if the grid is gone or the id isn't a grid.
    /// </summary>
    public static Grid? FromTerminalId(Session server, Guid terminalId, out string why)
    {
        why = "";
        ISecureEntityIds? secure = null;
        foreach (var c in server.SessionComponents.Components)
            if (c is ISecureEntityIds s) { secure = s; break; }
        if (secure == null)
        {
            why = "the server has no terminal id table (ISecureEntityIds) in this game build";
            return null;
        }
        Entity? e;
        try { e = secure.TryGetEntity(new EntityId(terminalId), null); }
        catch (Exception ex)
        {
            why = $"id lookup threw {ex.GetType().Name}: {ex.Message}";
            return null;
        }
        if (e == null)
        {
            why = "the id isn't in the server's table (grid removed, or the terminal id is stale)";
            return null;
        }
        if (First<CubeGridComponent>(e) == null)
        {
            why = "the id belongs to something that isn't a grid";
            return null;
        }
        return new Grid(e);
    }

    /// <summary>Server thread: the grid a player is seated on, found by their player id (possession list,
    /// playtest 4.2+). Null (with the reason) when standing, unknown, or on retail 4.1.</summary>
    public static Grid? FromSeatOf(Player player, Session server, out string why)
    {
        var (character, seat) = player.Body(server);
        if (seat != null)
            return FromEntity(seat, out why);
        why = !Player.PossessionAvailable ? "this game build has no possession list (retail 4.1)"
            : character == null ? $"{player} wasn't found on the server"
            : $"{player} isn't seated";
        return null;
    }

    /// <summary>Client thread: the grid the local player is seated on (works on every build). Null (with
    /// the reason) when standing or when the local player isn't known yet.</summary>
    public static Grid? FromLocalSeat(Session client, out string why)
    {
        var me = Player.Local;
        if (me == null)
        {
            why = "the local player isn't known yet";
            return null;
        }
        var seat = me.LocalSeat(client);
        if (seat == null)
        {
            why = "you aren't seated";
            return null;
        }
        return FromEntity(seat, out why);
    }

    // ======================= this grid =======================

    /// <summary>True while the grid is still in a world (not removed, unloaded or merged away).</summary>
    public bool IsAlive
    {
        get
        {
            try { return Entity.Scene != null && First<CubeGridComponent>(Entity) != null; }
            catch { return false; }
        }
    }

    /// <summary>True while the grid entity is still loaded in its scene. Stricter than <see cref="IsAlive"/>:
    /// Entity.Scene stays set after an entity is removed, so this asks the scene itself (added in 1.1.0).</summary>
    public bool IsLoaded
    {
        get
        {
            try { return Entity.Scene?.IsEntityAlive(Entity.DEntity) == true && First<CubeGridComponent>(Entity) != null; }
            catch { return false; }
        }
    }

    /// <summary>Air density where the grid is now (0 in space, about 1 at sea level on a planet), from the
    /// grid's AirData, which the server sends to every player. Null when this copy has none yet.
    /// Read live each time (added in 1.1.0).</summary>
    public float? AirDensity =>
        Entity.Data.TryGet<Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Atmosphere.AirData>(out var air) ? air.Density : null;

    /// <summary>How deep the grid is in water (the game's WaterSubmersionData). Only the server knows it:
    /// on a multiplayer guest this is always 0, as in the game's own client thruster effects.
    /// Read live each time (added in 1.1.0).</summary>
    public float WaterSubmersion =>
        Entity.Data.TryGet<Keen.VRage.Water.WaterSubmersionData>(out var sub) ? sub.Submersion : 0f;

    /// <summary>Every block on the grid (a snapshot list; safe to keep).</summary>
    public List<CubeBlockComponent> Blocks()
    {
        var list = new List<CubeBlockComponent>();
        var storage = First<BlockOctreeComponent>(Entity);
        if (storage == null)
            return list;
        foreach (var b in storage.GetAllCubeBlocks())
            if (b != null)
                list.Add(b);
        return list;
    }

    /// <summary>Every block on the grid that has a component of type T (or a subclass of it), with that component.</summary>
    public List<(CubeBlockComponent Block, T Component)> BlocksWith<T>() where T : class
    {
        var list = new List<(CubeBlockComponent, T)>();
        foreach (var b in Blocks())
            if (First<T>(b.Entity) is { } c)
                list.Add((b, c));
        return list;
    }

    /// <summary>Reads the grid's information again (name, counts, PCU, masses).</summary>
    public void Refresh()
    {
        Name = First<CubeGridComponent>(Entity)?.DisplayName.EvaluateText() ?? "";
        int blocks = 0, thrusters = 0, pcu = 0;
        float empty = 0f;
        foreach (var b in Blocks())
        {
            blocks++;
            pcu += b.Definition.PCU;
            empty += b.Definition.Mass;
            if (First<ThrusterComponent>(b.Entity) != null)
                thrusters++;
        }
        BlockCount = blocks;
        ThrusterCount = thrusters;
        Pcu = pcu;
        EmptyMassKg = empty;
        TotalMassKg = ReadTotalMass(Entity);
    }

    /// <summary>The grid's total mass: the server's ComputedMass when this is the server's copy, else the
    /// physics mass the server copies to every client. Null when neither is there.</summary>
    private static float? ReadTotalMass(Entity grid)
    {
        var computer = First<GridMassComputerComponent>(grid);
        if (computer != null && computer.ComputedMass > 0f)
            return computer.ComputedMass;
        if (grid.Data.TryGet<Keen.VRage.Physics.Data.RigidBodyMassProperties>(out var body) && body.Mass > 0f)
            return body.Mass;
        return null;
    }

    /// <summary>The first component of type T (or a subclass of it) on an entity, or null. Uses `is` over
    /// all components, because an exact-type lookup misses subclasses.</summary>
    private static T? First<T>(Entity e) where T : class
    {
        foreach (var c in e.Components)
            if (c is T t)
                return t;
        return null;
    }

    /// <summary>"grid '&lt;name&gt;'", for logs.</summary>
    public override string ToString() => $"grid '{Name}'";

    /// <summary>Same grid entity = same grid.</summary>
    public override bool Equals(object? obj) => obj is Grid g && ReferenceEquals(g.Entity, Entity);

    /// <summary>Hash of the grid entity.</summary>
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Entity);
}

// Thruster: one thruster block, read from the game's own data.
// This file holds only the Thruster class (Dan's rule: one class per file).
using Keen.Game2.Simulation.GameSystems.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Movement;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;

namespace GreensUtil;

/// <summary>
/// One thruster block. Make one from the block's entity with <see cref="FromEntity"/> (find the
/// entity by its id first, e.g. with <see cref="TerminalIds.ToEntity"/> on the server), then read:
///   - <see cref="RatedN"/>: the rated maximum thrust from the block definition;
///   - <see cref="Working"/>: the game's own "working" flag (on, powered or fuelled, built, grid on);
///   - <see cref="MaxNowN"/>: the thrust its power/fuel allows right now (0 when unsupplied);
///   - <see cref="AvailableN"/>: what it can give right now at a given air density and water depth.
/// The live values are read when the Thruster is made; call <see cref="Refresh"/> to read them again.
/// Read on the thread of the scene the entity belongs to.
///
/// <see cref="Efficiency(ThrusterDefinition, float, float)"/> works from a definition alone, so a
/// multiplayer guest can use it without any entity (the game's formula is pure).
/// </summary>
public sealed class Thruster
{
    /// <summary>The thruster block's entity.</summary>
    public Entity Entity { get; }

    /// <summary>The game's thruster component on the block.</summary>
    public ThrusterComponent Component { get; }

    /// <summary>The thruster's block definition (rated thrust, thrust class).</summary>
    public ThrusterDefinition Definition => Component.Definition;

    /// <summary>The grid entity the block sits on, or null if it isn't on a grid any more.
    /// Make a <see cref="Grid"/> from it with <see cref="Grid.FromEntity"/>.</summary>
    public Entity? GridEntity { get; }

    /// <summary>Rated maximum thrust from the block definition, in newtons.</summary>
    public float RatedN => Definition.ThrustPower;

    /// <summary>The thrust class name, such as Ion, Atmospheric or Hydrogen.</summary>
    public string ThrustClass => Definition.ThrustClass.ToString() ?? "";

    /// <summary>The game's "working" flag: false when the block is off, unpowered/unfuelled, damaged
    /// or its grid is switched off (the block carries the game's DisabledTag).</summary>
    public bool Working { get; private set; }

    /// <summary>The thrust its power or fuel allows right now, in newtons (the game's ThrustData).
    /// 0 when unsupplied. An idle thruster that is off still shows its full value here, so use
    /// <see cref="AvailableN"/> for "what can it give".</summary>
    public float MaxNowN { get; private set; }

    /// <summary>False when the thruster has no power (ion, atmospheric) or no fuel (hydrogen).</summary>
    public bool Powered => MaxNowN > 0f || RatedN <= 0f;

    /// <summary>True while the block is still loaded in its scene.</summary>
    public bool IsLoaded
    {
        get
        {
            try { return Entity.Scene?.IsEntityAlive(Entity.DEntity) == true; }
            catch { return false; }
        }
    }

    private Thruster(Entity entity, ThrusterComponent component, Entity? grid)
    {
        Entity = entity;
        Component = component;
        GridEntity = grid;
        Refresh();
    }

    /// <summary>The thruster on a block entity. Null (with the reason) when the entity isn't a thruster.</summary>
    public static Thruster? FromEntity(Entity? entity, out string why)
    {
        why = "";
        if (entity == null)
        {
            why = "no entity given";
            return null;
        }
        ThrusterComponent? thruster = null;
        CubeBlockComponent? block = null;
        // "is" also matches subclasses (an exact-type lookup would miss them).
        foreach (var c in entity.Components)
        {
            if (c is ThrusterComponent t) thruster = t;
            else if (c is CubeBlockComponent b) block = b;
        }
        if (thruster == null)
        {
            why = "the block isn't a thruster";
            return null;
        }
        return new Thruster(entity, thruster, block?.Grid?.Entity);
    }

    /// <summary>Reads the live values again (<see cref="Working"/>, <see cref="MaxNowN"/>).</summary>
    public void Refresh()
    {
        Working = !Entity.Data.Has<DisabledTag>();
        MaxNowN = Entity.Data.TryGet<ThrustData>(out var td) ? td.MaxThrustPower : RatedN;
    }

    /// <summary>0..1 efficiency of this thruster's class at an air density and water submersion.</summary>
    public float Efficiency(float airDensity, float waterSubmersion) => Efficiency(Definition, airDensity, waterSubmersion);

    /// <summary>What it can give right now, in newtons: (working ? <see cref="MaxNowN"/> : 0) x efficiency.</summary>
    public float AvailableN(float airDensity, float waterSubmersion) =>
        Working ? MaxNowN * Efficiency(airDensity, waterSubmersion) : 0f;

    /// <summary>
    /// 0..1 efficiency of a thruster definition's class at an air density and water submersion, using
    /// the game's own formula (GridMovementCollectorComponent.GetThrustEfficiency). Works on any thread
    /// and on a multiplayer guest (pass water 0 there: only the host knows it). 1 if the class is unknown.
    /// </summary>
    public static float Efficiency(ThrusterDefinition definition, float airDensity, float waterSubmersion)
    {
        var cfg = Singleton<DefinitionManager>.Instance.GetConfiguration<ThrustClassesConfiguration>();
        return cfg.ThrustClasses.TryGetValue(definition.ThrustClass, out var cls)
            ? GridMovementCollectorComponent.GetThrustEfficiency(in cls, airDensity, waterSubmersion)
            : 1f;
    }

    /// <summary>"thruster '&lt;class&gt;'", for logs.</summary>
    public override string ToString() => $"{ThrustClass} thruster";
}

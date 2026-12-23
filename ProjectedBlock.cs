// ProjectedBlock: one block of a hologram (projection), found from the hologram entity and a cell.
// This file holds only the ProjectedBlock class (Dan's rule, 2026-12-15). Added in GreensUtil 1.3.0.
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;

namespace GreensUtil;

/// <summary>
/// One block of a hologram: nothing of it is built yet, so it needs its full parts list. Make one from
/// the hologram entity, the block's cell and its definition (the game's welder area list gives exactly
/// those three). It reads the same on the client and on the in-process server.
/// </summary>
public sealed class ProjectedBlock
{
    /// <summary>The hologram (projection) entity this block belongs to.</summary>
    public Entity Hologram { get; }

    /// <summary>The block's cell in the hologram.</summary>
    public Vector3I Cell { get; }

    /// <summary>The block type's definition.</summary>
    public CubeBlockDefinition Definition { get; }

    /// <summary>The block type's display name.</summary>
    public string Name { get; }

    /// <summary>Makes the object. Null (with the reason) when the definition is missing.</summary>
    public static ProjectedBlock? From(Entity? hologram, Vector3I cell, CubeBlockDefinition? definition, out string why)
    {
        why = "";
        if (hologram == null)
        {
            why = "no hologram entity given";
            return null;
        }
        if (definition == null)
        {
            why = "no block definition given";
            return null;
        }
        return new ProjectedBlock(hologram, cell, definition);
    }

    private ProjectedBlock(Entity hologram, Vector3I cell, CubeBlockDefinition definition)
    {
        Hologram = hologram;
        Cell = cell;
        Definition = definition;
        Name = Block.NameOf(definition);
    }

    /// <summary>The block's full parts list, one line per item, amounts rounded up.</summary>
    public List<(ItemDefinition Item, int Amount)> FullParts() => FullPartsOf(Definition);

    /// <summary>
    /// The full parts list of a block type, one line per item, amounts rounded up. For when only the
    /// block type is known: the welder's own display, for example, names the hologram block it aims at
    /// but not its hologram entity or cell, so no ProjectedBlock can be made from it.
    /// </summary>
    public static List<(ItemDefinition Item, int Amount)> FullPartsOf(CubeBlockDefinition definition)
    {
        var list = new List<(ItemDefinition Item, int Amount)>();
        foreach (var i in definition.Items)
        {
            int amount = (int)Math.Ceiling((double)i.Amount);
            if (i.Item == null || amount <= 0)
                continue;
            int idx = list.FindIndex(m => ReferenceEquals(m.Item, i.Item));
            if (idx >= 0)
                list[idx] = (i.Item, list[idx].Amount + amount);
            else
                list.Add((i.Item, amount));
        }
        return list;
    }
}

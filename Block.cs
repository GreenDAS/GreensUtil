// Block: one object per real (built or half-built) block, found by the game's own entity.
// This file holds only the Block class (Dan's rule, 2026-12-15). Added in GreensUtil 1.3.0.
using System.Reflection;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Memory;

namespace GreensUtil;

/// <summary>
/// One real block. Make one with <see cref="FromEntity"/> and it fills in its own information:
/// its definition, display name, grid, build progress and whether it is finished. Read it on the
/// thread of the scene the entity belongs to (client tick for a client copy, server tick for a server
/// copy). Call <see cref="Refresh"/> to read the progress again.
///
/// <see cref="PartsToFinish"/> is the list of parts that take the block from its current progress to
/// fully built (the same call the game's welder uses). <see cref="Prepaid"/> is the parts already
/// handed to the block but not yet welded in; only the in-process server (single player and host)
/// can read that, so it returns null on a client copy.
/// </summary>
public sealed class Block
{
    // CubeBlockComponent._prepaidItems is private; read once by reflection, null if this build lacks it.
    private static readonly FieldInfo? PrepaidField =
        typeof(CubeBlockComponent).GetField("_prepaidItems", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>The game's block entity this object reads.</summary>
    public Entity Entity { get; }

    /// <summary>The block's game component (definition, progress, grid link).</summary>
    public CubeBlockComponent Component { get; }

    /// <summary>The block type's definition.</summary>
    public CubeBlockDefinition Definition => Component.Definition;

    /// <summary>The block type's display name ("Light Armor Block"), with fallbacks if the localised name is missing.</summary>
    public string Name { get; }

    /// <summary>The grid this block sits on, or null if it isn't on one (any more). Looked up the first
    /// time it is asked for and then kept: building a Grid object costs work, and code that reads many
    /// blocks at once (an area welder's range) usually never needs it.</summary>
    public Grid? Grid
    {
        get
        {
            if (!_gridRead)
            {
                _grid = Component.Grid?.Entity is { } g ? Grid.FromEntity(g, out _) : null;
                _gridRead = true;
            }
            return _grid;
        }
    }

    // The answer behind Grid, and whether it was looked up yet (null is a valid answer).
    private Grid? _grid;
    private bool _gridRead;

    /// <summary>Build progress 0..1 as the game reports it (effective: what the welder works from).</summary>
    public float BuildProgress { get; private set; }

    /// <summary>True when the block is fully built.</summary>
    public bool IsFinished => BuildProgress >= 1f;

    private Block(Entity entity, CubeBlockComponent component)
    {
        Entity = entity;
        Component = component;
        Name = NameOf(component.Definition);
        Refresh();
    }

    /// <summary>The block for a block entity. Null, with the reason, for anything that isn't a block
    /// (a grid, a character, a hologram).</summary>
    public static Block? FromEntity(Entity? entity, out string why)
    {
        why = "";
        if (entity == null)
        {
            why = "no entity given";
            return null;
        }
        CubeBlockComponent? component = null;
        foreach (var c in entity.Components)
            if (c is CubeBlockComponent b) { component = b; break; }
        if (component == null)
        {
            why = "the entity isn't a block";
            return null;
        }
        return new Block(entity, component);
    }

    /// <summary>Reads the build progress again.</summary>
    public void Refresh() => BuildProgress = Component.EffectiveBuildProgress;

    /// <summary>
    /// The parts that take this block from its current progress to fully built, one line per item,
    /// amounts rounded up. Empty when finished.
    /// </summary>
    public List<(ItemDefinition Item, int Amount)> PartsToFinish()
    {
        var list = new List<(ItemDefinition Item, int Amount)>();
        if (IsFinished)
            return list;
        using (Buffer<ItemAmount> buffer = default)
        {
            BufferReference<ItemAmount> items = buffer;
            Definition.GetItemsForProgress(items, Component.EffectiveBuildProgress, 1f);
            for (int i = 0; i < buffer.Count; i++)
                Add(list, buffer[i].Item, (int)Math.Ceiling((double)buffer[i].Amount));
        }
        return list;
    }

    /// <summary>
    /// Server entity only (single player and host): the parts already handed to this block but not yet
    /// welded in, rounded down. Null when this is a client copy or this game build has no such pool.
    /// </summary>
    public List<(ItemDefinition Item, int Amount)>? Prepaid()
    {
        if (PrepaidField?.GetValue(Component) is not List<ItemAmount> pool)
            return null;
        var list = new List<(ItemDefinition Item, int Amount)>();
        foreach (var p in pool)
            Add(list, p.Item, (int)Math.Floor((double)p.Amount));
        return list;
    }

    /// <summary>A block type's display name, with fallbacks.</summary>
    public static string NameOf(CubeBlockDefinition def)
    {
        try
        {
            string s = def.LocalizableBlockTypeDisplayName.ToString();
            if (!string.IsNullOrWhiteSpace(s))
                return s;
        }
        catch { }
        try { return def.UIData.Name.ToString(); } catch { return "Block"; }
    }

    // Adds an amount to the item's line (one line per item type); skips empty amounts.
    private static void Add(List<(ItemDefinition Item, int Amount)> list, ItemDefinition? item, int amount)
    {
        if (item == null || amount <= 0)
            return;
        int idx = list.FindIndex(m => ReferenceEquals(m.Item, item));
        if (idx >= 0)
            list[idx] = (item, list[idx].Amount + amount);
        else
            list.Add((item, amount));
    }
}

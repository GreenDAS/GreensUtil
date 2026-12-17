// TerminalIds: turning the terminal's ids into the server's entities.
// This file holds only the TerminalIds class (Dan's rule: one class per file).
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Multiplayer.SecureIds;

namespace GreensUtil;

/// <summary>
/// The terminal (Control Panel) shows blocks and grids by secure ids: a random id per player, made
/// by the server's ISecureEntityIds table. Only the server (host / single player) can turn one back
/// into an entity; a multiplayer guest can't (read the Control Panel's own status models there).
/// Wrap calls in a <see cref="Lookup{T}"/> for Dan's retry rule.
/// </summary>
public static class TerminalIds
{
    /// <summary>
    /// Server thread: the entity (block, grid...) behind a terminal id. Null, with the reason, when the
    /// server has no id table or the id isn't in it (entity removed, or the id is stale).
    /// </summary>
    public static Entity? ToEntity(Session server, EntityId terminalId, out string why)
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
        // A null context makes the game search every tracked entity: call once per selection, not per frame.
        try { e = secure.TryGetEntity(terminalId, null); }
        catch (Exception ex)
        {
            why = $"id lookup threw {ex.GetType().Name}: {ex.Message}";
            return null;
        }
        if (e == null)
            why = "the id isn't in the server's table (removed, or the terminal id is stale)";
        return e;
    }
}

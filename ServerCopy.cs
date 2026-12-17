// ServerCopy: from an entity in this player's client world to the same entity in the in-process server.
// This file holds only the ServerCopy class (Dan's rule: one class per file). Added in 1.2.0.
using System.Runtime.CompilerServices;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Multiplayer.Replications.InProcess;

namespace GreensUtil;

/// <summary>
/// In single player and on a host, the game runs two worlds in one process: the client world (what this
/// player sees) and the server world. Every block, grid and character exists in both, as two separate
/// entities. The game pairs them itself (IInProcessReplicationPairingProvider, the same call the game's
/// own debug screen uses to find the server copy of your character), so a plugin can go from the client
/// copy to the server copy by the game's own record, not by name or position.
///
/// Typical use: Player.Local.LocalSeat(client) gives the seat you sit in on the client (every build);
/// <see cref="Of"/> turns it into the server's seat entity, where changes such as names are made.
/// Not available to a multiplayer guest (no server in its process): returns null with the reason.
/// </summary>
public static class ServerCopy
{
    private static volatile bool _missing;

    /// <summary>
    /// Client thread: the in-process server's copy of a client entity, or null with the reason (a guest,
    /// an entity the server doesn't have yet, or a game build without the pairing). Wrap the call in a
    /// <see cref="Lookup{T}"/> for Dan's retry rule.
    /// </summary>
    public static Entity? Of(Session client, Entity? clientEntity, out string why)
    {
        why = "";
        if (clientEntity == null)
        {
            why = "no entity given";
            return null;
        }
        if (_missing)
        {
            why = "this game build has no in-process pairing";
            return null;
        }
        try
        {
            var paired = Pair(client, clientEntity, out why);
            if (paired == null && why.Length == 0)
                why = "the server has no copy of that entity";
            return paired;
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
        {
            _missing = true;
            why = $"this game build has no in-process pairing ({ex.GetType().Name})";
            Greens.Log.Write($"ServerCopy: {why}.");
            return null;
        }
        catch (Exception ex)
        {
            // The game throws when an entity has no pair (or is still a stub).
            why = $"the server has no copy of that entity ({ex.GetType().Name}: {ex.Message})";
            return null;
        }
    }

    /// <summary>The game call, in its own never-inlined method so a missing type fails inside the try above.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Entity? Pair(Session client, Entity clientEntity, out string why)
    {
        why = "";
        foreach (var c in client.SessionComponents.Components)
            if (c is IInProcessReplicationPairingProvider pairing)
                return pairing.GetPairedObject(clientEntity);
        why = "no in-process server here (multiplayer guest, or no world loaded)";
        return null;
    }
}

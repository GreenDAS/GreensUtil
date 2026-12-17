// Player: one object per game player, keyed by the game's own player id (IdentityId).
// This file holds only the Player class (Dan's rule, 2026-12-15).
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Control;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Multiplayer;

namespace GreensUtil;

/// <summary>
/// One player, identified by the game's player id (<see cref="IdentityId"/>, the same on every machine).
///
/// The game has no single player object a plugin can add data to: who a player is (IdentityId),
/// what they control (the possession list, playtest 4.2+, server only), the local player's controls
/// (ClientPlayersSessionComponent) and their connection (IdentitiesSessionComponent) live in separate
/// game systems. So Player is a thin wrapper around the id that asks the game for live state each
/// time (character, seat, connection) and only stores plugin data:
///   - which plugins this player runs (set by <see cref="Link"/> when the player says hello);
///   - each plugin's own per-player data (<see cref="GetData{T}"/> / <see cref="SetData"/>);
///   - per-plugin request timing (<see cref="AllowRequest"/>).
///
/// Getting a Player: <see cref="Get"/> by id, <see cref="Local"/> for the player at this computer,
/// <see cref="FromCharacter"/> for a character entity (server). Dan's rule: players are found by the
/// game's ids, never by name, position or "nearest". The only exception is retail 4.1, which has no
/// possession list: <see cref="PossessionAvailable"/> is false there and only the local player's
/// seat and character can be found (from the client side).
///
/// Multiplayer: send a message to this player with <see cref="Send"/> (host side, over a
/// <see cref="Link"/>); <see cref="HasPlugin"/> says whether they run that plugin.
/// </summary>
public sealed class Player
{
    // ======================= every player =======================

    private static readonly ConcurrentDictionary<IdentityId, Player> Map = new();
    // The local player's id, boxed so it can be swapped atomically between threads (null = unknown).
    private static volatile object? _localId;
    // True once this game build turned out to have no possession list (retail 4.1).
    private static volatile bool _possessionMissing;
    private static volatile bool _loggedNoPossession;

    /// <summary>The player for a game player id, created the first time it's asked for.</summary>
    public static Player Get(IdentityId id) => Map.GetOrAdd(id, i => new Player(i));

    /// <summary>The player for an id if greensutil already knows them, else null.</summary>
    public static Player? Find(IdentityId id) => Map.TryGetValue(id, out var p) ? p : null;

    /// <summary>Every player greensutil knows about this session (a snapshot, safe to loop over).</summary>
    public static ICollection<Player> All => Map.Values;

    /// <summary>The player sitting at this computer, or null until the game says who that is (a world
    /// must be loaded; greensutil checks once a second).</summary>
    public static Player? Local => _localId is IdentityId id ? Get(id) : null;

    /// <summary>False on game builds without the possession list (retail 4.1). Then
    /// <see cref="Body"/> always returns (null, null) and <see cref="FromCharacter"/> finds nobody.</summary>
    public static bool PossessionAvailable => !_possessionMissing;

    /// <summary>
    /// Server thread: the player whose character this is, found through the possession list (each
    /// player's control stack holds their character), or null with the reason.
    /// </summary>
    public static Player? FromCharacter(Session server, Entity character, out string why)
    {
        why = "";
        // Every player greensutil knows (the local player, and on a host everyone who said hello or
        // was asked for by id), checked against their control stack.
        foreach (var p in Map.Values)
        {
            var (c, _) = p.Body(server);
            if (ReferenceEquals(c, character))
                return p;
        }
        why = _possessionMissing
            ? "this game build has no possession list (retail 4.1)"
            : "no known player controls that character";
        return null;
    }

    // ======================= this player =======================

    /// <summary>The game's id for this player (the same on every machine).</summary>
    public IdentityId Id { get; }

    // Plugin tags (Link.Tag) of the plugins this player runs, as heard by the host.
    private readonly ConcurrentDictionary<string, bool> _plugins = new(StringComparer.Ordinal);
    // Each plugin's own data for this player, by the key the plugin chose.
    private readonly ConcurrentDictionary<string, object> _data = new(StringComparer.Ordinal);
    // When each plugin last answered this player (AllowRequest).
    private readonly ConcurrentDictionary<string, DateTime> _lastServed = new(StringComparer.Ordinal);

    private Player(IdentityId id) => Id = id;

    /// <summary>Is this the player sitting at this computer?</summary>
    public bool IsLocal => _localId is IdentityId me && me.Equals(Id);

    /// <summary>Host: does this player run the plugin with this link tag? (They said hello over its <see cref="Link"/>.)</summary>
    public bool HasPlugin(string linkTag) => _plugins.TryGetValue(linkTag, out var yes) && yes;

    internal void SetHasPlugin(string linkTag, bool yes) => _plugins[linkTag] = yes;

    /// <summary>A plugin's own data for this player, or null if it hasn't set any (or it's another type).</summary>
    /// <param name="key">The plugin's key, e.g. "BP.queue". Use your plugin name or link tag as a prefix.</param>
    public T? GetData<T>(string key) where T : class => _data.TryGetValue(key, out var v) ? v as T : null;

    /// <summary>Stores (or with null, removes) a plugin's own data for this player.</summary>
    public void SetData(string key, object? value)
    {
        if (value == null)
            _data.TryRemove(key, out _);
        else
            _data[key] = value;
    }

    /// <summary>Host: true (and remembers now) when at least <paramref name="minGap"/> has passed since this
    /// plugin last answered this player; false means "too soon, skip this request".</summary>
    /// <param name="key">The plugin's key (its link tag is a good choice).</param>
    /// <param name="minGap">The shortest allowed time between two answers.</param>
    public bool AllowRequest(string key, TimeSpan minGap)
    {
        lock (_lastServed)
        {
            var now = DateTime.UtcNow;
            if (_lastServed.TryGetValue(key, out var last) && now - last < minGap)
                return false;
            _lastServed[key] = now;
            return true;
        }
    }

    /// <summary>Host, any thread: send a message to this player over a plugin's link. False if they don't
    /// run that plugin (they would see a popup instead).</summary>
    public bool Send(Link link, string kind, string payload) => link.SendToPlayer(this, kind, payload);

    /// <summary>
    /// Server thread: this player's character and, if seated, the seat block, asked from the game now
    /// (the bottom of a player's control stack is their character; a seat sits above it when seated).
    /// (null, null) when not found or on a build without the possession list.
    /// </summary>
    public (Entity? Character, Entity? Seat) Body(Session server)
    {
        if (_possessionMissing)
            return (null, null);
        try
        {
            return BodyPlaytest(server, Id);
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
        {
            _possessionMissing = true;
            if (!_loggedNoPossession)
            {
                _loggedNoPossession = true;
                Greens.Log.Write($"This game build has no player possession list ({ex.GetType().Name}); players can't be found by id on the server here (retail 4.1 rules apply).");
            }
            return (null, null);
        }
    }

    /// <summary>The playtest-only part of <see cref="Body"/>, in its own never-inlined method so a missing
    /// type fails when it is called (inside the try above), not when the caller is compiled.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Entity? Character, Entity? Seat) BodyPlaytest(Session server, IdentityId id)
    {
        Entity? character = null, seat = null;
        foreach (var sc in server.SessionComponents.Components)
        {
            if (sc is not PossessionSessionComponent possession)
                continue;
            foreach (var e in possession.GetStack(id))
            {
                if (e == null)
                    continue;
                if (character == null && e.TryGet<CharacterComponent>() != null)
                    character = e;
                foreach (var c in e.Components)
                    if (c is SeatComponent)
                    {
                        seat ??= e;
                        break;
                    }
            }
            break;
        }
        return (character, seat);
    }

    /// <summary>
    /// Client thread, local player only: the seat this player sits in, from the game's own record of
    /// what this player controls (the topmost controlled thing with a seat). Null when standing, when
    /// not the local player, or when unknown. Works on every build, retail included.
    /// </summary>
    public Entity? LocalSeat(Session client)
    {
        if (!IsLocal)
            return null;
        var controller = LocalController(client);
        if (controller == null)
            return null;
        controller.TryGetTopControllableWithComponent<SeatComponent>(out var seat);
        return seat?.Entity;
    }

    /// <summary>
    /// Client thread, local player only: this player's character (the bottom of what they control).
    /// Null when not the local player or unknown. Works on every build, retail included.
    /// </summary>
    public Entity? LocalCharacter(Session client)
    {
        if (!IsLocal)
            return null;
        return LocalController(client)?.GetBottomControllable()?.Entity;
    }

    private static PlayerControllerComponent? LocalController(Session client)
    {
        foreach (var sc in client.SessionComponents.Components)
            if (sc is ClientPlayersSessionComponent players)
                return players.LocalPlayerController;
        return null;
    }

    /// <summary>Server thread: this player's network connection, or null if they have none (left, or
    /// it's the host's own player in some builds).</summary>
    public ClientId? Connection(Session server)
    {
        foreach (var sc in server.SessionComponents.Components)
            if (sc is IdentitiesSessionComponent ids)
                return ids.TryGetClientFromIdentity(Id);
        return null;
    }

    /// <summary>"player &lt;id&gt;", for logs.</summary>
    public override string ToString() => $"player {Id}";

    // ======================= greensutil housekeeping =======================

    /// <summary>Engine thread: remember who the local player is (the game's own record).</summary>
    internal static void CaptureLocal(Session client)
    {
        foreach (var sc in client.SessionComponents.Components)
            if (sc is ClientPlayersSessionComponent players)
            {
                try { _localId = players.LocalPlayerIdentity; }
                catch { _localId = null; }
                return;
            }
    }

    /// <summary>World closed: forget every player and who the local player was.</summary>
    internal static void ForgetAll()
    {
        Map.Clear();
        _localId = null;
    }
}

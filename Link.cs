// Link: one plugin's host <-> guest message channel. greensutil carries every plugin's messages over
// the same two game calls (see LinkRouter.cs); each plugin gets its own Link by its tag.
using System.Collections.Concurrent;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.UI;
using Keen.VRage.Core.Game.Systems;

namespace GreensUtil;

/// <summary>
/// A plugin's host &lt;-&gt; guest message channel, so the plugin's copy on a guest's PC and the copy on
/// the host's PC can talk. Open one per plugin with <see cref="Open"/> and a short tag that no other
/// plugin uses ("GT", "TP", "BP"...).
///
/// What it does for you:
///   - Handshake: about 5 s after joining a world the guest says hello every 10 s until the host
///     answers (up to 12 tries, about 2 minutes). <see cref="Host"/> then says Yes or No. The host
///     marks each player who said hello (<see cref="Player.HasPlugin"/>) and only ever sends to them.
///   - Long messages are split into chunks and put back together on arrival.
///   - Messages are queued from any thread and sent on the right world's own thread.
///
/// Wire format (identical to the older per-plugin PeLink.cs, so a plugin on greensutil still talks to
/// an older copy of the same plugin): <c>PE1.&lt;tag&gt;|&lt;kind&gt;|&lt;msgId&gt;|&lt;part&gt;/&lt;parts&gt;|&lt;chunk&gt;</c>.
/// Kinds "hello" and "welcome" are the link's own; use any other kind names for your messages.
///
/// Needs the multiplayer playtest (4.2+): see <see cref="Greens.LinkOn"/>. On retail, sends do nothing.
/// </summary>
public sealed class Link
{
    private static readonly ConcurrentDictionary<string, Link> Links = new(StringComparer.Ordinal);

    private const int ChunkSize = 180;
    private const int MaxHellos = 12;

    /// <summary>The plugin's short tag, unique among plugins ("TP").</summary>
    public string Tag { get; }

    /// <summary>The plugin's name, for the log.</summary>
    public string PluginName { get; }

    /// <summary>The plugin's version, sent in the hello / welcome so each side logs the other's version.</summary>
    public string PluginVersion { get; }

    /// <summary>The log the link writes to (the plugin's own log).</summary>
    public PluginLog Log { get; }

    /// <summary>Host side: a message from a guest (player, kind, payload). Called on the server thread.</summary>
    public event Action<Player, string, string>? HostReceived;

    /// <summary>Guest side: a message from the host (kind, payload). Called on the client thread.</summary>
    public event Action<string, string>? GuestReceived;

    /// <summary>Guest side: the host answered, or the guest gave up asking (new state).</summary>
    public event Action<HostState>? HostStateChanged;

    internal string Prefix { get; }

    // ---------------- guest state ----------------
    private Session? _clientSession;
    private DateTime _nextHello;
    private int _hellos;
    private volatile HostState _host;
    private readonly ConcurrentQueue<string> _toHost = new();

    // ---------------- host state ----------------
    private readonly ConcurrentQueue<(IdentityId Player, string Line)> _toPlayers = new();

    // ---------------- both: message ids and reassembly ----------------
    private int _nextId;
    private readonly Dictionary<(long Sender, string Id), (string Kind, string?[] Parts, DateTime Started)> _partial = new();
    private readonly object _partialGate = new();

    private Link(string tag, string pluginName, string pluginVersion, PluginLog log)
    {
        Tag = tag;
        PluginName = pluginName;
        PluginVersion = pluginVersion;
        Log = log;
        Prefix = "PE1." + tag + "|";
    }

    /// <summary>
    /// Opens (or returns the already open) link for a plugin. Call once, early (e.g. when your plugin
    /// sees <see cref="Greens.Ready"/>), then subscribe to the events.
    /// </summary>
    /// <param name="tag">Short tag unique among plugins: letters and digits only ("TP").</param>
    /// <param name="pluginName">Your plugin's name, for the log.</param>
    /// <param name="pluginVersion">Your plugin's version, for the log on the other side.</param>
    /// <param name="log">Your plugin's log (<see cref="PluginLog.For"/>).</param>
    public static Link Open(string tag, string pluginName, string pluginVersion, PluginLog log)
    {
        if (string.IsNullOrEmpty(tag) || !tag.All(char.IsLetterOrDigit))
            throw new ArgumentException("A link tag must be letters and digits only.", nameof(tag));
        return Links.GetOrAdd(tag, t =>
        {
            log.Write($"Link '{t}' opened (greensutil {Greens.Version}, link {(Greens.LinkOn ? "ON" : "OFF or not ready yet")}).");
            return new Link(t, pluginName, pluginVersion, log);
        });
    }

    internal static ICollection<Link> All => Links.Values;

    /// <summary>Guest: does the host run this plugin? Unknown until it answers or the guest gives up.</summary>
    public HostState Host => _host;

    /// <summary>Host: has this player said hello over this link (so they run this plugin)?</summary>
    public bool PlayerHasPlugin(Player player) => player.HasPlugin(Tag);

    // ======================= sending =======================

    /// <summary>Guest, any thread: queue a message for the host (sent on the next client tick).</summary>
    public void SendToHost(string kind, string payload)
    {
        foreach (var line in Frame(kind, payload))
            _toHost.Enqueue(line);
    }

    /// <summary>Host, any thread: queue a message for one player (sent on the next server tick). Only
    /// players who said hello get anything (false otherwise): a player without the plugin would see a popup.</summary>
    public bool SendToPlayer(Player player, string kind, string payload)
    {
        if (!PlayerHasPlugin(player))
            return false;
        foreach (var line in Frame(kind, payload))
            _toPlayers.Enqueue((player.Id, line));
        return true;
    }

    private IEnumerable<string> Frame(string kind, string payload)
    {
        payload ??= "";
        string id = Interlocked.Increment(ref _nextId).ToString(System.Globalization.CultureInfo.InvariantCulture);
        int parts = Math.Max(1, (payload.Length + ChunkSize - 1) / ChunkSize);
        var lines = new List<string>(parts);
        for (int i = 0; i < parts; i++)
        {
            int start = i * ChunkSize;
            string chunk = start < payload.Length ? payload.Substring(start, Math.Min(ChunkSize, payload.Length - start)) : "";
            lines.Add($"{Prefix}{kind}|{id}|{i + 1}/{parts}|{chunk}");
        }
        return lines;
    }

    // ======================= greensutil's ticks (LinkRouter) =======================

    /// <summary>Engine thread, 1 Hz: notices joining/leaving a world and says hello until welcomed.</summary>
    internal void Tick(Session? client, bool hasServer)
    {
        if (!ReferenceEquals(client, _clientSession))
        {
            _clientSession = client;
            _hellos = 0;
            SetHost(HostState.Unknown);
            if (client != null)
            {
                _nextHello = DateTime.UtcNow.AddSeconds(5);
                Log.Write($"Link '{Tag}': world joined, will say hello to the host in 5 s.");
            }
            if (!hasServer)
                foreach (var p in Player.All)
                    p.SetHasPlugin(Tag, false);
            lock (_partialGate)
                _partial.Clear();
        }
        if (client == null || _host == HostState.Yes || DateTime.UtcNow < _nextHello)
            return;
        if (_hellos >= MaxHellos)
        {
            if (_host != HostState.No)
            {
                SetHost(HostState.No);
                Log.Write($"Link '{Tag}': no answer after {MaxHellos} hellos - the host does not run {PluginName}.");
            }
            return;
        }
        _hellos++;
        _nextHello = DateTime.UtcNow.AddSeconds(10);
        SendToHost("hello", PluginVersion);
    }

    private void SetHost(HostState s)
    {
        if (_host == s)
            return;
        _host = s;
        try { HostStateChanged?.Invoke(s); }
        catch (Exception ex) { Log.Write($"Link '{Tag}': host-state handler failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>Client scene thread: send everything queued for the host.</summary>
    internal void FlushToHost(Session client)
    {
        while (_toHost.TryDequeue(out var line))
        {
            try
            {
                ScreenOpeningSessionComponent.ReportScreenOpened(client, line).SkipWait();
                Log.Write($"Link SEND to host: '{Short(line)}'.");
            }
            catch (Exception ex)
            {
                Log.Write($"Link '{Tag}': sending to the host failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    /// <summary>Server scene thread: send everything queued for players.</summary>
    internal void FlushToPlayers(Session server)
    {
        while (_toPlayers.TryDequeue(out var msg))
        {
            string? why = LinkRouter.SendToClient(server, msg.Player, msg.Line, out var clientText);
            Log.Write(why == null
                ? $"Link SEND to player {msg.Player} (client {clientText}): '{Short(msg.Line)}'."
                : $"Link '{Tag}': message to player {msg.Player} dropped: {why}.");
        }
    }

    /// <summary>Host, server thread: one of this link's lines from a guest.</summary>
    internal void ReceiveOnHost(string line, IdentityId playerId)
    {
        if (!Unframe(line, (long)playerId, out var kind, out var payload))
            return;
        Log.Write($"Link RECV on host from player {playerId}: {kind} '{Short(payload)}'.");
        var player = Player.Get(playerId);
        if (kind == "hello")
        {
            bool first = !player.HasPlugin(Tag);
            player.SetHasPlugin(Tag, true);
            int count = Player.All.Count(x => x.HasPlugin(Tag));
            Log.Write($"Link '{Tag}': {player} runs {PluginName} {payload}{(first ? "" : " (again)")}; {count} player(s) with the plugin.");
            SendToPlayer(player, "welcome", PluginVersion);
            return;
        }
        if (!player.HasPlugin(Tag))
        {
            Log.Write($"Link '{Tag}': '{kind}' from {player} before hello; ignored.");
            return;
        }
        try { HostReceived?.Invoke(player, kind, payload); }
        catch (Exception ex) { Log.Write($"Link '{Tag}': host message handler failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>Guest, client thread: one of this link's lines from the host.</summary>
    internal void ReceiveOnGuest(string line)
    {
        if (!Unframe(line, 0, out var kind, out var payload))
            return;
        Log.Write($"Link RECV from host: {kind} '{Short(payload)}'.");
        if (kind == "welcome")
        {
            if (_host != HostState.Yes)
                Log.Write($"Link OK: the host runs {PluginName} {payload}.");
            SetHost(HostState.Yes);
            return;
        }
        try { GuestReceived?.Invoke(kind, payload); }
        catch (Exception ex) { Log.Write($"Link '{Tag}': guest message handler failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>Parses one line; returns true once a whole message (all its chunks) is in.</summary>
    private bool Unframe(string line, long sender, out string kind, out string payload)
    {
        kind = payload = "";
        // [0] kind, [1] id, [2] part/parts, [3] chunk (may contain '|')
        var f = line.Substring(Prefix.Length).Split('|', 4);
        if (f.Length < 4)
        {
            Log.Write($"Link '{Tag}': malformed line '{Short(line)}'.");
            return false;
        }
        kind = f[0];
        var pp = f[2].Split('/');
        if (pp.Length != 2 || !int.TryParse(pp[0], out int part) || !int.TryParse(pp[1], out int parts) || part < 1 || part > parts || parts > 64)
        {
            Log.Write($"Link '{Tag}': bad part number in '{Short(line)}'.");
            return false;
        }
        if (parts == 1)
        {
            payload = f[3];
            return true;
        }
        lock (_partialGate)
        {
            var key = (sender, f[1]);
            if (!_partial.TryGetValue(key, out var p) || p.Parts.Length != parts)
                p = (kind, new string?[parts], DateTime.UtcNow);
            p.Parts[part - 1] = f[3];
            // Drop partial messages older than 30 s (a chunk was lost).
            foreach (var old in _partial.Where(kv => DateTime.UtcNow - kv.Value.Started > TimeSpan.FromSeconds(30)).Select(kv => kv.Key).ToList())
                _partial.Remove(old);
            if (p.Parts.Any(x => x == null))
            {
                _partial[key] = p;
                return false;
            }
            _partial.Remove(key);
            payload = string.Concat(p.Parts);
            return true;
        }
    }

    private static string Short(string s) => s.Length <= 120 ? s : s.Substring(0, 117) + "...";
}

// The front door of greensutil: is it loaded and ready, which version, and the current game sessions.
using Keen.VRage.Core.Game.Systems;
using SE2Core;

namespace GreensUtil;

/// <summary>
/// greensutil's status, for the plugins that use it.
///
/// A plugin that uses greensutil should wait for <see cref="Ready"/> before it uses any other
/// greensutil class (greensutil installs its game hooks once the engine is up, a few seconds after
/// launch). See README "Waiting for greensutil" for the pattern, including what to do when
/// GreensUtil.dll is missing from the launch line.
/// </summary>
public static class Greens
{
    /// <summary>greensutil's version ("1.0.0.0"). The public API only ever grows, so a plugin built
    /// against an older version keeps working with a newer GreensUtil.dll.</summary>
    public static string Version { get; } = typeof(Greens).Assembly.GetName().Version?.ToString() ?? "0";

    /// <summary>True once the game has loaded GreensUtil.dll as a plugin (its constructor ran).</summary>
    public static bool Loaded { get; internal set; }

    /// <summary>True once greensutil has installed its game hooks: every class is safe to use.</summary>
    public static bool Ready { get; internal set; }

    /// <summary>True when the host-guest link (<see cref="Link"/>) works on this game build. It needs
    /// game calls that only the multiplayer playtest (4.2+) has, so it is false on retail 4.1.</summary>
    public static bool LinkOn => Hooks.Link?.On == true;

    /// <summary>The client world session (what this player sees), or null when no world is loaded.
    /// Refreshed once a second on the engine thread.</summary>
    public static Session? Client => Sessions.Client;

    /// <summary>The server world session in this process: set in single player and when hosting,
    /// null when joined to someone else's game.</summary>
    public static Session? Server => Sessions.Server;

    /// <summary>greensutil's own log (%APPDATA%\SpaceEngineers2\GreensUtil\GreensUtil.log).</summary>
    public static PluginLog Log => PluginLog.For("GreensUtil");
}

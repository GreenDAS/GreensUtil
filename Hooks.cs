// greensutil's game hooks, declared as SE2Core features: if a game update renames something, only
// that feature turns off (with a line in the log) instead of crashing the game.
using SE2Core;

namespace GreensUtil;

/// <summary>Features: the host-guest link (LinkRouter). Player and Grid need no hooks.</summary>
[FeatureDeclarations]
internal static class Hooks
{
    public static Feature? Link;
    private static bool _hadWorld;

    /// <summary>Called once by SE2Core at install time.</summary>
    public static void Declare()
    {
        Link = LinkRouter.Define();
    }

    /// <summary>Engine thread, 1 Hz (from GreensUtilPlugin's pump).</summary>
    public static void Tick()
    {
        var client = Sessions.Client;
        if (client != null)
        {
            _hadWorld = true;
            Player.CaptureLocal(client);
        }
        else if (_hadWorld)
        {
            // World closed: forget every player (ids and plugin data belong to that world).
            _hadWorld = false;
            Player.ForgetAll();
            Log.Write("World closed: players forgotten.");
        }
        Link?.Run(LinkRouter.Tick);
    }
}

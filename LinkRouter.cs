// The game hooks behind Link: greensutil patches the two game calls ONCE and hands each line to the
// Link whose tag it carries. Plugins never use this class directly.
//
// Host <-> guest text over two existing game calls that carry a free string:
//   guest -> host : ScreenOpeningSessionComponent.ReportScreenOpened(clientSession, text)  (public)
//                   host side: prefix on ScreenOpeningSessionComponent.ScreenOpenedByPlayer(text, player)
//   host -> guest : SafeZoneNotificationServerSessionComponent.NotifyClient(server, clientId, text) (private)
//                   guest side: prefix on SafeZonesNotificationSessionComponent.NotifyActionRejected(text)
// Only lines that start with an open Link's prefix ("PE1.<tag>|") are swallowed; everything else goes
// on to the game, and to older plugins that still carry their own PeLink.cs (Harmony runs every prefix).
using System.Reflection;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.UI;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Multiplayer;
using Keen.VRage.Multiplayer.NetworkStories;
using SE2Core;

namespace GreensUtil;

internal static class LinkRouter
{
    public static Feature Feature = null!;
    private static MethodInfo? _notifyClient;   // SafeZoneNotificationServerSessionComponent.NotifyClient (private static)

    /// <summary>Declares the link feature (from Hooks.Declare).</summary>
    public static Feature Define()
    {
        Feature = Feature.Define("Host-guest link", f =>
        {
            f.NeedMethod(typeof(ScreenOpeningSessionComponent), "ReportScreenOpened");
            f.Prefix(typeof(ScreenOpeningSessionComponent), "ScreenOpenedByPlayer", typeof(LinkRouter), nameof(ScreenOpenedPrefix));
            f.Prefix(typeof(Keen.Game2.Client.WorldObjects.SafeZones.SafeZonesNotificationSessionComponent), "NotifyActionRejected", typeof(LinkRouter), nameof(SafeZoneNotifyPrefix));
            _notifyClient = f.NeedMethod(typeof(Keen.Game2.Simulation.WorldObjects.SafeZones.SafeZoneNotificationServerSessionComponent), "NotifyClient") as MethodInfo;
            f.NeedMethod(typeof(IdentitiesSessionComponent), "TryGetClientFromIdentity");
            f.Postfix(typeof(Scene), "Tick", typeof(LinkRouter), nameof(SceneTickPostfix));
        });
        return Feature;
    }

    /// <summary>Engine thread, 1 Hz: every link's hello / timeout housekeeping.</summary>
    public static void Tick()
    {
        var client = Sessions.Client;
        bool hasServer = Sessions.Server != null;
        foreach (var link in Link.All)
            link.Tick(client, hasServer);
    }

    /// <summary>Scene.Tick postfix: the actual sends, on each world's own thread.</summary>
    private static void SceneTickPostfix(Scene __instance) => Feature.Run(() =>
    {
        var client = Sessions.Client;
        if (client != null && ReferenceEquals(__instance, client.Scene))
        {
            foreach (var link in Link.All)
                link.FlushToHost(client);
            return;
        }
        var server = Sessions.Server;
        if (server != null && ReferenceEquals(__instance, server.Scene))
            foreach (var link in Link.All)
                link.FlushToPlayers(server);
    });

    /// <summary>Server thread: send one line to one player. Returns null when sent, else why not.</summary>
    public static string? SendToClient(Session server, IdentityId player, string line, out string clientText)
    {
        clientText = "";
        try
        {
            ClientId? clientId = null;
            foreach (var sc in server.SessionComponents.Components)
                if (sc is IdentitiesSessionComponent ids)
                {
                    clientId = ids.TryGetClientFromIdentity(player);
                    break;
                }
            if (clientId == null)
                return "no connection for that player";
            clientText = clientId.Value.ToString();
            if (_notifyClient?.Invoke(null, new object[] { server, clientId.Value, line }) is NetworkStory story)
                story.SkipWait();
            return null;
        }
        catch (Exception ex)
        {
            return $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    /// <summary>The open link whose prefix this line starts with, or null.</summary>
    private static Link? LinkFor(string? line)
    {
        if (line == null || !line.StartsWith("PE1.", StringComparison.Ordinal))
            return null;
        foreach (var link in Link.All)
            if (line.StartsWith(link.Prefix, StringComparison.Ordinal))
                return link;
        return null;
    }

    /// <summary>Host, server thread: prefix on ScreenOpeningSessionComponent.ScreenOpenedByPlayer.
    /// Swallows (false) only lines for an open link.</summary>
    private static bool ScreenOpenedPrefix(string screenName, IdentityId player)
    {
        bool runOriginal = true;
        Feature.Run(() =>
        {
            var link = LinkFor(screenName);
            if (link == null)
                return;
            runOriginal = false;
            link.ReceiveOnHost(screenName, player);
        });
        return runOriginal;
    }

    /// <summary>Guest, client thread: prefix on SafeZonesNotificationSessionComponent.NotifyActionRejected.
    /// Swallows (no popup) only lines for an open link.</summary>
    private static bool SafeZoneNotifyPrefix(string rejectMessage)
    {
        bool runOriginal = true;
        Feature.Run(() =>
        {
            var link = LinkFor(rejectMessage);
            if (link == null)
                return;
            runOriginal = false;
            link.ReceiveOnGuest(rejectMessage);
        });
        return runOriginal;
    }
}

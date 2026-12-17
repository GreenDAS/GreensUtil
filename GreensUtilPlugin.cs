// Entry point of greensutil. The game creates this class when it loads GreensUtil.dll from its
// -plugins: launch argument, keeps it alive for the whole run, and disposes it on exit.
// GreensUtil.dll must come FIRST in the -plugins: line, before every plugin that uses it.
using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace GreensUtil;

/// <summary>
/// greensutil's plugin class. Other plugins never touch it: they use <see cref="Greens"/>,
/// <see cref="Player"/>, <see cref="Grid"/>, <see cref="Link"/>, <see cref="PluginLog"/> and
/// <see cref="Lookup{T}"/>.
///
/// How it starts up (the same pattern as every GreenDAS plugin):
///   1. The constructor only opens the log and starts a 1-second timer (nothing else is safe yet).
///   2. Each timer tick runs Pump() on a thread-pool thread. Pump waits until the game engine
///      exists, then installs greensutil's Harmony patches once and sets <see cref="Greens.Ready"/>.
///   3. From then on, every second Pump queues one Tick onto the engine thread, which refreshes the
///      game sessions, notes the local player and runs the host-guest link's housekeeping.
///   4. Every Pump also writes every plugin's buffered log lines to disk (<see cref="PluginLog"/>).
/// </summary>
public class GreensUtilPlugin : IPlugin, IDisposable
{
    // Fires Pump() once a second on a background (thread-pool) thread.
    private readonly Timer _timer;
    // True once the Harmony patches have been installed (done only once per run).
    private bool _installed;
    // 1 while a Tick is waiting on the engine thread's queue, so we never queue a second one.
    private int _tickQueued;
    // Set when the game shuts the plugin down; volatile because several threads read it.
    private volatile bool _disposed;

    /// <summary>Called by the game when it loads GreensUtil.dll.</summary>
    public GreensUtilPlugin(PluginHost host)
    {
        // Keep the constructor tiny. The game relaunches itself once at startup, so this runs in
        // a bootstrapper process too, long before the engine or Avalonia exist.
        Log.Init("GreensUtil");
        Log.Write($"greensutil {Greens.Version} loaded.");
        Greens.Loaded = true;
        // First Pump after 1 second (before other plugins' first pumps, which start at 2 s), then every second.
        _timer = new Timer(_ => Pump(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>Runs once a second on a timer thread.</summary>
    private void Pump()
    {
        try
        {
            if (!_disposed && VRageCore.HasValue)
            {
                if (!_installed)
                {
                    _installed = true;
                    try { Feature.InstallAll(new HarmonyLib.Harmony("se2.greensutil")); }
                    catch (Exception ex) { Log.Write($"Install failed: {ex}"); }
                    // Ready even if a feature is OFF: the classes still work, and Greens.LinkOn says
                    // whether the host-guest link could be installed on this game build.
                    Greens.Ready = true;
                    Log.Write($"greensutil ready (host-guest link {(Greens.LinkOn ? "ON" : "OFF")}).");
                }

                // Game state is only safe to touch on the engine thread: queue a 1 Hz tick there.
                if (Interlocked.CompareExchange(ref _tickQueued, 1, 0) == 0)
                {
                    Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() =>
                    {
                        Interlocked.Exchange(ref _tickQueued, 0);
                        if (_disposed)
                            return;
                        try { Sessions.Refresh(); }
                        catch (Exception ex) { Log.Write($"Session refresh failed: {ex.Message}"); }
                        Hooks.Tick();
                    });
                }
            }
        }
        catch (Exception ex)
        {
            // Never let an exception escape a timer thread: it would take the whole game down.
            Log.Write($"Pump error: {ex.Message}");
        }
        // Write every plugin's buffered log lines to disk.
        PluginLog.FlushAll();
    }

    /// <summary>Called by the game on shutdown: stop the timer and close every log.</summary>
    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        PluginLog.CloseAll();
    }
}

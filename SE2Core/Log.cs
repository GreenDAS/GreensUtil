// SE2Core - shared prototype core. VENDORED from the prototype-engineers skill (core\).
//
// LOCAL PATCH (2026-12-15, greensutil only, not from the skill): the skill's Log made a new
// timestamped file every launch (<Short>_<time>_<pid>.log), so logs piled up. Dan's rule: one log per
// plugin, overwritten each session. This Log keeps the same members SE2Core uses (Init, Write, Flush,
// Close, Short, Path) but forwards to greensutil's PluginLog: %APPDATA%\SpaceEngineers2\<Short>\<Short>.log.
// A core update from the skill would overwrite this file: re-apply the patch.
namespace SE2Core;

/// <summary>SE2Core's log, forwarding to <see cref="GreensUtil.PluginLog"/> (one file, overwritten each launch).</summary>
internal static class Log
{
    private static GreensUtil.PluginLog? _log;

    public static string Short { get; private set; } = "Plugin";
    public static string? Path => _log?.Path;

    public static void Init(string shortName)
    {
        Short = shortName;
        _log = GreensUtil.PluginLog.For(shortName);
    }

    /// <summary>Queue a line. Prefixed with the time and [Short] automatically.</summary>
    public static void Write(string message) => (_log ??= GreensUtil.PluginLog.For(Short)).Write(message);

    public static void Flush() => _log?.Flush();

    public static void Close() => _log?.Flush();
}

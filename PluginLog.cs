// One log file per plugin, overwritten each game session (Dan's rule, 2026-12-15: no endless pile of logs).
using System.Collections.Concurrent;

namespace GreensUtil;

/// <summary>
/// A plugin's log: %APPDATA%\SpaceEngineers2\&lt;Name&gt;\&lt;Name&gt;.log.
///
/// - ONE file per plugin. Each game launch starts it empty (the old log is written over), and the
///   old timestamped logs the plugin made before it used greensutil (&lt;Name&gt;_*.log) are deleted.
/// - Any thread may call <see cref="Write"/>: lines are queued and written to disk once a second by
///   greensutil (and on exit), so game threads never wait on the disk.
/// - The game starts twice (a short bootstrapper, then the real game). Both open the same file; the
///   real game, which opens it second, starts it empty again, so the file holds the real run.
///
/// Get a plugin's log with <c>PluginLog.For("MyPlugin")</c>; the same name always gives the same log.
/// Logging is best-effort: if the file can't be opened, lines are dropped and the game carries on.
/// </summary>
public sealed class PluginLog
{
    private static readonly ConcurrentDictionary<string, PluginLog> Logs = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentQueue<string> _queue = new();
    private readonly object _gate = new();
    private StreamWriter? _writer;
    private bool _closed;

    /// <summary>The plugin name this log belongs to (also the folder and file name).</summary>
    public string Name { get; }

    /// <summary>Full path of the log file, or null if it couldn't be opened.</summary>
    public string? Path { get; private set; }

    private PluginLog(string name)
    {
        Name = name;
        Open();
    }

    /// <summary>The log for a plugin, opened (and emptied) the first time it is asked for.</summary>
    /// <param name="pluginName">The plugin's name, e.g. "ThrustProfilerMP". Use only letters, digits, '.', '-' and '_'.</param>
    public static PluginLog For(string pluginName) => Logs.GetOrAdd(pluginName, n => new PluginLog(n));

    /// <summary>Queue one line. It gets the time and [Name] in front, and reaches the file within a second.</summary>
    public void Write(string message) => _queue.Enqueue($"{DateTime.Now:HH:mm:ss.fff} [{Name}] {message}");

    /// <summary>Write this log's queued lines to disk now.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            while (_queue.TryDequeue(out var line))
            {
                try { _writer?.WriteLine(line); }
                catch { }
            }
        }
    }

    private void Open()
    {
        try
        {
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2", Name);
            Directory.CreateDirectory(dir);
            DeleteOldLogs(dir);
            Path = System.IO.Path.Combine(dir, Name + ".log");
            // FileMode.Create empties the old log. FileShare.ReadWrite lets you open the log in an
            // editor while the game runs, and lets the real game reopen it after the bootstrapper.
            var stream = new FileStream(Path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            lock (_gate)
                _writer = new StreamWriter(stream) { AutoFlush = true };
            Write($"Log started (process {Environment.ProcessId}).");
        }
        catch
        {
            _writer = null; // logging is best-effort; never take down the game
        }
    }

    /// <summary>Deletes the timestamped logs (&lt;Name&gt;_&lt;date&gt;_&lt;time&gt;_&lt;pid&gt;.log) that plugins made
    /// before they used greensutil, so the folder holds one log. Files in use are left alone.</summary>
    private void DeleteOldLogs(string dir)
    {
        foreach (var old in Directory.EnumerateFiles(dir, Name + "_*.log"))
        {
            try { File.Delete(old); }
            catch { }
        }
    }

    private void Close()
    {
        Flush();
        lock (_gate)
        {
            if (_closed)
                return;
            _closed = true;
            try { _writer?.Dispose(); } catch { }
            _writer = null;
        }
    }

    /// <summary>greensutil's pump: write every plugin's queued lines.</summary>
    internal static void FlushAll()
    {
        foreach (var log in Logs.Values)
            log.Flush();
    }

    /// <summary>Game shutdown: write and close every log.</summary>
    internal static void CloseAll()
    {
        foreach (var log in Logs.Values)
            log.Close();
    }
}

// Finding something by the game's id, with Dan's retry rule built in.
namespace GreensUtil;

/// <summary>
/// One "find X" job that follows Dan's ID rule (2026-12-14): look it up by the game's own id; when
/// that fails, try again (call <see cref="Try"/> again, e.g. once a second), up to
/// <see cref="MaxTries"/> times in a row; log EVERY failed try with its reason; after the last one,
/// stop and show <see cref="StatusMessage"/> to the player. Never fall back to matching by name or
/// position unless the game build has no id lookup for it.
///
/// Example (on a tick):
/// <code>
/// _find ??= new Lookup&lt;Grid&gt;("grid 'Rover'", log);
/// var grid = _find.Try(() =&gt; (Grid.FromTerminalId(server, id, out var why), why));
/// if (_find.GaveUp) ShowStatus(_find.StatusMessage);
/// </code>
/// </summary>
/// <typeparam name="T">What is being looked up (a <see cref="Grid"/>, a <see cref="Player"/>, an entity...).</typeparam>
public sealed class Lookup<T> where T : class
{
    private readonly PluginLog _log;

    /// <summary>What is being looked for, in words, for the log and the status message ("grid 'Rover'").</summary>
    public string What { get; }

    /// <summary>How many failed tries in a row before giving up (Dan's rule: 5).</summary>
    public int MaxTries { get; }

    /// <summary>Failed tries so far.</summary>
    public int Failures { get; private set; }

    /// <summary>The reason the last try failed, or null.</summary>
    public string? LastReason { get; private set; }

    /// <summary>What was found, once a try succeeded.</summary>
    public T? Result { get; private set; }

    /// <summary>True after <see cref="MaxTries"/> failed tries: stop trying and show <see cref="StatusMessage"/>.</summary>
    public bool GaveUp => Result == null && Failures >= MaxTries;

    /// <summary>The message to show the player after giving up ("Couldn't find grid 'Rover'").</summary>
    public string StatusMessage => $"Couldn't find {What}";

    /// <summary>Starts a lookup.</summary>
    /// <param name="what">What is being looked for, in words.</param>
    /// <param name="log">The plugin's log; every failed try is written there.</param>
    /// <param name="maxTries">Failed tries before giving up (default 5, Dan's rule).</param>
    public Lookup(string what, PluginLog log, int maxTries = 5)
    {
        What = what;
        _log = log;
        MaxTries = Math.Max(1, maxTries);
    }

    /// <summary>
    /// One try. Returns what was found (and keeps returning it without trying again), or null.
    /// After giving up it returns null without calling <paramref name="attempt"/>.
    /// </summary>
    /// <param name="attempt">The id lookup: returns (found thing or null, reason it wasn't found).</param>
    public T? Try(Func<(T? Found, string Why)> attempt)
    {
        if (Result != null || GaveUp)
            return Result;
        T? found;
        string why;
        try { (found, why) = attempt(); }
        catch (Exception ex) { found = null; why = $"the lookup threw {ex.GetType().Name}: {ex.Message}"; }
        if (found != null)
        {
            Result = found;
            if (Failures > 0)
                _log.Write($"Found {What} on try {Failures + 1}.");
            return found;
        }
        Failures++;
        LastReason = string.IsNullOrEmpty(why) ? "no reason given" : why;
        _log.Write($"{What} not found, try {Failures} of {MaxTries}: {LastReason}." +
                   (Failures < MaxTries ? " Trying again." : $" Giving up: \"{StatusMessage}\"."));
        return null;
    }

    /// <summary>Forget the result and the failures, to look again from scratch (e.g. the thing was removed).</summary>
    public void Reset()
    {
        Result = null;
        Failures = 0;
        LastReason = null;
    }
}

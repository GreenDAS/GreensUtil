// Whether the host of the current world runs a given plugin, as a guest sees it.
namespace GreensUtil;

/// <summary>Guest side of a <see cref="Link"/>: does the host run this plugin?</summary>
public enum HostState
{
    /// <summary>Still asking (or no world loaded).</summary>
    Unknown,
    /// <summary>The host answered: it runs the plugin, so requests to it will be answered.</summary>
    Yes,
    /// <summary>The host never answered: it doesn't run the plugin. A later answer still turns this to Yes.</summary>
    No,
}

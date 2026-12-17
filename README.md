# greensutil

Shared helper plugin for Space Engineers 2 plugins, by GreenDAS. It holds the classes every plugin
needs, so plugins don't each carry their own copy:

| Class | File | What it is |
|---|---|---|
| `Greens` | Greens.cs | greensutil's status: `Loaded`, `Ready`, `Version`, `LinkOn`, the current `Client` / `Server` sessions |
| `Player` | Player.cs | One object per game player, keyed by the game's player id (`IdentityId`). Live character / seat / connection, plus per-plugin data |
| `Grid` | Grid.cs | One object per grid, found by entity, terminal id or seat. Name, blocks, thrusters, PCU, empty and total mass; IsLoaded, AirDensity, WaterSubmersion (1.1.0) |
| `Link` | Link.cs | A plugin's host <-> guest message channel (multiplayer playtest) |
| `PluginLog` | PluginLog.cs | One log file per plugin, written over each launch |
| `Thruster` | Thruster.cs | One thruster block: rated thrust, working, thrust its power allows now, available thrust at an air density, the game's thrust-class efficiency (1.1.0) |
| `TerminalIds` | TerminalIds.cs | Server: terminal (Control Panel) id to the game entity behind it, any kind of block or grid (1.1.0) |
| `ServerCopy` | ServerCopy.cs | Single player / host: the server world's copy of a client entity (your seat, your character, a block), by the game's own pairing (1.2.0) |
| `Lookup<T>` | Lookup.cs | "Find X by id" with retries: 5 tries, every failure logged, then a status message |
| `HostState` | HostState.cs | Does the host run this plugin? Unknown / Yes / No |

Every public class and member has XML comments. `GreensUtil.xml` ships next to `GreensUtil.dll`,
so your editor shows them when you reference the DLL.

## Installing (players)

Download: [GreensUtil.zip](https://github.com/GreenDAS/GreensUtil/releases/latest/download/GreensUtil.zip) (latest release). Not tested in game yet.

greensutil is a plugin itself. Put `GreensUtil.dll` **first** in the game's `-plugins:` launch
option, before every plugin that uses it:

```
-plugins:"C:\...\GreensUtil.dll;C:\...\ThrustProfilerMP.dll"
```

Every GreenDAS plugin release zip also carries `GreensUtil.dll`, so you always have a copy. If you
use the SE2 Plugin Hub, it puts greensutil first in the line for you (see its `load-first.txt`).

This build targets the **multiplayer playtest** (4.2). The host-guest link needs game calls only
the playtest has.

## Using greensutil in your own plugin (modders)

1. Reference the DLL in your `.csproj`, without copying it into your output (players load the one
   copy from the launch line):

   ```xml
   <Reference Include="GreensUtil">
     <HintPath>path\to\GreensUtil.dll</HintPath>
     <Private>false</Private>
   </Reference>
   ```

2. Wait for greensutil before using it (see below).
3. Use the classes:

   ```csharp
   using GreensUtil;

   var log = PluginLog.For("MyPlugin");          // %APPDATA%\SpaceEngineers2\MyPlugin\MyPlugin.log
   log.Write("Hello");

   var me = Player.Local;                          // the player at this computer
   var grid = Grid.FromLocalSeat(Greens.Client!, out var why);   // client thread
   log.Write(grid != null ? $"{grid}: {grid.BlockCount} blocks, {grid.EmptyMassKg:0} kg empty" : why);

   var link = Link.Open("MP", "MyPlugin", "1.0.0", log);   // tag must be unique among plugins
   link.HostReceived += (player, kind, payload) => player.Send(link, "rep", "hi " + payload);
   link.GuestReceived += (kind, payload) => log.Write($"host says {kind}: {payload}");
   link.SendToHost("req", "hello from the guest");
   ```

### Rules greensutil follows (and your plugin should too)

- Find players, grids and blocks by the game's own ids. Name, position or "nearest" matching only
  where the game build has no id lookup.
- When an id lookup fails, try again, up to 5 times, logging every failed try with its reason, then
  show a status message. `Lookup<T>` does this for you.
- Read entities on the thread of the scene they belong to (client scene tick for client copies,
  server scene tick for server copies).

### Waiting for greensutil

The game loads plugins in launch-line order and greensutil installs its hooks a second or so after
the engine starts. Two things can go wrong: greensutil isn't in the launch line at all, or it isn't
ready yet. Check both from your plugin's pump before you touch any greensutil class. Keep the check
in its own method that is never inlined, so a missing GreensUtil.dll throws inside your try/catch
instead of when your pump is compiled:

```csharp
using System.Runtime.CompilerServices;

private int _greensTries;
private bool _greensMissing;

/// True once greensutil is loaded and ready. Tries up to 5 times (once a second), logging each miss,
/// then stays false and logs that greensutil is missing.
private bool GreensReady()
{
    if (_greensMissing) return false;
    try
    {
        if (GreensReadyCore()) return true;
        if (!GreensLoadedCore() && ++_greensTries >= 5)
        {
            _greensMissing = true;
            MyLog("greensutil isn't loaded: put GreensUtil.dll first in the -plugins: line.");
        }
        return false;
    }
    catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or TypeLoadException)
    {
        MyLog($"greensutil not found, try {++_greensTries} of 5: {ex.GetType().Name}");
        if (_greensTries >= 5) _greensMissing = true;
        return false;
    }
}

[MethodImpl(MethodImplOptions.NoInlining)] private static bool GreensReadyCore() => GreensUtil.Greens.Ready;
[MethodImpl(MethodImplOptions.NoInlining)] private static bool GreensLoadedCore() => GreensUtil.Greens.Loaded;
```

Only count the 5 tries once the engine is up (greensutil itself waits for that too).

### Versions

greensutil's public API only ever grows: nothing public is renamed, changed or removed. A plugin
built against an older GreensUtil.dll keeps working with a newer one. `Greens.Version` and the log
say which version is running.

## Building

`dotnet build -c Release`. The project finds the game through `Game2Dir.local.props` (not
committed) or Steam. For the playtest:
`dotnet build -c Release -p:Game2Dir="<...>\SpaceEngineers2Playtest\Game2"`.

`publish-release.ps1 -Version <x.y.z>` publishes a GitHub release (`-ZipOnly` only makes `dist\GreensUtil.zip`) with GreensUtil.dll, GreensUtil.xml, 0Harmony.dll and the
licences.

## Credits and licence

MIT licence (see LICENSE). Built with Keen Software House's SE2 prototype skill (SE2Core, MIT, see
THIRD-PARTY-NOTICES.txt) and Harmony (MIT). Space Engineers 2 is by Keen Software House; this is an
unofficial, modified-game plugin. Plugins may be shared on GitHub, not on Steam Workshop or mod.io.

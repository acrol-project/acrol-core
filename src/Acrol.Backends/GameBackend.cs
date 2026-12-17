using Acrol.Core.Model;

namespace Acrol.Backends;

/// <summary>
/// What a backend has to say about its game. Finding the game, reading the stations, asking the player, the permission
/// from Windows, the record of what is installed, status and the command line are the same for every game, and are here.
/// </summary>
public abstract class GameBackend
{
    /// <summary>The word after "acrol", such as "gta5". The program is named "acrol-" and this.</summary>
    public abstract string Command { get; }

    /// <summary>All games together, such as "GTA V".</summary>
    public abstract string Family { get; }

    /// <summary>Must always be visible to the player.</summary>
    public abstract string Warning { get; }

    /// <summary>The most usual one first.</summary>
    public abstract IReadOnlyList<Game> Games { get; }

    /// <summary>Options that only this backend has.</summary>
    public virtual IReadOnlyList<BackendOption> Options => [];

    /// <summary>Gets ready for one command. Must not change anything.</summary>
    /// <param name="game">One of <see cref="Games"/>.</param>
    /// <param name="folder">Null when there is none: the game was not found, or is not needed.</param>
    /// <param name="options">The values of <see cref="Options"/> that were given, empty for an option without a value.</param>
    public abstract GameTarget Open(Game game, string? folder, string stationsFolder, IReadOnlyDictionary<string, string> options);
}

/// <param name="Name">Such as "--tool".</param>
/// <param name="Value">What to call its value in the help, such as "file", or null when it has none.</param>
/// <param name="OnlySync">Whether the other commands refuse it.</param>
public sealed record BackendOption(string Name, string? Value, string Help, bool OnlySync = false);

/// <summary>One game during one command: what the stations become in it, and which files have to change.</summary>
public abstract class GameTarget
{
    /// <summary>What was installed earlier. Kept in <see cref="RecordFile"/>.</summary>
    public abstract InstallRecord Record { get; }

    public abstract string RecordFile { get; }

    /// <summary>The last usable place for a station. Places beyond it in the record count as damaged.</summary>
    public abstract int HighestPlace { get; }

    // Compiling. Needs no game folder.

    /// <summary>Translates a station into the game's terms.</summary>
    /// <param name="note">Takes what the game cannot do as the pack asks.</param>
    public abstract void Add(string packFile, StationPack pack, int place, Action<string> note);

    /// <summary>What to warn of with this many stations, or null.</summary>
    public virtual string? Crowded(int stations) => null;

    /// <summary>Writes all added stations to one file.</summary>
    public abstract void Write(string file);

    /// <summary>What to say when the stations were only written to a file.</summary>
    public virtual string OutputNote => "The game folder was not touched.";

    // Everything from here on is used only with a game folder.

    /// <summary>The files that installing writes, all in the game's mods folder. Tells whether Windows allows it.</summary>
    public abstract IReadOnlyList<string> Files { get; }

    public abstract bool IsInstalled { get; }

    /// <summary>What would keep the stations from showing up in the game, for people. Looks only, changes nothing.</summary>
    public virtual IEnumerable<string> Missing() => [];

    /// <summary>How many steps <see cref="PlanInstall"/> has. Needed before there is a plan, to show progress.</summary>
    public abstract int InstallSteps { get; }

    /// <summary>Works out what has to change. Must not change anything; only the steps do.</summary>
    /// <param name="compiled">Where the compiled stations will be when the steps run.</param>
    public abstract ChangePlan PlanInstall(string compiled);

    /// <summary>The same for taking out everything of ours. No changes means that there is nothing of ours.</summary>
    public abstract ChangePlan PlanRemoval();

    /// <summary>What is wrong with the installation. Looks only, changes nothing.</summary>
    /// <param name="places">Of the stations that should be in the game.</param>
    public abstract IReadOnlyList<SetupProblem> Problems(IEnumerable<int> places);

    /// <summary>What the game needs, besides being there. Looks only, changes nothing.</summary>
    public abstract IReadOnlyList<SetupCheck> Checks(IReadOnlyList<SetupProblem> problems);
}

/// <param name="Changes">What the player is asked about: every file that the steps write or delete. Must be in the game's mods folder.</param>
/// <param name="Steps">What is done after a yes, in this order.</param>
/// <param name="Closing">What to say afterwards.</param>
public sealed record ChangePlan(IReadOnlyList<PlannedChange> Changes, IReadOnlyList<ChangeStep> Steps, IReadOnlyList<string> Closing);

/// <param name="Text">What is happening, while it is.</param>
public sealed record ChangeStep(string Text, Action Run);

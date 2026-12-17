using System.Diagnostics;

namespace Acrol.Backends;

/// <summary>A game, or one edition of it when the editions are installed separately.</summary>
public abstract class Game
{
    /// <summary>For --edition, and in file names.</summary>
    public required string Id { get; init; }

    public required string Name { get; init; }

    /// <summary>The file that tells the game's folder from any other, and the program that must not run during changes.</summary>
    public required string Executable { get; init; }

    /// <summary>The only folder inside the game's in which anything is ever written.</summary>
    public virtual string ModsFolderName => "mods";

    /// <summary>The folder where a launcher says that the game is, or null. It need not be right.</summary>
    public abstract string? RegisteredFolder();

    public void CheckNotRunning()
    {
        if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Executable)).Length > 0) throw new BackendException("The game is running. Close it and try again.", "game-running");
    }
}

/// <summary>A game that is really there.</summary>
public sealed record FoundGame(Game Game, string Folder)
{
    public string ModsFolder => Path.Combine(Folder, Game.ModsFolderName);

    /// <param name="family">What to call the games together, when none was asked for.</param>
    /// <param name="folder">The game folder, or null to look for the game.</param>
    /// <param name="wanted">The wanted game. When null, the folder decides, or else the first game that is installed.</param>
    /// <param name="registered">For tests: instead of what the launcher says.</param>
    public static FoundGame Find(IReadOnlyList<Game> games, string family, string? folder, Game? wanted, Func<Game, string?>? registered = null)
    {
        if (wanted != null) games = [wanted];
        foreach (Game g in games)
            if ((folder ?? (registered == null ? g.RegisteredFolder() : registered(g))) is { Length: > 0 } f && File.Exists(Path.Combine(f, g.Executable)))
                return new FoundGame(g, Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)));
        throw new BackendException(folder != null
            ? $"\"{Path.GetFullPath(folder)}\" does not contain {string.Join(" or ", games.Select(g => g.Executable))}."
            : $"{wanted?.Name ?? family} was not found. Pass its folder with --game.", "game-not-found");
    }
}

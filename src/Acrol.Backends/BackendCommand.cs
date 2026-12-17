namespace Acrol.Backends;

/// <summary>What sync, uninstall and status have in common.</summary>
public abstract class BackendCommand(GameBackend backend)
{
    public static string DefaultStationsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ACROL", "stations");

    protected GameBackend Backend => backend;

    public string StationsFolder { get; init; } = DefaultStationsFolder;
    public string? GameFolder { get; init; }

    /// <summary>Null to let the game folder decide, or what is installed.</summary>
    public Game? Game { get; init; }

    /// <summary>The backend's own options.</summary>
    public IReadOnlyDictionary<string, string> Options { get; init; } = new Dictionary<string, string>();

    protected FoundGame Find() => FoundGame.Find(backend.Games, backend.Family, GameFolder, Game);

    protected GameTarget Open(Game game, string? folder) => backend.Open(game, folder, StationsFolder, Options);
}

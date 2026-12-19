using Acrol.Core.Model;

namespace Acrol.Backends;

/// <summary>Tells which stations are in the game, and what has to be done for everything to work. Changes nothing.</summary>
public sealed class StatusCommand(GameBackend backend, TextWriter output) : BackendCommand(backend)
{
    /// <summary>Prints the report for people, and returns whether nothing has to be done.</summary>
    public bool Run()
    {
        FoundGame game = Find();
        GameTarget target = Open(game.Game, game.Folder);
        StatusReport report = Report(game.Game, game.Folder, target);
        output.WriteLine($"Game:     {game.Game.Name}, {game.Folder}");
        output.WriteLine($"Stations: {StationsFolder}");
        output.WriteLine();

        foreach (StationStatus s in report.Stations)
            output.WriteLine($"  {s.Place?.ToString() ?? "+",2}. {s.Name}: " + s.State switch
            {
                StationState.Removed => "in the game, but there is no usable pack for it in the stations folder",
                StationState.Unknown => "in the game; not known whether its pack changed since",
                StationState.Changed => "changed since the last sync",
                StationState.Current => "in the game, up to date",
                _ => "new, not in the game yet"
            });
        if (report.Stations.Count == 0) output.WriteLine("  No stations.");

        List<string> problems = [.. report.BrokenPacks.Select(p => p.Message), .. report.Installed ? target.Missing() : [], .. report.Problems.Select(p => p.Message)];
        if (problems.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Problems:");
            foreach (string p in problems) output.WriteLine("  - " + p);
        }
        output.WriteLine();
        string command = "acrol " + Backend.Command, edition = game.Game == Backend.Games[0] ? "" : " --edition " + game.Game.Id;
        string option = edition + (report.Problems.Select(p => p.SyncOption).FirstOrDefault(o => o != null) is { } o ? " " + o : "");
        if (report.BrokenPacks.Count > 0) output.WriteLine($"Fix or remove the packs named above, then run: {command} sync{edition}");
        else if (report.Installed && report.Stations.All(s => s.File == null)) output.WriteLine($"To take ACROL out of the game, run: {command} uninstall{edition}");
        else if (report.NeedsSync) output.WriteLine($"To bring the game up to date, close it and run: {command} sync{option}");
        else if (!report.Installed) output.WriteLine("ACROL is not installed in this game.");
        else if (problems.Count == 0) output.WriteLine("Everything is up to date.");
        return !report.NeedsSync && problems.Count == 0;
    }

    /// <summary>The same for programs. A game that cannot be found is one of the checks here, not an error.</summary>
    public StatusReport Report()
    {
        FoundGame game;
        try
        {
            game = Find();
        }
        catch (BackendException e) when (e.Code == "game-not-found")
        {
            Game missing = Game ?? Backend.Games[0];
            return Report(missing, null, Open(missing, null), e.Message);
        }
        return Report(game.Game, game.Folder, Open(game.Game, game.Folder));
    }

    private StatusReport Report(Game game, string? gameFolder, GameTarget target, string? notFound = null)
    {
        InstallRecord record = target.Record;
        PackFolder folder = PackFolder.Read(StationsFolder);
        bool installed = gameFolder != null && target.IsInstalled;

        var packs = folder.Packs.ToDictionary(p => p.Pack.Id);
        Dictionary<string, InstalledStation> inGame = installed ? record.Installed ?? FromPlaces(record) : [];
        var stations = new List<StationStatus>();
        foreach ((string id, InstalledStation station) in inGame.OrderBy(s => s.Value.Place))
        {
            bool found = packs.TryGetValue(id, out (string Path, StationPack Pack) pack);
            StationState now =
                !found ? StationState.Removed
                : station.ContentHash == null ? StationState.Unknown
                : station.ContentHash != pack.Pack.Build!.ContentHash ? StationState.Changed
                : StationState.Current;
            stations.Add(new StationStatus(id, (found ? pack.Pack.Name : station.Name) ?? id, now, station.Place, found ? pack.Path : null));
        }
        stations.AddRange(folder.Packs.Where(p => !inGame.ContainsKey(p.Pack.Id)).OrderBy(p => p.Pack.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => new StationStatus(p.Pack.Id, p.Pack.Name, StationState.New, null, p.Path)));

        IReadOnlyList<SetupProblem> problems = installed ? target.Problems(inGame.Values.Select(s => s.Place)) : [];
        var checks = new List<SetupCheck>
        {
            new("game", "The game", gameFolder != null, true, gameFolder ?? (GameFolder == null ? $"{game.Name} was not found." : notFound!),
                new SetupOption("--game", "Choose folder", null), [], gameFolder == null ? $"Choose the folder that contains {game.Executable}." : null)
        };
        if (gameFolder != null) checks.AddRange(target.Checks(problems));

        return new StatusReport(game.Name, Backend.Warning, gameFolder, StationsFolder, installed,
            problems.Count > 0 || stations.Any(s => s.State != StationState.Current), stations, folder.Broken, checks, problems);
    }

    /// <summary>Earlier versions of sync remembered only the places.</summary>
    private static Dictionary<string, InstalledStation> FromPlaces(InstallRecord record) => record.Places.ToDictionary(p => p.Key, p => new InstalledStation(p.Value, null, null));
}

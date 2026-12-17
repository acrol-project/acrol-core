using Acrol.Backends;
using Acrol.Core.Model;

namespace Acrol.Core.Tests;

/// <summary>
/// A backend for a game that does not exist: its stations are lines in a text file, and a list names that file. Shows
/// what a backend has to bring, and that nothing in Acrol.Backends depends on a real game.
/// </summary>
internal sealed class MadeUpGame : GameBackend
{
    internal sealed class Edition : Game
    {
        public string? At { get; set; }
        public override string? RegisteredFolder() => At;
    }

    public static readonly Edition First = new() { Id = "first", Name = "Made Up", Executable = "acrol-made-up.exe" };
    public static readonly Edition Second = new() { Id = "second", Name = "Made Up 2", Executable = "acrol-made-up-2.exe" };

    public MadeUpGame(string folder, Edition? edition = null)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, (edition ?? First).Executable), "game");
        File.WriteAllText(Original, "original");
    }

    public string Folder { get; }
    public string Original => Path.Combine(Folder, "list.txt");
    public string List => Path.Combine(Folder, "mods", "list.txt");
    public string Pack => Path.Combine(Folder, "mods", "radio", "stations.txt");

    /// <summary>A backend that does not keep its promise.</summary>
    public string? AlsoChanges { get; init; }

    public override string Command => "made-up";
    public override string Family => "Made Up";
    public override string Warning => "Offline only.";
    public override IReadOnlyList<Game> Games => [First, Second];
    public override IReadOnlyList<BackendOption> Options => [new("--color", "name", "Any color."), new("--twice", null, "write everything twice.", OnlySync: true)];
    public override GameTarget Open(Game game, string? folder, string stationsFolder, IReadOnlyDictionary<string, string> options) =>
        new Target(this, folder, Path.Combine(stationsFolder, $"made-up-{game.Id}.json"), options);

    public sealed class ColorRecord : InstallRecord
    {
        public string? Color { get; set; }
    }

    private sealed class Target(MadeUpGame game, string? folder, string recordFile, IReadOnlyDictionary<string, string> options) : GameTarget
    {
        private readonly ColorRecord _record = InstallRecord.Load<ColorRecord>(recordFile);
        private readonly List<string> _lines = [];

        public override InstallRecord Record => _record;
        public override string RecordFile => recordFile;
        public override int HighestPlace => 9;

        public override void Add(string packFile, StationPack pack, int place, Action<string> note)
        {
            _lines.Add($"{place} {pack.Id}");
            if (pack.Tracks.Count > 1) note("only the first song plays.");
        }

        public override string? Crowded(int stations) => stations > 2 ? "That is a lot." : null;
        public override void Write(string file) => File.WriteAllLines(file, options.ContainsKey("--twice") ? [.. _lines, .. _lines] : _lines);

        public override IReadOnlyList<string> Files => [game.Pack, game.List];
        public override bool IsInstalled => folder != null && File.Exists(game.Pack);
        public override IEnumerable<string> Missing() => File.Exists(Path.Combine(game.Folder, "loader.dll")) ? [] : ["There is no loader."];
        public override int InstallSteps => 2;

        public override ChangePlan PlanInstall(string compiled)
        {
            var changes = new List<PlannedChange> { new(game.Pack, "your stations"), new(game.List, "their names") };
            if (game.AlsoChanges != null) changes.Add(new(game.AlsoChanges, "more"));
            return new ChangePlan(changes,
            [
                new("Copying", () =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(game.Pack)!);
                    File.Copy(compiled, game.Pack, overwrite: true);
                }),
                new("Listing", () =>
                {
                    File.WriteAllText(game.List, "acrol");
                    _record.Color = options.GetValueOrDefault("--color") ?? _record.Color;
                })
            ], ["Done. Have fun."]);
        }

        public override ChangePlan PlanRemoval() => !IsInstalled ? new ChangePlan([], [], []) :
            new ChangePlan([new(game.Pack, "your stations")], [new("Removing", () => File.Delete(game.Pack))], ["Gone."]);

        public override IReadOnlyList<SetupProblem> Problems(IEnumerable<int> places) => File.Exists(game.List) ? [] : [new("no-list", "The list is gone.", "--twice")];
        public override IReadOnlyList<SetupCheck> Checks(IReadOnlyList<SetupProblem> problems) => [new("loader", "Loader", !Missing().Any(), false, "It loads.", null, [])];
    }
}

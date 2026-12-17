using System.Reflection;

namespace Acrol.Backends;

/// <summary>The command line of a backend. Its Program.cs only has to call this.</summary>
public sealed class BackendProgram(GameBackend backend, TextReader input, TextWriter output, TextWriter errors)
{
    private static readonly string[] WithValue = ["--stations", "--game", "--edition", "--output"], WithoutValue = ["--dry-run", "--yes", "--json"];

    /// <returns>The exit code: 0 done, 1 not done, 2 wrong usage.</returns>
    public static int Run(GameBackend backend, string[] args) => new BackendProgram(backend, Console.In, Console.Out, Console.Error).Run(args);

    public int Run(string[] args) => args switch
    {
        ["sync", .. var rest] when Read(rest) is { } o => Execute(o, c => c.Run()),
        ["uninstall", .. var rest] when Read(rest) is { } o && !o.ContainsKey("--output") && !OnlySync(o) => Execute(o, c => c.Uninstall()),
        ["status", .. var rest] when Read(rest) is { } o && !new[] { "--output", "--dry-run", "--yes" }.Any(o.ContainsKey) && !OnlySync(o) => Status(o),
        ["games"] or ["games", "--json"] => Games(args.Length > 1),
        [ModsPermission.Command, "--game", var folder, "--edition", var id, "--user", var user] when Find(id) is { } game => Permit(folder, game, user),
        [] or ["--help"] or ["-h"] => Help(output, 0),
        _ => Help(errors, 2)
    };

    private Game? Find(string id) => backend.Games.FirstOrDefault(g => g.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private bool OnlySync(Dictionary<string, string> options) => backend.Options.Any(o => o.OnlySync && options.ContainsKey(o.Name));

    private Dictionary<string, string>? Read(string[] options)
    {
        var result = new Dictionary<string, string>();
        for (int i = 0; i < options.Length; i++)
        {
            string name = options[i], value = "";
            BackendOption? own = backend.Options.FirstOrDefault(o => o.Name == name);
            if (own?.Value != null || WithValue.Contains(name))
            {
                if (++i == options.Length) return null;
                value = options[i];
                if (name == "--edition" && Find(value) == null) return null;
            }
            else if (own == null && !WithoutValue.Contains(name)) return null;
            if (!result.TryAdd(name, value)) return null;
        }
        return result;
    }

    private Game? Wanted(Dictionary<string, string> options) => options.TryGetValue("--edition", out string? id) ? Find(id) : null;

    private Dictionary<string, string> Own(Dictionary<string, string> options) =>
        options.Where(o => backend.Options.Any(b => b.Name == o.Key)).ToDictionary(o => o.Key, o => o.Value);

    // Started as administrator by sync and uninstall, or by the program that runs them. See ModsPermission.
    private int Permit(string folder, Game game, string user) => Guard(() =>
    {
        if (!OperatingSystem.IsWindows()) return false;
        ModsPermission.Give(FoundGame.Find(backend.Games, backend.Family, folder, game).ModsFolder, user);
        return true;
    });

    private int Games(bool json)
    {
        var report = new GamesReport([.. backend.Games.Select(g => new GameInfo(g.Id, g.Name, Installed(g)))]);
        if (json) new JsonOutput(output).Write(report);
        else foreach (GameInfo g in report.Games) output.WriteLine($"{g.Id,-10}{g.Name,-16}{g.Folder ?? "not found"}");
        return 0;
    }

    private string? Installed(Game game)
    {
        try { return FoundGame.Find(backend.Games, backend.Family, null, game).Folder; }
        catch (BackendException) { return null; }
    }

    private int Status(Dictionary<string, string> options)
    {
        var command = new StatusCommand(backend, output)
        {
            StationsFolder = options.GetValueOrDefault("--stations") ?? BackendCommand.DefaultStationsFolder,
            GameFolder = options.GetValueOrDefault("--game"),
            Game = Wanted(options),
            Options = Own(options)
        };
        if (!options.ContainsKey("--json")) return Guard(command.Run);
        var json = new JsonOutput(output);
        return Guard(() =>
        {
            json.Write(command.Report());
            return true;
        }, json);
    }

    private int Execute(Dictionary<string, string> options, Func<SyncCommand, bool> run)
    {
        bool Confirm(string question)
        {
            if (options.ContainsKey("--yes")) return true;
            output.Write(question + " [y/N] ");
            return input.ReadLine()?.Trim().ToLowerInvariant() is "y" or "yes";
        }

        JsonOutput? json = options.ContainsKey("--json") ? new JsonOutput(output) : null;
        bool Ask(Question question)
        {
            json!.Write(question);
            return options.ContainsKey("--yes") || input.ReadLine()?.Trim() == "yes";
        }

        var command = new SyncCommand(backend, json?.Log() ?? output, Confirm)
        {
            StationsFolder = options.GetValueOrDefault("--stations") ?? BackendCommand.DefaultStationsFolder,
            GameFolder = options.GetValueOrDefault("--game"),
            Game = Wanted(options),
            Options = Own(options),
            OutputFile = options.GetValueOrDefault("--output"),
            DryRun = options.ContainsKey("--dry-run"),
            Ask = json == null ? null : Ask,
            Progress = json == null ? null : (done, total, text) => json.Write(new { type = "progress", done, total, text })
        };
        return Guard(() =>
        {
            bool done = run(command);
            json?.Write(new { type = "result", done });
            return done;
        }, json);
    }

    private int Guard(Func<bool> run, JsonOutput? json = null)
    {
        try
        {
            return run() ? 0 : 1;
        }
        catch (Exception e) when (e is BackendException or IOException or UnauthorizedAccessException)
        {
            if (json != null) json.Error(e);
            else errors.WriteLine(e.Message);
            return 1;
        }
    }

    private int Help(TextWriter to, int exitCode)
    {
        string name = "acrol " + backend.Command, ids = string.Join(" or ", backend.Games.Select(g => g.Id));
        string version = backend.GetType().Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        void Line(string left, string text) => to.WriteLine($"  {left,-27}{text}");
        void Option(string option, string? value, string text) => Line("    " + option + (value == null ? "" : $" <{value}>"), text);

        to.WriteLine($"acrol-{backend.Command} {version} ({string.Join(", ", backend.Games.Select(g => g.Name))})");
        to.WriteLine(backend.Warning);
        to.WriteLine();
        Line(name + " sync", "Compile your stations and install them in the game, after asking.");
        Line(name + " status", "Show which stations are in the game and what needs doing. Changes nothing.");
        Line(name + " uninstall", "Take ACROL out of the game, after asking. Your station files stay.");
        Line(name + " games", $"Show whether {(backend.Games.Count == 1 ? "the game is" : "these games are")} on this computer.");
        to.WriteLine();
        Option("--stations", "folder", @"Where your .radiopack files are. Default: Documents\ACROL\stations.");
        Option("--game", "folder", "The game folder. Default: found through the game's launcher.");
        Option("--edition", "name", $"{ids}. Default: what is in the game folder, or else the first of these that is installed.");
        foreach (BackendOption o in backend.Options) Option(o.Name, o.Value, (o.OnlySync ? "Only for sync: " : "") + o.Help);
        Option("--dry-run", null, "Show what would happen and write nothing.");
        Option("--output", "file", "Only for sync: write the compiled stations to a file and leave the game alone.");
        Option("--yes", null, "Do not ask.");
        Option("--json", null, "For programs: print JSON instead of text.");
        to.WriteLine();
        to.WriteLine($"status takes only {string.Join(", ", ["--stations", "--game", "--edition", .. backend.Options.Where(o => !o.OnlySync).Select(o => o.Name)])} and --json.");
        to.WriteLine("Exit code: 0 done (status: nothing to do), 1 not done, 2 wrong usage.");
        return exitCode;
    }
}

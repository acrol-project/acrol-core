using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Acrol.Backends;

namespace Acrol.Core.Tests;

public sealed class BackendTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "acrol-backend-tests-" + Guid.NewGuid().ToString("N"));
    private readonly MadeUpGame _game;
    private string Stations => Path.Combine(_root, "stations");

    public BackendTests()
    {
        Directory.CreateDirectory(Stations);
        _game = new MadeUpGame(Path.Combine(_root, "game"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string WritePack(string id, int songs = 1, char hash = '0', string? fileName = null)
    {
        string file = Path.Combine(Stations, (fileName ?? id) + ".radiopack");
        File.Delete(file);
        using ZipArchive zip = ZipFile.Open(file, ZipArchiveMode.Create);
        void Add(string name, string text)
        {
            using Stream s = zip.CreateEntry(name).Open();
            s.Write(Encoding.UTF8.GetBytes(text));
        }
        string tracks = string.Join(", ", Enumerable.Range(1, songs).Select(i => $$"""{ "id": "s{{i}}", "file": "{{i}}.ogg", "title": "T", "artist": "A", "durationMs": 4000, "loudnessLufs": -16, "truePeakDb": -9 }"""));
        Add("station.json", $$"""
            { "specVersion": "1.0", "id": "{{id}}", "name": "Station {{id}}", "tracks": [ {{tracks}} ], "logo": "logo.png",
              "build": { "tool": "test", "toolVersion": "1", "date": "2026-01-01T00:00:00Z", "contentHash": "sha256:{{new string(hash, 64)}}", "loudnessTargetLufs": -16 } }
            """);
        for (int i = 1; i <= songs; i++) Add(i + ".ogg", "sound");
        using Stream logo = zip.CreateEntry("logo.png").Open();
        logo.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 2, 0, 0, 0, 2, 0]);
        return file;
    }

    /// <summary>Runs the whole program, as the player or the app would.</summary>
    private (int Code, string Output, string Errors) Run(string answer, params string[] args)
    {
        StringWriter output = new(), errors = new();
        if (args[0] is "sync" or "uninstall" or "status") args = [.. args, "--stations", Stations, .. args.Contains("--game") || args.Contains("--output") ? [] : new[] { "--game", _game.Folder }];
        int code = new BackendProgram(_game, new StringReader(answer), output, errors).Run(args);
        return (code, output.ToString(), errors.ToString());
    }

    private List<JsonElement> Json(string answer, params string[] args) =>
        Run(answer, [.. args, "--json"]).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();

    private static string Text(JsonElement e, string name) => e.GetProperty(name).ToString();

    [Fact]
    public void Stations_go_in_and_out_after_a_yes()
    {
        WritePack("bb");
        WritePack("aa", songs: 2);
        Assert.Equal(1, Run("no", "sync").Code);
        Assert.Equal(0, Run("", "sync", "--dry-run").Code);
        Assert.False(Directory.Exists(Path.Combine(_game.Folder, "mods")));
        Assert.Empty(Directory.GetFiles(Stations, "*.json"));

        (int code, string output, _) = Run("y", "sync", "--color", "red");
        Assert.Equal(0, code);
        Assert.Equal(["1 aa", "2 bb"], File.ReadAllLines(_game.Pack));
        foreach (string part in new[] { "only the first song plays.", "There is no loader.", "your stations", "Offline only.", "Install? [y/N]", "Done. Have fun." }) Assert.Contains(part, output);
        Assert.Equal("red", InstallRecord.Load<MadeUpGame.ColorRecord>(Path.Combine(Stations, "made-up-first.json")).Color);

        Assert.Equal(1, Run("no", "uninstall").Code);
        Assert.True(File.Exists(_game.Pack));
        Assert.Contains("Gone.", Run("yes", "uninstall").Output);
        Assert.False(File.Exists(_game.Pack));
        Assert.Contains("not installed", Run("", "uninstall").Output);
        Assert.Equal("original", File.ReadAllText(_game.Original));
        Assert.Equal(2, Directory.GetFiles(Stations, "*.radiopack").Length);
    }

    [Theory]
    [InlineData("list.txt")]
    [InlineData(@"mods\..\list.txt")]
    [InlineData(@"mods-too\list.txt")]
    public void A_backend_cannot_plan_changes_to_the_game_itself(string file)
    {
        WritePack("aa");
        var careless = new MadeUpGame(_game.Folder) { AlsoChanges = Path.Combine(_game.Folder, file) };
        var command = new SyncCommand(careless, TextWriter.Null, _ => throw new InvalidOperationException("Asked anyway")) { StationsFolder = Stations, GameFolder = _game.Folder };
        Assert.Contains("is outside", Assert.Throws<InvalidOperationException>(() => command.Run()).Message);
        Assert.False(File.Exists(_game.Pack));
    }

    [Fact]
    public void Programs_are_asked_and_told_everything()
    {
        WritePack("aa");
        List<JsonElement> no = Json("no", "sync");
        JsonElement question = no.Single(m => Text(m, "type") == "question");
        Assert.Equal(("install", 2, 1, ""), (Text(question, "question"), question.GetProperty("changes").GetArrayLength(), question.GetProperty("warnings").GetArrayLength(), Text(question, "permission")));
        Assert.Equal("False", Text(no[^1], "done"));
        Assert.False(File.Exists(_game.Pack));

        List<JsonElement> yes = Json("yes", "sync");
        Assert.Equal(["0/4 Preparing Station aa", "1/4 Putting the stations together", "2/4 Copying", "3/4 Listing", "4/4 Done"],
            yes.Where(m => Text(m, "type") == "progress").Select(m => $"{Text(m, "done")}/{Text(m, "total")} {Text(m, "text")}"));
        Assert.Equal(("result", "True"), (Text(yes[^1], "type"), Text(yes[^1], "done")));
        Assert.Equal("remove", Text(Json("", "uninstall").Single(m => Text(m, "type") == "question"), "question"));
        Assert.True(File.Exists(_game.Pack));       // the end of input means no

        File.Delete(Path.Combine(Stations, "aa.radiopack"));
        JsonElement error = Json("", "sync")[^1];
        Assert.Equal(("error", "no-stations"), (Text(error, "type"), Text(error, "code")));
    }

    [Fact]
    public void Status_compares_the_stations_with_the_game()
    {
        File.WriteAllText(Path.Combine(_game.Folder, "loader.dll"), "");
        string aa = WritePack("aa");
        WritePack("bb");
        Assert.Equal(0, Run("y", "sync").Code);
        Assert.Contains("Everything is up to date.", Run("", "status").Output);
        Assert.Equal(0, Run("", "status").Code);

        File.Delete(aa);
        WritePack("bb", hash: '1');
        WritePack("cc");
        JsonElement report = Assert.Single(Json("", "status"));
        Assert.Equal(["aa removed 1", "bb changed 2", "cc new "], report.GetProperty("stations").EnumerateArray().Select(s => $"{Text(s, "id")} {Text(s, "state")} {Text(s, "place")}"));
        Assert.Equal(("1", "Made Up", "Offline only.", "True", "True"), (Text(report, "protocol"), Text(report, "gameName"), Text(report, "warning"), Text(report, "installed"), Text(report, "needsSync")));
        Assert.Equal(["game True", "loader True"], report.GetProperty("checks").EnumerateArray().Select(c => $"{Text(c, "code")} {Text(c, "ok")}"));

        File.Delete(_game.List);
        (int code, string output, _) = Run("", "status");
        Assert.Equal(1, code);
        Assert.Contains("The list is gone.", output);
        Assert.Contains("acrol made-up sync --twice", output);

        WritePack("cc", fileName: "copy");
        Assert.Contains("Keep one.", Run("", "status").Output);
        Assert.Equal("broken-packs", Text(Json("yes", "sync")[^1], "code"));
    }

    [Fact]
    public void A_missing_game_is_a_check_for_status_and_an_error_for_the_rest()
    {
        WritePack("aa");
        JsonElement report = Assert.Single(Json("", "status", "--game", Stations));
        Assert.Equal(("", "False"), (Text(report, "gameFolder"), Text(report, "installed")));
        Assert.Equal("game False", report.GetProperty("checks").EnumerateArray().Select(c => $"{Text(c, "code")} {Text(c, "ok")}").Single());
        Assert.Equal("game-not-found", Text(Json("yes", "sync", "--game", Stations)[^1], "code"));
        Assert.Contains("acrol-made-up.exe or acrol-made-up-2.exe", Run("", "sync", "--game", Stations).Errors);
    }

    [Fact]
    public void Each_game_has_its_own_record()
    {
        var second = new MadeUpGame(Path.Combine(_root, "second"), MadeUpGame.Second);
        WritePack("aa");
        Assert.Equal(0, Run("y", "sync").Code);
        Assert.Contains("Station aa: new", Run("", "status", "--game", second.Folder).Output);
        Assert.EndsWith("acrol made-up sync --edition second", Run("", "status", "--game", second.Folder).Output.TrimEnd());

        MadeUpGame.Second.At = second.Folder;
        try
        {
            JsonElement games = Assert.Single(Json("", "games")).GetProperty("games");
            Assert.Equal(["first ", "second " + second.Folder], games.EnumerateArray().Select(g => $"{Text(g, "id")} {Text(g, "folder")}"));
        }
        finally { MadeUpGame.Second.At = null; }
    }

    [Fact]
    public void Writing_to_a_file_needs_no_game()
    {
        WritePack("aa");
        string file = Path.Combine(_root, "out", "stations.txt");
        (int code, string output, _) = Run("", "sync", "--output", file, "--twice");
        Assert.Equal(0, code);
        Assert.Equal(["1 aa", "1 aa"], File.ReadAllLines(file));
        Assert.Contains("The game folder was not touched.", output);
        Assert.False(Directory.Exists(Path.Combine(_game.Folder, "mods")));
    }

    [Theory]
    [InlineData("sync", "--colour", "red")]
    [InlineData("sync", "--color")]
    [InlineData("sync", "--yes", "--yes")]
    [InlineData("sync", "--edition", "third")]
    [InlineData("uninstall", "--twice")]
    [InlineData("uninstall", "--output", "x")]
    [InlineData("status", "--twice")]
    [InlineData("status", "--yes")]
    [InlineData("permit", "--game", "x", "--edition", "third", "--user", "y")]
    [InlineData("dance")]
    public void Wrong_usage_is_refused_with_the_help(params string[] args)
    {
        var errors = new StringWriter();
        Assert.Equal(2, new BackendProgram(_game, TextReader.Null, TextWriter.Null, errors).Run(args));
        Assert.Contains("--color <name>", errors.ToString());
        Assert.Contains("Offline only.", errors.ToString());
    }

    [Fact]
    public void Damaged_places_are_handed_out_again()
    {
        var record = new InstallRecord { Places = new() { ["aa"] = 3, ["bb"] = 3, ["cc"] = -1, ["dd"] = 10, ["gone"] = 1 } };
        Assert.Equal(new Dictionary<string, int> { ["aa"] = 3, ["bb"] = 1, ["cc"] = 2, ["dd"] = 4 }, record.Assign(["dd", "cc", "bb", "aa"], 9));
    }

    [Fact]
    public void A_damaged_record_is_not_thrown_away()
    {
        WritePack("aa");
        string file = Path.Combine(Stations, "made-up-first.json");
        File.WriteAllText(file, "{ damaged");
        Assert.Contains("made-up-first.json", Run("yes", "sync").Errors);
        Assert.Equal("{ damaged", File.ReadAllText(file));
    }
}

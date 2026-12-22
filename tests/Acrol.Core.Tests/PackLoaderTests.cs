using System.IO.Compression;
using System.Text;
using Acrol.Cli;
using Acrol.Core.Model;
using Acrol.Core.Packs;
using Newtonsoft.Json.Linq;

namespace Acrol.Core.Tests;

/// <summary>One example pack on disk, shared by the tests. Each test changes a copy of its manifest in memory.</summary>
public sealed class ExampleFixture : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "acrol-tests-" + Guid.NewGuid().ToString("N"));
    public ExampleFixture() => ExamplePack.Write(Folder);
    public void Dispose() => Directory.Delete(Folder, recursive: true);
}

public class PackLoaderTests(ExampleFixture example) : IClassFixture<ExampleFixture>
{
    /// <summary>The example pack with a different manifest and, when asked, extra files.</summary>
    private sealed class Changed(string folder, string manifest, Dictionary<string, byte[]>? extra) : PackFiles
    {
        private readonly PackFiles _inner = Open(folder);
        public override string? Find(string path) => extra?.Keys.FirstOrDefault(k => k.Equals(path, StringComparison.OrdinalIgnoreCase)) ?? _inner.Find(path);
        public override Stream OpenRead(string path) =>
            path == "station.json" ? new MemoryStream(Encoding.UTF8.GetBytes(manifest))
            : extra != null && extra.TryGetValue(path, out byte[]? bytes) ? new MemoryStream(bytes) : _inner.OpenRead(path);
        public override void Dispose() => _inner.Dispose();
    }

    private string Manifest => File.ReadAllText(Path.Combine(example.Folder, "station.json"));

    private LoadResult LoadText(string manifest, Dictionary<string, byte[]>? extra = null)
    {
        using var files = new Changed(example.Folder, manifest, extra);
        return PackLoader.Load(files);
    }

    private LoadResult LoadWith(Action<JObject> change, Dictionary<string, byte[]>? extra = null)
    {
        JObject json = JObject.Parse(Manifest);
        change(json);
        return LoadText(json.ToString(), extra);
    }

    private static void Set(JObject json, string path, string value)
    {
        int cut = path.LastIndexOf('.');
        var parent = (JObject)(cut < 0 ? json : json.SelectToken(path[..cut])!);
        parent[path[(cut + 1)..]] = JToken.Parse(value);
    }

    [Fact]
    public void Example_pack_is_valid_and_read_in_full()
    {
        LoadResult result = PackLoader.Load(example.Folder);
        Assert.Empty(result.Diagnostics);
        StationPack pack = result.Pack!;
        Assert.Equal("synthetic-fm", pack.Id);
        Assert.False(pack.IsBuilt);
        Assert.Equal(new[] { "tone-one", "tone-two", "tone-three" }, pack.Tracks.Select(t => t.Id));
        Assert.Equal(4000, pack.Tracks[0].IntroEndMs);
        Assert.Equal(0.5, pack.Tracks[2].Weight);
        Assert.Equal(SegmentKind.Intro, pack.Segments[0].Kind);
        Assert.Equal("tone-one", Assert.Single(pack.Segments[0].Tracks));
        Assert.True(pack.Segments[0].Overlay);
        Assert.False(pack.Segments[1].Overlay);
        Assert.Equal(IdentKind.Jingle, pack.Idents[0].Kind);
        Assert.True(pack.GameContent.Ads && pack.GameContent.News);
        Assert.Equal(2, pack.Rotation.BreakEveryTracksMin);
        Assert.Equal(0.3, pack.Rotation.ChatterProbability);
        Assert.Null(pack.Rotation.CrossfadeMs);
    }

    [Fact]
    public void Zipped_pack_reads_the_same()
    {
        string zip = example.Folder + ".radiopack";
        ZipFile.CreateFromDirectory(example.Folder, zip);
        try
        {
            LoadResult result = PackLoader.Load(zip);
            Assert.Empty(result.Diagnostics);
            Assert.Equal(3, result.Pack!.Tracks.Count);
        }
        finally { File.Delete(zip); }
    }

    [Theory]
    [InlineData("specVersion", "\"2.0\"", "unsupported-version")]
    [InlineData("specVersion", "\"one\"", "invalid-value")]
    [InlineData("specVersion", "1.0", "wrong-type")]
    [InlineData("id", "\"Bad Id\"", "invalid-value")]
    [InlineData("id", "\"trailing-newline\\n\"", "invalid-value")]
    [InlineData("name", "\"\"", "invalid-value")]
    [InlineData("name", "\"A name that is far too long to fit on any radio wheel\"", "invalid-value")]
    [InlineData("name", "null", "wrong-type")]
    [InlineData("version", "\"1\"", "invalid-value")]
    [InlineData("authors", "\"me\"", "wrong-type")]
    [InlineData("tracks", "[]", "missing-field")]
    [InlineData("source", "{ \"type\": \"system-media\" }", "unsupported-source")]
    [InlineData("logo", "\"nothing.png\"", "missing-file")]
    [InlineData("logo", "\"logo-mono.png\"", "invalid-image")]
    [InlineData("logoMono", "\"audio/ad-1.wav\"", "invalid-image")]
    [InlineData("tracks[1].id", "\"tone-one\"", "duplicate-id")]
    [InlineData("tracks[0].file", "\"../outside.wav\"", "unsafe-path")]
    [InlineData("tracks[0].file", "\"C:/music/song.wav\"", "unsafe-path")]
    [InlineData("tracks[0].file", "\"/song.wav\"", "unsafe-path")]
    [InlineData("tracks[0].file", "\"audio\\\\track-1.wav\"", "unsafe-path")]
    [InlineData("tracks[0].file", "\"audio\"", "missing-file")]
    [InlineData("tracks[0].file", "\"logo.png\"", "unsupported-audio")]
    [InlineData("tracks[0].weight", "0", "out-of-range")]
    [InlineData("tracks[0].year", "2026.5", "wrong-type")]
    [InlineData("tracks[0].year", "99999999999999999999999999999999999999", "out-of-range")]
    [InlineData("tracks[0].introEndMs", "21000", "out-of-range")]
    [InlineData("tracks[0].fadeInMs", "60001", "out-of-range")]
    [InlineData("idents[0].fadeOutMs", "-1", "out-of-range")]
    [InlineData("ads[0].trimStartMs", "1.5", "wrong-type")]
    [InlineData("tracks[0].durationMs", "10000", "out-of-range")]
    [InlineData("segments[0].host", "\"nobody\"", "unknown-reference")]
    [InlineData("segments[0].tracks", "[\"nothing\"]", "unknown-reference")]
    [InlineData("segments[0].kind", "\"monologue\"", "invalid-value")]
    [InlineData("gameContent.news", "\"yes\"", "wrong-type")]
    [InlineData("rotation.break.everyTracks.min", "9", "invalid-value")]
    [InlineData("rotation.probabilities.intro", "1.5", "out-of-range")]
    public void Invalid_values_are_refused(string path, string value, string code)
    {
        LoadResult result = LoadWith(json => Set(json, path, value));
        Assert.Null(result.Pack);
        Assert.Contains(result.Diagnostics, d => d.Code == code && d.Severity == Severity.Error);
    }

    [Theory]
    [InlineData("specVersion")]
    [InlineData("id")]
    [InlineData("name")]
    [InlineData("logo")]
    [InlineData("tracks")]
    [InlineData("tracks[0].id")]
    [InlineData("tracks[0].file")]
    [InlineData("tracks[0].title")]
    [InlineData("tracks[0].artist")]
    [InlineData("segments[0].kind")]
    [InlineData("hosts[0].name")]
    public void Required_fields_are_required(string path)
    {
        LoadResult result = LoadWith(json => json.SelectToken(path)!.Parent!.Remove());
        Assert.Contains(result.Diagnostics, d => d.Code == "missing-field" && d.Path == path && d.Line > 0);
    }

    [Theory]
    [InlineData("naem", "\"typo\"", "unknown-field")]
    [InlineData("tracks[0].titel", "\"typo\"", "unknown-field")]
    [InlineData("specVersion", "\"1.7\"", "newer-version")]
    [InlineData("tracks[0].file", "\"Audio/Track-1.WAV\"", "file-name-case")]
    [InlineData("segments[1].tracks", "[\"tone-one\"]", "unused-field")]
    [InlineData("idents[0].durationMs", "1200", "short-ident")]
    public void Doubtful_values_only_warn(string path, string value, string code)
    {
        LoadResult result = LoadWith(json => Set(json, path, value));
        Assert.NotNull(result.Pack);
        Assert.Equal(code, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Extension_fields_and_schema_reference_are_silent()
    {
        LoadResult result = LoadWith(json => { json["x-gta5"] = new JObject { ["slot"] = 49 }; json["$schema"] = "x"; json["tracks"]![0]!["x-note"] = 1; });
        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{ \"id\": ")]
    [InlineData("{ \"id\": \"one\", \"id\": \"two\" }")]
    [InlineData("{} {}")]
    public void Broken_json_is_one_error(string text)
    {
        Assert.Equal("invalid-json", Assert.Single(LoadText(text).Diagnostics).Code);
    }

    [Fact]
    public void All_problems_are_reported_with_their_line()
    {
        string manifest = Manifest.Replace("\"year\": 2026, \"weight\"", "\"year\": \"x\", \"weight\"").Replace("\"kind\": \"jingle\"", "\"kind\": \"song\"");
        LoadResult result = LoadText(manifest);
        Assert.Equal(new[] { "tracks[2].year", "idents[0].kind" }, result.Diagnostics.Select(d => d.Path));
        string[] lines = manifest.Split('\n');
        Assert.Contains("\"x\"", lines[result.Diagnostics[0].Line - 1]);
        Assert.Contains("\"song\"", lines[result.Diagnostics[1].Line - 1]);
    }

    private static readonly string BuildBlock =
        "{ \"tool\": \"acrol\", \"toolVersion\": \"0.1.0\", \"date\": \"2026-12-15\", \"loudnessTargetLufs\": -16, \"contentHash\": \"sha256:" + new string('a', 64) + "\" }";

    private static IEnumerable<JObject> AudioEntries(JObject json) =>
        new[] { "tracks", "segments", "idents", "ads" }.SelectMany(l => json[l]!).Cast<JObject>();

    [Fact]
    public void Built_pack_needs_computed_fields_and_vorbis()
    {
        LoadResult result = LoadWith(json => Set(json, "build", BuildBlock));
        Assert.Equal(7 * 3, result.Diagnostics.Count(d => d.Code == "missing-field"));
        Assert.Equal(7, result.Diagnostics.Count(d => d.Code == "unsupported-audio"));
    }

    [Fact]
    public void Complete_built_pack_is_valid()
    {
        var files = new Dictionary<string, byte[]>();
        LoadResult result = LoadWith(json =>
        {
            Set(json, "build", BuildBlock);
            foreach (JObject item in AudioEntries(json))
            {
                string file = Path.ChangeExtension((string)item["file"]!, ".ogg");
                files[file] = [];
                item["file"] = file;
                item["durationMs"] = 24000;
                item["loudnessLufs"] = -16.1;
                item["truePeakDb"] = -2;
            }
        }, files);
        Assert.Empty(result.Diagnostics);
        Assert.True(result.Pack!.IsBuilt);
    }

    [Fact]
    public void Missing_pack_or_manifest_is_reported_not_thrown()
    {
        Assert.Equal("unreadable-pack", Assert.Single(PackLoader.Load(Path.Combine(example.Folder, "nothing")).Diagnostics).Code);
        Assert.Equal("unreadable-pack", Assert.Single(PackLoader.Load(Path.Combine(example.Folder, "logo.png")).Diagnostics).Code);
        Assert.Equal("missing-manifest", Assert.Single(PackLoader.Load(Path.Combine(example.Folder, "audio")).Diagnostics).Code);
    }
}

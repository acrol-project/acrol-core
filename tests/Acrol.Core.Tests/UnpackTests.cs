using System.IO.Compression;
using Acrol.Authoring;
using Acrol.Cli;
using Acrol.Core.Model;
using Acrol.Core.Packs;
using Newtonsoft.Json.Linq;

namespace Acrol.Core.Tests;

/// <summary>A finished station is unpacked, changed and built again. Sounds that were not touched must come out as they went in.</summary>
public sealed class UnpackTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "acrol-unpack-tests-" + Guid.NewGuid().ToString("N"));
    private string Original => Path.Combine(_root, "original", "night-fm.radiopack");
    private string Folder => Path.Combine(_root, "unpacked");
    private string Output => Path.Combine(_root, "out", "night-fm.radiopack");
    private static readonly string Hash = "sha256:" + new string('a', 64);

    public UnpackTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>
    /// Writes a finished station without ffmpeg. Its sounds are noise that nothing could decode: whoever copies them
    /// instead of reading them never notices, and that is the point.
    /// </summary>
    private string WriteFinished()
    {
        string example = Path.Combine(_root, "example");
        ExamplePack.Write(example);
        Directory.CreateDirectory(Path.GetDirectoryName(Original)!);
        var noise = new Random(7);
        using (ZipArchive zip = ZipFile.Open(Original, ZipArchiveMode.Create))
        {
            void Add(string entry, byte[] data)
            {
                using Stream s = zip.CreateEntry(entry).Open();
                s.Write(data);
            }
            Add("station.json", System.Text.Encoding.UTF8.GetBytes($$"""
                { "specVersion": "1.0", "id": "night-fm", "name": "Night FM", "x-note": { "kept": [1, 2] },
                  "logo": "logo.png", "logoSmall": "logo-small.png", "logoMono": "logo-mono.png",
                  "hosts": [ { "id": "sam", "name": "Sam" } ],
                  "tracks": [
                    { "id": "one", "file": "audio/track-one.ogg", "title": "One", "artist": "A", "introEndMs": 500, "durationMs": 4000, "loudnessLufs": -16.1, "truePeakDb": -1.5 },
                    { "id": "two", "file": "audio/track-two.ogg", "title": "Two", "artist": "B", "gainDb": -3, "durationMs": 5000, "loudnessLufs": -19, "truePeakDb": -4.25 },
                    { "id": "three", "file": "audio/track-three.ogg", "title": "Three", "artist": "A", "durationMs": 6000, "loudnessLufs": -15.9, "truePeakDb": -1.01 } ],
                  "segments": [ { "id": "hello", "kind": "chatter", "host": "sam", "file": "audio/segment-hello.ogg", "durationMs": 3500, "loudnessLufs": -16, "truePeakDb": -2 } ],
                  "idents": [ { "id": "jingle", "kind": "jingle", "file": "audio/ident-jingle.ogg", "durationMs": 3000, "loudnessLufs": -16.2, "truePeakDb": -3 } ],
                  "ads": [
                    { "id": "burger", "file": "audio/ad-burger.ogg", "durationMs": 9000, "loudnessLufs": -16, "truePeakDb": -1.2 },
                    { "id": "cars", "file": "audio/ad-cars.ogg", "durationMs": 8000, "loudnessLufs": -16.3, "truePeakDb": -1.1 } ],
                  "gameContent": { "ads": true, "news": true },
                  "build": { "tool": "acrol", "toolVersion": "0.0.0-test", "date": "2026-01-01T00:00:00Z", "contentHash": "{{Hash}}", "loudnessTargetLufs": -16 } }
                """));
            foreach (string sound in (string[])["track-one", "track-two", "track-three", "segment-hello", "ident-jingle", "ad-burger", "ad-cars"])
            {
                var data = new byte[2000 + noise.Next(3000)];
                noise.NextBytes(data);
                Add($"audio/{sound}.ogg", data);
            }
            Add("logo.png", File.ReadAllBytes(Path.Combine(example, "logo.png")));
            Add("logo-small.png", File.ReadAllBytes(Path.Combine(example, "logo-mono.png")));
            Add("logo-mono.png", File.ReadAllBytes(Path.Combine(example, "logo-mono.png")));
            Add("notes.txt", "not part of the station"u8.ToArray());
        }
        Assert.Empty(PackLoader.Load(Original).Diagnostics);
        return Original;
    }

    private static Dictionary<string, byte[]> Entries(string pack)
    {
        using ZipArchive zip = ZipFile.OpenRead(pack);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var memory = new MemoryStream();
            using Stream s = e.Open();
            s.CopyTo(memory);
            return memory.ToArray();
        });
    }

    private void Change(Action<JObject> change)
    {
        string path = Path.Combine(Folder, "station.json");
        JObject json = JObject.Parse(File.ReadAllText(path));
        change(json);
        File.WriteAllText(path, json.ToString());
    }

    private async Task<BuildResult> Build(Ffmpeg? ffmpeg = null)
    {
        LoadResult source = PackLoader.Load(Folder);
        Assert.False(source.HasErrors, string.Join("\n", source.Diagnostics));
        return await new PackBuilder(ffmpeg, "0.0.0-test", _ => { }).BuildAsync(Folder, source.Pack!, Output, CancellationToken.None);
    }

    private static IEnumerable<AudioItem> Items(StationPack p) => p.Tracks.Concat<AudioItem>(p.Segments).Concat(p.Idents).Concat(p.Ads);

    [Fact]
    public async Task An_unpacked_station_builds_back_as_it_was_without_ffmpeg()
    {
        StationPack unpacked = PackUnpacker.Unpack(WriteFinished(), Folder);
        Assert.Equal("night-fm", unpacked.Id);
        Assert.Equal(Hash, PackUnpacker.UnpackedFrom(Folder));
        Assert.False(File.Exists(Path.Combine(Folder, "notes.txt")));
        Assert.Empty(Directory.GetDirectories(_root, "*.partial"));

        LoadResult source = PackLoader.Load(Folder);
        Assert.Empty(source.Diagnostics);
        Assert.False(source.Pack!.IsBuilt);
        Assert.False(PackBuilder.NeedsFfmpeg(Folder, source.Pack));

        var steps = new List<string>();
        BuildResult result = await new PackBuilder(null, "0.0.0-test", s => steps.Add(s.Text)).BuildAsync(Folder, source.Pack, Output, CancellationToken.None);
        Assert.Empty(result.Check.Diagnostics);
        Assert.Equal(7, steps.Count);
        Assert.All(steps, s => Assert.Contains("used as it is", s));

        Dictionary<string, byte[]> before = Entries(Original), after = Entries(Output);
        Assert.Equal(before.Keys.Where(k => k != "notes.txt").Order(), after.Keys.Order());
        foreach (string file in after.Keys.Where(k => k != "station.json")) Assert.Equal(before[file], after[file]);

        // The manifest says the same as before, number for number. Only the build is new, and because the hash of the
        // first one was made up, the result counts as a changed version of it.
        JObject was = JObject.Parse(System.Text.Encoding.UTF8.GetString(before["station.json"])), now = JObject.Parse(System.Text.Encoding.UTF8.GetString(after["station.json"]));
        Assert.Equal(Hash, PackUnpacker.EditOf(Output));
        Assert.Null(PackUnpacker.EditOf(Original));
        was.Remove("build");
        now.Remove("build");
        now.Remove(PackUnpacker.EditField);
        Assert.Equal(was.ToString(), now.ToString());
    }

    [Fact]
    public async Task A_station_that_is_not_changed_stays_the_same_station()
    {
        // The first build gives a station with a true hash.
        PackUnpacker.Unpack(WriteFinished(), Folder);
        string first = Path.Combine(_root, "first.radiopack");
        File.Move((await Build()).File, first);
        string hash = PackLoader.Load(first).Pack!.Build!.ContentHash;
        Directory.Delete(Folder, recursive: true);

        // Unpacked and built at once, it has the same hash: a game sees no change.
        PackUnpacker.Unpack(first, Folder);
        Assert.Equal(hash, PackUnpacker.UnpackedFrom(Folder));
        BuildResult same = await Build();
        Assert.Equal(hash, same.Check.Pack!.Build!.ContentHash);
        Assert.Equal(Entries(first).Where(e => e.Key != "station.json").Select(e => (e.Key, Convert.ToHexString(e.Value))).Order(),
            Entries(Output).Where(e => e.Key != "station.json").Select(e => (e.Key, Convert.ToHexString(e.Value))).Order());

        // Changed, it is another one, which still names the station that all of this started from.
        Change(json => json["name"] = "Changed twice");
        BuildResult changed = await Build();
        Assert.NotEqual(hash, changed.Check.Pack!.Build!.ContentHash);
        Assert.Equal(Hash, PackUnpacker.EditOf(Output));
        Assert.Equal(Hash, PackUnpacker.EditOf(Folder));
    }

    [Fact]
    public async Task Taking_things_out_renaming_and_a_new_picture_need_no_ffmpeg()
    {
        PackUnpacker.Unpack(WriteFinished(), Folder);
        string untouched = (await Build()).Check.Pack!.Build!.ContentHash;

        byte[] picture = [.. File.ReadAllBytes(Path.Combine(Folder, "logo.png")), 1, 2, 3];
        File.WriteAllBytes(Path.Combine(Folder, "logo.png"), picture);
        Change(json =>
        {
            json["name"] = "Night FM, my way";
            json["tracks"]![1]!.Remove();       // one song
            json.Remove("ads");                 // its own adverts
            json.Remove("segments");            // the host
            json.Remove("hosts");
            json["gameContent"]!["ads"] = false;        // and the game's adverts
        });
        Assert.False(PackBuilder.NeedsFfmpeg(Folder, PackLoader.Load(Folder).Pack!));
        BuildResult result = await Build();
        Assert.Empty(result.Check.Diagnostics);

        StationPack pack = PackLoader.Load(Output).Pack!;
        Assert.Equal("Night FM, my way", pack.Name);
        Assert.Equal(["one", "three"], pack.Tracks.Select(t => t.Id));
        Assert.Empty(pack.Ads);
        Assert.Empty(pack.Segments);
        Assert.False(pack.GameContent.Ads);
        Assert.True(pack.GameContent.News);
        Assert.NotEqual(untouched, pack.Build!.ContentHash);
        Assert.Equal((500, 4000, -16.1, -1.5), (pack.Tracks[0].IntroEndMs, pack.Tracks[0].DurationMs, pack.Tracks[0].LoudnessLufs, pack.Tracks[0].TruePeakDb));

        Dictionary<string, byte[]> before = Entries(Original), after = Entries(Output);
        Assert.Equal(["audio/ident-jingle.ogg", "audio/track-one.ogg", "audio/track-three.ogg", "logo-mono.png", "logo-small.png", "logo.png", "station.json"], after.Keys.Order());
        foreach (string sound in after.Keys.Where(k => k.StartsWith("audio/"))) Assert.Equal(before[sound], after[sound]);
        Assert.Equal(picture, after["logo.png"]);
        Assert.Contains("\"x-note\"", System.Text.Encoding.UTF8.GetString(after["station.json"]));
        Assert.Equal(Hash, PackUnpacker.EditOf(Output));
    }

    [Fact]
    public async Task What_is_new_or_no_longer_the_same_is_not_passed_through()
    {
        PackUnpacker.Unpack(WriteFinished(), Folder);
        bool Needed() => PackBuilder.NeedsFfmpeg(Folder, PackLoader.Load(Folder).Pack!);
        Assert.False(Needed());

        // Louder or quieter than it was made.
        Change(json => json["tracks"]![2]!["gainDb"] = 2);
        Assert.True(Needed());
        Change(json => ((JObject)json["tracks"]![2]!).Remove("gainDb"));
        Assert.False(Needed());

        // To start, end or fade elsewhere.
        foreach (string field in (string[])["trimStartMs", "trimEndMs", "fadeInMs", "fadeOutMs"])
        {
            Change(json => json["tracks"]![2]![field] = 1500);
            Assert.True(Needed());
            Change(json => ((JObject)json["tracks"]![2]!).Remove(field));
            Assert.False(Needed());
        }

        // No small logo: it is made from the logo.
        Change(json => json.Remove("logoSmall"));
        Assert.True(Needed());
        Assert.Contains("ffmpeg", (await Assert.ThrowsAsync<BuildException>(() => Build())).Message);
        Change(json => json["logoSmall"] = "logo-small.png");

        // Another file under the same name.
        string sound = Path.Combine(Folder, "audio", "track-one.ogg");
        byte[] real = File.ReadAllBytes(sound);
        File.WriteAllBytes(sound, [.. real, 0]);
        Assert.True(Needed());
        var e = await Assert.ThrowsAsync<BuildException>(() => Build());
        Assert.Contains("track-one.ogg", e.Message);
        Assert.Contains("ffmpeg", e.Message);
        Assert.DoesNotContain("track-three.ogg", e.Message);
        Assert.False(File.Exists(Output));
        File.WriteAllBytes(sound, real);
        Assert.False(Needed());

        // Without the note, or with one that cannot be read, nothing is known about any file.
        string note = Path.Combine(Folder, ".acrol-built.json");
        string text = File.ReadAllText(note);
        foreach (string damaged in (string[])["{", "[]", """{ "sounds": 5 }""", text.Replace("-16", "-14")])
        {
            File.WriteAllText(note, damaged);
            Assert.True(Needed());
        }
        File.Delete(note);
        Assert.True(Needed());
        Assert.Null(PackUnpacker.UnpackedFrom(Folder));
    }

    [Fact]
    public void Only_finished_stations_are_unpacked_and_only_into_empty_folders()
    {
        string source = Path.Combine(_root, "source"), damaged = Path.Combine(_root, "damaged.radiopack");
        ExamplePack.Write(source);
        File.WriteAllText(damaged, "x");
        Assert.Contains("not finished", Assert.Throws<BuildException>(() => PackUnpacker.Unpack(source, Folder)).Message);
        Assert.Throws<BuildException>(() => PackUnpacker.Unpack(damaged, Folder));
        Assert.Throws<BuildException>(() => PackUnpacker.Unpack(Path.Combine(_root, "gone.radiopack"), Folder));
        Assert.False(Directory.Exists(Folder));

        Directory.CreateDirectory(Folder);
        PackUnpacker.Unpack(WriteFinished(), Folder);       // an empty folder is fine
        string manifest = File.ReadAllText(Path.Combine(Folder, "station.json"));
        File.WriteAllText(Path.Combine(Folder, "station.json"), manifest + " ");
        Assert.Contains("not empty", Assert.Throws<BuildException>(() => PackUnpacker.Unpack(Original, Folder)).Message);
        Assert.Equal(manifest + " ", File.ReadAllText(Path.Combine(Folder, "station.json")));
        Assert.Empty(Directory.GetDirectories(_root, "*.partial"));
    }

    [FfmpegFact]
    public async Task Only_new_and_changed_sounds_are_encoded()
    {
        // A real station this time, made from generated tones.
        string example = Path.Combine(_root, "example"), first = Path.Combine(_root, "first", "synthetic-fm.radiopack");
        ExamplePack.Write(example);
        Ffmpeg ffmpeg = await Ffmpeg.FindAsync("ffmpeg", CancellationToken.None);
        BuildResult made = await new PackBuilder(ffmpeg, "0.0.0-test", _ => { }).BuildAsync(example, PackLoader.Load(example).Pack!, first, CancellationToken.None);
        Assert.False(made.Check.HasErrors);
        StationPack original = made.Check.Pack!;

        // Unpacked and built at once, it is the same station: a game sees no change.
        PackUnpacker.Unpack(first, Folder);
        Assert.Equal(original.Build!.ContentHash, PackUnpacker.UnpackedFrom(Folder));
        Assert.Equal(original.Build.ContentHash, (await Build()).Check.Pack!.Build!.ContentHash);
        Assert.Null(PackUnpacker.EditOf(Output));

        // The player adds a song of their own, and wants another one quieter.
        File.Copy(Path.Combine(example, "audio", "track-1.wav"), Path.Combine(Folder, "audio", "mine.wav"));
        Change(json =>
        {
            ((JArray)json["tracks"]!).Add(new JObject { ["id"] = "mine", ["file"] = "audio/mine.wav", ["title"] = "Mine", ["artist"] = "Me", ["introEndMs"] = 1000 });
            json["tracks"]![1]!["gainDb"] = -3;
        });
        Assert.True(PackBuilder.NeedsFfmpeg(Folder, PackLoader.Load(Folder).Pack!));
        var steps = new List<string>();
        LoadResult source = PackLoader.Load(Folder);
        BuildResult result = await new PackBuilder(ffmpeg, "0.0.0-test", s => steps.Add(s.Text)).BuildAsync(Folder, source.Pack!, Output, CancellationToken.None);
        Assert.False(result.Check.HasErrors, string.Join("\n", result.Check.Diagnostics));
        Assert.Equal(6, steps.Count(s => s.Contains("used as it is")));
        Assert.Equal(2, steps.Count(s => s.Contains("LUFS")));

        StationPack pack = result.Check.Pack!;
        Assert.Equal(original.Build.ContentHash, PackUnpacker.EditOf(Output));
        Dictionary<string, byte[]> before = Entries(first), after = Entries(Output);
        foreach (string sound in before.Keys.Where(k => k.StartsWith("audio/") && k != "audio/track-tone-two.ogg")) Assert.Equal(before[sound], after[sound]);
        Assert.NotEqual(before["audio/track-tone-two.ogg"], after["audio/track-tone-two.ogg"]);
        Assert.Equal(before.Count + 1, after.Count);

        // What was measured at the first build still stands for the sounds that were not touched, and the markers stay where they were.
        foreach (AudioItem was in Items(original).Where(i => i.Id != "tone-two"))
        {
            AudioItem now = Items(pack).Single(i => i.Id == was.Id);
            Assert.Equal((was.DurationMs, was.LoudnessLufs, was.TruePeakDb), (now.DurationMs, now.LoudnessLufs, now.TruePeakDb));
        }
        Assert.Equal((original.Tracks[0].IntroEndMs, original.Tracks[0].OutroStartMs), (pack.Tracks[0].IntroEndMs, pack.Tracks[0].OutroStartMs));
        Assert.InRange(pack.Tracks[1].LoudnessLufs!.Value, -19.5, -18.5);
        Assert.Equal(original.Tracks[1].DurationMs!.Value, pack.Tracks[1].DurationMs!.Value, 60.0);
        Assert.InRange(pack.Tracks[3].LoudnessLufs!.Value, -16.5, -15.5);
        Assert.Equal(original.Tracks[0].DurationMs!.Value, pack.Tracks[3].DurationMs!.Value, 2.0);
        Assert.True(pack.Tracks[3].TruePeakDb <= -1);
    }
}

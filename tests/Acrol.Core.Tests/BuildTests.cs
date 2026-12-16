using System.Diagnostics;
using System.IO.Compression;
using Acrol.Cli;
using Acrol.Cli.Building;
using Acrol.Core.Model;
using Acrol.Core.Packs;
using Newtonsoft.Json.Linq;

namespace Acrol.Core.Tests;

/// <summary>Runs only where ffmpeg is on the PATH.</summary>
public sealed class FfmpegFactAttribute : FactAttribute
{
    private static readonly bool Present = Find();
    public FfmpegFactAttribute() { if (!Present) Skip = "ffmpeg is not on the PATH."; }

    private static bool Find()
    {
        try
        {
            using Process p = Process.Start(new ProcessStartInfo("ffmpeg", "-version") { RedirectStandardOutput = true, UseShellExecute = false })!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}

public sealed class BuildTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "acrol-build-tests-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_root, "source");
    private string Output => Path.Combine(_root, "out", "station.radiopack");

    public BuildTests() => ExamplePack.Write(Source);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task<BuildResult> Build(Action<JObject>? change = null)
    {
        string path = Path.Combine(Source, "station.json");
        JObject json = JObject.Parse(File.ReadAllText(path));
        change?.Invoke(json);
        File.WriteAllText(path, json.ToString());
        LoadResult source = PackLoader.Load(Source);
        Assert.False(source.HasErrors, string.Join("\n", source.Diagnostics));
        Ffmpeg ffmpeg = await Ffmpeg.FindAsync("ffmpeg", CancellationToken.None);
        return await new PackBuilder(ffmpeg, "0.0.0-test", _ => { }).BuildAsync(Source, source.Pack!, Output, CancellationToken.None);
    }

    private static IEnumerable<AudioItem> Items(StationPack p) => p.Tracks.Concat<AudioItem>(p.Segments).Concat(p.Idents).Concat(p.Ads);

    private void WriteWav(string name, int rate, int channels, double seconds, Func<double, int, double> level)
    {
        using var w = new BinaryWriter(File.Create(Path.Combine(Source, "audio", name)));
        int frames = (int)(rate * seconds), bytes = frames * channels * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels);
        w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
        for (int i = 0; i < frames; i++)
            for (int c = 0; c < channels; c++) w.Write((short)(32767 * Math.Clamp(level((double)i / rate, c), -1, 1)));
    }

    [FfmpegFact]
    public async Task Built_pack_is_valid_even_and_complete()
    {
        BuildResult result = await Build(json => { json["x-note"] = "kept"; json["tracks"]![1]!["gainDb"] = -3; });
        Assert.Empty(result.Check.Diagnostics);
        StationPack pack = PackLoader.Load(Output).Pack!;
        Assert.True(pack.IsBuilt);
        Assert.Equal("logo-small.png", pack.LogoSmall);
        Assert.Equal(24000, pack.Tracks[0].DurationMs!.Value, 2.0);
        Assert.Equal(4000, pack.Tracks[0].IntroEndMs);
        foreach (AudioItem item in Items(pack))
        {
            Assert.InRange(item.LoudnessLufs!.Value - item.GainDb, -16.5, -15.5);
            Assert.True(item.TruePeakDb <= -1);
        }

        using ZipArchive zip = ZipFile.OpenRead(Output);
        Assert.Equal(1 + 3 + 7, zip.Entries.Count);
        Assert.Contains("\"x-note\": \"kept\"", new StreamReader(zip.GetEntry("station.json")!.Open()).ReadToEnd());
    }

    [FfmpegFact]
    public async Task Awkward_audio_comes_out_even()
    {
        // Quiet with sharp peaks: needs the limiter. Already loud and clipped. Mono at an odd rate.
        WriteWav("track-1.wav", 44100, 2, 20, (t, _) => 0.05 * Math.Sin(2 * Math.PI * 300 * t) + (t % 1 < 0.003 ? 0.9 * Math.Sin(2 * Math.PI * 1000 * t) : 0));
        WriteWav("track-2.wav", 48000, 2, 10, (t, c) => 3 * Math.Sin(2 * Math.PI * (200 + 5 * c) * t));
        WriteWav("track-3.wav", 22050, 1, 10, (t, _) => 0.1 * Math.Sin(2 * Math.PI * 440 * t));
        BuildResult result = await Build(json => { json["tracks"]![0]!["outroStartMs"]!.Parent!.Remove(); });
        Assert.False(result.Check.HasErrors);
        foreach (Track t in PackLoader.Load(Output).Pack!.Tracks)
        {
            Assert.InRange(t.LoudnessLufs!.Value, -16.5, -15.5);
            Assert.True(t.TruePeakDb <= -1);
        }
        Assert.Equal(new[] { 20000.0, 10000.0, 10000.0 }, PackLoader.Load(Output).Pack!.Tracks.Select(t => Math.Round(t.DurationMs!.Value / 10.0) * 10));
    }

    [FfmpegFact]
    public async Task Silence_at_both_ends_is_cut_and_markers_follow()
    {
        static double Tone(double t) => 0.3 * Math.Sin(2 * Math.PI * 440 * t);
        // 2 s of silence, 10 s of sound with a pause in it, 3 s of faint noise.
        WriteWav("track-1.wav", 48000, 2, 15, (t, _) => t < 2 ? 0 : t < 12 ? (t is > 6 and < 8 ? 0 : Tone(t)) : 0.0005 * Math.Sin(2 * Math.PI * 3000 * t));
        WriteWav("track-2.wav", 44100, 1, 10, (t, _) => Tone(t));
        WriteWav("ident-1.wav", 48000, 2, 5, (t, _) => t < 1 ? Tone(t) : 0);     // padded by its author
        BuildResult result = await Build(json =>
        {
            json["tracks"]![0]!["introEndMs"] = 5000;
            json["tracks"]![0]!["outroStartMs"] = 14000;
            json["idents"]![0]!["file"] = "audio/ident-1.wav";
        });
        Assert.False(result.Check.HasErrors, string.Join("\n", result.Check.Diagnostics));
        StationPack pack = PackLoader.Load(Output).Pack!;
        Assert.Equal(10300, pack.Tracks[0].DurationMs!.Value, 20.0);
        Assert.Equal(3050, pack.Tracks[0].IntroEndMs!.Value, 10.0);
        Assert.Equal(pack.Tracks[0].DurationMs, pack.Tracks[0].OutroStartMs);
        Assert.Equal(10000, pack.Tracks[1].DurationMs!.Value, 2.0);
        Assert.Equal(3000, pack.Idents[0].DurationMs!.Value, 2.0);
    }

    [FfmpegFact]
    public async Task Content_hash_changes_only_with_the_content()
    {
        string Hash(BuildResult r) => r.Check.Pack!.Build!.ContentHash;
        string first = Hash(await Build());
        Assert.Equal(first, Hash(await Build()));
        Assert.NotEqual(first, Hash(await Build(json => json["tagline"] = "Changed")));
    }

    [FfmpegFact]
    public async Task Problems_seen_only_after_conversion_write_nothing()
    {
        BuildResult result = await Build(json => { json["tracks"]![1]!["introEndMs"] = 999000; });
        Assert.Contains(result.Check.Diagnostics, d => d.Code == "out-of-range");
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Output)!));
    }

    [FfmpegFact]
    public async Task Every_unusable_file_is_named()
    {
        WriteWav("track-1.wav", 48000, 1, 5, (_, _) => 0);
        File.WriteAllText(Path.Combine(Source, "audio", "ad-1.wav"), "not audio");
        var e = await Assert.ThrowsAsync<BuildException>(() => Build());
        Assert.Contains("track-1.wav", e.Message);
        Assert.Contains("silent", e.Message);
        Assert.Contains("ad-1.wav", e.Message);
        Assert.False(File.Exists(Output));
    }

    [FfmpegFact]
    public async Task Output_never_replaces_something_else()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Output)!);
        File.WriteAllText(Output, "precious");
        await Assert.ThrowsAsync<BuildException>(() => Build());
        Assert.Equal("precious", File.ReadAllText(Output));
    }

    [Fact]
    public async Task Missing_ffmpeg_is_explained()
    {
        var e = await Assert.ThrowsAsync<BuildException>(() => Ffmpeg.FindAsync("no-such-ffmpeg", CancellationToken.None));
        Assert.Contains("--ffmpeg", e.Message);
    }
}

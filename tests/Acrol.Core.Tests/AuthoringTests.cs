using Acrol.Authoring;
using Acrol.Cli;

namespace Acrol.Core.Tests;

public sealed class AuthoringTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "acrol-authoring-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }

    [Fact]
    public void Tags_are_read_with_their_escapes()
    {
        Dictionary<string, string> tags = Ffmpeg.Tags(";FFMETADATA1\ntitle=A \\= B\\; \\#1\nCOMMENT=two\\\nlines\nempty=\n[STREAM]\ntitle=Other\nartist=Été \\\\ Co\n");
        Assert.Equal("A = B; #1", tags["title"]);
        Assert.Equal("two\nlines", tags["comment"]);
        Assert.Equal("", tags["empty"]);
        Assert.Equal("Été \\ Co", tags["artist"]);
        Assert.Equal(4, tags.Count);
    }

    [Theory]
    [InlineData("a.MP3", ".mp3", false)]
    [InlineData("a.oga", ".ogg", false)]
    [InlineData("a.m4a", ".flac", true)]
    [InlineData("a.flac", ".flac", false)]
    public void Files_get_an_ending_that_packs_take(string file, string ending, bool converted)
    {
        Assert.True(SoundFiles.Accepts(file));
        Assert.Equal(ending, SoundFiles.PackExtension(file));
        Assert.Equal(converted, SoundFiles.NeedsConversion(file));
    }

    [Fact]
    public void Other_files_are_not_taken() => Assert.False(SoundFiles.Accepts("cover.jpg"));

    [FfmpegFact]
    public async Task Sound_can_be_converted_described_and_decoded()
    {
        ExamplePack.Write(_root);
        string source = Directory.GetFiles(Path.Combine(_root, "audio"), "*.wav").First();
        string aiff = Path.Combine(_root, "é.aiff"), flac = Path.Combine(_root, "é.flac"), wav = Path.Combine(_root, "out.wav");
        using (var p = System.Diagnostics.Process.Start("ffmpeg", ["-v", "error", "-i", source, "-metadata", "title=Été = 1", "-write_id3v2", "1", aiff])) p.WaitForExit();

        Assert.NotNull(Ffmpeg.Locate());
        Ffmpeg ffmpeg = await Ffmpeg.FindAsync(Ffmpeg.Locate()!, CancellationToken.None);
        await ffmpeg.ConvertAsync(aiff, flac, CancellationToken.None);
        SoundInfo before = await ffmpeg.DescribeAsync(source, CancellationToken.None), after = await ffmpeg.DescribeAsync(flac, CancellationToken.None);
        Assert.Equal("Été = 1", after.Tags["title"]);
        Assert.True(after.Length > TimeSpan.Zero);
        Assert.Equal(before.Length.TotalSeconds, after.Length.TotalSeconds, 1);

        await ffmpeg.DecodeAsync(flac, wav, CancellationToken.None);
        Assert.Equal(after.Length.TotalSeconds, new FileInfo(wav).Length / 192000.0, 1);
        File.WriteAllText(flac, "not sound");
        await Assert.ThrowsAsync<BuildException>(() => ffmpeg.DescribeAsync(flac, CancellationToken.None));
    }
}

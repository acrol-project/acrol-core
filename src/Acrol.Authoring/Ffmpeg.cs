using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Acrol.Authoring;

/// <summary>A problem the pack's author can act on. The message is shown as it is.</summary>
public sealed class BuildException(string message) : Exception(message);

/// <param name="Lufs">Integrated loudness; negative infinity for silence or less than 0.4 s of sound.</param>
/// <param name="TruePeakDb">Highest level between and on samples.</param>
public readonly record struct Loudness(double Lufs, double TruePeakDb);

/// <summary>Where the sound of a file starts and ends, in seconds, and how long the file is.</summary>
public readonly record struct SoundPart(double Start, double End, double Length);

/// <summary>How long a sound takes to come up from nothing at its start and to go down to nothing at its end, in seconds. Both are even.</summary>
public readonly record struct Fades(double In, double Out);

/// <param name="Tags">The file's own labels, such as "title", by lower-case name.</param>
public sealed record SoundInfo(TimeSpan Length, IReadOnlyDictionary<string, string> Tags);

/// <summary>The few things we ask of the user's own ffmpeg.</summary>
public sealed class Ffmpeg
{
    private const string ToStereo = "aformat=sample_fmts=fltp,aresample=48000,aformat=channel_layouts=stereo";
    private const double ShortestSilence = 0.05;
    private readonly string _program;

    private Ffmpeg(string program) => _program = program;

    /// <summary>Looks for ffmpeg where installers put it. Sees a new installation without restarting.</summary>
    public static string? Locate()
    {
        var folders = new List<string?> { AppContext.BaseDirectory, Environment.GetEnvironmentVariable("PATH") };
        if (OperatingSystem.IsWindows())
        {
            folders.Add(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User));
            folders.Add(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine));
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links"));
        }
        string name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        return folders.OfType<string>().SelectMany(f => f.Split(Path.PathSeparator)).Where(Path.IsPathFullyQualified)
            .Select(f => Path.Combine(f, name)).FirstOrDefault(File.Exists);
    }

    /// <summary>Finds ffmpeg and checks that it can write Vorbis and limit peaks.</summary>
    public static async Task<Ffmpeg> FindAsync(string program, CancellationToken cancel)
    {
        var ffmpeg = new Ffmpeg(program);
        (int _, string encoders, _) = await ffmpeg.RunAsync(["-encoders"], cancel);
        if (!encoders.Contains(" libvorbis ")) throw new BuildException("This ffmpeg cannot write Ogg Vorbis (it lacks libvorbis). Install a full build.");
        (int _, string limiter, _) = await ffmpeg.RunAsync(["-h", "filter=alimiter"], cancel);
        if (!limiter.Contains(" latency ")) throw new BuildException("This ffmpeg is too old. Version 5.1 or newer is needed.");
        return ffmpeg;
    }

    /// <summary>Reads a file's length and its own labels.</summary>
    public async Task<SoundInfo> DescribeAsync(string file, CancellationToken cancel)
    {
        (int code, string output, string log) = await RunAsync([.. Input(file), "-c", "copy", "-f", "ffmetadata", "-"], cancel);
        Match length = Regex.Match(log, @"Duration: (\d+):(\d+):([\d.]+)");
        if (code != 0) throw Unreadable(file, log);
        return new SoundInfo(length.Success ? TimeSpan.FromSeconds(Number(length, 1) * 3600 + Number(length, 2) * 60 + Number(length, 3)) : TimeSpan.Zero, Tags(output));
    }

    /// <summary>Reads "name=value" lines, where a backslash makes the next character ordinary. The first value of a name counts.</summary>
    internal static Dictionary<string, string> Tags(string text)
    {
        var tags = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(text.Replace("\r\n", "\n"), @"^(?![;#\[])((?:\\[\s\S]|[^\\=\n])+)=((?:\\[\s\S]|[^\\\n])*)$", RegexOptions.Multiline))
            tags.TryAdd(Plain(m.Groups[1].Value).ToLowerInvariant(), Plain(m.Groups[2].Value));
        return tags;

        static string Plain(string s) => Regex.Replace(s, @"\\([\s\S])", "$1");
    }

    /// <summary>Writes a file of a kind that packs do not take as FLAC, which loses nothing.</summary>
    public async Task ConvertAsync(string source, string target, CancellationToken cancel)
    {
        (int code, _, string log) = await RunAsync([.. Input(source), "-c:a", "flac", "-f", "flac", "-y", target], cancel);
        if (code != 0) throw Unreadable(source, log);
    }

    /// <summary>Writes a file as plain WAV, which every system can play.</summary>
    public async Task DecodeAsync(string source, string target, CancellationToken cancel)
    {
        (int code, _, string log) = await RunAsync([.. Input(source), "-af", ToStereo, "-map_metadata", "-1", "-c:a", "pcm_s16le", "-f", "wav", "-y", target], cancel);
        if (code != 0) throw Unreadable(source, log);
    }

    /// <summary>Measures a file as the stereo sound the pack will hold.</summary>
    public Task<Loudness> MeasureAsync(string file, CancellationToken cancel) => MeasureAsync(file, ToStereo, cancel);

    /// <summary>Measures what <see cref="EncodeAsync"/> would write from a part of a file, before any fade.</summary>
    public Task<Loudness> MeasureAsync(string file, SoundPart part, double gainDb, double? ceilingDb, CancellationToken cancel) =>
        MeasureAsync(file, Chain(part, gainDb, ceilingDb, default), cancel);

    private async Task<Loudness> MeasureAsync(string file, string filter, CancellationToken cancel)
    {
        (int code, _, string log) = await RunAsync([.. Input(file), "-af", filter + ",loudnorm=print_format=json", "-f", "null", "-"], cancel);
        if (code != 0) throw Unreadable(file, log);
        return new Loudness(Value("input_i"), Value("input_tp"));

        double Value(string name)
        {
            Match m = Regex.Match(log, $"\"{name}\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) throw Unreadable(file, log);
            return m.Groups[1].Value switch
            {
                "-inf" => double.NegativeInfinity,
                "inf" => double.PositiveInfinity,
                var text => double.Parse(text, CultureInfo.InvariantCulture)
            };
        }
    }

    /// <summary>Finds where the sound first rises above a level, and where it falls below it for good.</summary>
    public async Task<SoundPart> FindSoundAsync(string file, double thresholdDb, CancellationToken cancel)
    {
        string filter = string.Create(CultureInfo.InvariantCulture, $"{ToStereo},silencedetect=noise={thresholdDb:0.##}dB:duration={ShortestSilence}");
        (int code, _, string log) = await RunAsync([.. Input(file), "-af", filter, "-f", "null", "-"], cancel);
        Match time = Regex.Match(log, @"time=(\d+):(\d+):([\d.]+)", RegexOptions.RightToLeft);
        if (code != 0 || !time.Success) throw Unreadable(file, log);
        double length = Number(time, 1) * 3600 + Number(time, 2) * 60 + Number(time, 3), start = 0, end = length;

        // Each silence is reported as a start and, unless the file ends first, an end.
        foreach (Match m in Regex.Matches(log, @"silence_start: (-?[\d.]+)(?:[^\[]*\[[^\]]*\] silence_end: ([\d.]+))?"))
        {
            double from = Number(m, 1), to = m.Groups[2].Success ? Number(m, 2) : length;
            if (from <= 0) start = to;
            if (to >= length - ShortestSilence) end = from;
        }
        return end > start ? new SoundPart(start, end, length) : new SoundPart(0, length, length);
    }

    private static double Number(Match m, int group) => double.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes a part of a file as 48 kHz stereo Ogg Vorbis with a fixed change of level, holding peaks under a ceiling when one is given,
    /// and fading in and out when asked.
    /// </summary>
    public async Task EncodeAsync(string source, string target, SoundPart part, double gainDb, double? ceilingDb, Fades fades, CancellationToken cancel)
    {
        (int code, _, string log) = await RunAsync(
            [.. Input(source), "-af", Chain(part, gainDb, ceilingDb, fades), "-map_metadata", "-1", "-fflags", "+bitexact", "-flags:a", "+bitexact", "-c:a", "libvorbis", "-q:a", "6", "-f", "ogg", "-y", target], cancel);
        if (code != 0) throw Unreadable(source, log);
    }

    private static string Chain(SoundPart part, double gainDb, double? ceilingDb, Fades fades)
    {
        string filter = string.Create(CultureInfo.InvariantCulture, $"{ToStereo},volume={gainDb:0.###}dB");
        if (part.Start > 0 || part.End < part.Length)
            filter += string.Create(CultureInfo.InvariantCulture, $",atrim={part.Start:0.###}{(part.End < part.Length ? ":" + part.End.ToString("0.###", CultureInfo.InvariantCulture) : "")},asetpts=PTS-STARTPTS");
        // The limiter works at four times the rate so that it also sees peaks between samples.
        if (ceilingDb is double ceiling)
            filter += string.Create(CultureInfo.InvariantCulture, $",aresample=192000,alimiter=limit={Math.Pow(10, ceiling / 20):0.#####}:level=0:latency=1,aresample=48000");
        // Last, so that the limiter treats the sound as it does without them. ffmpeg's own fade is even ("tri") unless told otherwise.
        if (fades.In > 0) filter += string.Create(CultureInfo.InvariantCulture, $",afade=t=in:st=0:d={fades.In:0.###}");
        if (fades.Out > 0) filter += string.Create(CultureInfo.InvariantCulture, $",afade=t=out:st={Math.Max(0, part.End - part.Start - fades.Out):0.###}:d={fades.Out:0.###}");
        return filter;
    }

    /// <summary>Resizes a PNG to a square.</summary>
    public async Task ResizeAsync(string source, string target, int size, CancellationToken cancel)
    {
        (int code, _, string log) = await RunAsync(
            ["-f", "png_pipe", "-i", source, "-vf", $"scale={size}:{size}:flags=lanczos", "-frames:v", "1", "-map_metadata", "-1", "-fflags", "+bitexact", "-c:v", "png", "-f", "image2", "-update", "1", "-y", target], cancel);
        if (code != 0) throw Unreadable(source, log);
    }

    /// <summary>
    /// The container is stated rather than guessed, and only plain files may be opened, so that a file posing as audio
    /// cannot make ffmpeg read something else.
    /// </summary>
    private static string[] Input(string file) =>
        ["-protocol_whitelist", "file", "-f", SoundFiles.Container(file), "-i", file, "-map", "0:a:0"];

    private static BuildException Unreadable(string file, string log)
    {
        string reason = log.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "no explanation";
        return new BuildException($"ffmpeg could not process \"{Path.GetFileName(file)}\" as {Path.GetExtension(file)}: {reason}");
    }

    private async Task<(int Code, string Output, string Log)> RunAsync(string[] arguments, CancellationToken cancel)
    {
        var start = new ProcessStartInfo(_program) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (string a in (string[])["-hide_banner", "-nostdin", "-nostats", .. arguments]) start.ArgumentList.Add(a);

        Process process;
        try
        {
            process = Process.Start(start)!;
        }
        catch (Win32Exception)
        {
            throw new BuildException($"ffmpeg was not found (\"{_program}\"). Install it, or pass its location with --ffmpeg.");
        }
        using (process)
        {
            try
            {
                Task<string> output = process.StandardOutput.ReadToEndAsync(cancel), log = process.StandardError.ReadToEndAsync(cancel);
                await Task.WhenAll(output, log);
                await process.WaitForExitAsync(cancel);
                return (process.ExitCode, output.Result, log.Result);
            }
            catch (OperationCanceledException)
            {
                process.Kill();
                await process.WaitForExitAsync(CancellationToken.None);     // so that its files can be deleted
                throw;
            }
        }
    }
}

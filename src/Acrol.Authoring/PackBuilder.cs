using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Acrol.Core;
using Acrol.Core.Model;
using Acrol.Core.Packs;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Acrol.Authoring;

public sealed record BuildResult(string File, LoadResult Check);

/// <summary>One more sound file is ready.</summary>
public sealed record BuildStep(int Done, int Total, string Text);

/// <summary>Turns a source pack into a built pack: one .radiopack with even loudness, one audio format and computed fields.</summary>
/// <param name="ffmpeg">Null is enough when nothing has to be converted: see <see cref="NeedsFfmpeg"/>.</param>
public sealed class PackBuilder(Ffmpeg? ffmpeg, string toolVersion, Action<BuildStep> report)
{
    public const double TargetLufs = -16;
    public const double MaxTruePeakDb = -1;
    private const double StartCeilingDb = -1.5;     // Vorbis adds a little on top of the limiter's ceiling
    private const int MaxAttempts = 8;
    private const double LoudnessTolerance = 0.3;
    private const double MaxExtraGainDb = 6;        // beyond this, limiting would audibly flatten the sound
    /// <summary>What stays this many decibels below a file's own loudness counts as silence. Low enough to keep the audible part of a fade-out.</summary>
    public const double SilenceBelowLoudness = 40;
    private const double KeptBefore = 0.05, KeptAfter = 0.25;
    private const double ShortestAfterTrim = 3;     // games start the next item early, so short items are padded on purpose
    private const double ShortestSound = 0.4;       // less cannot be measured
    private const double BeforeTheEnd = 0.02;       // a fade-out ends on a cut of ours: where a file ends is known less exactly
    private static readonly string[] Shaping = ["trimStartMs", "trimEndMs", "fadeInMs", "fadeOutMs"];
    private const string NewSound = "It is new or was changed, so it has to be converted, and that needs ffmpeg.";

    private Ffmpeg Tool => ffmpeg ?? throw new BuildException("ffmpeg is needed to build this station.");

    internal static IEnumerable<AudioItem> Items(StationPack pack) => pack.Tracks.Concat<AudioItem>(pack.Segments).Concat(pack.Idents).Concat(pack.Ads);

    /// <summary>
    /// Whether building a source pack needs ffmpeg. It does not when the folder was unpacked from a finished station,
    /// every sound is still as it was built, and the small logo is there.
    /// </summary>
    public static bool NeedsFfmpeg(string sourceFolder, StationPack pack) =>
        pack.LogoSmall == null || BuiltNote.Read(sourceFolder) is not { } note || Items(pack).Any(i => note.Unchanged(sourceFolder, i, TargetLufs) == null);

    /// <summary>Builds a pack that has already been loaded without errors.</summary>
    public async Task<BuildResult> BuildAsync(string sourceFolder, StationPack pack, string outputFile, CancellationToken cancel)
    {
        if (pack.IsBuilt) throw new BuildException("This pack is already built. Run build on its source.");
        outputFile = Path.GetFullPath(outputFile);
        CheckOutput(outputFile, pack.Id);

        string work = Path.Combine(Path.GetTempPath(), "acrol-build-" + Guid.NewGuid().ToString("N"));
        string partial = outputFile + ".partial";
        try
        {
            Directory.CreateDirectory(Path.Combine(work, "audio"));
            JObject manifest = ReadManifest(Path.Combine(sourceFolder, AcrolInfo.ManifestFileName));

            if (ffmpeg == null && pack.LogoSmall == null) throw new BuildException("The small logo has to be made from the logo, and that needs ffmpeg.");
            BuiltNote? built = BuiltNote.Read(sourceFolder);
            await ConvertAudioAsync(sourceFolder, work, pack, manifest, built, cancel);
            await CopyLogosAsync(sourceFolder, work, pack, manifest, cancel);
            manifest["specVersion"] = AcrolInfo.SpecVersion;

            // A station that was unpacked and comes out different says so, and names the station it is a changed version of.
            string files = FileHashes(work);
            if (built?.From is { } from && manifest[PackUnpacker.EditField] == null && ContentHash(files, manifest) != from)
                manifest[PackUnpacker.EditField] = new JObject { ["original"] = from };
            manifest["build"] = new JObject
            {
                ["tool"] = "acrol",
                ["toolVersion"] = toolVersion,
                ["date"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                ["contentHash"] = ContentHash(files, manifest),
                ["loudnessTargetLufs"] = TargetLufs
            };
            await File.WriteAllTextAsync(Path.Combine(work, AcrolInfo.ManifestFileName), manifest.ToString(Formatting.Indented) + "\n", cancel);

            Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
            WriteZip(work, partial);

            // Lengths are known only now, so this can find problems the source could not show, such as an intro longer than its song.
            LoadResult check = PackLoader.Load(partial);
            if (!check.HasErrors) File.Move(partial, outputFile, overwrite: true);
            return new BuildResult(outputFile, check);
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        }
    }

    /// <summary>Building again replaces the previous result, but never another station or an unrelated file.</summary>
    private static void CheckOutput(string file, string id)
    {
        if (!string.Equals(Path.GetExtension(file), AcrolInfo.PackExtension, StringComparison.OrdinalIgnoreCase))
            throw new BuildException($"The output file must end with {AcrolInfo.PackExtension}.");
        if (Directory.Exists(file)) throw new BuildException($"\"{file}\" is a folder.");
        if (File.Exists(file) && PackLoader.Load(file).Pack?.Id != id)
            throw new BuildException($"\"{file}\" exists and is not an earlier build of \"{id}\". Delete it or choose another name with --output.");
    }

    private static JObject ReadManifest(string path)
    {
        using var reader = new JsonTextReader(File.OpenText(path)) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    private async Task ConvertAudioAsync(string source, string work, StationPack pack, JObject manifest, BuiltNote? built, CancellationToken cancel)
    {
        var jobs = new List<(AudioItem Item, JObject Json, string Target)>();
        void Add(string list, string prefix, IReadOnlyList<AudioItem> items)
        {
            // The prefix also keeps ids such as "con" from becoming file names Windows refuses.
            for (int i = 0; i < items.Count; i++) jobs.Add((items[i], (JObject)manifest[list]![i]!, $"audio/{prefix}-{items[i].Id}.ogg"));
        }
        Add("tracks", "track", pack.Tracks);
        Add("segments", "segment", pack.Segments);
        Add("idents", "ident", pack.Idents);
        Add("ads", "ad", pack.Ads);

        int done = 0;
        var problems = new List<string>();
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = cancel };
        await Parallel.ForEachAsync(jobs, options, async (job, token) =>
        {
            try
            {
                string target = Path.Combine(work, job.Target);

                // A sound that came out of a build and is still the same is finished: encoding it again would only cost quality.
                if (built?.Unchanged(source, job.Item, TargetLufs) is { } measured)
                {
                    File.Copy(Path.Combine(source, job.Item.File), target);
                    lock (jobs)
                    {
                        job.Json["file"] = job.Target;
                        foreach ((string field, JToken value) in measured)
                            if (job.Json[field] is not JValue { Type: JTokenType.Float or JTokenType.Integer } now || (double)now != (double)value) job.Json[field] = value;
                        report(new BuildStep(++done, jobs.Count, string.Create(CultureInfo.InvariantCulture, $"{job.Item.File}: used as it is, {(int)measured["durationMs"] / 1000.0:0.0} s")));
                    }
                    return;
                }
                if (ffmpeg == null) throw new BuildException(NewSound);
                (Loudness before, Loudness after, SoundPart part) = await ConvertAsync(Path.Combine(source, job.Item.File), target, job.Item, token);
                int ms = VorbisDurationMs(target);
                lock (jobs)
                {
                    job.Json["file"] = job.Target;
                    job.Json["durationMs"] = ms;
                    MoveMarker(job.Json, "introEndMs", part, ms);
                    MoveMarker(job.Json, "outroStartMs", part, ms);
                    job.Json["loudnessLufs"] = after.Lufs;
                    job.Json["truePeakDb"] = after.TruePeakDb;
                    foreach (string field in Shaping) job.Json.Remove(field);       // they are in the sound now
                    report(new BuildStep(++done, jobs.Count, string.Create(CultureInfo.InvariantCulture, $"{job.Item.File}: {before.Lufs:0.0} -> {after.Lufs:0.0} LUFS, {ms / 1000.0:0.0} s{Trimmed(part, job.Item)}{(after.Lufs < TargetLufs + job.Item.GainDb - 0.5 ? " (kept quieter: strong peaks)" : "")}")));
                }
            }
            catch (BuildException e)
            {
                lock (jobs) problems.Add($"{job.Item.File}: {e.Message}");      // carry on, to report every bad file at once
            }
        });
        if (problems.Count > 0) throw new BuildException(string.Join(Environment.NewLine, problems.Order(StringComparer.Ordinal)));
    }

    /// <summary>Cuts silence at both ends, keeping a little of it.</summary>
    /// <param name="sound">Where the sound first rises above the level of silence, and where it falls below it for good.</param>
    public static SoundPart Trim(SoundPart sound)
    {
        double start = Math.Max(0, sound.Start - KeptBefore), end = Math.Min(sound.Length, sound.End + KeptAfter);
        if (end - start < ShortestAfterTrim) end = Math.Min(sound.Length, start + ShortestAfterTrim);
        if (end - start < ShortestAfterTrim) start = Math.Max(0, end - ShortestAfterTrim);
        return new SoundPart(start, end, sound.Length);
    }

    /// <summary>
    /// The part of a file that plays: from and to where its author says, and where they say nothing, without the silence.
    /// </summary>
    /// <param name="sound">Where the sound of the file is, as <see cref="Ffmpeg.FindSoundAsync"/> found it.</param>
    internal static SoundPart Kept(SoundPart sound, AudioItem item)
    {
        SoundPart automatic = Trim(sound);
        if (item.TrimStartMs / 1000.0 >= sound.Length) throw new BuildException("It starts after the end of its file.");
        double start = item.TrimStartMs / 1000.0 ?? automatic.Start, end = Math.Min(item.TrimEndMs / 1000.0 ?? automatic.End, sound.Length);
        if (item.FadeOutMs > 0) end = Math.Min(end, sound.Length - BeforeTheEnd);
        if (end - start < ShortestSound) throw new BuildException(string.Create(CultureInfo.InvariantCulture, $"Less than {ShortestSound} s is left between its start and its end."));
        return new SoundPart(start, end, sound.Length);
    }

    /// <summary>Fades as long as asked, or as long as the sound allows: the fade-in first.</summary>
    internal static Fades FadesOf(AudioItem item, SoundPart part)
    {
        double length = part.End - part.Start, fadeIn = Math.Min(item.FadeInMs / 1000.0, length);
        return new Fades(fadeIn, Math.Min(item.FadeOutMs / 1000.0, length - fadeIn));
    }

    private static string Trimmed(SoundPart part, AudioItem item)
    {
        double cut = part.Start + part.Length - part.End;
        return cut < 0.05 ? "" : string.Create(CultureInfo.InvariantCulture, $", {cut:0.0} s {(item.TrimStartMs == null && item.TrimEndMs == null ? "of silence " : "")}cut");
    }

    /// <summary>Authors place markers in their own file. One that was beyond its end stays so, and is reported later.</summary>
    private static void MoveMarker(JObject json, string field, SoundPart part, int newLengthMs)
    {
        if ((int?)json[field] is not int at) return;
        int moved = Math.Max(0, at - (int)Math.Round(part.Start * 1000));
        json[field] = at <= part.Length * 1000 ? Math.Min(moved, newLengthMs) : moved;
    }

    private async Task<(Loudness Before, Loudness After, SoundPart Part)> ConvertAsync(string source, string target, AudioItem item, CancellationToken cancel)
    {
        Ffmpeg ffmpeg = Tool;
        Loudness before = await ffmpeg.MeasureAsync(source, cancel);
        if (before.Lufs < -70) throw new BuildException("The file is silent, or too short to measure (0.4 s at least).");

        SoundPart part = Kept(await ffmpeg.FindSoundAsync(source, before.Lufs - SilenceBelowLoudness, cancel), item);
        Fades fades = FadesOf(item, part);
        if (item.TrimStartMs != null || item.TrimEndMs != null)
        {
            // What counts is how loud the part that plays is. The rest of the file may be far from it.
            before = await ffmpeg.MeasureAsync(source, part, 0, null, cancel);
            if (before.Lufs < -70) throw new BuildException("Between its start and its end the file is silent, or too short to measure (0.4 s at least).");
        }

        double wanted = TargetLufs + item.GainDb;
        double gain = wanted - before.Lufs, maxGain = gain + MaxExtraGainDb;
        double ceiling = StartCeilingDb;
        for (int attempt = 1; ; attempt++)
        {
            // Music that already has room is only turned up or down; the limiter steps in when peaks would not fit.
            bool limit = before.TruePeakDb + gain > ceiling;
            await ffmpeg.EncodeAsync(source, target, part, gain, limit ? ceiling : null, fades, cancel);
            Loudness after = await ffmpeg.MeasureAsync(target, cancel);
            // A sound is as loud as it is between its fades. Counting them would have it, and later a game, turned up to make up for them.
            if (fades != default) after = after with { Lufs = (await ffmpeg.MeasureAsync(source, part, gain, limit ? ceiling : null, cancel)).Lufs };
            double excess = after.TruePeakDb - MaxTruePeakDb;

            // Limiting takes some loudness away: make up for it, within reason. Spiky sound may stay a little quiet.
            double missing = limit ? Math.Min(wanted - after.Lufs, maxGain - gain) : 0;
            bool loudEnough = missing <= LoudnessTolerance;
            if (excess <= 0 && (loudEnough || attempt == MaxAttempts)) return (before, after, part);
            if (attempt == MaxAttempts) throw new BuildException($"Peaks stay above {MaxTruePeakDb} dB after {MaxAttempts} attempts.");
            if (excess > 0) ceiling -= excess + 0.1;
            if (!loudEnough) gain += missing;
        }
    }

    private async Task CopyLogosAsync(string source, string work, StationPack pack, JObject manifest, CancellationToken cancel)
    {
        Copy("logo", pack.Logo, "logo.png");
        if (pack.LogoMono != null) Copy("logoMono", pack.LogoMono, "logo-mono.png");
        if (pack.LogoSmall != null) Copy("logoSmall", pack.LogoSmall, "logo-small.png");
        else
        {
            await Tool.ResizeAsync(Path.Combine(work, "logo.png"), Path.Combine(work, "logo-small.png"), 128, cancel);
            manifest["logoSmall"] = "logo-small.png";
        }

        void Copy(string field, string from, string to)
        {
            File.WriteAllBytes(Path.Combine(work, to), File.ReadAllBytes(Path.Combine(source, from)));
            manifest[field] = to;
        }
    }

    private static IEnumerable<string> Files(string work) =>
        Directory.GetFiles(work, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(work, f).Replace('\\', '/')).Order(StringComparer.Ordinal);

    /// <summary>The hash and the name of every file, one per line.</summary>
    private static string FileHashes(string work)
    {
        var list = new StringBuilder();
        foreach (string file in Files(work))
        {
            using FileStream s = File.OpenRead(Path.Combine(work, file));
            list.Append(Convert.ToHexStringLower(SHA256.HashData(s))).Append(' ').Append(file).Append('\n');
        }
        return list.ToString();
    }

    /// <summary>One hash over every file and the manifest without its build field.</summary>
    private static string ContentHash(string fileHashes, JObject manifest)
    {
        var content = (JObject)manifest.DeepClone();
        content.Remove("build");
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fileHashes + content.ToString(Formatting.None))));
    }

    private static void WriteZip(string work, string target)
    {
        using var zip = new ZipArchive(File.Create(target), ZipArchiveMode.Create);
        foreach (string file in Files(work))
            zip.CreateEntryFromFile(Path.Combine(work, file), file, file.EndsWith(".json", StringComparison.Ordinal) ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
    }

    /// <summary>Length according to the last page of an Ogg Vorbis file at 48 kHz.</summary>
    internal static int VorbisDurationMs(string file)
    {
        using FileStream s = File.OpenRead(file);
        var tail = new byte[(int)Math.Min(s.Length, 65536 + 512)];      // a page is at most about 64 KB
        s.Seek(-tail.Length, SeekOrigin.End);
        s.ReadExactly(tail);
        int page = tail.AsSpan().LastIndexOf("OggS"u8);
        if (page < 0 || page + 14 > tail.Length) throw new BuildException("ffmpeg wrote an incomplete file.");
        return (int)Math.Max(1, BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(page + 6)) / 48);
    }
}

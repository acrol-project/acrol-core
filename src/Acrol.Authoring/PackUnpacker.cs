using System.Security.Cryptography;
using Acrol.Core;
using Acrol.Core.Model;
using Acrol.Core.Packs;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Acrol.Authoring;

/// <summary>Turns a finished station back into a folder that can be changed and built again without losing sound quality.</summary>
public static class PackUnpacker
{
    /// <summary>
    /// The field that <see cref="PackBuilder"/> writes into a station that was unpacked and changed:
    /// { "original": the content hash of the station it was unpacked from }.
    /// </summary>
    public const string EditField = "x-acrol-edit";

    /// <summary>The content hash of the station that a pack or a folder is a changed version of, or null when it is none.</summary>
    public static string? EditOf(string packOrFolder)
    {
        try
        {
            using PackFiles files = PackFiles.Open(packOrFolder);
            if (files.Find(AcrolInfo.ManifestFileName) is not { } manifest) return null;
            using var reader = new JsonTextReader(new StreamReader(files.OpenRead(manifest))) { DateParseHandling = DateParseHandling.None, MaxDepth = 32 };
            return EditOf(JObject.Load(reader));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The same, for a manifest that was read already.</summary>
    public static string? EditOf(JObject manifest) => (manifest[EditField] as JObject)?["original"] is JValue { Type: JTokenType.String } original ? (string?)original : null;

    /// <summary>
    /// Writes the files of a built pack into a new folder, as a source pack. A note next to them lists the sounds that
    /// are already finished, so that <see cref="PackBuilder"/> uses them as they are.
    /// </summary>
    /// <param name="folder">Must not exist yet, or be empty.</param>
    public static StationPack Unpack(string packFile, string folder)
    {
        LoadResult loaded = PackLoader.Load(packFile);
        if (loaded.Pack is not { } pack)
            throw new BuildException(loaded.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error)?.ToString() ?? $"\"{packFile}\" cannot be read.");
        if (pack.Build is not { } build) throw new BuildException("This station is not finished yet, so there is nothing to unpack: it is changed in the folder it is made in.");
        folder = Path.GetFullPath(folder);
        if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) throw new BuildException($"\"{folder}\" is not empty.");

        // Written next to its place first, so that a failure leaves no half station behind.
        string partial = folder.TrimEnd(Path.DirectorySeparatorChar) + ".partial";
        if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
        try
        {
            Directory.CreateDirectory(partial);
            var note = new BuiltNote(build.ContentHash, build.LoudnessTargetLufs);
            using (PackFiles files = PackFiles.Open(packFile))
            {
                JObject manifest;
                using (var reader = new JsonTextReader(new StreamReader(files.OpenRead(files.Find(AcrolInfo.ManifestFileName)!))) { DateParseHandling = DateParseHandling.None })
                    manifest = JObject.Load(reader);
                manifest.Remove("build");
                File.WriteAllText(Path.Combine(partial, AcrolInfo.ManifestFileName), manifest.ToString(Formatting.Indented) + "\n");

                // Only what the station names: a pack may hold anything else.
                foreach (string image in new[] { pack.Logo, pack.LogoSmall, pack.LogoMono }.OfType<string>().Distinct()) Extract(files, image, partial);
                foreach (AudioItem item in PackBuilder.Items(pack))
                {
                    string written = Extract(files, item.File, partial);
                    note.Add(item, written);
                }
            }
            note.Write(partial);
            if (Directory.Exists(folder)) Directory.Delete(folder);
            Directory.Move(partial, folder);
        }
        finally
        {
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
        }
        return pack;
    }

    /// <summary>The content hash of the pack a folder was unpacked from, or null when the folder was not made by <see cref="Unpack"/>.</summary>
    public static string? UnpackedFrom(string folder) => BuiltNote.Read(folder)?.From;

    private static string Extract(PackFiles files, string path, string folder)
    {
        string target = Path.GetFullPath(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
        if (!target.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new BuildException($"\"{path}\" would be written outside the folder.");
        if (File.Exists(target)) return target;      // named twice
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using Stream from = files.OpenRead(files.Find(path)!);
        using FileStream to = File.Create(target);
        from.CopyTo(to);
        return target;
    }
}

/// <summary>
/// The note that <see cref="PackUnpacker"/> leaves in a folder: which sound files came out of a build, and what was
/// measured then. A file that is still the same is not encoded a second time.
/// </summary>
internal sealed class BuiltNote
{
    public const string FileName = ".acrol-built.json";
    private const string About = "ACROL wrote this file when it unpacked this station. It lists the sounds that are already finished, so that building the station " +
        "again uses them as they are instead of compressing them a second time. Without this file, every sound is encoded again.";
    private static readonly string[] Computed = ["durationMs", "loudnessLufs", "truePeakDb"];
    private readonly JObject _sounds;

    public BuiltNote(string from, double targetLufs) : this(from, targetLufs, []) { }

    private BuiltNote(string? from, double targetLufs, JObject sounds) => (From, TargetLufs, _sounds) = (from, targetLufs, sounds);

    /// <summary>The content hash of the pack the folder was unpacked from.</summary>
    public string? From { get; }

    public double TargetLufs { get; }

    /// <summary>Reads the note of a folder. Null when there is none, or it cannot be understood: then every sound is encoded.</summary>
    public static BuiltNote? Read(string folder)
    {
        try
        {
            string file = Path.Combine(folder, FileName);
            if (!File.Exists(file)) return null;
            using var reader = new JsonTextReader(File.OpenText(file)) { DateParseHandling = DateParseHandling.None };
            JObject json = JObject.Load(reader);
            if (json["sounds"] is not JObject sounds || json["loudnessTargetLufs"]?.Type is not (JTokenType.Float or JTokenType.Integer)) return null;
            return new BuiltNote((string?)(json["from"] as JValue), (double)json["loudnessTargetLufs"]!, sounds);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidCastException or FormatException)
        {
            return null;
        }
    }

    public void Add(AudioItem item, string file)
    {
        if (_sounds[item.File] != null) return;
        _sounds[item.File] = new JObject
        {
            ["sha256"] = Hash(file), ["gainDb"] = item.GainDb, ["durationMs"] = item.DurationMs, ["loudnessLufs"] = item.LoudnessLufs, ["truePeakDb"] = item.TruePeakDb
        };
    }

    public void Write(string folder) => File.WriteAllText(Path.Combine(folder, FileName),
        new JObject { ["about"] = About, ["from"] = From, ["loudnessTargetLufs"] = TargetLufs, ["sounds"] = _sounds }.ToString(Formatting.Indented) + "\n");

    /// <summary>
    /// What was measured for a sound when it was built, or null when it has to be encoded: it is new, its file is no
    /// longer the same, it is wanted louder or quieter than it was made, or it is to start, end or fade elsewhere.
    /// </summary>
    public IReadOnlyDictionary<string, JToken>? Unchanged(string folder, AudioItem item, double targetLufs)
    {
        try
        {
            if (TargetLufs != targetLufs || item.IsShaped || _sounds[item.File] is not JObject known) return null;
            if ((string?)(known["sha256"] as JValue) is not { } hash || known["gainDb"]?.Type is not (JTokenType.Float or JTokenType.Integer) || (double)known["gainDb"]! != item.GainDb) return null;
            var measured = new Dictionary<string, JToken>();
            foreach (string field in Computed)
            {
                if (known[field]?.Type is not (JTokenType.Float or JTokenType.Integer)) return null;
                measured[field] = known[field]!.DeepClone();
            }
            string file = Path.Combine(folder, item.File.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(file) && Hash(file) == hash ? measured : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;        // the build then says what is wrong with the file
        }
    }

    private static string Hash(string file)
    {
        using FileStream s = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(s));
    }
}

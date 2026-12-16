namespace Acrol.Authoring;

/// <summary>Which sound files can go into a station.</summary>
public static class SoundFiles
{
    /// <summary>Endings a source pack accepts as they are.</summary>
    private static readonly string[] Direct = [".mp3", ".flac", ".wav", ".ogg"];

    /// <summary>Other endings people have, with ffmpeg's name for the container.</summary>
    private static readonly Dictionary<string, string> Others = new()
    {
        [".oga"] = "ogg", [".opus"] = "ogg", [".m4a"] = "mov", [".aac"] = "aac", [".wma"] = "asf", [".aif"] = "aiff", [".aiff"] = "aiff"
    };

    public static IReadOnlyList<string> Extensions { get; } = [.. Direct, .. Others.Keys];

    private static string Extension(string file) => Path.GetExtension(file).ToLowerInvariant();

    public static bool Accepts(string file) => Extensions.Contains(Extension(file));

    /// <summary>The ending the file gets in a source pack.</summary>
    public static string PackExtension(string file) =>
        Direct.Contains(Extension(file)) ? Extension(file) : Container(file) == "ogg" ? ".ogg" : ".flac";

    /// <summary>Whether the file has to be converted, rather than copied, to get that ending.</summary>
    public static bool NeedsConversion(string file) => PackExtension(file) == ".flac" && Extension(file) != ".flac";

    internal static string Container(string file) => Others.GetValueOrDefault(Extension(file)) ?? Extension(file).TrimStart('.');
}

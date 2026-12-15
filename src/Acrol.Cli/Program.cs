using System.Reflection;
using Acrol.Cli;
using Acrol.Cli.Building;
using Acrol.Core;
using Acrol.Core.Packs;

string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

return args switch
{
    ["validate", .. var packs] when packs.Length > 0 => Validate(packs),
    ["build", var folder, .. var options] when ReadOptions(options) is { } o => await BuildAsync(folder, o),
    ["example", var folder] => Example(folder),
    [] or ["--help"] or ["-h"] => Help(Console.Out, 0),
    _ => Help(Console.Error, 2)
};

int Help(TextWriter output, int exitCode)
{
    output.WriteLine($"acrol {version} (Station Pack Format {AcrolInfo.SpecVersion})");
    output.WriteLine();
    output.WriteLine("  acrol example <folder>     Create a small working station pack with generated audio.");
    output.WriteLine("  acrol validate <pack>...   Check pack folders or .radiopack files.");
    output.WriteLine("  acrol build <folder>       Make a .radiopack to share and play. Needs ffmpeg 5.1 or newer.");
    output.WriteLine("      --output <file>        Default: <station id>.radiopack in the current folder.");
    output.WriteLine("      --ffmpeg <program>     Default: ffmpeg on your PATH.");
    output.WriteLine();
    output.WriteLine("Exit code: 0 fine, 1 errors found, 2 wrong usage.");
    return exitCode;
}

static Dictionary<string, string>? ReadOptions(string[] options)
{
    var result = new Dictionary<string, string>();
    for (int i = 0; i < options.Length; i += 2)
        if (options[i] is not ("--output" or "--ffmpeg") || i + 1 == options.Length || !result.TryAdd(options[i], options[i + 1])) return null;
    return result;
}

static int Validate(string[] packs)
{
    bool failed = false;
    foreach (string path in packs)
    {
        LoadResult result = PackLoader.Load(path);
        foreach (Diagnostic d in result.Diagnostics) Console.WriteLine(d);
        int errors = result.Diagnostics.Count(d => d.Severity == Severity.Error), warnings = result.Diagnostics.Count - errors;
        failed |= result.HasErrors;
        Console.WriteLine(result.Pack is { } pack
            ? $"{path}: valid {(pack.IsBuilt ? "built" : "source")} pack \"{pack.Name}\", {pack.Tracks.Count} tracks, {warnings} warning(s)"
            : $"{path}: not valid, {errors} error(s), {warnings} warning(s)");
    }
    return failed ? 1 : 0;
}

async Task<int> BuildAsync(string folder, Dictionary<string, string> options)
{
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;        // let the build remove its temporary files first
        stop.Cancel();
    };
    try
    {
        if (!Directory.Exists(folder)) throw new BuildException($"\"{folder}\" is not a folder. Build works on a source pack's folder.");
        LoadResult source = PackLoader.Load(folder);
        foreach (Diagnostic d in source.Diagnostics) Console.WriteLine(d);
        if (source.Pack is not { } pack) throw new BuildException("The pack has errors. Nothing was built.");

        Ffmpeg ffmpeg = await Ffmpeg.FindAsync(options.GetValueOrDefault("--ffmpeg", "ffmpeg"), stop.Token);
        string output = options.GetValueOrDefault("--output", pack.Id + AcrolInfo.PackExtension);
        BuildResult result = await new PackBuilder(ffmpeg, version, Console.WriteLine).BuildAsync(folder, pack, output, stop.Token);

        // Only what the build brought to light: the rest was printed above.
        var known = source.Diagnostics.Select(d => (d.Code, d.Path)).ToHashSet();
        foreach (Diagnostic d in result.Check.Diagnostics.Where(d => !known.Contains((d.Code, d.Path)))) Console.WriteLine(d);
        if (result.Check.HasErrors) throw new BuildException("The finished pack has errors. Nothing was written.");
        Console.WriteLine($"Built {result.File} ({new FileInfo(result.File).Length / 1048576.0:0.0} MB)");
        return 0;
    }
    catch (OperationCanceledException)
    {
        Console.Error.WriteLine("Stopped. Nothing was written.");
        return 1;
    }
    catch (Exception e) when (e is BuildException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
}

static int Example(string folder)
{
    try
    {
        ExamplePack.Write(folder);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
    Console.WriteLine($"Created {folder}. Edit station.json, replace the audio, then run: acrol validate \"{folder}\"");
    return 0;
}

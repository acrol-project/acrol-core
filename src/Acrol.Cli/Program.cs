using System.Reflection;
using Acrol.Cli;
using Acrol.Core;
using Acrol.Core.Packs;

return args switch
{
    ["validate", .. var packs] when packs.Length > 0 => Validate(packs),
    ["example", var folder] => Example(folder),
    [] or ["--help"] or ["-h"] => Help(Console.Out, 0),
    _ => Help(Console.Error, 2)
};

static int Help(TextWriter output, int exitCode)
{
    string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
    output.WriteLine($"acrol {version} (Station Pack Format {AcrolInfo.SpecVersion})");
    output.WriteLine();
    output.WriteLine("  acrol example <folder>     Create a small working station pack with generated audio.");
    output.WriteLine("  acrol validate <pack>...   Check pack folders or .radiopack files.");
    output.WriteLine();
    output.WriteLine("Exit code: 0 fine, 1 errors found, 2 wrong usage.");
    return exitCode;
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

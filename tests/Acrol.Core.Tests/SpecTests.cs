using System.Text.RegularExpressions;
using Acrol.Core.Packs;
using Newtonsoft.Json.Linq;

namespace Acrol.Core.Tests;

/// <summary>Keeps the published schema, the specification and the reader in step, since they are written separately.</summary>
public class SpecTests
{
    private static readonly string Root = FindRoot();

    private static readonly JObject Definitions =
        (JObject)JObject.Parse(File.ReadAllText(Path.Combine(Root, "spec", "station-pack-v1.schema.json")))["$defs"]!;

    private static IEnumerable<JProperty> Objects => Definitions.Properties().Where(d => (string?)d.Value["type"] == "object");

    private static string FindRoot()
    {
        string folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Acrol.sln"))) folder = Path.GetDirectoryName(folder)!;
        return folder;
    }

    /// <summary>Where an object of the format sits in a manifest.</summary>
    private static string Place(string kind) => kind switch
    {
        "host" or "track" or "segment" or "ident" or "ad" => kind + "s[0]",
        "break" or "probabilities" => "rotation." + kind,
        "everyTracks" => "rotation.break.everyTracks",
        _ => kind
    };

    /// <summary>Reads a manifest holding only one, empty, object of the given kind.</summary>
    private static (ManifestReader Reader, List<Diagnostic> Found) ReadEmpty(string kind)
    {
        JToken value = new JObject();
        if (kind != "station")
            foreach (string part in Place(kind).Split('.').Reverse())
                value = part.EndsWith("[0]") ? new JObject { [part[..^3]] = new JArray(value) } : new JObject { [part] = value };
        var found = new DiagnosticList();
        var reader = new ManifestReader(found);
        reader.Read(value.ToString());
        return (reader, found.Items);
    }

    [Fact]
    public void Reader_and_schema_know_and_require_the_same_fields()
    {
        Assert.Equal(13, Objects.Count());
        foreach (JProperty definition in Objects)
        {
            (ManifestReader reader, List<Diagnostic> found) = ReadEmpty(definition.Name);

            var inSchema = ((JObject)definition.Value["properties"]!).Properties().Select(p => p.Name).OrderBy(n => n);
            Assert.Equal(inSchema, reader.FieldsRead[definition.Name].OrderBy(n => n));

            string prefix = definition.Name == "station" ? "" : Place(definition.Name) + ".";
            var asked = found.Where(d => d.Code == "missing-field" && d.Path.StartsWith(prefix)).Select(d => d.Path[prefix.Length..]).OrderBy(n => n);
            Assert.Equal((definition.Value["required"]?.Values<string>() ?? []).OrderBy(n => n), asked);
        }
    }

    [Fact]
    public void Every_reported_code_is_documented()
    {
        string spec = File.ReadAllText(Path.Combine(Root, "spec", "station-pack-v1.md"));
        List<string> codes = Directory.GetFiles(Path.Combine(Root, "src", "Acrol.Core", "Packs"), "*.cs")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\.(Error|Warn)\(""([a-z-]+)""").Select(m => m.Groups[2].Value)).Distinct().ToList();
        Assert.True(codes.Count > 15);
        Assert.All(codes, c => Assert.Contains($"| `{c}` |", spec));
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Acrol.Core.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Acrol.Core.Packs
{
    /// <summary>Collects findings, with their place in the manifest.</summary>
    internal sealed class DiagnosticList
    {
        private readonly Dictionary<string, int> _lines = new Dictionary<string, int>();
        public List<Diagnostic> Items { get; } = new List<Diagnostic>();

        public void Error(string code, string path, string message) => Items.Add(new Diagnostic(Severity.Error, code, path, Line(path), message));
        public void Warn(string code, string path, string message) => Items.Add(new Diagnostic(Severity.Warning, code, path, Line(path), message));
        public void Remember(string path, JToken token) { if (token is IJsonLineInfo info && info.HasLineInfo()) _lines[path] = info.LineNumber; }

        /// <summary>The line of a place, or of the closest object around it when the place itself is missing.</summary>
        private int Line(string path)
        {
            for (string p = path; ; p = p.Substring(0, Math.Max(p.LastIndexOf('.'), 0)))
            {
                if (_lines.TryGetValue(p, out int line)) return line;
                if (p.Length == 0) return 0;
            }
        }
    }

    /// <summary>
    /// Turns station.json into a <see cref="StationPack"/>, checking everything that can be checked without opening
    /// other files. Reports every problem it finds, not only the first.
    /// </summary>
    internal sealed class ManifestReader
    {
        private static readonly Regex IdPattern = new Regex("^[a-z0-9][a-z0-9-]{1,62}$", RegexOptions.CultureInvariant);
        private static readonly Regex SpecVersionPattern = new Regex(@"^(\d{1,4})\.(\d{1,4})$", RegexOptions.CultureInvariant);
        private static readonly Regex SemVerPattern = new Regex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant);
        private static readonly Regex LanguagePattern = new Regex("^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$", RegexOptions.CultureInvariant);
        private static readonly Regex HashPattern = new Regex("^sha256:[0-9a-f]{64}$", RegexOptions.CultureInvariant);

        private readonly DiagnosticList _out;

        /// <summary>Fields read per kind of object, so that tests can compare them with the published schema.</summary>
        internal Dictionary<string, HashSet<string>> FieldsRead { get; } = new Dictionary<string, HashSet<string>>();

        public ManifestReader(DiagnosticList diagnostics) { _out = diagnostics; }

        public StationPack? Read(string json)
        {
            JObject root;
            try
            {
                using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 32 })
                {
                    JToken token = JToken.ReadFrom(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    while (reader.Read())
                        if (reader.TokenType != JsonToken.Comment) throw new JsonReaderException("There is text after the end of the manifest.");
                    if (!(token is JObject o))
                    {
                        _out.Error("invalid-json", "", "The manifest must be a JSON object.");
                        return null;
                    }
                    root = o;
                }
            }
            catch (JsonException e)
            {
                _out.Error("invalid-json", "", e.Message);
                return null;
            }

            var pack = new StationPack();
            var f = new Fields(this, "station", root, "");

            // A different major version may mean anything: stop here and do not report nonsense about the rest.
            pack.SpecVersion = f.Text("specVersion", required: true) ?? "";
            if (pack.SpecVersion.Length > 0)
            {
                Match m = SpecVersionPattern.Match(pack.SpecVersion);
                if (!m.Success) _out.Error("invalid-value", "specVersion", "Expected a version such as \"1.0\".");
                else
                {
                    string[] known = AcrolInfo.SpecVersion.Split('.');
                    if (m.Groups[1].Value != known[0])
                    {
                        _out.Error("unsupported-version", "specVersion", $"This tool reads version {known[0]}.x of the format, the pack uses {pack.SpecVersion}.");
                        return null;
                    }
                    if (int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) > int.Parse(known[1], CultureInfo.InvariantCulture))
                        _out.Warn("newer-version", "specVersion", $"The pack uses {pack.SpecVersion}, newer than {AcrolInfo.SpecVersion}. Newer fields are ignored.");
                }
            }

            pack.Id = f.Id("id", required: true) ?? "";
            pack.Name = f.Text("name", required: true, max: 40) ?? "";
            pack.ShortName = f.Text("shortName", max: 16);
            pack.Version = f.Text("version", pattern: SemVerPattern, expected: "a version such as \"1.2.0\"");
            pack.Tagline = f.Text("tagline", max: 120);
            pack.Frequency = f.Text("frequency", max: 16);
            pack.Genre = f.Text("genre", max: 40);
            pack.Language = f.Text("language", pattern: LanguagePattern, expected: "a language code such as \"en\" or \"fr-CA\"");
            pack.Authors = f.TextList("authors", max: 80);
            pack.Logo = f.FilePath("logo", required: true) ?? "";
            pack.LogoSmall = f.FilePath("logoSmall");
            pack.LogoMono = f.FilePath("logoMono");

            if (f.Object("source", "source") is Fields source)
            {
                pack.SourceType = source.Text("type", required: true) ?? "local";
                if (pack.SourceType != "local") _out.Error("unsupported-source", "source.type", $"Source \"{pack.SourceType}\" is not supported. Version 1 only has \"local\".");
                source.Done();
            }

            // "build" first: built packs need fields that source packs leave out.
            if (f.Object("build", "build") is Fields build)
            {
                pack.Build = new BuildInfo
                {
                    Tool = build.Text("tool", required: true) ?? "",
                    ToolVersion = build.Text("toolVersion", required: true) ?? "",
                    Date = build.Text("date", required: true) ?? "",
                    ContentHash = build.Text("contentHash", required: true, pattern: HashPattern, expected: "\"sha256:\" and 64 hexadecimal digits") ?? "",
                    LoudnessTargetLufs = build.Number("loudnessTargetLufs", -70, 0, required: true) ?? 0
                };
                build.Done();
            }
            bool built = pack.IsBuilt;

            pack.Hosts = f.List("hosts", "host", h => new Host { Id = h.Id("id", required: true) ?? "", Name = h.Text("name", required: true, max: 60) ?? "" });

            pack.Tracks = f.List("tracks", "track", t =>
            {
                var track = new Track
                {
                    Title = t.Text("title", required: true, max: 120) ?? "",
                    Artist = t.Text("artist", required: true, max: 120) ?? "",
                    Album = t.Text("album", max: 120),
                    Year = t.Integer("year", 1000, 9999),
                    ArtistKey = t.Text("artistKey", max: 120),
                    IntroEndMs = t.Integer("introEndMs", 0, int.MaxValue),
                    OutroStartMs = t.Integer("outroStartMs", 0, int.MaxValue)
                };
                Audio(t, track, built);
                return track;
            }, required: true);

            pack.Segments = f.List("segments", "segment", s =>
            {
                var segment = new Segment
                {
                    Kind = s.Choice<SegmentKind>("kind", required: true) ?? SegmentKind.Chatter,
                    Host = s.Id("host"),
                    Tracks = s.TextList("tracks", pattern: IdPattern),
                    Overlay = s.Flag("overlay") ?? true
                };
                Audio(s, segment, built);
                return segment;
            });

            pack.Idents = f.List("idents", "ident", i =>
            {
                var ident = new Ident { Kind = i.Choice<IdentKind>("kind") ?? IdentKind.Id };
                Audio(i, ident, built);
                return ident;
            });

            pack.Ads = f.List("ads", "ad", a =>
            {
                var ad = new Ad();
                Audio(a, ad, built);
                return ad;
            });

            if (f.Object("gameContent", "gameContent") is Fields game)
            {
                pack.GameContent = new GameContent { Ads = game.Flag("ads") ?? false, News = game.Flag("news") ?? false };
                game.Done();
            }

            if (f.Object("rotation", "rotation") is Fields rotation) pack.Rotation = ReadRotation(rotation);

            f.Done();
            return pack;
        }

        private static void Audio(Fields f, AudioItem item, bool built)
        {
            item.Id = f.Id("id", required: true) ?? "";
            item.File = f.FilePath("file", required: true) ?? "";
            item.GainDb = f.Number("gainDb", -24, 24) ?? 0;
            item.Weight = f.Number("weight", 0.01, 100) ?? 1;
            item.DurationMs = f.Integer("durationMs", 1, int.MaxValue, required: built);
            item.LoudnessLufs = f.Number("loudnessLufs", -100, 10, required: built);
            item.TruePeakDb = f.Number("truePeakDb", -200, 20, required: built);
            item.TrimStartMs = f.Integer("trimStartMs", 0, int.MaxValue);
            item.TrimEndMs = f.Integer("trimEndMs", 1, int.MaxValue);
            item.FadeInMs = f.Integer("fadeInMs", 0, 60000) ?? 0;
            item.FadeOutMs = f.Integer("fadeOutMs", 0, 60000) ?? 0;
        }

        private static Rotation ReadRotation(Fields f)
        {
            var r = new Rotation
            {
                NoRepeatWindow = f.Integer("noRepeatWindow", 0, 1000),
                ArtistSeparation = f.Integer("artistSeparation", 0, 100),
                CrossfadeMs = f.Integer("crossfadeMs", 0, 20000)
            };
            if (f.Object("break", "break") is Fields b)
            {
                if (b.Object("everyTracks", "everyTracks") is Fields every)
                {
                    r.BreakEveryTracksMin = every.Integer("min", 1, 100, required: true);
                    r.BreakEveryTracksMax = every.Integer("max", 1, 100, required: true);
                    if (r.BreakEveryTracksMin > r.BreakEveryTracksMax) f.Owner._out.Error("invalid-value", every.Path + ".max", "\"max\" is lower than \"min\".");
                    every.Done();
                }
                r.BreakMaxAds = b.Integer("maxAds", 0, 20);
                b.Done();
            }
            if (f.Object("probabilities", "probabilities") is Fields p)
            {
                r.IntroProbability = p.Number("intro", 0, 1);
                r.OutroProbability = p.Number("outro", 0, 1);
                r.ChatterProbability = p.Number("chatter", 0, 1);
                r.SweeperProbability = p.Number("sweeper", 0, 1);
                p.Done();
            }
            f.Done();
            return r;
        }

        /// <summary>Why a path cannot be used in a pack, or null when it can.</summary>
        internal static string? PathProblem(string path)
        {
            if (path.IndexOf('\\') >= 0) return "Use forward slashes.";
            if (path.StartsWith("/", StringComparison.Ordinal) || path.IndexOf(':') >= 0) return "The path must be relative to the pack folder.";
            foreach (string part in path.Split('/'))
            {
                if (part.Length == 0 || part == "." || part == "..") return "The path cannot contain empty, \".\" or \"..\" parts.";
                if (part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal)) return "A file or folder name cannot end with a dot or a space.";
                if (part.Any(c => c < ' ' || "<>\"|?*".IndexOf(c) >= 0)) return "The path contains a character Windows does not allow.";
            }
            return null;
        }

        /// <summary>The fields of one JSON object. Reading a field marks it as known; the rest is reported by <see cref="Done"/>.</summary>
        private sealed class Fields
        {
            private readonly JObject _json;
            private readonly HashSet<string> _known;

            public Fields(ManifestReader owner, string kind, JObject json, string path)
            {
                Owner = owner;
                _json = json;
                Path = path;
                if (!owner.FieldsRead.TryGetValue(kind, out HashSet<string>? known)) owner.FieldsRead[kind] = known = new HashSet<string>();
                _known = known;
                owner._out.Remember(path, json);
            }

            public ManifestReader Owner { get; }
            public string Path { get; }

            private string At(string name) => Path.Length == 0 ? name : Path + "." + name;

            private JToken? Take(string name, bool required, params JTokenType[] types)
            {
                _known.Add(name);
                JToken? value = _json[name];
                if (value == null)
                {
                    if (required) Owner._out.Error("missing-field", At(name), $"\"{name}\" is required.");
                    return null;
                }
                Owner._out.Remember(At(name), value);
                return Check(value, At(name), types) ? value : null;
            }

            private bool Check(JToken value, string at, params JTokenType[] types)
            {
                if (types.Contains(value.Type)) return true;
                string expected = types.Contains(JTokenType.Float) ? "a number"
                    : types[0] == JTokenType.Integer ? "a whole number"
                    : types[0] == JTokenType.Boolean ? "true or false"
                    : types[0] == JTokenType.Array ? "a list"
                    : types[0] == JTokenType.Object ? "an object" : "text";
                Owner._out.Error("wrong-type", at, $"Expected {expected}.");
                return false;
            }

            public string? Text(string name, bool required = false, int max = 200, Regex? pattern = null, string? expected = null)
            {
                JToken? value = Take(name, required, JTokenType.String);
                return value == null ? null : CheckText((string)value!, At(name), max, pattern, expected);
            }

            private string? CheckText(string text, string at, int max, Regex? pattern, string? expected)
            {
                if (text.Trim().Length == 0) Owner._out.Error("invalid-value", at, "The text is empty.");
                else if (text.Length > max) Owner._out.Error("invalid-value", at, $"The text has {text.Length} characters, the limit is {max}.");
                else if (text.Any(char.IsControl)) Owner._out.Error("invalid-value", at, "The text contains line breaks or control characters.");
                else if (pattern != null && !pattern.IsMatch(text)) Owner._out.Error("invalid-value", at, $"Expected {expected}.");
                else return text;
                return null;
            }

            private const string IdRule = "2 to 63 lower-case letters, digits or hyphens, starting with a letter or digit";

            public string? Id(string name, bool required = false) => Text(name, required, pattern: IdPattern, expected: IdRule);

            public string? FilePath(string name, bool required = false)
            {
                string? path = Text(name, required);
                if (path == null) return null;
                string? problem = PathProblem(path);
                if (problem == null) return path;
                Owner._out.Error("unsafe-path", At(name), problem);
                return null;
            }

            public int? Integer(string name, int min, int max, bool required = false)
            {
                JToken? value = Take(name, required, JTokenType.Integer);
                if (value == null) return null;
                // Very large numbers do not fit any integer type; compare as decimal text-safe value.
                bool fits = decimal.TryParse(value.ToString(Formatting.None), NumberStyles.Integer, CultureInfo.InvariantCulture, out decimal number) && number >= min && number <= max;
                if (fits) return (int)number;
                Owner._out.Error("out-of-range", At(name), max == int.MaxValue ? $"Expected a whole number from {min}." : $"Expected a whole number from {min} to {max}.");
                return null;
            }

            public double? Number(string name, double min, double max, bool required = false)
            {
                JToken? value = Take(name, required, JTokenType.Float, JTokenType.Integer);
                if (value == null) return null;
                double number = double.Parse(value.ToString(Formatting.None).Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture);
                if (number >= min && number <= max) return number;
                Owner._out.Error("out-of-range", At(name), string.Format(CultureInfo.InvariantCulture, "Expected a number from {0} to {1}.", min, max));
                return null;
            }

            public bool? Flag(string name)
            {
                JToken? value = Take(name, false, JTokenType.Boolean);
                return value == null ? (bool?)null : (bool)value;
            }

            public T? Choice<T>(string name, bool required = false) where T : struct
            {
                string? text = Text(name, required);
                if (text == null) return null;
                foreach (T option in Enum.GetValues(typeof(T)))
                    if (option.ToString()!.ToLowerInvariant() == text) return option;
                Owner._out.Error("invalid-value", At(name), "Expected one of: " + string.Join(", ", Enum.GetNames(typeof(T)).Select(n => n.ToLowerInvariant())) + ".");
                return null;
            }

            public Fields? Object(string name, string kind)
            {
                JToken? value = Take(name, false, JTokenType.Object);
                return value == null ? null : new Fields(Owner, kind, (JObject)value, At(name));
            }

            public IReadOnlyList<string> TextList(string name, int max = 200, Regex? pattern = null)
            {
                var result = new List<string>();
                if (!(Take(name, false, JTokenType.Array) is JArray array)) return result;
                for (int i = 0; i < array.Count; i++)
                {
                    string at = $"{At(name)}[{i}]";
                    Owner._out.Remember(at, array[i]);
                    if (!Check(array[i], at, JTokenType.String)) continue;
                    string? text = CheckText((string)array[i]!, at, max, pattern, IdRule);
                    if (text != null) result.Add(text);
                }
                return result;
            }

            public IReadOnlyList<T> List<T>(string name, string kind, Func<Fields, T> read, bool required = false)
            {
                var result = new List<T>();
                if (!(Take(name, required, JTokenType.Array) is JArray array)) return result;
                if (required && array.Count == 0) Owner._out.Error("missing-field", At(name), $"\"{name}\" needs at least one entry.");
                for (int i = 0; i < array.Count; i++)
                {
                    string at = $"{At(name)}[{i}]";
                    Owner._out.Remember(at, array[i]);
                    if (!Check(array[i], at, JTokenType.Object)) continue;
                    var fields = new Fields(Owner, kind, (JObject)array[i], at);
                    result.Add(read(fields));
                    fields.Done();
                }
                return result;
            }

            /// <summary>Warns about fields nobody asked for, usually typing mistakes. "x-" fields are free for other tools.</summary>
            public void Done()
            {
                foreach (JProperty p in _json.Properties())
                {
                    if (_known.Contains(p.Name) || p.Name.StartsWith("x-", StringComparison.Ordinal) || Path.Length == 0 && p.Name == "$schema") continue;
                    Owner._out.Remember(At(p.Name), p);
                    Owner._out.Warn("unknown-field", At(p.Name), $"\"{p.Name}\" is not part of the format and is ignored.");
                }
            }
        }
    }
}

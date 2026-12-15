using System.Collections.Generic;
using System.Linq;
using Acrol.Core.Model;

namespace Acrol.Core.Packs
{
    public enum Severity { Warning, Error }

    /// <summary>One finding about a pack.</summary>
    public sealed class Diagnostic
    {
        public Diagnostic(Severity severity, string code, string path, int line, string message)
        {
            Severity = severity;
            Code = code;
            Path = path;
            Line = line;
            Message = message;
        }

        public Severity Severity { get; }

        /// <summary>Stable short name, listed in spec/station-pack-v1.md. Tools can rely on it; the message may change.</summary>
        public string Code { get; }

        /// <summary>Place in the manifest, for example "tracks[2].file". Empty for the pack as a whole.</summary>
        public string Path { get; }

        /// <summary>Line in the manifest, or 0 when there is none.</summary>
        public int Line { get; }

        public string Message { get; }

        public override string ToString()
        {
            string place = Path.Length == 0 ? "" : Line > 0 ? $" {Path} (line {Line})" : $" {Path}";
            return $"{(Severity == Severity.Error ? "error" : "warning")} {Code}:{place} {Message}";
        }
    }

    public sealed class LoadResult
    {
        internal LoadResult(StationPack? pack, IReadOnlyList<Diagnostic> diagnostics)
        {
            Diagnostics = diagnostics;
            Pack = HasErrors ? null : pack;
        }

        /// <summary>The station, or null when the pack has errors.</summary>
        public StationPack? Pack { get; }

        public IReadOnlyList<Diagnostic> Diagnostics { get; }
        public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
    }
}

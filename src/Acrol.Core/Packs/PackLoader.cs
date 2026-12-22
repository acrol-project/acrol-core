using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Acrol.Core.Model;

namespace Acrol.Core.Packs
{
    /// <summary>Loads a pack and checks it completely: the manifest, its references, and the files it names.</summary>
    public static class PackLoader
    {
        private const int MaxManifestBytes = 8 * 1024 * 1024;
        private const int ShortIdentMs = 3000;
        private static readonly string[] SourceAudio = { ".wav", ".flac", ".mp3", ".ogg" };
        private static readonly string[] BuiltAudio = { ".ogg" };

        /// <summary>Loads a pack folder or a .radiopack file. Problems with the pack are reported in the result, not thrown.</summary>
        public static LoadResult Load(string folderOrFile)
        {
            PackFiles files;
            try
            {
                files = PackFiles.Open(folderOrFile);
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
            {
                var failed = new DiagnosticList();
                failed.Error("unreadable-pack", "", e.Message);
                return new LoadResult(null, failed.Items);
            }
            using (files) return Load(files);
        }

        public static LoadResult Load(PackFiles files)
        {
            var found = new DiagnosticList();
            string? manifest = files.Find(AcrolInfo.ManifestFileName);
            if (manifest == null)
            {
                found.Error("missing-manifest", "", $"There is no {AcrolInfo.ManifestFileName} at the top of the pack.");
                return new LoadResult(null, found.Items);
            }

            StationPack? pack = null;
            try
            {
                pack = new ManifestReader(found).Read(ReadText(files, manifest));
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is DecoderFallbackException)
            {
                found.Error("invalid-json", "", e.Message);
            }
            if (pack != null)
            {
                CheckReferences(pack, found);
                CheckFiles(pack, files, found);
            }
            return new LoadResult(pack, found.Items);
        }

        private static string ReadText(PackFiles files, string path)
        {
            using (Stream s = files.OpenRead(path))
            using (var ms = new MemoryStream())
            {
                var buffer = new byte[81920];
                int read;
                while ((read = s.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ms.Write(buffer, 0, read);
                    if (ms.Length > MaxManifestBytes) throw new InvalidDataException("The manifest is larger than 8 MB.");
                }
                ms.Position = 0;
                using (var reader = new StreamReader(ms, new UTF8Encoding(false, throwOnInvalidBytes: true))) return reader.ReadToEnd();
            }
        }

        private static IEnumerable<(string Path, AudioItem Item)> AudioItems(StationPack pack)
        {
            for (int i = 0; i < pack.Tracks.Count; i++) yield return ($"tracks[{i}]", pack.Tracks[i]);
            for (int i = 0; i < pack.Segments.Count; i++) yield return ($"segments[{i}]", pack.Segments[i]);
            for (int i = 0; i < pack.Idents.Count; i++) yield return ($"idents[{i}]", pack.Idents[i]);
            for (int i = 0; i < pack.Ads.Count; i++) yield return ($"ads[{i}]", pack.Ads[i]);
        }

        private static void CheckReferences(StationPack pack, DiagnosticList found)
        {
            void Unique(string list, IEnumerable<string> ids)
            {
                var seen = new Dictionary<string, int>();
                int i = 0;
                foreach (string id in ids)
                {
                    if (id.Length > 0)
                    {
                        if (seen.TryGetValue(id, out int first)) found.Error("duplicate-id", $"{list}[{i}].id", $"\"{id}\" is already used by {list}[{first}].");
                        else seen[id] = i;
                    }
                    i++;
                }
            }
            Unique("hosts", pack.Hosts.Select(x => x.Id));
            Unique("tracks", pack.Tracks.Select(x => x.Id));
            Unique("segments", pack.Segments.Select(x => x.Id));
            Unique("idents", pack.Idents.Select(x => x.Id));
            Unique("ads", pack.Ads.Select(x => x.Id));

            var hosts = new HashSet<string>(pack.Hosts.Select(h => h.Id));
            var tracks = new HashSet<string>(pack.Tracks.Select(t => t.Id));
            for (int i = 0; i < pack.Segments.Count; i++)
            {
                Segment s = pack.Segments[i];
                if (s.Host != null && !hosts.Contains(s.Host)) found.Error("unknown-reference", $"segments[{i}].host", $"There is no host \"{s.Host}\".");
                foreach (string t in s.Tracks.Where(t => !tracks.Contains(t))) found.Error("unknown-reference", $"segments[{i}].tracks", $"There is no track \"{t}\".");
                if (s.Kind == SegmentKind.Chatter && s.Tracks.Count > 0) found.Warn("unused-field", $"segments[{i}].tracks", "Only intros and outros belong to tracks. Ignored for chatter.");
            }

            for (int i = 0; i < pack.Tracks.Count; i++)
            {
                Track t = pack.Tracks[i];
                if (t.IntroEndMs > t.DurationMs) found.Error("out-of-range", $"tracks[{i}].introEndMs", "The intro ends after the track does.");
                if (t.OutroStartMs > t.DurationMs) found.Error("out-of-range", $"tracks[{i}].outroStartMs", "The outro starts after the track ends.");
                if (t.IntroEndMs > t.OutroStartMs) found.Error("out-of-range", $"tracks[{i}].outroStartMs", "The outro starts before the intro ends.");
            }

            void Shaped<T>(string list, IReadOnlyList<T> items) where T : AudioItem
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].TrimEndMs <= items[i].TrimStartMs) found.Error("out-of-range", $"{list}[{i}].trimEndMs", "It ends before it starts.");
                    // A built pack has these in its sound already. Left in, they would be applied a second time when it is changed.
                    if (pack.IsBuilt && items[i].IsShaped) found.Warn("unused-field", $"{list}[{i}]", "trimStartMs, trimEndMs, fadeInMs and fadeOutMs are for source packs. Ignored.");
                }
            }
            Shaped("tracks", pack.Tracks);
            Shaped("segments", pack.Segments);
            Shaped("idents", pack.Idents);
            Shaped("ads", pack.Ads);

            for (int i = 0; i < pack.Idents.Count; i++)
                if (pack.Idents[i].DurationMs < ShortIdentMs)
                    found.Warn("short-ident", $"idents[{i}].file", "Shorter than 3 seconds. A game may overlap items, so the songs around it can play over each other.");
        }

        private static void CheckFiles(StationPack pack, PackFiles files, DiagnosticList found)
        {
            string? Locate(string at, string path)
            {
                if (path.Length == 0) return null;     // already reported
                string? real = files.Find(path);
                if (real == null) found.Error("missing-file", at, $"\"{path}\" is not in the pack.");
                else if (real != path) found.Warn("file-name-case", at, $"The file is spelled \"{real}\". Use the same capital letters.");
                return real;
            }

            string[] allowed = pack.IsBuilt ? BuiltAudio : SourceAudio;
            foreach ((string at, AudioItem item) in AudioItems(pack))
            {
                if (Locate(at + ".file", item.File) == null) continue;
                string extension = Path.GetExtension(item.File).ToLowerInvariant();
                if (!allowed.Contains(extension))
                    found.Error("unsupported-audio", at + ".file", $"\"{extension}\" is not accepted in a {(pack.IsBuilt ? "built" : "source")} pack. Use {string.Join(", ", allowed)}.");
            }

            Image("logo", pack.Logo, 512);
            Image("logoSmall", pack.LogoSmall, 128);
            Image("logoMono", pack.LogoMono, 128);

            void Image(string field, string? path, int size)
            {
                string? real = path == null ? null : Locate(field, path);
                if (real == null) return;
                (int Width, int Height)? actual = PngSize(files, real);
                if (actual == null) found.Error("invalid-image", field, "The file is not a PNG image.");
                else if (actual.Value.Width != size || actual.Value.Height != size)
                    found.Error("invalid-image", field, $"The image is {actual.Value.Width}x{actual.Value.Height}, expected {size}x{size}.");
            }
        }

        private static (int Width, int Height)? PngSize(PackFiles files, string path)
        {
            var head = new byte[24];
            using (Stream s = files.OpenRead(path))
            {
                int total = 0, read;
                while (total < head.Length && (read = s.Read(head, total, head.Length - total)) > 0) total += read;
                if (total < head.Length) return null;
            }
            byte[] signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            if (!head.Take(8).SequenceEqual(signature)) return null;
            int At(int o) => head[o] << 24 | head[o + 1] << 16 | head[o + 2] << 8 | head[o + 3];
            return (At(16), At(20));
        }
    }
}

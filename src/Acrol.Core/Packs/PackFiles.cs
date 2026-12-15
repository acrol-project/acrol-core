using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Acrol.Core.Packs
{
    /// <summary>Read access to the files of a pack, whether it is a folder or a zipped .radiopack.</summary>
    public abstract class PackFiles : IDisposable
    {
        /// <summary>Opens a pack folder or a .radiopack file.</summary>
        public static PackFiles Open(string folderOrFile)
        {
            if (Directory.Exists(folderOrFile)) return new FolderFiles(folderOrFile);
            if (File.Exists(folderOrFile)) return new ZipFiles(folderOrFile);
            throw new FileNotFoundException($"'{folderOrFile}' does not exist.", folderOrFile);
        }

        /// <summary>The file's path spelled as stored, or null when it does not exist. The search ignores case.</summary>
        public abstract string? Find(string path);

        /// <summary>Opens a file by the spelling <see cref="Find"/> returned.</summary>
        public abstract Stream OpenRead(string path);

        public abstract void Dispose();

        private sealed class FolderFiles : PackFiles
        {
            private readonly string _root;
            public FolderFiles(string root) { _root = Path.GetFullPath(root); }

            public override string? Find(string path)
            {
                // Walk down one level at a time to learn the real spelling: Windows would accept any case, a zip would not.
                string folder = _root;
                string found = "";
                string[] parts = path.Split('/');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (!Directory.Exists(folder)) return null;
                    string? name = null;
                    foreach (string entry in i == parts.Length - 1 ? Directory.GetFiles(folder) : Directory.GetDirectories(folder))
                    {
                        string candidate = Path.GetFileName(entry);
                        if (candidate == parts[i]) { name = candidate; break; }
                        if (string.Equals(candidate, parts[i], StringComparison.OrdinalIgnoreCase)) name = candidate;
                    }
                    if (name == null) return null;
                    folder = Path.Combine(folder, name);
                    found = i == 0 ? name : found + "/" + name;
                }
                return found;
            }

            public override Stream OpenRead(string path) => File.OpenRead(Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar)));
            public override void Dispose() { }
        }

        private sealed class ZipFiles : PackFiles
        {
            private readonly ZipArchive _zip;
            private readonly Dictionary<string, ZipArchiveEntry> _entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);

            public ZipFiles(string file)
            {
                FileStream stream = File.OpenRead(file);
                try
                {
                    _zip = new ZipArchive(stream, ZipArchiveMode.Read);
                }
                catch
                {
                    stream.Dispose();       // not a zip: do not keep the file locked
                    throw;
                }
                foreach (ZipArchiveEntry entry in _zip.Entries) _entries[entry.FullName.Replace('\\', '/')] = entry;
            }

            public override string? Find(string path) => _entries.TryGetValue(path, out ZipArchiveEntry? entry) ? entry.FullName.Replace('\\', '/') : null;
            public override Stream OpenRead(string path) => _entries[path].Open();
            public override void Dispose() => _zip.Dispose();
        }
    }
}

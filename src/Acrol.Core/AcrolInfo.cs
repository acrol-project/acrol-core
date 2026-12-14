namespace Acrol.Core
{
    /// <summary>Constants shared by the authoring tool and every game backend.</summary>
    public static class AcrolInfo
    {
        /// <summary>The Station Pack Format version this library reads and writes.</summary>
        public const string SpecVersion = "1.0";

        /// <summary>File name of the manifest at the root of every station pack.</summary>
        public const string ManifestFileName = "station.json";

        /// <summary>Extension of a zipped station pack.</summary>
        public const string PackExtension = ".radiopack";
    }
}

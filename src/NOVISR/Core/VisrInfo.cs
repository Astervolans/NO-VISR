using System;

namespace NOVISR.Core
{
    /// <summary>Identity constants for the BepInEx plugin.</summary>
    internal static class VisrInfo
    {
        internal const string Guid = "com.astervolans.novisr";
        internal const string Name = "NO-VISR";

        /// <summary>
        /// Semantic mod version. Must stay a plain dotted number: BepInEx parses this
        /// string into <see cref="Version"/> and skips plugins whose version is invalid,
        /// so the build number cannot live here.
        /// </summary>
        internal const string Version = "1.0.6";

        /// <summary>Monotonic build number carried over from the 0.2.x line.</summary>
        internal const string BuildNumber = "56";

        /// <summary>
        /// Version text shown in logs, docs and the release notes: <c>1.0.6(56)</c>.
        /// Only publishing a GitHub Release increments <see cref="Version"/>; internal
        /// builds only increment <see cref="BuildNumber"/> (see docs/06-build.md).
        /// </summary>
        internal const string DisplayVersion = "1.0.6(56)";

        /// <summary>File name of the shader AssetBundle shipped next to the DLL.</summary>
        internal const string ShaderBundleFile = "novisr.shaders";

        /// <summary>Folder name used under BepInEx/plugins.</summary>
        internal const string PluginFolder = "NOVISR";
    }
}

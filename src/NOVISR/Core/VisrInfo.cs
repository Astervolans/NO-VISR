namespace NOVISR.Core
{
    /// <summary>Identity constants for the BepInEx plugin.</summary>
    internal static class VisrInfo
    {
        internal const string Guid = "com.astervolans.novisr";
        internal const string Name = "NO-VISR";
        internal const string Version = "0.2.22";

        /// <summary>File name of the shader AssetBundle shipped next to the DLL.</summary>
        internal const string ShaderBundleFile = "novisr.shaders";

        /// <summary>Folder name used under BepInEx/plugins.</summary>
        internal const string PluginFolder = "NOVISR";
    }
}

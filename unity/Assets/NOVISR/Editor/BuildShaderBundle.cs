using System.IO;
using UnityEditor;
using UnityEngine;

namespace NOVISR.Editor
{
    /// <summary>
    /// Headless AssetBundle builder. Run with:
    ///   Unity.exe -batchmode -nographics -quit -projectPath unity
    ///             -executeMethod NOVISR.Editor.BuildShaderBundle.Build
    /// </summary>
    public static class BuildShaderBundle
    {
        private const string BundleName = "novisr.shaders";

        private static readonly string[] ShaderAssets =
        {
            "Assets/NOVISR/Depth.shader",
            "Assets/NOVISR/DepthIndirect.shader",
            "Assets/NOVISR/Mask.shader",
            "Assets/NOVISR/Composite.shader",
            "Assets/NOVISR/Probe.shader",
            "Assets/NOVISR/HiZCulling.compute",
        };

        public static void Build()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string output = Path.Combine(projectRoot, "Build");
            Directory.CreateDirectory(output);

            var build = new AssetBundleBuild
            {
                assetBundleName = BundleName,
                assetNames = ShaderAssets,
            };

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                output,
                new[] { build },
                BuildAssetBundleOptions.ForceRebuildAssetBundle |
                BuildAssetBundleOptions.UncompressedAssetBundle,
                BuildTarget.StandaloneWindows64);

            if (manifest == null)
            {
                Debug.LogError("NOVISR: shader AssetBundle build failed.");
                EditorApplication.Exit(1);
                return;
            }

            string bundle = Path.Combine(output, BundleName);
            if (!File.Exists(bundle))
            {
                Debug.LogError("NOVISR: expected bundle was not produced: " + bundle);
                EditorApplication.Exit(1);
                return;
            }

            Debug.Log("NOVISR: shader bundle built at " + bundle +
                      " (" + new FileInfo(bundle).Length + " bytes).");

            // Batchmode returns exit code 0 unless Exit() is called.
            EditorApplication.Exit(0);
        }
    }
}

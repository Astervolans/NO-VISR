using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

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

        // The mod must work on every API the game can run on: the default Direct3D 11
        // path, Direct3D 12 (players force it for DLSS / NuclearOptionDLSS) and Vulkan
        // (players force it for performance, or when a driver picks it). A bundle built
        // with the default "Auto Graphics API" only carries Direct3D 11 programs, and
        // every shader then reports "not supported by the current graphics API".
        private static readonly GraphicsDeviceType[] WindowsGraphicsApis =
        {
            GraphicsDeviceType.Direct3D11,
            GraphicsDeviceType.Direct3D12,
            GraphicsDeviceType.Vulkan,
        };

        private static readonly string[] ShaderAssets =
        {
            "Assets/NOVISR/Depth.shader",
            "Assets/NOVISR/DepthIndirect.shader",
            "Assets/NOVISR/Mask.shader",
            "Assets/NOVISR/Composite.shader",
            "Assets/NOVISR/Probe.shader",
            "Assets/NOVISR/HiZCulling.compute",
        };

        private static void ConfigureGraphicsApis()
        {
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, WindowsGraphicsApis);

            GraphicsDeviceType[] active = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            Debug.Log("NOVISR: Windows graphics APIs = " + string.Join(", ", System.Array.ConvertAll(active, a => a.ToString())));
        }

        public static void Build()
        {
            ConfigureGraphicsApis();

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

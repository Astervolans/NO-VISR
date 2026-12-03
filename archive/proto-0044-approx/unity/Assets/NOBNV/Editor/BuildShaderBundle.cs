using System.IO;
using UnityEditor;
using UnityEngine;

namespace NOBNV.Editor
{
    public static class BuildShaderBundle
    {
        public static void Build()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string output = Path.Combine(projectRoot, "Build");
            Directory.CreateDirectory(output);

            var build = new AssetBundleBuild
            {
                assetBundleName = "nobnv.shaders",
                assetNames = new[]
                {
                    "Assets/NOBNV/TerrainOutline.shader",
                    "Assets/NOBNV/TerrainMask.shader",
                    "Assets/NOBNV/DepthWrite.shader",
                },
            };

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                output,
                new[] { build },
                BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.UncompressedAssetBundle,
                BuildTarget.StandaloneWindows64);

            if (manifest == null)
            {
                Debug.LogError("NOBNV: shader asset bundle build failed.");
                EditorApplication.Exit(1);
                return;
            }

            string bundle = Path.Combine(output, "nobnv.shaders");
            Debug.Log("NOBNV: shader bundle built at " + bundle + " (" + new FileInfo(bundle).Length + " bytes).");
        }
    }
}




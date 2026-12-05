using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Loads the three VISR shaders from the AssetBundle that ships next to the DLL.
    /// </summary>
    internal sealed class ShaderBundle : IDisposable
    {
        internal const string DepthShaderName = "Hidden/NOVISR/Depth";
        internal const string MaskShaderName = "Hidden/NOVISR/Mask";
        internal const string CompositeShaderName = "Hidden/NOVISR/Composite";
        internal const string ProbeShaderName = "Hidden/NOVISR/Probe";

        private AssetBundle _bundle;

        internal Shader DepthShader { get; private set; }
        internal Shader MaskShader { get; private set; }
        internal Shader CompositeShader { get; private set; }
        internal Shader ProbeShader { get; private set; }

        internal bool Loaded =>
            DepthShader != null && MaskShader != null && CompositeShader != null && ProbeShader != null;

        internal bool Load(string directory)
        {
            string path = Path.Combine(directory ?? string.Empty, Core.VisrInfo.ShaderBundleFile);
            if (!File.Exists(path))
            {
                Core.Log.Error("Shader bundle missing: " + path);
                return false;
            }

            try
            {
                _bundle = AssetBundle.LoadFromFile(path);
                if (_bundle == null)
                {
                    Core.Log.Error("Could not load shader bundle: " + path);
                    return false;
                }

                Shader[] shaders = _bundle.LoadAllAssets<Shader>();
                for (int i = 0; i < shaders.Length; i++)
                {
                    Shader shader = shaders[i];
                    if (shader == null)
                        continue;

                    if (!shader.isSupported)
                    {
                        Core.Log.Error("Shader is not supported by the current graphics API: " + shader.name);
                        continue;
                    }

                    switch (shader.name)
                    {
                        case DepthShaderName:
                            DepthShader = shader;
                            break;
                        case MaskShaderName:
                            MaskShader = shader;
                            break;
                        case CompositeShaderName:
                            CompositeShader = shader;
                            break;
                        case ProbeShaderName:
                            ProbeShader = shader;
                            break;
                    }
                }

                if (!Loaded)
                {
                    Core.Log.Error("Shader bundle did not contain all four VISR shaders.");
                    Dispose();
                    return false;
                }

                Core.Log.Always("VISR shaders loaded from " + path + ".");
                return true;
            }
            catch (Exception e)
            {
                Core.Log.Error("Shader bundle load failed: " + e);
                Dispose();
                return false;
            }
        }

        internal static string PluginDirectory()
        {
            try
            {
                string location = Assembly.GetExecutingAssembly().Location;
                return Path.GetDirectoryName(location) ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        public void Dispose()
        {
            DepthShader = null;
            MaskShader = null;
            CompositeShader = null;
            ProbeShader = null;

            if (_bundle != null)
            {
                _bundle.Unload(true);
                _bundle = null;
            }
        }
    }
}

using System;
using UnityEngine;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Full-resolution, non-MSAA render targets owned by VISR:
    ///  - Depth: linear eye depth in RFloat with a 24-bit depth attachment. This is
    ///    the single depth source for both mask depth testing and sky detection.
    ///  - Mask: one R8 channel packing a VisrCategory index (0..255). Point sampled.
    /// </summary>
    internal sealed class VisrTargets : IDisposable
    {
        internal RenderTexture Depth { get; private set; }
        internal RenderTexture Mask { get; private set; }
        internal int Width { get; private set; }
        internal int Height { get; private set; }

        internal bool Ensure(int width, int height)
        {
            if (width <= 0 || height <= 0)
                return false;

            if (Depth != null && Mask != null && Width == width && Height == height)
                return true;

            Release();

            RenderTextureFormat maskFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8)
                ? RenderTextureFormat.R8
                : RenderTextureFormat.ARGB32;

            Depth = new RenderTexture(width, height, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                name = "NOVISR Depth",
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                antiAliasing = 1,
            };

            Mask = new RenderTexture(width, height, 0, maskFormat, RenderTextureReadWrite.Linear)
            {
                name = "NOVISR Mask",
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                antiAliasing = 1,
            };

            bool ok = Depth.Create() && Mask.Create();
            if (!ok)
            {
                Core.Log.Error("Could not create VISR render targets.");
                Release();
                return false;
            }

            Width = width;
            Height = height;
            return true;
        }

        internal void Release()
        {
            if (Depth != null)
            {
                Depth.Release();
                UnityEngine.Object.Destroy(Depth);
                Depth = null;
            }

            if (Mask != null)
            {
                Mask.Release();
                UnityEngine.Object.Destroy(Mask);
                Mask = null;
            }

            Width = 0;
            Height = 0;
        }

        public void Dispose()
        {
            Release();
        }
    }
}

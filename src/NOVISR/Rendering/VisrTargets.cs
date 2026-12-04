using System;
using UnityEngine;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Full-resolution point-sampled VISR targets. RGFloat holds linear eye depth
    /// in R and the category in G with one shared depth attachment. Older bundles
    /// or devices use separate RFloat and category textures.
    /// </summary>
    internal sealed class VisrTargets : IDisposable
    {
        internal RenderTexture Depth { get; private set; }
        private RenderTexture _separateMask;
        private bool _packedAllocationFailed;
        internal bool Packed { get; private set; }
        internal RenderTexture Mask => Packed ? Depth : _separateMask;
        internal int Width { get; private set; }
        internal int Height { get; private set; }

        internal bool Ensure(int width, int height, bool allowPacked)
        {
            if (width <= 0 || height <= 0)
                return false;

            if (Depth != null && Mask != null && Width == width && Height == height)
                return true;

            Release();

            if (allowPacked && !_packedAllocationFailed && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGFloat))
            {
                Depth = NewTarget(width, height, 24, RenderTextureFormat.RGFloat, "NOVISR Depth and Mask");
                if (Depth.Create())
                {
                    Packed = true;
                    Width = width;
                    Height = height;
                    return true;
                }
                _packedAllocationFailed = true;
                Release();
            }

            RenderTextureFormat maskFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8)
                ? RenderTextureFormat.R8
                : RenderTextureFormat.ARGB32;
            Depth = NewTarget(width, height, 24, RenderTextureFormat.RFloat, "NOVISR Depth");
            _separateMask = NewTarget(width, height, 0, maskFormat, "NOVISR Mask");
            bool ok = Depth.Create() && _separateMask.Create();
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

        private static RenderTexture NewTarget(int width, int height, int depthBits, RenderTextureFormat format, string name)
        {
            return new RenderTexture(width, height, depthBits, format, RenderTextureReadWrite.Linear)
            {
                name = name,
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                antiAliasing = 1,
            };
        }

        internal void Release()
        {
            if (Depth != null)
            {
                Depth.Release();
                UnityEngine.Object.Destroy(Depth);
                Depth = null;
            }

            if (_separateMask != null)
            {
                _separateMask.Release();
                UnityEngine.Object.Destroy(_separateMask);
                _separateMask = null;
            }

            Packed = false;
            Width = 0;
            Height = 0;
        }

        public void Dispose()
        {
            Release();
        }
    }
}

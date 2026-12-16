using System;
using UnityEngine;
using UnityEngine.Rendering;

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
        internal RenderTexture CockpitMask { get; private set; }
        internal RenderTexture HiZ { get; private set; }
        internal RenderTexture HiZScratch { get; private set; }
        internal int Width { get; private set; }
        internal int Height { get; private set; }
        internal int HiZWidth { get; private set; }
        internal int HiZHeight { get; private set; }
        internal int HiZMipCount { get; private set; }

        internal bool EnsureCockpitMask(int width, int height)
        {
            if (width <= 0 || height <= 0)
                return false;

            if (CockpitMask != null && CockpitMask.width == width && CockpitMask.height == height)
                return true;

            ReleaseRT(CockpitMask);
            RenderTextureFormat maskFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8)
                ? RenderTextureFormat.R8
                : RenderTextureFormat.ARGB32;
            CockpitMask = CreateRT("NOVISR CockpitMask", width, height, 0, maskFormat);
            if (!CockpitMask.Create())
            {
                ReleaseRT(CockpitMask);
                CockpitMask = null;
                return false;
            }

            return true;
        }

        internal void ReleaseCockpitMask()
        {
            ReleaseRT(CockpitMask);
            CockpitMask = null;
        }

        internal bool EnsureHiZ(int screenWidth, int screenHeight)
        {
            int hiZW = Math.Max(1, screenWidth >> 1);
            int hiZH = Math.Max(1, screenHeight >> 1);
            if (hiZW <= 0 || hiZH <= 0)
                return false;

            if (HiZ != null && HiZScratch != null && HiZWidth == hiZW && HiZHeight == hiZH)
                return true;

            ReleaseHiZ();

            if (!SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.RFloat) ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
            {
                return false;
            }

            HiZ = CreateMipRandomWriteRT("NOVISR HiZ", hiZW, hiZH);
            int scratchW = Math.Max(1, hiZW >> 1);
            int scratchH = Math.Max(1, hiZH >> 1);
            HiZScratch = CreateMipRandomWriteRT("NOVISR HiZ Scratch", scratchW, scratchH);

            if (!HiZ.Create() || !HiZScratch.Create())
            {
                ReleaseHiZ();
                return false;
            }

            HiZWidth = hiZW;
            HiZHeight = hiZH;
            // The tiny tail mips (below ~1/64 resolution) cost several dispatches
            // and copies per frame but only help objects spanning nearly the whole
            // screen. Clamping makes those cases use a slightly coarser (more
            // conservative) mip instead of dispatching every remaining level.
            HiZMipCount = Math.Min(HiZ.mipmapCount, 7);
            return HiZMipCount > 0;
        }

        internal void ReleaseHiZ()
        {
            ReleaseRT(HiZ);
            HiZ = null;
            ReleaseRT(HiZScratch);
            HiZScratch = null;
            HiZWidth = 0;
            HiZHeight = 0;
            HiZMipCount = 0;
        }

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

            Depth = CreateRT("NOVISR Depth", width, height, 24, RenderTextureFormat.RFloat);
            Mask = CreateRT("NOVISR Mask", width, height, 0, maskFormat);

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

        private static RenderTexture CreateRT(string name, int width, int height, int depthBits, RenderTextureFormat format)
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

        private static RenderTexture CreateMipRandomWriteRT(string name, int width, int height)
        {
            return new RenderTexture(width, height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                name = name,
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = true,
                autoGenerateMips = false,
                enableRandomWrite = true,
                antiAliasing = 1,
            };
        }

        internal void Release()
        {
            ReleaseRT(Depth);
            Depth = null;
            ReleaseRT(Mask);
            Mask = null;
            ReleaseRT(CockpitMask);
            CockpitMask = null;
            ReleaseHiZ();

            Width = 0;
            Height = 0;
        }

        private static void ReleaseRT(RenderTexture rt)
        {
            if (rt == null)
                return;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
        }

        public void Dispose()
        {
            Release();
        }
    }
}

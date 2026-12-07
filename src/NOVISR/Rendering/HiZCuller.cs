using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace NOVISR.Rendering
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct GpuInstanceData
    {
        internal Vector4 Row0;
        internal Vector4 Row1;
        internal Vector4 Row2;
        internal uint BatchIndex;
        internal uint Category;
        internal uint UnitOwned;
        internal uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GpuBatchBounds
    {
        internal Vector4 MinPad;
        internal Vector4 MaxPad;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DrawIndexedArgs
    {
        internal uint IndexCountPerInstance;
        internal uint InstanceCount;
        internal uint StartIndexLocation;
        internal uint BaseVertexLocation;
        internal uint StartInstanceLocation;
    }

    internal struct IndirectBatchDesc
    {
        internal Mesh Mesh;
        internal int Submesh;
        internal bool DoubleSided;
        internal int BaseOffset;
        internal int Count;
    }

    /// <summary>
    /// Builds an eye-space Hi-Z depth pyramid from Phase 1 occluders (terrain + near
    /// solids) and culls distant instances on the GPU before DrawMeshInstancedIndirect.
    /// </summary>
    internal sealed class HiZCuller : IDisposable
    {
        private const int InitialInstanceCapacity = 4096;
        private const int InitialBatchCapacity = 512;
        private const int ArgsStrideBytes = 20;
        private const float DepthBiasMetres = 1.5f;

        private readonly ComputeShader _cs;
        private readonly int _kMip0;
        private readonly int _kDownsample;
        private readonly int _kCull;
        private readonly MaterialPropertyBlock _mpb = new MaterialPropertyBlock();
        private readonly uint[] _zeroDebugCounts = { 0u, 0u };
        private readonly Action<AsyncGPUReadbackRequest> _readbackHandler;

        private GraphicsBuffer _instancesBuffer;
        private GraphicsBuffer _visibleIndicesBuffer;
        private GraphicsBuffer _batchBoundsBuffer;
        private GraphicsBuffer _batchBaseOffsetsBuffer;
        private GraphicsBuffer _argsBuffer;
        private GraphicsBuffer _debugCountsBuffer;

        private int _instanceCapacity;
        private int _batchCapacity;

        private GpuBatchBounds[] _boundsCpu = new GpuBatchBounds[InitialBatchCapacity];
        private uint[] _baseOffsetsCpu = new uint[InitialBatchCapacity];
        private DrawIndexedArgs[] _argsCpu = new DrawIndexedArgs[InitialBatchCapacity];

        private bool _readbackPending;
        private int _lastReadbackFrame = -120;
        private uint _lastDebugVisible;
        private uint _lastDebugOccluded;
        private bool _disposed;

        internal bool IsValid { get; }
        internal uint LastDebugVisible => _lastDebugVisible;
        internal uint LastDebugOccluded => _lastDebugOccluded;

        internal HiZCuller(ComputeShader cs)
        {
            _cs = cs;
            _readbackHandler = OnDebugReadback;
            if (_cs == null)
                return;

            try
            {
                _kMip0 = _cs.FindKernel("BuildHiZMip0");
                _kDownsample = _cs.FindKernel("DownsampleHiZMip");
                _kCull = _cs.FindKernel("CullInstances");
                IsValid = _kMip0 >= 0 && _kDownsample >= 0 && _kCull >= 0;
            }
            catch
            {
                IsValid = false;
            }
        }

        internal void Execute(
            CommandBuffer cmd,
            Camera camera,
            bool maskYFlipped,
            VisrTargets targets,
            RenderTargetIdentifier[] mrtColors,
            IReadOnlyList<IndirectBatchDesc> batches,
            GpuInstanceData[] instances,
            int instanceCount,
            Material cullBackMaterial,
            Material cullOffMaterial,
            bool enableDebugStats)
        {
            int batchCount = batches != null ? batches.Count : 0;
            if (!IsValid || instanceCount <= 0 || batchCount <= 0 ||
                cullBackMaterial == null || targets.HiZ == null)
            {
                return;
            }

            EnsureCapacity(instanceCount, batchCount);
            PrepareBatchMetadata(batches, batchCount);

            cmd.SetBufferData(_instancesBuffer, instances, 0, 0, instanceCount);
            cmd.SetBufferData(_batchBoundsBuffer, _boundsCpu, 0, 0, batchCount);
            cmd.SetBufferData(_batchBaseOffsetsBuffer, _baseOffsetsCpu, 0, 0, batchCount);
            cmd.SetBufferData(_argsBuffer, _argsCpu, 0, 0, batchCount);

            bool sampleDebug = enableDebugStats && !_readbackPending &&
                               Time.frameCount - _lastReadbackFrame >= 60;
            if (sampleDebug)
                cmd.SetBufferData(_debugCountsBuffer, _zeroDebugCounts);

            BuildHiZPyramid(cmd, targets);
            DispatchCull(cmd, camera, maskYFlipped, targets, instanceCount, batchCount, sampleDebug);

            if (sampleDebug)
            {
                _readbackPending = true;
                _lastReadbackFrame = Time.frameCount;
                cmd.RequestAsyncReadback(_debugCountsBuffer, _readbackHandler);
            }

            // Re-bind MRT after Hi-Z compute reads so D3D11 never sees Depth bound as both RTV and SRV.
            cmd.SetRenderTarget(mrtColors, targets.Depth.depthBuffer);
            cmd.SetGlobalBuffer(ShaderIds.VisrInstances, _instancesBuffer);
            cmd.SetGlobalBuffer(ShaderIds.VisibleIndices, _visibleIndicesBuffer);

            for (int b = 0; b < batchCount; b++)
            {
                IndirectBatchDesc desc = batches[b];
                if (desc.Count <= 0 || desc.Mesh == null || _argsCpu[b].IndexCountPerInstance == 0u)
                    continue;

                Material material = desc.DoubleSided && cullOffMaterial != null
                    ? cullOffMaterial
                    : cullBackMaterial;
                _mpb.SetFloat(ShaderIds.BatchBaseOffset, desc.BaseOffset);
                cmd.DrawMeshInstancedIndirect(desc.Mesh, desc.Submesh, material, 0, _argsBuffer, b * ArgsStrideBytes, _mpb);
            }
        }

        private void PrepareBatchMetadata(IReadOnlyList<IndirectBatchDesc> batches, int batchCount)
        {
            for (int b = 0; b < batchCount; b++)
            {
                IndirectBatchDesc desc = batches[b];
                _baseOffsetsCpu[b] = (uint)desc.BaseOffset;

                Mesh mesh = desc.Mesh;
                if (mesh == null || desc.Submesh < 0 || desc.Submesh >= mesh.subMeshCount)
                {
                    _argsCpu[b] = default;
                    _boundsCpu[b] = new GpuBatchBounds { MaxPad = new Vector4(0f, 0f, 0f, 1f) };
                    continue;
                }

                _argsCpu[b] = new DrawIndexedArgs
                {
                    IndexCountPerInstance = mesh.GetIndexCount(desc.Submesh),
                    InstanceCount = 0u,
                    StartIndexLocation = mesh.GetIndexStart(desc.Submesh),
                    BaseVertexLocation = mesh.GetBaseVertex(desc.Submesh),
                    StartInstanceLocation = 0u,
                };

                Bounds bounds = mesh.bounds;
                Vector3 extents = bounds.extents;
                if (extents.sqrMagnitude <= 1e-6f)
                {
                    _boundsCpu[b] = new GpuBatchBounds { MaxPad = new Vector4(0f, 0f, 0f, 1f) };
                }
                else
                {
                    Vector3 center = bounds.center;
                    float pad = Mathf.Max(0.25f, extents.magnitude * 0.02f);
                    Vector3 padVec = new Vector3(pad, pad, pad);
                    Vector3 min = center - extents - padVec;
                    Vector3 max = center + extents + padVec;
                    _boundsCpu[b] = new GpuBatchBounds
                    {
                        MinPad = new Vector4(min.x, min.y, min.z, 0f),
                        MaxPad = new Vector4(max.x, max.y, max.z, 0f),
                    };
                }
            }
        }

        private void BuildHiZPyramid(CommandBuffer cmd, VisrTargets targets)
        {
            int dstW = targets.HiZWidth;
            int dstH = targets.HiZHeight;

            cmd.SetComputeIntParam(_cs, ShaderIds.SrcWidth, targets.Width);
            cmd.SetComputeIntParam(_cs, ShaderIds.SrcHeight, targets.Height);
            cmd.SetComputeIntParam(_cs, ShaderIds.DstWidth, dstW);
            cmd.SetComputeIntParam(_cs, ShaderIds.DstHeight, dstH);
            cmd.SetComputeTextureParam(_cs, _kMip0, ShaderIds.SourceDepth, targets.Depth);
            cmd.SetComputeTextureParam(_cs, _kMip0, ShaderIds.DstMip, targets.HiZ, 0);
            cmd.DispatchCompute(_cs, _kMip0, (dstW + 7) >> 3, (dstH + 7) >> 3, 1);

            int mipCount = targets.HiZMipCount;
            for (int mip = 1; mip < mipCount; mip++)
            {
                int srcW = Math.Max(1, dstW);
                int srcH = Math.Max(1, dstH);
                dstW = Math.Max(1, targets.HiZWidth >> mip);
                dstH = Math.Max(1, targets.HiZHeight >> mip);

                cmd.SetComputeIntParam(_cs, ShaderIds.SrcWidth, srcW);
                cmd.SetComputeIntParam(_cs, ShaderIds.SrcHeight, srcH);
                cmd.SetComputeIntParam(_cs, ShaderIds.DstWidth, dstW);
                cmd.SetComputeIntParam(_cs, ShaderIds.DstHeight, dstH);
                cmd.SetComputeIntParam(_cs, ShaderIds.SrcMipLevel, mip - 1);
                cmd.SetComputeTextureParam(_cs, _kDownsample, ShaderIds.SrcMipTex, targets.HiZ);
                cmd.SetComputeTextureParam(_cs, _kDownsample, ShaderIds.DstMip, targets.HiZScratch, mip - 1);
                cmd.DispatchCompute(_cs, _kDownsample, (dstW + 7) >> 3, (dstH + 7) >> 3, 1);
                cmd.CopyTexture(targets.HiZScratch, 0, mip - 1, targets.HiZ, 0, mip);
            }
        }

        private void DispatchCull(
            CommandBuffer cmd,
            Camera camera,
            bool maskYFlipped,
            VisrTargets targets,
            int instanceCount,
            int batchCount,
            bool sampleDebug)
        {
            Matrix4x4 view = camera.worldToCameraMatrix;
            Matrix4x4 gpuProj = GL.GetGPUProjectionMatrix(camera.projectionMatrix, maskYFlipped);

            cmd.SetComputeMatrixParam(_cs, ShaderIds.ViewMatrix, view);
            cmd.SetComputeMatrixParam(_cs, ShaderIds.GpuProjMatrix, gpuProj);
            cmd.SetComputeIntParam(_cs, ShaderIds.InstanceCount, instanceCount);
            cmd.SetComputeIntParam(_cs, ShaderIds.BatchCount, batchCount);
            cmd.SetComputeIntParam(_cs, ShaderIds.HiZWidth, targets.HiZWidth);
            cmd.SetComputeIntParam(_cs, ShaderIds.HiZHeight, targets.HiZHeight);
            cmd.SetComputeIntParam(_cs, ShaderIds.HiZMipCount, targets.HiZMipCount);
            cmd.SetComputeIntParam(_cs, ShaderIds.FlipUvY, SystemInfo.graphicsUVStartsAtTop ? 1 : 0);
            cmd.SetComputeIntParam(_cs, ShaderIds.EnableDebugCount, sampleDebug ? 1 : 0);
            cmd.SetComputeFloatParam(_cs, ShaderIds.NearClip, camera.nearClipPlane);
            cmd.SetComputeFloatParam(_cs, ShaderIds.DepthBias, DepthBiasMetres);

            cmd.SetComputeBufferParam(_cs, _kCull, ShaderIds.VisrInstances, _instancesBuffer);
            cmd.SetComputeBufferParam(_cs, _kCull, ShaderIds.BatchBounds, _batchBoundsBuffer);
            cmd.SetComputeBufferParam(_cs, _kCull, ShaderIds.BatchBaseOffsets, _batchBaseOffsetsBuffer);
            cmd.SetComputeTextureParam(_cs, _kCull, ShaderIds.HiZTex, targets.HiZ);
            cmd.SetComputeBufferParam(_cs, _kCull, ShaderIds.VisibleIndices, _visibleIndicesBuffer);
            cmd.SetComputeBufferParam(_cs, _kCull, ShaderIds.ArgsBuffer, _argsBuffer);
            cmd.SetComputeBufferParam(_cs, _kCull, ShaderIds.CullDebugCounts, _debugCountsBuffer);

            cmd.DispatchCompute(_cs, _kCull, (instanceCount + 63) >> 6, 1, 1);
        }

        private void OnDebugReadback(AsyncGPUReadbackRequest request)
        {
            _readbackPending = false;
            if (_disposed || request.hasError || !request.done)
                return;

            var data = request.GetData<uint>();
            if (data.Length >= 2)
            {
                _lastDebugVisible = data[0];
                _lastDebugOccluded = data[1];
            }
        }

        private void EnsureCapacity(int instanceCount, int batchCount)
        {
            if (instanceCount > _instanceCapacity)
            {
                int newCap = Math.Max(InitialInstanceCapacity, Mathf.NextPowerOfTwo(instanceCount));
                ReleaseBuffer(ref _instancesBuffer);
                ReleaseBuffer(ref _visibleIndicesBuffer);
                _instancesBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newCap, Marshal.SizeOf<GpuInstanceData>());
                _visibleIndicesBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newCap, sizeof(uint));
                _instanceCapacity = newCap;
            }

            if (batchCount > _batchCapacity)
            {
                int newCap = Math.Max(InitialBatchCapacity, Mathf.NextPowerOfTwo(batchCount));
                ReleaseBuffer(ref _batchBoundsBuffer);
                ReleaseBuffer(ref _batchBaseOffsetsBuffer);
                ReleaseBuffer(ref _argsBuffer);

                _batchBoundsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newCap, Marshal.SizeOf<GpuBatchBounds>());
                _batchBaseOffsetsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newCap, sizeof(uint));
                _argsBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
                    newCap,
                    ArgsStrideBytes);

                _boundsCpu = new GpuBatchBounds[newCap];
                _baseOffsetsCpu = new uint[newCap];
                _argsCpu = new DrawIndexedArgs[newCap];
                _batchCapacity = newCap;
            }

            if (_debugCountsBuffer == null)
                _debugCountsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 2, sizeof(uint));
        }

        private static void ReleaseBuffer(ref GraphicsBuffer buffer)
        {
            if (buffer == null)
                return;
            buffer.Release();
            buffer.Dispose();
            buffer = null;
        }

        public void Dispose()
        {
            _disposed = true;
            ReleaseBuffer(ref _instancesBuffer);
            ReleaseBuffer(ref _visibleIndicesBuffer);
            ReleaseBuffer(ref _batchBoundsBuffer);
            ReleaseBuffer(ref _batchBaseOffsetsBuffer);
            ReleaseBuffer(ref _argsBuffer);
            ReleaseBuffer(ref _debugCountsBuffer);
            _instanceCapacity = 0;
            _batchCapacity = 0;
        }
    }
}

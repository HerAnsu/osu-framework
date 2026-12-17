// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using osu.Framework.Utils;
using Veldrid;

namespace osu.Framework.Graphics.Rendering.Deferred.Allocation
{
    /// <summary>
    /// Handles contiguous allocation of all uniform buffer memory.
    /// </summary>
    internal class UniformBufferManager
    {
        /// <summary>
        /// For renderers which support binding buffer ranges, the buffer is split and bound in 64KiB chunks.
        /// This is a sane value which is supported by all renderers:
        /// - D3D11: https://learn.microsoft.com/en-us/windows/win32/api/d3d11_1/nf-d3d11_1-id3d11devicecontext1-vssetconstantbuffers1
        ///   Supports 4096 constants, where a "constant" is a float4.
        /// - Metal: https://developer.apple.com/metal/Metal-Feature-Set-Tables.pdf
        ///   Supports 65536 constants, where a "constant" is a type. We'll assume float.
        /// - OpenGL: Does not explicitly define a limit.
        ///   The minimum block size defined by the standard is 16KiB, but this is based on the shader's definition rather than bind size.
        /// </summary>
        private const int buffer_chunk_size = 65536;

        /// <summary>
        /// The size of a single buffer, if the renderer supports binding buffer ranges.
        /// </summary>
        private const int max_buffer_size = 1024 * 1024;

        private readonly DeferredContext context;
        private readonly DeviceBufferPool uniformBufferPool;
        private readonly List<IPooledDeviceBuffer> inUseBuffers = new List<IPooledDeviceBuffer>();
        private readonly List<ResourceReference> inUseBufferReferences = new List<ResourceReference>();
        private readonly List<MappedResource> mappedBuffers = new List<MappedResource>();
        private readonly Dictionary<(DeviceBuffer Buffer, int Offset, int Size, ResourceLayout Layout), ResourceSet> resourceSetCache = new Dictionary<(DeviceBuffer, int, int, ResourceLayout), ResourceSet>();
        private readonly List<(DeviceBuffer, int, int, ResourceLayout)> deadResourceSets = new List<(DeviceBuffer, int, int, ResourceLayout)>();
        private uint lastCleanupDisposalCount;

        /// <summary>
        /// The maximum size of a single buffer.
        /// </summary>
        private readonly int bufferSize;
        private readonly int alignment;
        private readonly int alignmentMask;
        private readonly bool supportsRangeBinding;

        private int currentBuffer;
        private int currentWriteIndex;

        public uint BufferDisposalCount => uniformBufferPool.DisposalCount;

        public UniformBufferManager(DeferredContext context)
        {
            this.context = context;

            supportsRangeBinding = context.Device.Features.BufferRangeBinding;
            alignment = (int)context.Device.UniformBufferMinOffsetAlignment;
            alignmentMask = (alignment > 0 && (alignment & (alignment - 1)) == 0) ? alignment - 1 : 0;
            bufferSize = supportsRangeBinding ? max_buffer_size : buffer_chunk_size;
            uniformBufferPool = new DeviceBufferPool(context.Graphics, (uint)bufferSize, BufferUsage.UniformBuffer, nameof(UniformBufferManager));
        }

        /// <summary>
        /// Writes data directly to the mapped uniform buffer.
        /// </summary>
        /// <param name="data">The data to write.</param>
        /// <returns>A reference to the written data.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public unsafe UniformBufferReference WriteDirect<TData>(in TData data)
            where TData : unmanaged
        {
            int dataSize = Unsafe.SizeOf<TData>();
            int alignedLength = alignmentMask != 0
                ? (dataSize + alignmentMask) & ~alignmentMask
                : MathUtils.DivideRoundUp(dataSize, alignment) * alignment;

            if (supportsRangeBinding)
            {
                int offsetInChunk = currentWriteIndex & (buffer_chunk_size - 1);
                if (offsetInChunk + alignedLength > buffer_chunk_size)
                    currentWriteIndex = (currentWriteIndex & ~(buffer_chunk_size - 1)) + buffer_chunk_size;
            }

            if (currentWriteIndex + alignedLength > bufferSize)
            {
                currentBuffer++;
                currentWriteIndex = 0;
            }

            if (currentBuffer == inUseBuffers.Count)
                mapNextWriteBuffer();

            Unsafe.WriteUnaligned((byte*)mappedBuffers[currentBuffer].Data.ToPointer() + currentWriteIndex, data);

            int writeIndex = currentWriteIndex;
            currentWriteIndex += alignedLength;

            if (supportsRangeBinding)
            {
                int chunkOffset = writeIndex & ~(buffer_chunk_size - 1);
                return new UniformBufferReference(
                    new UniformBufferChunk(
                        inUseBufferReferences[currentBuffer],
                        chunkOffset,
                        Math.Min(buffer_chunk_size, bufferSize - chunkOffset)),
                    writeIndex & (buffer_chunk_size - 1));
            }

            return new UniformBufferReference(
                new UniformBufferChunk(
                    inUseBufferReferences[currentBuffer],
                    0,
                    bufferSize),
                writeIndex);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void mapNextWriteBuffer()
        {
            IPooledDeviceBuffer newBuffer = uniformBufferPool.Get();

            inUseBuffers.Add(newBuffer);
            inUseBufferReferences.Add(context.Reference(newBuffer.Buffer));
            mappedBuffers.Add(context.Device.Map(newBuffer.Buffer, MapMode.Write));
        }

        public UniformBufferReference Write(in MemoryReference memory)
        {
            int alignedLength = alignmentMask != 0
                ? (memory.Length + alignmentMask) & ~alignmentMask
                : MathUtils.DivideRoundUp(memory.Length, alignment) * alignment;

            if (supportsRangeBinding)
            {
                int offsetInChunk = currentWriteIndex & (buffer_chunk_size - 1);
                if (offsetInChunk + alignedLength > buffer_chunk_size)
                    currentWriteIndex = (currentWriteIndex & ~(buffer_chunk_size - 1)) + buffer_chunk_size;
            }

            if (currentWriteIndex + alignedLength > bufferSize)
            {
                currentBuffer++;
                currentWriteIndex = 0;
            }

            if (currentBuffer == inUseBuffers.Count)
            {
                IPooledDeviceBuffer newBuffer = uniformBufferPool.Get();

                inUseBuffers.Add(newBuffer);
                inUseBufferReferences.Add(context.Reference(newBuffer.Buffer));
                mappedBuffers.Add(context.Device.Map(newBuffer.Buffer, MapMode.Write));
            }

            memory.WriteTo(context, mappedBuffers[currentBuffer], currentWriteIndex);

            int writeIndex = currentWriteIndex;
            currentWriteIndex += alignedLength;

            if (supportsRangeBinding)
            {
                int chunkOffset = writeIndex & ~(buffer_chunk_size - 1);
                return new UniformBufferReference(
                    new UniformBufferChunk(
                        inUseBufferReferences[currentBuffer],
                        chunkOffset,
                        Math.Min(buffer_chunk_size, bufferSize - chunkOffset)),
                    writeIndex & (buffer_chunk_size - 1));
            }

            return new UniformBufferReference(
                new UniformBufferChunk(
                    inUseBufferReferences[currentBuffer],
                    0,
                    bufferSize),
                writeIndex);
        }

        public ResourceSet GetResourceSet(DeviceBuffer buffer, int offset, int size, ResourceLayout layout)
        {
            var key = (buffer, offset, size, layout);

            if (!resourceSetCache.TryGetValue(key, out ResourceSet? set))
            {
                set = resourceSetCache[key] = context.Graphics.Factory.CreateResourceSet(
                    new ResourceSetDescription(layout, new DeviceBufferRange(buffer, (uint)offset, (uint)size)));
            }

            return set;
        }

        /// <summary>
        /// Commits all written data.
        /// </summary>
        public void Commit()
        {
            for (int i = 0; i < mappedBuffers.Count; i++)
                context.Device.Unmap(mappedBuffers[i].Resource);

            mappedBuffers.Clear();
        }

        /// <summary>
        /// Prepares this <see cref="UniformBufferManager"/> for a new frame.
        /// </summary>
        public void NewFrame()
        {
            if (mappedBuffers.Count > 0)
                Commit();

            uint disposalCount = uniformBufferPool.DisposalCount;

            if (lastCleanupDisposalCount != disposalCount && resourceSetCache.Count > 0)
            {
                lastCleanupDisposalCount = disposalCount;

                foreach ((var key, ResourceSet set) in resourceSetCache)
                {
                    if (key.Buffer.IsDisposed)
                    {
                        deadResourceSets.Add(key);
                        set.Dispose();
                    }
                }

                if (deadResourceSets.Count > 0)
                {
                    for (int i = 0; i < deadResourceSets.Count; i++)
                        resourceSetCache.Remove(deadResourceSets[i]);

                    deadResourceSets.Clear();
                }
            }

            inUseBuffers.Clear();
            inUseBufferReferences.Clear();
            currentBuffer = 0;
            currentWriteIndex = 0;

            Debug.Assert(mappedBuffers.Count == 0);
        }
    }

    internal readonly record struct UniformBufferChunk(ResourceReference Buffer, int Offset, int Size);

    internal readonly record struct UniformBufferReference(UniformBufferChunk Chunk, int OffsetInChunk);
}

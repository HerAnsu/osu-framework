// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Veldrid;
using osu.Framework.Graphics.Veldrid.Buffers;
using osu.Framework.Graphics.Veldrid.Vertices;
using osu.Framework.Statistics;
using osu.Framework.Utils;
using Veldrid;

namespace osu.Framework.Graphics.Rendering.Deferred.Allocation
{
    /// <summary>
    /// Handles contiguous allocation of all vertex memory.
    /// </summary>
    internal class VertexManager
    {
        private const int buffer_size = 2 * 1024 * 1024; // 2MB per VBO.

        private readonly DeferredContext context;
        private readonly DeviceBufferPool vertexBufferPool;
        private readonly List<IPooledDeviceBuffer> inUseBuffers = new List<IPooledDeviceBuffer>();
        private readonly List<MappedResource> mappedBuffers = new List<MappedResource>();
        private readonly VeldridIndexBuffer?[] indexBuffers = new VeldridIndexBuffer?[2];

        private int currentWriteBuffer;
        private int currentWriteIndex;
        private int lastWriteStride;
        private int currentDrawBuffer;
        private int currentDrawIndex;
        private int lastDrawStride;

        public VertexManager(DeferredContext context)
        {
            this.context = context;
            vertexBufferPool = new DeviceBufferPool(context.Graphics, buffer_size, BufferUsage.VertexBuffer, nameof(VertexManager));
        }

        /// <summary>
        /// Writes vertices directly into the mapped vertex buffer.
        /// </summary>
        /// <param name="vertices">The vertices to write. Length must be an exact multiple of <paramref name="primitiveSize"/> vertices.</param>
        /// <param name="primitiveSize">The number of vertices per primitive.</param>
        /// <typeparam name="T">The type of primitive.</typeparam>
        public unsafe void WriteDirect<T>(ReadOnlySpan<T> vertices, int primitiveSize)
            where T : unmanaged, IEquatable<T>, IVertex
        {
            if (vertices.IsEmpty)
                return;

            int vertexStride = VeldridVertexUtils<T>.STRIDE;
            int primitiveByteSize = primitiveSize * vertexStride;
            int byteLength = vertices.Length * vertexStride;

            if (lastWriteStride != vertexStride && currentWriteIndex != 0)
                currentWriteIndex = MathUtils.DivideRoundUp(currentWriteIndex, vertexStride) * vertexStride;
            lastWriteStride = vertexStride;

            if (currentWriteIndex + byteLength < buffer_size)
            {
                ensureWriteBufferMapped();

                ref byte src = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(vertices));
                Unsafe.CopyBlockUnaligned(ref *((byte*)mappedBuffers[^1].Data.ToPointer() + currentWriteIndex), ref src, (uint)byteLength);
                currentWriteIndex += byteLength;

                FrameStatistics.Add(StatisticsCounterType.VerticesUpl, vertices.Length / primitiveSize);
                return;
            }

            writeDirectSplitAcrossBuffers(vertices, vertexStride, primitiveSize, primitiveByteSize);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private unsafe void writeDirectSplitAcrossBuffers<T>(ReadOnlySpan<T> vertices, int vertexStride, int primitiveSize, int primitiveByteSize)
            where T : unmanaged, IEquatable<T>, IVertex
        {
            int srcByteOffset = 0;
            int remainingBytes = vertices.Length * vertexStride;
            int totalPrimitives = vertices.Length / primitiveSize;

            ref byte baseSrc = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(vertices));

            while (remainingBytes > 0)
            {
                int availableBytes = buffer_size - 1 - currentWriteIndex;
                int fittingBytes = availableBytes >= primitiveByteSize
                    ? (availableBytes / primitiveByteSize) * primitiveByteSize
                    : 0;

                if (fittingBytes == 0)
                {
                    currentWriteBuffer++;
                    currentWriteIndex = 0;
                    continue;
                }

                int chunkBytes = Math.Min(remainingBytes, fittingBytes);
                ensureWriteBufferMapped();

                ref byte src = ref Unsafe.Add(ref baseSrc, srcByteOffset);
                Unsafe.CopyBlockUnaligned(ref *((byte*)mappedBuffers[^1].Data.ToPointer() + currentWriteIndex), ref src, (uint)chunkBytes);

                currentWriteIndex += chunkBytes;
                srcByteOffset += chunkBytes;
                remainingBytes -= chunkBytes;
            }

            FrameStatistics.Add(StatisticsCounterType.VerticesUpl, totalPrimitives);
        }

        public void Write<T>(in MemoryReference memory, int primitiveSize)
            where T : unmanaged, IEquatable<T>, IVertex
        {
            // Make sure vertices are aligned to their strides.
            int vertexStride = VeldridVertexUtils<T>.STRIDE;
            int primitiveByteSize = primitiveSize * vertexStride;

            if (lastWriteStride != vertexStride && currentWriteIndex != 0)
                currentWriteIndex = MathUtils.DivideRoundUp(currentWriteIndex, vertexStride) * vertexStride;
            lastWriteStride = vertexStride;

            if (currentWriteIndex + memory.Length < buffer_size)
            {
                ensureWriteBufferMapped();
                memory.WriteTo(context, mappedBuffers[^1], currentWriteIndex);
                currentWriteIndex += memory.Length;

                FrameStatistics.Add(StatisticsCounterType.VerticesUpl, memory.Length / primitiveByteSize);
                return;
            }

            writeSplitAcrossBuffers(in memory, primitiveByteSize);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void writeSplitAcrossBuffers(in MemoryReference memory, int primitiveByteSize)
        {
            int srcOffset = memory.Offset;
            int remainingBytes = memory.Length;
            int totalPrimitives = remainingBytes / primitiveByteSize;

            while (remainingBytes > 0)
            {
                int availableBytes = buffer_size - 1 - currentWriteIndex;
                int fittingBytes = availableBytes >= primitiveByteSize
                    ? (availableBytes / primitiveByteSize) * primitiveByteSize
                    : 0;

                if (fittingBytes == 0)
                {
                    currentWriteBuffer++;
                    currentWriteIndex = 0;
                    continue;
                }

                int chunkBytes = Math.Min(remainingBytes, fittingBytes);
                ensureWriteBufferMapped();

                var slice = new MemoryReference(memory.BufferId, srcOffset, chunkBytes);
                slice.WriteTo(context, mappedBuffers[^1], currentWriteIndex);

                currentWriteIndex += chunkBytes;
                srcOffset += chunkBytes;
                remainingBytes -= chunkBytes;
            }

            FrameStatistics.Add(StatisticsCounterType.VerticesUpl, totalPrimitives);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ensureWriteBufferMapped()
        {
            if (currentWriteBuffer == inUseBuffers.Count)
                mapNextWriteBuffer();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void mapNextWriteBuffer()
        {
            IPooledDeviceBuffer newBuffer = vertexBufferPool.Get();

            inUseBuffers.Add(newBuffer);
            mappedBuffers.Add(context.Device.Map(newBuffer.Buffer, MapMode.Write));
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
        /// Draws vertices from the vertex buffer.
        /// </summary>
        /// <param name="vertexCount">The number of vertices to draw.</param>
        /// <param name="topology">The vertex topology.</param>
        /// <param name="indexLayout">The index buffer layout.</param>
        /// <param name="primitiveSize">The number of vertices in a primitive.</param>
        /// <typeparam name="T">The vertex type.</typeparam>
        /// <exception cref="ArgumentOutOfRangeException">If the <paramref name="indexLayout"/> is not supported.</exception>
        public void Draw<T>(int vertexCount, PrimitiveTopology topology, VeldridIndexLayout indexLayout, int primitiveSize)
            where T : unmanaged, IEquatable<T>, IVertex
        {
            if (vertexCount == 0)
                return;

            int vertexStride = VeldridVertexUtils<T>.STRIDE;
            int primitiveByteSize = primitiveSize * vertexStride;

            ref VeldridIndexBuffer? indexBuffer = ref indexBuffers[(int)indexLayout];

            switch (indexLayout)
            {
                case VeldridIndexLayout.Linear:
                    indexBuffer ??= new VeldridIndexBuffer(context.Renderer, context.Graphics, VeldridIndexLayout.Linear, IRenderer.MAX_VERTICES);
                    break;

                case VeldridIndexLayout.Quad:
                    indexBuffer ??= new VeldridIndexBuffer(context.Renderer, context.Graphics, VeldridIndexLayout.Quad, IRenderer.MAX_QUADS * IRenderer.VERTICES_PER_QUAD);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(indexLayout), indexLayout, null);
            }

            context.Graphics.SetIndexBuffer(indexBuffer);

            while (vertexCount > 0)
            {
                // Make sure vertices are aligned to their strides.
                if (lastDrawStride != vertexStride && currentDrawIndex != 0)
                    currentDrawIndex = MathUtils.DivideRoundUp(currentDrawIndex, vertexStride) * vertexStride;
                lastDrawStride = vertexStride;

                // Jump to the next buffer index if the current draw call can't draw at least one primitive with the remaining data.
                if (currentDrawIndex + primitiveByteSize >= buffer_size)
                {
                    currentDrawBuffer++;
                    currentDrawIndex = 0;
                }

                // Each draw call can only draw a certain number of vertices. This is the minimum of:
                // 1. The amount of vertices requested.
                // 2. The amount of vertices that can be drawn given the index buffer (generally a ushort, so capped to 65535 vertices).
                // 3. The amount of primitives that can be drawn. Each draw call must form complete primitives.
                int maxPrimitives = (buffer_size - currentDrawIndex) / primitiveByteSize;
                int verticesToDraw = Math.Min(maxPrimitives * primitiveSize, Math.Min(vertexCount, indexBuffer.VertexCapacity));
                int vertexOffset = currentDrawIndex / vertexStride;

                // Bind the vertex buffer.
                context.Graphics.SetVertexBuffer(inUseBuffers[currentDrawBuffer].Buffer, VeldridVertexUtils<T>.Layout);
                context.Graphics.DrawVertices(topology.ToPrimitiveTopology(), 0, verticesToDraw, vertexOffset);

                currentDrawIndex += verticesToDraw * vertexStride;
                vertexCount -= verticesToDraw;
            }
        }

        public void Reset()
        {
            if (mappedBuffers.Count > 0)
                Commit();

            inUseBuffers.Clear();

            currentWriteBuffer = 0;
            currentWriteIndex = 0;
            lastWriteStride = 0;
            currentDrawBuffer = 0;
            currentDrawIndex = 0;
            lastDrawStride = 0;

            Debug.Assert(mappedBuffers.Count == 0);
        }
    }
}

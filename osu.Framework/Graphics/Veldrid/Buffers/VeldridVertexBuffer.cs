// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using osu.Framework.Development;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Veldrid.Buffers.Staging;
using osu.Framework.Graphics.Veldrid.Vertices;
using osu.Framework.Platform;
using osu.Framework.Statistics;
using Veldrid;
using BufferUsage = Veldrid.BufferUsage;

namespace osu.Framework.Graphics.Veldrid.Buffers
{
    internal class VeldridVertexBuffer<T> : IVeldridVertexBuffer<T>
        where T : unmanaged, IEquatable<T>, IVertex
    {
        private readonly VeldridRenderer renderer;

        private NativeMemoryTracker.NativeMemoryLease? memoryLease;
        private IStagingBuffer<T>? stagingBuffer;
        private PersistentStagingBuffer<T>? persistentStagingBuffer;

        private DeviceBuffer? buffer;

        DeviceBuffer IVeldridVertexBuffer<T>.Buffer => buffer ?? throw new InvalidOperationException("The buffer is not initialised yet.");

        private int lastWrittenVertexIndex = -1;

        /// <summary>
        /// Gets the number of vertices in this <see cref="VeldridVertexBuffer{T}"/>.
        /// </summary>
        public int Size { get; }

        public VeldridVertexBuffer(VeldridRenderer renderer, int amountVertices)
        {
            this.renderer = renderer;

            Size = amountVertices;
        }

        /// <summary>
        /// Sets the vertex at a specific index of this <see cref="VeldridVertexBuffer{T}"/>.
        /// </summary>
        /// <param name="vertexIndex">The index of the vertex.</param>
        /// <param name="vertex">The vertex.</param>
        /// <returns>Whether the vertex changed.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool SetVertex(int vertexIndex, in T vertex)
        {
            if (stagingBuffer == null || LastUseFrameIndex != renderer.FrameIndex)
                ensureActiveForFrame();

            ref T currentVertex = ref persistentStagingBuffer != null
                ? ref persistentStagingBuffer.GetVertexRef(vertexIndex)
                : ref stagingBuffer!.Data[vertexIndex];
            bool isNewVertex = vertexIndex > lastWrittenVertexIndex || !currentVertex.Equals(vertex);

            currentVertex = vertex;
            if (vertexIndex > lastWrittenVertexIndex)
                lastWrittenVertexIndex = vertexIndex;

            return isNewVertex;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool SetQuad(int startVertexIndex, in T v0, in T v1, in T v2, in T v3, out int firstChanged, out int lastChanged)
        {
            if (stagingBuffer == null || LastUseFrameIndex != renderer.FrameIndex)
                ensureActiveForFrame();

            Span<T> slice = stagingBuffer!.Data.Slice(startVertexIndex, 4);

            bool isTail = startVertexIndex + 3 > lastWrittenVertexIndex;
            bool c0 = (isTail && startVertexIndex > lastWrittenVertexIndex) || !slice[0].Equals(v0);
            bool c1 = (isTail && startVertexIndex + 1 > lastWrittenVertexIndex) || !slice[1].Equals(v1);
            bool c2 = (isTail && startVertexIndex + 2 > lastWrittenVertexIndex) || !slice[2].Equals(v2);
            bool c3 = isTail || !slice[3].Equals(v3);

            slice[0] = v0;
            slice[1] = v1;
            slice[2] = v2;
            slice[3] = v3;

            if (isTail)
                lastWrittenVertexIndex = startVertexIndex + 3;

            if (c0 | c1 | c2 | c3)
            {
                firstChanged = c0 ? startVertexIndex : c1 ? startVertexIndex + 1 : c2 ? startVertexIndex + 2 : startVertexIndex + 3;
                lastChanged = c3 ? startVertexIndex + 4 : c2 ? startVertexIndex + 3 : c1 ? startVertexIndex + 2 : startVertexIndex + 1;
                return true;
            }

            firstChanged = 0;
            lastChanged = 0;
            return false;
        }

        public void UpdateRange(int startIndex, int endIndex)
        {
            if (buffer == null)
                initialiseGpuBuffer();

            Debug.Assert(stagingBuffer != null);
            Debug.Assert(buffer != null);

            int countVertices = endIndex - startIndex;
            stagingBuffer.CopyTo(buffer, (uint)startIndex, (uint)startIndex, (uint)countVertices);

            FrameStatistics.Add(StatisticsCounterType.VerticesUpl, countVertices);
        }

        private void initialiseGpuBuffer()
        {
            ThreadSafety.EnsureDrawThread();

            ensureActiveForFrame();
            Debug.Assert(stagingBuffer != null);

            buffer = renderer.Factory.CreateBuffer(new BufferDescription((uint)(Size * VeldridVertexUtils<T>.STRIDE), BufferUsage.VertexBuffer | stagingBuffer.CopyTargetUsageFlags));
            memoryLease = NativeMemoryTracker.AddMemory(this, buffer.SizeInBytes);
        }

        private void ensureActiveForFrame()
        {
            ThreadSafety.EnsureDrawThread();

            if (!InUse)
            {
                stagingBuffer = renderer.CreateStagingBuffer<T>((uint)Size);
                persistentStagingBuffer = stagingBuffer as PersistentStagingBuffer<T>;
                renderer.RegisterVertexBufferUse(this);
            }

            LastUseFrameIndex = renderer.FrameIndex;
        }

        ~VeldridVertexBuffer()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected bool IsDisposed { get; private set; }

        protected virtual void Dispose(bool disposing)
        {
            if (IsDisposed)
                return;

            ((IVertexBuffer)this).Free();

            IsDisposed = true;
        }

        public ulong LastUseFrameIndex { get; private set; }

        public bool InUse => LastUseFrameIndex > 0;

        public void Free()
        {
            if (buffer != null || memoryLease != null || stagingBuffer != null)
            {
                // Using a tuple instead of `this`-reference because the object may be reused after free, and so
                // buffer, memoryLease, and stagingBuffer need to be nulled immediately.
                renderer.ScheduleDisposal(static t =>
                {
                    t.buffer?.Dispose();
                    t.memoryLease?.Dispose();
                    t.stagingBuffer?.Dispose();
                }, (buffer, memoryLease, stagingBuffer));
            }

            buffer = null;
            memoryLease = null;
            stagingBuffer = null;
            persistentStagingBuffer = null;
            lastWrittenVertexIndex = -1;

            LastUseFrameIndex = 0;
        }
    }
}

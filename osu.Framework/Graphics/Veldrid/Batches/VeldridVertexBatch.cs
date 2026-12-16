// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Veldrid.Buffers;
using osu.Framework.Platform;
using osu.Framework.Statistics;

namespace osu.Framework.Graphics.Veldrid.Batches
{
    internal abstract class VeldridVertexBatch<T> : IVertexBatch<T>, IQuadVertexBatch<T>
        where T : unmanaged, IEquatable<T>, IVertex
    {
        /// <summary>
        /// Most documentation recommends that three buffers are used to avoid contention.
        ///
        /// We already have a triple buffer governing draw nodes.
        /// In theory we could set this to two, but there's also a global usage of a vertex batch in <see cref="VeldridRenderer"/> (see <see cref="Renderer.DefaultQuadBatch"/>).
        ///
        /// So this is for now an unfortunate memory overhead. Further work could be done to provide
        /// these in a way they were not created per draw-node, reducing buffer overhead from 9 to 3.
        /// </summary>
        private const int vertex_buffer_count = 3;

        /// <summary>
        /// Multiple VBOs in a swap chain to try our best to avoid GPU contention.
        /// </summary>
        private readonly List<IVeldridVertexBuffer<T>>[] vertexBuffers = new List<IVeldridVertexBuffer<T>>[FrameworkEnvironment.VertexBufferCount ?? vertex_buffer_count];

        /// <summary>
        /// The number of vertices in each VertexBuffer.
        /// </summary>
        public int Size { get; }

        // this represents the range of vertices that require synchronisation with the GPU before issuing a draw call.
        // this is left unused on VBO implementations that don't require synchronisation.
        private int synchronisationBeginIndex = -1;
        private int synchronisationEndIndex = -1;

        private int currentBufferIndex;
        private int currentVertexIndex;
        private int currentDrawIndex;

        private ulong cachedFrameIndex = ulong.MaxValue;
        private List<IVeldridVertexBuffer<T>>? cachedFrameBuffers;
        private IVeldridVertexBuffer<T>? currentBuffer;

        private readonly VeldridRenderer renderer;
        private readonly PrimitiveTopology primitiveType;
        private readonly VeldridIndexLayout indexLayout;

        protected VeldridVertexBatch(VeldridRenderer renderer, int size, PrimitiveTopology primitiveType, VeldridIndexLayout indexLayout)
        {
            Size = size;
            this.renderer = renderer;
            this.primitiveType = primitiveType;
            this.indexLayout = indexLayout;

            AddAction = Add;

            for (int i = 0; i < vertexBuffers.Length; i++)
                vertexBuffers[i] = new List<IVeldridVertexBuffer<T>>();
        }

        #region Disposal

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected void Dispose(bool disposing)
        {
            if (disposing)
            {
                for (int i = 0; i < vertexBuffers.Length; i++)
                {
                    foreach (IVeldridVertexBuffer<T> vbo in vertexBuffers[i])
                        vbo.Dispose();
                }
            }
        }

        #endregion

        void IVertexBatch.ResetCounters()
        {
            synchronisationBeginIndex = -1;
            currentBufferIndex = 0;
            currentVertexIndex = 0;
            currentDrawIndex = 0;
            cachedFrameIndex = ulong.MaxValue;
            cachedFrameBuffers = null;
            currentBuffer = null;
        }

        protected IVeldridVertexBuffer<T> CreateVertexBuffer(VeldridRenderer renderer)
        {
            return renderer.SurfaceType == GraphicsSurfaceType.Metal
                ? new VeldridMetalVertexBuffer<T>(renderer, Size)
                : new VeldridVertexBuffer<T>(renderer, Size);
        }

        /// <summary>
        /// Adds a vertex to this <see cref="VeldridVertexBatch{T}"/>.
        /// </summary>
        /// <param name="v">The vertex to add.</param>
        public void Add(T v)
        {
            renderer.SetActiveBatch(this);

            if (currentVertexIndex >= Size)
            {
                Draw();
                FrameStatistics.Increment(StatisticsCounterType.VBufOverflow);

                currentBufferIndex++;
                currentVertexIndex = 0;
                currentDrawIndex = 0;
                currentBuffer = null;
            }

            IVeldridVertexBuffer<T> buffer = currentBuffer ?? resolveCurrentBuffer();

            if (buffer.SetVertex(currentVertexIndex, in v))
            {
                if (synchronisationBeginIndex == -1)
                    synchronisationBeginIndex = currentVertexIndex;

                synchronisationEndIndex = currentVertexIndex + 1;
            }

            ++currentVertexIndex;
        }

        public void AddQuad(in T v0, in T v1, in T v2, in T v3)
        {
            renderer.SetActiveBatch(this);

            if (currentVertexIndex + 4 > Size)
            {
                if (currentVertexIndex == Size && Size >= 4)
                {
                    Draw();
                    FrameStatistics.Increment(StatisticsCounterType.VBufOverflow);

                    currentBufferIndex++;
                    currentVertexIndex = 0;
                    currentDrawIndex = 0;
                    currentBuffer = null;
                }
                else
                {
                    Add(v0);
                    Add(v1);
                    Add(v2);
                    Add(v3);
                    return;
                }
            }

            IVeldridVertexBuffer<T> buffer = currentBuffer ?? resolveCurrentBuffer();
            int idx = currentVertexIndex;

            bool c0 = buffer.SetVertex(idx, in v0);
            bool c1 = buffer.SetVertex(idx + 1, in v1);
            bool c2 = buffer.SetVertex(idx + 2, in v2);
            bool c3 = buffer.SetVertex(idx + 3, in v3);

            if (c0 | c1 | c2 | c3)
            {
                int firstChanged = c0 ? idx : c1 ? idx + 1 : c2 ? idx + 2 : idx + 3;
                int lastChanged = c3 ? idx + 4 : c2 ? idx + 3 : c1 ? idx + 2 : idx + 1;

                if (synchronisationBeginIndex == -1)
                    synchronisationBeginIndex = firstChanged;

                synchronisationEndIndex = lastChanged;
            }

            currentVertexIndex = idx + 4;
        }

        private IVeldridVertexBuffer<T> resolveCurrentBuffer()
        {
            ulong frameIndex = renderer.FrameIndex;

            if (cachedFrameIndex != frameIndex || cachedFrameBuffers == null)
            {
                cachedFrameIndex = frameIndex;
                cachedFrameBuffers = vertexBuffers[frameIndex % (ulong)vertexBuffers.Length];
            }

            if (currentBufferIndex >= cachedFrameBuffers.Count)
                cachedFrameBuffers.Add(CreateVertexBuffer(renderer));

            return currentBuffer = cachedFrameBuffers[currentBufferIndex];
        }

        /// <summary>
        /// Adds a vertex to this <see cref="VeldridVertexBatch{T}"/>.
        /// This is a cached delegate of <see cref="Add"/> that should be used in memory-critical locations such as <see cref="DrawNode"/>s.
        /// </summary>
        public Action<T> AddAction { get; private set; }

        public int Draw()
        {
            int countToDraw = currentVertexIndex - currentDrawIndex;
            int drawStartIndex = currentDrawIndex;
            currentDrawIndex = currentVertexIndex;

            if (countToDraw == 0)
                return 0;

            IVeldridVertexBuffer<T> buffer = currentBuffer ?? resolveCurrentBuffer();

            if (synchronisationBeginIndex >= 0)
                buffer.UpdateRange(synchronisationBeginIndex, synchronisationEndIndex);

            renderer.BindVertexBuffer(buffer);
            renderer.BindIndexBuffer(indexLayout, Size);
            renderer.DrawVertices(primitiveType, drawStartIndex, countToDraw);

            // When using multiple buffers we advance to the next one with every draw to prevent contention on the same buffer with future vertex updates.
            synchronisationBeginIndex = -1;

            return countToDraw;
        }
    }
}

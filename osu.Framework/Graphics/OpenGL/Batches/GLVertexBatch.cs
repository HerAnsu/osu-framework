// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics.OpenGL.Buffers;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Statistics;

namespace osu.Framework.Graphics.OpenGL.Batches
{
    internal abstract class GLVertexBatch<T> : IVertexBatch<T>, IQuadVertexBatch<T>
        where T : unmanaged, IEquatable<T>, IVertex
    {
        public List<GLVertexBuffer<T>> VertexBuffers = new List<GLVertexBuffer<T>>();

        /// <summary>
        /// The number of vertices in each VertexBuffer.
        /// </summary>
        public int Size { get; }

        private int changeBeginIndex = -1;
        private int changeEndIndex = -1;

        private int currentBufferIndex;
        private int currentVertexIndex;
        private GLVertexBuffer<T>? currentBuffer;

        private readonly GLRenderer renderer;
        private readonly int maxBuffers;

        private GLVertexBuffer<T> currentVertexBuffer => VertexBuffers[currentBufferIndex];

        protected GLVertexBatch(GLRenderer renderer, int bufferSize, int maxBuffers)
        {
            Size = bufferSize;
            this.renderer = renderer;
            this.maxBuffers = maxBuffers;

            AddAction = Add;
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
                foreach (GLVertexBuffer<T> vbo in VertexBuffers)
                    vbo.Dispose();
            }
        }

        #endregion

        void IVertexBatch.ResetCounters()
        {
            changeBeginIndex = -1;
            currentBufferIndex = 0;
            currentVertexIndex = 0;
            currentBuffer = null;
        }

        protected abstract GLVertexBuffer<T> CreateVertexBuffer(GLRenderer renderer);

        /// <summary>
        /// Adds a vertex to this <see cref="GLVertexBatch{T}"/>.
        /// </summary>
        /// <param name="v">The vertex to add.</param>
        public void Add(T v)
        {
            renderer.SetActiveBatch(this);

            if (currentVertexIndex >= Size)
            {
                Draw();
                FrameStatistics.Increment(StatisticsCounterType.VBufOverflow);
            }

            GLVertexBuffer<T> buffer = currentBuffer ?? resolveCurrentBuffer();

            if (buffer.SetVertex(currentVertexIndex, in v))
            {
                if (changeBeginIndex == -1)
                    changeBeginIndex = currentVertexIndex;

                changeEndIndex = currentVertexIndex + 1;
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

            GLVertexBuffer<T> buffer = currentBuffer ?? resolveCurrentBuffer();
            int idx = currentVertexIndex;

            bool c0 = buffer.SetVertex(idx, in v0);
            bool c1 = buffer.SetVertex(idx + 1, in v1);
            bool c2 = buffer.SetVertex(idx + 2, in v2);
            bool c3 = buffer.SetVertex(idx + 3, in v3);

            if (c0 | c1 | c2 | c3)
            {
                int firstChanged = c0 ? idx : c1 ? idx + 1 : c2 ? idx + 2 : idx + 3;
                int lastChanged = c3 ? idx + 4 : c2 ? idx + 3 : c1 ? idx + 2 : idx + 1;

                if (changeBeginIndex == -1)
                    changeBeginIndex = firstChanged;

                changeEndIndex = lastChanged;
            }

            currentVertexIndex = idx + 4;
        }

        private GLVertexBuffer<T> resolveCurrentBuffer()
        {
            while (currentBufferIndex >= VertexBuffers.Count)
                VertexBuffers.Add(CreateVertexBuffer(renderer));

            return currentBuffer = VertexBuffers[currentBufferIndex];
        }

        /// <summary>
        /// Adds a vertex to this <see cref="GLVertexBatch{T}"/>.
        /// This is a cached delegate of <see cref="Add"/> that should be used in memory-critical locations such as <see cref="DrawNode"/>s.
        /// </summary>
        public Action<T> AddAction { get; private set; }

        public int Draw()
        {
            int countToDraw = currentVertexIndex;
            currentVertexIndex = 0;

            if (countToDraw == 0)
                return 0;

            GLVertexBuffer<T> vertexBuffer = currentBuffer ?? resolveCurrentBuffer();
            if (changeBeginIndex >= 0)
                vertexBuffer.UpdateRange(changeBeginIndex, changeEndIndex);

            vertexBuffer.DrawRange(0, countToDraw);

            // When using multiple buffers we advance to the next one with every draw to prevent contention on the same buffer with future vertex updates.
            //TODO: let us know if we exceed and roll over to zero here.
            currentBufferIndex = (currentBufferIndex + 1) % maxBuffers;
            currentBuffer = null;
            changeBeginIndex = -1;

            return countToDraw;
        }
    }
}

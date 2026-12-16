// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osu.Framework.Graphics.Rendering.Deferred.Allocation;
using osu.Framework.Graphics.Rendering.Deferred.Events;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Veldrid.Buffers;

namespace osu.Framework.Graphics.Rendering.Deferred
{
    internal class DeferredVertexBatch<TVertex> : IVertexBatch<TVertex>, IQuadVertexBatch<TVertex>, IDeferredVertexBatch
        where TVertex : unmanaged, IEquatable<TVertex>, IVertex
    {
        // Divisible by 1, 2, 3, and 4 so flushing at capacity always lands on an exact primitive boundary.
        private const int staged_vertex_capacity = 768;

        private static readonly TVertex[] staged_vertices = new TVertex[staged_vertex_capacity];

        // ReSharper disable once StaticMemberInGenericType
        private static int stagedVertexCount;

        public Action<TVertex> AddAction { get; }

        private readonly DeferredRenderer renderer;
        private readonly PrimitiveTopology topology;
        private readonly VeldridIndexLayout indexLayout;
        private readonly int primitiveSize;

        private int currentDrawCount;
        private ResourceReference cachedBatchReference;
        private ulong cachedBatchReferenceFrame = ulong.MaxValue;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ResourceReference getBatchReference()
        {
            ulong frameIndex = renderer.FrameIndex;
            if (cachedBatchReferenceFrame != frameIndex)
            {
                cachedBatchReference = renderer.Context.Reference(this);
                cachedBatchReferenceFrame = frameIndex;
            }

            return cachedBatchReference;
        }

        public DeferredVertexBatch(DeferredRenderer renderer, PrimitiveTopology topology, VeldridIndexLayout indexLayout)
        {
            this.renderer = renderer;

            this.topology = topology;
            this.indexLayout = indexLayout;

            if (this.indexLayout == VeldridIndexLayout.Linear)
            {
                switch (this.topology)
                {
                    case PrimitiveTopology.Points:
                        primitiveSize = 1;
                        break;

                    case PrimitiveTopology.Lines:
                        primitiveSize = 2;
                        break;

                    case PrimitiveTopology.Triangles:
                        primitiveSize = 3;
                        break;

                    case PrimitiveTopology.LineStrip:
                    case PrimitiveTopology.TriangleStrip:
                        throw new NotImplementedException($"Topology '{topology}' is not yet implemented for this renderer.");

                    default:
                        throw new ArgumentOutOfRangeException(nameof(topology));
                }
            }
            else
                primitiveSize = 4;

            AddAction = ((IVertexBatch<TVertex>)this).Add;
        }

        public void Write(in MemoryReference primitive)
            => renderer.Context.VertexManager.Write<TVertex>(in primitive, primitiveSize);

        public void Draw(int count)
            => renderer.Context.VertexManager.Draw<TVertex>(count, topology, indexLayout, primitiveSize);

        int IVertexBatch.Size
            => int.MaxValue;

        int IVertexBatch.Draw()
        {
            int count = currentDrawCount;
            currentDrawCount = 0;

            if (count == 0)
                return 0;

            if (stagedVertexCount > 0)
                flushStagedVertices();

            renderer.DrawVertices(topology, 0, count);
            renderer.Context.EnqueueEvent(FlushEvent.Create(getBatchReference(), count));
            return count;
        }

        void IVertexBatch.ResetCounters()
        {
            stagedVertexCount = 0;
            currentDrawCount = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void IVertexBatch<TVertex>.Add(TVertex vertex)
        {
            renderer.SetActiveBatch(this);

            staged_vertices[stagedVertexCount++] = vertex;
            currentDrawCount++;

            if (stagedVertexCount == staged_vertex_capacity)
                flushStagedVertices();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void IQuadVertexBatch<TVertex>.AddQuad(in TVertex v0, in TVertex v1, in TVertex v2, in TVertex v3)
        {
            renderer.SetActiveBatch(this);

            int idx = stagedVertexCount;

            if (idx + 4 <= staged_vertex_capacity)
            {
                TVertex[] staged = staged_vertices;
                staged[idx + 3] = v3;
                staged[idx] = v0;
                staged[idx + 1] = v1;
                staged[idx + 2] = v2;

                stagedVertexCount = idx + 4;
                currentDrawCount += 4;

                if (stagedVertexCount == staged_vertex_capacity)
                    flushStagedVertices();

                return;
            }

            ((IVertexBatch<TVertex>)this).Add(v0);
            ((IVertexBatch<TVertex>)this).Add(v1);
            ((IVertexBatch<TVertex>)this).Add(v2);
            ((IVertexBatch<TVertex>)this).Add(v3);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void flushStagedVertices()
        {
            int completeVertices = stagedVertexCount - (stagedVertexCount % primitiveSize);
            stagedVertexCount = 0;

            if (completeVertices > 0)
                renderer.Context.EnqueueEvent(AddPrimitiveToBatchEvent.Create(renderer, getBatchReference(), staged_vertices.AsSpan(0, completeVertices)));
        }

        public void Dispose()
        {
        }
    }
}

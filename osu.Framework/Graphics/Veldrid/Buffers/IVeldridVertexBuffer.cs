// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using Veldrid;

namespace osu.Framework.Graphics.Veldrid.Buffers
{
    internal interface IVeldridVertexBuffer<T> : IVertexBuffer, IDisposable
        where T : unmanaged, IEquatable<T>, IVertex
    {
        /// <summary>
        /// Gets the number of vertices in this <see cref="IVeldridVertexBuffer{T}"/>.
        /// </summary>
        int Size { get; }

        /// <summary>
        /// The underlying <see cref="DeviceBuffer"/> to bind for drawing.
        /// </summary>
        DeviceBuffer Buffer { get; }

        /// <summary>
        /// Sets the vertex at a specific index of this <see cref="VeldridVertexBuffer{T}"/>.
        /// </summary>
        /// <param name="vertexIndex">The index of the vertex.</param>
        /// <param name="vertex">The vertex.</param>
        /// <returns>Whether synchronisation for this vertex is required. If true, <see cref="UpdateRange"/> should be called with this vertex included.</returns>
        bool SetVertex(int vertexIndex, in T vertex);

        /// <summary>
        /// Sets 4 consecutive quad vertices starting at <paramref name="startVertexIndex"/>.
        /// </summary>
        bool SetQuad(int startVertexIndex, in T v0, in T v1, in T v2, in T v3, out int firstChanged, out int lastChanged)
        {
            bool c0 = SetVertex(startVertexIndex, in v0);
            bool c1 = SetVertex(startVertexIndex + 1, in v1);
            bool c2 = SetVertex(startVertexIndex + 2, in v2);
            bool c3 = SetVertex(startVertexIndex + 3, in v3);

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

        /// <summary>
        /// Populates the vertices at the specified range to the GPU buffer.
        /// </summary>
        /// <param name="from">The beginning vertex index.</param>
        /// <param name="to">The ending vertex index.</param>
        void UpdateRange(int from, int to);
    }
}

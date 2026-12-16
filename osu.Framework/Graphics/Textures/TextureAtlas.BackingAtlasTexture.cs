// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osuTK.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace osu.Framework.Graphics.Textures
{
    public partial class TextureAtlas
    {
        /// <summary>
        /// A texture which is acting as the backing for an atlas.
        /// </summary>
        private class BackingAtlasTexture : Texture
        {
            /// <summary>
            /// The amount of padding around each texture in the atlas.
            /// </summary>
            private readonly int padding;

            private readonly RectangleI atlasBounds;

#pragma warning disable IDE0052
            // Keep a reference to the parent for the texture visualiser.
            // ReSharper disable once NotAccessedField.Local
            private readonly Texture parent;
#pragma warning restore IDE0052

            private static readonly Color4 initialisation_colour = default;

            public BackingAtlasTexture(IRenderer renderer, int width, int height, bool manualMipmaps, TextureFilteringMode filteringMode = TextureFilteringMode.Linear, int padding = 0)
                : this(renderer.CreateTexture(width, height, manualMipmaps, filteringMode, initialisationColour: initialisation_colour))
            {
                this.padding = padding;
                atlasBounds = new RectangleI(0, 0, Width, Height);
            }

            private BackingAtlasTexture(Texture parent)
                : base(parent)
            {
                this.parent = parent;
                IsAtlasTexture = parent.IsAtlasTexture = true;
            }

            internal override void SetData(ITextureUpload upload, WrapMode wrapModeS, WrapMode wrapModeT, Opacity? opacity)
            {
                // Can only perform padding when the bounds are a sub-part of the texture
                RectangleI middleBounds = upload.Bounds;

                if (middleBounds.IsEmpty || middleBounds.Width * middleBounds.Height > upload.Data.Length)
                {
                    // For a texture atlas, we don't care about opacity, so we avoid
                    // any computations related to it by assuming it to be mixed.
                    base.SetData(upload, wrapModeS, wrapModeT, Opacity.Mixed);
                    return;
                }

                int actualPadding = padding / (1 << upload.Level);

                if (actualPadding > 0)
                {
                    var data = upload.Data;

                    uploadCornerPadding(data, middleBounds, actualPadding, wrapModeS != WrapMode.None && wrapModeT != WrapMode.None);
                    uploadHorizontalPadding(data, middleBounds, actualPadding, wrapModeS != WrapMode.None);
                    uploadVerticalPadding(data, middleBounds, actualPadding, wrapModeT != WrapMode.None);
                }

                // Upload the middle part of the texture
                // For a texture atlas, we don't care about opacity, so we avoid
                // any computations related to it by assuming it to be mixed.
                base.SetData(upload, wrapModeS, wrapModeT, Opacity.Mixed);
            }

            private void uploadVerticalPadding(ReadOnlySpan<Rgba32> upload, RectangleI middleBounds, int actualPadding, bool fillOpaque)
            {
                uploadVerticalSide(upload, middleBounds, new RectangleI(middleBounds.X, middleBounds.Y - actualPadding, middleBounds.Width, actualPadding).Intersect(atlasBounds), 0, fillOpaque);
                uploadVerticalSide(upload, middleBounds, new RectangleI(middleBounds.X, middleBounds.Y + middleBounds.Height, middleBounds.Width, actualPadding).Intersect(atlasBounds), (middleBounds.Height - 1) * middleBounds.Width, fillOpaque);
            }

            private void uploadVerticalSide(ReadOnlySpan<Rgba32> upload, RectangleI middleBounds, RectangleI sideBounds, int index, bool fillOpaque)
            {
                if (sideBounds.IsEmpty)
                    return;

                int sideWidth = sideBounds.Width;
                bool allTransparent = true;

                for (int x = 0; x < sideWidth; ++x)
                {
                    if (!checkEdgeRGB(upload[index + x]))
                    {
                        allTransparent = false;
                        break;
                    }
                }

                // Skip allocating a MemoryAllocatorTextureUpload completely when the edge is transparent
                // (also prevents leaking undisposed MemoryAllocatorTextureUpload buffers to finalizers).
                if (allTransparent)
                    return;

                var sideUpload = new MemoryAllocatorTextureUpload(sideWidth, sideBounds.Height) { Bounds = sideBounds };
                var data = sideUpload.RawData;

                // Populate row 0 once, then replicate across all padding rows via Span.CopyTo.
                for (int x = 0; x < sideWidth; ++x)
                    transferBorderPixel(ref data[x], upload[index + x], fillOpaque);

                var firstRow = data.Slice(0, sideWidth);
                for (int y = 1; y < sideBounds.Height; ++y)
                    firstRow.CopyTo(data.Slice(y * sideWidth, sideWidth));

                // For a texture atlas, we don't care about opacity, so we avoid
                // any computations related to it by assuming it to be mixed.
                base.SetData(sideUpload, WrapMode.None, WrapMode.None, Opacity.Mixed);
            }

            private void uploadHorizontalPadding(ReadOnlySpan<Rgba32> upload, RectangleI middleBounds, int actualPadding, bool fillOpaque)
            {
                uploadHorizontalSide(upload, middleBounds, new RectangleI(middleBounds.X - actualPadding, middleBounds.Y, actualPadding, middleBounds.Height).Intersect(atlasBounds), 0, fillOpaque);
                uploadHorizontalSide(upload, middleBounds, new RectangleI(middleBounds.X + middleBounds.Width, middleBounds.Y, actualPadding, middleBounds.Height).Intersect(atlasBounds), middleBounds.Width - 1, fillOpaque);
            }

            private void uploadHorizontalSide(ReadOnlySpan<Rgba32> upload, RectangleI middleBounds, RectangleI sideBounds, int index, bool fillOpaque)
            {
                if (sideBounds.IsEmpty)
                    return;

                int stride = middleBounds.Width;
                int sideHeight = sideBounds.Height;
                bool allTransparent = true;

                for (int y = 0; y < sideHeight; ++y)
                {
                    if (!checkEdgeRGB(upload[index + y * stride]))
                    {
                        allTransparent = false;
                        break;
                    }
                }

                // Skip allocating a MemoryAllocatorTextureUpload completely when the edge is transparent.
                if (allTransparent)
                    return;

                int sideWidth = sideBounds.Width;
                var sideUpload = new MemoryAllocatorTextureUpload(sideWidth, sideHeight) { Bounds = sideBounds };
                var data = sideUpload.RawData;

                for (int y = 0; y < sideHeight; ++y)
                {
                    Rgba32 pixel = default;
                    transferBorderPixel(ref pixel, upload[index + y * stride], fillOpaque);
                    data.Slice(y * sideWidth, sideWidth).Fill(pixel);
                }

                // For a texture atlas, we don't care about opacity, so we avoid
                // any computations related to it by assuming it to be mixed.
                base.SetData(sideUpload, WrapMode.None, WrapMode.None, Opacity.Mixed);
            }

            private void uploadCornerPadding(ReadOnlySpan<Rgba32> upload, RectangleI middleBounds, int actualPadding, bool fillOpaque)
            {
                int bottomRowStart = (middleBounds.Height - 1) * middleBounds.Width;
                int rightOffset = middleBounds.Width - 1;

                uploadCorner(upload[0], new RectangleI(middleBounds.X - actualPadding, middleBounds.Y - actualPadding, actualPadding, actualPadding).Intersect(atlasBounds), fillOpaque);
                uploadCorner(upload[rightOffset], new RectangleI(middleBounds.X + middleBounds.Width, middleBounds.Y - actualPadding, actualPadding, actualPadding).Intersect(atlasBounds), fillOpaque);
                uploadCorner(upload[bottomRowStart], new RectangleI(middleBounds.X - actualPadding, middleBounds.Y + middleBounds.Height, actualPadding, actualPadding).Intersect(atlasBounds), fillOpaque);
                uploadCorner(upload[bottomRowStart + rightOffset], new RectangleI(middleBounds.X + middleBounds.Width, middleBounds.Y + middleBounds.Height, actualPadding, actualPadding).Intersect(atlasBounds), fillOpaque);
            }

            private void uploadCorner(Rgba32 pixel, RectangleI cornerBounds, bool fillOpaque)
            {
                int nCornerPixels = cornerBounds.Width * cornerBounds.Height;

                // Only upload if we have a non-zero size and if the colour isn't already transparent white
                if (nCornerPixels <= 0 || checkEdgeRGB(pixel))
                    return;

                var cornerUpload = new MemoryAllocatorTextureUpload(cornerBounds.Width, cornerBounds.Height) { Bounds = cornerBounds };
                Rgba32 borderPixel = default;
                transferBorderPixel(ref borderPixel, pixel, fillOpaque);
                cornerUpload.RawData.Slice(0, nCornerPixels).Fill(borderPixel);

                // For a texture atlas, we don't care about opacity, so we avoid
                // any computations related to it by assuming it to be mixed.
                base.SetData(cornerUpload, WrapMode.None, WrapMode.None, Opacity.Mixed);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void transferBorderPixel(ref Rgba32 dest, Rgba32 source, bool fillOpaque)
            {
                dest.R = source.R;
                dest.G = source.G;
                dest.B = source.B;
                dest.A = fillOpaque ? source.A : (byte)0;
            }

            /// <summary>
            /// Check whether the provided upload edge pixel's RGB components match the initialisation colour.
            /// </summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private bool checkEdgeRGB(Rgba32 cornerPixel)
                => cornerPixel.R == initialisation_colour.R
                   && cornerPixel.G == initialisation_colour.G
                   && cornerPixel.B == initialisation_colour.B;
        }
    }
}

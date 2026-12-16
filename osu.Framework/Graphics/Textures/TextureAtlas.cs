// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace osu.Framework.Graphics.Textures
{
    public partial class TextureAtlas
    {
        // We are adding an extra padding on top of the padding required by
        // mipmap blending in order to support smooth edges without antialiasing which requires
        // inflating texture rectangles.
        internal const int PADDING = (1 << IRenderer.MAX_MIPMAP_LEVELS) * Sprite.MAX_EDGE_SMOOTHNESS;
        internal const int WHITE_PIXEL_SIZE = 1;

        private struct Shelf
        {
            public int Y;
            public int Height;
            public int UsedX;
        }

        private readonly List<Shelf> shelves = new List<Shelf>();
        private int nextShelfY;
        private Texture? atlasTexture;

        private readonly IRenderer renderer;
        private readonly int atlasWidth;
        private readonly int atlasHeight;

        private int maxFittableWidth => atlasWidth - PADDING * 2;
        private int maxFittableHeight => atlasHeight - PADDING * 2;

        internal TextureWhitePixel WhitePixel
        {
            get
            {
                if (atlasTexture == null)
                    Reset();

                Debug.Assert(atlasTexture != null, "Atlas texture should not be null after Reset().");

                return new TextureWhitePixel(atlasTexture);
            }
        }

        private readonly bool manualMipmaps;
        private readonly TextureFilteringMode filteringMode;
        private readonly Lock textureRetrievalLock = new Lock();

        public TextureAtlas(IRenderer renderer, int width, int height, bool manualMipmaps = false, TextureFilteringMode filteringMode = TextureFilteringMode.Linear)
        {
            this.renderer = renderer;
            atlasWidth = width;
            atlasHeight = height;
            this.manualMipmaps = manualMipmaps;
            this.filteringMode = filteringMode;
        }

        private int exceedCount;

        /// <summary>
        /// Creates a new empty texture.
        /// </summary>
        /// <remarks>
        /// Existing textures created via <see cref="Add"/> are not cleared and remain accessible by usages.
        /// </remarks>
        public void Reset()
        {
            lock (textureRetrievalLock)
            {
                shelves.Clear();

                // We pass PADDING/2 as opposed to PADDING such that the padded region of each individual texture
                // occupies half of the padded space.
                atlasTexture = new BackingAtlasTexture(renderer, atlasWidth, atlasHeight, manualMipmaps, filteringMode, PADDING / 2);

                RectangleI bounds = new RectangleI(0, 0, WHITE_PIXEL_SIZE, WHITE_PIXEL_SIZE);

                using (var whiteTex = new TextureRegion(atlasTexture, bounds, WrapMode.Repeat, WrapMode.Repeat))
                    // Generate white padding as if the white texture was wrapped, even though it isn't
                    whiteTex.SetData(new TextureUpload(new Image<Rgba32>(SixLabors.ImageSharp.Configuration.Default, whiteTex.Width, whiteTex.Height, new Rgba32(Vector4.One))));

                shelves.Add(new Shelf
                {
                    Y = PADDING,
                    Height = 0,
                    UsedX = PADDING + WHITE_PIXEL_SIZE,
                });

                nextShelfY = bounds.Bottom + PADDING;
            }
        }

        /// <summary>
        /// Add (allocate) a new texture in the atlas.
        /// </summary>
        /// <param name="width">The width of the requested texture.</param>
        /// <param name="height">The height of the requested texture.</param>
        /// <param name="wrapModeS">The horizontal wrap mode of the texture.</param>
        /// <param name="wrapModeT">The vertical wrap mode of the texture.</param>
        /// <returns>A texture, or null if the requested size exceeds the atlas' bounds.</returns>
        public Texture? Add(int width, int height, WrapMode wrapModeS = WrapMode.None, WrapMode wrapModeT = WrapMode.None)
        {
            if (!canFitEmptyTextureAtlas(width, height))
                return null;

            lock (textureRetrievalLock)
            {
                Vector2I position = findPosition(width, height);
                Debug.Assert(atlasTexture != null, "Atlas texture should not be null after findPosition().");

                RectangleI bounds = new RectangleI(position.X, position.Y, width, height);
                return new TextureRegion(atlasTexture, bounds, wrapModeS, wrapModeT);
            }
        }

        /// <summary>
        /// Whether or not a texture of the given width and height could be placed into a completely empty texture atlas
        /// </summary>
        /// <param name="width">The width of the texture.</param>
        /// <param name="height">The height of the texture.</param>
        /// <returns>True if the texture could fit an empty texture atlas, false if it could not</returns>
        private bool canFitEmptyTextureAtlas(int width, int height)
        {
            // exceeds bounds in one direction
            if (width > maxFittableWidth || height > maxFittableHeight)
                return false;

            // exceeds bounds in both directions (in this one, we have to account for the white pixel)
            if (width + WHITE_PIXEL_SIZE > maxFittableWidth && height + WHITE_PIXEL_SIZE > maxFittableHeight)
                return false;

            return true;
        }

        /// <summary>
        /// Locates a position in the current texture atlas for a new texture of the given size, or
        /// creates a new texture atlas if there is not enough space in the current one.
        /// </summary>
        /// <param name="width">The width of the requested texture.</param>
        /// <param name="height">The height of the requested texture.</param>
        /// <returns>The position within the texture atlas to place the new texture.</returns>
        private Vector2I findPosition(int width, int height)
        {
            if (atlasTexture == null)
            {
                Logger.Log($"TextureAtlas initialised ({atlasWidth}x{atlasHeight})", LoggingTarget.Performance);
                Reset();
            }

            int requiredWidth = width + PADDING;
            int requiredHeight = height + PADDING;

            while (true)
            {
                Span<Shelf> shelfSpan = CollectionsMarshal.AsSpan(shelves);
                int bestShelfIndex = -1;
                int bestHeightWaste = int.MaxValue;
                int lastShelfIndex = shelfSpan.Length - 1;

                // Best-height-fit shelf packing: prefer tightest existing shelf that fits both width and height.
                for (int i = 0; i < shelfSpan.Length; i++)
                {
                    ref Shelf shelf = ref shelfSpan[i];

                    if (shelf.UsedX + requiredWidth > atlasWidth)
                        continue;

                    if (requiredHeight <= shelf.Height)
                    {
                        int waste = shelf.Height - requiredHeight;
                        if (waste < bestHeightWaste)
                        {
                            bestHeightWaste = waste;
                            bestShelfIndex = i;
                            if (waste == 0)
                                break;
                        }
                    }
                    else if (i == lastShelfIndex && shelf.Y + requiredHeight <= atlasHeight && bestShelfIndex == -1)
                    {
                        // Bottom-most open shelf can grow vertically if no closed shelf fits.
                        bestShelfIndex = i;
                    }
                }

                if (bestShelfIndex >= 0)
                {
                    ref Shelf chosen = ref shelfSpan[bestShelfIndex];
                    var pos = new Vector2I(chosen.UsedX, chosen.Y);
                    chosen.UsedX += requiredWidth;

                    if (requiredHeight > chosen.Height)
                    {
                        chosen.Height = requiredHeight;
                        nextShelfY = Math.Max(nextShelfY, chosen.Y + chosen.Height);
                    }

                    return pos;
                }

                // Open a new shelf below existing shelves if vertical space remains.
                if (nextShelfY + requiredHeight <= atlasHeight)
                {
                    int shelfY = nextShelfY;
                    shelves.Add(new Shelf
                    {
                        Y = shelfY,
                        Height = requiredHeight,
                        UsedX = PADDING + requiredWidth,
                    });
                    nextShelfY = shelfY + requiredHeight;
                    return new Vector2I(PADDING, shelfY);
                }

                Logger.Log($"TextureAtlas size exceeded {++exceedCount} time(s); generating new texture ({atlasWidth}x{atlasHeight})", LoggingTarget.Performance);
                Reset();
            }
        }
    }
}

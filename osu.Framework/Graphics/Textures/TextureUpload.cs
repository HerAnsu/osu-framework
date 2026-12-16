// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using JetBrains.Annotations;
using osu.Framework.Extensions.ImageExtensions;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using StbiSharp;

namespace osu.Framework.Graphics.Textures
{
    /// <summary>
    /// Low level class for queueing texture uploads to the GPU.
    /// Should be manually disposed if not queued for upload via <see cref="Texture.SetData(ITextureUpload)"/>.
    /// </summary>
    public class TextureUpload : ITextureUpload
    {
        /// <summary>
        /// The target mipmap level to upload into.
        /// </summary>
        public int Level { get; set; }

        /// <summary>
        /// The target bounds for this upload. If not specified, will assume to be (0, 0, width, height).
        /// </summary>
        public RectangleI Bounds { get; set; }

        public ReadOnlySpan<Rgba32> Data => stbiImage != null ? MemoryMarshal.Cast<byte, Rgba32>(stbiImage.Data) : pixelMemory.Span;

        public int Width => stbiImage?.Width ?? image?.Width ?? 0;

        public int Height => stbiImage?.Height ?? image?.Height ?? 0;

        /// <summary>
        /// The backing texture. A handle is kept to avoid early GC.
        /// </summary>
        private readonly Image<Rgba32> image;

        private readonly StbiImage stbiImage;

        private ReadOnlyPixelMemory<Rgba32> pixelMemory;

        /// <summary>
        /// Create an upload from a <see cref="TextureUpload"/>. This is the preferred method.
        /// </summary>
        /// <param name="image">The texture to upload.</param>
        public TextureUpload(Image<Rgba32> image)
        {
            this.image = image;
            pixelMemory = image.CreateReadOnlyPixelMemory();
        }

        private TextureUpload(StbiImage stbiImage)
        {
            this.stbiImage = stbiImage;
        }

        /// <summary>
        /// Create an upload from an arbitrary image stream.
        /// Note that this bypasses per-platform image loading optimisations.
        /// Use <see cref="TextureLoaderStore"/> as provided from GameHost where possible.
        /// </summary>
        /// <param name="stream">The image content.</param>
        public TextureUpload(Stream stream)
        {
            if (tryLoadStbiImage(stream, out StbiImage decoded))
            {
                stbiImage = decoded;
                return;
            }

            image = Image.Load<Rgba32>(DECODER_OPTIONS, stream);
            pixelMemory = image.CreateReadOnlyPixelMemory();
        }

        internal static TextureUpload CreateFromStream(Stream stream) => new TextureUpload(stream);

        private static bool stbiNotFound;

        internal static readonly DecoderOptions DECODER_OPTIONS = new DecoderOptions
        {
            Configuration = new SixLabors.ImageSharp.Configuration(
                new PngConfigurationModule(),
                new JpegConfigurationModule(),
                new GifConfigurationModule(),
                new BmpConfigurationModule(),
                new WebpConfigurationModule()
            )
        };

        internal static Image<TPixel> LoadFromStream<TPixel>(Stream stream) where TPixel : unmanaged, IPixel<TPixel>
        {
            if (loadUsingStbi(stream, out Image<TPixel> loadPixelData))
                return loadPixelData;

            return Image.Load<TPixel>(DECODER_OPTIONS, stream);
        }

        private static bool tryLoadStbiImage(Stream stream, [CanBeNull] out StbiImage stbiImage)
        {
            stbiImage = null;
            if (stbiNotFound)
                return false;

            long initialPos = stream.Position;

            try
            {
                if (stream is MemoryStream memoryStream && memoryStream.TryGetBuffer(out ArraySegment<byte> segment))
                {
                    int offset = (int)initialPos;
                    ReadOnlySpan<byte> span = segment.AsSpan(offset);
                    memoryStream.Position = memoryStream.Length;

                    stbiImage = Stbi.LoadFromMemory(span, 4);
                    return true;
                }

                int remaining = (int)(stream.Length - initialPos);
                byte[] rented = ArrayPool<byte>.Shared.Rent(remaining);

                try
                {
                    Span<byte> bufferSpan = rented.AsSpan(0, remaining);
                    stream.ReadExactly(bufferSpan);

                    stbiImage = Stbi.LoadFromMemory(bufferSpan, 4);
                    return true;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            }
            catch (Exception e)
            {
                if (e is DllNotFoundException)
                    stbiNotFound = true;

                Logger.Log($"Texture could not be loaded via STB; falling back to ImageSharp: {e.Message}");
                stream.Position = initialPos;
            }

            return false;
        }

        private static bool loadUsingStbi<TPixel>(Stream stream, [CanBeNull] out Image<TPixel> image) where TPixel : unmanaged, IPixel<TPixel>
        {
            if (tryLoadStbiImage(stream, out StbiImage decoded))
            {
                using (decoded)
                {
                    image = Image.LoadPixelData(MemoryMarshal.Cast<byte, TPixel>(decoded.Data), decoded.Width, decoded.Height);
                    return true;
                }
            }

            image = null;
            return false;
        }

        /// <summary>
        /// Create an empty upload. Used by <see cref="IFrameBuffer"/> for initialisation.
        /// </summary>
        internal TextureUpload()
        {
        }

        #region IDisposable Support

        private bool disposed;

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool isDisposing)
        {
            if (disposed)
                return;

            stbiImage?.Dispose();
            image?.Dispose();
            pixelMemory.Dispose();

            disposed = true;
        }

        #endregion
    }
}

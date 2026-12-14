// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Drawing;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Dummy;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Textures;
using osu.Framework.Platform;
using osuTK;
using osuTK.Graphics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using RectangleF = osu.Framework.Graphics.Primitives.RectangleF;

namespace osu.Framework.Tests.Graphics
{
    public partial class RendererTest
    {
        [Test]
        public void TestWhitePixelReuseUpdatesTextureWrapping()
        {
            DummyRenderer renderer = new DummyRenderer();

            renderer.BindTexture(renderer.WhitePixel, 0, WrapMode.None, WrapMode.None);
            Assert.That(renderer.CurrentWrapModeS, Is.EqualTo(WrapMode.None));
            Assert.That(renderer.CurrentWrapModeS, Is.EqualTo(WrapMode.None));

            renderer.BindTexture(renderer.WhitePixel, 0, WrapMode.ClampToEdge, WrapMode.ClampToEdge);
            Assert.That(renderer.CurrentWrapModeS, Is.EqualTo(WrapMode.ClampToEdge));
            Assert.That(renderer.CurrentWrapModeS, Is.EqualTo(WrapMode.ClampToEdge));

            renderer.BindTexture(renderer.WhitePixel, 0, WrapMode.None, WrapMode.None);
            Assert.That(renderer.CurrentWrapModeS, Is.EqualTo(WrapMode.None));
            Assert.That(renderer.CurrentWrapModeS, Is.EqualTo(WrapMode.None));
        }

        [Test]
        public void TestTextureAtlasReuseUpdatesTextureWrapping()
        {
            DummyRenderer renderer = new DummyRenderer();

            TextureAtlas atlas = new TextureAtlas(renderer, 1024, 1024);

            Texture textureWrapNone = atlas.Add(100, 100, WrapMode.None, WrapMode.None)!;
            Texture textureWrapClamp = atlas.Add(100, 100, WrapMode.ClampToEdge, WrapMode.ClampToEdge)!;

            renderer.BindTexture(textureWrapNone, 0, null, null);
            Assert.That(renderer.CurrentWrapModeS, Is.EqualTo(WrapMode.None));
            Assert.That(renderer.CurrentWrapModeT, Is.EqualTo(WrapMode.None));

            renderer.BindTexture(textureWrapClamp, 0, null, null);
            Assert.That(renderer.CurrentWrapModeS, Is.EqualTo(WrapMode.ClampToEdge));
            Assert.That(renderer.CurrentWrapModeT, Is.EqualTo(WrapMode.ClampToEdge));

            renderer.BindTexture(textureWrapNone, 0, null, null);
            Assert.That(renderer.CurrentWrapModeS, Is.EqualTo(WrapMode.None));
            Assert.That(renderer.CurrentWrapModeT, Is.EqualTo(WrapMode.None));
        }

        [Test]
        public void TestEnqueueTextureUploadDeduplicatesWithinFrame()
        {
            var renderer = new TrackingRenderer();
            ((IRenderer)renderer).Initialise(new TestGraphicsSurface());

            var texture = new CountingNativeTexture(renderer);

            renderer.EnqueueTextureUpload(texture);
            renderer.EnqueueTextureUpload(texture);
            renderer.EnqueueTextureUpload(texture);

            renderer.BeginFrame(new Vector2(800, 600));
            renderer.FinishFrame();
            Assert.That(texture.UploadCount, Is.EqualTo(1));

            // After dequeue/upload in BeginFrame, the texture can be enqueued again in the next frame.
            renderer.EnqueueTextureUpload(texture);
            renderer.BeginFrame(new Vector2(800, 600));
            renderer.FinishFrame();
            Assert.That(texture.UploadCount, Is.EqualTo(2));
        }

        [Test]
        public void TestBindUniformBufferDeduplicatesGlobalAndNamedBlocks()
        {
            var renderer = new TrackingRenderer();
            ((IRenderer)renderer).Initialise(new TestGraphicsSurface());
            renderer.BeginFrame(new Vector2(800, 600));

            IUniformBuffer<GlobalUniformData> globalA = ((IRenderer)renderer).CreateUniformBuffer<GlobalUniformData>();
            IUniformBuffer<GlobalUniformData> globalB = ((IRenderer)renderer).CreateUniformBuffer<GlobalUniformData>();
            IUniformBuffer<GlobalUniformData> customA = ((IRenderer)renderer).CreateUniformBuffer<GlobalUniformData>();

            // Bind using distinct string instances with equal content to verify g_GlobalUniforms fast path.
            renderer.BindUniformBuffer("g_GlobalUniforms", globalA);
            renderer.BindUniformBuffer(new string("g_GlobalUniforms".ToCharArray()), globalA);
            Assert.That(renderer.UniformBufferBinds.Count, Is.EqualTo(1));

            renderer.BindUniformBuffer("g_GlobalUniforms", globalB);
            Assert.That(renderer.UniformBufferBinds.Count, Is.EqualTo(2));

            renderer.BindUniformBuffer("g_CustomBlock", customA);
            renderer.BindUniformBuffer("g_CustomBlock", customA);
            Assert.That(renderer.UniformBufferBinds.Count, Is.EqualTo(3));

            renderer.FinishFrame();
            renderer.BeginFrame(new Vector2(800, 600));
            renderer.BindUniformBuffer("g_GlobalUniforms", globalB);
            Assert.That(renderer.UniformBufferBinds.Count, Is.EqualTo(4));
            renderer.FinishFrame();
        }

        [Test]
        public void TestCompositeDrawableDrawNodeMaskingAndValidation()
        {
            var container = new UnmaskedValidationContainer();
            DrawNode node = container.CreateDrawNodeForTest();
            Assert.DoesNotThrow(node.ApplyState);

            container.SetBorderThicknessForTest(2f);
            Assert.Throws<InvalidOperationException>(node.ApplyState);

            container.SetBorderThicknessForTest(0f);
            container.EdgeEffect = new EdgeEffectParameters { Type = EdgeEffectType.Shadow, Radius = 4 };
            Assert.Throws<InvalidOperationException>(node.ApplyState);

            container.Masking = true;
            Assert.DoesNotThrow(node.ApplyState);
        }

        [Test]
        public void TestPushAndPopScreenSpaceTranslationShiftsProjectionAndMaskingScissor()
        {
            var renderer = new TrackingRenderer();
            ((IRenderer)renderer).Initialise(new TestGraphicsSurface());

            renderer.BeginFrame(new Vector2(800, 600));

            Matrix4 baseProjection = renderer.ProjectionMatrix;
            var offset = new Vector2(12.5f, -7.25f);

            renderer.PushScreenSpaceTranslation(offset);

            Assert.That(renderer.ScreenSpaceTranslation, Is.EqualTo(offset));

            // Shifting projection by +offset must map vertex P to the same clip-space point as (P + offset) under baseProjection.
            var bakedPoint = new Vector4(100f, 200f, 0f, 1f);
            var shiftedPoint = new Vector4(100f + offset.X, 200f + offset.Y, 0f, 1f);
            Vector4 actualClip = bakedPoint * renderer.ProjectionMatrix;
            Vector4 expectedClip = shiftedPoint * baseProjection;
            Assert.That(actualClip.X, Is.EqualTo(expectedClip.X).Within(1e-6f));
            Assert.That(actualClip.Y, Is.EqualTo(expectedClip.Y).Within(1e-6f));
            Assert.That(actualClip.Z, Is.EqualTo(expectedClip.Z).Within(1e-6f));
            Assert.That(actualClip.W, Is.EqualTo(expectedClip.W).Within(1e-6f));

            // Pushing MaskingInfo must shift the scissor rect by the exact fractional screen-space translation.
            renderer.PushMaskingInfo(new MaskingInfo
            {
                ScreenSpaceAABB = new RectangleI(100, 200, 30, 30),
                MaskingRect = new RectangleF(0, 0, 30, 30),
                ToMaskingSpace = Matrix3.Identity,
                BlendRange = 1,
                AlphaExponent = 1,
            });

            // Floor(112.5)=112, Ceiling(142.5)-112=31; Floor(192.75)=192, Ceiling(222.75)-192=31
            Assert.That(renderer.Scissor, Is.EqualTo(new RectangleI(112, 192, 31, 31)));

            renderer.PopMaskingInfo();
            renderer.PopScreenSpaceTranslation();

            Assert.That(renderer.ScreenSpaceTranslation, Is.EqualTo(Vector2.Zero));
            Assert.That(renderer.ProjectionMatrix, Is.EqualTo(baseProjection));

            renderer.FinishFrame();
        }

        private class TestGraphicsSurface : IGraphicsSurface
        {
            public IntPtr WindowHandle => IntPtr.Zero;
            public GraphicsSurfaceType Type => GraphicsSurfaceType.Direct3D11;
            public void Initialise() { }
            public System.Drawing.Size GetDrawableSize() => new System.Drawing.Size(800, 600);
        }

        private class CountingNativeTexture : INativeTexture
        {
            public int UploadCount { get; private set; }
            public IRenderer Renderer { get; }
            public TextureFilteringMode FilteringMode => TextureFilteringMode.Linear;
            public TexturePixelFormat PixelFormat => TexturePixelFormat.R8G8B8A8Float;
            public string Identifier => nameof(CountingNativeTexture);
            public int MaxSize => 4096;
            public int Width { get; set; } = 16;
            public int Height { get; set; } = 16;
            public int? MipLevel { get; set; }
            public bool Available => true;
            public ulong TotalBindCount { get; set; }
            public bool BypassTextureUploadQueueing { get; set; }
            public bool UploadComplete => true;

            public CountingNativeTexture(IRenderer renderer)
            {
                Renderer = renderer;
            }

            public void FlushUploads() { }
            public void SetData(ITextureUpload upload) { }
            public bool Upload()
            {
                UploadCount++;
                return true;
            }
            public int GetByteSize() => 0;
            public void Dispose() { }
        }

        private class TrackingRenderer : Renderer
        {
            public readonly List<(string BlockName, IUniformBuffer Buffer)> UniformBufferBinds = new List<(string, IUniformBuffer)>();

            protected internal override bool VerticalSync { get; set; } = true;
            protected internal override bool AllowTearing { get; set; }
            public override bool IsDepthRangeZeroToOne => true;
            public override bool IsUvOriginTopLeft => true;
            public override bool IsClipSpaceYInverted => true;

            protected override void Initialise(IGraphicsSurface graphicsSurface) { }
            protected internal override void SwapBuffers() { }
            protected internal override void WaitUntilIdle() { }
            protected internal override void WaitUntilNextFrameReady() { }
            protected internal override void MakeCurrent() { }
            protected internal override void ClearCurrent() { }
            protected override void ClearImplementation(ClearInfo clearInfo) { }
            protected override void SetBlendImplementation(BlendingParameters blendingParameters) { }
            protected override void SetBlendMaskImplementation(BlendingMask blendingMask) { }
            protected override void SetViewportImplementation(RectangleI viewport) { }
            protected override void SetScissorImplementation(RectangleI scissor) { }
            protected override void SetScissorStateImplementation(bool enabled) { }
            protected override void SetDepthInfoImplementation(DepthInfo depthInfo) { }
            protected override void SetStencilInfoImplementation(StencilInfo stencilInfo) { }
            protected override bool SetTextureImplementation(INativeTexture? texture, int unit) => true;
            protected override void SetFrameBufferImplementation(IFrameBuffer? frameBuffer) { }
            protected override void DeleteFrameBufferImplementation(IFrameBuffer frameBuffer) { }
            public override void DrawVerticesImplementation(PrimitiveTopology topology, int vertexStart, int verticesCount) { }
            protected override void SetShaderImplementation(IShader shader) { }
            protected override void SetUniformImplementation<T>(IUniformWithValue<T> uniform) { }

            protected override void SetUniformBufferImplementation(string blockName, IUniformBuffer buffer)
                => UniformBufferBinds.Add((blockName, buffer));

            protected internal override Image<Rgba32> TakeScreenshot() => new Image<Rgba32>(1, 1);
            protected override IShaderPart CreateShaderPart(IShaderStore store, string name, byte[]? rawData, ShaderPartType partType) => throw new NotImplementedException();
            protected override IShader CreateShader(string name, IShaderPart[] parts, ShaderCompilationStore compilationStore) => throw new NotImplementedException();
            public override IFrameBuffer CreateFrameBuffer(TexturePixelFormat textureFormat = TexturePixelFormat.R8G8B8A8Float, RenderBufferFormat[]? renderBufferFormats = null, TextureFilteringMode filteringMode = TextureFilteringMode.Linear) => new DummyFrameBuffer(this);
            protected override IVertexBatch<TVertex> CreateLinearBatch<TVertex>(int size, int maxBuffers, PrimitiveTopology topology) => new DummyVertexBatch<TVertex>();
            protected override IVertexBatch<TVertex> CreateQuadBatch<TVertex>(int size, int maxBuffers) => new DummyVertexBatch<TVertex>();
            protected override IUniformBuffer<TData> CreateUniformBuffer<TData>() => new DummyUniformBuffer<TData>();
            protected override IShaderStorageBufferObject<TData> CreateShaderStorageBufferObject<TData>(int uboSize, int ssboSize) => new DummyShaderStorageBufferObject<TData>(ssboSize);
            protected override INativeTexture CreateNativeTexture(int width, int height, bool manualMipmaps = false, TextureFilteringMode filteringMode = TextureFilteringMode.Linear, Color4? initialisationColour = null) => new DummyNativeTexture(this, width, height);
            protected override INativeTexture CreateNativeVideoTexture(int width, int height) => new DummyNativeTexture(this, width, height);
        }

        private partial class UnmaskedValidationContainer : Container
        {
            public DrawNode CreateDrawNodeForTest() => CreateDrawNode();
            public void SetBorderThicknessForTest(float thickness) => BorderThickness = thickness;
        }
    }
}

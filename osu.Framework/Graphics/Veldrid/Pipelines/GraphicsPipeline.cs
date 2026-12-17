// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Numerics;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Veldrid.Buffers;
using osu.Framework.Graphics.Veldrid.Shaders;
using osu.Framework.Graphics.Veldrid.Textures;
using osu.Framework.Statistics;
using Veldrid;

namespace osu.Framework.Graphics.Veldrid.Pipelines
{
    /// <summary>
    /// A pipeline that facilitates drawing.
    /// </summary>
    internal class GraphicsPipeline : BasicPipeline
    {
        private const int max_texture_units = 16;
        private const int initial_resource_set_capacity = 8;

        private static readonly GlobalStatistic<int> stat_graphics_pipeline_created = GlobalStatistics.Get<int>(nameof(VeldridRenderer), "Total pipelines created");

        private readonly Dictionary<PipelineKey, Pipeline> pipelineCache = new Dictionary<PipelineKey, Pipeline>();
        private readonly VeldridTextureResources?[] attachedTextures = new VeldridTextureResources?[max_texture_units];
        private IVeldridUniformBuffer?[] attachedUniformBuffers = new IVeldridUniformBuffer?[16];
        private readonly List<int> attachedUniformBlockIds = new List<int>(8);

        private ResourceSet?[] boundResourceSets = new ResourceSet?[initial_resource_set_capacity];
        private uint[] boundResourceOffsets = new uint[initial_resource_set_capacity];
        private bool[] boundResourceHasOffsets = new bool[initial_resource_set_capacity];

        private uint attachedTextureMask;
        private bool attachedTexturesDirty = true;
        private uint lastSamplerInvalidationGeneration;
        private bool attachedUniformsDirty = true;

        private BlendingParameters? lastBlendingParameters;
        private BlendingMask? lastBlendingMask;
        private DepthInfo? lastDepthInfo;
        private StencilInfo? lastStencilInfo;

        private GraphicsPipelineDescription pipelineDesc = new GraphicsPipelineDescription
        {
            RasterizerState = RasterizerStateDescription.CULL_NONE,
            BlendState = BlendStateDescription.SINGLE_OVERRIDE_BLEND,
            ShaderSet = { VertexLayouts = new VertexLayoutDescription[1] }
        };

        private IVeldridFrameBuffer? currentFrameBuffer;
        private VeldridShader? currentShader;
        private VeldridIndexBuffer? currentIndexBuffer;
        private DeviceBuffer? currentVertexBuffer;
        private VertexLayoutDescription currentVertexLayout;
        private RectangleI? currentViewport;
        private RectangleI? currentScissor;
        private uint currentOutputKey;
        private Pipeline? lastBoundPipeline;
        private bool pipelineDescDirty = true;

        public GraphicsPipeline(VeldridDevice device)
            : base(device)
        {
            pipelineDesc.Outputs = Device.SwapchainFramebuffer.OutputDescription;
            currentOutputKey = packOutputDescription(in pipelineDesc.Outputs);
        }

        public override void Begin()
        {
            base.Begin();

            Array.Clear(attachedTextures);
            attachedTextureMask = 0;

            for (int i = 0; i < attachedUniformBlockIds.Count; i++)
                attachedUniformBuffers[attachedUniformBlockIds[i]] = null;

            attachedUniformBlockIds.Clear();
            Array.Clear(boundResourceSets);
            Array.Clear(boundResourceOffsets);
            Array.Clear(boundResourceHasOffsets);
            lastBlendingParameters = null;
            lastBlendingMask = null;
            lastDepthInfo = null;
            lastStencilInfo = null;
            currentFrameBuffer = null;
            currentShader = null;
            currentIndexBuffer = null;
            currentVertexBuffer = null;
            currentViewport = null;
            currentScissor = null;
            lastBoundPipeline = null;
            pipelineDescDirty = true;
            attachedTexturesDirty = true;
            attachedUniformsDirty = true;
        }

        /// <summary>
        /// Clears the currently bound frame buffer.
        /// </summary>
        /// <param name="clearInfo">The clearing parameters.</param>
        public void Clear(ClearInfo clearInfo)
        {
            Commands.ClearColorTarget(0, clearInfo.Colour.ToRgbaFloat());

            var framebuffer = currentFrameBuffer?.Framebuffer ?? Device.SwapchainFramebuffer;
            if (framebuffer.DepthTarget != null)
                Commands.ClearDepthStencil((float)clearInfo.Depth, (byte)clearInfo.Stencil);
        }

        /// <summary>
        /// Sets the active scissor state.
        /// </summary>
        /// <param name="enabled">Whether the scissor test is enabled.</param>
        public void SetScissorState(bool enabled)
        {
            if (pipelineDesc.RasterizerState.ScissorTestEnabled == enabled)
                return;

            pipelineDesc.RasterizerState.ScissorTestEnabled = enabled;
            pipelineDescDirty = true;
        }

        /// <summary>
        /// Sets the active shader.
        /// </summary>
        /// <param name="shader">The shader.</param>
        public void SetShader(VeldridShader shader)
        {
            if (currentShader == shader)
                return;

            shader.EnsureShaderInitialised();

            currentShader = shader;
            pipelineDesc.ShaderSet.Shaders = shader.Shaders;
            pipelineDesc.ResourceLayouts = shader.ResourceLayouts;
            pipelineDescDirty = true;
            attachedTexturesDirty = true;
            attachedUniformsDirty = true;
        }

        /// <summary>
        /// Sets the active blending state.
        /// </summary>
        /// <param name="blendingParameters">The blending parameters.</param>
        public void SetBlend(BlendingParameters blendingParameters)
        {
            if (lastBlendingParameters is { } last && last.Equals(blendingParameters))
                return;

            lastBlendingParameters = blendingParameters;

            ref var attachment = ref pipelineDesc.BlendState.AttachmentStates[0];
            bool blendEnabled = !blendingParameters.IsDisabled;
            var srcColor = blendingParameters.Source.ToBlendFactor();
            var srcAlpha = blendingParameters.SourceAlpha.ToBlendFactor();
            var dstColor = blendingParameters.Destination.ToBlendFactor();
            var dstAlpha = blendingParameters.DestinationAlpha.ToBlendFactor();
            var colorFunc = blendingParameters.RGBEquation.ToBlendFunction();
            var alphaFunc = blendingParameters.AlphaEquation.ToBlendFunction();

            if (attachment.BlendEnabled == blendEnabled
                && attachment.SourceColorFactor == srcColor
                && attachment.SourceAlphaFactor == srcAlpha
                && attachment.DestinationColorFactor == dstColor
                && attachment.DestinationAlphaFactor == dstAlpha
                && attachment.ColorFunction == colorFunc
                && attachment.AlphaFunction == alphaFunc)
            {
                return;
            }

            attachment.BlendEnabled = blendEnabled;
            attachment.SourceColorFactor = srcColor;
            attachment.SourceAlphaFactor = srcAlpha;
            attachment.DestinationColorFactor = dstColor;
            attachment.DestinationAlphaFactor = dstAlpha;
            attachment.ColorFunction = colorFunc;
            attachment.AlphaFunction = alphaFunc;
            pipelineDescDirty = true;
        }

        /// <summary>
        /// Sets a mask deciding which colour components are affected during blending.
        /// </summary>
        /// <param name="blendingMask">The blending mask.</param>
        public void SetBlendMask(BlendingMask blendingMask)
        {
            if (lastBlendingMask is { } last && last == blendingMask)
                return;

            lastBlendingMask = blendingMask;

            ColorWriteMask mask = blendingMask.ToColorWriteMask();

            if (pipelineDesc.BlendState.AttachmentStates[0].ColorWriteMask == mask)
                return;

            pipelineDesc.BlendState.AttachmentStates[0].ColorWriteMask = mask;
            pipelineDescDirty = true;
        }

        /// <summary>
        /// Sets the active viewport rectangle.
        /// </summary>
        /// <param name="viewport">The viewport rectangle.</param>
        public void SetViewport(RectangleI viewport)
        {
            if (currentViewport == viewport)
                return;

            currentViewport = viewport;
            Commands.SetViewport(0, new Viewport(viewport.Left, viewport.Top, viewport.Width, viewport.Height, 0, 1));
        }

        /// <summary>
        /// Sets the active scissor rectangle.
        /// </summary>
        /// <param name="scissor">The scissor rectangle.</param>
        public void SetScissor(RectangleI scissor)
        {
            if (currentScissor == scissor)
                return;

            currentScissor = scissor;
            Commands.SetScissorRect(0, (uint)scissor.X, (uint)scissor.Y, (uint)scissor.Width, (uint)scissor.Height);
        }

        /// <summary>
        /// Sets the active depth parameters.
        /// </summary>
        /// <param name="depthInfo">The depth parameters.</param>
        public void SetDepthInfo(DepthInfo depthInfo)
        {
            if (lastDepthInfo is { } last && last.Equals(depthInfo))
                return;

            lastDepthInfo = depthInfo;

            var comparison = depthInfo.Function.ToComparisonKind();

            if (pipelineDesc.DepthStencilState.DepthTestEnabled == depthInfo.DepthTest
                && pipelineDesc.DepthStencilState.DepthWriteEnabled == depthInfo.WriteDepth
                && pipelineDesc.DepthStencilState.DepthComparison == comparison)
            {
                return;
            }

            pipelineDesc.DepthStencilState.DepthTestEnabled = depthInfo.DepthTest;
            pipelineDesc.DepthStencilState.DepthWriteEnabled = depthInfo.WriteDepth;
            pipelineDesc.DepthStencilState.DepthComparison = comparison;
            pipelineDescDirty = true;
        }

        /// <summary>
        /// Sets the active stencil parameters.
        /// </summary>
        /// <param name="stencilInfo">The stencil parameters.</param>
        public void SetStencilInfo(StencilInfo stencilInfo)
        {
            if (lastStencilInfo is { } last && last.Equals(stencilInfo))
                return;

            lastStencilInfo = stencilInfo;

            uint reference = (uint)stencilInfo.TestValue;
            byte mask = (byte)stencilInfo.Mask;
            var pass = stencilInfo.TestPassedOperation.ToStencilOperation();
            var fail = stencilInfo.StencilTestFailOperation.ToStencilOperation();
            var depthFail = stencilInfo.DepthTestFailOperation.ToStencilOperation();
            var comparison = stencilInfo.TestFunction.ToComparisonKind();

            ref var ds = ref pipelineDesc.DepthStencilState;

            if (ds.StencilTestEnabled == stencilInfo.StencilTest
                && ds.StencilReference == reference
                && ds.StencilReadMask == mask
                && ds.StencilWriteMask == mask
                && ds.StencilFront.Pass == pass
                && ds.StencilFront.Fail == fail
                && ds.StencilFront.DepthFail == depthFail
                && ds.StencilFront.Comparison == comparison)
            {
                return;
            }

            ds.StencilTestEnabled = stencilInfo.StencilTest;
            ds.StencilReference = reference;
            ds.StencilReadMask = ds.StencilWriteMask = mask;
            ds.StencilBack.Pass = ds.StencilFront.Pass = pass;
            ds.StencilBack.Fail = ds.StencilFront.Fail = fail;
            ds.StencilBack.DepthFail = ds.StencilFront.DepthFail = depthFail;
            ds.StencilBack.Comparison = ds.StencilFront.Comparison = comparison;
            pipelineDescDirty = true;
        }

        /// <summary>
        /// Sets the active framebuffer.
        /// </summary>
        /// <param name="frameBuffer">The framebuffer, or <c>null</c> to activate the back-buffer.</param>
        public void SetFrameBuffer(IVeldridFrameBuffer? frameBuffer)
        {
            currentFrameBuffer = frameBuffer;

            Framebuffer fb = frameBuffer?.Framebuffer ?? Device.SwapchainFramebuffer;

            Commands.SetFramebuffer(fb);
            currentViewport = null;
            currentScissor = null;
            lastBoundPipeline = null;
            Array.Clear(boundResourceSets);
            attachedTexturesDirty = true;
            attachedUniformsDirty = true;

            if (!pipelineDesc.Outputs.Equals(fb.OutputDescription))
            {
                pipelineDesc.Outputs = fb.OutputDescription;
                currentOutputKey = packOutputDescription(in pipelineDesc.Outputs);
                pipelineDescDirty = true;
            }
        }

        /// <summary>
        /// Sets the active vertex buffer.
        /// </summary>
        /// <param name="buffer">The vertex buffer.</param>
        /// <param name="layout">The layout of vertices in the buffer.</param>
        public void SetVertexBuffer(DeviceBuffer buffer, VertexLayoutDescription layout)
        {
            bool layoutChanged = !(ReferenceEquals(layout.Elements, currentVertexLayout.Elements)
                                   && layout.Stride == currentVertexLayout.Stride
                                   && layout.InstanceStepRate == currentVertexLayout.InstanceStepRate)
                                 && !layout.Equals(currentVertexLayout);

            if (buffer == currentVertexBuffer && !layoutChanged)
                return;

            Commands.SetVertexBuffer(0, buffer);

            if (layoutChanged)
            {
                pipelineDesc.ShaderSet.VertexLayouts[0] = layout;
                currentVertexLayout = layout;
                pipelineDescDirty = true;
            }

            FrameStatistics.Increment(StatisticsCounterType.VBufBinds);

            currentVertexBuffer = buffer;
        }

        /// <summary>
        /// Sets the active index buffer.
        /// </summary>
        /// <param name="indexBuffer">The index buffer.</param>
        public void SetIndexBuffer(VeldridIndexBuffer indexBuffer)
        {
            if (currentIndexBuffer == indexBuffer)
                return;

            currentIndexBuffer = indexBuffer;
            Commands.SetIndexBuffer(indexBuffer.Buffer, VeldridIndexBuffer.FORMAT);
        }

        /// <summary>
        /// Attaches a texture to the pipeline at the given texture unit.
        /// </summary>
        /// <param name="unit">The texture unit.</param>
        /// <param name="texture">The texture.</param>
        public void AttachTexture(int unit, IVeldridTexture texture)
        {
            var resources = texture.GetResourceList();

            for (int i = 0; i < resources.Count; i++)
            {
                int targetUnit = unit++;
                if ((uint)targetUnit < max_texture_units)
                {
                    var res = resources[i];

                    if (attachedTextures[targetUnit] != res)
                    {
                        attachedTextures[targetUnit] = res;
                        attachedTextureMask |= 1u << targetUnit;
                        attachedTexturesDirty = true;
                    }
                }
            }
        }

        internal void MarkUniformsDirty() => attachedUniformsDirty = true;

        /// <summary>
        /// Attaches a uniform buffer to the pipeline at the given uniform block.
        /// </summary>
        /// <param name="name">The uniform block name.</param>
        /// <param name="buffer">The uniform buffer.</param>
        public void AttachUniformBuffer(string name, IVeldridUniformBuffer buffer)
            => AttachUniformBuffer(VeldridShader.GetUniformBlockId(name), buffer);

        public void AttachUniformBuffer(int blockId, IVeldridUniformBuffer buffer)
        {
            if ((uint)blockId >= (uint)attachedUniformBuffers.Length)
                Array.Resize(ref attachedUniformBuffers, Math.Max(attachedUniformBuffers.Length * 2, blockId + 1));

            var existing = attachedUniformBuffers[blockId];
            if (existing == buffer)
                return;

            if (existing == null)
                attachedUniformBlockIds.Add(blockId);

            attachedUniformBuffers[blockId] = buffer;
            attachedUniformsDirty = true;
        }

        /// <summary>
        /// Draws vertices from the active vertex buffer.
        /// </summary>
        /// <param name="topology">The vertex topology.</param>
        /// <param name="vertexStart">The vertex at which to start drawing.</param>
        /// <param name="verticesCount">The number of vertices to draw.</param>
        /// <param name="vertexIndexOffset">The base vertex value at which to start reading from.</param>
        /// <remarks>
        /// The choice of value for <paramref name="vertexStart"/> and <paramref name="vertexIndexOffset"/> depends on the specific use-case:
        /// <list type="bullet">
        ///   <item><paramref name="vertexStart"/> offsets where in the index buffer to start reading from.</item>
        ///   <item><paramref name="vertexIndexOffset"/> offsets where in the vertex buffer to start reading from.</item>
        /// </list>
        /// </remarks>
        /// <exception cref="InvalidOperationException">If no shader or index buffer is active.</exception>
        public void DrawVertices(global::Veldrid.PrimitiveTopology topology, int vertexStart, int verticesCount, int vertexIndexOffset = 0)
        {
            if (currentShader == null)
                throw new InvalidOperationException("No shader bound.");

            if (currentIndexBuffer == null)
                throw new InvalidOperationException("No index buffer bound.");

            if (pipelineDesc.PrimitiveTopology != topology)
            {
                pipelineDesc.PrimitiveTopology = topology;
                pipelineDescDirty = true;
            }

            // Activate the pipeline first (ResourceLayouts are pre-populated by VeldridShader) so resource sets can be bound directly without a staging pass.
            if (pipelineDescDirty || lastBoundPipeline == null)
            {
                Pipeline pipeline = createPipeline();
                pipelineDescDirty = false;

                if (pipeline != lastBoundPipeline)
                {
                    Commands.SetPipeline(pipeline);
                    lastBoundPipeline = pipeline;
                    Array.Clear(boundResourceSets);
                    attachedTexturesDirty = true;
                    attachedUniformsDirty = true;
                }
            }

            uint samplerGen = System.Threading.Volatile.Read(ref VeldridTextureResources.SamplerInvalidationGeneration);

            // Bind only texture resource sets that changed since the previous draw call.
            if (attachedTexturesDirty || samplerGen != lastSamplerInvalidationGeneration)
            {
                lastSamplerInvalidationGeneration = samplerGen;
                attachedTexturesDirty = false;

                uint mask = attachedTextureMask;
                while (mask != 0)
                {
                    int unit = BitOperations.TrailingZeroCount(mask);
                    mask &= mask - 1;

                    VeldridTextureResources? texture = attachedTextures[unit];
                    if (texture == null)
                        continue;

                    var layout = currentShader.GetTextureLayout(unit);
                    if (layout == null)
                        continue;

                    bindResourceSet(layout.Set, texture.GetResourceSet(Factory, layout.Layout), 0, hasOffset: false);
                }
            }

            // Bind only uniform buffer resource sets that changed since the previous draw call.
            if (attachedUniformsDirty)
            {
                attachedUniformsDirty = false;

                for (int i = 0; i < attachedUniformBlockIds.Count; i++)
                {
                    int blockId = attachedUniformBlockIds[i];
                    IVeldridUniformBuffer? buffer = attachedUniformBuffers[blockId];
                    if (buffer == null)
                        continue;

                    var layout = currentShader.GetUniformBufferLayout(blockId);
                    if (layout == null)
                        continue;

                    bindResourceSet(layout.Set, buffer.GetResourceSet(layout.Layout), buffer.CurrentOffsetInBytes, hasOffset: true);
                }
            }

            int indexStart = currentIndexBuffer.TranslateToIndex(vertexStart);
            int indicesCount = currentIndexBuffer.TranslateToIndex(verticesCount);
            Commands.DrawIndexed((uint)indicesCount, 1, (uint)indexStart, vertexIndexOffset, 0);
        }

        private void bindResourceSet(int set, ResourceSet resourceSet, uint offset, bool hasOffset)
        {
            ensureBoundResourceCapacity(set);

            if (boundResourceSets[set] == resourceSet
                && boundResourceHasOffsets[set] == hasOffset
                && (!hasOffset || boundResourceOffsets[set] == offset))
            {
                return;
            }

            if (hasOffset)
            {
                Commands.SetGraphicsResourceSet((uint)set, resourceSet, 1, ref offset);
                boundResourceOffsets[set] = offset;
            }
            else
            {
                Commands.SetGraphicsResourceSet((uint)set, resourceSet);
                boundResourceOffsets[set] = 0;
            }

            boundResourceSets[set] = resourceSet;
            boundResourceHasOffsets[set] = hasOffset;
        }

        private void ensureBoundResourceCapacity(int set)
        {
            if (set < boundResourceSets.Length)
                return;

            int newSize = boundResourceSets.Length;
            while (newSize <= set)
                newSize *= 2;

            Array.Resize(ref boundResourceSets, newSize);
            Array.Resize(ref boundResourceOffsets, newSize);
            Array.Resize(ref boundResourceHasOffsets, newSize);
        }

        private Pipeline createPipeline()
        {
            var key = buildPipelineKey();

            if (!pipelineCache.TryGetValue(key, out var instance))
            {
                pipelineCache[key] = instance = Factory.CreateGraphicsPipeline(ref pipelineDesc);
                stat_graphics_pipeline_created.Value++;
            }

            return instance;
        }

        private PipelineKey buildPipelineKey()
        {
            ref readonly var blend = ref pipelineDesc.BlendState.AttachmentStates[0];
            ref readonly var ds = ref pipelineDesc.DepthStencilState;

            ulong stateLo = (blend.BlendEnabled ? 1UL : 0UL)
                            | ((ulong)blend.SourceColorFactor << 1)
                            | ((ulong)blend.DestinationColorFactor << 6)
                            | ((ulong)blend.ColorFunction << 11)
                            | ((ulong)blend.SourceAlphaFactor << 14)
                            | ((ulong)blend.DestinationAlphaFactor << 19)
                            | ((ulong)blend.AlphaFunction << 24)
                            | ((ulong)(blend.ColorWriteMask ?? ColorWriteMask.All) << 27)
                            | (pipelineDesc.RasterizerState.ScissorTestEnabled ? (1UL << 31) : 0UL)
                            | ((ulong)pipelineDesc.PrimitiveTopology << 32)
                            | ((ulong)(currentVertexLayout.Stride & 0xFFFFu) << 35)
                            | ((ulong)(currentVertexLayout.InstanceStepRate & 0x1FFFu) << 51);

            ulong stateHi = (ds.DepthTestEnabled ? 1UL : 0UL)
                            | (ds.DepthWriteEnabled ? (1UL << 1) : 0UL)
                            | ((ulong)ds.DepthComparison << 2)
                            | (ds.StencilTestEnabled ? (1UL << 6) : 0UL)
                            | ((ulong)ds.StencilReadMask << 7)
                            | ((ulong)ds.StencilFront.Pass << 15)
                            | ((ulong)ds.StencilFront.Fail << 18)
                            | ((ulong)ds.StencilFront.DepthFail << 21)
                            | ((ulong)ds.StencilFront.Comparison << 24)
                            | ((ulong)currentOutputKey << 32);

            return new PipelineKey(currentShader!, currentVertexLayout.Elements, stateLo, stateHi, ds.StencilReference);
        }

        private static uint packOutputDescription(in OutputDescription outputs)
        {
            uint depth = outputs.DepthAttachment.HasValue ? (uint)outputs.DepthAttachment.Value.Format + 1u : 0u;
            uint color = outputs.ColorAttachments != null && outputs.ColorAttachments.Length > 0
                ? (uint)outputs.ColorAttachments[0].Format + 1u
                : 0u;
            uint colorCount = (uint)(outputs.ColorAttachments?.Length ?? 0);
            uint samples = (uint)outputs.SampleCount;

            return depth | (color << 8) | (samples << 16) | (colorCount << 24);
        }

        private readonly struct PipelineKey : IEquatable<PipelineKey>
        {
            public readonly VeldridShader Shader;
            public readonly VertexElementDescription[]? VertexElements;
            public readonly ulong StateLo;
            public readonly ulong StateHi;
            public readonly uint StencilReference;

            public PipelineKey(VeldridShader shader, VertexElementDescription[]? vertexElements, ulong stateLo, ulong stateHi, uint stencilReference)
            {
                Shader = shader;
                VertexElements = vertexElements;
                StateLo = stateLo;
                StateHi = stateHi;
                StencilReference = stencilReference;
            }

            public bool Equals(PipelineKey other)
                => ReferenceEquals(Shader, other.Shader)
                   && ReferenceEquals(VertexElements, other.VertexElements)
                   && StateLo == other.StateLo
                   && StateHi == other.StateHi
                   && StencilReference == other.StencilReference;

            public override bool Equals(object? obj) => obj is PipelineKey other && Equals(other);

            public override int GetHashCode()
                => HashCode.Combine(Shader, VertexElements, StateLo, StateHi, StencilReference);
        }
    }
}

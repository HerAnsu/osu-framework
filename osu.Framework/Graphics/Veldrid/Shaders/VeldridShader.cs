// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Threading;
using Veldrid;
using Veldrid.SPIRV;
using static osu.Framework.Threading.ScheduledDelegate;

namespace osu.Framework.Graphics.Veldrid.Shaders
{
    internal class VeldridShader : IShader
    {
        private readonly string name;
        private readonly VeldridShaderPart[] parts;
        private readonly ShaderCompilationStore compilationStore;
        private readonly IVeldridRenderer renderer;

        public Shader[]? Shaders;

        private readonly ScheduledDelegate shaderInitialiseDelegate;

        public bool IsLoaded => Shaders != null;

        public bool IsBound { get; private set; }

        private ShaderDescription vertexShaderDescription;
        private ShaderDescription fragmentShaderDescription;

        private const string global_uniforms_name = "g_GlobalUniforms";
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> uniform_block_ids = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        private static int next_uniform_block_id;

        public int LayoutCount => uniformLayouts.Count + textureLayouts.Count;

        public ResourceLayout[]? ResourceLayouts { get; private set; }

        private readonly Dictionary<string, VeldridUniformLayout> uniformLayouts = new Dictionary<string, VeldridUniformLayout>();
        private readonly List<VeldridUniformLayout> textureLayouts = new List<VeldridUniformLayout>();
        private (string Name, VeldridUniformLayout Layout)[] uniformLayoutList = Array.Empty<(string, VeldridUniformLayout)>();
        private VeldridUniformLayout?[] uniformLayoutsById = Array.Empty<VeldridUniformLayout?>();
        private VeldridUniformLayout? globalUniformsLayout;

        public VeldridShader(IVeldridRenderer renderer, string name, VeldridShaderPart[] parts, ShaderCompilationStore compilationStore)
        {
            this.name = name;
            this.parts = parts;
            this.compilationStore = compilationStore;
            this.renderer = renderer;

            // This part of the compilation is quite CPU expensive.
            // Running it in the constructor will ensure that BDL usages can correctly offload this as an async operation.
            compile();

            // Final GPU level load/compilation needs to be run on the draw thread.
            renderer.ScheduleExpensiveOperation(shaderInitialiseDelegate = new ScheduledDelegate(loadToGpu));
        }

        internal void EnsureShaderInitialised()
        {
            ObjectDisposedException.ThrowIf(isDisposed, this);

            if (shaderInitialiseDelegate.State == RunState.Waiting)
                shaderInitialiseDelegate.RunTask();
        }

        public void Bind()
        {
            if (IsBound)
                return;

            EnsureShaderInitialised();

            renderer.BindShader(this);

            IsBound = true;
        }

        public void Unbind()
        {
            if (!IsBound)
                return;

            renderer.UnbindShader(this);
            IsBound = false;
        }

        public void BindUniformBlock(string blockName, IUniformBuffer buffer)
        {
            ObjectDisposedException.ThrowIf(isDisposed, this);

            EnsureShaderInitialised();

            renderer.BindUniformBuffer(blockName, buffer);
        }

        public static int GetUniformBlockId(string name)
        {
            if (ReferenceEquals(name, global_uniforms_name))
                return 0;

            if (uniform_block_ids.TryGetValue(name, out int id))
                return id;

            if (name == global_uniforms_name)
            {
                uniform_block_ids.TryAdd(name, 0);
                return 0;
            }

            return uniform_block_ids.GetOrAdd(name, static _ => System.Threading.Interlocked.Increment(ref next_uniform_block_id));
        }

        public VeldridUniformLayout? GetTextureLayout(int textureUnit) => (uint)textureUnit >= (uint)textureLayouts.Count ? null : textureLayouts[textureUnit];

        public VeldridUniformLayout? GetUniformBufferLayout(int blockId)
        {
            var byId = uniformLayoutsById;
            return (uint)blockId < (uint)byId.Length ? byId[blockId] : null;
        }

        public VeldridUniformLayout? GetUniformBufferLayout(string name)
        {
            if (ReferenceEquals(name, global_uniforms_name))
                return globalUniformsLayout;

            var list = uniformLayoutList;

            for (int i = 0; i < list.Length; i++)
            {
                if (ReferenceEquals(list[i].Name, name) || list[i].Name == name)
                    return list[i].Layout;
            }

            return null;
        }

        private void compile()
        {
            Debug.Assert(parts.Length == 2);

            VeldridShaderPart vertex = parts.Single(p => p.Type == ShaderPartType.Vertex);
            VeldridShaderPart fragment = parts.Single(p => p.Type == ShaderPartType.Fragment);

            // some attributes from the vertex output may not be used by the fragment shader, but that could break some renderers (e.g. D3D11).
            // therefore include any unused vertex output to a fragment shader as fragment input & output.
            fragment = fragment.WithPassthroughInput(vertex.Outputs);

            try
            {
                bool cached = true;

                vertexShaderDescription = new ShaderDescription(
                    ShaderStages.Vertex,
                    Array.Empty<byte>(),
                    renderer.Factory.BackendType == GraphicsBackend.Metal ? "main0" : "main");

                fragmentShaderDescription = new ShaderDescription(
                    ShaderStages.Fragment,
                    Array.Empty<byte>(),
                    renderer.Factory.BackendType == GraphicsBackend.Metal ? "main0" : "main");

                // GLSL cross compile is always performed for reflection, even though the cross-compiled shaders aren't used under other backends.
                VertexFragmentShaderCompilation compilation = compilationStore.CompileVertexFragment(
                    vertex.GetRawText(),
                    fragment.GetRawText(),
                    RuntimeInfo.IsMobile ? CrossCompileTarget.ESSL : CrossCompileTarget.GLSL);

                cached &= compilation.WasCached;

                if (renderer.SurfaceType == GraphicsSurfaceType.Vulkan)
                {
                    vertexShaderDescription.ShaderBytes = compilation.VertexBytes;
                    fragmentShaderDescription.ShaderBytes = compilation.FragmentBytes;
                }
                else
                {
                    VertexFragmentShaderCompilation platformCompilation = compilation;

                    // If we don't have an OpenGL surface, we need to cross-compile once more for the correct platform.
                    if (renderer.SurfaceType != GraphicsSurfaceType.OpenGL)
                    {
                        CrossCompileTarget target = renderer.SurfaceType switch
                        {
                            GraphicsSurfaceType.Metal => CrossCompileTarget.MSL,
                            GraphicsSurfaceType.Direct3D11 => CrossCompileTarget.HLSL,
                            _ => throw new InvalidOperationException($"Unsupported surface type: {renderer.SurfaceType}.")
                        };

                        platformCompilation = compilationStore.CompileVertexFragment(
                            vertex.GetRawText(),
                            fragment.GetRawText(),
                            target);

                        cached &= platformCompilation.WasCached;
                    }

                    vertexShaderDescription.ShaderBytes = Encoding.UTF8.GetBytes(platformCompilation.VertexText);
                    fragmentShaderDescription.ShaderBytes = Encoding.UTF8.GetBytes(platformCompilation.FragmentText);
                }

                for (int set = 0; set < compilation.Reflection.ResourceLayouts.Length; set++)
                {
                    ResourceLayoutDescription layout = compilation.Reflection.ResourceLayouts[set];

                    if (layout.Elements.Length == 0)
                        continue;

                    if (layout.Elements.Any(e => e.Kind == ResourceKind.TextureReadOnly || e.Kind == ResourceKind.TextureReadWrite))
                    {
                        ResourceLayoutElementDescription textureElement = layout.Elements.First(e => e.Kind == ResourceKind.TextureReadOnly || e.Kind == ResourceKind.TextureReadWrite);

                        if (layout.Elements.All(e => e.Kind != ResourceKind.Sampler))
                            throw new InvalidOperationException($"Texture {textureElement.Name} has no associated sampler.");

                        textureLayouts.Add(new VeldridUniformLayout(set, renderer.Factory.CreateResourceLayout(layout)));
                    }
                    else
                    {
                        layout.Elements[0].Options |= ResourceLayoutElementOptions.DynamicBinding;

                        switch (layout.Elements[0].Kind)
                        {
                            case ResourceKind.UniformBuffer:
                            case ResourceKind.StructuredBufferReadOnly:
                            case ResourceKind.StructuredBufferReadWrite:
                                uniformLayouts[layout.Elements[0].Name] = new VeldridUniformLayout(set, renderer.Factory.CreateResourceLayout(layout));
                                break;
                        }
                    }
                }

                // Build flat lookup arrays and pre-populated ResourceLayout[] once at compile time to eliminate per-draw-call hashing and layout rebuilding.
                int totalLayouts = uniformLayouts.Count + textureLayouts.Count;
                var allLayouts = new ResourceLayout[totalLayouts];

                for (int i = 0; i < textureLayouts.Count; i++)
                {
                    var tl = textureLayouts[i];
                    if ((uint)tl.Set < (uint)allLayouts.Length)
                        allLayouts[tl.Set] = tl.Layout;
                }

                if (uniformLayouts.Count > 0)
                {
                    uniformLayoutList = new (string Name, VeldridUniformLayout Layout)[uniformLayouts.Count];
                    int idx = 0;
                    int maxBlockId = 0;

                    foreach (var (uName, ul) in uniformLayouts)
                    {
                        string internedName = uName == global_uniforms_name ? global_uniforms_name : uName;
                        uniformLayoutList[idx++] = (internedName, ul);

                        int blockId = GetUniformBlockId(internedName);
                        if (blockId > maxBlockId)
                            maxBlockId = blockId;

                        if (ReferenceEquals(internedName, global_uniforms_name))
                            globalUniformsLayout = ul;

                        if ((uint)ul.Set < (uint)allLayouts.Length)
                            allLayouts[ul.Set] = ul.Layout;
                    }

                    uniformLayoutsById = new VeldridUniformLayout?[maxBlockId + 1];

                    for (int i = 0; i < uniformLayoutList.Length; i++)
                    {
                        var entry = uniformLayoutList[i];
                        uniformLayoutsById[GetUniformBlockId(entry.Name)] = entry.Layout;
                    }
                }

                ResourceLayouts = allLayouts;

                Logger.Log(cached
                    ? $"🖍️ Shader {name} loaded from cache!"
                    : $"🖍️ Shader {name} compiled!");
            }
            catch (Exception e)
            {
                Logger.Error(e, $"🖍️ Failed to initialise shader {name}");
                throw;
            }
        }

        private void loadToGpu()
        {
            Shaders = new[]
            {
                renderer.Factory.CreateShader(vertexShaderDescription),
                renderer.Factory.CreateShader(fragmentShaderDescription)
            };
        }

        private bool isDisposed;

        ~VeldridShader()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected void Dispose(bool disposing)
        {
            if (isDisposed)
                return;

            isDisposed = true;

            renderer.ScheduleDisposal(static s =>
            {
                if (s.Shaders != null)
                {
                    for (int i = 0; i < s.Shaders.Length; i++)
                        s.Shaders[i].Dispose();
                }

                foreach (var (_, layout) in s.uniformLayouts)
                    layout.Dispose();

                foreach (var layout in s.textureLayouts)
                    layout.Dispose();

                s.uniformLayouts.Clear();
                s.textureLayouts.Clear();
                s.uniformLayoutList = Array.Empty<(string, VeldridUniformLayout)>();
                s.globalUniformsLayout = null;
                s.ResourceLayouts = null;
                s.Shaders = null;
            }, this);
        }
    }
}

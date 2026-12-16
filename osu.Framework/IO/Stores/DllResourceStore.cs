// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;

namespace osu.Framework.IO.Stores
{
    public class DllResourceStore : IResourceStore<byte[]>
    {
        private readonly Assembly assembly;
        private readonly string prefix;
        private FrozenSet<string> manifestResourceNames;

        public DllResourceStore(string dllName)
        {
            string filePath = Path.Combine(Path.GetDirectoryName(Assembly.GetCallingAssembly().Location).AsNonNull(), dllName);

            // prefer the local file if it exists, else load from assembly cache.
            assembly = File.Exists(filePath) ? Assembly.LoadFrom(filePath) : Assembly.Load(Path.GetFileNameWithoutExtension(dllName));

            prefix = Path.GetFileNameWithoutExtension(dllName);
        }

        public DllResourceStore(AssemblyName name)
            : this(Assembly.Load(name))
        {
        }

        public DllResourceStore(Assembly assembly)
        {
            this.assembly = assembly;
            prefix = assembly.GetName().Name;
        }

        public byte[] Get(string name)
        {
            this.LogIfNonBackgroundThread(name);

            using (Stream input = GetStream(name))
                return input?.ReadAllBytesToArray();
        }

        public virtual async Task<byte[]> GetAsync(string name, CancellationToken cancellationToken = default)
        {
            this.LogIfNonBackgroundThread(name);

            using (Stream input = GetStream(name))
            {
                if (input == null)
                    return null;

                return await input.ReadAllBytesToArrayAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Retrieve a list of available resources provided by this store.
        /// </summary>
        public IEnumerable<string> GetAvailableResources() =>
            assembly.GetManifestResourceNames().Select(n =>
            {
                n = n.Substring(n.StartsWith(prefix, StringComparison.Ordinal) ? prefix.Length + 1 : 0);

                int lastDot = n.LastIndexOf('.');

                char[] chars = n.ToCharArray();

                for (int i = 0; i < lastDot; i++)
                {
                    if (chars[i] == '.')
                        chars[i] = '/';
                }

                return new string(chars);
            });

        public Stream GetStream(string name)
        {
            this.LogIfNonBackgroundThread(name);

            if (assembly == null)
                return null;

            string resourceName = string.Create(prefix.Length + 1 + name.Length, (prefix, name), static (span, state) =>
            {
                state.prefix.AsSpan().CopyTo(span);
                int offset = state.prefix.Length;
                span[offset++] = '.';

                ReadOnlySpan<char> src = state.name.AsSpan();
                int lastSlash = src.LastIndexOf('/');

                for (int i = 0; i < src.Length; i++)
                {
                    char c = src[i];
                    if (c == '/')
                        c = '.';
                    else if (c == '-' && i < lastSlash)
                        c = '_';

                    span[offset + i] = c;
                }
            });

            manifestResourceNames ??= assembly.GetManifestResourceNames().ToFrozenSet(StringComparer.Ordinal);
            if (!manifestResourceNames.Contains(resourceName))
                return null;

            return assembly.GetManifestResourceStream(resourceName);
        }

        #region IDisposable Support

        public void Dispose()
        {
        }

        #endregion
    }
}

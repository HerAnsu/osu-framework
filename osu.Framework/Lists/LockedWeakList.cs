// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;

namespace osu.Framework.Lists
{
    /// <summary>
    /// A <see cref="IWeakList{T}"/> which locks all operations.
    /// </summary>
    public class LockedWeakList<T> : IWeakList<T>, IEnumerable<T>
        where T : class
    {
        private readonly WeakList<T> list = new WeakList<T>();

        public void Add(T item)
        {
            lock (list)
                list.Add(item);
        }

        public void Add(WeakReference<T> weakReference)
        {
            lock (list)
                list.Add(weakReference);
        }

        public bool Remove(T item)
        {
            lock (list)
                return list.Remove(item);
        }

        public bool Remove(WeakReference<T> weakReference)
        {
            lock (list)
                return list.Remove(weakReference);
        }

        public void RemoveAt(int index)
        {
            lock (list)
                list.RemoveAt(index);
        }

        public bool Contains(T item)
        {
            lock (list)
                return list.Contains(item);
        }

        public bool Contains(WeakReference<T> weakReference)
        {
            lock (list)
                return list.Contains(weakReference);
        }

        public void Clear()
        {
            lock (list)
                list.Clear();
        }

        internal int CopyAliveTo(out T? single, out T[]? many)
        {
            lock (list)
                return list.CopyAliveTo(out single, out many);
        }

        /// <summary>
        /// Copies all currently alive items into a new array without boxing the enumerator.
        /// Returns <see cref="Array.Empty{T}"/> when empty.
        /// </summary>
        public T[] ToArray()
        {
            lock (list)
            {
                int count = list.CopyAliveTo(out T? single, out T[]? many);
                if (count == 0)
                    return Array.Empty<T>();

                return count == 1 ? new[] { single! } : many!;
            }
        }

        public Enumerator GetEnumerator() => new Enumerator(list);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public struct Enumerator : IEnumerator<T>
        {
            private readonly WeakList<T> list;

            private WeakList<T>.ValidItemsEnumerator listEnumerator;

            private readonly bool lockTaken;

            internal Enumerator(WeakList<T> list)
            {
                this.list = list;

                lockTaken = false;
                Monitor.Enter(list, ref lockTaken);

                listEnumerator = list.GetEnumerator();
            }

            public bool MoveNext() => listEnumerator.MoveNext();

            public void Reset() => listEnumerator.Reset();

            public readonly T Current => listEnumerator.Current;

            readonly object IEnumerator.Current => Current;

            public void Dispose()
            {
                if (lockTaken)
                    Monitor.Exit(list);
            }
        }
    }
}

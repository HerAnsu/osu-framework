// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using osu.Framework.Lists;

namespace osu.Framework.Tests.Lists
{
    [TestFixture]
    public class SortedListAndWeakListTest
    {
        [Test]
        public void TestSortedListAppendAndMiddleInsertionMaintainOrder()
        {
            var list = new SortedList<int>();

            Assert.That(list.Add(10), Is.EqualTo(0));
            Assert.That(list.Add(20), Is.EqualTo(1));
            Assert.That(list.Add(20), Is.EqualTo(2));
            Assert.That(list.Add(30), Is.EqualTo(3));
            Assert.That(list.Add(15), Is.EqualTo(1));
            Assert.That(list.Add(5), Is.EqualTo(0));

            Assert.That(list, Is.EqualTo(new[] { 5, 10, 15, 20, 20, 30 }));
        }

        [Test]
        public void TestLockedWeakListToArrayEmptyAndPopulated()
        {
            var weakList = new LockedWeakList<object>();

            object[] empty = weakList.ToArray();
            Assert.That(empty, Is.SameAs(Array.Empty<object>()));

            var a = new object();
            var b = new object();
            weakList.Add(a);
            weakList.Add(b);

            object[] populated = weakList.ToArray();
            Assert.That(populated, Is.EqualTo(new[] { a, b }));

            weakList.Clear();
            Assert.That(weakList.ToArray(), Is.SameAs(Array.Empty<object>()));
        }
    }
}

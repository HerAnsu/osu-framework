// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Platform.Windows.Native;

namespace osu.Framework.Tests.Clocks
{
    [TestFixture]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public class WindowsNativeSleepTest
    {
        [Test]
        public void TestSignalWakeInterruptsSleepQuickly()
        {
            using var nativeSleep = new WindowsNativeSleep();
            using var started = new ManualResetEventSlim();

            bool woken = false;
            var sw = Stopwatch.StartNew();

            var sleeper = Task.Factory.StartNew(() =>
            {
                started.Set();
                nativeSleep.SleepUntilWake(TimeSpan.FromMilliseconds(500), out woken);
            }, TaskCreationOptions.LongRunning);

            Assert.That(started.Wait(1000), Is.True);
            Thread.Sleep(10);
            nativeSleep.SignalWake();

            Assert.That(sleeper.Wait(1000), Is.True);
            sw.Stop();

            Assert.That(woken, Is.True);
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(250));
        }

        [Test]
        public void TestPendingWakeConsumedAndReset()
        {
            using var nativeSleep = new WindowsNativeSleep();

            nativeSleep.SignalWake();
            nativeSleep.ResetPendingWake();

            Assert.That(nativeSleep.SleepUntilWake(TimeSpan.FromMilliseconds(20), out bool wokenAfterReset), Is.True);
            Assert.That(wokenAfterReset, Is.False);

            nativeSleep.SignalWake();
            var sw = Stopwatch.StartNew();
            Assert.That(nativeSleep.SleepUntilWake(TimeSpan.FromMilliseconds(500), out bool wokenBeforeWait), Is.True);
            sw.Stop();

            Assert.That(wokenBeforeWait, Is.True);
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(100));
        }
    }
}

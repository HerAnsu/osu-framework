// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.Versioning;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Development;
using osu.Framework.Platform;
using osu.Framework.Threading;

namespace osu.Framework.Tests.Threading
{
    [TestFixture]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public class ThreadPriorityTest
    {
        [Test]
        public void TestInputUpdateAndAudioThreadPrioritiesOnWindows()
        {
            ThreadPriority originalPriority = Thread.CurrentThread.Priority;

            try
            {
                var inputThread = new InputThread();
                inputThread.Initialize(true);
                Assert.That(Thread.CurrentThread.Priority, Is.EqualTo(ThreadPriority.Highest));
                inputThread.Exit();

                Thread.CurrentThread.Priority = originalPriority;

                // Simulate SingleThread mode so UpdateThread initializes synchronously without blocking on DrawThread.
                ExecutionMode previousMode = ThreadSafety.ExecutionMode;
                ThreadSafety.ExecutionMode = ExecutionMode.SingleThread;

                try
                {
                    var updateThread = new UpdateThread(static () => { }, null);
                    updateThread.Initialize(true);
                    Assert.That(Thread.CurrentThread.Priority, Is.EqualTo(ThreadPriority.AboveNormal));
                    updateThread.Exit();

                    Thread.CurrentThread.Priority = originalPriority;

                    var audioThread = new AudioThread();
                    audioThread.Initialize(true);
                    Assert.That(Thread.CurrentThread.Priority, Is.EqualTo(ThreadPriority.AboveNormal));
                    audioThread.Exit();

                    Thread.CurrentThread.Priority = originalPriority;

                    var drawThread = new DrawThread(static () => { }, null!);
                    drawThread.Initialize(true);
                    Assert.That(Thread.CurrentThread.Priority, Is.EqualTo(ThreadPriority.AboveNormal));
                    drawThread.Exit();
                }
                finally
                {
                    ThreadSafety.ExecutionMode = previousMode;
                    ThreadSafety.ResetAllForCurrentThread();
                }
            }
            finally
            {
                Thread.CurrentThread.Priority = originalPriority;
            }
        }
    }
}

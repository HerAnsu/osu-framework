// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Threading;

namespace osu.Framework.Platform.Windows.Native
{
    internal class WindowsNativeSleep : INativeSleep
    {
        private IntPtr waitableTimer;
        private IntPtr wakeEvent;
        private int waitingForWake;
        private int pendingWake;

        public WindowsNativeSleep()
        {
            createWaitableTimer();
            wakeEvent = Execution.CreateEvent(IntPtr.Zero, bManualReset: false, bInitialState: false, null);
        }

        private void createWaitableTimer()
        {
            try
            {
                // Attempt to use CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, only available since Windows 10, version 1803.
                waitableTimer = Execution.CreateWaitableTimerEx(IntPtr.Zero, null,
                    Execution.CreateWaitableTimerFlags.CREATE_WAITABLE_TIMER_MANUAL_RESET | Execution.CreateWaitableTimerFlags.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Execution.TIMER_ALL_ACCESS);

                if (waitableTimer == IntPtr.Zero)
                {
                    // Fall back to a more supported version. This is still far more accurate than Thread.Sleep.
                    waitableTimer = Execution.CreateWaitableTimerEx(IntPtr.Zero, null, Execution.CreateWaitableTimerFlags.CREATE_WAITABLE_TIMER_MANUAL_RESET, Execution.TIMER_ALL_ACCESS);
                }
            }
            catch
            {
                // Any kind of unexpected exception should fall back to Thread.Sleep.
            }
        }

        public bool Sleep(TimeSpan duration) => sleepInternal(duration, wakeOnInput: false, wakeOnSignal: false, out _);

        internal bool SleepUntilInput(TimeSpan duration, out bool wokenByInput) => sleepInternal(duration, wakeOnInput: true, wakeOnSignal: false, out wokenByInput);

        internal bool SleepUntilWake(TimeSpan duration, out bool wokenBySignal) => sleepInternal(duration, wakeOnInput: false, wakeOnSignal: true, out wokenBySignal);

        internal void SignalWake()
        {
            if (wakeEvent == IntPtr.Zero)
                return;

            Interlocked.Exchange(ref pendingWake, 1);

            if (Volatile.Read(ref waitingForWake) != 0)
                Execution.SetEvent(wakeEvent);
        }

        internal void ResetPendingWake()
        {
            if (Volatile.Read(ref pendingWake) != 0)
                Interlocked.Exchange(ref pendingWake, 0);
        }

        private unsafe bool sleepInternal(TimeSpan duration, bool wakeOnInput, bool wakeOnSignal, out bool wokenEarly)
        {
            wokenEarly = false;

            if (waitableTimer == IntPtr.Zero) return false;

            if (wakeOnSignal && wakeEvent != IntPtr.Zero)
            {
                Interlocked.Exchange(ref waitingForWake, 1);

                try
                {
                    if (Interlocked.Exchange(ref pendingWake, 0) != 0)
                    {
                        wokenEarly = true;
                        return true;
                    }

                    // Not sure if we want to fall back to Thread.Sleep on failure here, needs further investigation.
                    if (!Execution.SetWaitableTimerEx(waitableTimer, Execution.CreateFileTime(duration), 0, null, 0, IntPtr.Zero, 0))
                        return false;

                    IntPtr* handles = stackalloc IntPtr[2];
                    handles[0] = waitableTimer;
                    handles[1] = wakeEvent;

                    uint result = Execution.WaitForMultipleObjects(2, handles, false, Execution.INFINITE);

                    if (result == Execution.WAIT_OBJECT_0 + 1 || result == Execution.WAIT_ABANDONED_0 + 1)
                    {
                        wokenEarly = true;
                        return true;
                    }

                    if (result == Execution.WAIT_OBJECT_0)
                        return true;
                }
                finally
                {
                    Interlocked.Exchange(ref waitingForWake, 0);
                    Interlocked.Exchange(ref pendingWake, 0);
                }
            }
            else if (!Execution.SetWaitableTimerEx(waitableTimer, Execution.CreateFileTime(duration), 0, null, 0, IntPtr.Zero, 0))
            {
                return false;
            }

            if (wakeOnInput)
            {
                IntPtr timer = waitableTimer;
                uint result = Execution.MsgWaitForMultipleObjectsEx(1, in timer, Execution.INFINITE, Execution.QS_LOW_LATENCY_INPUT, Execution.MWMO_INPUTAVAILABLE);

                if (result == Execution.WAIT_OBJECT_0 + 1)
                {
                    wokenEarly = true;
                    return true;
                }

                if (result == Execution.WAIT_OBJECT_0)
                    return true;
            }

            Execution.WaitForSingleObject(waitableTimer, Execution.INFINITE);
            return true;
        }

        public void Dispose()
        {
            if (waitableTimer != IntPtr.Zero)
            {
                Execution.CloseHandle(waitableTimer);
                waitableTimer = IntPtr.Zero;
            }

            if (wakeEvent != IntPtr.Zero)
            {
                Execution.CloseHandle(wakeEvent);
                wakeEvent = IntPtr.Zero;
            }
        }
    }
}

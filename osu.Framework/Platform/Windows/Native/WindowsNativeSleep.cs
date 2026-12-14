// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace osu.Framework.Platform.Windows.Native
{
    internal class WindowsNativeSleep : INativeSleep
    {
        private IntPtr waitableTimer;

        public WindowsNativeSleep()
        {
            createWaitableTimer();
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

        public bool Sleep(TimeSpan duration) => sleepInternal(duration, wakeOnInput: false, out _);

        internal bool SleepUntilInput(TimeSpan duration, out bool wokenByInput) => sleepInternal(duration, wakeOnInput: true, out wokenByInput);

        private bool sleepInternal(TimeSpan duration, bool wakeOnInput, out bool wokenByInput)
        {
            wokenByInput = false;

            if (waitableTimer == IntPtr.Zero) return false;

            // Not sure if we want to fall back to Thread.Sleep on failure here, needs further investigation.
            if (!Execution.SetWaitableTimerEx(waitableTimer, Execution.CreateFileTime(duration), 0, null, 0, IntPtr.Zero, 0))
                return false;

            if (wakeOnInput)
            {
                IntPtr timer = waitableTimer;
                uint result = Execution.MsgWaitForMultipleObjectsEx(1, in timer, Execution.INFINITE, Execution.QS_LOW_LATENCY_INPUT, Execution.MWMO_INPUTAVAILABLE);

                if (result == Execution.WAIT_OBJECT_0 + 1)
                {
                    wokenByInput = true;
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
        }
    }
}

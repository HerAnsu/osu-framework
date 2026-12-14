// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using osu.Framework.Development;
using osu.Framework.Platform;
using osu.Framework.Statistics;
using osu.Framework.Threading;

namespace osu.Framework.Audio
{
    /// <summary>
    /// A base class for audio components which offers audio thread deferring, disposal and basic update logic.
    /// </summary>
    public abstract class AudioComponent : IDisposable, IUpdateable
    {
        /// <summary>
        /// Audio operations will be run on a separate dedicated thread, so we need to schedule any audio API calls using this queue.
        /// </summary>
        protected ConcurrentQueue<Task> PendingActions = new ConcurrentQueue<Task>();

        /// <summary>
        /// Unified FIFO queue holding either <see cref="Action"/> (fire-and-forget, zero Task allocation) or <see cref="Task"/> entries.
        /// </summary>
        private readonly ConcurrentQueue<object> orderedActions = new ConcurrentQueue<object>();

        internal bool HasPendingActions => !orderedActions.IsEmpty || !PendingActions.IsEmpty;

        private bool acceptingActions = true;

        /// <summary>
        /// Whether an audio thread specific action can be performed inline.
        /// </summary>
        protected bool CanPerformInline =>
            ThreadSafety.IsAudioThread || (ThreadSafety.ExecutionMode == ExecutionMode.SingleThread && ThreadSafety.IsUpdateThread);

        /// <summary>
        /// Enqueues an action to be performed on the audio thread.
        /// </summary>
        /// <param name="action">The action to perform.</param>
        /// <returns>A task which can be used for continuation logic. May return a <see cref="Task.CompletedTask"/> if called while already on the audio thread.</returns>
        protected Task EnqueueAction(Action action) => EnqueueAction(action, isUrgent: false);

        internal Task EnqueueAction(Action action, bool isUrgent)
        {
            if (CanPerformInline)
            {
                action();
                return Task.CompletedTask;
            }

            if (!acceptingActions)
                // we don't want consumers to block on operations after we are disposed.
                return Task.CompletedTask;

            var task = new Task(action);
            orderedActions.Enqueue(task);

            if (isUrgent)
                AudioThread.SignalUrgentAudioWork();

            return task;
        }

        /// <summary>
        /// Enqueues a fire-and-forget action on the audio thread without allocating a <see cref="Task"/>.
        /// Preserves strict FIFO ordering with <see cref="EnqueueAction(Action)"/>.
        /// </summary>
        internal void EnqueueFireAndForget(Action action, bool isUrgent = false)
        {
            if (CanPerformInline)
            {
                action();
                return;
            }

            if (!acceptingActions)
                return;

            orderedActions.Enqueue(action);

            if (isUrgent)
                AudioThread.SignalUrgentAudioWork();
        }

        /// <summary>
        /// Run each loop of the audio thread's execution after queued actions are completed to allow components to perform any additional operations.
        /// </summary>
        protected virtual void UpdateState()
        {
        }

        /// <summary>
        /// Run each loop of the audio thread's execution, after <see cref="UpdateState"/> as a way to update any child components.
        /// </summary>
        protected virtual void UpdateChildren()
        {
        }

        /// <summary>
        /// Updates this audio component. Always runs on the audio thread.
        /// </summary>
        public void Update()
        {
            ThreadSafety.EnsureNotUpdateThread();

            ObjectDisposedException.ThrowIf(IsDisposed, this);

            FrameStatistics.Increment(StatisticsCounterType.Components);

            int tasksRun = 0;

            while (!IsDisposed && orderedActions.TryDequeue(out object entry))
            {
                tasksRun++;

                if (entry is Action action)
                {
                    action();
                }
                else
                {
                    var task = (Task)entry;
                    task.RunSynchronously();

                    if (task.Exception != null)
                        ExceptionDispatchInfo.Throw(task.Exception);
                }
            }

            while (!IsDisposed && PendingActions.TryDequeue(out Task legacyTask))
            {
                tasksRun++;
                legacyTask.RunSynchronously();

                if (legacyTask.Exception != null)
                    ExceptionDispatchInfo.Throw(legacyTask.Exception);
            }

            if (tasksRun > 0)
                FrameStatistics.Add(StatisticsCounterType.TasksRun, tasksRun);

            if (!IsDisposed)
                UpdateState();

            UpdateChildren();
        }

        /// <summary>
        /// Whether this component has completed playback and is in a stopped state.
        /// </summary>
        public virtual bool HasCompleted => !IsAlive;

        /// <summary>
        /// When false, this component has completed all processing and is ready to be removed from its parent.
        /// </summary>
        public virtual bool IsAlive => !IsDisposed;

        /// <summary>
        /// Whether this component has finished loading its resources.
        /// </summary>
        public virtual bool IsLoaded => true;

        #region IDisposable Support

        public bool IsDisposed => isDisposed;

        private volatile bool isDisposed;

        public void Dispose()
        {
            acceptingActions = false;
            orderedActions.Enqueue((Action)(() => Dispose(true)));

            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            isDisposed = true;
        }

        #endregion
    }
}

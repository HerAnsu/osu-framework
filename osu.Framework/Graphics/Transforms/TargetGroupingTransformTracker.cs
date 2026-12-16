// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using JetBrains.Annotations;
using osu.Framework.Lists;

namespace osu.Framework.Graphics.Transforms
{
    /// <summary>
    /// Tracks the lifetime of transforms for one specified target member.
    /// </summary>
    internal class TargetGroupingTransformTracker
    {
        /// <summary>
        /// A list of <see cref="Transform"/>s associated with the <see cref="TargetGrouping"/>.
        /// </summary>
        public IReadOnlyList<Transform> Transforms => transforms;

        internal int TransformCount
        {
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
            get => transforms.Count;
        }

        internal double UpdateLatestTransformEndTime(double max)
        {
            ReadOnlySpan<Transform> span = transforms.AsSpan();

            for (int i = 0; i < span.Length; i++)
            {
                double endTime = span[i].EndTime;
                if (endTime > max)
                    max = endTime + 1; //adding 1ms here ensures we can expire on the current frame without issue.
            }

            return max;
        }

        /// <summary>
        /// The member this instance is tracking.
        /// </summary>
        public readonly string TargetGrouping;

        private readonly SortedList<Transform> transforms = new SortedList<Transform>(Transform.COMPARER);

        private readonly Transformable transformable;

        private Queue<(ITransformSequence sequence, bool isAbort)> removalActions;

        /// <summary>
        /// Used to assign a monotonically increasing ID to <see cref="Transform"/>s as they are added. This member is
        /// incremented whenever a <see cref="Transform"/> is added.
        /// </summary>
        private ulong currentTransformID;

        /// <summary>
        /// Fast-path single-member tracking avoiding Dictionary/HashSet allocations for the common case
        /// where a <see cref="TargetGrouping"/> only ever tracks one <see cref="Transform.TargetMember"/>.
        /// </summary>
        private string singleTargetMember;
        private int singleLastAppliedIndex;

        /// <summary>
        /// The index of the last transform in <see cref="transforms"/> to be applied to completion (only allocated for multi-member groupings).
        /// </summary>
        private Dictionary<string, int> lastAppliedTransformIndices;

        /// <summary>
        /// Cached minimum across all tracked members' last applied indices for O(1) lookup in <see cref="UpdateTransforms"/>.
        /// </summary>
        private int cachedMinLastAppliedIndex;

        /// <summary>
        /// All <see cref="Transform.TargetMember"/>s which are handled by this tracker.
        /// </summary>
        public IEnumerable<string> TargetMembers => targetMembers ?? (singleTargetMember != null ? (IEnumerable<string>)new[] { singleTargetMember } : Array.Empty<string>());

        private HashSet<string> targetMembers;

        internal bool HasTargetMember(string targetMember) =>
            targetMembers != null ? targetMembers.Contains(targetMember) : singleTargetMember == targetMember;

        internal bool HasMultiMemberCollections => targetMembers != null || lastAppliedTransformIndices != null;
        internal bool HasRemovalActionsQueue => removalActions != null;

        public TargetGroupingTransformTracker(Transformable transformable, string targetGrouping)
        {
            TargetGrouping = targetGrouping;
            this.transformable = transformable;
        }

        [CanBeNull]
        private HashSet<string> appliedToEndReverts;

        public void UpdateTransforms(in double time, bool rewinding)
        {
            if (transforms.Count == 0)
                return;

            if (!rewinding)
            {
                if (cachedMinLastAppliedIndex >= transforms.Count)
                    return;

                if (time < transforms[cachedMinLastAppliedIndex].StartTime)
                    return;
            }

            bool removeCompleted = transformable.RemoveCompletedTransforms;

            if (rewinding && !removeCompleted)
            {
                resetLastAppliedCache();

                appliedToEndReverts?.Clear();

                // Under the case that completed transforms are not removed, reversing the clock is permitted.
                // We need to first look back through all the transforms and apply the start values of the ones that were previously
                // applied, but now exist in the future relative to the current time.
                for (int i = transforms.Count - 1; i >= 0; i--)
                {
                    var t = transforms[i];

                    // rewind logic needs to only run on transforms which have been applied at least once.
                    if (!t.Applied)
                        continue;

                    // some specific transforms can be marked as non-rewindable.
                    if (!t.Rewindable)
                        continue;

                    if (time >= t.StartTime)
                    {
                        // we are in the middle of this transform, so we want to mark as not-completely-applied.
                        // note that we should only do this for the last transform of each TargetMember to avoid incorrect application order.
                        // the actual application will be in the main loop below now that AppliedToEnd is false.
                        if (appliedToEndReverts?.Contains(t.TargetMember) != true)
                        {
                            t.AppliedToEnd = false;

                            appliedToEndReverts ??= new HashSet<string>();
                            appliedToEndReverts.Add(t.TargetMember);
                        }
                    }
                    else
                    {
                        // we are before the start time of this transform, so we want to eagerly apply the value at current time and mark as not-yet-applied.
                        // this transform will not be applied again unless we play forward in the future.
                        t.Apply(time);
                        t.Applied = false;
                        t.AppliedToEnd = false;
                    }
                }
            }

            for (int i = getLastAppliedIndex(); i < transforms.Count; ++i)
            {
                var t = transforms[i];

                if (time < t.StartTime)
                    break;

                bool tCanRewind = !removeCompleted && t.Rewindable;

                bool flushAppliedCache = false;

                if (!t.Applied)
                {
                    // This is the first time we are updating this transform.
                    // We will find other still active transforms which act on the same target member and remove them.
                    // Since following transforms acting on the same target member are immediately removed when a
                    // new one is added, we can be sure that previous transforms were added before this one and can
                    // be safely removed.
                    for (int j = getLastAppliedIndex(t.TargetMember); j < i; ++j)
                    {
                        var u = transforms[j];
                        if (u.TargetMember != t.TargetMember) continue;

                        if (!u.AppliedToEnd)
                            // we may have applied the existing transforms too far into the future.
                            // we want to prepare to potentially read into the newly activated transform's StartTime,
                            // so we should re-apply using its StartTime as a basis.
                            u.Apply(t.StartTime);

                        if (!tCanRewind)
                        {
                            transforms.RemoveAt(j--);
                            flushAppliedCache = true;
                            i--;

                            if (u.AbortTargetSequence != null)
                                enqueueRemovalAction(u.AbortTargetSequence, isAbort: true);
                        }
                        else
                            u.AppliedToEnd = true;
                    }
                }

                if (!t.HasStartValue)
                {
                    t.ReadIntoStartValue();
                    t.HasStartValue = true;
                }

                if (!t.AppliedToEnd)
                {
                    t.Apply(time);

                    t.AppliedToEnd = time >= t.EndTime;

                    if (t.AppliedToEnd)
                    {
                        if (!tCanRewind)
                        {
                            transforms.RemoveAt(i--);
                            flushAppliedCache = true;
                        }

                        if (t.LoopCount > 0)
                            t.LoopCount--;

                        if (t.IsLooping)
                        {
                            int oldLoopCount = t.LoopCount;

                            if (tCanRewind)
                            {
                                t.LoopCount = 0;
                                t = t.Clone();
                            }

                            t.AppliedToEnd = false;
                            t.Applied = false;
                            t.HasStartValue = false;

                            if (tCanRewind)
                                t.LoopCount = oldLoopCount;

                            t.StartTime += t.LoopDelay;
                            t.EndTime += t.LoopDelay;

                            // this could be added back at a lower index than where we are currently iterating, but
                            // running the same transform twice isn't a huge deal.
                            transforms.Add(t);
                            flushAppliedCache = true;
                        }
                        else if (t.CompletionTargetSequence != null)
                            enqueueRemovalAction(t.CompletionTargetSequence, isAbort: false);
                    }
                }

                if (flushAppliedCache)
                    resetLastAppliedCache();
                // if this transform is applied to end, we can be sure that all previous transforms have been completed.
                else if (t.AppliedToEnd)
                    setLastAppliedIndex(t.TargetMember, i + 1);
            }

            if (removalActions != null)
                invokePendingRemovalActions();
        }

        /// <summary>
        /// Adds to this object a <see cref="Transform"/> which was previously populated using this object via
        /// <see cref="TransformableExtensions.PopulateTransform{TValue, TEasing, TThis}"/>.
        /// Added <see cref="Transform"/>s are immediately applied, and therefore have an immediate effect on this object if the current time of this
        /// object falls within <see cref="Transform.StartTime"/> and <see cref="Transform.EndTime"/>.
        /// If <see cref="Transformable.Clock"/> is null, e.g. because this object has just been constructed, then the given transform will be finished instantaneously.
        /// </summary>
        /// <param name="transform">The <see cref="Transform"/> to be added.</param>
        /// <param name="customTransformID">When not null, the <see cref="Transform.TransformID"/> to assign for ordering.</param>
        public void AddTransform(Transform transform, ulong? customTransformID = null)
        {
            Debug.Assert(!(transform.TransformID == 0 && transforms.Contains(transform)), $"Zero-id {nameof(Transform)}s should never be contained already.");

            if (transform.TargetGrouping != TargetGrouping)
                throw new ArgumentException($"Target grouping \"{transform.TargetGrouping}\" does not match this tracker's grouping \"{TargetGrouping}\".", nameof(transform));

            trackTargetMember(transform.TargetMember);

            // This contains check may be optimized away in the future, should it become a bottleneck
            if (transform.TransformID != 0 && transforms.Contains(transform))
                throw new InvalidOperationException($"{nameof(Transformable)} may not contain the same {nameof(Transform)} more than once.");

            transform.TransformID = customTransformID ?? ++currentTransformID;
            int insertionIndex = transforms.Add(transform);
            resetLastAppliedCache();

            // Remove all existing following transforms touching the same property as this one.
            for (int i = insertionIndex + 1; i < transforms.Count; ++i)
            {
                var t = transforms[i];

                if (t.TargetMember == transform.TargetMember)
                {
                    transforms.RemoveAt(i--);
                    if (t.AbortTargetSequence != null)
                        enqueueRemovalAction(t.AbortTargetSequence, isAbort: true);
                }
            }

            if (removalActions != null)
                invokePendingRemovalActions();
        }

        /// <summary>
        /// Removes a <see cref="Transform"/>.
        /// </summary>
        /// <param name="toRemove">The <see cref="Transform"/> to remove.</param>
        public void RemoveTransform(Transform toRemove)
        {
            transforms.Remove(toRemove);
            resetLastAppliedCache();
        }

        /// <summary>
        /// Removes <see cref="Transform"/>s that start after <paramref name="time"/>.
        /// </summary>
        /// <param name="time">The time to clear <see cref="Transform"/>s after.</param>
        /// <param name="targetMember">
        /// An optional <see cref="Transform.TargetMember"/> name of <see cref="Transform"/>s to clear.
        /// Null for clearing all <see cref="Transform"/>s.
        /// </param>
        public virtual void ClearTransformsAfter(double time, string targetMember = null)
        {
            resetLastAppliedCache();

            int count = transforms.Count;
            if (count == 0)
                return;

            if (targetMember == null)
            {
                // `transforms` is sorted by StartTime, so matching transforms form a contiguous suffix.
                int firstToRemove = count;
                while (firstToRemove > 0 && transforms[firstToRemove - 1].StartTime >= time)
                    firstToRemove--;

                if (firstToRemove < count)
                {
                    for (int i = firstToRemove; i < count; i++)
                    {
                        var t = transforms[i];
                        if (t.AbortTargetSequence != null)
                            enqueueRemovalAction(t.AbortTargetSequence, isAbort: true);
                    }

                    if (firstToRemove == 0)
                    {
                        transforms.Clear();
                    }
                    else
                    {
                        for (int i = count - 1; i >= firstToRemove; i--)
                            transforms.RemoveAt(i);
                    }
                }
            }
            else
            {
                int firstToCheck = count;
                while (firstToCheck > 0 && transforms[firstToCheck - 1].StartTime >= time)
                    firstToCheck--;

                for (int i = firstToCheck; i < count; i++)
                {
                    var t = transforms[i];
                    if (t.TargetMember == targetMember && t.AbortTargetSequence != null)
                        enqueueRemovalAction(t.AbortTargetSequence, isAbort: true);
                }

                for (int i = count - 1; i >= firstToCheck; i--)
                {
                    if (transforms[i].TargetMember == targetMember)
                        transforms.RemoveAt(i);
                }
            }

            if (removalActions != null)
                invokePendingRemovalActions();
        }

        /// <summary>
        /// Finishes specified <see cref="Transform"/>s, using their <see cref="Transform{TValue}.EndValue"/>.
        /// </summary>
        /// <param name="targetMember">
        /// An optional <see cref="Transform.TargetMember"/> name of <see cref="Transform"/>s to finish.
        /// Null for finishing all <see cref="Transform"/>s.
        /// </param>
        public virtual void FinishTransforms(string targetMember = null)
        {
            if (transforms.Count == 0)
            {
                resetLastAppliedCache();
                return;
            }

            List<Transform> toFlush = null;

            // Flush is undefined for endlessly looping transforms
            for (int i = 0; i < transforms.Count; i++)
            {
                var t = transforms[i];
                if (t.IsLooping || (targetMember != null && t.TargetMember != targetMember))
                    continue;

                toFlush ??= new List<Transform>();
                toFlush.Add(t);
                transforms.RemoveAt(i--);
            }

            resetLastAppliedCache();

            if (toFlush == null)
                return;

            for (int i = 0; i < toFlush.Count; i++)
            {
                Transform t = toFlush[i];

                if (!t.HasStartValue)
                {
                    t.ReadIntoStartValue();
                    t.HasStartValue = true;
                }

                t.Apply(t.EndTime);
                t.TriggerComplete();
            }
        }

        private void enqueueRemovalAction(ITransformSequence sequence, bool isAbort)
        {
            removalActions ??= new Queue<(ITransformSequence, bool)>();
            removalActions.Enqueue((sequence, isAbort));
        }

        private void invokePendingRemovalActions()
        {
            if (removalActions == null)
                return;

            while (removalActions.TryDequeue(out var item))
            {
                if (item.isAbort)
                    item.sequence.TransformAborted();
                else
                    item.sequence.TransformCompleted();
            }
        }

        private void trackTargetMember(string targetMember)
        {
            if (targetMembers != null)
            {
                if (targetMembers.Add(targetMember))
                {
                    lastAppliedTransformIndices[targetMember] = 0;
                    cachedMinLastAppliedIndex = 0;
                }

                return;
            }

            if (singleTargetMember == null)
            {
                singleTargetMember = targetMember;
                return;
            }

            if (singleTargetMember == targetMember)
                return;

            targetMembers = new HashSet<string> { singleTargetMember, targetMember };
            lastAppliedTransformIndices = new Dictionary<string, int>
            {
                [singleTargetMember] = singleLastAppliedIndex,
                [targetMember] = 0
            };
            cachedMinLastAppliedIndex = 0;
        }

        /// <summary>
        /// Retrieve the last transform index that was <see cref="Transform.AppliedToEnd"/>.
        /// </summary>
        /// <param name="targetMember">An optional target member. If null, the lowest common last application is returned.</param>
        private int getLastAppliedIndex(string targetMember = null)
        {
            if (targetMember == null)
                return cachedMinLastAppliedIndex;

            if (lastAppliedTransformIndices == null)
                return singleTargetMember == targetMember ? singleLastAppliedIndex : 0;

            return lastAppliedTransformIndices.GetValueOrDefault(targetMember, 0);
        }

        /// <summary>
        /// Set the last transform index that was <see cref="Transform.AppliedToEnd"/> for a specific target member.
        /// </summary>
        /// <param name="targetMember">The target member to set the index of.</param>
        /// <param name="index">The index of the transform in <see cref="transforms"/>.</param>
        private void setLastAppliedIndex(string targetMember, int index)
        {
            if (lastAppliedTransformIndices == null)
            {
                if (singleTargetMember == targetMember)
                {
                    singleLastAppliedIndex = index;
                    cachedMinLastAppliedIndex = index;
                }

                return;
            }

            lastAppliedTransformIndices[targetMember] = index;

            int min = int.MaxValue;

            foreach (int i in lastAppliedTransformIndices.Values)
            {
                if (i < min)
                    min = i;
            }

            cachedMinLastAppliedIndex = min;
        }

        /// <summary>
        /// Reset the last applied index cache completely.
        /// </summary>
        private void resetLastAppliedCache()
        {
            cachedMinLastAppliedIndex = 0;

            if (lastAppliedTransformIndices == null)
            {
                singleLastAppliedIndex = 0;
                return;
            }

            foreach (string tracked in targetMembers)
                lastAppliedTransformIndices[tracked] = 0;
        }
    }
}

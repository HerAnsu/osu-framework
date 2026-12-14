// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osuTK.Input;

namespace osu.Framework.Input
{
    /// <summary>
    /// Manages state events for a single key.
    /// </summary>
    public class KeyEventManager : ButtonEventManager<Key>
    {
        private readonly HashSet<Drawable> inputQueueLookup = new HashSet<Drawable>();
        private readonly List<Drawable> repeatTargets = new List<Drawable>();

        public KeyEventManager(Key key)
            : base(key)
        {
        }

        public void HandleRepeat(InputState state)
        {
            List<Drawable> buttonDownInputQueue = ButtonDownInputQueue.AsNonNull();
            if (buttonDownInputQueue.Count == 0)
                return;

            inputQueueLookup.Clear();

            IEnumerable<Drawable> inputQueue = InputQueue;
            if (inputQueue is IReadOnlyList<Drawable> inputQueueList)
            {
                for (int i = 0; i < inputQueueList.Count; i++)
                    inputQueueLookup.Add(inputQueueList[i]);
            }
            else
            {
                foreach (Drawable d in inputQueue)
                    inputQueueLookup.Add(d);
            }

            repeatTargets.Clear();

            // Only drawables that can still handle input should handle the repeat
            for (int i = 0; i < buttonDownInputQueue.Count; i++)
            {
                Drawable target = buttonDownInputQueue[i];
                if (inputQueueLookup.Remove(target))
                    repeatTargets.Add(target);
            }

            if (repeatTargets.Count > 0)
                PropagateButtonEvent(repeatTargets, new KeyDownEvent(state, Button, true));

            repeatTargets.Clear();
            inputQueueLookup.Clear();
        }

        protected override Drawable? HandleButtonDown(InputState state, List<Drawable> targets) => PropagateButtonEvent(targets, new KeyDownEvent(state, Button));

        protected override void HandleButtonUp(InputState state, List<Drawable> targets) =>
            PropagateButtonEvent(targets, new KeyUpEvent(state, Button));

        protected override bool SuppressLoggingEventInformation(Drawable drawable) => drawable is ICanSuppressKeyEventLogging canSuppress && canSuppress.SuppressKeyEventLogging;
    }
}

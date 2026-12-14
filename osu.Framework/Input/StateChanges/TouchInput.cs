// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Input.StateChanges.Events;
using osu.Framework.Input.States;

namespace osu.Framework.Input.StateChanges
{
    /// <summary>
    /// Denotes a change of a touch input.
    /// </summary>
    public class TouchInput : IInput
    {
        private IEnumerable<Touch>? touches;
        private readonly Touch singleTouch;
        private readonly bool hasSingleTouch;

        /// <summary>
        /// The list of touch structures each providing the source and position to move to.
        /// </summary>
        public IEnumerable<Touch> Touches => touches ??= new[] { singleTouch };

        /// <summary>
        /// Whether to activate the provided <see cref="Touches"/>.
        /// </summary>
        public readonly bool Activate;

        /// <summary>
        /// Constructs a new <see cref="TouchInput"/>.
        /// </summary>
        /// <param name="touch">The <see cref="Touch"/>.</param>
        /// <param name="activate">Whether to activate the provided <param ref="touch"/>, must be true if changing position only.</param>
        public TouchInput(Touch touch, bool activate)
        {
            singleTouch = touch;
            hasSingleTouch = true;
            Activate = activate;
        }

        /// <summary>
        /// Constructs a new <see cref="TouchInput"/>.
        /// </summary>
        /// <param name="touches">The list of <see cref="Touch"/>es.</param>
        /// <param name="activate">Whether to activate the provided <param ref="touches"/>, must be true if changing position only.</param>
        public TouchInput(IEnumerable<Touch> touches, bool activate)
        {
            this.touches = touches;
            Activate = activate;
        }

        public void Apply(InputState state, IInputStateChangeHandler handler)
        {
            var touchState = state.Touch;

            if (hasSingleTouch)
            {
                applyTouch(state, handler, touchState, singleTouch);
                return;
            }

            if (touches is IReadOnlyList<Touch> touchList)
            {
                for (int i = 0; i < touchList.Count; i++)
                    applyTouch(state, handler, touchState, touchList[i]);

                return;
            }

            foreach (var touch in Touches)
                applyTouch(state, handler, touchState, touch);
        }

        private void applyTouch(InputState state, IInputStateChangeHandler handler, TouchState touchState, Touch touch)
        {
            var lastPosition = touchState.GetTouchPosition(touch.Source);
            touchState.TouchPositions[(int)touch.Source] = touch.Position;

            bool activityChanged = touchState.ActiveSources.SetPressed(touch.Source, Activate);
            bool positionChanged = lastPosition != null && touch.Position != lastPosition;

            if (activityChanged || positionChanged)
            {
                handler.HandleInputStateChange(new TouchStateChangeEvent(state, this, touch,
                    !activityChanged ? null : Activate,
                    !positionChanged ? null : lastPosition
                ));
            }
        }
    }
}

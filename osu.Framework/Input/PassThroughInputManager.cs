// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using osu.Framework.Graphics;
using osu.Framework.Input.Events;
using osu.Framework.Input.StateChanges;
using osu.Framework.Input.States;
using osuTK;
using osuTK.Input;
using JoystickState = osu.Framework.Input.States.JoystickState;

namespace osu.Framework.Input
{
    /// <summary>An <see cref="InputManager"/> with an ability to use parent <see cref="InputManager"/>'s input.</summary>
    /// <remarks>
    /// There are two modes of operation for this class:
    /// When <see cref="UseParentInput"/> is false, this input manager gets inputs only from own input handlers.
    /// When <see cref="UseParentInput"/> is true, this input manager ignore any local input handlers and
    /// gets inputs from the parent (its ancestor in the scene graph) <see cref="InputManager"/> in the following way:
    /// For mouse input, this only considers input that is passed as events such as <see cref="MouseDownEvent"/>.
    /// For keyboard and other inputs, this input manager try to reflect parent <see cref="InputManager"/>'s <see cref="InputState"/> closely as possible.
    /// Thus, when this is attached to the scene graph initially and when <see cref="UseParentInput"/> becomes true,
    /// multiple events may fire to synchronise the local <see cref="InputState"/> with the parent's.
    /// </remarks>
    public partial class PassThroughInputManager : CustomInputManager, IRequireHighFrequencyMousePosition
    {
        private bool useParentInput = true;

        /// <summary>
        /// If there's an InputManager above us, decide whether we should use their available state.
        /// </summary>
        public virtual bool UseParentInput
        {
            get => useParentInput;
            set
            {
                if (useParentInput == value) return;

                useParentInput = value;

                if (UseParentInput)
                    syncWithParent();
            }
        }

        private InputManager? parentInputManager;

        internal InputManager? ParentInputManager => parentInputManager;

        protected override void LoadComplete()
        {
            base.LoadComplete();
            parentInputManager = GetContainingInputManager();
            syncWithParent();
        }

        public override bool HandleHoverEvents => parentInputManager != null && UseParentInput ? parentInputManager.HandleHoverEvents : base.HandleHoverEvents;

        internal override bool BuildNonPositionalInputQueue(List<Drawable> queue, bool allowBlocking = true)
        {
            if (!PropagateNonPositionalInputSubTree) return false;

            if (!allowBlocking)
                base.BuildNonPositionalInputQueue(queue, false);
            else
                queue.Add(this);

            return false;
        }

        internal override bool BuildPositionalInputQueue(Vector2 screenSpacePos, List<Drawable> queue)
        {
            if (!PropagatePositionalInputSubTree) return false;

            queue.Add(this);
            return false;
        }

        protected override List<IInput> GetPendingInputs()
        {
            //we still want to call the base method to clear any pending states that may build up.
            var pendingInputs = base.GetPendingInputs();

            if (UseParentInput)
                pendingInputs.Clear();

            return pendingInputs;
        }

        protected override bool Handle(UIEvent e)
        {
            if (!UseParentInput) return false;

            // Don't handle mouse events sourced from touches, we may have a
            // child drawable handling actual touches, we will produce one ourselves.
            if (e is MouseEvent && e.CurrentState.Mouse.LastSource is ISourcedFromTouch)
                return false;

            // Synthesize pen inputs from pen events
            if (e is MouseEvent && e.CurrentState.Mouse.LastSource is ISourcedFromPen penInput)
            {
                switch (e)
                {
                    case MouseDownEvent penDown:
                        Debug.Assert(penDown.Button == MouseButton.Left);
                        new MouseButtonInputFromPen(true) { DeviceType = penInput.DeviceType }.Apply(CurrentState, this);
                        return false;

                    case MouseUpEvent penUp:
                        Debug.Assert(penUp.Button == MouseButton.Left);
                        new MouseButtonInputFromPen(false) { DeviceType = penInput.DeviceType }.Apply(CurrentState, this);
                        return false;

                    case MouseMoveEvent penMove:
                        if (penMove.ScreenSpaceMousePosition != CurrentState.Mouse.Position)
                        {
                            new MousePositionAbsoluteInputFromPen
                            {
                                Position = penMove.ScreenSpaceMousePosition,
                                DeviceType = penInput.DeviceType
                            }.Apply(CurrentState, this);
                        }

                        return false;
                }
            }

            switch (e)
            {
                case MouseDownEvent mouseDown:
                    new MouseButtonInput(mouseDown.Button, true).Apply(CurrentState, this);
                    break;

                case MouseUpEvent mouseUp:
                    new MouseButtonInput(mouseUp.Button, false).Apply(CurrentState, this);
                    break;

                case MouseMoveEvent mouseMove:
                    if (mouseMove.ScreenSpaceMousePosition != CurrentState.Mouse.Position)
                        new MousePositionAbsoluteInput { Position = mouseMove.ScreenSpaceMousePosition }.Apply(CurrentState, this);
                    break;

                case ScrollEvent scroll:
                    new MouseScrollRelativeInput { Delta = scroll.ScrollDelta, IsPrecise = scroll.IsPrecise }.Apply(CurrentState, this);
                    break;

                case KeyDownEvent keyDown:
                    if (keyDown.Repeat)
                        return false;

                    new KeyboardKeyInput(keyDown.Key, true).Apply(CurrentState, this);
                    break;

                case KeyUpEvent keyUp:
                    new KeyboardKeyInput(keyUp.Key, false).Apply(CurrentState, this);
                    break;

                case TouchEvent touch:
                    new TouchInput(touch.ScreenSpaceTouch, touch.IsActive(touch.ScreenSpaceTouch)).Apply(CurrentState, this);
                    break;

                case JoystickPressEvent joystickPress:
                    new JoystickButtonInput(joystickPress.Button, true).Apply(CurrentState, this);
                    break;

                case JoystickReleaseEvent joystickRelease:
                    new JoystickButtonInput(joystickRelease.Button, false).Apply(CurrentState, this);
                    break;

                case JoystickAxisMoveEvent joystickAxisMove:
                    new JoystickAxisInput(joystickAxisMove.Axis).Apply(CurrentState, this);
                    break;

                case MidiDownEvent midiDown:
                    new MidiKeyInput(midiDown.Key, midiDown.Velocity, true).Apply(CurrentState, this);
                    break;

                case MidiUpEvent midiUp:
                    new MidiKeyInput(midiUp.Key, midiUp.Velocity, false).Apply(CurrentState, this);
                    break;

                case TabletPenButtonPressEvent tabletPenButtonPress:
                    new TabletPenButtonInput(tabletPenButtonPress.Button, true).Apply(CurrentState, this);
                    break;

                case TabletPenButtonReleaseEvent tabletPenButtonRelease:
                    new TabletPenButtonInput(tabletPenButtonRelease.Button, false).Apply(CurrentState, this);
                    break;

                case TabletAuxiliaryButtonPressEvent tabletAuxiliaryButtonPress:
                    new TabletAuxiliaryButtonInput(tabletAuxiliaryButtonPress.Button, true).Apply(CurrentState, this);
                    break;

                case TabletAuxiliaryButtonReleaseEvent tabletAuxiliaryButtonRelease:
                    new TabletAuxiliaryButtonInput(tabletAuxiliaryButtonRelease.Button, false).Apply(CurrentState, this);
                    break;
            }

            return false;
        }

        protected override void Update()
        {
            base.Update();

            // There are scenarios wherein we cannot receive the release events of pressed inputs. For simplicity, sync every frame.
            // This intentionally omits mouse position syncing because they don't apply to the above logic of "being unable to receive" such events
            // (and also because there are game-side usages that stop working correctly if that is done, e.g. osu! touch input handling)
            if (UseParentInput)
            {
                syncReleasedInputs();
                syncJoystickAxes();
            }
        }

        /// <summary>
        /// Synchronises <see cref="InputManager.CurrentState"/> with the parent input manager
        /// to catch up with any changes that occurred since <see cref="UseParentInput"/> was disabled,
        /// or to set our initial state such that it matches the parent input manager.
        /// </summary>
        private void syncWithParent()
        {
            syncReleasedInputs();
            syncJoystickAxes();
            syncMousePosition();
        }

        private List<MouseButton>? releasedMouseButtons;
        private List<Key>? releasedKeys;
        private List<TouchSource>? releasedTouchSources;
        private List<Touch>? releasedTouches;
        private List<JoystickButton>? releasedJoystickButtons;
        private List<MidiKey>? releasedMidiKeys;
        private List<TabletPenButton>? releasedTabletPenButtons;
        private List<TabletAuxiliaryButton>? releasedTabletAuxiliaryButtons;

        private void syncReleasedInputs()
        {
            if (parentInputManager == null)
                return;

            var parentState = parentInputManager.CurrentState;

            if (CurrentState.Mouse.Buttons.HasAnyButtonPressed)
            {
                releasedMouseButtons ??= new List<MouseButton>();
                CurrentState.Mouse.Buttons.CollectReleased(parentState?.Mouse?.Buttons, releasedMouseButtons);

                if (releasedMouseButtons.Count == 1)
                {
                    new MouseButtonInput(releasedMouseButtons[0], false).Apply(CurrentState, this);
                }
                else if (releasedMouseButtons.Count > 1)
                {
                    var entries = new ButtonInputEntry<MouseButton>[releasedMouseButtons.Count];
                    for (int i = 0; i < releasedMouseButtons.Count; i++)
                        entries[i] = new ButtonInputEntry<MouseButton>(releasedMouseButtons[i], false);

                    new MouseButtonInput(entries).Apply(CurrentState, this);
                }

                releasedMouseButtons.Clear();
            }

            if (CurrentState.Keyboard.Keys.HasAnyButtonPressed)
            {
                releasedKeys ??= new List<Key>();
                CurrentState.Keyboard.Keys.CollectReleased(parentState?.Keyboard.Keys, releasedKeys);

                for (int i = 0; i < releasedKeys.Count; i++)
                    new KeyboardKeyInput(releasedKeys[i], false).Apply(CurrentState, this);

                releasedKeys.Clear();
            }

            if (CurrentState.Touch.ActiveSources.HasAnyButtonPressed)
            {
                releasedTouchSources ??= new List<TouchSource>();
                releasedTouches ??= new List<Touch>();
                CurrentState.Touch.CollectDeactivated(parentState?.Touch, releasedTouchSources, releasedTouches);

                if (releasedTouches.Count == 1)
                    new TouchInput(releasedTouches[0], false).Apply(CurrentState, this);
                else if (releasedTouches.Count > 1)
                    new TouchInput(releasedTouches.ToArray(), false).Apply(CurrentState, this);

                releasedTouches.Clear();
            }

            if (CurrentState.Joystick.Buttons.HasAnyButtonPressed)
            {
                releasedJoystickButtons ??= new List<JoystickButton>();
                CurrentState.Joystick.Buttons.CollectReleased(parentState?.Joystick?.Buttons, releasedJoystickButtons);

                for (int i = 0; i < releasedJoystickButtons.Count; i++)
                    new JoystickButtonInput(releasedJoystickButtons[i], false).Apply(CurrentState, this);

                releasedJoystickButtons.Clear();
            }

            if (CurrentState.Midi.Keys.HasAnyButtonPressed)
            {
                releasedMidiKeys ??= new List<MidiKey>();
                CurrentState.Midi.Keys.CollectReleased(parentState?.Midi?.Keys, releasedMidiKeys);

                for (int i = 0; i < releasedMidiKeys.Count; i++)
                {
                    MidiKey key = releasedMidiKeys[i];
                    new MidiKeyInput(key, parentState?.Midi?.Velocities.GetValueOrDefault(key) ?? 0, false).Apply(CurrentState, this);
                }

                releasedMidiKeys.Clear();
            }

            if (CurrentState.Tablet.PenButtons.HasAnyButtonPressed)
            {
                releasedTabletPenButtons ??= new List<TabletPenButton>();
                CurrentState.Tablet.PenButtons.CollectReleased(parentState?.Tablet?.PenButtons, releasedTabletPenButtons);

                for (int i = 0; i < releasedTabletPenButtons.Count; i++)
                    new TabletPenButtonInput(releasedTabletPenButtons[i], false).Apply(CurrentState, this);

                releasedTabletPenButtons.Clear();
            }

            if (CurrentState.Tablet.AuxiliaryButtons.HasAnyButtonPressed)
            {
                releasedTabletAuxiliaryButtons ??= new List<TabletAuxiliaryButton>();
                CurrentState.Tablet.AuxiliaryButtons.CollectReleased(parentState?.Tablet?.AuxiliaryButtons, releasedTabletAuxiliaryButtons);

                for (int i = 0; i < releasedTabletAuxiliaryButtons.Count; i++)
                    new TabletAuxiliaryButtonInput(releasedTabletAuxiliaryButtons[i], false).Apply(CurrentState, this);

                releasedTabletAuxiliaryButtons.Clear();
            }
        }

        private void syncJoystickAxes()
        {
            if (parentInputManager == null)
                return;

            var parentState = parentInputManager.CurrentState;

            // Basically only perform the full state diff if we have found that any axis changed.
            // This avoids unnecessary alloc overhead.
            for (int i = 0; i < JoystickState.MAX_AXES; i++)
            {
                if (parentState?.Joystick?.AxesValues[i] != CurrentState.Joystick.AxesValues[i])
                {
                    new JoystickAxisInput(parentState?.Joystick?.GetAxes() ?? Array.Empty<JoystickAxis>()).Apply(CurrentState, this);
                    break;
                }
            }
        }

        private void syncMousePosition()
        {
            if (parentInputManager == null)
                return;

            var parentMousePosition = parentInputManager.CurrentState.Mouse.Position;

            if (parentMousePosition != CurrentState.Mouse.Position)
                new MousePositionAbsoluteInput { Position = parentMousePosition }.Apply(CurrentState, this);
        }
    }
}

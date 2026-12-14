// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using osu.Framework.Extensions.ListExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osu.Framework.Lists;
using osu.Framework.Logging;
using osuTK;

namespace osu.Framework.Input.Bindings
{
    /// <summary>
    /// Maps input actions to custom action data of type <typeparamref name="T"/>. Use in conjunction with <see cref="Drawable"/>s implementing <see cref="IKeyBindingHandler{T}"/>.
    /// </summary>
    /// <typeparam name="T">The type of the custom action.</typeparam>
    public abstract partial class KeyBindingContainer<T> : KeyBindingContainer
        where T : struct
    {
        private readonly SimultaneousBindingMode simultaneousMode;
        private readonly KeyCombinationMatchingMode matchingMode;

        /// <summary>
        /// Create a new instance.
        /// </summary>
        /// <param name="simultaneousMode">Specify how to deal with multiple matches of <see cref="KeyCombination"/>s and <typeparamref name="T"/>s.</param>
        /// <param name="matchingMode">Specify how to deal with exact <see cref="KeyCombination"/> matches.</param>
        protected KeyBindingContainer(SimultaneousBindingMode simultaneousMode = SimultaneousBindingMode.None, KeyCombinationMatchingMode matchingMode = KeyCombinationMatchingMode.Any)
        {
            RelativeSizeAxes = Axes.Both;

            this.simultaneousMode = simultaneousMode;
            this.matchingMode = matchingMode;
        }

        private readonly List<IKeyBinding> pressedBindings = new List<IKeyBinding>();

        private readonly List<T> pressedActions = new List<T>();

        private readonly HashSet<InputKey> bindingInitiatingKeys = new HashSet<InputKey>();

        /// <summary>
        /// All actions in a currently pressed state.
        /// </summary>
        public SlimReadOnlyListWrapper<T> PressedActions => pressedActions.AsSlimReadOnly();

        private readonly Dictionary<IKeyBinding, List<Drawable>> keyBindingQueues = new Dictionary<IKeyBinding, List<Drawable>>();
        private readonly List<Drawable> queue = new List<Drawable>();
        private readonly HashSet<Drawable> inputQueueLookup = new HashSet<Drawable>();
        private readonly List<Drawable> repeatTargets = new List<Drawable>();
        private readonly List<Drawable> releaseTargetsScratch = new List<Drawable>();
        private List<Drawable> keyRepeatInputQueue;

        /// <summary>
        /// The input queue to be used for processing key bindings. Based on the non-positional <see cref="InputManager.NonPositionalInputQueue"/>.
        /// Can be overridden to change priorities.
        /// </summary>
        protected virtual IEnumerable<Drawable> KeyBindingInputQueue
        {
            get
            {
                queue.Clear();
                BuildNonPositionalInputQueue(queue, false);
                queue.Reverse();

                return queue;
            }
        }

        protected override void Update()
        {
            base.Update();

            // aggressively clear to avoid holding references.
            queue.Clear();
        }

        /// <summary>
        /// Whether this <see cref="KeyBindingContainer"/> should attempt to handle input before any of its children.
        /// </summary>
        protected virtual bool Prioritised => false;

        internal override bool BuildNonPositionalInputQueue(List<Drawable> queue, bool allowBlocking = true)
        {
            if (!base.BuildNonPositionalInputQueue(queue, allowBlocking))
                return false;

            if (Prioritised)
            {
                queue.Remove(this);
                queue.Add(this);
            }

            return true;
        }

        internal override bool BuildPositionalInputQueue(Vector2 screenSpacePos, List<Drawable> queue)
        {
            if (!base.BuildPositionalInputQueue(screenSpacePos, queue))
                return false;

            if (Prioritised)
            {
                queue.Remove(this);
                queue.Add(this);
            }

            return true;
        }

        /// <summary>
        /// All input keys which are currently pressed and have reached this <see cref="KeyBindingContainer"/>.
        /// </summary>
        private readonly List<InputKey> pressedInputKeys = new List<InputKey>();

        protected override bool Handle(UIEvent e)
        {
            var state = e.CurrentState;

            switch (e)
            {
                case MouseDownEvent mouseDown:
                    return handleNewPressed(state, KeyCombination.FromMouseButton(mouseDown.Button));

                case MouseUpEvent mouseUp:
                    handleNewReleased(state, KeyCombination.FromMouseButton(mouseUp.Button));
                    return false;

                case KeyDownEvent keyDown:
                    if (keyDown.Repeat)
                        return handleRepeat(state);
                    else
                        return handleNewPressed(state, KeyCombination.FromKey(keyDown.Key));

                case KeyUpEvent keyUp:
                    handleNewReleased(state, KeyCombination.FromKey(keyUp.Key));
                    return false;

                case JoystickPressEvent joystickPress:
                    return handleNewPressed(state, KeyCombination.FromJoystickButton(joystickPress.Button));

                case JoystickReleaseEvent joystickRelease:
                    handleNewReleased(state, KeyCombination.FromJoystickButton(joystickRelease.Button));
                    return false;

                case MidiDownEvent midiDown:
                    return handleNewPressed(state, KeyCombination.FromMidiKey(midiDown.Key));

                case MidiUpEvent midiUp:
                    handleNewReleased(state, KeyCombination.FromMidiKey(midiUp.Key));
                    return false;

                case TabletPenButtonPressEvent tabletPenButtonPress:
                    return handleNewPressed(state, KeyCombination.FromTabletPenButton(tabletPenButtonPress.Button));

                case TabletPenButtonReleaseEvent tabletPenButtonRelease:
                    handleNewReleased(state, KeyCombination.FromTabletPenButton(tabletPenButtonRelease.Button));
                    return false;

                case TabletAuxiliaryButtonPressEvent tabletAuxiliaryButtonPress:
                    return handleNewPressed(state, KeyCombination.FromTabletAuxiliaryButton(tabletAuxiliaryButtonPress.Button));

                case TabletAuxiliaryButtonReleaseEvent tabletAuxiliaryButtonRelease:
                    handleNewReleased(state, KeyCombination.FromTabletAuxiliaryButton(tabletAuxiliaryButtonRelease.Button));
                    return false;

                case ScrollEvent scroll:
                {
                    var keys = KeyCombination.FromScrollDelta(scroll.ScrollDelta);
                    bool handled = false;

                    foreach (var key in keys)
                    {
                        handled |= handleNewPressed(state, key, scroll.ScrollDelta, scroll.IsPrecise);
                        handleNewReleased(state, key);
                    }

                    return handled;
                }
            }

            return false;
        }

        private bool handleRepeat(InputState state)
        {
            if (!HandleRepeats)
                return false;

            if (pressedActions.Count == 0 || keyRepeatInputQueue == null || keyRepeatInputQueue.Count == 0)
                return false;

            // A simplistic approach to key repeat (that mostly matches OS level implementations) is that the last binding - or action - to
            // trigger is the one and only action to repeat.
            T action = pressedActions[^1];

            inputQueueLookup.Clear();
            IEnumerable<Drawable> inputQueue = KeyBindingInputQueue;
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
            for (int i = 0; i < keyRepeatInputQueue.Count; i++)
            {
                Drawable target = keyRepeatInputQueue[i];
                if (target.IsAlive && target.IsPresent && inputQueueLookup.Remove(target))
                    repeatTargets.Add(target);
            }

            inputQueueLookup.Clear();

            if (repeatTargets.Count == 0)
                return false;

            var pressEvent = new KeyBindingPressEvent<T>(state, action, true);
            bool handled = false;

            for (int i = 0; i < repeatTargets.Count; i++)
            {
                if (triggerKeyBindingEvent(repeatTargets[i], pressEvent))
                {
                    handled = true;
                    break;
                }
            }

            repeatTargets.Clear();
            return handled;
        }

        private readonly List<IKeyBinding> newlyPressed = new List<IKeyBinding>();

        private bool handleNewPressed(InputState state, InputKey newKey, Vector2? scrollDelta = null, bool isPrecise = false)
        {
            if (!pressedInputKeys.Contains(newKey))
                pressedInputKeys.Add(newKey);

            float scrollAmount = getScrollAmount(newKey, scrollDelta);
            ReadOnlySpan<InputKey> pressedKeysSpan = CollectionsMarshal.AsSpan(pressedInputKeys);

            bool handled = false;

            newlyPressed.Clear();

            if (KeyBindings != null)
            {
                if (KeyBindings is IReadOnlyList<IKeyBinding> keyBindingsList)
                {
                    for (int i = 0; i < keyBindingsList.Count; i++)
                    {
                        IKeyBinding binding = keyBindingsList[i];
                        if (shouldTriggerPressedBinding(binding, pressedKeysSpan, state))
                            newlyPressed.Add(binding);
                    }
                }
                else
                {
                    foreach (IKeyBinding binding in KeyBindings)
                    {
                        if (shouldTriggerPressedBinding(binding, pressedKeysSpan, state))
                            newlyPressed.Add(binding);
                    }
                }
            }

            if (KeyCombination.IsModifierKey(newKey))
            {
                // if the current key pressed was a modifier, only handle modifier-only bindings.
                for (int i = 0; i < newlyPressed.Count; i++)
                {
                    if (!allModifierKeys(newlyPressed[i].KeyCombination.Keys))
                        newlyPressed.RemoveAt(i--);
                }
            }

            // we want to always handle bindings with more keys before bindings with less.
            newlyPressed.Sort(static (a, b) => b.KeyCombination.Keys.Length.CompareTo(a.KeyCombination.Keys.Length));

            pressedBindings.AddRange(newlyPressed);

            // exact matching may result in no pressed (new or old) bindings, in which case we want to trigger releases for existing actions
            if (simultaneousMode == SimultaneousBindingMode.None && (matchingMode == KeyCombinationMatchingMode.Exact || matchingMode == KeyCombinationMatchingMode.Modifiers))
            {
                // only want to release pressed actions if no existing bindings would still remain pressed
                if (pressedBindings.Count > 0 && !anyBindingStillPressed(pressedKeysSpan, state))
                    releasePressedActions(state);
            }

            for (int i = 0; i < newlyPressed.Count; i++)
            {
                IKeyBinding newBinding = newlyPressed[i];

                // we handled a new binding and there is an existing one. if we don't want concurrency, let's propagate a released event.
                if (simultaneousMode == SimultaneousBindingMode.None)
                    releasePressedActions(state);

                List<Drawable> inputQueue = getInputQueue(newBinding, true);
                Drawable handledBy = PropagatePressed(inputQueue, state, newBinding.GetAction<T>(), scrollAmount, isPrecise);

                if (handledBy != null)
                {
                    ImmutableArray<InputKey> keys = newBinding.KeyCombination.Keys;
                    if (hasModifierKey(keys))
                    {
                        foreach (var key in keys)
                        {
                            if (!KeyCombination.IsModifierKey(key))
                                bindingInitiatingKeys.Add(key);
                        }
                    }

                    // only drawables up to the one that handled the press should handle the release, so remove all subsequent drawables from the queue (for future use).
                    int count = inputQueue.IndexOf(handledBy) + 1;
                    inputQueue.RemoveRange(count, inputQueue.Count - count);

                    handled = true;
                }

                keyRepeatInputQueue = inputQueue;

                // we only want to handle the first valid binding (the one with the most keys) in non-simultaneous mode.
                if (simultaneousMode == SimultaneousBindingMode.None && handled)
                    break;
            }

            return handled;
        }

        private bool shouldTriggerPressedBinding(IKeyBinding binding, ReadOnlySpan<InputKey> pressedKeysSpan, InputState state)
        {
            if (pressedBindings.Contains(binding))
                return false;

            // Don't allow a binding to fire if any of its non-modifier keys were
            // already consumed by a previous binding that hasn't been fully released yet.
            if (bindingInitiatingKeys.Count > 0 && hasConsumedInitiatingKey(binding.KeyCombination.Keys))
                return false;

            return binding.KeyCombination.IsPressed(pressedKeysSpan, state, matchingMode);
        }

        private bool hasConsumedInitiatingKey(ImmutableArray<InputKey> keys)
        {
            foreach (var key in keys)
            {
                if (!KeyCombination.IsModifierKey(key) && bindingInitiatingKeys.Contains(key))
                    return true;
            }

            return false;
        }

        private static bool allModifierKeys(ImmutableArray<InputKey> keys)
        {
            foreach (var key in keys)
            {
                if (!KeyCombination.IsModifierKey(key))
                    return false;
            }

            return true;
        }

        private static bool hasModifierKey(ImmutableArray<InputKey> keys)
        {
            foreach (var key in keys)
            {
                if (KeyCombination.IsModifierKey(key))
                    return true;
            }

            return false;
        }

        private bool anyBindingStillPressed(ReadOnlySpan<InputKey> pressedKeysSpan, InputState state)
        {
            for (int i = 0; i < pressedBindings.Count; i++)
            {
                if (pressedBindings[i].KeyCombination.IsPressed(pressedKeysSpan, state, matchingMode))
                    return true;
            }

            return false;
        }

        private static float getScrollAmount(InputKey newKey, Vector2? scrollDelta)
        {
            switch (newKey)
            {
                case InputKey.MouseWheelUp:
                    return scrollDelta?.Y ?? 0;

                case InputKey.MouseWheelDown:
                    return -(scrollDelta?.Y ?? 0);

                case InputKey.MouseWheelRight:
                    return scrollDelta?.X ?? 0;

                case InputKey.MouseWheelLeft:
                    return -(scrollDelta?.X ?? 0);

                default:
                    return 0;
            }
        }

        protected virtual Drawable PropagatePressed(IEnumerable<Drawable> drawables, InputState state, T pressed, float scrollAmount = 0, bool isPrecise = false, bool repeat = false)
        {
            Drawable handled = null;

            // only handle if we are a new non-pressed action (or a concurrency mode that supports multiple simultaneous triggers).
            if (simultaneousMode == SimultaneousBindingMode.All || !pressedActions.Contains(pressed))
            {
                pressedActions.Add(pressed);

                if (scrollAmount != 0)
                    handled = triggerFirst(drawables, new KeyBindingScrollEvent<T>(state, pressed, scrollAmount, isPrecise));

                if (handled == null)
                    handled = triggerFirst(drawables, new KeyBindingPressEvent<T>(state, pressed, repeat));
            }

            if (handled != null)
                Logger.Log($"Pressed ({pressed}) handled by {handled}.", LoggingTarget.Runtime, LogLevel.Debug);

            return handled;
        }

        private Drawable triggerFirst(IEnumerable<Drawable> drawables, KeyBindingEvent<T> e)
        {
            if (drawables is IReadOnlyList<Drawable> drawableList)
            {
                for (int i = 0; i < drawableList.Count; i++)
                {
                    Drawable target = drawableList[i];
                    if (triggerKeyBindingEvent(target, e))
                        return target;
                }
            }
            else
            {
                foreach (Drawable target in drawables)
                {
                    if (triggerKeyBindingEvent(target, e))
                        return target;
                }
            }

            return null;
        }

        /// <summary>
        /// Releases all pressed actions.
        /// Note that the relevant key bindings remain in a pressed state by the user and are not released by this method.
        /// </summary>
        private void releasePressedActions(InputState state)
        {
            for (int i = 0; i < pressedActions.Count; i++)
            {
                T action = pressedActions[i];
                var releaseEvent = new KeyBindingReleaseEvent<T>(state, action);

                foreach (var kvp in keyBindingQueues)
                {
                    if (!EqualityComparer<T>.Default.Equals(kvp.Key.GetAction<T>(), action))
                        continue;

                    List<Drawable> targets = kvp.Value;
                    for (int j = 0; j < targets.Count; j++)
                        triggerKeyBindingEvent(targets[j], releaseEvent);
                }
            }

            pressedActions.Clear();
        }

        private void handleNewReleased(InputState state, InputKey releasedKey)
        {
            pressedInputKeys.Remove(releasedKey);
            bindingInitiatingKeys.Remove(releasedKey);

            if (pressedBindings.Count == 0)
                return;

            for (int i = 0; i < pressedBindings.Count; i++)
            {
                var binding = pressedBindings[i];

                if (pressedInputKeys.Count == 0 || !binding.KeyCombination.IsPressed(CollectionsMarshal.AsSpan(pressedInputKeys), state, KeyCombinationMatchingMode.Any))
                {
                    pressedBindings.RemoveAt(i--);

                    List<Drawable> bindingQueue = getInputQueue(binding);
                    releaseTargetsScratch.Clear();

                    for (int j = 0; j < bindingQueue.Count; j++)
                    {
                        Drawable target = bindingQueue[j];
                        if (target.IsRootedAt(this))
                            releaseTargetsScratch.Add(target);
                    }

                    PropagateReleased(releaseTargetsScratch, state, binding.GetAction<T>());
                    releaseTargetsScratch.Clear();
                    bindingQueue.Clear();
                }
            }
        }

        protected virtual void PropagateReleased(IEnumerable<Drawable> drawables, InputState state, T released)
        {
            // we either want multiple release events due to the simultaneous mode, or we only want one when we
            // - were pressed (as an action)
            // - are the last pressed binding with this action
            if (simultaneousMode == SimultaneousBindingMode.All || (pressedActions.Contains(released) && !hasPressedBindingForAction(released)))
            {
                var releaseEvent = new KeyBindingReleaseEvent<T>(state, released);

                if (drawables is IReadOnlyList<Drawable> drawableList)
                {
                    for (int i = 0; i < drawableList.Count; i++)
                    {
                        Drawable target = drawableList[i];
                        if (target is IKeyBindingHandler<T>)
                            triggerKeyBindingEvent(target, releaseEvent);
                    }
                }
                else
                {
                    foreach (Drawable target in drawables)
                    {
                        if (target is IKeyBindingHandler<T>)
                            triggerKeyBindingEvent(target, releaseEvent);
                    }
                }

                pressedActions.Remove(released);
            }
        }

        private bool hasPressedBindingForAction(T action)
        {
            for (int i = 0; i < pressedBindings.Count; i++)
            {
                if (EqualityComparer<T>.Default.Equals(pressedBindings[i].GetAction<T>(), action))
                    return true;
            }

            return false;
        }

        public void TriggerReleased(T released) => PropagateReleased(KeyBindingInputQueue, GetContainingInputManager()?.CurrentState ?? new InputState(), released);

        public Drawable TriggerPressed(T pressed)
        {
            var state = GetContainingInputManager()?.CurrentState ?? new InputState();

            if (simultaneousMode == SimultaneousBindingMode.None)
                releasePressedActions(state);

            return PropagatePressed(KeyBindingInputQueue, state, pressed);
        }

        private List<Drawable> getInputQueue(IKeyBinding binding, bool rebuildIfEmpty = false)
        {
            if (!keyBindingQueues.TryGetValue(binding, out List<Drawable> currentQueue))
            {
                currentQueue = new List<Drawable>();
                keyBindingQueues.Add(binding, currentQueue);
            }

            if (rebuildIfEmpty && currentQueue.Count == 0)
            {
                IEnumerable<Drawable> inputQueue = KeyBindingInputQueue;
                if (inputQueue is IReadOnlyList<Drawable> inputQueueList)
                {
                    for (int i = 0; i < inputQueueList.Count; i++)
                        currentQueue.Add(inputQueueList[i]);
                }
                else
                {
                    currentQueue.AddRange(inputQueue);
                }
            }

            return currentQueue;
        }

        private bool triggerKeyBindingEvent(IDrawable drawable, KeyBindingEvent<T> e)
        {
            e.Target = (Drawable)drawable;

            switch (e)
            {
                case KeyBindingPressEvent<T> press:
                    return (drawable as IKeyBindingHandler<T>)?.OnPressed(press) ?? false;

                case KeyBindingReleaseEvent<T> release:
                    (drawable as IKeyBindingHandler<T>)?.OnReleased(release);
                    return false;

                case KeyBindingScrollEvent<T> scroll:
                    return (drawable as IScrollBindingHandler<T>)?.OnScroll(scroll) ?? false;

                default:
                    throw new ArgumentException($"Invalid event type: {e.GetType()}", nameof(e));
            }
        }
    }

    /// <summary>
    /// Maps input actions to custom action data.
    /// </summary>
    public abstract partial class KeyBindingContainer : Container
    {
        protected IEnumerable<IKeyBinding> KeyBindings;

        public abstract IEnumerable<IKeyBinding> DefaultKeyBindings { get; }

        /// <summary>
        /// Whether key repeat events should be sent. Defaults to <c>true</c>.
        /// </summary>
        /// <remarks>
        /// Key repeats will invoke actions at the same rates as <see cref="Drawable.OnKeyDown"/> events.
        /// Disabling this is recommended if you either don't require key repeats (quite often applicable to gameplay input),
        /// or want a custom repeat rate.
        /// </remarks>
        protected virtual bool HandleRepeats => true;

        protected override void LoadComplete()
        {
            base.LoadComplete();
            ReloadMappings();
        }

        protected virtual void ReloadMappings()
        {
            KeyBindings = DefaultKeyBindings;
        }
    }

    public enum SimultaneousBindingMode
    {
        /// <summary>
        /// One action can be in a pressed state at once.
        /// If a new matching binding is encountered, any existing binding is first released.
        /// </summary>
        None,

        /// <summary>
        /// Unique actions are allowed to be pressed at the same time. There may therefore be more than one action in an actuated state at once.
        /// If one action has multiple bindings, only the first will trigger an <see cref="IKeyBindingHandler{T}.OnPressed"/>.
        /// The last binding to be released will trigger an <see cref="IKeyBindingHandler{T}.OnReleased"/>.
        /// </summary>
        Unique,

        /// <summary>
        /// Unique actions are allowed to be pressed at the same time, as well as multiple times from different bindings. There may therefore be
        /// more than one action in an pressed state at once, as well as multiple consecutive <see cref="IKeyBindingHandler{T}.OnPressed"/> events
        /// for a single action (followed by an eventual balancing number of <see cref="IKeyBindingHandler{T}.OnReleased"/> events).
        /// </summary>
        All,
    }
}

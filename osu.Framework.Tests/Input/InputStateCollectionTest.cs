// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Input;
using osu.Framework.Input.StateChanges;
using osu.Framework.Input.StateChanges.Events;
using osu.Framework.Input.States;
using osuTK;
using osuTK.Input;

namespace osu.Framework.Tests.Input
{
    [TestFixture]
    public class InputStateCollectionTest
    {
        [Test]
        public void TestButtonStatesCollectReleased()
        {
            var local = new ButtonStates<Key>();
            var parent = new ButtonStates<Key>();
            var released = new List<Key> { Key.F1 };

            // Empty local returns empty and clears pre-existing output items.
            local.CollectReleased(parent, released);
            Assert.That(released, Is.Empty);

            local.SetPressed(Key.Z, true);
            local.SetPressed(Key.X, true);

            // Still held in parent -> nothing released.
            parent.SetPressed(Key.Z, true);
            parent.SetPressed(Key.X, true);
            parent.SetPressed(Key.C, true);
            local.CollectReleased(parent, released);
            Assert.That(released, Is.Empty);

            // Partial release in parent -> only X collected.
            parent.SetPressed(Key.X, false);
            local.CollectReleased(parent, released);
            Assert.That(released, Is.EquivalentTo(new[] { Key.X }));

            // Null or empty current state -> all local buttons collected.
            local.CollectReleased(null, released);
            Assert.That(released, Is.EquivalentTo(new[] { Key.Z, Key.X }));

            local.CollectReleased(new ButtonStates<Key>(), released);
            Assert.That(released, Is.EquivalentTo(new[] { Key.Z, Key.X }));
        }

        [Test]
        public void TestButtonStatesEnumerateDifferenceBoundaries()
        {
            var a = new ButtonStates<MouseButton>();
            var b = new ButtonStates<MouseButton>();

            var emptyDiff = a.EnumerateDifference(b);
            Assert.That(emptyDiff.Pressed, Is.Empty);
            Assert.That(emptyDiff.Released, Is.Empty);

            a.SetPressed(MouseButton.Left, true);
            var pressedOnly = a.EnumerateDifference(b);
            Assert.That(pressedOnly.Pressed, Is.EquivalentTo(new[] { MouseButton.Left }));
            Assert.That(pressedOnly.Released, Is.Empty);

            b.SetPressed(MouseButton.Left, true);
            var equalDiff = a.EnumerateDifference(b);
            Assert.That(equalDiff.Pressed, Is.Empty);
            Assert.That(equalDiff.Released, Is.Empty);

            b.SetPressed(MouseButton.Right, true);
            a.SetPressed(MouseButton.Middle, true);
            var mixedDiff = a.EnumerateDifference(b);
            Assert.That(mixedDiff.Pressed, Is.EquivalentTo(new[] { MouseButton.Middle }));
            Assert.That(mixedDiff.Released, Is.EquivalentTo(new[] { MouseButton.Right }));

            var releasedOnly = new ButtonStates<MouseButton>().EnumerateDifference(b);
            Assert.That(releasedOnly.Pressed, Is.Empty);
            Assert.That(releasedOnly.Released, Is.EquivalentTo(new[] { MouseButton.Left, MouseButton.Right }));
        }

        [Test]
        public void TestTouchStateCollectDeactivated()
        {
            var local = new TouchState();
            var parent = new TouchState();
            var sourcesScratch = new List<TouchSource> { TouchSource.Touch5 };
            var deactivated = new List<Touch> { new Touch(TouchSource.Touch5, Vector2.Zero) };

            local.CollectDeactivated(parent, sourcesScratch, deactivated);
            Assert.That(deactivated, Is.Empty);

            local.ActiveSources.SetPressed(TouchSource.Touch1, true);
            local.TouchPositions[(int)TouchSource.Touch1] = new Vector2(10, 20);
            local.ActiveSources.SetPressed(TouchSource.Touch2, true);
            local.TouchPositions[(int)TouchSource.Touch2] = new Vector2(30, 40);

            parent.ActiveSources.SetPressed(TouchSource.Touch1, true);

            local.CollectDeactivated(parent, sourcesScratch, deactivated);
            Assert.That(sourcesScratch, Is.Empty);
            Assert.That(deactivated, Is.EqualTo(new[] { new Touch(TouchSource.Touch2, new Vector2(30, 40)) }));

            local.CollectDeactivated(null, sourcesScratch, deactivated);
            Assert.That(sourcesScratch, Is.Empty);
            Assert.That(deactivated, Is.EquivalentTo(new[]
            {
                new Touch(TouchSource.Touch1, new Vector2(10, 20)),
                new Touch(TouchSource.Touch2, new Vector2(30, 40)),
            }));
        }

        [Test]
        public void TestTouchInputSingleAndMultipleApplyAndLazyTouches()
        {
            var state = new InputState();
            var handler = new RecordingHandler();

            var single = new Touch(TouchSource.Touch1, new Vector2(5, 10));
            var activateInput = new TouchInput(single, true);
            Assert.That(activateInput.Touches.ToArray(), Is.EqualTo(new[] { single }));

            activateInput.Apply(state, handler);
            Assert.That(state.Touch.IsActive(TouchSource.Touch1), Is.True);
            Assert.That(state.Touch.GetTouchPosition(TouchSource.Touch1), Is.EqualTo(new Vector2(5, 10)));
            Assert.That(handler.Events.Count, Is.EqualTo(1));

            var moved = new Touch(TouchSource.Touch1, new Vector2(15, 25));
            new TouchInput(moved, true).Apply(state, handler);
            Assert.That(handler.Events.Count, Is.EqualTo(2));
            var moveEvt = (TouchStateChangeEvent)handler.Events[^1];
            Assert.That(moveEvt.IsActive, Is.Null);
            Assert.That(moveEvt.LastPosition, Is.EqualTo(new Vector2(5, 10)));

            var multi = new[]
            {
                new Touch(TouchSource.Touch1, new Vector2(15, 25)),
                new Touch(TouchSource.Touch3, new Vector2(50, 60)),
            };
            new TouchInput(multi, true).Apply(state, handler);
            Assert.That(state.Touch.IsActive(TouchSource.Touch3), Is.True);

            new TouchInput(multi.AsEnumerable().Select(t => t), false).Apply(state, handler);
            Assert.That(state.Touch.IsActive(TouchSource.Touch1), Is.False);
            Assert.That(state.Touch.IsActive(TouchSource.Touch3), Is.False);
        }

        private class RecordingHandler : IInputStateChangeHandler
        {
            public readonly List<InputStateChangeEvent> Events = new List<InputStateChangeEvent>();

            public void HandleInputStateChange(InputStateChangeEvent inputStateChange) => Events.Add(inputStateChange);
        }
    }
}

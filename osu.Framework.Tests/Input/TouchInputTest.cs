// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input;
using osu.Framework.Input.Events;
using osu.Framework.Testing;
using osuTK;

namespace osu.Framework.Tests.Input
{
    [HeadlessTest]
    public partial class TouchInputTest : ManualInputManagerTestScene
    {
        /// <summary>
        /// Tests that a drawable whose parent is removed from the hierarchy (or is otherwise removed from the input queues) does not receive an OnDragStart() event.
        /// </summary>
        [Test]
        public void TestNoLongerValidChildDrawableDoesNotReceiveTouchMove()
        {
            InputReceptor receptor = null;
            Container receptorParent = null;
            Vector2 lastPosition = Vector2.Zero;

            AddStep("create hierarchy", () =>
            {
                Children = new Drawable[]
                {
                    receptorParent = new Container
                    {
                        Children = new Drawable[]
                        {
                            receptor = new InputReceptor { Size = new Vector2(100) }
                        }
                    }
                };
            });

            AddStep("begin touch on receptor", () =>
            {
                lastPosition = receptor.ToScreenSpace(receptor.LayoutRectangle.Centre);
                InputManager.BeginTouch(new Touch(TouchSource.Touch1, lastPosition));
            });

            AddStep("remove receptor parent", () => Remove(receptorParent, true));

            AddStep("move touch", () => InputManager.MoveTouchTo(new Touch(TouchSource.Touch1, lastPosition + new Vector2(10))));
            AddAssert("receptor did not receive touch move", () => !receptor.TouchMoveReceived);
        }

        [Test]
        public void TestTouchMoveAndPassThroughReleaseSync()
        {
            PassThroughInputManager passThrough = null;
            InputReceptor receptor = null;
            Vector2 startPosition = Vector2.Zero;

            AddStep("create hierarchy", () =>
            {
                Child = passThrough = new PassThroughInputManager
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = receptor = new InputReceptor { Size = new Vector2(200) }
                };
            });

            AddStep("begin two touches", () =>
            {
                startPosition = receptor.ToScreenSpace(receptor.LayoutRectangle.Centre);
                InputManager.BeginTouch(new Touch(TouchSource.Touch1, startPosition));
                InputManager.BeginTouch(new Touch(TouchSource.Touch2, startPosition + new Vector2(5)));
            });

            AddStep("move first touch", () => InputManager.MoveTouchTo(new Touch(TouchSource.Touch1, startPosition + new Vector2(15))));

            AddAssert("touch move received and both touches active in pass-through", () =>
                receptor.TouchMoveReceived
                && passThrough.CurrentState.Touch.IsActive(TouchSource.Touch1)
                && passThrough.CurrentState.Touch.IsActive(TouchSource.Touch2));

            AddStep("detach pass-through and release touches on parent", () =>
            {
                passThrough.UseParentInput = false;
                InputManager.EndTouch(new Touch(TouchSource.Touch1, startPosition + new Vector2(15)));
                InputManager.EndTouch(new Touch(TouchSource.Touch2, startPosition + new Vector2(5)));
            });

            AddStep("re-enable pass-through sync", () => passThrough.UseParentInput = true);

            AddAssert("both deactivated touches synced as released", () =>
                !passThrough.CurrentState.Touch.IsActive(TouchSource.Touch1)
                && !passThrough.CurrentState.Touch.IsActive(TouchSource.Touch2));
        }

        private partial class InputReceptor : Box
        {
            public bool TouchMoveReceived { get; set; }

            protected override bool OnTouchDown(TouchDownEvent e) => true;

            protected override void OnTouchMove(TouchMoveEvent e)
            {
                TouchMoveReceived = true;
            }
        }
    }
}

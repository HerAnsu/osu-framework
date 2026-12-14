// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Testing;
using osuTK;
using osuTK.Input;

namespace osu.Framework.Tests.Input
{
    [HeadlessTest]
    public partial class MouseInputTest : ManualInputManagerTestScene
    {
        /// <summary>
        /// Tests that a drawable that is removed from the hierarchy (or is otherwise removed from the input queues) does not receive an OnClick() event on mouse up.
        /// </summary>
        [Test]
        public void TestNoLongerValidDrawableDoesNotReceiveClick()
        {
            var receptors = new InputReceptor[2];

            AddStep("create hierarchy", () =>
            {
                Children = new Drawable[]
                {
                    receptors[0] = new InputReceptor { Size = new Vector2(100) },
                    receptors[1] = new InputReceptor { Size = new Vector2(100) }
                };
            });

            AddStep("move mouse to receptors", () => InputManager.MoveMouseTo(receptors[0]));
            AddStep("press button", () => InputManager.PressButton(MouseButton.Left));

            AddStep("remove receptor 0", () => Remove(receptors[0], true));

            AddStep("release button", () => InputManager.ReleaseButton(MouseButton.Left));
            AddAssert("receptor 0 did not receive click", () => !receptors[0].ClickReceived);
        }

        /// <summary>
        /// Tests that a drawable that is removed and re-added to the hierarchy still receives an OnClick() event.
        /// </summary>
        [Test]
        public void TestReValidatedDrawableReceivesClick()
        {
            var receptors = new InputReceptor[2];

            AddStep("create hierarchy", () =>
            {
                Children = new Drawable[]
                {
                    receptors[0] = new InputReceptor { Size = new Vector2(100) },
                    receptors[1] = new InputReceptor { Size = new Vector2(100) }
                };
            });

            AddStep("move mouse to receptors", () => InputManager.MoveMouseTo(receptors[0]));
            AddStep("press button", () => InputManager.PressButton(MouseButton.Left));

            AddStep("remove receptor 0", () => Remove(receptors[0], false));
            AddStep("add back receptor 0", () => Add(receptors[0]));

            AddStep("release button", () => InputManager.ReleaseButton(MouseButton.Left));
            AddAssert("receptor 0 received click", () => receptors[0].ClickReceived);
        }

        /// <summary>
        /// Tests that a drawable that is removed from the hierarchy (or is otherwise removed from the input queues) does not receive an OnDoubleClick() event.
        /// </summary>
        [Test]
        public void TestNoLongerValidDrawableDoesNotReceiveDoubleClick()
        {
            InputReceptor receptor = null;

            AddStep("create hierarchy", () =>
            {
                Child = receptor = new InputReceptor
                {
                    Size = new Vector2(100),
                    Click = () => true
                };
            });

            AddStep("move mouse to receptor", () => InputManager.MoveMouseTo(receptor));
            AddStep("click", () => InputManager.Click(MouseButton.Left));

            AddStep("remove receptor and double click", () =>
            {
                Remove(receptor, true); // Test correctness can be asserted by removing this line and ensuring the test fails
                InputManager.Click(MouseButton.Left); // Done immediately after due to double clicks being frame-dependent (timing)
            });

            AddAssert("receptor did not receive double click", () => !receptor.DoubleClickReceived);
        }

        /// <summary>
        /// Tests that a drawable whose parent is removed from the hierarchy (or is otherwise removed from the input queues) does not receive an OnDragStart() event.
        /// </summary>
        [Test]
        public void TestNoLongerValidChildDrawableDoesNotReceiveDragStart()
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

            AddStep("move mouse to receptor", () =>
            {
                lastPosition = receptor.ToScreenSpace(receptor.LayoutRectangle.Centre);
                InputManager.MoveMouseTo(lastPosition);
            });
            AddStep("press button", () => InputManager.PressButton(MouseButton.Left));

            AddStep("remove receptor parent", () => Remove(receptorParent, true));

            AddStep("drag mouse", () => InputManager.MoveMouseTo(lastPosition + new Vector2(10)));
            AddAssert("receptor did not receive drag start", () => !receptor.DragStartReceived);
        }

        /// <summary>
        /// Tests that deferring hover updates across consecutive mouse moves still delivers every move event
        /// and updates hover state before a subsequent mouse press in the same frame.
        /// </summary>
        [Test]
        public void TestMultipleMovesAndPressInSameFrame()
        {
            InputReceptor receptor = null;
            bool hoveredDuringMouseDown = false;
            int hoverCount = 0;
            int mouseMoveCount = 0;

            AddStep("create receptor", () =>
            {
                Child = receptor = new InputReceptor
                {
                    Size = new Vector2(100),
                    OnHoverAction = () => hoverCount++,
                    OnMouseMoveAction = () => mouseMoveCount++,
                    OnMouseDownAction = r => hoveredDuringMouseDown = r.IsHovered,
                };
            });

            AddStep("move outside then inside and press in one step", () =>
            {
                Vector2 inside = receptor.ToScreenSpace(receptor.LayoutRectangle.Centre);
                InputManager.MoveMouseTo(inside + new Vector2(200));
                InputManager.MoveMouseTo(inside + new Vector2(210));
                InputManager.MoveMouseTo(inside + new Vector2(10));
                InputManager.MoveMouseTo(inside);
                InputManager.PressButton(MouseButton.Left);
            });

            AddAssert("every move inside receptor received", () => mouseMoveCount == 2);
            AddAssert("hover flushed once before press", () => hoveredDuringMouseDown && hoverCount == 1 && receptor.IsHovered);
        }

        [Test]
        public void TestLazyClickSkipsReceptorMovedDuringPropagation()
        {
            InputReceptor front = null;
            InputReceptor back = null;

            AddStep("create overlapping receptors", () =>
            {
                Children = new Drawable[]
                {
                    back = new InputReceptor { Size = new Vector2(100) },
                    front = new InputReceptor
                    {
                        Size = new Vector2(100),
                        Click = () =>
                        {
                            // Moving back outside the cursor before click finishes must prevent it from receiving the click.
                            back.Position = new Vector2(500);
                            return false;
                        }
                    }
                };
            });

            AddStep("click on front", () =>
            {
                InputManager.MoveMouseTo(front);
                InputManager.Click(MouseButton.Left);
            });

            AddAssert("front clicked and back skipped", () => front.ClickReceived && !back.ClickReceived);
        }

        [Test]
        public void TestDragAndStationaryHoverStillDelivered()
        {
            InputReceptor receptor = null;

            AddStep("create receptor off cursor", () =>
            {
                Child = receptor = new InputReceptor
                {
                    Position = new Vector2(250),
                    Size = new Vector2(100),
                };
            });

            AddStep("place mouse over future receptor centre", () => InputManager.MoveMouseTo(receptor.ToScreenSpace(receptor.LayoutRectangle.Centre) - new Vector2(250)));
            AddAssert("receptor not hovered yet", () => !receptor.IsHovered);

            AddStep("move receptor under stationary cursor", () => receptor.Position = Vector2.Zero);
            AddAssert("stationary hover detected", () => receptor.IsHovered);

            AddStep("drag across receptor and release", () =>
            {
                Vector2 start = receptor.ToScreenSpace(receptor.LayoutRectangle.Centre);
                InputManager.MoveMouseTo(start);
                InputManager.PressButton(MouseButton.Left);
                InputManager.MoveMouseTo(start + new Vector2(20));
                InputManager.MoveMouseTo(start + new Vector2(40));
                InputManager.ReleaseButton(MouseButton.Left);
            });

            AddAssert("drag start, moves, and end received", () => receptor.DragStartReceived && receptor.DragCount == 2 && receptor.DragEndReceived);
        }

        private partial class InputReceptor : Box
        {
            public bool ClickReceived { get; set; }
            public bool DoubleClickReceived { get; set; }
            public bool DragStartReceived { get; set; }
            public int DragCount { get; set; }
            public bool DragEndReceived { get; set; }

            public Func<bool> Click;
            public Action OnHoverAction;
            public Action OnMouseMoveAction;
            public Action<InputReceptor> OnMouseDownAction;

            protected override bool OnHover(HoverEvent e)
            {
                OnHoverAction?.Invoke();
                return base.OnHover(e);
            }

            protected override bool OnMouseMove(MouseMoveEvent e)
            {
                OnMouseMoveAction?.Invoke();
                return base.OnMouseMove(e);
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                OnMouseDownAction?.Invoke(this);
                return base.OnMouseDown(e);
            }

            protected override bool OnClick(ClickEvent e)
            {
                ClickReceived = true;
                return Click?.Invoke() ?? false;
            }

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                DoubleClickReceived = true;
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                DragStartReceived = true;
                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                DragCount++;
                base.OnDrag(e);
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
                DragEndReceived = true;
                base.OnDragEnd(e);
            }
        }
    }
}

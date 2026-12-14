// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System.Collections.Generic;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Testing;
using osuTK;
using osuTK.Input;

namespace osu.Framework.Tests.Input
{
    [HeadlessTest]
    public partial class KeyBindingInputTest : ManualInputManagerTestScene
    {
        /// <summary>
        /// Tests that if the current input queue is changed, drawables that originally handled <see cref="IKeyBindingHandler{T}.OnPressed"/>
        /// will receive a corresponding <see cref="IKeyBindingHandler{T}.OnReleased"/> event.
        /// </summary>
        [Test]
        public void TestReleaseAlwaysPressedToOriginalTargets()
        {
            InputReceptor receptorBelow = null;
            InputReceptor receptorAbove = null;

            AddStep("setup", () =>
            {
                Child = new TestKeyBindingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        receptorBelow = new InputReceptor(true)
                        {
                            Size = new Vector2(100),
                        },
                        receptorAbove = new InputReceptor(false)
                        {
                            Size = new Vector2(100),
                            Position = new Vector2(100),
                        }
                    }
                };
            });

            // Input is positional

            AddStep("move mouse to receptorBelow", () => InputManager.MoveMouseTo(receptorBelow));
            AddStep("press keybind1", () => InputManager.PressKey(Key.Up));
            AddAssert("receptorBelow received press", () => receptorBelow.PressedReceived);

            AddStep("move mouse to receptorAbove", () => InputManager.MoveMouseTo(receptorAbove));
            AddStep("release keybind1", () => InputManager.ReleaseKey(Key.Up));
            AddAssert("receptorBelow received release", () => receptorBelow.ReleasedReceived);
        }

        [Test]
        public void TestPassThroughReleaseSyncWhenParentReleasesHeldKey()
        {
            PassThroughInputManager passThrough = null;
            InputReceptor receptor = null;

            AddStep("setup", () =>
            {
                Child = passThrough = new PassThroughInputManager
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new TestKeyBindingContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = receptor = new InputReceptor(true) { Size = new Vector2(100) }
                    }
                };
            });

            AddStep("move mouse and press Up and Down", () =>
            {
                InputManager.MoveMouseTo(receptor);
                InputManager.PressKey(Key.Up);
                InputManager.PressKey(Key.Down);
            });

            AddAssert("both keys synced to pass-through and pressed", () =>
                receptor.PressedReceived
                && passThrough.CurrentState.Keyboard.Keys.IsPressed(Key.Up)
                && passThrough.CurrentState.Keyboard.Keys.IsPressed(Key.Down));

            AddStep("release Up while pass-through temporarily ignores parent", () =>
            {
                passThrough.UseParentInput = false;
                InputManager.ReleaseKey(Key.Up);
                passThrough.UseParentInput = true;
            });

            AddAssert("Up released while Down remains pressed", () =>
                receptor.ReleasedReceived
                && !passThrough.CurrentState.Keyboard.Keys.IsPressed(Key.Up)
                && passThrough.CurrentState.Keyboard.Keys.IsPressed(Key.Down));

            AddStep("release Down", () => InputManager.ReleaseKey(Key.Down));
        }

        [Test]
        public void TestPassThroughSyncsMultipleKeysAndMouseButtons()
        {
            PassThroughInputManager passThrough = null;
            InputReceptor receptor = null;

            AddStep("setup", () =>
            {
                Child = passThrough = new PassThroughInputManager
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new TestKeyBindingContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = receptor = new InputReceptor(true) { Size = new Vector2(100) }
                    }
                };
            });

            AddStep("press multiple keys and mouse buttons", () =>
            {
                InputManager.MoveMouseTo(receptor);
                InputManager.PressKey(Key.Up);
                InputManager.PressKey(Key.Down);
                InputManager.PressButton(MouseButton.Left);
                InputManager.PressButton(MouseButton.Right);
            });

            AddStep("release all on parent while pass-through ignores parent", () =>
            {
                passThrough.UseParentInput = false;
                InputManager.ReleaseKey(Key.Up);
                InputManager.ReleaseKey(Key.Down);
                InputManager.ReleaseButton(MouseButton.Left);
                InputManager.ReleaseButton(MouseButton.Right);
                passThrough.UseParentInput = true;
            });

            AddAssert("all keys and mouse buttons synced as released", () =>
                !passThrough.CurrentState.Keyboard.Keys.IsPressed(Key.Up)
                && !passThrough.CurrentState.Keyboard.Keys.IsPressed(Key.Down)
                && !passThrough.CurrentState.Mouse.IsPressed(MouseButton.Left)
                && !passThrough.CurrentState.Mouse.IsPressed(MouseButton.Right));
        }

        [Test]
        public void TestNonSimultaneousAndModifierInitiatingKeyConsumption()
        {
            var pressed = new List<ChordAction>();
            var released = new List<ChordAction>();

            AddStep("setup", () =>
            {
                Child = new ChordKeyBindingContainer(pressed, released)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new ChordReceptor(pressed, released) { Size = new Vector2(100) }
                };
            });

            AddStep("press Ctrl+A", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.PressKey(Key.A);
            });

            AddAssert("CtrlA fired", () => pressed, () => Is.EqualTo(new[] { ChordAction.CtrlA }));

            AddStep("release Ctrl while A still held", () => InputManager.ReleaseKey(Key.ControlLeft));

            AddAssert("CtrlA released without re-triggering single A", () => released, () => Is.EqualTo(new[] { ChordAction.CtrlA }));
            AddAssert("single A did not fire yet", () => pressed, () => Is.EqualTo(new[] { ChordAction.CtrlA }));

            AddStep("release A and press A again", () =>
            {
                InputManager.ReleaseKey(Key.A);
                InputManager.PressKey(Key.A);
            });

            AddAssert("single A triggers after full release", () => pressed, () => Is.EqualTo(new[] { ChordAction.CtrlA, ChordAction.SingleA }));

            AddStep("press B in non-simultaneous mode", () => InputManager.PressKey(Key.B));

            AddAssert("SingleB fired", () => pressed, () => Is.EqualTo(new[] { ChordAction.CtrlA, ChordAction.SingleA, ChordAction.SingleB }));
            AddAssert("SingleA released when SingleB fires", () => released, () => Is.EqualTo(new[] { ChordAction.CtrlA, ChordAction.SingleA }));

            AddStep("release A and B", () =>
            {
                InputManager.ReleaseKey(Key.A);
                InputManager.ReleaseKey(Key.B);
            });

            AddAssert("SingleB released cleanly", () => released, () => Is.EqualTo(new[] { ChordAction.CtrlA, ChordAction.SingleA, ChordAction.SingleB }));
        }

        private partial class InputReceptor : Box, IKeyBindingHandler<TestKeyBinding>
        {
            public bool PressedReceived { get; private set; }
            public bool ReleasedReceived { get; private set; }

            private readonly bool keybindings;

            public InputReceptor(bool keybindings)
            {
                this.keybindings = keybindings;
            }

            public override bool HandlePositionalInput => true; // IsHovered is used

            protected override bool OnKeyDown(KeyDownEvent e)
            {
                if (keybindings)
                    return false;

                if (!IsHovered)
                    return false;

                return true;
            }

            protected override void OnKeyUp(KeyUpEvent e)
            {
            }

            public bool OnPressed(KeyBindingPressEvent<TestKeyBinding> e)
            {
                if (!keybindings)
                    return false;

                if (!IsHovered)
                    return false;

                PressedReceived = true;
                return true;
            }

            public void OnReleased(KeyBindingReleaseEvent<TestKeyBinding> e)
            {
                if (!keybindings)
                    return;

                ReleasedReceived = true;
            }
        }

        private partial class TestKeyBindingContainer : KeyBindingContainer<TestKeyBinding>, IHandleGlobalKeyboardInput
        {
            public TestKeyBindingContainer()
                : base(SimultaneousBindingMode.Unique, KeyCombinationMatchingMode.Modifiers)
            {
            }

            public override IEnumerable<IKeyBinding> DefaultKeyBindings => new[]
            {
                new KeyBinding(InputKey.Up, TestKeyBinding.Binding1),
                new KeyBinding(InputKey.Down, TestKeyBinding.Binding2),
            };
        }

        private enum TestKeyBinding
        {
            Binding1,
            Binding2
        }

        private enum ChordAction
        {
            SingleA,
            SingleB,
            CtrlA,
        }

        private partial class ChordKeyBindingContainer : KeyBindingContainer<ChordAction>, IHandleGlobalKeyboardInput
        {
            protected override bool HandleRepeats => false;

            public ChordKeyBindingContainer(List<ChordAction> pressed, List<ChordAction> released)
                : base(SimultaneousBindingMode.None, KeyCombinationMatchingMode.Modifiers)
            {
            }

            public override IEnumerable<IKeyBinding> DefaultKeyBindings => new[]
            {
                new KeyBinding(InputKey.A, ChordAction.SingleA),
                new KeyBinding(InputKey.B, ChordAction.SingleB),
                new KeyBinding(new KeyCombination(InputKey.Control, InputKey.A), ChordAction.CtrlA),
            };
        }

        private partial class ChordReceptor : Box, IKeyBindingHandler<ChordAction>
        {
            private readonly List<ChordAction> pressed;
            private readonly List<ChordAction> released;

            public ChordReceptor(List<ChordAction> pressed, List<ChordAction> released)
            {
                this.pressed = pressed;
                this.released = released;
            }

            public bool OnPressed(KeyBindingPressEvent<ChordAction> e)
            {
                pressed.Add(e.Action);
                return true;
            }

            public void OnReleased(KeyBindingReleaseEvent<ChordAction> e) => released.Add(e.Action);
        }
    }
}

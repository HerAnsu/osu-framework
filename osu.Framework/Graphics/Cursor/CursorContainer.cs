// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Development;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Input.Events;
using osu.Framework.Input.StateChanges;
using osu.Framework.Platform;
using osuTK;
using osuTK.Graphics;

namespace osu.Framework.Graphics.Cursor
{
    public partial class CursorContainer : VisibilityContainer, IRequireHighFrequencyMousePosition
    {
        public Drawable ActiveCursor { get; protected set; }

        private TouchLongPressFeedback longPressFeedback = null!;

        private InputManager inputManager = null!;

        [Resolved(canBeNull: true)]
        private GameHost? host { get; set; }

        public CursorContainer()
        {
            Depth = float.MinValue;
            RelativeSizeAxes = Axes.Both;

            State.Value = Visibility.Visible;

            ActiveCursor = CreateCursor();
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(new LateLatchCursorWrapper(this) { Child = ActiveCursor });
            Add(longPressFeedback = CreateLongPressFeedback());
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            inputManager = GetContainingInputManager().AsNonNull();
            inputManager.TouchLongPressBegan += onLongPressBegan;
            inputManager.TouchLongPressCancelled += longPressFeedback.CancelAnimation;
        }

        private void onLongPressBegan(Vector2 position, double duration)
        {
            if (Parent == null) return;

            longPressFeedback.Position = Parent.ToLocalSpace(position);
            longPressFeedback.BeginAnimation(duration);
        }

        protected virtual Drawable CreateCursor() => new Cursor();

        /// <summary>
        /// Creates a drawable providing visual feedback for touch long-presses, signaled via <see cref="TouchLongPressFeedback.BeginAnimation"/> and <see cref="TouchLongPressFeedback.CancelAnimation"/>.
        /// </summary>
        protected virtual TouchLongPressFeedback CreateLongPressFeedback() => new CircularLongPressFeedback();

        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => true;

        // make sure we always receive positional input, regardless of our visibility state.
        public override bool PropagatePositionalInputSubTree => true;

        protected override bool OnMouseMove(MouseMoveEvent e)
        {
            ActiveCursor.Position = e.MousePosition;
            return base.OnMouseMove(e);
        }

        protected override void PopIn()
        {
            Alpha = 1;
        }

        protected override void PopOut()
        {
            Alpha = 0;
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (inputManager.IsNotNull())
            {
                inputManager.TouchLongPressBegan -= onLongPressBegan;
                inputManager.TouchLongPressCancelled -= longPressFeedback.CancelAnimation;
            }
        }

        internal bool TryGetLateLatchContext(out LiveCursorTracker? tracker, out Vector2 bakedScreenPosition)
        {
            if (ThreadSafety.ExecutionMode != ExecutionMode.MultiThreaded
                || host == null
                || !host.IsActive.Value
                || inputManager == null
                || inputManager.CurrentState.Mouse.LastSource is null or ISourcedFromTouch
                || !tryGetDirectUserInputManager(out UserInputManager? userInputManager))
            {
                tracker = null;
                bakedScreenPosition = Vector2.Zero;
                return false;
            }

            bakedScreenPosition = ToScreenSpace(ActiveCursor.Position);

            // Guard against synthetic cursor movement (e.g. replays, autopilot, or mid-resize desync):
            // only late-latch when ActiveCursor is currently tracking the live UserInputManager cursor position.
            if (Vector2.DistanceSquared(bakedScreenPosition, userInputManager!.CurrentState.Mouse.Position) > 0.01f)
            {
                tracker = null;
                bakedScreenPosition = Vector2.Zero;
                return false;
            }

            tracker = host.LiveCursor;
            return true;
        }

        private bool tryGetDirectUserInputManager(out UserInputManager? userInputManager)
        {
            InputManager? current = inputManager;

            while (current != null)
            {
                if (current is UserInputManager root)
                {
                    userInputManager = root;
                    return true;
                }

                if (current is PassThroughInputManager passThrough && passThrough.UseParentInput)
                {
                    current = passThrough.ParentInputManager;
                    continue;
                }

                break;
            }

            userInputManager = null;
            return false;
        }

        private partial class LateLatchCursorWrapper : Container
        {
            private readonly CursorContainer owner;

            public LateLatchCursorWrapper(CursorContainer owner)
            {
                this.owner = owner;
                RelativeSizeAxes = Axes.Both;
            }

            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => false;

            protected override void Update()
            {
                base.Update();
                Invalidate(Invalidation.DrawNode);
            }

            protected override DrawNode CreateDrawNode() => new LateLatchCursorDrawNode(this);

            private class LateLatchCursorDrawNode : CompositeDrawableDrawNode
            {
                private new LateLatchCursorWrapper Source => (LateLatchCursorWrapper)base.Source;

                private LiveCursorTracker? liveCursor;
                private Vector2 bakedScreenPosition;

                private bool hasOpaqueLatchedDelta;
                private Vector2 opaqueLatchedDelta;

                public LateLatchCursorDrawNode(LateLatchCursorWrapper source)
                    : base(source)
                {
                }

                public override void ApplyState()
                {
                    base.ApplyState();

                    if (Source.owner.TryGetLateLatchContext(out LiveCursorTracker? tracker, out Vector2 screenPosition))
                    {
                        liveCursor = tracker;
                        bakedScreenPosition = screenPosition;
                    }
                    else
                    {
                        liveCursor = null;
                    }
                }

                protected override void DrawOpaqueInterior(IRenderer renderer)
                {
                    hasOpaqueLatchedDelta = false;

                    if (liveCursor != null
                        && renderer is Renderer r
                        && r.UsingBackbuffer
                        && liveCursor.TryGetPosition(out Vector2 livePosition))
                    {
                        Vector2 delta = livePosition - bakedScreenPosition;

                        if (delta != Vector2.Zero)
                        {
                            float depthBefore = renderer.BackbufferDepth;

                            r.PushScreenSpaceTranslation(delta);
                            base.DrawOpaqueInterior(renderer);
                            r.PopScreenSpaceTranslation();

                            // If ActiveCursor wrote opaque depth in the front pass, reuse the exact same delta in the back pass
                            // so depth testing matches pixel-for-pixel. Otherwise, re-latch an even fresher position in Draw().
                            if (renderer.BackbufferDepth != depthBefore)
                            {
                                hasOpaqueLatchedDelta = true;
                                opaqueLatchedDelta = delta;
                            }

                            return;
                        }
                    }

                    base.DrawOpaqueInterior(renderer);
                }

                protected override void Draw(IRenderer renderer)
                {
                    if (liveCursor != null && renderer is Renderer r && r.UsingBackbuffer)
                    {
                        Vector2 delta;

                        if (hasOpaqueLatchedDelta)
                            delta = opaqueLatchedDelta;
                        else if (liveCursor.TryGetPosition(out Vector2 livePosition))
                            delta = livePosition - bakedScreenPosition;
                        else
                            delta = Vector2.Zero;

                        if (delta != Vector2.Zero)
                        {
                            r.PushScreenSpaceTranslation(delta);
                            base.Draw(renderer);
                            r.PopScreenSpaceTranslation();
                            return;
                        }
                    }

                    base.Draw(renderer);
                }
            }
        }

        private partial class Cursor : CircularContainer
        {
            public Cursor()
            {
                AutoSizeAxes = Axes.Both;
                Origin = Anchor.Centre;

                BorderThickness = 2;
                BorderColour = new Color4(247, 99, 164, 255);

                Masking = true;
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Glow,
                    Colour = new Color4(247, 99, 164, 6),
                    Radius = 50
                };

                Child = new Box
                {
                    Size = new Vector2(8, 8),
                    Origin = Anchor.Centre,
                    Anchor = Anchor.Centre,
                };
            }
        }

        private partial class CircularLongPressFeedback : TouchLongPressFeedback
        {
            private readonly CircularProgress progress;

            public CircularLongPressFeedback()
            {
                AutoSizeAxes = Axes.Both;
                Origin = Anchor.Centre;

                InternalChild = progress = new CircularProgress
                {
                    Size = new Vector2(180),
                };

                Alpha = 0;
            }

            public override void BeginAnimation(double duration)
            {
                using (BeginDelayedSequence(duration / 3))
                {
                    this.FadeInFromZero();

                    progress.FadeColour(Color4.SkyBlue)
                            .TransformTo(nameof(progress.InnerRadius), 0.2f)
                            .TransformTo(nameof(progress.InnerRadius), 0.3f, 150, Easing.OutQuint)
                            .ProgressTo(0)
                            .ProgressTo(1, duration / 3 * 2);

                    using (BeginDelayedSequence(duration / 3 * 2))
                    {
                        this.FadeOut(500, Easing.OutQuint);

                        progress.FadeColour(Color4.White, 800, Easing.OutQuint)
                                .TransformTo(nameof(progress.InnerRadius), 0.6f, 500, Easing.OutQuint);
                    }
                }
            }

            public override void CancelAnimation()
            {
                this.FadeOut(400, Easing.OutQuint);

                progress.ProgressTo(0, 400, Easing.OutQuint)
                        .TransformTo(nameof(progress.InnerRadius), 0.2f, 50, Easing.OutQuint);
            }
        }
    }
}

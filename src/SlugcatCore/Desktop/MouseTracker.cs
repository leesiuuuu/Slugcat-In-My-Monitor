using RainWorldDesktopPet.Core;

namespace RainWorldDesktopPet.Desktop
{
    /// <summary>
    /// Smoothed pointer position/velocity plus click detection, in simulation
    /// units. The host feeds it raw samples: the Windows app reads the cursor
    /// with Win32 (Win32MouseInput.Sample), a browser feeds pointer events.
    /// </summary>
    public sealed class MouseTracker
    {
        private Vec2 lastPosition;
        private Vec2 velocity;
        private bool initialized;
        private bool leftDown;
        private bool rightDown;
        private bool middleDown;
        private bool clickPending;

        public Vec2 Position { get; private set; }
        public Vec2 Velocity { get { return velocity; } }

        public bool ConsumeClick()
        {
            bool result = clickPending;
            clickPending = false;
            return result;
        }

        /// <param name="simulationPosition">Pointer position in simulation units.</param>
        /// <param name="leftButton">Current button states.</param>
        /// <param name="pressedSinceLastSample">True if any button was pressed and
        /// released again between samples, which the current state would miss.</param>
        public void ApplySample(Vec2 simulationPosition, bool leftButton, bool rightButton,
            bool middleButton, bool pressedSinceLastSample, double elapsedSeconds)
        {
            Position = simulationPosition;
            if (pressedSinceLastSample || (leftButton && !leftDown) ||
                (rightButton && !rightDown) || (middleButton && !middleDown))
                clickPending = true;
            leftDown = leftButton;
            rightDown = rightButton;
            middleDown = middleButton;
            if (!initialized)
            {
                initialized = true;
                lastPosition = Position;
                return;
            }

            if (elapsedSeconds > 0.0001)
            {
                Vec2 instantaneous = (Position - lastPosition) / elapsedSeconds;
                velocity = Vec2.Lerp(velocity, instantaneous, 0.35);
            }

            lastPosition = Position;
        }
    }
}

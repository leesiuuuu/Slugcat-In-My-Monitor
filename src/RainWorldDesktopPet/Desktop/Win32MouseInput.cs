using RainWorldDesktopPet.Core;

namespace RainWorldDesktopPet.Desktop
{
    /// <summary>Feeds the Windows cursor into the platform-neutral MouseTracker.</summary>
    public static class Win32MouseInput
    {
        public static void Sample(this MouseTracker tracker, double elapsedSeconds)
        {
            NativeMethods.Point point;
            if (!NativeMethods.GetCursorPos(out point)) return;

            short leftState = NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON);
            short rightState = NativeMethods.GetAsyncKeyState(NativeMethods.VK_RBUTTON);
            short middleState = NativeMethods.GetAsyncKeyState(NativeMethods.VK_MBUTTON);
            // Bit 0x8000: held now. Bit 1: pressed since the previous query.
            tracker.ApplySample(
                DesktopWorldTransform.ToSimulation(new Vec2(point.X, point.Y)),
                (leftState & 0x8000) != 0,
                (rightState & 0x8000) != 0,
                (middleState & 0x8000) != 0,
                (leftState & 1) != 0 || (rightState & 1) != 0 || (middleState & 1) != 0,
                elapsedSeconds);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;

namespace RainWorldDesktopPet.Desktop
{
    /// <summary>
    /// One rectangle the Slugcat can stand on or bump into. On Windows this is a
    /// top-level window; on the web it can be any element's bounding box. Handle
    /// only needs to be a stable unique id for the same object across refreshes.
    /// </summary>
    public sealed class DesktopWindowSnapshot
    {
        public IntPtr Handle;
        public Rectangle Bounds;
        public string Title;
        public string ClassName;
    }

    /// <summary>
    /// Everything DesktopCollisionWorld needs from the host platform: the
    /// screens (outer floors and walls) and the windows on them (ledges and
    /// walls). The Windows app implements it with Win32 (WindowEnumerator); a
    /// browser host implements it with the page viewport and DOM elements.
    /// </summary>
    public interface IDesktopEnvironment
    {
        IList<MonitorInfo> GetMonitors();
        Rectangle GetVirtualBounds();

        /// <summary>Monitor for a point when no monitor list is available.</summary>
        MonitorInfo FindNearestMonitor(Point point);

        /// <summary>Windows in front-to-back order, excluding the pet's own overlay.</summary>
        IList<DesktopWindowSnapshot> Enumerate(IntPtr overlayHandle);
        bool LastEnumerationSucceeded { get; }
        bool TryGetWindowBounds(IntPtr handle, out Rectangle bounds);
        bool IsWindowAlive(IntPtr handle);
    }
}

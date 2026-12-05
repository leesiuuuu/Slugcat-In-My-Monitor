using System;
using System.Collections.Generic;
using System.Drawing;
using RainWorldDesktopPet.Desktop;

namespace SlugcatWasm
{
    /// <summary>
    /// The page as a "desktop": the viewport is the one monitor (its bottom edge
    /// is the floor, its sides are walls) and every registered DOM element is a
    /// "window" whose top is a ledge and whose sides are walls. All rectangles
    /// are viewport CSS pixels, which play the role of desktop pixels.
    /// </summary>
    internal sealed class WebEnvironment : IDesktopEnvironment
    {
        private readonly List<DesktopWindowSnapshot> elements = new List<DesktopWindowSnapshot>();
        private readonly Dictionary<long, Rectangle> bounds = new Dictionary<long, Rectangle>();
        private MonitorInfo viewport;

        public WebEnvironment(int width, int height)
        {
            SetViewport(width, height);
        }

        public Rectangle ViewportBounds { get { return viewport.Bounds; } }

        /// <returns>True if the size actually changed.</returns>
        public bool SetViewport(int width, int height)
        {
            Rectangle next = new Rectangle(0, 0, Math.Max(1, width), Math.Max(1, height));
            if (viewport != null && viewport.Bounds == next) return false;
            // WorkArea == Bounds: no taskbar, so the floor is the viewport bottom.
            viewport = new MonitorInfo("viewport", next, next, true);
            return true;
        }

        /// <summary>
        /// Replaces the element list. Order is front-to-back, like EnumWindows.
        /// Returns which ids only moved (same size), and whether anything was
        /// added, removed or resized, which needs a full collision refresh.
        /// </summary>
        public bool Update(int[] data, List<long> movedIds)
        {
            movedIds.Clear();
            bool structural = data.Length / 5 != elements.Count;
            HashSet<long> seen = new HashSet<long>();
            elements.Clear();
            for (int i = 0; i + 4 < data.Length; i += 5)
            {
                long id = data[i];
                Rectangle rect = new Rectangle(data[i + 1], data[i + 2],
                    Math.Max(1, data[i + 3]), Math.Max(1, data[i + 4]));
                seen.Add(id);
                Rectangle previous;
                if (!bounds.TryGetValue(id, out previous)) structural = true;
                else if (previous.Size != rect.Size) structural = true;
                else if (previous.Location != rect.Location) movedIds.Add(id);
                bounds[id] = rect;
                elements.Add(new DesktopWindowSnapshot
                {
                    Handle = new IntPtr(id),
                    Bounds = rect,
                    Title = "element " + id,
                    ClassName = "dom"
                });
            }
            List<long> removed = null;
            foreach (long id in bounds.Keys)
                if (!seen.Contains(id)) (removed ?? (removed = new List<long>())).Add(id);
            if (removed != null)
            {
                structural = true;
                foreach (long id in removed) bounds.Remove(id);
            }
            return structural;
        }

        public IList<DesktopWindowSnapshot> Snapshot()
        {
            return elements.ToArray();
        }

        // IDesktopEnvironment
        public IList<MonitorInfo> GetMonitors() { return new[] { viewport }; }
        public Rectangle GetVirtualBounds() { return viewport.Bounds; }
        public MonitorInfo FindNearestMonitor(Point point) { return viewport; }
        public IList<DesktopWindowSnapshot> Enumerate(IntPtr overlayHandle) { return Snapshot(); }
        public bool LastEnumerationSucceeded { get { return true; } }

        public bool TryGetWindowBounds(IntPtr handle, out Rectangle result)
        {
            return bounds.TryGetValue(handle.ToInt64(), out result);
        }

        public bool IsWindowAlive(IntPtr handle) { return bounds.ContainsKey(handle.ToInt64()); }
    }
}

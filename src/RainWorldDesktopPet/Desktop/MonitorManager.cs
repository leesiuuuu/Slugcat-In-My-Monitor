using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace RainWorldDesktopPet.Desktop
{
    // Win32/WinForms monitor queries. MonitorInfo itself lives in SlugcatCore.
    public static class MonitorManager
    {
        public static IList<MonitorInfo> GetMonitors()
        {
            List<MonitorInfo> result = new List<MonitorInfo>();
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                result.Add(new MonitorInfo(screens[i].DeviceName, screens[i].Bounds, screens[i].WorkingArea, screens[i].Primary));
            }

            return result;
        }

        public static Rectangle GetVirtualBounds()
        {
            return SystemInformation.VirtualScreen;
        }

        public static MonitorInfo FindNearest(Point point)
        {
            Screen screen = Screen.FromPoint(point);
            return new MonitorInfo(screen.DeviceName, screen.Bounds, screen.WorkingArea, screen.Primary);
        }

        public static MonitorInfo FindNearest(IList<MonitorInfo> monitors, Point point)
        {
            return MonitorInfo.FindNearest(monitors, point) ?? FindNearest(point);
        }
    }
}

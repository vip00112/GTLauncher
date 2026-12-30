using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using GTLauncher.Core.Layout;
using GTLauncher.Windows.Interop;

namespace GTLauncher.Windows.Shell
{
    public sealed record MonitorDevice(string Name, bool IsPrimary, PixelRect Bounds, PixelRect WorkArea, int Dpi)
    {
        public MonitorInfo Info => new MonitorInfo(WorkArea, Dpi);
    }

    public static class Monitors
    {
        public static IReadOnlyList<MonitorDevice> All()
        {
            var result = new List<MonitorDevice>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, dc, rect, data) =>
            {
                var info = new Native.MONITORINFOEX { Size = Marshal.SizeOf(typeof(Native.MONITORINFOEX)) };
                if (!Native.GetMonitorInfo(monitor, ref info)) return true;
                if (Native.GetDpiForMonitor(monitor, 0, out uint dpi, out _) != 0) dpi = 96;
                result.Add(new MonitorDevice(info.Device, (info.Flags & 1) != 0, ToRect(info.Monitor), ToRect(info.Work), (int) dpi));
                return true;
            }, IntPtr.Zero);
            return result;
        }

        /// <summary>지정한 모니터를 찾는다. 연결되어 있지 않으면 주 모니터를 돌려준다.</summary>
        public static MonitorDevice Find(string name)
        {
            var all = All();
            return all.FirstOrDefault(m => name != null && m.Name == name) ?? all.FirstOrDefault(m => m.IsPrimary) ?? all.First();
        }

        public static PixelRect Desktop()
        {
            var all = All();
            return PixelRect.FromEdges(all.Min(m => m.Bounds.X), all.Min(m => m.Bounds.Y), all.Max(m => m.Bounds.Right), all.Max(m => m.Bounds.Bottom));
        }

        public static MonitorDevice At(int x, int y) =>
            All().FirstOrDefault(m => x >= m.Bounds.X && x < m.Bounds.Right && y >= m.Bounds.Y && y < m.Bounds.Bottom) ?? Find(null);

        internal static PixelRect ToRect(Native.RECT r) => PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>창을 실제 픽셀 좌표로 배치한다.</summary>
    public static class WindowPlacement
    {
        public static void Move(IntPtr window, PixelRect rect) =>
            Native.SetWindowPos(window, IntPtr.Zero, rect.X, rect.Y, rect.Width, rect.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);

        public static PixelRect GetRect(IntPtr window) => Native.GetWindowRect(window, out var r) ? Monitors.ToRect(r) : default;

        public static void Activate(IntPtr window) => Native.SetForegroundWindow(window);
    }
}

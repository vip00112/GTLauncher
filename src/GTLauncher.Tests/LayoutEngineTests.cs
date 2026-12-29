using System;
using System.Collections.Generic;
using System.Linq;
using GTLauncher.Core.Layout;
using Xunit;

namespace GTLauncher.Tests
{
    public class LayoutEngineTests
    {
        private static MonitorInfo Monitor(int width, int height, int percent)
        {
            int dpi = 96 * percent / 100;
            return new MonitorInfo(new PixelRect(0, 0, width, height - 48 * percent / 100), dpi);
        }

        [Theory]
        // 화면, 배율, 칸 수, 기대하는 칸 픽셀 수, 창 크기
        [InlineData(1920, 1080, 100, 40, 20, 10, 400, 200)]
        [InlineData(1920, 1080, 125, 40, 20, 12, 480, 240)]
        [InlineData(1920, 1080, 150, 40, 20, 15, 600, 300)]
        [InlineData(1920, 1080, 150, 160, 80, 11, 1760, 880)]
        [InlineData(1366, 768, 100, 160, 80, 8, 1280, 640)]
        [InlineData(1366, 768, 125, 120, 60, 10, 1200, 600)]
        [InlineData(2560, 1600, 150, 160, 80, 15, 2400, 1200)]
        [InlineData(2560, 1600, 200, 160, 80, 15, 2400, 1200)]
        [InlineData(3840, 2160, 200, 160, 80, 20, 3200, 1600)]
        public void Window_size_follows_the_screen(int w, int h, int percent, int columns, int rows, int cell, int width, int height)
        {
            var p = LayoutEngine.Compute(new CanvasSize(columns, rows), Monitor(w, h, percent), DockPosition.BottomCenter);
            Assert.Equal((cell, width, height), (p.Cell, p.Window.Width, p.Window.Height));
        }

        public static IEnumerable<object[]> Screens() =>
            from size in new[] { (1280, 720), (1366, 768), (1920, 1080), (2560, 1440), (2560, 1600), (3440, 1440), (3840, 2160) }
            from percent in new[] { 100, 125, 150, 175, 200, 225, 250, 300 }
            select new object[] { size.Item1, size.Item2, percent };

        [Theory]
        [MemberData(nameof(Screens))]
        public void Every_dock_position_keeps_the_window_inside_the_work_area(int w, int h, int percent)
        {
            var monitor = new MonitorInfo(new PixelRect(-w, 40, w, h - 40), 96 * percent / 100);
            foreach (var canvas in new[] { new CanvasSize(40, 20), new CanvasSize(80, 40), new CanvasSize(40, 60) })
            {
                foreach (DockPosition dock in Enum.GetValues(typeof(DockPosition)))
                {
                    var window = LayoutEngine.Compute(canvas, monitor, dock).Window;
                    Assert.InRange(window.X, monitor.WorkArea.X, monitor.WorkArea.Right - window.Width);
                    Assert.InRange(window.Y, monitor.WorkArea.Y, monitor.WorkArea.Bottom - window.Height);
                }
            }
        }

        [Fact]
        public void Equal_tiles_on_the_grid_have_equal_pixels_at_every_cell_size()
        {
            for (int cell = LayoutEngine.MinCell; cell <= 40; cell++)
            {
                var p = new Placement(cell, new PixelRect(0, 0, 0, 0), false);
                for (int x = 0; x < 800; x += 10)
                {
                    var r = p.TileRect(new UnitRect(x, x, 70, 30));
                    Assert.Equal((7 * cell, 3 * cell), (r.Width, r.Height));
                }
            }
        }

        [Fact]
        public void Touching_tiles_never_leave_a_gap_even_off_the_grid()
        {
            for (int cell = LayoutEngine.MinCell; cell <= 40; cell++)
            {
                var p = new Placement(cell, new PixelRect(0, 0, 0, 0), false);
                for (int x = 0; x < 200; x++)
                {
                    Assert.Equal(p.TileRect(new UnitRect(x, 0, 33, 10)).Right, p.TileRect(new UnitRect(x + 33, 0, 20, 10)).X);
                }
            }
        }

        [Fact]
        public void Moving_between_monitors_and_back_returns_the_same_result()
        {
            var laptop = Monitor(2560, 1600, 150);
            var desk = Monitor(1920, 1080, 100);
            var canvas = new CanvasSize(40, 20);
            var first = LayoutEngine.Compute(canvas, desk, DockPosition.BottomRight);
            for (int i = 0; i < 10; i++)
            {
                Assert.Equal(new PixelRect(2560 - 600 - 30, 1600 - 72 - 300 - 30, 600, 300), LayoutEngine.Compute(canvas, laptop, DockPosition.BottomRight).Window);
                Assert.Equal(first, LayoutEngine.Compute(canvas, desk, DockPosition.BottomRight));
            }
        }

        [Fact]
        public void Pixels_convert_back_to_units()
        {
            var p = new Placement(15, new PixelRect(0, 0, 600, 300), false);
            var r = p.TileRect(new UnitRect(120, 50, 100, 30));
            Assert.Equal((120.0, 50.0), p.ToUnits(r.X, r.Y));
        }
    }
}

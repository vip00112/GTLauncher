using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using GTLauncher.Core.Layout;
using GTLauncher.Windows.Interop;
using GTLauncher.Windows.Shell;

namespace GTLauncher.Windows.Capture
{
    /// <summary>화면 캡처. 프로그램이 모니터별 배율을 인식하므로 모든 좌표가 실제 픽셀이다.</summary>
    public static class ScreenGrabber
    {
        public static Bitmap Grab(PixelRect area)
        {
            if (area.Width < 1 || area.Height < 1) throw new ArgumentException("Empty capture area");

            var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            try
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    IntPtr target = g.GetHdc();
                    bool ok = Native.BitBlt(target, 0, 0, area.Width, area.Height, screen, area.X, area.Y, Native.SRCCOPY | Native.CAPTUREBLT);
                    int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                    g.ReleaseHdc(target);
                    // 잠금 화면이나 관리자 권한 확인 창에서는 캡처할 수 없다.
                    if (!ok) throw new Win32Exception(error);
                }
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        /// <summary>활성 창의 눈에 보이는 영역. 그림자처럼 보이지 않는 테두리는 빼고, 화면 밖 부분은 자른다.</summary>
        public static PixelRect? ActiveWindowArea()
        {
            IntPtr window = Native.GetForegroundWindow();
            if (window == IntPtr.Zero) return null;

            const int extendedFrameBounds = 9;
            if (Native.DwmGetWindowAttribute(window, extendedFrameBounds, out var rect, 16) != 0 && !Native.GetWindowRect(window, out rect)) return null;

            var desktop = Monitors.Desktop();
            var area = PixelRect.FromEdges(Math.Max(rect.Left, desktop.X), Math.Max(rect.Top, desktop.Y), Math.Min(rect.Right, desktop.Right), Math.Min(rect.Bottom, desktop.Bottom));
            return area.Width < 1 || area.Height < 1 ? (PixelRect?) null : area;
        }

        public static void Save(Bitmap image, string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".jpg")
            {
                image.Save(path, extension == ".bmp" ? ImageFormat.Bmp : ImageFormat.Png);
                return;
            }
            using (var parameters = new EncoderParameters(1))
            {
                parameters.Param[0] = new EncoderParameter(Encoder.Quality, 92L);
                image.Save(path, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), parameters);
            }
        }
    }

    public static class CaptureFiles
    {
        /// <summary>날짜와 시간으로 새 파일 경로를 만든다. 같은 초에 여러 번 저장해도 덮어쓰지 않는다.</summary>
        public static string Create(string folder, string extension)
        {
            Directory.CreateDirectory(folder);
            string name = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            string path = Path.Combine(folder, $"{name}.{extension}");
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name}_{i}.{extension}");
            return path;
        }
    }
}

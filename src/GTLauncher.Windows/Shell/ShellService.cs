using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using GTLauncher.Core;
using GTLauncher.Core.Launch;
using GTLauncher.Core.Layout;
using GTLauncher.Windows.Interop;

namespace GTLauncher.Windows.Shell
{
    public enum LaunchState { Started, NotFound, Cancelled, Failed }

    public sealed record LaunchResult(LaunchState State, string Target, string Error = null);

    /// <summary>프로그램 실행, 아이콘 추출, 바로가기 해석</summary>
    public static class ShellService
    {
        public static LaunchResult Launch(OpenTarget open)
        {
            var plan = TargetResolver.Resolve(open);
            try
            {
                var info = new ProcessStartInfo(plan.FileName) { UseShellExecute = true };
                if (!plan.IsUri)
                {
                    info.Arguments = plan.Arguments;
                    if (Directory.Exists(plan.WorkingDirectory)) info.WorkingDirectory = plan.WorkingDirectory;
                    if (plan.RunAsAdmin) info.Verb = "runas";
                }
                using (Process.Start(info)) { }
                return new LaunchResult(LaunchState.Started, plan.FileName);
            }
            catch (Win32Exception e)
            {
                const int fileNotFound = 2, pathNotFound = 3, cancelled = 1223;
                var state = e.NativeErrorCode == cancelled ? LaunchState.Cancelled
                    : e.NativeErrorCode == fileNotFound || e.NativeErrorCode == pathNotFound ? LaunchState.NotFound : LaunchState.Failed;
                return new LaunchResult(state, plan.FileName, e.Message);
            }
            catch (Exception e) when (e is InvalidOperationException || e is FileNotFoundException || e is ArgumentException)
            {
                return new LaunchResult(LaunchState.Failed, plan.FileName, e.Message);
            }
        }

        public static bool OpenFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                using (Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })) { }
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is Win32Exception || e is ArgumentException || e is NotSupportedException)
            {
                Log.Error("Cannot open folder " + folder, e);
                return false;
            }
        }

        public static void ShowInFolder(string file)
        {
            using (Process.Start("explorer.exe", $"/select,\"{file}\"")) { }
        }

        /// <summary>파일, 폴더, 프로그램의 아이콘을 투명 배경 PNG로 꺼낸다. 실패하면 null</summary>
        public static byte[] GetIconPng(string path, int size = 256)
        {
            IntPtr handle = IntPtr.Zero;
            try
            {
                var iid = typeof(Native.IShellItemImageFactory).GUID;
                Native.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory);
                const int iconOnly = 0x4;
                int hr = factory.GetImage(new Native.SIZE { Width = size, Height = size }, iconOnly, out handle);
                Marshal.ReleaseComObject(factory);
                if (hr != 0) return null;

                using (var bitmap = FromAlphaBitmap(handle))
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    return stream.ToArray();
                }
            }
            catch (Exception e) when (e is COMException || e is IOException || e is ArgumentException || e is ExternalException || e is UnauthorizedAccessException)
            {
                Log.Error("Cannot extract icon from " + path, e);
                return null;
            }
            finally
            {
                if (handle != IntPtr.Zero) Native.DeleteObject(handle);
            }
        }

        // Image.FromHbitmap은 투명도를 버리므로 픽셀을 직접 옮긴다.
        private static Bitmap FromAlphaBitmap(IntPtr handle)
        {
            using (var source = Image.FromHbitmap(handle))
            {
                var area = new Rectangle(Point.Empty, source.Size);
                if (Image.GetPixelFormatSize(source.PixelFormat) != 32) return new Bitmap(source);

                var data = source.LockBits(area, ImageLockMode.ReadOnly, source.PixelFormat);
                try
                {
                    using (var alpha = new Bitmap(source.Width, source.Height, data.Stride, PixelFormat.Format32bppPArgb, data.Scan0))
                    {
                        return alpha.Clone(area, PixelFormat.Format32bppArgb);
                    }
                }
                finally
                {
                    source.UnlockBits(data);
                }
            }
        }

        /// <summary>
        /// 끌어다 놓은 파일로 실행 대상을 만든다. 바로가기는 원본을 가리키게 해, 바탕 화면의 바로가기를 지워도 타일이 계속 동작한다.
        /// </summary>
        public static OpenTarget CreateTarget(string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            try
            {
                if (extension == ".lnk") return ReadShortcut(path) ?? new OpenTarget(path);
                if (extension == ".url")
                {
                    string url = File.ReadLines(path).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase));
                    if (url != null && url.Length > 4) return new OpenTarget(url.Substring(4).Trim());
                }
            }
            catch (Exception e) when (e is COMException || e is IOException || e is UnauthorizedAccessException || e is InvalidCastException)
            {
                Log.Error("Cannot read shortcut " + path, e);
            }
            return new OpenTarget(path);
        }

        private static OpenTarget ReadShortcut(string path)
        {
            var link = (Native.IShellLinkW) new Native.ShellLink();
            try
            {
                ((IPersistFile) link).Load(path, 0);
                var target = new StringBuilder(1024);
                var arguments = new StringBuilder(4096);
                var folder = new StringBuilder(1024);
                link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
                link.GetArguments(arguments, arguments.Capacity);
                link.GetWorkingDirectory(folder, folder.Capacity);

                // 스토어 앱처럼 파일 경로가 없는 바로가기는 .lnk를 그대로 쓴다.
                string file = target.ToString();
                if (file == "" || (!File.Exists(file) && !Directory.Exists(file))) return null;
                // 설치 프로그램이 만든 일부 바로가기는 실제 프로그램이 아니라 아이콘용 파일을 가리킨다.
                string installer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Installer") + @"\";
                if (file.StartsWith(installer, StringComparison.OrdinalIgnoreCase)) return null;

                const uint runAsAdmin = 0x2000;
                ((Native.IShellLinkDataList) link).GetFlags(out uint flags);
                return new OpenTarget(file, arguments.ToString(), folder.ToString(), (flags & runAsAdmin) != 0);
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }
    }
}

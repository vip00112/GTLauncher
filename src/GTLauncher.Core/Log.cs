using System;
using System.IO;

namespace GTLauncher.Core
{
    /// <summary>날짜별 텍스트 로그. 기록에 실패해도 프로그램 동작에는 영향을 주지 않는다.</summary>
    public static class Log
    {
        private const int KeepDays = 30;
        private static readonly object Gate = new object();
        private static string _folder;

        public static void Start(string folder)
        {
            _folder = folder;
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var file in Directory.GetFiles(folder, "gtlauncher-*.log"))
                {
                    if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-KeepDays)) File.Delete(file);
                }
            }
            catch (Exception)
            {
                _folder = Path.GetTempPath();
            }
        }

        public static void Info(string message) => Write("INFO ", message);

        public static void Error(string message, Exception e = null) => Write("ERROR", e == null ? message : message + Environment.NewLine + e);

        private static void Write(string level, string message)
        {
            if (_folder == null) return;
            try
            {
                lock (Gate)
                {
                    string path = Path.Combine(_folder, $"gtlauncher-{DateTime.Now:yyyyMMdd}.log");
                    File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
                }
            }
            catch (Exception)
            {
                // 로그 때문에 본 기능이 실패하면 안 된다.
            }
        }
    }
}

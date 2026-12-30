using System;
using System.IO;
using GTLauncher.Core;

namespace GTLauncher.UI
{
    /// <summary>
    /// 2.x가 남긴 프로그램 파일을 정리한다. 정해진 이름만 지우고, 설정(Setting.*.json), 캡처, 로그, ffmpeg는 건드리지 않는다.
    /// </summary>
    internal static class LegacyCleanup
    {
        private static readonly string[] Files =
        {
            "GTControl.dll", "GTCapture.dll", "GTUtil.dll", "GTLocalization.dll", "GoodbyeDPI.dll", "ICSharpCode.SharpZipLib.dll", "NLog.dll", "NLog.config",
            "GTAutoUpdate.exe", "GTAutoUpdate.exe.update.tmp",
            "GTCapture.resources.dll", "GTControl.resources.dll", "GTLauncher.resources.dll", "GTLocalization.resources.dll", "GTAutoUpdate.resources.dll",
            @"ko\GTCapture.resources.dll", @"ko\GTControl.resources.dll", @"ko\GTLocalization.resources.dll", @"ko\GTAutoUpdate.resources.dll",
            @"Tools\goodbyedpi.exe", @"Tools\WinDivert.dll", @"Tools\WinDivert64.sys", @"Licenses\GoodbyeDPI.txt", @"Licenses\NLog.txt", @"Licenses\SharpZipLib.txt"
        };

        public static void Run(string folder)
        {
            // 2.x 위에 설치된 경우에만 정리한다.
            if (!File.Exists(Path.Combine(folder, "GTControl.dll")) && !File.Exists(Path.Combine(folder, "GTAutoUpdate.exe"))) return;
            foreach (var name in Files)
            {
                string path = Path.Combine(folder, name);
                try
                {
                    if (!File.Exists(path)) continue;
                    File.Delete(path);
                    Log.Info("Removed 2.x file " + name);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Log.Error("Cannot remove 2.x file " + name, e);
                }
            }
        }
    }
}

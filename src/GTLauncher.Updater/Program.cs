using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace GTLauncher.Updater
{
    /// <summary>
    /// 사용법: GTLauncher.Updater.exe &lt;설치 폴더&gt; &lt;종료를 기다릴 프로세스 번호&gt;
    /// 런처가 [설치 폴더]\.update\new에 검증된 새 파일을 준비한 뒤 실행하고 스스로 종료한다.
    /// </summary>
    internal static class Program
    {
        private const string AppName = "GTLauncher";
        private static readonly bool IsKorean = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko";

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length != 2 || !int.TryParse(args[1], out int pid)) return 2;
            Application.EnableVisualStyles();

            string install = Path.GetFullPath(args[0]);
            string work = Path.Combine(install, ".update");
            string exe = Path.Combine(install, AppName + ".exe");
            string healthy = Path.Combine(work, "healthy");

            if (!WaitForExit(pid, 30000))
            {
                Show("GTLauncher가 아직 실행 중이라 업데이트하지 않았습니다. 종료한 뒤 다시 시도해 주세요.",
                    "GTLauncher is still running, so nothing was updated. Close it and try again.");
                return 1;
            }

            var swap = new FileSwap(install, Path.Combine(work, "new"), Path.Combine(work, "old"));
            try
            {
                File.Delete(healthy);
                swap.Apply();
            }
            catch (Exception e)
            {
                Start(exe, install);
                Show("업데이트하지 못해 이전 버전을 그대로 사용합니다.\n\n" + e.Message, "The update failed, so the previous version is still in use.\n\n" + e.Message);
                return 1;
            }

            // 새 버전이 정상적으로 떴다는 표시를 남기지 못하고 종료되면 이전 버전으로 되돌린다.
            using (var app = Start(exe, install))
            {
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed < TimeSpan.FromSeconds(60))
                {
                    if (File.Exists(healthy)) return 0;
                    if (app == null || app.HasExited) break;
                    Thread.Sleep(200);
                }
                if (File.Exists(healthy) || (app != null && !app.HasExited)) return 0;
            }

            try
            {
                swap.Rollback();
                Start(exe, install);
                Show("새 버전이 실행되지 않아 이전 버전으로 되돌렸습니다.", "The new version did not start, so the previous version was restored.");
            }
            catch (Exception e)
            {
                Show("이전 버전으로 되돌리지 못했습니다. GTLauncher를 다시 내려받아 주세요. 설정은 Data 폴더에 그대로 있습니다.\n\n" + e.Message,
                    "The previous version could not be restored. Please download GTLauncher again. Your settings are still in the Data folder.\n\n" + e.Message);
            }
            return 1;
        }

        private static bool WaitForExit(int pid, int milliseconds)
        {
            try
            {
                using (var process = Process.GetProcessById(pid)) return process.WaitForExit(milliseconds);
            }
            catch (ArgumentException)
            {
                return true; // 이미 종료됨
            }
        }

        private static Process Start(string exe, string folder)
        {
            try
            {
                return Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = folder });
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void Show(string korean, string english) =>
            MessageBox.Show(IsKorean ? korean : english, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}

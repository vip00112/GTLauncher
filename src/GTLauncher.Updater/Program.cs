using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GTLauncher.Updater
{
    /// <summary>
    /// 사용법: GTLauncher.Updater.exe &lt;설치 폴더&gt; &lt;종료를 기다릴 프로세스 번호&gt;
    /// 런처가 [설치 폴더]\.update\new에 검증된 새 파일을 준비한 뒤 실행하고 스스로 종료한다.
    /// 뒤에 recover를 붙이면 교체하던 도중에 멈춘 업데이트를 되돌린다. 전원이 꺼진 경우를 위해 교체하는 동안 RunOnce에 등록해 둔다.
    /// </summary>
    internal static class Program
    {
        private const string AppName = "GTLauncher";
        private static readonly bool IsKorean = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko";

        [STAThread]
        private static int Main(string[] args)
        {
            bool recover = args.Length == 3 && args[2] == "recover";
            if ((args.Length != 2 && !recover) || !int.TryParse(args[1], out int pid)) return 2;
            Application.EnableVisualStyles();

            string install = Path.GetFullPath(args[0]);
            string work = Path.Combine(install, ".update");
            if (!Directory.Exists(work)) return 0;
            try
            {
                // 런처가 업데이터의 실행 여부를 이 파일로 확인하며, 동시에 두 번 실행되는 것도 막는다.
                using (new FileStream(Path.Combine(work, "lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
                {
                    return recover ? Recover(install, work, pid) : Update(install, work, pid);
                }
            }
            catch (IOException)
            {
                return 1;
            }
        }

        private static int Recover(string install, string work, int pid)
        {
            var swap = new FileSwap(install, work);
            if (!swap.IsInterrupted) return 0;
            WaitForExit(pid, 30000);
            try
            {
                swap.Rollback();
            }
            catch (Exception e)
            {
                ShowNotRestored(e);
                return 1;
            }
            Start(Path.Combine(install, AppName + ".exe"), install);
            Show("업데이트가 도중에 멈춰 이전 버전으로 되돌렸습니다.", "The update was interrupted, so the previous version was restored.");
            return 0;
        }

        private static int Update(string install, string work, int pid)
        {
            string exe = Path.Combine(install, AppName + ".exe");
            string healthy = Path.Combine(work, "healthy");

            if (!WaitForExit(pid, 30000))
            {
                Show("GTLauncher가 아직 실행 중이라 업데이트하지 않았습니다. 종료한 뒤 다시 시도해 주세요.",
                    "GTLauncher is still running, so nothing was updated. Close it and try again.");
                return 1;
            }

            var swap = new FileSwap(install, work);
            try
            {
                File.Delete(healthy);
                SetRunOnce($"\"{Application.ExecutablePath}\" \"{install}\" 0 recover");
                swap.Apply();
                SetRunOnce(null);
            }
            catch (RollbackException e)
            {
                // RunOnce 등록을 남겨 두어 다음에 로그인할 때 다시 되돌린다.
                ShowNotRestored(e);
                return 1;
            }
            catch (Exception e)
            {
                SetRunOnce(null);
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
                ShowNotRestored(e);
            }
            return 1;
        }

        private static void ShowNotRestored(Exception e) =>
            Show("이전 버전으로 되돌리지 못했습니다. PC를 다시 시작한 뒤에도 실행되지 않으면 GTLauncher를 다시 내려받아 주세요. 레이아웃과 설정은 그대로 있습니다.\n\n" + e.Message,
                "The previous version could not be restored. If GTLauncher does not start after restarting the PC, please download it again. Your layout and settings are not affected.\n\n" + e.Message);

        private static void SetRunOnce(string command)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce"))
                {
                    if (command == null) key.DeleteValue(AppName + ".Updater", false);
                    else key.SetValue(AppName + ".Updater", command);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
            {
                // 등록하지 못해도 런처를 실행하면 되돌릴 수 있다.
            }
        }

        private static bool WaitForExit(int pid, int milliseconds)
        {
            if (pid == 0) return true;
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

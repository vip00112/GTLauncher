using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Security.Principal;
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
        private static Action _message;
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
            if (recover && !new FileSwap(install, work).IsInterrupted)
            {
                // 되돌릴 것이 없으면 관리자 권한도 묻지 않는다.
                SetRunOnce(null);
                return 0;
            }

            FileStream workLock;
            try
            {
                // 런처가 업데이터의 실행 여부를 이 파일로 확인하며, 동시에 두 번 실행되는 것도 막는다.
                workLock = new FileStream(Path.Combine(work, "lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException)
            {
                return 1;
            }
            catch (UnauthorizedAccessException e)
            {
                // 관리자 권한으로 업데이트하다 멈췄으면 되돌릴 때도 관리자 권한이 필요하다.
                if (recover && !IsAdministrator() && Elevate($"\"{install}\" {pid} recover")) return 0;
                // RunOnce 항목은 실행되면서 지워졌으므로 다음에 로그인할 때 다시 묻도록 등록한다.
                if (recover) RegisterRecovery(install);
                ShowNotRestored(e);
                return 1;
            }

            int result;
            using (workLock) result = recover ? Recover(install, work, pid) : Update(install, work, pid);
            // 안내 창을 닫지 않고 두어도 런처가 다시 업데이트하거나 복구할 수 있게 잠금을 푼 다음 보여 준다.
            _message?.Invoke();
            return result;
        }

        private static bool IsAdministrator()
        {
            using (var user = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static bool Elevate(string arguments)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(Application.ExecutablePath, arguments) { UseShellExecute = true, Verb = "runas" })) return true;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false; // 사용자가 권한 요청을 거절함
            }
        }

        private static int Recover(string install, string work, int pid)
        {
            var swap = new FileSwap(install, work);
            WaitForExit(pid, 30000);
            string exe = Path.Combine(install, AppName + ".exe");
            try
            {
                RegisterRecovery(install);
                if (swap.IsReinstalled())
                {
                    swap.Discard();
                    SetRunOnce(null);
                    StartAsUser(exe, install);
                    return 0;
                }
                swap.Rollback();
                SetRunOnce(null);
            }
            catch (Exception e)
            {
                _message = () => ShowNotRestored(e);
                return 1;
            }
            StartAsUser(exe, install);
            _message = () => Show("업데이트가 도중에 멈춰 이전 버전으로 되돌렸습니다.", "The update was interrupted, so the previous version was restored.");
            return 0;
        }

        private static int Update(string install, string work, int pid)
        {
            string exe = Path.Combine(install, AppName + ".exe");
            string healthy = Path.Combine(work, "healthy");

            if (!WaitForExit(pid, 30000))
            {
                _message = () => Show("GTLauncher가 아직 실행 중이라 업데이트하지 않았습니다. 종료한 뒤 다시 시도해 주세요.",
                    "GTLauncher is still running, so nothing was updated. Close it and try again.");
                return 1;
            }

            var swap = new FileSwap(install, work);
            try
            {
                File.Delete(healthy);
                RegisterRecovery(install);
                swap.Apply();
            }
            catch (RollbackException e)
            {
                // RunOnce 등록을 남겨 두어 다음에 로그인할 때 다시 되돌린다.
                _message = () => ShowNotRestored(e);
                return 1;
            }
            catch (Exception e)
            {
                SetRunOnce(null);
                Start(exe, install);
                _message = () => Show("업데이트하지 못해 이전 버전을 그대로 사용합니다.\n\n" + e.Message, "The update failed, so the previous version is still in use.\n\n" + e.Message);
                return 1;
            }

            // 새 버전이 정상적으로 떴다는 표시를 남기지 못하고 종료되면 이전 버전으로 되돌린다.
            if (IsRunning(Start(exe, install), exe, healthy))
            {
                SetRunOnce(null);
                return 0;
            }

            try
            {
                swap.Rollback();
                SetRunOnce(null);
                Start(exe, install);
                _message = () => Show("새 버전이 실행되지 않아 이전 버전으로 되돌렸습니다.", "The new version did not start, so the previous version was restored.");
            }
            catch (Exception e)
            {
                _message = () => ShowNotRestored(e);
            }
            return 1;
        }

        private static bool IsRunning(Process app, string exe, string healthy)
        {
            var watch = Stopwatch.StartNew();
            while (!File.Exists(healthy))
            {
                // 사용자가 먼저 실행한 것이 있거나 스스로 다시 시작했으면, 방금 띄운 것은 바로 끝난다.
                if (app == null || app.HasExited) app = FindRunning(exe);
                if (app == null) return File.Exists(healthy);
                if (watch.Elapsed > TimeSpan.FromSeconds(60)) return true;
                Thread.Sleep(200);
            }
            return true;
        }

        private static Process FindRunning(string exe)
        {
            foreach (var process in Process.GetProcessesByName(AppName))
            {
                try
                {
                    if (string.Equals(process.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) return process;
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException)
                {
                    // 이미 끝났거나 관리자 권한으로 실행 중이라 확인할 수 없음
                }
                process.Dispose();
            }
            return null;
        }

        private static void ShowNotRestored(Exception e) =>
            Show("이전 버전으로 되돌리지 못했습니다. PC를 다시 시작한 뒤에도 실행되지 않으면 GTLauncher를 다시 내려받아 주세요. 레이아웃과 설정은 그대로 있습니다.\n\n" + e.Message,
                "The previous version could not be restored. If GTLauncher does not start after restarting the PC, please download it again. Your layout and settings are not affected.\n\n" + e.Message);

        private static void RegisterRecovery(string install) => SetRunOnce($"\"{Application.ExecutablePath}\" \"{install}\" 0 recover");

        private static void SetRunOnce(string command)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce"))
                {
                    if (command == null) key.DeleteValue(AppName + ".Updater", false);
                    else key.SetValue(AppName + ".Updater", command);
                    // 레지스트리는 몇 초 뒤에 기록되므로, 곧바로 전원이 꺼져도 남도록 지금 기록한다.
                    key.Flush();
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

        // 관리자 권한으로 되돌렸더라도 런처는 보통 권한으로 실행한다. 권한이 높으면 탐색기에서 끌어다 놓을 수 없다.
        private static void StartAsUser(string exe, string folder)
        {
            if (IsAdministrator()) Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), folder, $"\"{exe}\"");
            else Start(exe, folder);
        }

        private static Process Start(string exe, string folder, string arguments = "")
        {
            try
            {
                return Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, WorkingDirectory = folder });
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

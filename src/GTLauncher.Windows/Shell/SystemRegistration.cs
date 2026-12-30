using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using GTLauncher.Core;
using Microsoft.Win32;

namespace GTLauncher.Windows.Shell
{
    /// <summary>Windows 시작 시 자동 실행 등록</summary>
    public static class StartupEntry
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "GTLauncher";

        public static bool IsEnabled(string exePath)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key))
            {
                return key?.GetValue(Name) is string value && string.Equals(value.Trim().Trim('"'), exePath, StringComparison.OrdinalIgnoreCase);
            }
        }

        public static bool Set(string exePath, bool enabled)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (enabled) key.SetValue(Name, $"\"{exePath}\"");
                    else if (IsEnabled(exePath)) key.DeleteValue(Name, false);
                }
                return true;
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException || e is System.Security.SecurityException)
            {
                Log.Error("Cannot change the startup entry", e);
                return false;
            }
        }
    }

    /// <summary>
    /// 2.12~2.14가 등록한 HIGHDPIAWARE 호환 플래그 제거. 남아 있으면 모니터별 배율 대응이 꺼진다.
    /// </summary>
    public static class CompatibilityFlag
    {
        private const string Key = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

        /// <returns>플래그를 지워서 다시 실행해야 하면 true</returns>
        public static bool Remove(string exePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Key, true))
                {
                    if (!(key?.GetValue(exePath) is string value) || !value.Contains("HIGHDPIAWARE")) return false;

                    var rest = value.Split(' ').Where(t => t != "" && t != "~" && t != "HIGHDPIAWARE").ToArray();
                    if (rest.Length == 0) key.DeleteValue(exePath, false);
                    else key.SetValue(exePath, "~ " + string.Join(" ", rest));
                    return true;
                }
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException || e is System.Security.SecurityException)
            {
                Log.Error("Cannot remove the compatibility flag", e);
                return false;
            }
        }

        public static void Restart(string exePath, string arguments)
        {
            // __COMPAT_LAYER는 자식 프로세스에 상속되어 지운 플래그를 되살린다.
            var info = new ProcessStartInfo(exePath, arguments) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exePath) };
            info.EnvironmentVariables.Remove("__COMPAT_LAYER");
            using (Process.Start(info)) { }
        }
    }

    /// <summary>
    /// 중복 실행 방지. 이름이 2.x와 같아서 2.x와 3.x가 동시에 떠서 단축키를 다투는 일도 막는다.
    /// </summary>
    public sealed class SingleInstance : IDisposable
    {
        private readonly Mutex _mutex;
        private readonly EventWaitHandle _show;
        private readonly RegisteredWaitHandle _wait;

        private SingleInstance(Mutex mutex, string eventName, Action onShow)
        {
            _mutex = mutex;
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
            _wait = ThreadPool.RegisterWaitForSingleObject(_show, (state, timedOut) => onShow(), null, Timeout.Infinite, false);
        }

        /// <summary>이미 실행 중이면 그 창을 불러내고 null을 돌려준다.</summary>
        /// <param name="noWindowShown">실행 중인 것이 2.14 이하라 창을 불러낼 수 없는 경우</param>
        public static SingleInstance TryStart(string profile, Action onShow, out bool noWindowShown)
        {
            noWindowShown = false;
            string name = string.IsNullOrEmpty(profile) ? "GTLauncher" : "GTLauncher." + profile;
            try
            {
                var mutex = new Mutex(true, name, out bool isFirst);
                if (isFirst) return new SingleInstance(mutex, name + ".Show", onShow);

                mutex.Dispose();
                if (EventWaitHandle.TryOpenExisting(name + ".Show", out var show))
                {
                    using (show) show.Set();
                    return null;
                }
            }
            catch (UnauthorizedAccessException)
            {
                // 관리자 권한으로 실행 중인 것이 있으면 신호를 보낼 수 없다.
            }
            noWindowShown = true;
            return null;
        }

        public void Dispose()
        {
            _wait.Unregister(null);
            _show.Dispose();
            _mutex.Dispose();
        }
    }
}

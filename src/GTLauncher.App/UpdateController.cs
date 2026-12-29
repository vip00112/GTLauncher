using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using GTLauncher.Core;
using GTLauncher.Core.Update;
using GTLauncher.UI.Dialogs;
using GTLauncher.Windows.Shell;

namespace GTLauncher.UI
{
    /// <summary>
    /// GitHub 릴리스 기반 업데이트. 내려받은 파일의 SHA-256을 확인하고 .update\new에 풀어 둔 다음, 업데이터가 교체한다.
    /// </summary>
    public sealed class UpdateController
    {
        private const string Repository = "GTLauncher";
        private const string UpdaterName = "GTLauncher.Updater.exe";
        private static readonly Version Current = ReleaseInfo.Normalize(Assembly.GetExecutingAssembly().GetName().Version);

        private readonly AppHost _host;
        private readonly GitHubClient _github = new GitHubClient();
        private static readonly string WorkFolder = Path.Combine(App.ExeFolder, ".update");
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private bool _isBusy;
        private Version _declined;

        public UpdateController(AppHost host) => _host = host;

        // 업데이터(FileSwap)가 남기는 파일. 교체를 시작할 때 added.txt, 끝나면 complete가 생긴다.
        private static bool IsInterrupted => File.Exists(Path.Combine(WorkFolder, "added.txt")) && !File.Exists(Path.Combine(WorkFolder, "complete"));

        /// <summary>파일을 교체하던 도중에 멈춘 업데이트가 있으면 되돌리도록 업데이터를 실행한다.</summary>
        /// <returns>이 프로그램을 끝내야 하면 true</returns>
        public static bool RecoverInterrupted()
        {
            if (!IsInterrupted) return false;
            if (IsUpdaterRunning()) return true;
            try
            {
                StartUpdater("recover");
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception)
            {
                Log.Error("Cannot recover the interrupted update", e);
                return false;
            }
        }

        private static bool IsUpdaterRunning()
        {
            try
            {
                using (new FileStream(Path.Combine(WorkFolder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose)) return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false; // 쓸 수 없는 폴더. 업데이터가 관리자 권한을 요청한다.
            }
            catch (IOException)
            {
                return true;
            }
        }

        /// <summary>
        /// 이미 실행 중인 것이 있어 창 없이 끝낼 때, 업데이터가 실행 실패로 보고 되돌리지 않게 한다.
        /// 같은 폴더의 런처가 실행 중이면 업데이터가 그 런처를 지켜보므로 아무것도 하지 않는다.
        /// </summary>
        public static void MarkAlreadyRunning()
        {
            if (!File.Exists(Path.Combine(WorkFolder, "complete"))) return;
            int self = Process.GetCurrentProcess().Id;
            bool isSameFolder = Process.GetProcessesByName("GTLauncher").Any(p =>
            {
                try { return p.Id != self && string.Equals(p.MainModule.FileName, App.ExePath, StringComparison.OrdinalIgnoreCase); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { return false; }
            });
            if (!isSameFolder) MarkHealthy();
        }

        /// <summary>업데이터에게 새 버전이 정상적으로 시작됐다고 알린다. 다음 실행 때는 작업 폴더를 정리한다.</summary>
        public static void MarkHealthy()
        {
            try
            {
                if (!Directory.Exists(WorkFolder) || IsInterrupted) return;
                string marker = Path.Combine(WorkFolder, "healthy");
                if (File.Exists(marker))
                {
                    if (!IsUpdaterRunning()) Directory.Delete(WorkFolder, true);
                }
                else File.WriteAllText(marker, Current.ToString());
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Log.Error("Update folder cleanup failed", e);
            }
        }

        /// <summary>시작 직후 한 번, 이후 하루에 한 번 확인한다.</summary>
        public void Start()
        {
            if (App.Profile != "") return;
            _timer.Interval = TimeSpan.FromSeconds(10);
            _timer.Tick += async (s, e) =>
            {
                _timer.Interval = TimeSpan.FromHours(24);
                if (_host.Settings.General.AutoUpdate && !_host.Launcher.IsEditing && !_host.Capture.IsRecorderOpen) await CheckAsync(false);
            };
            _timer.Start();
        }

        public async void CheckNow() => await CheckAsync(true);

        private async Task CheckAsync(bool isManual)
        {
            if (_isBusy) return;
            _isBusy = true;
            try
            {
                ReleaseInfo release;
                try
                {
                    release = ReleaseInfo.Parse(await _github.GetLatestReleaseJsonAsync(Repository));
                }
                catch (Exception e) when (IsNetworkError(e))
                {
                    Log.Error("Update check failed", e);
                    if (isManual) Show(Text.Get("UpdateOffline"));
                    return;
                }

                if (release == null || release.Version <= Current)
                {
                    if (isManual) Show(Text.Get(release == null ? "UpdateUnknown" : "UpdateLatest", Current.ToString(3)));
                    return;
                }
                // 한 번 거절한 버전은 다시 실행할 때까지 자동으로 묻지 않는다.
                if (!isManual && _declined == release.Version) return;
                if (MessageDialog.Show(_host.OwnerOrNull, Text.Get("UpdateAvailable", release.Version.ToString(3), Current.ToString(3)), Text.Get("UpdateNow"), Text.Get("Later")) != 0)
                {
                    _declined = release.Version;
                    return;
                }
                if (App.Profile != "") return;
                await InstallAsync(release);
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async Task InstallAsync(ReleaseInfo release)
        {
            // 편집 중인 내용을 먼저 정리한다. 취소하면 업데이트도 하지 않는다. 나머지 창은 다 내려받은 다음에 닫는다.
            if (!_host.Launcher.TryEndEdit()) return;

            string zip = Path.Combine(WorkFolder, "package.zip");
            try
            {
                if (Directory.Exists(WorkFolder)) Directory.Delete(WorkFolder, true);
                Directory.CreateDirectory(WorkFolder);

                bool done = await ProgressDialog.RunAsync(_host.OwnerOrNull, Text.Get("UpdateDownloading", release.Version.ToString(3)), async (progress, cancel) =>
                {
                    string listed = release.ChecksumsUrl == null ? null : ReleaseInfo.FindChecksum(await _github.GetTextAsync(release.ChecksumsUrl, cancel), release.PackageName);
                    if (release.ChecksumsUrl != null && listed == null) throw new InvalidDataException(Text.Get("UpdateNoChecksum"));
                    await _github.DownloadAsync(release.PackageUrl, zip, progress, cancel);
                    await Task.Run(() =>
                    {
                        if (!UpdatePackage.IsTrusted(zip, release.Digest, listed)) throw new InvalidDataException(Text.Get("UpdateBadChecksum"));
                        UpdatePackage.Extract(zip, Path.Combine(WorkFolder, "new"));
                        File.Delete(zip);
                    }, cancel);
                    // 확인하고 푸는 동안 취소했으면 설치하지 않는다.
                    cancel.ThrowIfCancellationRequested();
                });
                // 내려받는 동안 새로 편집하거나 녹화를 시작했으면 다시 묻는다.
                if (!done || !_host.PrepareExit())
                {
                    Directory.Delete(WorkFolder, true);
                    return;
                }
                StartUpdater("");
                _host.ExitNow();
            }
            catch (Exception e) when (IsNetworkError(e) || e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is System.ComponentModel.Win32Exception)
            {
                Log.Error("Update failed", e);
                string reason = e is UnauthorizedAccessException ? Text.Get("UpdateNoAccess", App.ExeFolder) : e.Message;
                Show(Text.Get("UpdateFailed", reason));
            }
        }

        // 설치 폴더의 업데이터도 교체 대상이므로 임시 폴더로 복사해 실행한다.
        private static void StartUpdater(string option)
        {
            string folder = Path.Combine(Path.GetTempPath(), "GTLauncher.Updater-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string updater = Path.Combine(folder, UpdaterName);
            File.Copy(Path.Combine(App.ExeFolder, UpdaterName), updater);
            var info = new ProcessStartInfo(updater, $"\"{App.ExeFolder.TrimEnd('\\')}\" {Process.GetCurrentProcess().Id} {option}") { UseShellExecute = false, WorkingDirectory = folder };
            using (Process.Start(info)) { }
        }

        private void Show(string message) => MessageDialog.Show(_host.OwnerOrNull, message, Text.Get("Ok"));

        private static bool IsNetworkError(Exception e) => e is HttpRequestException || e is OperationCanceledException || e is System.Net.WebException;
    }
}

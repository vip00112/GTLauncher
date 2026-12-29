using System;
using System.Diagnostics;
using System.IO;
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
        private readonly string _workFolder = Path.Combine(App.ExeFolder, ".update");
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private bool _isBusy;
        private Version _declined;

        public UpdateController(AppHost host) => _host = host;

        /// <summary>업데이터에게 새 버전이 정상적으로 시작됐다고 알린다. 다음 실행 때는 작업 폴더를 정리한다.</summary>
        public void MarkHealthy()
        {
            try
            {
                if (!Directory.Exists(_workFolder)) return;
                string marker = Path.Combine(_workFolder, "healthy");
                if (File.Exists(marker)) Directory.Delete(_workFolder, true);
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
            // 편집 중인 내용을 먼저 정리한다. 취소하면 업데이트도 하지 않는다.
            if (!_host.Launcher.TryEndEdit()) return;

            string zip = Path.Combine(_workFolder, "package.zip");
            try
            {
                if (Directory.Exists(_workFolder)) Directory.Delete(_workFolder, true);
                Directory.CreateDirectory(_workFolder);

                bool done = await ProgressDialog.RunAsync(_host.OwnerOrNull, Text.Get("UpdateDownloading", release.Version.ToString(3)), async (progress, cancel) =>
                {
                    string listed = release.ChecksumsUrl == null ? null : ReleaseInfo.FindChecksum(await _github.GetTextAsync(release.ChecksumsUrl), release.PackageName);
                    if (release.ChecksumsUrl != null && listed == null) throw new InvalidDataException(Text.Get("UpdateNoChecksum"));
                    await _github.DownloadAsync(release.PackageUrl, zip, progress, cancel);
                    await Task.Run(() =>
                    {
                        if (!UpdatePackage.IsTrusted(zip, release.Digest, listed)) throw new InvalidDataException(Text.Get("UpdateBadChecksum"));
                        UpdatePackage.Extract(zip, Path.Combine(_workFolder, "new"));
                        File.Delete(zip);
                    }, cancel);
                });
                if (!done)
                {
                    Directory.Delete(_workFolder, true);
                    return;
                }
                StartUpdater();
            }
            catch (Exception e) when (IsNetworkError(e) || e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is System.ComponentModel.Win32Exception)
            {
                Log.Error("Update failed", e);
                string reason = e is UnauthorizedAccessException ? Text.Get("UpdateNoAccess", App.ExeFolder) : e.Message;
                Show(Text.Get("UpdateFailed", reason));
            }
        }

        // 설치 폴더의 업데이터도 교체 대상이므로 임시 폴더로 복사해 실행한다.
        private void StartUpdater()
        {
            string folder = Path.Combine(Path.GetTempPath(), "GTLauncher.Updater-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string updater = Path.Combine(folder, UpdaterName);
            File.Copy(Path.Combine(App.ExeFolder, UpdaterName), updater);
            var info = new ProcessStartInfo(updater, $"\"{App.ExeFolder.TrimEnd('\\')}\" {Process.GetCurrentProcess().Id}") { UseShellExecute = false, WorkingDirectory = folder };
            using (Process.Start(info)) { }
            _host.Exit();
        }

        private void Show(string message) => MessageDialog.Show(_host.OwnerOrNull, message, Text.Get("Ok"));

        private static bool IsNetworkError(Exception e) => e is HttpRequestException || e is OperationCanceledException || e is System.Net.WebException;
    }
}

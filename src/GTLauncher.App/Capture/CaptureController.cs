using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using GTLauncher.Core;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Settings;
using GTLauncher.UI.Dialogs;
using GTLauncher.Windows.Capture;
using GTLauncher.Windows.Shell;

namespace GTLauncher.UI.Capture
{
    /// <summary>캡처와 녹화 명령을 처리한다.</summary>
    public sealed class CaptureController : IDisposable
    {
        private const int MenuDelaySeconds = 3;

        private readonly AppHost _host;
        private readonly Recorder _recorder;
        private RecordWindow _recordWindow;
        private bool _isBusy;

        public CaptureController(AppHost host)
        {
            _host = host;
            _recorder = new Recorder(host.FFmpeg);
        }

        public static string DefaultFolder => Path.Combine(App.ExeFolder, "Capture");

        public bool IsRecorderOpen => _recordWindow != null;
        public bool IsRecording => _recorder.State != RecorderState.Idle;

        public async void Execute(AppCommand command, bool fromMenu)
        {
            switch (command)
            {
                case AppCommand.RecordGif:
                case AppCommand.RecordVideo:
                    OpenRecorder(command == AppCommand.RecordGif);
                    return;
                case AppCommand.RecordStart:
                    if (_recorder.State == RecorderState.Idle) await ToggleRecordingAsync();
                    return;
                case AppCommand.RecordStop:
                    if (_recorder.State == RecorderState.Recording) await ToggleRecordingAsync();
                    return;
            }

            if (_isBusy) return;
            _isBusy = true;
            try
            {
                await CaptureAsync(command, fromMenu);
            }
            catch (Exception e) when (e is Win32Exception || e is ExternalException || e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is OutOfMemoryException || e is NotSupportedException)
            {
                Log.Error("Capture failed", e);
                ToastWindow.ShowMessage(Text.Get("CaptureFailed", e.Message));
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async Task CaptureAsync(AppCommand command, bool fromMenu)
        {
            int delay = _host.Settings.Capture.DelaySeconds;
            // 메뉴에서 고르면 활성 창이 메뉴가 되므로, 원하는 창을 누를 시간을 준다.
            if (fromMenu && command == AppCommand.CaptureActiveWindow) delay = Math.Max(delay, MenuDelaySeconds);
            await CountDownAsync(delay);
            // 앞에서 캡처한 결과 알림이 이번 그림에 찍히지 않게 한다.
            await ToastWindow.CloseCurrentAsync();

            Bitmap image;
            if (command == AppCommand.CaptureRegion)
            {
                if (!RegionSelector.TrySelect(Text.Get("RegionHint"), out _, out image)) return;
            }
            else
            {
                var area = command == AppCommand.CaptureActiveWindow ? ScreenGrabber.ActiveWindowArea() : FullScreenArea();
                if (area == null)
                {
                    ToastWindow.ShowMessage(Text.Get("NoActiveWindow"));
                    return;
                }
                image = ScreenGrabber.Grab(area.Value);
            }

            using (image)
            {
                // 저장에 실패해도 그림을 붙여 넣을 수는 있게 먼저 복사한다.
                bool copied = CopyToClipboard(image);
                string file;
                bool usedFallback;
                try
                {
                    file = SaveImage(image, out usedFallback);
                }
                catch (Exception e) when (copied && IsFileError(e))
                {
                    Log.Error("Cannot save the capture", e);
                    ToastWindow.ShowMessage(Text.Get("CopiedNotSaved", e.Message));
                    return;
                }
                string message = Text.Get(usedFallback ? "CapturedFallback" : copied ? "Captured" : "CapturedNoClipboard", Path.GetFileName(file), Path.GetDirectoryName(file));
                ToastWindow.ShowFile(message, file, (Text.Get("EditImage"), () => new ImageEditorWindow(_host, file).Show()), (Text.Get("OpenLocation"), () => ShellService.ShowInFolder(file)));
            }
        }

        private static async Task CountDownAsync(int seconds)
        {
            if (seconds <= 0) return;
            var toast = ToastWindow.ShowCountdown(Text.Get("Countdown", seconds));
            for (int left = seconds; left > 0; left--)
            {
                toast.SetMessage(Text.Get("Countdown", left));
                await Task.Delay(1000);
            }
        }

        private PixelRect? FullScreenArea()
        {
            switch (_host.Settings.Capture.FullScreen)
            {
                case FullScreenMode.AllMonitor:
                    return Monitors.Desktop();
                case FullScreenMode.ActiveMonitor:
                    return Monitors.At(Cursor.Position.X, Cursor.Position.Y).Bounds;
                default:
                    return Monitors.Find(null).Bounds;
            }
        }

        private string SaveImage(Bitmap image, out bool usedFallback)
        {
            var settings = _host.Settings.Capture;
            usedFallback = false;
            try
            {
                return Save(image, settings.ImageFolder ?? DefaultFolder, settings.Format);
            }
            catch (Exception e) when (IsFileError(e))
            {
                // 저장 폴더가 있는 드라이브가 빠져 있어도 캡처한 그림을 잃지 않게 한다. 설정은 바꾸지 않는다.
                Log.Error("Capture folder is not available", e);
                usedFallback = true;
                return Save(image, FallbackFolder(Environment.SpecialFolder.MyPictures), settings.Format);
            }
        }

        private static bool IsFileError(Exception e) =>
            e is IOException || e is UnauthorizedAccessException || e is ExternalException || e is ArgumentException || e is NotSupportedException;

        private static string Save(Bitmap image, string folder, string format)
        {
            string path = CaptureFiles.Create(folder, format);
            ScreenGrabber.Save(image, path);
            return path;
        }

        private static string FallbackFolder(Environment.SpecialFolder folder) => Path.Combine(Environment.GetFolderPath(folder), "GTLauncher");

        private static bool CopyToClipboard(Bitmap image)
        {
            try
            {
                Clipboard.SetDataObject(image, true, 5, 100);
                return true;
            }
            catch (ExternalException e)
            {
                Log.Error("Clipboard is in use", e);
                return false;
            }
        }

        public void OpenFolder(bool records)
        {
            string folder = (records ? _host.Settings.Capture.RecordFolder : _host.Settings.Capture.ImageFolder) ?? DefaultFolder;
            if (!ShellService.OpenFolder(folder)) MessageDialog.Show(_host.OwnerOrNull, Text.Get("FolderFailed", folder), Text.Get("Ok"));
        }

        // ---------------------------------------------------------------- 녹화

        private async void OpenRecorder(bool gif)
        {
            if (_isBusy || IsRecording) return;
            _isBusy = true;
            try
            {
                if (_host.FFmpeg.ExePath == null && !await InstallFFmpegAsync()) return;
                if (_recordWindow != null)
                {
                    if (_recordWindow.IsGif == gif) return;
                    _recordWindow.Close();
                }
                var texts = new RecordTexts(AppHost.CommandName(gif ? AppCommand.RecordGif : AppCommand.RecordVideo), Text.Get("RecordStartButton"), Text.Get("RecordStopButton"),
                    Text.Get("Close"), Text.Get("RecordStarting"), Text.Get("Converting"), Text.Get("RecordTooSmall"));
                var window = new RecordWindow(_recorder, texts, gif);
                window.ToggleRequested += async () => await ToggleRecordingAsync();
                window.FormClosed += (s, e) =>
                {
                    if (_recordWindow == window) _recordWindow = null;
                    _host.RefreshHotkeys();
                };
                _recordWindow = window;
                window.ShowOn(Monitors.At(Cursor.Position.X, Cursor.Position.Y));
                _host.RefreshHotkeys();
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async Task<bool> InstallFFmpegAsync()
        {
            if (MessageDialog.Show(_host.OwnerOrNull, Text.Get("FFmpegNeeded"), Text.Get("Download"), Text.Get("Cancel")) != 0) return false;
            try
            {
                return await ProgressDialog.RunAsync(_host.OwnerOrNull, Text.Get("FFmpegDownloading"), (progress, cancel) => _host.FFmpeg.InstallAsync(new GitHubClient(), progress, cancel));
            }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException || e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is OperationCanceledException || e is Newtonsoft.Json.JsonException)
            {
                Log.Error("FFmpeg install failed", e);
                MessageDialog.Show(_host.OwnerOrNull, Text.Get("FFmpegFailed", e.Message), Text.Get("Ok"));
                return false;
            }
        }

        private async Task ToggleRecordingAsync()
        {
            if (_recordWindow == null) return;
            if (_recorder.State == RecorderState.Recording)
            {
                await _recorder.StopAsync();
                return;
            }
            if (_recorder.State != RecorderState.Idle || !(_recordWindow.RecordArea is PixelRect area)) return;

            var settings = _host.Settings.Capture;
            RecordResult result;
            await ToastWindow.CloseCurrentAsync();
            // 기다리는 동안 단축키로 먼저 시작했거나 창을 닫았을 수 있다.
            if (_recordWindow == null || _recorder.State != RecorderState.Idle) return;
            try
            {
                string folder = settings.RecordFolder ?? DefaultFolder;
                if (!IsWritable(folder)) folder = FallbackFolder(Environment.SpecialFolder.MyVideos);
                result = await _recorder.StartAsync(area, settings, _recordWindow.IsGif, folder);
            }
            catch (Exception e) when (e is Win32Exception || e is IOException || e is UnauthorizedAccessException)
            {
                Log.Error("Recording failed", e);
                result = new RecordResult(null, e.Message);
            }

            if (result.Path == null) ToastWindow.ShowMessage(Text.Get("RecordFailed", result.Error));
            else ToastWindow.ShowFile(Text.Get(result.Error != null ? "RecordedPartly" : result.IsSoundMissing ? "RecordedNoSound" : "Recorded", Path.GetFileName(result.Path), result.Error), result.Path,
                (Text.Get("Open"), () => ShellService.Launch(new OpenTarget(result.Path))), (Text.Get("OpenLocation"), () => ShellService.ShowInFolder(result.Path)));
        }

        private static bool IsWritable(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, Path.GetRandomFileName());
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch (Exception e) when (IsFileError(e))
            {
                return false;
            }
        }

        public void Dispose() => _recorder.Abort();
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GTLauncher.Core;
using GTLauncher.Core.Capture;
using GTLauncher.Core.Update;
using GTLauncher.Windows.Interop;
using GTLauncher.Windows.Shell;
using Newtonsoft.Json.Linq;

namespace GTLauncher.Windows.Capture
{
    /// <summary>ffmpeg.exe의 위치, 설치, 실행</summary>
    public sealed class FFmpegTool
    {
        private const string Repository = "GTLauncherDependency";
        // 이 프로그램이 비정상 종료돼도 ffmpeg가 남아 화면을 계속 녹화하지 않게 한다.
        private static readonly IntPtr KillOnExitJob = CreateJob();
        private readonly string[] _folders;

        /// <param name="folders">ffmpeg.exe를 찾을 폴더. 쓸 수 있는 첫 번째 폴더에 설치한다.</param>
        public FFmpegTool(params string[] folders) => _folders = folders;

        public string ExePath => _folders.Select(f => Path.Combine(f, "ffmpeg.exe")).FirstOrDefault(File.Exists);

        public async Task InstallAsync(GitHubClient github, IProgress<double> progress, CancellationToken cancel)
        {
            var release = JObject.Parse(await github.GetLatestReleaseJsonAsync(Repository).ConfigureAwait(false));
            var asset = (release["assets"] as JArray)?.OfType<JObject>().FirstOrDefault(a =>
            {
                string name = (string) a["name"] ?? "";
                return name.StartsWith("FFmpeg", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            }) ?? throw new InvalidDataException("FFmpeg package not found");

            string temp = Path.Combine(Path.GetTempPath(), "GTLauncher-ffmpeg-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                await github.DownloadAsync((string) asset["browser_download_url"], temp, progress, cancel).ConfigureAwait(false);
                string digest = (string) asset["digest"];
                if (digest != null && digest.StartsWith("sha256:") && !UpdatePackage.IsTrusted(temp, digest.Substring(7))) throw new InvalidDataException("The FFmpeg package is damaged");
                Install(temp);
            }
            finally
            {
                File.Delete(temp);
            }
        }

        private void Install(string zipPath)
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("ffmpeg.exe is missing");
                for (int i = 0; ; i++)
                {
                    string target = Path.Combine(_folders[i], "ffmpeg.exe");
                    try
                    {
                        Directory.CreateDirectory(_folders[i]);
                        entry.ExtractToFile(target + ".tmp", true);
                        if (File.Exists(target)) File.Delete(target);
                        File.Move(target + ".tmp", target);
                        return;
                    }
                    catch (UnauthorizedAccessException) when (i + 1 < _folders.Length)
                    {
                        // Program Files처럼 쓸 수 없는 폴더면 다음 폴더에 설치한다.
                    }
                }
            }
        }

        public async Task<IReadOnlyList<string>> ListAudioDevicesAsync()
        {
            if (ExePath == null) return new string[0];
            using (var run = Start(FFmpegCommands.ListDevices))
            {
                await run.WaitAsync(10000).ConfigureAwait(false);
                return FFmpegCommands.ParseAudioDevices(run.Output);
            }
        }

        public FFmpegRun Start(string arguments)
        {
            string exe = ExePath ?? throw new FileNotFoundException("ffmpeg.exe");
            var process = new Process
            {
                StartInfo = new ProcessStartInfo(exe, arguments)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true,
                    StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(exe)
                },
                EnableRaisingEvents = true
            };
            // ffmpeg에는 배율 선언이 없어, 그대로 두면 배율이 높은 모니터의 아래쪽을 화면 밖으로 보고 녹화를 거부한다.
            process.StartInfo.EnvironmentVariables["__COMPAT_LAYER"] = "HighDpiAware";
            return new FFmpegRun(process, KillOnExitJob);
        }

        private static IntPtr CreateJob()
        {
            const int extendedLimit = 9;
            const uint killOnJobClose = 0x2000;
            IntPtr job = Native.CreateJobObject(IntPtr.Zero, null);
            var info = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION { LimitFlags = killOnJobClose };
            Native.SetInformationJobObject(job, extendedLimit, ref info, Marshal.SizeOf(info));
            return job;
        }
    }

    /// <summary>실행 중인 ffmpeg 하나</summary>
    public sealed class FFmpegRun : IDisposable
    {
        private readonly Process _process;
        private readonly StringBuilder _output = new StringBuilder();
        private readonly TaskCompletionSource<bool> _exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        internal FFmpegRun(Process process, IntPtr job)
        {
            _process = process;
            process.Exited += (s, e) => _exited.TrySetResult(true);
            process.ErrorDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                lock (_output) _output.AppendLine(e.Data);
            };
            process.Start();
            Native.AssignProcessToJobObject(job, process.Handle);
            process.BeginErrorReadLine();
        }

        public Task Exited => _exited.Task;
        public int ExitCode => _process.ExitCode;

        public string Output
        {
            get { lock (_output) return _output.ToString(); }
        }

        /// <summary>오류 안내에 쓸 마지막 몇 줄</summary>
        public string LastErrors => FFmpegCommands.FindErrors(Output);

        /// <returns>제한 시간 안에 기록을 시작했으면 true. 종료됐거나 장치가 응답하지 않으면 false</returns>
        public async Task<bool> WaitStartedAsync(int milliseconds)
        {
            var watch = Stopwatch.StartNew();
            while (!FFmpegCommands.HasStarted(Output))
            {
                if (Exited.IsCompleted || watch.ElapsedMilliseconds > milliseconds) return false;
                await Task.Delay(50).ConfigureAwait(false);
            }
            return true;
        }

        /// <summary>정상 종료를 요청하고, 응답이 없으면 강제로 끝낸다.</summary>
        public async Task StopAsync()
        {
            try
            {
                _process.StandardInput.Write("q");
                _process.StandardInput.Flush();
            }
            catch (Exception e) when (e is IOException || e is InvalidOperationException)
            {
                // 이미 종료됨
            }
            await WaitAsync(10000).ConfigureAwait(false);
        }

        /// <summary>끝날 때까지 기다린다. 제한 시간이 지나면 강제로 끝낸다.</summary>
        public async Task WaitAsync(int milliseconds)
        {
            if (await Task.WhenAny(Exited, Task.Delay(milliseconds)).ConfigureAwait(false) != Exited) Kill();
            await Exited.ConfigureAwait(false);
            // 비동기로 읽는 출력이 모두 도착할 때까지 기다린다.
            await Task.Run(() => _process.WaitForExit()).ConfigureAwait(false);
        }

        public void Kill()
        {
            try { _process.Kill(); }
            catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
        }

        public void Dispose() => _process.Dispose();
    }
}

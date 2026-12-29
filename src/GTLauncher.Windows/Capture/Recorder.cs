using System;
using System.IO;
using System.Threading.Tasks;
using GTLauncher.Core;
using GTLauncher.Core.Capture;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Settings;

namespace GTLauncher.Windows.Capture
{
    public enum RecorderState { Idle, Starting, Recording, Converting }

    /// <param name="Path">완성된 파일. 변환에 실패했으면 남겨 둔 원본, 녹화 자체가 실패했으면 null</param>
    /// <param name="Error">문제가 있었을 때 ffmpeg가 남긴 내용</param>
    /// <param name="IsSoundMissing">소리 장치가 응답하지 않아 소리 없이 녹화했는지</param>
    public sealed record RecordResult(string Path, string Error, bool IsSoundMissing = false);

    /// <summary>화면 녹화의 전체 과정(녹화 → 변환 → 원본 정리)을 한 곳에서 관리한다.</summary>
    public sealed class Recorder
    {
        private readonly FFmpegTool _tool;
        private FFmpegRun _run;
        private string _converting;

        public Recorder(FFmpegTool tool) => _tool = tool;

        public RecorderState State { get; private set; }

        public event Action StateChanged;

        /// <summary>녹화를 시작한다. 돌려준 작업은 변환까지 끝나면 완료된다.</summary>
        public async Task<RecordResult> StartAsync(PixelRect region, CaptureSettings settings, bool gif, string folder)
        {
            if (State != RecorderState.Idle) throw new InvalidOperationException("Already recording");

            string source = CaptureFiles.Create(folder, "mkv");
            string audio = gif ? null : settings.AudioDevice;
            FFmpegRun Run(string device) => _run = _tool.Start(FFmpegCommands.Record(region, gif ? settings.GifFps : settings.VideoFps, gif, device, source));

            SetState(RecorderState.Starting);
            try
            {
                var run = Run(audio);
                bool started = await run.WaitStartedAsync(audio == null ? 10000 : 3000);
                bool soundMissing = false;
                if (!started && audio != null)
                {
                    // 뽑힌 마이크나, 재생 중인 소리가 없으면 멈춰 있는 가상 장치 때문에 녹화 전체를 놓치지 않게 한다.
                    Log.Error($"Audio device did not start: {audio}{Environment.NewLine}{run.LastErrors}");
                    run.Kill();
                    await run.WaitAsync(5000);
                    run.Dispose();
                    Delete(source);
                    soundMissing = true;
                    run = Run(null);
                    started = await run.WaitStartedAsync(10000);
                }
                if (!started) run.Kill();
                else SetState(RecorderState.Recording);
                return await CompleteAsync(run, source, gif) with { IsSoundMissing = soundMissing };
            }
            finally
            {
                _run = null;
                SetState(RecorderState.Idle);
            }
        }

        public async Task StopAsync()
        {
            if (State != RecorderState.Recording) return;
            await _run.StopAsync();
        }

        /// <summary>프로그램을 끝낼 때 녹화 중이던 파일을 마무리한다. 변환은 기다리지 않는다.</summary>
        public void Abort()
        {
            var run = _run;
            if (run == null) return;
            if (State == RecorderState.Recording) Task.Run(run.StopAsync).Wait(3000);
            run.Kill();
            if (_converting == null) return;
            // 만들다 만 파일은 지우고 원본 녹화만 남긴다.
            run.Exited.Wait(3000);
            Delete(_converting);
            Delete(PalettePath(_converting));
        }

        private static string PalettePath(string file) => Path.ChangeExtension(file, "palette.png");

        private async Task<RecordResult> CompleteAsync(FFmpegRun run, string source, bool gif)
        {
            try
            {
                await run.Exited;
                await run.WaitAsync(5000);
                if (!HasContent(source)) return Fail(source, run.LastErrors);
                string warning = run.ExitCode == 0 ? null : run.LastErrors;

                SetState(RecorderState.Converting);
                string output = Path.ChangeExtension(source, gif ? "gif" : "mp4");
                _converting = output;
                string error = gif ? await ConvertGifAsync(source, output) : await ConvertAsync(FFmpegCommands.RemuxToMp4(source, output));
                if (error != null || !HasContent(output))
                {
                    // 변환에 실패해도 녹화한 내용은 지우지 않는다.
                    Delete(output);
                    return Fail(source, error ?? "");
                }
                Delete(source);
                return new RecordResult(output, warning);
            }
            finally
            {
                _converting = null;
                run.Dispose();
            }
        }

        private async Task<string> ConvertGifAsync(string source, string output)
        {
            string palette = PalettePath(source);
            try
            {
                return await ConvertAsync(FFmpegCommands.CreatePalette(source, palette)) ?? await ConvertAsync(FFmpegCommands.ConvertToGif(source, palette, output));
            }
            finally
            {
                Delete(palette);
            }
        }

        private async Task<string> ConvertAsync(string arguments)
        {
            using (var run = _run = _tool.Start(arguments))
            {
                await run.Exited;
                await run.WaitAsync(5000);
                return run.ExitCode == 0 && !FFmpegCommands.IsIncomplete(run.Output) ? null : run.LastErrors;
            }
        }

        private static RecordResult Fail(string source, string error)
        {
            Log.Error("Recording problem: " + error);
            bool keep = HasContent(source);
            if (!keep) Delete(source);
            return new RecordResult(keep ? source : null, error);
        }

        private void SetState(RecorderState state)
        {
            State = state;
            StateChanged?.Invoke();
        }

        private static bool HasContent(string path) => File.Exists(path) && new FileInfo(path).Length > 0;

        private static void Delete(string path)
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log.Error("Cannot delete " + path, e); }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using GTLauncher.Core.Layout;

namespace GTLauncher.Core.Capture
{
    /// <summary>ffmpeg 명령줄과 출력 해석. 프로세스 실행은 다루지 않는다.</summary>
    public static class FFmpegCommands
    {
        public const string ListDevices = "-hide_banner -list_devices true -f dshow -i dummy";
        public const int MinRecordSize = 16;

        /// <summary>
        /// 녹화 명령. 중간에 강제로 종료돼도 재생할 수 있도록 mkv로 기록하고, 정상 종료 후 mp4로 바꾼다.
        /// </summary>
        public static string Record(PixelRect region, int fps, bool lossless, string audioDevice, string output)
        {
            // yuv420p는 짝수 크기만 받는다.
            int width = region.Width / 2 * 2, height = region.Height / 2 * 2;
            // 소리를 먼저 열고 대기열을 늘리지 않으면, 소리를 기다리는 동안 화면 프레임이 대부분 버려진다.
            const string queue = " -thread_queue_size 1024";
            string audioInput = audioDevice == null ? "" : $"{queue} -f dshow -i audio={Quote(audioDevice)}";
            string audioCodec = audioDevice == null ? "" : " -map 1:v -map 0:a -c:a aac -ac 2 -b:a 128k";
            string quality = lossless ? " -qp 0" : " -crf 28 -pix_fmt yuv420p";
            // 실제로 시작됐는지는 info 수준의 출력으로만 알 수 있다. (HasStarted)
            return "-hide_banner -nostats -loglevel info"
                + audioInput
                + $"{queue} -rtbufsize 150M -f gdigrab -framerate {fps} -offset_x {region.X} -offset_y {region.Y} -video_size {width}x{height} -draw_mouse 1 -i desktop"
                + $" -c:v libx264 -vsync cfr -r {fps} -preset ultrafast -tune zerolatency{quality}{audioCodec} -y {Quote(output)}";
        }

        /// <summary>입력 장치를 모두 열고 기록을 시작했는지</summary>
        public static bool HasStarted(string output) => output.Contains("Output #0");

        /// <summary>종료 코드가 0이어도 파일 끝을 쓰지 못했는지. 디스크가 가득 차면 재생할 수 없는 파일이 남는다.</summary>
        public static bool IsIncomplete(string output) => output.Contains("Error writing trailer") || output.Contains("No space left on device");

        /// <summary>사용자에게 보여 줄 오류 줄만 고른다.</summary>
        public static string FindErrors(string output)
        {
            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var errors = Array.FindAll(lines, l => Regex.IsMatch(l, "error|could not|cannot|can't|failed|invalid|no such|denied|unable", RegexOptions.IgnoreCase));
            var shown = errors.Length > 0 ? errors : lines;
            return string.Join(Environment.NewLine, shown, Math.Max(0, shown.Length - 3), Math.Min(3, shown.Length));
        }

        public static string RemuxToMp4(string input, string output) =>
            $"-hide_banner -loglevel warning -i {Quote(input)} -c copy -movflags +faststart -y {Quote(output)}";

        // 한 번에 변환하면 모든 프레임을 메모리에 쌓으므로 팔레트를 먼저 파일로 만든다.
        public static string CreatePalette(string input, string palette) =>
            $"-hide_banner -loglevel warning -i {Quote(input)} -vf palettegen=stats_mode=full -y {Quote(palette)}";

        public static string ConvertToGif(string input, string palette, string output) =>
            $"-hide_banner -loglevel warning -i {Quote(input)} -i {Quote(palette)} -lavfi paletteuse=dither=sierra2_4a -y {Quote(output)}";

        /// <summary>-list_devices 출력에서 오디오 장치 이름을 찾는다. ffmpeg 4.x와 5.x 이후 형식을 모두 지원한다.</summary>
        public static IReadOnlyList<string> ParseAudioDevices(string output)
        {
            var result = new List<string>();
            bool inAudioSection = false;
            foreach (var line in output.Split('\n'))
            {
                if (line.Contains("DirectShow video devices")) inAudioSection = false;
                else if (line.Contains("DirectShow audio devices")) inAudioSection = true;
                if (line.Contains("Alternative name")) continue;

                var match = Regex.Match(line, @"\]\s+""(.+)""\s*(\((\w+)\))?\s*$");
                if (!match.Success) continue;
                bool isAudio = match.Groups[3].Success ? match.Groups[3].Value == "audio" : inAudioSection;
                if (isAudio && !result.Contains(match.Groups[1].Value)) result.Add(match.Groups[1].Value);
            }
            return result;
        }

        /// <summary>녹화 영역을 데스크톱 안으로 자른다. 너무 작으면 null</summary>
        public static PixelRect? ClipRegion(PixelRect region, PixelRect desktop)
        {
            var clipped = PixelRect.FromEdges(Math.Max(region.X, desktop.X), Math.Max(region.Y, desktop.Y),
                Math.Min(region.Right, desktop.Right), Math.Min(region.Bottom, desktop.Bottom));
            return clipped.Width < MinRecordSize || clipped.Height < MinRecordSize ? (PixelRect?) null : clipped;
        }

        private static string Quote(string value) => "\"" + value.Replace("\"", "") + "\"";
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GTLauncher.Core.Settings
{
    public enum AppTheme { Dark, Light }

    // 이름이 설정 파일에 저장되므로 바꾸지 않는다. ToggleLauncher는 3.0.1부터 불러내기만 한다.
    public enum AppCommand { ToggleLauncher, CaptureFullScreen, CaptureActiveWindow, CaptureRegion, RecordGif, RecordVideo, RecordStart, RecordStop }

    // 이름은 2.x의 FullScreenMode와 같게 유지한다.
    public enum FullScreenMode { MainMonitor, ActiveMonitor, AllMonitor }

    public enum PenMode { Pen, Highlighter }

    public sealed record AppSettings
    {
        public GeneralSettings General { get; init; } = new GeneralSettings();
        public LauncherSettings Launcher { get; init; } = new LauncherSettings();
        public CaptureSettings Capture { get; init; } = new CaptureSettings();

        /// <summary>없는 항목은 단축키를 쓰지 않는다는 뜻이다.</summary>
        public IReadOnlyDictionary<AppCommand, HotkeyGesture> Hotkeys { get; init; } = new Dictionary<AppCommand, HotkeyGesture>
        {
            [AppCommand.ToggleLauncher] = DefaultToggle
        };

        public static readonly HotkeyGesture DefaultToggle = new HotkeyGesture(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 'G');
    }

    public sealed record GeneralSettings
    {
        public bool AutoUpdate { get; init; } = true;

        /// <summary>"ko", "en". null이면 Windows 언어를 따른다.</summary>
        public string Language { get; init; }
        public AppTheme Theme { get; init; } = AppTheme.Dark;
    }

    public sealed record LauncherSettings
    {
        public DockPosition Dock { get; init; } = DockPosition.BottomCenter;

        /// <summary>표시할 모니터의 장치 이름. null이거나 연결되어 있지 않으면 주 모니터</summary>
        public string Monitor { get; init; }

        /// <summary>칸 하나를 몇 픽셀 크게/작게 그릴지. 0이 Windows 배율에 맞춘 크기다.</summary>
        public int CellAdjust { get; init; }
        public bool AlwaysOnTop { get; init; }
        public bool HideAfterLaunch { get; init; }
    }

    public sealed record CaptureSettings
    {
        public const int MaxDelay = 60;
        public static readonly IReadOnlyList<string> Formats = new[] { "jpg", "png", "bmp" };

        public int DelaySeconds { get; init; }
        public FullScreenMode FullScreen { get; init; } = FullScreenMode.MainMonitor;
        public string Format { get; init; } = "png";

        /// <summary>null이면 프로그램 폴더의 Capture</summary>
        public string ImageFolder { get; init; }
        public string RecordFolder { get; init; }
        public int GifFps { get; init; } = 15;
        public int VideoFps { get; init; } = 30;

        /// <summary>DirectShow 오디오 장치 이름. null이면 소리를 녹음하지 않는다.</summary>
        public string AudioDevice { get; init; }
        public PenMode PenMode { get; init; } = PenMode.Pen;
        public string PenColor { get; init; } = "#FF0000";
        public int PenSize { get; init; } = 10;
    }

    public static class SettingsJson
    {
        private const int SchemaVersion = 1;

        public static string Write(AppSettings s) => new JObject
        {
            ["schemaVersion"] = SchemaVersion,
            ["general"] = new JObject { ["autoUpdate"] = s.General.AutoUpdate, ["language"] = s.General.Language, ["theme"] = s.General.Theme.ToString() },
            ["launcher"] = new JObject
            {
                ["dock"] = s.Launcher.Dock.ToString(), ["monitor"] = s.Launcher.Monitor, ["cellAdjust"] = s.Launcher.CellAdjust,
                ["alwaysOnTop"] = s.Launcher.AlwaysOnTop, ["hideAfterLaunch"] = s.Launcher.HideAfterLaunch
            },
            ["capture"] = new JObject
            {
                ["delaySeconds"] = s.Capture.DelaySeconds, ["fullScreen"] = s.Capture.FullScreen.ToString(), ["format"] = s.Capture.Format,
                ["imageFolder"] = s.Capture.ImageFolder, ["recordFolder"] = s.Capture.RecordFolder,
                ["gifFps"] = s.Capture.GifFps, ["videoFps"] = s.Capture.VideoFps, ["audioDevice"] = s.Capture.AudioDevice,
                ["penMode"] = s.Capture.PenMode.ToString(), ["penColor"] = s.Capture.PenColor, ["penSize"] = s.Capture.PenSize
            },
            ["hotkeys"] = new JObject(s.Hotkeys.OrderBy(h => h.Key).Select(h => new JProperty(h.Key.ToString(), h.Value.ToString())))
        }.ToString(Formatting.Indented);

        /// <summary>값 하나가 잘못되면 그 값만 기본값으로 읽는다.</summary>
        public static ParseResult<AppSettings> Read(string json)
        {
            JObject root;
            try
            {
                root = JsonText.ParseObject(json);
            }
            catch (JsonException e)
            {
                return ParseResult<AppSettings>.Damaged(e.Message);
            }
            if (JsonText.ReadVersion(root) > SchemaVersion) return ParseResult<AppSettings>.Newer();

            var d = new AppSettings();
            var general = root["general"] as JObject;
            var launcher = root["launcher"] as JObject;
            var capture = root["capture"] as JObject;
            string format = Text(capture, "format", d.Capture.Format);
            string language = Text(general, "language", null);

            var hotkeys = d.Hotkeys;
            if (root["hotkeys"] is JObject saved)
            {
                var map = new Dictionary<AppCommand, HotkeyGesture>();
                foreach (var p in saved.Properties())
                {
                    if (Enum.TryParse(p.Name, out AppCommand command) && Enum.IsDefined(typeof(AppCommand), command)
                        && p.Value.Type == JTokenType.String && HotkeyGesture.TryParse((string) p.Value, out var gesture)) map[command] = gesture;
                }
                hotkeys = map;
            }

            return ParseResult<AppSettings>.Ok(new AppSettings
            {
                General = new GeneralSettings
                {
                    AutoUpdate = Bool(general, "autoUpdate", d.General.AutoUpdate),
                    Language = language == "ko" || language == "en" ? language : null,
                    Theme = Enumeration(general, "theme", d.General.Theme)
                },
                Launcher = new LauncherSettings
                {
                    Dock = Enumeration(launcher, "dock", d.Launcher.Dock),
                    Monitor = Text(launcher, "monitor", null),
                    CellAdjust = Int(launcher, "cellAdjust", 0, LayoutEngine.MinAdjust, LayoutEngine.MaxAdjust),
                    AlwaysOnTop = Bool(launcher, "alwaysOnTop", false),
                    HideAfterLaunch = Bool(launcher, "hideAfterLaunch", false)
                },
                Capture = new CaptureSettings
                {
                    DelaySeconds = Int(capture, "delaySeconds", 0, 0, CaptureSettings.MaxDelay),
                    FullScreen = Enumeration(capture, "fullScreen", d.Capture.FullScreen),
                    Format = CaptureSettings.Formats.Contains(format) ? format : d.Capture.Format,
                    ImageFolder = Text(capture, "imageFolder", null),
                    RecordFolder = Text(capture, "recordFolder", null),
                    GifFps = Int(capture, "gifFps", d.Capture.GifFps, 1, 60),
                    VideoFps = Int(capture, "videoFps", d.Capture.VideoFps, 1, 60),
                    AudioDevice = Text(capture, "audioDevice", null),
                    PenMode = Enumeration(capture, "penMode", d.Capture.PenMode),
                    PenColor = Text(capture, "penColor", d.Capture.PenColor),
                    PenSize = Int(capture, "penSize", d.Capture.PenSize, 1, 100)
                },
                Hotkeys = hotkeys
            });
        }

        private static string Text(JObject o, string name, string fallback) => o?[name]?.Type == JTokenType.String ? (string) o[name] : fallback;

        private static bool Bool(JObject o, string name, bool fallback) => o?[name]?.Type == JTokenType.Boolean ? (bool) o[name] : fallback;

        private static int Int(JObject o, string name, int fallback, int min, int max)
        {
            if (o?[name]?.Type != JTokenType.Integer) return fallback;
            long value = ((JValue) o[name]).Value is long l ? l : fallback;
            return (int) Math.Min(max, Math.Max(min, value));
        }

        private static T Enumeration<T>(JObject o, string name, T fallback) where T : struct =>
            Enum.TryParse(Text(o, name, null), out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
    }
}

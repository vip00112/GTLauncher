using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Settings;
using GTLauncher.Core.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GTLauncher.Core.Import
{
    public enum ImportIssueKind
    {
        LayoutUnreadable, LayoutFromBackup, LayoutMissing, GeneralUnreadable, CaptureUnreadable,
        TileUnreadable, ImageUnreadable, BrokenPageLink, OrphanTiles, TileOutsidePage, BackNoLongerExits, System32Target, HotkeyDropped
    }

    public sealed record ImportIssue(ImportIssueKind Kind, string Detail = "");

    /// <summary>2.x가 실행 파일 옆에 만든 설정 파일 세 개의 내용. 없는 파일은 null</summary>
    public sealed record LegacyFiles(string Folder, string Layout, string LayoutBackup, string General, string Capture)
    {
        public const string LayoutName = "Setting.Layout.json", GeneralName = "Setting.General.json", CaptureName = "Setting.Capture.json";

        /// <summary>
        /// 실행 파일 폴더와, Program Files에 설치했을 때 Windows가 대신 저장하는 VirtualStore를 함께 찾는다.
        /// Windows는 파일마다 따로 옮겨 저장하므로, 파일별로 더 최근에 바뀐 쪽을 쓴다. 원본은 읽기만 한다.
        /// </summary>
        public static LegacyFiles Find(string exeFolder, string localAppData)
        {
            string root = Path.GetPathRoot(exeFolder) ?? "";
            string virtualStore = Path.Combine(localAppData, "VirtualStore", exeFolder.Substring(root.Length));
            string Newest(string name) => new[] { virtualStore, exeFolder }.Select(f => Path.Combine(f, name)).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            // 잠긴 파일을 없는 것으로 보면 빈 설정을 가져오게 되므로 예외를 그대로 알린다.
            string Read(string path) => path == null ? null : File.ReadAllText(path);

            string layout = Newest(LayoutName), backup = Newest(LayoutName + ".bak"), general = Newest(GeneralName), capture = Newest(CaptureName);
            string first = layout ?? backup ?? general ?? capture;
            if (first == null) return null;
            return new LegacyFiles(Path.GetDirectoryName(first), Read(layout), Read(backup), Read(general), Read(capture));
        }
    }

    public sealed record ImportResult(LayoutDocument Layout, AppSettings Settings, bool RunOnStartup, IReadOnlyList<ImportIssue> Issues);

    /// <summary>2.x 설정을 3.x 문서로 옮긴다. 하나가 잘못돼도 나머지는 계속 옮긴다.</summary>
    public static class LegacyImporter
    {
        /// <param name="saveImage">그림을 저장하고 파일 이름을 돌려주는 함수. 알 수 없는 형식이면 null</param>
        public static ImportResult Import(LegacyFiles files, Func<byte[], string> saveImage, string homeName, string recoveredName)
        {
            var issues = new List<ImportIssue>();

            var layoutJson = TryParse(files.Layout);
            if (layoutJson == null && files.Layout == null && files.LayoutBackup == null) issues.Add(new ImportIssue(ImportIssueKind.LayoutMissing));
            else if (layoutJson == null)
            {
                layoutJson = TryParse(files.LayoutBackup);
                issues.Add(new ImportIssue(layoutJson == null ? ImportIssueKind.LayoutUnreadable : ImportIssueKind.LayoutFromBackup));
            }
            var layout = layoutJson == null ? LayoutDocument.CreateEmpty(homeName) : ImportLayout(layoutJson, saveImage, homeName, recoveredName, issues);

            var general = TryParse(files.General);
            if (general == null && files.General != null) issues.Add(new ImportIssue(ImportIssueKind.GeneralUnreadable));

            var settings = new AppSettings
            {
                // 필드가 없는 1.x 파일이나 손상된 파일은 "꺼짐"이 아니라 기본값(켜짐)으로 본다.
                General = new GeneralSettings { AutoUpdate = Bool(general, "AutoUpdate", true), Theme = Enumeration(layoutJson, "Theme", AppTheme.Dark) },
                Launcher = new LauncherSettings { Dock = Enumeration(layoutJson, "DockMode", DockPosition.BottomCenter) }
            };

            var capture = TryParse(files.Capture);
            if (capture == null && files.Capture != null) issues.Add(new ImportIssue(ImportIssueKind.CaptureUnreadable));
            settings = settings with { Capture = ImportCapture(capture), Hotkeys = ImportHotkeys(capture, issues) };

            return new ImportResult(layout, settings, Bool(general, "RunOnStartup", true), issues);
        }

        private static LayoutDocument ImportLayout(JObject root, Func<byte[], string> saveImage, string homeName, string recoveredName, List<ImportIssue> issues)
        {
            // 2.x는 페이지 이름으로 연결했다. 이름을 ID로 바꾼다.
            var pages = new List<Page>();
            var idByName = new Dictionary<string, Guid>();
            foreach (var o in Objects(root["PageProperties"]))
            {
                string pageName = Text(o, "PageName") ?? "";
                if (idByName.ContainsKey(pageName)) continue;

                string title = Text(o, "Title");
                var page = new Page { Id = Guid.NewGuid(), Name = string.IsNullOrWhiteSpace(title) ? pageName : title, ShowTitle = Bool(o, "VisibleTitle", true) };
                idByName[pageName] = page.Id;
                pages.Add(page);
                if (pageName != "Main" && Text(o, "CloseMode") == "Dispose") issues.Add(new ImportIssue(ImportIssueKind.BackNoLongerExits, page.Name));
            }
            if (!idByName.TryGetValue("Main", out var homeId))
            {
                var home = new Page { Id = Guid.NewGuid(), Name = homeName };
                homeId = idByName["Main"] = home.Id;
                pages.Insert(0, home);
            }

            var canvas = new CanvasSize(40 * Preset(root, "SizeModeWidth"), 20 * Preset(root, "SizeModeHeight"));
            var tilesByPage = pages.ToDictionary(p => p.Id, p => new List<Tile>());
            var orphans = new List<Tile>();
            foreach (var token in root["PageItemProperties"] as JArray ?? new JArray())
            {
                Tile tile;
                string pageName;
                try
                {
                    var o = (JObject) token;
                    pageName = Text(o, "PageName") ?? "";
                    tile = ImportTile(o, idByName, saveImage, issues);
                }
                catch (Exception e) when (LayoutJson.IsDataError(e))
                {
                    issues.Add(new ImportIssue(ImportIssueKind.TileUnreadable, Shorten(token.ToString(Formatting.None))));
                    continue;
                }

                if (LayoutEdits.IsFullyOutside(tile.Bounds, canvas)) issues.Add(new ImportIssue(ImportIssueKind.TileOutsidePage, tile.DisplayName));
                if (idByName.TryGetValue(pageName, out var pageId)) tilesByPage[pageId].Add(tile);
                else orphans.Add(tile);
            }

            if (orphans.Count > 0)
            {
                var recovered = new Page { Id = Guid.NewGuid(), Name = recoveredName };
                pages.Add(recovered);
                tilesByPage[recovered.Id] = orphans;
                issues.Add(new ImportIssue(ImportIssueKind.OrphanTiles, orphans.Count.ToString(CultureInfo.InvariantCulture)));
            }

            // 2.x 파일은 첫 항목이 가장 위에 보이고, 3.x는 마지막 항목이 가장 위다.
            return new LayoutDocument
            {
                HomePageId = homeId,
                Canvas = canvas,
                Pages = pages.Select(p => p with { Tiles = Enumerable.Reverse(tilesByPage[p.Id]).ToArray() }).ToArray()
            };
        }

        private static Tile ImportTile(JObject o, Dictionary<string, Guid> idByName, Func<byte[], string> saveImage, List<ImportIssue> issues)
        {
            string label = Text(o, "TextContent") ?? "";
            var bounds = new UnitRect(Int(o, "X"), Int(o, "Y"), Int(o, "Width"), Int(o, "Height"));
            if (bounds.Width < 1 || bounds.Height < 1) throw new FormatException("Size");

            double points = o["TextFont_Size"]?.Type == JTokenType.Float || o["TextFont_Size"]?.Type == JTokenType.Integer ? (double) o["TextFont_Size"] : 0;
            var tile = new Tile
            {
                Id = Guid.NewGuid(),
                Bounds = bounds,
                Label = label,
                Text = new TextStyle
                {
                    FontFamily = string.IsNullOrWhiteSpace(Text(o, "TextFont_Name")) ? null : Text(o, "TextFont_Name"),
                    Size = points > 0 ? Math.Round(points * 96 / 72, 2) : TextStyle.DefaultSize,
                    Bold = Bool(o, "TextFont_Bold", false),
                    Italic = Bool(o, "TextFont_Italic", false),
                    Underline = Bool(o, "TextFont_Underline", false),
                    Strikethrough = Bool(o, "TextFont_Strikeout", false),
                    Position = Enumeration(o, "TextAlign", TextPosition.MiddleCenter)
                },
                Action = ImportAction(o, label, idByName, issues)
            };

            string base64 = Text(o, "BackgroundImage");
            if (string.IsNullOrEmpty(base64)) return tile;
            string file = null;
            try
            {
                file = saveImage(Convert.FromBase64String(base64));
            }
            catch (FormatException)
            {
                // 아래에서 그림만 빠진 타일로 알린다.
            }
            if (file == null)
            {
                issues.Add(new ImportIssue(ImportIssueKind.ImageUnreadable, tile.DisplayName));
                return tile;
            }
            return tile with { Image = new TileImage(file, ImagePlacement.Fill) };
        }

        private static TileAction ImportAction(JObject o, string label, Dictionary<string, Guid> idByName, List<ImportIssue> issues)
        {
            if (Text(o, "ClickMode") == "Folder")
            {
                string link = Text(o, "LinkPageName") ?? "";
                if (idByName.TryGetValue(link, out var id)) return new OpenPage(id);
                issues.Add(new ImportIssue(ImportIssueKind.BrokenPageLink, $"{label} → {link}"));
                return new NoAction();
            }

            string path = Text(o, "FilePath") ?? "";
            if (string.IsNullOrWhiteSpace(path)) return new NoAction();

            // 2.x는 32비트였다. 64비트에서도 같은 폴더를 가리키도록 토큰을 바꾼다.
            path = ReplaceToken(path, "{ProgramFiles}", "{ProgramFilesX86}");
            path = ReplaceToken(path, "{CommonProgramFiles}", "{CommonProgramFilesX86}");
            if (path.IndexOf(@"\system32\", StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf("{System}", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                issues.Add(new ImportIssue(ImportIssueKind.System32Target, string.IsNullOrWhiteSpace(label) ? path : label));
            }
            return new OpenTarget(path, Text(o, "Arguments") ?? "", "", Bool(o, "StartWithAdministrator", false));
        }

        private static CaptureSettings ImportCapture(JObject o)
        {
            var d = new CaptureSettings();
            if (o == null) return d with { Format = "jpg" };

            string format = Text(o, "SaveImageFormat");
            string audio = Text(o, "AudioSource");
            return new CaptureSettings
            {
                DelaySeconds = Math.Min(CaptureSettings.MaxDelay, Math.Max(0, Int(o, "Timer"))),
                FullScreen = Enumeration(o, "FullScreenMode", FullScreenMode.MainMonitor),
                Format = CaptureSettings.Formats.Contains(format) ? format : "jpg",
                // 지금 연결되지 않은 드라이브라도 사용자가 고른 폴더를 그대로 둔다.
                ImageFolder = Text(o, "CaptureSaveDirectory"),
                RecordFolder = Text(o, "RecordSaveDirectory"),
                GifFps = Fps(Int(o, "GifFPS"), d.GifFps),
                VideoFps = Fps(Int(o, "VideoFPS"), d.VideoFps),
                AudioDevice = string.IsNullOrWhiteSpace(audio) || audio == "None" ? null : audio,
                PenMode = Enumeration(o, "EditDrawMode", PenMode.Pen),
                PenColor = string.IsNullOrWhiteSpace(Text(o, "EditLineColor")) ? d.PenColor : Text(o, "EditLineColor"),
                PenSize = Int(o, "EditLineSize") > 0 ? Math.Min(100, Int(o, "EditLineSize")) : d.PenSize
            };
        }

        private static readonly Dictionary<string, (AppCommand Command, HotkeyGesture Default)> LegacyHotkeys = new Dictionary<string, (AppCommand, HotkeyGesture)>
        {
            ["FullScreen"] = (AppCommand.CaptureFullScreen, new HotkeyGesture(HotkeyModifiers.Alt, '1')),
            ["ActiveProcess"] = (AppCommand.CaptureActiveWindow, new HotkeyGesture(HotkeyModifiers.Alt, '2')),
            ["Region"] = (AppCommand.CaptureRegion, new HotkeyGesture(HotkeyModifiers.Alt, '3')),
            ["RecordGif"] = (AppCommand.RecordGif, new HotkeyGesture(HotkeyModifiers.Alt, '4')),
            ["RecordVideo"] = (AppCommand.RecordVideo, new HotkeyGesture(HotkeyModifiers.Alt, '5')),
            ["RecordStart"] = (AppCommand.RecordStart, new HotkeyGesture(HotkeyModifiers.Ctrl, '1')),
            ["RecordStop"] = (AppCommand.RecordStop, new HotkeyGesture(HotkeyModifiers.Ctrl, '2'))
        };

        private static IReadOnlyDictionary<AppCommand, HotkeyGesture> ImportHotkeys(JObject capture, List<ImportIssue> issues)
        {
            // 2.x 사용자가 쓰던 단축키이므로 기본값도 그대로 이어 간다.
            var result = LegacyHotkeys.Values.ToDictionary(h => h.Command, h => h.Default);
            foreach (var o in Objects(capture?["HotKeyProperties"]))
            {
                if (!LegacyHotkeys.TryGetValue(Text(o, "CaptureMode") ?? "", out var known)) continue;

                result.Remove(known.Command);
                string key = Text(o, "Key");
                // None/None은 사용자가 지운 단축키, Escape는 2.x에서 지우다 남은 값이다.
                if (string.IsNullOrEmpty(key) || key == "None" || key == "Escape") continue;

                if (TryReadModifiers(Text(o, "Modifiers"), out var modifiers) && HotkeyGesture.TryParseLegacyKey(key, out int vk)) result[known.Command] = new HotkeyGesture(modifiers, vk);
                else issues.Add(new ImportIssue(ImportIssueKind.HotkeyDropped, $"{known.Command}: {Text(o, "Modifiers")}+{key}"));
            }
            if (!result.ContainsValue(AppSettings.DefaultToggle)) result[AppCommand.ToggleLauncher] = AppSettings.DefaultToggle;
            return result;
        }

        // 2.x는 조합 키를 이름("Alt") 또는 숫자("3" = Alt+Ctrl)로 저장했다.
        private static bool TryReadModifiers(string text, out HotkeyModifiers modifiers)
        {
            modifiers = HotkeyModifiers.None;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
            {
                modifiers = (HotkeyModifiers) (number & 15);
                return number >= 0 && number <= 15;
            }
            foreach (var part in text.Split(','))
            {
                switch (part.Trim())
                {
                    case "None": break;
                    case "Alt": modifiers |= HotkeyModifiers.Alt; break;
                    case "Control": modifiers |= HotkeyModifiers.Ctrl; break;
                    case "Shift": modifiers |= HotkeyModifiers.Shift; break;
                    case "Windows": modifiers |= HotkeyModifiers.Win; break;
                    default: return false;
                }
            }
            return true;
        }

        private static JObject TryParse(string json)
        {
            if (json == null) return null;
            try { return JsonText.ParseObject(json); }
            catch (JsonException) { return null; }
        }

        private static int Preset(JObject o, string name)
        {
            switch (Text(o, name))
            {
                case "Small": return 1;
                case "Medium": return 2;
                case "Large": return 3;
                case "XLarge": return 4;
                default: return 1;
            }
        }

        private static string ReplaceToken(string text, string from, string to)
        {
            int index = text.IndexOf(from, StringComparison.OrdinalIgnoreCase);
            return index < 0 ? text : text.Substring(0, index) + to + text.Substring(index + from.Length);
        }

        private static IEnumerable<JObject> Objects(JToken token) => (token as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>();
        private static string Text(JObject o, string name) => o?[name]?.Type == JTokenType.String ? (string) o[name] : null;
        private static bool Bool(JObject o, string name, bool fallback) => o?[name]?.Type == JTokenType.Boolean ? (bool) o[name] : fallback;
        private static int Int(JObject o, string name)
        {
            if (o[name]?.Type != JTokenType.Integer && o[name]?.Type != JTokenType.Float) return 0;
            double value = (double) o[name];
            return value >= int.MinValue && value <= int.MaxValue ? (int) value : 0;
        }
        private static int Fps(int value, int fallback) => value < 1 ? fallback : Math.Min(60, value);
        private static string Shorten(string s) => s.Length <= 80 ? s : s.Substring(0, 80) + "…";

        private static T Enumeration<T>(JObject o, string name, T fallback) where T : struct =>
            Enum.TryParse(Text(o, name), out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
    }
}

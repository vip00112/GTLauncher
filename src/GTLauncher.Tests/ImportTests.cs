using System;
using System.IO;
using System.Linq;
using GTLauncher.Core.Import;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Settings;
using GTLauncher.Core.Storage;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GTLauncher.Tests
{
    public class ImportTests
    {
        private static readonly string Png = Convert.ToBase64String(new byte[] { 0x89, (byte) 'P', (byte) 'N', (byte) 'G', 1, 2, 3, 4 });

        private static JObject Item(string text, string page = "Main") => JObject.FromObject(new
        {
            PageName = page, BackgroundImage = (string) null, TextContent = text, TextAlign = "BottomRight",
            TextFont_Name = "굴림", TextFont_Size = 9.0, TextFont_Bold = true, TextFont_Italic = false, TextFont_Strikeout = false, TextFont_Underline = false,
            ClickMode = "Excute", StartWithAdministrator = false, FilePath = @"C:\app\a.exe", Arguments = "-a", LinkPageName = "", X = 10, Y = 20, Width = 100, Height = 30
        });

        private static JObject LayoutFile(params JObject[] items) => new JObject
        {
            ["Theme"] = "Light", ["DockMode"] = "TopLeft", ["SizeModeWidth"] = "Large", ["SizeModeHeight"] = "Small",
            ["PageProperties"] = new JArray(
                JObject.FromObject(new { PageName = "Main", Title = "메인", VisibleTitle = true, VisibleBackButton = true, CloseMode = "Dispose" }),
                JObject.FromObject(new { PageName = "Work", Title = "", VisibleTitle = false, VisibleBackButton = true, CloseMode = "Hide" })),
            ["PageItemProperties"] = new JArray(items)
        };

        private static ImportResult Run(string layout, string general = null, string capture = null, string backup = null) =>
            LegacyImporter.Import(new LegacyFiles("x", layout, backup, general, capture), ImageName, "Main", "Recovered");

        private static string ImageName(byte[] data) => ImageStore.DetectExtension(data) == null ? null : "image" + ImageStore.DetectExtension(data);

        [Fact]
        public void A_normal_file_is_converted()
        {
            var folder = Item("업무 폴더");
            folder["ClickMode"] = "Folder";
            folder["LinkPageName"] = "Work";
            var picture = Item("그림", "Work");
            picture["BackgroundImage"] = Png;
            picture["TextFont_Size"] = 8.25;

            var r = Run(LayoutFile(Item("위"), Item("아래"), folder, picture).ToString());
            Assert.Empty(r.Issues);
            Assert.Equal((new CanvasSize(120, 20), DockPosition.TopLeft, AppTheme.Light), (r.Layout.Canvas, r.Settings.Launcher.Dock, r.Settings.General.Theme));
            Assert.Equal(new[] { "메인", "Work" }, r.Layout.Pages.Select(p => p.Name));

            // 2.x에서 가장 위에 보이던 첫 항목은 마지막에 온다.
            Assert.Equal(new[] { "업무 폴더", "아래", "위" }, r.Layout.Home.Tiles.Select(t => t.Label));
            Assert.Equal(new OpenPage(r.Layout.Pages[1].Id), r.Layout.Home.Tiles[0].Action);

            var top = r.Layout.Home.Tiles[2];
            Assert.Equal(new UnitRect(10, 20, 100, 30), top.Bounds);
            Assert.Equal((12.0, true, TextPosition.BottomRight, "굴림"), (top.Text.Size, top.Text.Bold, top.Text.Position, top.Text.FontFamily));
            Assert.Equal(new OpenTarget(@"C:\app\a.exe", "-a"), top.Action);

            var imported = r.Layout.Pages[1].Tiles.Single();
            Assert.Equal((new TileImage("image.png", ImagePlacement.Fill), 11.0), (imported.Image, imported.Text.Size));
        }

        [Fact]
        public void Damage_is_limited_to_the_damaged_tile()
        {
            var badImage = Item("그림 손상");
            badImage["BackgroundImage"] = "%%%";
            var unknownImage = Item("모르는 형식");
            unknownImage["BackgroundImage"] = Convert.ToBase64String(new byte[20]);
            var noSize = Item("크기 없음");
            noSize.Remove("Width");
            var file = LayoutFile(Item("1"), badImage, noSize, unknownImage, Item("5"));
            ((JArray) file["PageItemProperties"]).Insert(1, JValue.CreateNull());

            var r = Run(file.ToString());
            Assert.Equal(new[] { "5", "모르는 형식", "그림 손상", "1" }, r.Layout.Home.Tiles.Select(t => t.Label));
            Assert.Equal(new[] { ImportIssueKind.TileUnreadable, ImportIssueKind.ImageUnreadable, ImportIssueKind.TileUnreadable, ImportIssueKind.ImageUnreadable }, r.Issues.Select(i => i.Kind));
        }

        [Fact]
        public void Links_orphans_outside_tiles_and_system_paths_are_reported()
        {
            var broken = Item("끊긴 링크");
            broken["ClickMode"] = "Folder";
            broken["LinkPageName"] = "지워진 페이지";
            var outside = Item("바깥");
            outside["X"] = 5000;
            var system = Item("시스템");
            system["FilePath"] = @"C:\Windows\System32\cmd.exe";
            var program = Item("프로그램");
            program["FilePath"] = @"{programfiles}\App\a.exe";

            var r = Run(LayoutFile(broken, outside, system, program, Item("미아", "없는 페이지")).ToString());
            Assert.Equal(new[] { ImportIssueKind.BrokenPageLink, ImportIssueKind.TileOutsidePage, ImportIssueKind.System32Target, ImportIssueKind.OrphanTiles }, r.Issues.Select(i => i.Kind));
            Assert.Equal("미아", r.Layout.Pages.Single(p => p.Name == "Recovered").Tiles.Single().Label);
            Assert.Equal(@"{ProgramFilesX86}\App\a.exe", ((OpenTarget) r.Layout.Home.Tiles[0].Action).Target);
        }

        [Fact]
        public void A_truncated_layout_uses_the_backup_or_reports_it()
        {
            string good = LayoutFile(Item("1")).ToString();
            string cut = good.Substring(0, good.Length / 2);
            Assert.Equal(ImportIssueKind.LayoutFromBackup, Run(cut, backup: good).Issues.Single().Kind);
            var lost = Run(cut);
            Assert.Equal(ImportIssueKind.LayoutUnreadable, lost.Issues.Single().Kind);
            Assert.Single(lost.Layout.Pages);
            // 저장 도중 꺼져 백업만 남은 경우와, 레이아웃 파일이 아예 없는 경우
            var onlyBackup = Run(null, backup: good);
            Assert.Equal(ImportIssueKind.LayoutFromBackup, onlyBackup.Issues.Single().Kind);
            Assert.Single(onlyBackup.Layout.Home.Tiles);
            Assert.Equal(ImportIssueKind.LayoutMissing, Run(null, general: "{}").Issues.Single().Kind);
        }

        [Theory]
        [InlineData("99999999999")]
        [InlineData("-1e300")]
        [InlineData("123456789012345678901234567890")]
        public void Numbers_out_of_range_do_not_stop_the_import(string number) =>
            Assert.Equal(0, Run(LayoutFile(Item("1")).ToString(), capture: "{\"Timer\":" + number + "}").Settings.Capture.DelaySeconds);

        [Fact]
        public void Each_file_is_taken_from_the_place_where_it_is_newest()
        {
            using var t = new TempFolder();
            string exe = t[@"Program Files (x86)\GTLauncher"], redirected = Path.Combine("local", "VirtualStore", exe.Substring(Path.GetPathRoot(exe).Length));
            File.SetLastWriteTimeUtc(t.Write(@"Program Files (x86)\GTLauncher\Setting.Layout.json", "layout"), DateTime.UtcNow.AddDays(-1));
            t.Write(Path.Combine(redirected, "Setting.Capture.json"), "capture");
            var files = LegacyFiles.Find(exe, t["local"]);
            Assert.Equal(("layout", "capture"), (files.Layout, files.Capture));
        }

        [Theory]
        [InlineData(null, true, true)]
        [InlineData("{\"RunOnStartup\":false,\"AutoUpdate\":false}", false, false)]
        [InlineData("{\"RunOnStartup\":false}", false, true)]
        [InlineData("{ broken", true, true)]
        public void Unknown_general_settings_count_as_on(string json, bool startup, bool update)
        {
            var r = Run(LayoutFile().ToString(), json);
            Assert.Equal((startup, update), (r.RunOnStartup, r.Settings.General.AutoUpdate));
        }

        [Fact]
        public void Hotkeys_accept_names_numbers_and_cleared_entries()
        {
            string capture = @"{ ""Timer"": 3, ""SaveImageFormat"": ""png"", ""CaptureSaveDirectory"": ""Z:\\없음"", ""AudioSource"": ""None"", ""EditLineColor"": ""Red"",
                ""HotKeyProperties"": [
                    { ""CaptureMode"": ""None"", ""Modifiers"": ""None"", ""Key"": ""None"" },
                    { ""CaptureMode"": ""FullScreen"", ""Modifiers"": ""Alt"", ""Key"": ""D1"" },
                    { ""CaptureMode"": ""ActiveProcess"", ""Modifiers"": ""None"", ""Key"": ""None"" },
                    { ""CaptureMode"": ""Region"", ""Modifiers"": ""Alt"", ""Key"": ""Escape"" },
                    { ""CaptureMode"": ""RecordStart"", ""Modifiers"": ""3"", ""Key"": ""D1"" },
                    { ""CaptureMode"": ""RecordStop"", ""Modifiers"": ""6"", ""Key"": ""D2"" } ] }";
            var r = Run(LayoutFile().ToString(), null, capture);
            var keys = r.Settings.Hotkeys;
            Assert.Equal("Alt+1", keys[AppCommand.CaptureFullScreen].ToString());
            Assert.Equal("Ctrl+Alt+1", keys[AppCommand.RecordStart].ToString());
            Assert.Equal("Ctrl+Shift+2", keys[AppCommand.RecordStop].ToString());
            Assert.False(keys.ContainsKey(AppCommand.CaptureActiveWindow) || keys.ContainsKey(AppCommand.CaptureRegion));
            Assert.Equal("Alt+4", keys[AppCommand.RecordGif].ToString());
            Assert.Equal((3, "png", @"Z:\없음", null), (r.Settings.Capture.DelaySeconds, r.Settings.Capture.Format, r.Settings.Capture.ImageFolder, r.Settings.Capture.AudioDevice));
        }

        [Fact]
        public void The_newer_of_the_install_folder_and_virtual_store_is_used()
        {
            using var t = new TempFolder();
            string exe = t["Program Files (x86)\\GTLauncher"];
            string relative = exe.Substring(Path.GetPathRoot(exe).Length);
            Assert.Null(LegacyFiles.Find(exe, t["local"]));

            string old = t.Write(@"Program Files (x86)\GTLauncher\Setting.Layout.json", "old");
            string redirected = t.Write(Path.Combine("local", "VirtualStore", relative, "Setting.Layout.json"), "new");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
            Assert.Equal("new", LegacyFiles.Find(exe, t["local"]).Layout);
            File.SetLastWriteTimeUtc(redirected, DateTime.UtcNow.AddDays(-2));
            Assert.Equal("old", LegacyFiles.Find(exe, t["local"]).Layout);
        }
    }
}

using System;
using System.IO;
using System.Linq;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Settings;
using GTLauncher.Core.Storage;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GTLauncher.Tests
{
    public class StorageTests
    {
        private static DocumentStore<LayoutDocument> Store(TempFolder t) =>
            new DocumentStore<LayoutDocument>(t["layout.json"], t["backups"], LayoutJson.Read, LayoutJson.Write);

        private static LayoutDocument Sample(int tiles = 4)
        {
            var doc = LayoutDocument.CreateEmpty("메인").AddPage("업무 \"A\"", out var page);
            return doc.AddTiles(doc.HomePageId, Enumerable.Range(0, tiles).Select(i => new Tile
            {
                Id = Guid.NewGuid(),
                Bounds = new UnitRect(i * 10, 0, 100, 30),
                Label = "타일\n" + i,
                Text = new TextStyle { FontFamily = "굴림", Size = 11.33, Bold = i % 2 == 0, Position = TextPosition.TopLeft, Color = "#112233" },
                Image = i == 1 ? new TileImage("abc.png", ImagePlacement.Fit) : null,
                Action = i == 0 ? new OpenPage(page.Id) : i == 1 ? new NoAction() : (TileAction) new OpenTarget(@"C:\a b\2026-12-30T01:02:03.exe", "-x \"y\"", @"C:\w", true)
            }));
        }

        [Fact]
        public void Layout_round_trips_without_change()
        {
            string json = LayoutJson.Write(Sample());
            var read = LayoutJson.Read(json);
            Assert.Equal(ParseState.Ok, read.State);
            Assert.Equal(json, LayoutJson.Write(read.Value));
        }

        [Fact]
        public void One_bad_tile_does_not_affect_others_and_is_written_back()
        {
            var root = JObject.Parse(LayoutJson.Write(Sample()));
            var tiles = (JArray) root["pages"][0]["tiles"];
            tiles[1]["width"] = "넓게";
            tiles[2]["action"]["kind"] = "future-kind";
            tiles.Add(JValue.CreateNull());
            using var t = new TempFolder();
            t.Write("layout.json", root.ToString());

            var store = Store(t);
            var loaded = store.Load();
            Assert.Equal((LoadState.Ok, 3, 2), (loaded.State, loaded.UnreadableCount, loaded.Value.Home.Tiles.Count));

            var home = loaded.Value.Home;
            Assert.True(store.Save(loaded.Value.ReplacePage(home with { Name = "바뀐 이름" })).IsOk);
            string saved = File.ReadAllText(t["layout.json"]);
            Assert.Contains("넓게", saved);
            Assert.Contains("future-kind", saved);
            Assert.Equal(3, Store(t).Load().UnreadableCount);
        }

        [Theory]
        [InlineData("")]
        [InlineData("{ \"schemaVersion\": 1, \"pages\": [ { \"id\"")]
        [InlineData("[]")]
        [InlineData("{}")]
        [InlineData("{ \"pages\": [] } trailing")]
        public void A_damaged_file_is_never_overwritten_until_the_user_decides(string content)
        {
            using var t = new TempFolder();
            t.Write("layout.json", content);
            var store = Store(t);

            Assert.Equal(LoadState.Damaged, store.Load().State);
            Assert.Equal(SaveState.Blocked, store.Save(Sample()).State);
            Assert.Equal(content, File.ReadAllText(t["layout.json"]));

            Assert.True(store.ReplaceUnreadable(Sample()).IsOk);
            Assert.Equal(content, File.ReadAllText(Directory.GetFiles(t.Path, "layout.json.unreadable-*").Single()));
            Assert.Equal(LoadState.Ok, Store(t).Load().State);
        }

        [Fact]
        public void A_locked_file_blocks_saving()
        {
            using var t = new TempFolder();
            Store(t).Save(Sample());
            string before = File.ReadAllText(t["layout.json"]);
            var store = Store(t);
            using (new FileStream(t["layout.json"], FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Equal(LoadState.Unreadable, store.Load().State);
            }
            Assert.Equal(SaveState.Blocked, store.Save(Sample()).State);
            Assert.Equal(before, File.ReadAllText(t["layout.json"]));
        }

        [Fact]
        public void A_file_from_a_newer_version_is_not_changed()
        {
            using var t = new TempFolder();
            t.Write("layout.json", LayoutJson.Write(Sample()).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2"));
            var store = Store(t);
            Assert.Equal(LoadState.NewerSchema, store.Load().State);
            Assert.Equal(SaveState.Blocked, store.Save(Sample()).State);
        }

        [Fact]
        public void Many_quick_saves_do_not_push_out_the_version_from_before_the_session()
        {
            using var t = new TempFolder();
            Store(t).Save(Sample(9));
            var store = Store(t);
            var doc = store.Load().Value;
            for (int i = 0; i < 50; i++)
            {
                doc = doc.UpdateTiles(doc.HomePageId, doc.Home.Tiles.Select(x => x.Id).ToList(), x => x with { Label = "저장 " + i });
                Assert.Equal(SaveState.Saved, store.Save(doc).State);
            }
            Assert.Equal(SaveState.Unchanged, store.Save(doc).State);
            var backup = LayoutJson.Read(File.ReadAllText(Directory.GetFiles(t["backups"]).Single()));
            Assert.StartsWith("타일", backup.Value.Home.Tiles[0].Label);
        }

        [Fact]
        public void The_newest_readable_backup_is_offered()
        {
            using var t = new TempFolder();
            Store(t).Save(Sample(2));
            var store = Store(t);
            store.Load();
            store.Save(Sample(5));
            t.Write("layout.json", "broken");

            Assert.Equal(LoadState.Damaged, store.Load().State);
            Assert.Equal(2, store.FindBackup().Value.Value.Home.Tiles.Count);
        }

        [Fact]
        public void A_missing_file_with_a_previous_copy_is_not_treated_as_a_first_run()
        {
            using var t = new TempFolder();
            Assert.Equal(LoadState.Missing, Store(t).Load().State);
            t.Write("layout.json.prev", LayoutJson.Write(Sample(3)));
            var store = Store(t);
            Assert.Equal(LoadState.Damaged, store.Load().State);
            Assert.Equal(3, store.FindBackup().Value.Value.Home.Tiles.Count);
        }

        [Fact]
        public void Save_failure_is_reported_and_keeps_the_old_file()
        {
            using var t = new TempFolder();
            var store = Store(t);
            store.Save(Sample(1));
            string before = File.ReadAllText(t["layout.json"]);
            using (new FileStream(t["layout.json"], FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Equal(SaveState.Failed, store.Save(Sample(2)).State);
            }
            Assert.Equal(before, File.ReadAllText(t["layout.json"]));
            Assert.Empty(Directory.GetFiles(t.Path, "*.tmp"));
        }

        [Fact]
        public void Settings_round_trip_and_bad_values_fall_back_one_by_one()
        {
            var settings = new AppSettings
            {
                General = new GeneralSettings { AutoUpdate = false, Language = "ko", Theme = AppTheme.Light },
                Launcher = new LauncherSettings { Dock = DockPosition.TopRight, Monitor = @"\\.\DISPLAY2", CellAdjust = 3, AlwaysOnTop = true },
                Capture = new CaptureSettings { ImageFolder = @"E:\없는 드라이브", AudioDevice = "마이크(USB)", GifFps = 20 },
                Hotkeys = new System.Collections.Generic.Dictionary<AppCommand, HotkeyGesture> { [AppCommand.CaptureRegion] = new HotkeyGesture(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x2C) }
            };
            string json = SettingsJson.Write(settings);
            Assert.Equal(json, SettingsJson.Write(SettingsJson.Read(json).Value));

            var root = JObject.Parse(json);
            root["launcher"]["dock"] = "Nowhere";
            root["capture"]["gifFps"] = 100000000000;
            root["hotkeys"]["CaptureRegion"] = "Ctrl+없는키";
            // 3.0.0에만 있던 단축키
            root["hotkeys"]["ToggleLauncher"] = "Ctrl+Alt+G";
            var read = SettingsJson.Read(root.ToString()).Value;
            Assert.Equal((DockPosition.BottomCenter, 60, 0, 3), (read.Launcher.Dock, read.Capture.GifFps, read.Hotkeys.Count, read.Launcher.CellAdjust));
        }

        [Fact]
        public void Images_are_stored_once_and_unused_old_ones_are_removed()
        {
            using var t = new TempFolder();
            var store = new ImageStore(t["images"]);
            byte[] png = { 0x89, (byte) 'P', (byte) 'N', (byte) 'G', 1, 2, 3, 4, 5 }, gif = { (byte) 'G', (byte) 'I', (byte) 'F', (byte) '8', 1, 2, 3, 4 };
            string a = store.Add(png), b = store.Add(gif);
            Assert.Equal(a, store.Add(png));
            Assert.Equal(2, Directory.GetFiles(t["images"]).Length);
            Assert.Null(store.Add(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
            Assert.Null(store.GetPath(@"..\layout.json"));

            foreach (var f in Directory.GetFiles(t["images"])) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-40));
            store.RemoveUnused(new[] { "backup that mentions " + a });
            Assert.NotNull(store.GetPath(a));
            Assert.Null(store.GetPath(b));
        }

        [Fact]
        public void Starting_empty_keeps_the_newest_good_copy()
        {
            using var t = new TempFolder();
            var store = Store(t);
            store.Save(Sample(1));
            store.Save(Sample(5));
            store.Save(Sample(6));
            t.Write("layout.json", "broken");
            store.Load();
            Assert.True(store.ReplaceUnreadable(LayoutDocument.CreateEmpty("x")).IsOk);
            Assert.Equal(5, store.FindBackup().Value.Value.Home.Tiles.Count);
        }

        [Fact]
        public void A_version_written_by_someone_else_is_kept()
        {
            using var t = new TempFolder();
            var store = Store(t);
            store.Save(Sample(1));
            store.Save(Sample(2));
            t.Write("layout.json", LayoutJson.Write(Sample(7)));

            var saved = store.Save(Sample(3));
            Assert.Equal(7, LayoutJson.Read(File.ReadAllText(saved.OtherVersion)).Value.Home.Tiles.Count);
            Assert.Null(store.Save(Sample(4)).OtherVersion);
            Assert.Equal(4, Store(t).Load().Value.Home.Tiles.Count);
        }

        [Fact]
        public void A_layout_saved_by_a_newer_version_meanwhile_is_not_overwritten()
        {
            using var t = new TempFolder();
            var store = Store(t);
            store.Save(Sample(1));
            string newer = LayoutJson.Write(Sample(7)).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99");
            t.Write("layout.json", newer);

            Assert.Equal(SaveState.Blocked, store.Save(Sample(2)).State);
            Assert.Equal(SaveState.Blocked, store.Save(Sample(3)).State);
            Assert.Equal(newer, File.ReadAllText(t["layout.json"]));
        }

        [Fact]
        public void Data_that_became_read_only_is_moved_once_and_stays_there()
        {
            using var t = new TempFolder();
            Directory.CreateDirectory(t["app"]);
            t.Write(@"app\Data\layout.json", "mine");
            t.Write(@"app\Data\images\a.png", "image");
            // 같은 이름의 폴더를 만들어 쓰기 시험이 실패하게 한다.
            Directory.CreateDirectory(t[@"app\Data\.write-test"]);
            var moved = DataFolder.Resolve(t["app"], t["appdata"]);
            Assert.Equal(t[@"app\Data"], moved.MovedFrom);
            Assert.Equal("mine", File.ReadAllText(moved.LayoutFile));
            Assert.Equal("image", File.ReadAllText(Path.Combine(moved.Images, "a.png")));

            Directory.Delete(t[@"app\Data\.write-test"]);
            var next = DataFolder.Resolve(t["app"], t["appdata"]);
            Assert.Equal((moved.Path, null), (next.Path, next.MovedFrom));
            Assert.Equal(t[@"app\Data"], next.Unused);
        }

        [Fact]
        public void Data_stays_beside_the_exe_and_copies_do_not_share_it()
        {
            using var t = new TempFolder();
            Directory.CreateDirectory(t["one"]);
            Directory.CreateDirectory(t["two"]);
            var one = DataFolder.Resolve(t["one"], t["appdata"]);
            Assert.True(one.IsPortable);
            Assert.NotEqual(one.Path, DataFolder.Resolve(t["two"], t["appdata"]).Path);
            Assert.NotEqual(one.Path, DataFolder.Resolve(t["one"], t["appdata"], "test").Path);

            // 폴더를 만들 수 없는 위치를 흉내 낸다.
            File.WriteAllText(t["file"], "");
            var readOnly = DataFolder.Resolve(t["file"], t["appdata"]);
            Assert.False(readOnly.IsPortable);
            Assert.StartsWith(t["appdata"], readOnly.Path);
        }
    }
}

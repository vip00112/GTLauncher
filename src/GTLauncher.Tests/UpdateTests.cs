using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GTLauncher.Core.Update;
using GTLauncher.Updater;
using Xunit;

namespace GTLauncher.Tests
{
    public class UpdateTests
    {
        private static string Release(string tag, string assets) => $"{{\"tag_name\":\"{tag}\",\"assets\":[{assets}]}}";

        private static string Asset(string name, string extra = "") => $"{{\"id\":99999999999,\"name\":\"{name}\",\"size\":10,\"browser_download_url\":\"https://example.com/{name}\"{extra}}}";

        [Fact]
        public void The_release_package_and_both_checksum_sources_are_found()
        {
            var r = ReleaseInfo.Parse(Release("3.1", Asset("SHA256SUMS.txt") + "," + Asset("GTLauncher_3.1.0.zip", ",\"digest\":\"sha256:ABCD\"")));
            Assert.Equal((new Version(3, 1, 0, 0), "GTLauncher_3.1.0.zip", "abcd"), (r.Version, r.PackageName, r.Digest));
            Assert.EndsWith("SHA256SUMS.txt", r.ChecksumsUrl);
        }

        [Theory]
        [InlineData("v3.1.0")]
        [InlineData("3.1.0-beta")]
        public void Unusual_tags_are_ignored(string tag) => Assert.Null(ReleaseInfo.Parse(Release(tag, Asset("GTLauncher_3.1.0.zip"))));

        [Fact]
        public void Bad_responses_are_ignored()
        {
            Assert.Null(ReleaseInfo.Parse("not json"));
            Assert.Null(ReleaseInfo.Parse("{\"message\":\"rate limit\"}"));
            Assert.Null(ReleaseInfo.Parse(Release("3.1.0", Asset("other.zip"))));
            Assert.Null(ReleaseInfo.Parse(Release("3.1.0", Asset("GTLauncher_3.zip").Replace("https:", "http:"))));
        }

        [Fact]
        public void A_package_needs_a_matching_checksum()
        {
            using var t = new TempFolder();
            string file = t.Write("a.zip", "hello");
            const string hash = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";
            Assert.True(UpdatePackage.IsTrusted(file, null, hash.ToUpperInvariant()));
            Assert.False(UpdatePackage.IsTrusted(file, null, null));
            Assert.False(UpdatePackage.IsTrusted(file, hash, new string('0', 64)));
            Assert.Equal(hash, ReleaseInfo.FindChecksum($"{new string('1', 64)}  b.zip\r\n{hash} *a.zip\r\n", "a.zip"));
            Assert.Null(ReleaseInfo.FindChecksum(hash + "  b.zip", "a.zip"));
        }

        [Fact]
        public void Packages_that_escape_the_folder_or_lack_the_app_are_rejected()
        {
            using var t = new TempFolder();
            Assert.Throws<InvalidDataException>(() => UpdatePackage.Extract(Zip(t["1.zip"], "GTLauncher.exe", "../evil.txt"), t["a\\out"]));
            Assert.False(File.Exists(t["a\\evil.txt"]));
            Assert.Throws<InvalidDataException>(() => UpdatePackage.Extract(Zip(t["2.zip"], "readme.txt"), t["b"]));
            UpdatePackage.Extract(Zip(t["3.zip"], "GTLauncher.exe", "ko/", "ko/a.dll"), t["c"]);
            Assert.True(File.Exists(t["c\\ko\\a.dll"]));
        }

        [Fact]
        public void Swap_replaces_files_removes_obsolete_ones_and_leaves_user_files()
        {
            using var t = Install();
            new FileSwap(t["app"], t.Path, 0).Apply();
            Assert.Equal("new", File.ReadAllText(t[@"app\GTLauncher.exe"]));
            Assert.Equal("new", File.ReadAllText(t[@"app\ko\added.dll"]));
            Assert.False(File.Exists(t[@"app\gone.dll"]));
            Assert.Equal("user", File.ReadAllText(t[@"app\Data\layout.json"]));
            Assert.Equal("user", File.ReadAllText(t[@"app\unknown.dll"]));
        }

        [Fact]
        public void A_locked_file_restores_everything()
        {
            using var t = Install();
            using (new FileStream(t[@"app\Core.dll"], FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.ThrowsAny<Exception>(() => new FileSwap(t["app"], t.Path, 0).Apply());
            }
            AssertOldVersion(t);
        }

        [Fact]
        public void A_version_that_does_not_start_can_be_rolled_back()
        {
            using var t = Install();
            var swap = new FileSwap(t["app"], t.Path, 0);
            swap.Apply();
            swap.Rollback();
            AssertOldVersion(t);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public void An_update_stopped_at_any_step_is_restored_by_a_new_process(int steps)
        {
            using var t = Install();
            // 교체를 시작한 뒤 파일을 몇 개만 옮기고 전원이 꺼진 상태를 만든다.
            t.Write("added.txt", "ko\\added.dll\r\n");
            var moves = new[] { ("app", "old", "Core.dll"), ("new", "app", "Core.dll"), ("app", "old", "files.txt"), ("new", "app", "files.txt"), ("new", "app", @"ko\added.dll"), ("app", "old", "GTLauncher.exe") };
            foreach (var (from, to, name) in moves.Take(steps))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(t[to + "\\" + name]));
                File.Move(t[from + "\\" + name], t[to + "\\" + name]);
            }

            var swap = new FileSwap(t["app"], t.Path, 0);
            Assert.True(swap.IsInterrupted);
            swap.Rollback();
            AssertOldVersion(t);
            Assert.StartsWith("GTLauncher.exe", File.ReadAllText(t[@"app\files.txt"]));
            Assert.Contains("gone.dll", File.ReadAllText(t[@"app\files.txt"]));
            Assert.False(swap.IsInterrupted);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Files_installed_by_the_user_after_a_failure_are_not_replaced_by_old_ones(bool sameVersion)
        {
            using var t = Install();
            StopHalfway(t);
            Assert.False(new FileSwap(t["app"], t.Path, 0).IsReinstalled());

            // 되돌리기가 일부만 된 뒤 새로 내려받아 덮어쓴다.
            string downloaded = sameVersion ? "new" : "newest";
            foreach (var name in new[] { "GTLauncher.exe", "Core.dll" }) t.Write(@"app\" + name, downloaded);
            var swap = new FileSwap(t["app"], t.Path, 0);
            Assert.True(swap.IsReinstalled());
            swap.Discard();
            Assert.False(swap.IsInterrupted);
            Assert.Equal(downloaded, File.ReadAllText(t[@"app\Core.dll"]));
        }

        [Fact]
        public void A_newer_version_is_recognised_even_if_the_file_still_swapped_did_not_change_in_it()
        {
            using var t = Install();
            StopHalfway(t);
            // 되돌리지 못한 Core.dll은 새로 받은 버전에서도 내용이 같다.
            t.Write(@"app\GTLauncher.exe", "newest");
            Assert.True(new FileSwap(t["app"], t.Path, 0).IsReinstalled());
        }

        [Fact]
        public void A_partly_finished_rollback_is_not_mistaken_for_a_reinstall()
        {
            using var t = Install();
            StopHalfway(t);
            var next = new FileSwap(t["app"], t.Path, 0);
            Assert.False(next.IsReinstalled());
            next.Rollback();
            AssertOldVersion(t);
        }

        [Fact]
        public void A_damaged_list_does_not_stop_the_recovery()
        {
            using var t = Install();
            t.Write("added.txt", "\0\0\0\0\r\n");
            var swap = new FileSwap(t["app"], t.Path, 0);
            swap.Rollback();
            Assert.False(swap.IsInterrupted);
            AssertOldVersion(t);
        }

        // 다 바꾼 뒤 되돌리다가 파일 하나가 잠겨 멈춘 상태
        private static void StopHalfway(TempFolder t)
        {
            var swap = new FileSwap(t["app"], t.Path, 0);
            swap.Apply();
            using (new FileStream(t[@"app\Core.dll"], FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Throws<RollbackException>(() => swap.Rollback());
            }
        }

        [Fact]
        public void A_rollback_that_fails_halfway_can_be_finished_later()
        {
            using var t = Install();
            var swap = new FileSwap(t["app"], t.Path, 0);
            swap.Apply();
            Assert.False(swap.IsInterrupted);
            using (new FileStream(t[@"app\Core.dll"], FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Throws<RollbackException>(() => swap.Rollback());
            }
            var next = new FileSwap(t["app"], t.Path, 0);
            Assert.True(next.IsInterrupted);
            next.Rollback();
            AssertOldVersion(t);
        }

        private static void AssertOldVersion(TempFolder t)
        {
            foreach (var name in new[] { "GTLauncher.exe", "Core.dll", "gone.dll" }) Assert.Equal("old", File.ReadAllText(t[@"app\" + name]));
            Assert.False(File.Exists(t[@"app\ko\added.dll"]));
        }

        private static TempFolder Install()
        {
            var t = new TempFolder();
            foreach (var name in new[] { "GTLauncher.exe", "Core.dll", "gone.dll" }) t.Write(@"app\" + name, "old");
            t.Write(@"app\files.txt", "GTLauncher.exe\r\nCore.dll\r\ngone.dll\r\nfiles.txt\r\n..\\outside.txt\r\nC:\\Windows\\win.ini\r\n");
            t.Write(@"app\Data\layout.json", "user");
            t.Write(@"app\unknown.dll", "user");
            foreach (var name in new[] { "GTLauncher.exe", "Core.dll", @"ko\added.dll" }) t.Write(@"new\" + name, "new");
            t.Write(@"new\files.txt", "GTLauncher.exe\r\nCore.dll\r\nko/added.dll\r\nfiles.txt\r\n");
            return t;
        }

        private static string Zip(string path, params string[] entries)
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var name in entries)
                {
                    var entry = zip.CreateEntry(name);
                    if (name.EndsWith("/")) continue;
                    using (var writer = new StreamWriter(entry.Open())) writer.Write(name);
                }
            }
            return path;
        }
    }
}

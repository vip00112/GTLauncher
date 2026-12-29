using System;
using GTLauncher.Core.Capture;
using GTLauncher.Core.Launch;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Settings;
using Xunit;

namespace GTLauncher.Tests
{
    public class RuleTests
    {
        [Theory]
        [InlineData("\"C:\\My App\\a.exe\"", @"C:\My App\a.exe", @"C:\My App", false)]
        [InlineData(@"{Desktop}\a.txt", @"[Desktop]\a.txt", "[Desktop]", false)]
        [InlineData(@"{unknown}\a", @"{unknown}\a", "{unknown}", false)]
        [InlineData("{MyComputer}", "shell:MyComputerFolder", "", true)]
        [InlineData("https://example.com/?a={Desktop}", "https://example.com/?a=[Desktop]", "", true)]
        [InlineData("ms-settings:display", "ms-settings:display", "", true)]
        [InlineData("mailto:a@example.com", "mailto:a@example.com", "", true)]
        [InlineData("notepad", "notepad", "", false)]
        [InlineData(@"\\server\share\a.exe", @"\\server\share\a.exe", @"\\server\share", false)]
        public void Targets_are_resolved(string target, string file, string folder, bool isUri)
        {
            var plan = TargetResolver.Resolve(new OpenTarget(target, "-x", "", true), f => "[" + f + "]");
            Assert.Equal((file, folder, isUri, !isUri, isUri ? "" : "-x"), (plan.FileName, plan.WorkingDirectory, plan.IsUri, plan.RunAsAdmin, plan.Arguments));
        }

        [Fact]
        public void Environment_variables_are_expanded() =>
            Assert.Equal(Environment.GetEnvironmentVariable("SystemRoot") + @"\notepad.exe", TargetResolver.Expand(@"%SystemRoot%\notepad.exe"));

        [Theory]
        [InlineData(@"C:\Tools\HeidiSQL.exe", "HeidiSQL")]
        [InlineData(@"C:\Users\a\Desktop\카카오톡.lnk", "카카오톡")]
        [InlineData(@"C:\work\report.xlsx", "report.xlsx")]
        [InlineData(@"C:\work\", "work")]
        [InlineData("https://www.example.com/a/b", "example.com")]
        public void Labels_are_suggested(string target, string label) => Assert.Equal(label, TargetResolver.SuggestLabel(target));

        [Theory]
        [InlineData("Ctrl+Alt+1", true)]
        [InlineData("F5", true)]
        [InlineData("PrintScreen", true)]
        [InlineData("A", false)]
        [InlineData("Shift+A", false)]
        [InlineData("Win+Shift+S", true)]
        public void Hotkeys_parse_print_and_reject_plain_letters(string text, bool allowed)
        {
            Assert.True(HotkeyGesture.TryParse(text, out var gesture));
            Assert.Equal(allowed, gesture.IsAllowed);
            Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var again));
            Assert.Equal(gesture, again);
        }

        [Fact]
        public void Record_command_uses_even_size_and_optional_audio()
        {
            string args = FFmpegCommands.Record(new PixelRect(-100, 20, 641, 361), 30, false, "마이크(USB \"PnP\")", @"C:\a b\x.mkv");
            Assert.Contains("-offset_x -100 -offset_y 20 -video_size 640x360", args);
            Assert.Contains("-i audio=\"마이크(USB PnP)\"", args);
            Assert.EndsWith("-y \"C:\\a b\\x.mkv\"", args);
            Assert.DoesNotContain("dshow", FFmpegCommands.Record(new PixelRect(0, 0, 100, 100), 15, true, null, "x.mkv"));
            Assert.True(FFmpegCommands.IsIncomplete("av_interleaved...\nError writing trailer of x.mp4: No space left on device"));
            Assert.False(FFmpegCommands.IsIncomplete("[mp4] Starting second pass: moving the moov atom to the beginning of the file"));
        }

        [Fact]
        public void Audio_devices_are_found_in_old_and_new_ffmpeg_output()
        {
            const string v4 = "[dshow @ 000001] DirectShow video devices (some may be both video and audio devices)\r\n[dshow @ 000001]  \"Cam\"\r\n[dshow @ 000001]     Alternative name \"@device_pnp\"\r\n[dshow @ 000001] DirectShow audio devices\r\n[dshow @ 000001]  \"마이크(USB)\"\r\n[dshow @ 000001]     Alternative name \"@device_cm\"\r\n";
            const string v6 = "[dshow @ 000001] \"Cam\" (video)\r\n[dshow @ 000001]   Alternative name \"@x\"\r\n[dshow @ 000001] \"마이크(USB)\" (audio)\r\n";
            Assert.Equal(new[] { "마이크(USB)" }, FFmpegCommands.ParseAudioDevices(v4));
            Assert.Equal(new[] { "마이크(USB)" }, FFmpegCommands.ParseAudioDevices(v6));
        }

        [Fact]
        public void Record_region_is_clipped_to_the_desktop()
        {
            var desktop = new PixelRect(-1920, 0, 4480, 1600);
            Assert.Equal(new PixelRect(-1920, 0, 100, 50), FFmpegCommands.ClipRegion(new PixelRect(-2000, -50, 180, 100), desktop));
            Assert.Null(FFmpegCommands.ClipRegion(new PixelRect(5000, 0, 100, 100), desktop));
        }
    }
}

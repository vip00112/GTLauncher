using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GTLauncher.Core.Layout;
using GTLauncher.UI;
using GTLauncher.UI.Launcher;
using Xunit;

namespace GTLauncher.Tests
{
    /// <summary>타일을 실제로 그려서, 배율이 달라도 줄바꿈과 비율이 같은지 확인한다.</summary>
    public class RenderTests
    {
        private const int Width = 90, Height = 70;

        private static T OnUiThread<T>(Func<T> action)
        {
            T result = default;
            Exception error = null;
            var thread = new Thread(() =>
            {
                try { _ = Application.ResourceAssembly; result = action(); }
                catch (Exception e) { error = e; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null) throw new Exception("Rendering failed", error);
            return result;
        }

        /// <returns>글자가 있는 영역(0~1 비율)과 줄 수</returns>
        private static (Rect Ink, int Lines) Render(Tile tile, int cell)
        {
            double scale = cell / 10.0;
            int w = Width * cell / 10, h = Height * cell / 10;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) TileRenderer.Draw(dc, tile, null, new Size(w, h), scale, Brushes.White);
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[w * h * 4];
            bitmap.CopyPixels(pixels, w * 4, 0);

            bool HasInk(int x, int y) => pixels[(y * w + x) * 4 + 3] > 40;
            var rows = Enumerable.Range(0, h).Where(y => Enumerable.Range(0, w).Any(x => HasInk(x, y))).ToList();
            var columns = Enumerable.Range(0, w).Where(x => rows.Any(y => HasInk(x, y))).ToList();
            var ink = new Rect(new Point((double) columns.First() / w, (double) rows.First() / h), new Point((columns.Last() + 1.0) / w, (rows.Last() + 1.0) / h));
            // 줄 높이가 15단위이므로 글자 영역의 높이로 줄 수를 알 수 있다.
            return (ink, (int) Math.Round((ink.Height * Height + 4) / 15));
        }

        public static IEnumerable<object[]> Labels() =>
            from label in new[] { "KakaoTalk", "비주얼 스튜디오 코드 편집기", "Visual Studio Code Insiders", "관리자 도구\n이벤트 뷰어" }
            from font in new[] { null, "맑은 고딕", "굴림", "설치되지 않은 글꼴" }
            select new object[] { label, font };

        [Theory]
        [MemberData(nameof(Labels))]
        public void Text_wraps_at_the_same_place_at_every_scale(string label, string font)
        {
            var tile = new Tile { Id = Guid.NewGuid(), Bounds = new UnitRect(0, 0, Width, Height), Label = label, Text = new TextStyle { FontFamily = font } };
            var results = OnUiThread(() => new[] { 10, 12, 15, 17, 20, 30 }.Select(cell => (Cell: cell, Result: Render(tile, cell))).ToList());
            var expected = results.Last().Result;
            foreach (var (cell, actual) in results)
            {
                Assert.Equal(expected.Lines, actual.Lines);
                // 가장자리가 흐려지는 만큼(양쪽 1픽셀씩)만 허용한다.
                double x = 2.1 / (Width * cell / 10.0), y = 2.1 / (Height * cell / 10.0);
                Assert.InRange(actual.Ink.Left, expected.Ink.Left - x, expected.Ink.Left + x);
                Assert.InRange(actual.Ink.Right, expected.Ink.Right - x, expected.Ink.Right + x);
                Assert.InRange(actual.Ink.Top, expected.Ink.Top - y, expected.Ink.Top + y);
                Assert.InRange(actual.Ink.Bottom, expected.Ink.Bottom - y, expected.Ink.Bottom + y);
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("설치되지 않은 글꼴")]
        public void Bundled_font_is_used_when_the_font_is_missing(string family)
        {
            var names = OnUiThread(() => new[] { FontWeights.Normal, FontWeights.Bold }.Select(weight =>
            {
                Assert.True(new Typeface(Theme.CreateFont(family), FontStyles.Normal, weight, FontStretches.Normal).TryGetGlyphTypeface(out var glyphs));
                Assert.True(glyphs.CharacterToGlyphMap.ContainsKey('한'));
                return glyphs.FontUri.ToString();
            }).ToArray());
            Assert.EndsWith("pretendard-regular.ttf", names[0].ToLowerInvariant());
            Assert.EndsWith("pretendard-bold.ttf", names[1].ToLowerInvariant());
        }
    }
}

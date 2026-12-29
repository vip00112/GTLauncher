using System.Linq;
using GTLauncher.Core.Layout;
using Xunit;

namespace GTLauncher.Tests
{
    public class SearchTests
    {
        private static LayoutDocument Document()
        {
            var doc = LayoutDocument.CreateEmpty("메인");
            Tile Open(string label, string target) => new Tile { Id = System.Guid.NewGuid(), Bounds = new UnitRect(0, 0, 70, 30), Label = label, Action = new OpenTarget(target, "", "", false) };
            doc = doc.AddTiles(doc.HomePageId, new[] { Open("카카오톡", @"C:\Apps\KakaoTalk.exe"), Open("Google Chrome", @"C:\Apps\chrome.exe"), Open("DB", @"C:\Apps\heidisql.exe") });
            doc = doc.AddPage("게임", out var page);
            return doc.AddTiles(page.Id, new[] { Open("크롬 게임", "https://example.com/play"), new Tile { Id = System.Guid.NewGuid(), Bounds = new UnitRect(0, 0, 70, 30), Label = "카카오 제목" } });
        }

        [Theory]
        [InlineData("카카오", "카카오톡")]
        [InlineData("ㅋㅋㅇ", "카카오톡")]
        [InlineData("ㅋㄹ", "크롬 게임")]
        [InlineData("CHROME", "Google Chrome")]
        [InlineData("googlechrome", "Google Chrome")]
        [InlineData("heidi", "DB")]
        [InlineData("없는이름", "")]
        [InlineData("  ", "")]
        public void Finds_tiles_on_every_page(string query, string expected) =>
            Assert.Equal(expected, string.Join(",", TileSearch.Find(Document(), query).Select(h => h.Tile.Label)));

        [Fact]
        public void Typing_in_one_field_is_undone_at_once()
        {
            var doc = Document();
            var history = new UndoHistory(doc);
            LayoutDocument Named(string label) => history.Current.UpdateTiles(doc.HomePageId, new[] { doc.Home.Tiles[0].Id }, t => t with { Label = label });

            history.Push(Named("a"), "label");
            history.Push(Named("ab"), "label");
            history.Push(Named("ab!"), "size");
            Assert.True(history.Undo());
            Assert.Equal("ab", history.Current.Home.Tiles[0].Label);
            history.Push(Named("abc"), "label");
            history.Undo();
            Assert.Equal("ab", history.Current.Home.Tiles[0].Label);
            history.Undo();
            Assert.Same(doc, history.Current);
            Assert.False(history.CanUndo);
        }
    }
}

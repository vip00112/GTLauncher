using System;
using System.Collections.Generic;
using System.Linq;
using GTLauncher.Core.Layout;
using Xunit;

namespace GTLauncher.Tests
{
    public class LayoutEditsTests
    {
        private static Tile Make(int x, int y, int w = 100, int h = 30) => new Tile { Id = Guid.NewGuid(), Bounds = new UnitRect(x, y, w, h), Label = $"{x},{y}" };

        private static LayoutDocument Doc(params Tile[] tiles)
        {
            var doc = LayoutDocument.CreateEmpty("Main");
            return doc.AddTiles(doc.HomePageId, tiles);
        }

        [Fact]
        public void Moving_a_group_stops_at_the_page_edge_and_keeps_its_arrangement()
        {
            Tile a = Make(10, 10), b = Make(200, 50);
            var doc = Doc(a, b).MoveTilesOf(new[] { a.Id, b.Id }, -500, 500);
            Assert.Equal(new[] { new UnitRect(0, 100, 100, 30), new UnitRect(190, 140, 100, 30) }, doc.Home.Tiles.Select(t => t.Bounds));
        }

        [Fact]
        public void A_tile_outside_the_page_can_be_moved_back_in()
        {
            var tile = Make(1000, 10);
            var doc = Doc(tile);
            Assert.Same(doc, doc.MoveTilesOf(new[] { tile.Id }, 10, 0));
            Assert.Equal(900, doc.MoveTilesOf(new[] { tile.Id }, -100, 0).Home.Tiles[0].Bounds.X);
        }

        [Theory]
        [InlineData(100, 40, 105, 35, 180, 40, 20, 20)] // 최소 크기 유지
        [InlineData(100, 40, 100, 40, 9000, 9000, 300, 130)] // 페이지 끝까지만
        public void Resize_respects_minimum_size_and_page(int x, int y, int left, int top, int right, int bottom, int width, int height)
        {
            var r = LayoutEdits.Resize(new UnitRect(x, y, 100, 30), left == 105 ? 185 : left, top == 35 ? 65 : top, right == 180 ? 200 : right, bottom == 40 ? 70 : bottom, new CanvasSize(40, 20));
            Assert.Equal((width, height), (r.Width, r.Height));
        }

        [Fact]
        public void Paste_gives_new_ids_keeps_everything_else_and_works_repeatedly()
        {
            var tile = Make(10, 10) with { Image = new TileImage("a.png", ImagePlacement.IconTop), Action = new OpenTarget("notepad.exe") };
            var doc = Doc(tile);
            doc = doc.RemoveTiles(doc.HomePageId, new[] { tile.Id });
            for (int i = 0; i < 3; i++) doc = doc.Paste(doc.HomePageId, new[] { tile }, out _);

            Assert.Equal(new[] { 10, 20, 30 }, doc.Home.Tiles.Select(t => t.Bounds.X));
            Assert.Equal(3, doc.Home.Tiles.Select(t => t.Id).Distinct().Count());
            Assert.All(doc.Home.Tiles, t => Assert.Equal((tile.Image, tile.Action), (t.Image, t.Action)));
        }

        [Fact]
        public void Pasting_in_the_corner_never_hides_a_copy_and_keeps_the_arrangement()
        {
            var canvas = Doc().Canvas;
            var a = Make(canvas.BodyWidth - 220, canvas.BodyHeight - 30);
            var b = Make(canvas.BodyWidth - 100, canvas.BodyHeight - 30);
            var doc = Doc(a, b);
            for (int i = 0; i < 6; i++) doc = doc.Paste(doc.HomePageId, new[] { a, b }, out _);

            var bounds = doc.Home.Tiles.Select(t => t.Bounds).ToList();
            Assert.Equal(14, bounds.Distinct().Count());
            for (int i = 0; i < bounds.Count; i += 2) Assert.Equal((120, 0), (bounds[i + 1].X - bounds[i].X, bounds[i + 1].Y - bounds[i].Y));
            Assert.All(bounds, r => Assert.False(r.X < 0 || r.Y < 0 || r.Right > canvas.BodyWidth || r.Bottom > canvas.BodyHeight));
        }

        [Fact]
        public void Duplicating_a_full_page_does_not_hide_the_copies()
        {
            var canvas = Doc().Canvas;
            var tiles = new[] { Make(0, 0), Make(canvas.BodyWidth - 100, canvas.BodyHeight - 30), Make(100, 60) };
            var doc = Doc(tiles);
            for (int i = 0; i < 3; i++) doc = doc.Paste(doc.HomePageId, tiles, out _);

            Assert.Equal(12, doc.Home.Tiles.Select(t => t.Bounds).Distinct().Count());
            Assert.Equal(0, LayoutEdits.CountOutside(doc));
        }

        private static LayoutDocument PasteAll(Tile[] tiles, out System.Collections.Generic.IReadOnlyList<Guid> ids)
        {
            var doc = Doc(tiles);
            return doc.Paste(doc.HomePageId, tiles, out ids);
        }

        [Fact]
        public void Duplicating_works_with_a_background_tile_and_with_full_width_rows()
        {
            var canvas = Doc().Canvas;
            var background = Make(0, 0) with { Bounds = new UnitRect(0, 0, canvas.BodyWidth, canvas.BodyHeight) };
            var withBackground = new[] { background, Make(0, 0), Make(100, 60) };
            var doc = PasteAll(withBackground, out _);
            // 배경은 비킬 곳이 없어 겹치지만 나머지는 보여야 한다.
            Assert.Equal(5, doc.Home.Tiles.Select(t => t.Bounds).Distinct().Count());

            var rows = Enumerable.Range(0, canvas.BodyHeight / 20).Select(i => Make(0, 0) with { Bounds = new UnitRect(0, i * 20, canvas.BodyWidth, 20) }).ToArray();
            doc = PasteAll(rows, out var ids);
            var copies = doc.Home.Tiles.Where(t => ids.Contains(t.Id)).Select(t => t.Bounds).ToList();
            Assert.Equal(copies.Count, copies.Distinct().Count());
        }

        [Fact]
        public void Tiles_outside_the_page_can_be_brought_back()
        {
            var doc = Doc(Make(0, 0), Make(5000, 0), Make(5000, 0));
            Assert.Equal(2, LayoutEdits.CountOutside(doc));
            var fixedDoc = LayoutEdits.BringInside(doc);
            Assert.Equal(0, LayoutEdits.CountOutside(fixedDoc));
            Assert.Equal(3, fixedDoc.Home.Tiles.Select(t => t.Bounds).Distinct().Count());
            Assert.Same(doc.Home.Tiles[0], fixedDoc.Home.Tiles[0]);
        }

        [Fact]
        public void New_tiles_go_to_the_nearest_free_place()
        {
            var doc = Doc(Make(0, 0), Make(100, 0));
            var spot = LayoutEdits.FindFreeSpot(doc.Home, doc.Canvas, 100, 30, 50, 0);
            Assert.DoesNotContain(doc.Home.Tiles, t => t.Bounds.Intersects(spot));
            Assert.Equal(new UnitRect(50, 30, 100, 30), spot);
        }

        [Fact]
        public void A_full_page_still_returns_a_place_inside_the_page()
        {
            var doc = Doc(Make(0, 0, 400, 170));
            Assert.Equal(new UnitRect(300, 140, 100, 30), LayoutEdits.FindFreeSpot(doc.Home, doc.Canvas, 100, 30, 999, 999));
        }

        [Fact]
        public void Stacking_order_changes_only_for_the_selected_tiles()
        {
            Tile a = Make(0, 0), b = Make(10, 0), c = Make(20, 0);
            var doc = Doc(a, b, c);
            Assert.Equal(new[] { b.Id, c.Id, a.Id }, doc.BringToFront(doc.HomePageId, new[] { a.Id }).Home.Tiles.Select(t => t.Id));
            Assert.Equal(new[] { c.Id, a.Id, b.Id }, doc.SendToBack(doc.HomePageId, new[] { c.Id }).Home.Tiles.Select(t => t.Id));
        }

        [Fact]
        public void Renaming_keeps_links_and_removing_a_page_clears_them()
        {
            var doc = LayoutDocument.CreateEmpty("Main").AddPage("Work", out var work);
            var link = Make(0, 0) with { Action = new OpenPage(work.Id) };
            doc = doc.AddTiles(doc.HomePageId, new[] { link });

            var renamed = doc.ReplacePage(doc.FindPage(work.Id) with { Name = "업무" });
            Assert.Equal(1, renamed.CountLinksTo(work.Id));

            var removed = renamed.RemovePage(work.Id);
            Assert.Single(removed.Pages);
            Assert.IsType<NoAction>(removed.Home.Tiles[0].Action);
            Assert.Same(doc, doc.RemovePage(doc.HomePageId));
        }

        [Fact]
        public void Random_edits_can_be_undone_to_the_exact_start()
        {
            var random = new Random(7);
            var doc = Doc(Make(0, 0), Make(100, 50), Make(200, 100));
            string start = LayoutJson.Write(doc);
            var history = new UndoHistory(doc);
            for (int i = 0; i < 150; i++)
            {
                var current = history.Current;
                var ids = current.Home.Tiles.Where(t => random.Next(2) == 0).Select(t => t.Id).ToList();
                switch (random.Next(6))
                {
                    case 0: history.Push(current.MoveTilesOf(ids, random.Next(-5, 6) * 10, random.Next(-5, 6) * 10)); break;
                    case 1: history.Push(current.BringToFront(current.HomePageId, ids)); break;
                    case 2: if (current.Home.Tiles.Count > 2) history.Push(current.RemoveTiles(current.HomePageId, ids)); break;
                    case 3: history.Push(current.Paste(current.HomePageId, current.Home.Tiles.Take(1).ToList(), out _)); break;
                    case 4: history.Push(current.UpdateTiles(current.HomePageId, ids, t => t with { Label = "편집" + i })); break;
                    case 5: history.Push(current.AddPage("p" + i, out _)); break;
                }
            }
            string end = LayoutJson.Write(history.Current);
            while (history.Undo()) { }
            Assert.Equal(start, LayoutJson.Write(history.Current));
            while (history.Redo()) { }
            Assert.Equal(end, LayoutJson.Write(history.Current));
        }
    }

    internal static class EditTestExtensions
    {
        public static LayoutDocument MoveTilesOf(this LayoutDocument doc, ICollection<Guid> ids, int dx, int dy) => doc.MoveTiles(doc.HomePageId, ids, dx, dy);
    }
}

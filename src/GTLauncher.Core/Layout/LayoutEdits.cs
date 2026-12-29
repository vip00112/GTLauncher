using System;
using System.Collections.Generic;
using System.Linq;

namespace GTLauncher.Core.Layout
{
    /// <summary>레이아웃 편집 동작. 모두 원본을 바꾸지 않고 새 문서를 돌려준다.</summary>
    public static class LayoutEdits
    {
        public const int MinTileSize = 20;

        public static LayoutDocument ReplacePage(this LayoutDocument doc, Page page) =>
            doc with { Pages = doc.Pages.Select(p => p.Id == page.Id ? page : p).ToArray() };

        public static LayoutDocument AddTiles(this LayoutDocument doc, Guid pageId, IEnumerable<Tile> tiles) =>
            EditPage(doc, pageId, p => p with { Tiles = p.Tiles.Concat(tiles).ToArray() });

        public static LayoutDocument UpdateTiles(this LayoutDocument doc, Guid pageId, ICollection<Guid> ids, Func<Tile, Tile> change) =>
            EditPage(doc, pageId, p => p with { Tiles = p.Tiles.Select(t => ids.Contains(t.Id) ? change(t) : t).ToArray() });

        public static LayoutDocument RemoveTiles(this LayoutDocument doc, Guid pageId, ICollection<Guid> ids) =>
            EditPage(doc, pageId, p => p with { Tiles = p.Tiles.Where(t => !ids.Contains(t.Id)).ToArray() });

        public static LayoutDocument BringToFront(this LayoutDocument doc, Guid pageId, ICollection<Guid> ids) =>
            EditPage(doc, pageId, p => p with { Tiles = p.Tiles.OrderBy(t => ids.Contains(t.Id) ? 1 : 0).ToArray() });

        public static LayoutDocument SendToBack(this LayoutDocument doc, Guid pageId, ICollection<Guid> ids) =>
            EditPage(doc, pageId, p => p with { Tiles = p.Tiles.OrderBy(t => ids.Contains(t.Id) ? 0 : 1).ToArray() });

        /// <summary>선택한 타일들을 배열을 유지한 채 옮긴다. 페이지를 벗어나지 않는 만큼만 움직인다.</summary>
        public static LayoutDocument MoveTiles(this LayoutDocument doc, Guid pageId, ICollection<Guid> ids, int dx, int dy)
        {
            var bounds = doc.FindPage(pageId).Tiles.Where(t => ids.Contains(t.Id)).Select(t => t.Bounds).ToList();
            if (bounds.Count == 0) return doc;

            dx = LimitMove(dx, bounds.Min(b => b.X), bounds.Max(b => b.Right), doc.Canvas.BodyWidth);
            dy = LimitMove(dy, bounds.Min(b => b.Y), bounds.Max(b => b.Bottom), doc.Canvas.BodyHeight);
            if (dx == 0 && dy == 0) return doc;
            return doc.UpdateTiles(pageId, ids, t => t with { Bounds = t.Bounds.Offset(dx, dy) });
        }

        public static UnitRect Resize(UnitRect rect, int left, int top, int right, int bottom, CanvasSize canvas)
        {
            // 움직이지 않은 변은 그대로 두어, 페이지 밖에 걸친 타일이 크기 조절만으로 잘리지 않게 한다.
            int l = left == rect.X ? left : Clamp(left, 0, right - MinTileSize);
            int t = top == rect.Y ? top : Clamp(top, 0, bottom - MinTileSize);
            int r = right == rect.Right ? right : Clamp(right, l + MinTileSize, canvas.BodyWidth);
            int b = bottom == rect.Bottom ? bottom : Clamp(bottom, t + MinTileSize, canvas.BodyHeight);
            return new UnitRect(l, t, r - l, b - t);
        }

        /// <summary>복사한 타일을 새 타일로 붙여 넣는다. 원본 배열을 유지하고, 겹치면 한 칸씩 비켜 놓는다.</summary>
        public static LayoutDocument Paste(this LayoutDocument doc, Guid pageId, IReadOnlyList<Tile> copied, out IReadOnlyList<Guid> newIds)
        {
            newIds = Array.Empty<Guid>();
            if (copied.Count == 0) return doc;

            var page = doc.FindPage(pageId);
            var used = new HashSet<UnitRect>(page.Tiles.Select(t => t.Bounds));
            int left = copied.Min(c => c.Bounds.X), top = copied.Min(c => c.Bounds.Y);
            int width = copied.Max(c => c.Bounds.Right) - left, height = copied.Max(c => c.Bounds.Bottom) - top;
            // 배치가 흐트러지지 않게 전체를 한 덩어리로 화면 안에 둔다.
            UnitRect[] Shifted(int x, int y)
            {
                int dx = Clamp(left + x, 0, doc.Canvas.BodyWidth - width) - left, dy = Clamp(top + y, 0, doc.Canvas.BodyHeight - height) - top;
                return copied.Select(c => MoveInside(c.Bounds.Offset(dx, dy), doc.Canvas)).ToArray();
            }

            // 오른쪽 아래로 비킬 자리가 없으면 다른 방향을 찾는다. 그대로 겹치면 붙여 넣은 줄 모르고 여러 번 누르게 된다.
            var directions = new[] { (1, 1), (1, 0), (0, 1), (-1, -1), (-1, 0), (0, -1) };
            int steps = Math.Max(doc.Canvas.Columns, doc.Canvas.Rows);
            var bounds = directions
                .SelectMany(d => Enumerable.Range(0, steps).Select(step => Shifted(d.Item1 * step * CanvasSize.Cell, d.Item2 * step * CanvasSize.Cell)))
                .FirstOrDefault(b => !b.Any(used.Contains))
                // 페이지를 꽉 채운 배치는 통째로 옮길 수 없으므로 타일마다 비켜 놓는다.
                ?? copied.Select(c => MoveApart(c.Bounds, used, steps, doc.Canvas)).ToArray();

            var added = copied.Select((c, i) => c with { Id = Guid.NewGuid(), Bounds = bounds[i] }).ToArray();
            newIds = added.Select(t => t.Id).ToArray();
            return doc.AddTiles(pageId, added);
        }

        // 똑같은 자리에 있는 타일이 없는 가장 가까운 자리. 페이지만큼 큰 타일은 비킬 곳이 없으므로 그대로 둔다.
        private static UnitRect MoveApart(UnitRect rect, HashSet<UnitRect> used, int steps, CanvasSize canvas)
        {
            var directions = new[] { (1, 1), (-1, -1), (1, -1), (-1, 1), (1, 0), (-1, 0), (0, 1), (0, -1) };
            foreach (int by in Enumerable.Range(1, steps).Select(s => s * CanvasSize.Cell))
            {
                foreach (var (x, y) in directions)
                {
                    var moved = MoveInside(rect.Offset(x * by, y * by), canvas);
                    if (used.Add(moved)) return moved;
                }
            }
            return MoveInside(rect, canvas);
        }

        public static UnitRect MoveInside(UnitRect rect, CanvasSize canvas)
        {
            int width = Math.Min(rect.Width, canvas.BodyWidth), height = Math.Min(rect.Height, canvas.BodyHeight);
            return new UnitRect(Clamp(rect.X, 0, canvas.BodyWidth - width), Clamp(rect.Y, 0, canvas.BodyHeight - height), width, height);
        }

        public static bool IsFullyOutside(UnitRect rect, CanvasSize canvas) =>
            !rect.Intersects(new UnitRect(0, 0, canvas.BodyWidth, canvas.BodyHeight));

        public static int CountOutside(LayoutDocument doc) => doc.Pages.Sum(p => p.Tiles.Count(t => IsFullyOutside(t.Bounds, doc.Canvas)));

        /// <summary>페이지 밖에 있어 보이지 않는 타일을 가까운 빈 자리로 옮긴다.</summary>
        public static LayoutDocument BringInside(LayoutDocument doc)
        {
            foreach (var page in doc.Pages)
            {
                foreach (var tile in page.Tiles.Where(t => IsFullyOutside(t.Bounds, doc.Canvas)))
                {
                    var spot = FindFreeSpot(doc.FindPage(page.Id), doc.Canvas, tile.Bounds.Width, tile.Bounds.Height, tile.Bounds.X, tile.Bounds.Y);
                    doc = doc.UpdateTiles(page.Id, new[] { tile.Id }, t => t with { Bounds = spot });
                }
            }
            return doc;
        }

        /// <summary>지정한 위치에서 가장 가까운 빈 자리를 찾는다. 빈 자리가 없으면 지정한 위치를 돌려준다.</summary>
        public static UnitRect FindFreeSpot(Page page, CanvasSize canvas, int width, int height, int x, int y)
        {
            const int cell = CanvasSize.Cell;
            var wanted = MoveInside(new UnitRect(Snap(x), Snap(y), width, height), canvas);
            var best = wanted;
            long bestDistance = long.MaxValue;
            for (int cy = 0; cy + wanted.Height <= canvas.BodyHeight; cy += cell)
            {
                for (int cx = 0; cx + wanted.Width <= canvas.BodyWidth; cx += cell)
                {
                    long distance = (long) (cx - wanted.X) * (cx - wanted.X) + (long) (cy - wanted.Y) * (cy - wanted.Y);
                    if (distance >= bestDistance) continue;

                    var candidate = new UnitRect(cx, cy, wanted.Width, wanted.Height);
                    if (page.Tiles.Any(t => t.Bounds.Intersects(candidate))) continue;
                    best = candidate;
                    bestDistance = distance;
                }
            }
            return best;
        }

        public static int Snap(double value) => (int) Math.Round(value / CanvasSize.Cell, MidpointRounding.AwayFromZero) * CanvasSize.Cell;

        public static LayoutDocument AddPage(this LayoutDocument doc, string name, out Page page)
        {
            page = new Page { Id = Guid.NewGuid(), Name = name };
            return doc with { Pages = doc.Pages.Concat(new[] { page }).ToArray() };
        }

        /// <summary>페이지를 지우고, 그 페이지를 열던 타일은 동작 없음으로 바꾼다. 첫 페이지는 지울 수 없다.</summary>
        public static LayoutDocument RemovePage(this LayoutDocument doc, Guid pageId)
        {
            if (pageId == doc.HomePageId) return doc;
            return doc with
            {
                Pages = doc.Pages.Where(p => p.Id != pageId)
                    .Select(p => p.Tiles.Any(t => LinksTo(t, pageId))
                        ? p with { Tiles = p.Tiles.Select(t => LinksTo(t, pageId) ? t with { Action = new NoAction() } : t).ToArray() }
                        : p)
                    .ToArray()
            };
        }

        public static int CountLinksTo(this LayoutDocument doc, Guid pageId) => doc.Pages.Sum(p => p.Tiles.Count(t => LinksTo(t, pageId)));

        private static bool LinksTo(Tile tile, Guid pageId) => tile.Action is OpenPage link && link.PageId == pageId;

        private static LayoutDocument EditPage(LayoutDocument doc, Guid pageId, Func<Page, Page> change)
        {
            var page = doc.FindPage(pageId);
            return page == null ? doc : doc.ReplacePage(change(page));
        }

        private static int LimitMove(int delta, int min, int max, int size)
        {
            // 이미 페이지 밖에 있는 타일은 안쪽으로 들어오는 방향의 이동만 막지 않는다.
            if (delta < 0) return Math.Min(0, Math.Max(delta, -min));
            return Math.Max(0, Math.Min(delta, size - max));
        }

        private static int Clamp(int value, int min, int max) => max < min ? min : Math.Min(max, Math.Max(min, value));
    }

    /// <summary>실행 취소 기록. 문서가 불변이므로 이전 문서를 그대로 보관한다.</summary>
    public sealed class UndoHistory
    {
        private const int Limit = 200;
        private readonly LinkedList<LayoutDocument> _undo = new LinkedList<LayoutDocument>();
        private readonly Stack<LayoutDocument> _redo = new Stack<LayoutDocument>();
        private string _mergeKey;

        public UndoHistory(LayoutDocument current)
        {
            Current = current;
            Original = current;
        }

        public LayoutDocument Current { get; private set; }

        /// <summary>편집을 시작할 때의 문서</summary>
        public LayoutDocument Original { get; }

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;

        /// <param name="mergeKey">같은 값으로 이어진 변경(예: 한 입력란의 연속 입력)은 실행 취소 한 번으로 묶는다.</param>
        public bool Push(LayoutDocument next, string mergeKey = null)
        {
            if (ReferenceEquals(next, Current)) return false;
            bool merge = mergeKey != null && mergeKey == _mergeKey && CanUndo;
            _mergeKey = mergeKey;
            if (merge)
            {
                Current = next;
                return true;
            }
            _undo.AddLast(Current);
            if (_undo.Count > Limit) _undo.RemoveFirst();
            _redo.Clear();
            Current = next;
            return true;
        }

        public bool Undo()
        {
            if (!CanUndo) return false;
            _mergeKey = null;
            _redo.Push(Current);
            Current = _undo.Last.Value;
            _undo.RemoveLast();
            return true;
        }

        public bool Redo()
        {
            if (!CanRedo) return false;
            _mergeKey = null;
            _undo.AddLast(Current);
            Current = _redo.Pop();
            return true;
        }
    }
}

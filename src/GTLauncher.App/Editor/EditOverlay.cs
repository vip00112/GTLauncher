using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using GTLauncher.Core.Layout;
using GTLauncher.UI.Dialogs;
using GTLauncher.UI.Launcher;

namespace GTLauncher.UI.Editor
{
    /// <summary>편집할 때 런처 위에 겹쳐지는 층. 격자와 선택 표시를 그리고, 선택/이동/크기 조절을 처리한다.</summary>
    public sealed class EditOverlay : FrameworkElement
    {
        private const double HandleSize = 8, HandleReach = 7, DragThreshold = 3;

        private enum DragKind { None, Pending, Move, Resize, Rubber }

        private readonly AppHost _host;
        private readonly PageView _page;
        private EditorSession _session;
        private LayoutDocument _start;
        private DragKind _drag;
        private Point _from, _to;
        private UnitRect _startBounds;
        private int _handleX, _handleY;
        private bool _toggleOnRelease, _selectOnRelease;
        private Guid _pressed;

        public EditOverlay(AppHost host, PageView page)
        {
            _host = host;
            _page = page;
            Focusable = true;
            FocusVisualStyle = null;
            ClipToBounds = true;
        }

        public void Start(EditorSession session)
        {
            _session = session;
            session.Changed += InvalidateVisual;
            AutomationProperties.SetName(this, Text.Get("EditLayout"));
        }

        public void Stop()
        {
            if (_session != null) _session.Changed -= InvalidateVisual;
            _session = null;
            _drag = DragKind.None;
            ReleaseMouseCapture();
        }

        // ---------------------------------------------------------------- 그리기

        protected override void OnRender(DrawingContext dc)
        {
            if (_session == null) return;
            var canvas = _session.Document.Canvas;
            var body = _page.Body;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

            var color = Theme.Brush("Text").Color;
            var light = CreatePen(Color.FromArgb(26, color.R, color.G, color.B), 1);
            var strong = CreatePen(Color.FromArgb(64, color.R, color.G, color.B), 1);
            double cell = _page.Placement.Cell * _page.DipPerPixel, half = _page.DipPerPixel / 2;
            for (int i = 0; i <= canvas.Columns; i++)
            {
                double x = body.X + i * cell + half;
                dc.DrawLine(i % 5 == 0 ? strong : light, new Point(x, body.Y), new Point(x, body.Bottom));
            }
            for (int i = 0; i <= canvas.Rows - CanvasSize.HeaderRows; i++)
            {
                double y = body.Y + i * cell + half;
                dc.DrawLine(i % 5 == 0 ? strong : light, new Point(body.X, y), new Point(body.Right, y));
            }

            var outline = CreatePen(Color.FromArgb(150, color.R, color.G, color.B), 1);
            var focus = Theme.Brush("Focus");
            var selected = new Pen(focus, 2);
            // 페이지 밖으로 나간 부분은 누를 수 없으므로 테두리도 그리지 않는다. 바깥 1픽셀은 선택 표시의 두께다.
            dc.PushClip(new RectangleGeometry(Rect.Inflate(body, 1, 1)));
            foreach (var tile in _session.Page.Tiles)
            {
                var r = _page.GetTileRect(tile.Bounds);
                bool isSelected = _session.Selection.Contains(tile.Id);
                if (r.Width > 2 && r.Height > 2) dc.DrawRectangle(null, isSelected ? selected : outline, new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1, r.Height - 1));
            }
            dc.Pop();
            if (_session.Selection.Count == 1 && _session.Primary != null)
            {
                foreach (var (hx, hy, at) in Handles(_page.GetTileRect(_session.Primary.Bounds)))
                {
                    dc.DrawRectangle(Theme.Brush("Back"), new Pen(focus, 1.5), new Rect(at.X - HandleSize / 2, at.Y - HandleSize / 2, HandleSize, HandleSize));
                }
            }
            if (_drag == DragKind.Rubber) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, focus.Color.R, focus.Color.G, focus.Color.B)), new Pen(focus, 1), new Rect(_from, _to));
        }

        private static Pen CreatePen(Color color, double width)
        {
            var pen = new Pen(new SolidColorBrush(color), width);
            pen.Freeze();
            return pen;
        }

        private static IEnumerable<(int X, int Y, Point At)> Handles(Rect r)
        {
            for (int y = -1; y <= 1; y++)
            {
                for (int x = -1; x <= 1; x++)
                {
                    if (x == 0 && y == 0) continue;
                    // 좁은 타일에서는 가운데 손잡이가 모서리 손잡이를 가리지 않게 뺀다.
                    if ((x == 0 && r.Width < HandleSize * 4) || (y == 0 && r.Height < HandleSize * 4)) continue;
                    yield return (x, y, new Point(r.X + r.Width * (x + 1) / 2, r.Y + r.Height * (y + 1) / 2));
                }
            }
        }

        // ---------------------------------------------------------------- 마우스

        private Tile TileAt(Point p)
        {
            var visible = _page.Body;
            return _session.Page.Tiles.LastOrDefault(t => Rect.Intersect(_page.GetTileRect(t.Bounds), visible).Contains(p));
        }

        private bool HandleAt(Point p, out int x, out int y)
        {
            x = y = 0;
            if (_session.Selection.Count != 1 || _session.Primary == null) return false;
            foreach (var h in Handles(_page.GetTileRect(_session.Primary.Bounds)))
            {
                if (Math.Abs(p.X - h.At.X) > HandleReach || Math.Abs(p.Y - h.At.Y) > HandleReach) continue;
                (x, y) = (h.X, h.Y);
                return true;
            }
            return false;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            e.Handled = true;
            Focus();
            _from = _to = e.GetPosition(this);
            _start = _session.Document;
            bool add = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;

            if (HandleAt(_from, out _handleX, out _handleY))
            {
                _startBounds = _session.Primary.Bounds;
                _drag = DragKind.Resize;
            }
            else if (TileAt(_from) is Tile tile)
            {
                if (e.ClickCount == 2)
                {
                    _session.Select(new[] { tile.Id });
                    _session.RequestProperties();
                    return;
                }
                bool wasSelected = _session.Selection.Contains(tile.Id);
                _pressed = tile.Id;
                // 여러 개를 선택한 상태에서 끌면 함께 옮기고, 그냥 누르면 하나만 선택한다.
                _toggleOnRelease = add && wasSelected;
                _selectOnRelease = !add && wasSelected && _session.Selection.Count > 1;
                if (add && !wasSelected) _session.ToggleSelected(tile.Id);
                else if (!wasSelected) _session.Select(new[] { tile.Id });
                _startBounds = tile.Bounds;
                _drag = DragKind.Pending;
            }
            else
            {
                if (e.ClickCount == 2)
                {
                    var (x, y) = ToUnits(_from);
                    _session.AddTile((int) x, (int) y);
                    _session.RequestProperties();
                    return;
                }
                if (!add) _session.Select(new Guid[0]);
                _drag = DragKind.Rubber;
            }
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_session == null) return;
            var at = e.GetPosition(this);
            if (_drag == DragKind.None)
            {
                Cursor = HandleAt(at, out int hx, out int hy) ? (hx == 0 ? Cursors.SizeNS : hy == 0 ? Cursors.SizeWE : hx == hy ? Cursors.SizeNWSE : Cursors.SizeNESW)
                    : TileAt(at) != null ? Cursors.SizeAll : Cursors.Arrow;
                return;
            }

            _to = at;
            if (_drag == DragKind.Pending && (at - _from).Length >= DragThreshold) _drag = DragKind.Move;
            bool free = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
            double dx = (at.X - _from.X) / _page.DipPerUnit, dy = (at.Y - _from.Y) / _page.DipPerUnit;
            int Snap(double value) => free ? (int) Math.Round(value) : LayoutEdits.Snap(value);

            if (_drag == DragKind.Move)
            {
                _session.Preview(_start.MoveTiles(_session.PageId, _session.Selection.ToList(), Snap(_startBounds.X + dx) - _startBounds.X, Snap(_startBounds.Y + dy) - _startBounds.Y));
            }
            else if (_drag == DragKind.Resize)
            {
                var b = _startBounds;
                var rect = LayoutEdits.Resize(b, _handleX < 0 ? Snap(b.X + dx) : b.X, _handleY < 0 ? Snap(b.Y + dy) : b.Y,
                    _handleX > 0 ? Snap(b.Right + dx) : b.Right, _handleY > 0 ? Snap(b.Bottom + dy) : b.Bottom, _start.Canvas);
                _session.Preview(rect == b ? _start : _start.UpdateTiles(_session.PageId, _session.Selection.ToList(), t => t with { Bounds = rect }));
            }
            else if (_drag == DragKind.Rubber) InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_session == null || _drag == DragKind.None) return;
            var drag = _drag;
            _drag = DragKind.None;
            ReleaseMouseCapture();

            if (drag == DragKind.Move || drag == DragKind.Resize) _session.CommitPreview();
            else if (drag == DragKind.Pending)
            {
                if (_toggleOnRelease) _session.ToggleSelected(_pressed);
                else if (_selectOnRelease) _session.Select(new[] { _pressed });
            }
            else if (drag == DragKind.Rubber)
            {
                var area = new Rect(_from, _to);
                if (area.Width > DragThreshold || area.Height > DragThreshold)
                {
                    var hit = _session.Page.Tiles.Where(t => Rect.Intersect(_page.GetTileRect(t.Bounds), _page.Body).IntersectsWith(area)).Select(t => t.Id);
                    bool add = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
                    _session.Select(add ? _session.Selection.Union(hit) : hit);
                }
                InvalidateVisual();
            }
        }

        // 끄는 도중 다른 창이 초점을 가져가면 원래 상태로 되돌린다.
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            CancelDrag();
        }

        public bool CancelDrag()
        {
            if (_drag == DragKind.None || _session == null) return false;
            _drag = DragKind.None;
            ReleaseMouseCapture();
            _session.CancelPreview();
            return true;
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            e.Handled = true;
            var at = e.GetPosition(this);
            var tile = TileAt(at);
            if (tile != null && !_session.Selection.Contains(tile.Id)) _session.Select(new[] { tile.Id });
            ShowMenu(at);
        }

        private void ShowMenu(Point at)
        {
            bool any = _session.Selection.Count > 0;
            Action When(bool condition, Action action) => condition ? action : null;
            var (x, y) = ToUnits(at);
            var ids = _session.Selection.ToList();
            Menus.Open(this, new[]
            {
                new MenuEntry(Text.Get("EditProperties"), When(any, _session.RequestProperties), "Enter"),
                new MenuEntry(Text.Get("AddTile"), () => { _session.AddTile((int) x, (int) y); _session.RequestProperties(); }, "Ctrl+N"),
                null,
                new MenuEntry(Text.Get("Cut"), When(any, _session.Cut), "Ctrl+X"),
                new MenuEntry(Text.Get("Copy"), When(any, _session.Copy), "Ctrl+C"),
                new MenuEntry(Text.Get("Paste"), When(_session.CanPaste, _session.Paste), "Ctrl+V"),
                new MenuEntry(Text.Get("Duplicate"), When(any, _session.Duplicate), "Ctrl+D"),
                new MenuEntry(Text.Get("Delete"), When(any, _session.Delete), "Delete"),
                null,
                new MenuEntry(Text.Get("BringToFront"), When(any, () => _session.Apply(_session.Document.BringToFront(_session.PageId, ids)))),
                new MenuEntry(Text.Get("SendToBack"), When(any, () => _session.Apply(_session.Document.SendToBack(_session.PageId, ids))))
            });
        }

        private (double X, double Y) ToUnits(Point p) => _page.Placement.ToUnits(p.X / _page.DipPerPixel, p.Y / _page.DipPerPixel);

        // ---------------------------------------------------------------- 키보드

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_session != null && !e.Handled) e.Handled = HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        }

        private bool HandleKey(Key key, ModifierKeys modifiers)
        {
            bool ctrl = modifiers == ModifierKeys.Control;
            if (key == Key.Escape)
            {
                if (!CancelDrag()) _session.Select(new Guid[0]);
            }
            else if (_drag != DragKind.None) return false;
            else if (ctrl && key == Key.S) _session.RequestSave();
            else if (ctrl && key == Key.Z) _session.Undo();
            else if ((ctrl && key == Key.Y) || (key == Key.Z && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))) _session.Redo();
            else if (ctrl && key == Key.X) _session.Cut();
            else if (ctrl && key == Key.C) _session.Copy();
            else if (ctrl && key == Key.V) _session.Paste();
            else if (ctrl && key == Key.D) _session.Duplicate();
            else if (ctrl && key == Key.A) _session.Select(_session.Page.Tiles.Select(t => t.Id));
            else if (ctrl && key == Key.N) _session.AddTile(0, 0);
            else if (key == Key.Delete) _session.Delete();
            else if (key == Key.Enter && _session.Selection.Count > 0) _session.RequestProperties();
            else if (key == Key.Tab) SelectNext(modifiers == ModifierKeys.Shift ? -1 : 1);
            else if (key == Key.Apps) ShowMenu(new Point(0, 0));
            else if (key == Key.Left) Nudge(-1, 0, modifiers);
            else if (key == Key.Right) Nudge(1, 0, modifiers);
            else if (key == Key.Up) Nudge(0, -1, modifiers);
            else if (key == Key.Down) Nudge(0, 1, modifiers);
            else return false;
            return true;
        }

        private void SelectNext(int step)
        {
            var tiles = _session.Page.Tiles.OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X).Select(t => t.Id).ToList();
            if (tiles.Count == 0) return;
            int index = _session.Primary == null ? (step > 0 ? -1 : 0) : tiles.IndexOf(_session.Primary.Id);
            _session.Select(new[] { tiles[(index + step + tiles.Count) % tiles.Count] });
        }

        // 화살표는 한 칸, Alt와 함께 누르면 1단위씩 옮긴다. Shift와 함께 누르면 크기를 바꾼다.
        private void Nudge(int x, int y, ModifierKeys modifiers)
        {
            if (_session.Selection.Count == 0) return;
            int step = modifiers.HasFlag(ModifierKeys.Alt) ? 1 : CanvasSize.Cell;
            var ids = _session.Selection.ToList();
            var document = _session.Document;
            document = modifiers.HasFlag(ModifierKeys.Shift)
                ? document.UpdateTiles(_session.PageId, ids, t => t with { Bounds = LayoutEdits.Resize(t.Bounds, t.Bounds.X, t.Bounds.Y, t.Bounds.Right + x * step, t.Bounds.Bottom + y * step, document.Canvas) })
                : document.MoveTiles(_session.PageId, ids, x * step, y * step);
            _session.Apply(document, "nudge" + modifiers + string.Join(",", ids));
        }
    }
}

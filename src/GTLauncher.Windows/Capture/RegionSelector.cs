using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using GTLauncher.Core.Layout;
using GTLauncher.Windows.Interop;
using GTLauncher.Windows.Shell;

namespace GTLauncher.Windows.Capture
{
    /// <summary>
    /// 멈춘 화면 위에서 영역을 고르는 창. 창 하나가 모든 모니터를 덮고 실제 픽셀로만 그리므로, 배율이 다른 모니터에 걸쳐서도 고를 수 있다.
    /// </summary>
    public sealed class RegionSelector : Form
    {
        private readonly PixelRect _desktop;
        private readonly Bitmap _bright, _dark;
        private readonly string _hint;
        private Point? _start;
        private Point _end;

        private RegionSelector(PixelRect desktop, Bitmap screen, string hint)
        {
            _desktop = desktop;
            _bright = screen;
            _hint = hint;
            _dark = Darken(screen);

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            Cursor = Cursors.Cross;
            Text = hint;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        /// <summary>영역을 고르게 하고 잘라 낸 그림을 돌려준다. 취소하면 false</summary>
        public static bool TrySelect(string hint, out PixelRect region, out Bitmap image)
        {
            region = default;
            image = null;
            var desktop = Monitors.Desktop();
            using (var screen = ScreenGrabber.Grab(desktop))
            using (var form = new RegionSelector(desktop, screen, hint))
            {
                if (form.ShowDialog() != DialogResult.OK) return false;
                var r = form.Selection;
                image = screen.Clone(r, screen.PixelFormat);
                region = new PixelRect(r.X + desktop.X, r.Y + desktop.Y, r.Width, r.Height);
                return true;
            }
        }

        private Rectangle Selection
        {
            get
            {
                if (_start == null) return Rectangle.Empty;
                var s = _start.Value;
                return Rectangle.Intersect(new Rectangle(Point.Empty, _bright.Size),
                    Rectangle.FromLTRB(Math.Min(s.X, _end.X), Math.Min(s.Y, _end.Y), Math.Max(s.X, _end.X), Math.Max(s.Y, _end.Y)));
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= Native.WS_EX_TOOLWINDOW;
                return p;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // WinForms가 크기를 화면에 맞춰 줄이지 않도록 직접 배치한다.
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, _desktop.X, _desktop.Y, _desktop.Width, _desktop.Height, 0);
            WindowPlacement.Activate(Handle);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                DialogResult = DialogResult.Cancel;
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            _start = _end = e.Location;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_start == null) return;
            var before = Selection;
            _end = e.Location;
            // 큰 화면에서도 빠르게 움직이도록 바뀐 부분만 다시 그린다.
            var changed = Rectangle.Union(before, Selection);
            changed.Inflate(200, 60);
            Invalidate(changed);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || _start == null) return;
            _end = e.Location;
            if (Selection.Width >= 2 && Selection.Height >= 2) DialogResult = DialogResult.OK;
            else
            {
                // 실수로 한 번 누른 것은 취소로 보지 않고 다시 고르게 한다.
                _start = null;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(_dark, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;

            var s = Selection;
            if (s.Width > 0 && s.Height > 0)
            {
                g.DrawImage(_bright, s, s, GraphicsUnit.Pixel);
                g.PixelOffsetMode = PixelOffsetMode.None;
                using (var pen = new Pen(Color.FromArgb(0, 153, 255))) g.DrawRectangle(pen, s.X - 1, s.Y - 1, s.Width + 1, s.Height + 1);
                DrawLabel(g, $"{s.Width} × {s.Height}", new Point(s.X, s.Y), true);
            }
            else if (_start == null)
            {
                foreach (var m in Monitors.All()) DrawLabel(g, _hint, new Point(m.Bounds.X - _desktop.X + m.Bounds.Width / 2, m.Bounds.Y - _desktop.Y + m.Bounds.Height / 2), false);
            }
        }

        private void DrawLabel(Graphics g, string text, Point at, bool aboveCorner)
        {
            int dpi = Monitors.At(at.X + _desktop.X, at.Y + _desktop.Y).Dpi;
            using (var font = new Font(SystemFonts.MessageBoxFont.FontFamily, (aboveCorner ? 13f : 16f) * dpi / 96, GraphicsUnit.Pixel))
            using (var back = new SolidBrush(Color.FromArgb(210, 20, 20, 20)))
            {
                var size = Size.Ceiling(g.MeasureString(text, font));
                var box = aboveCorner
                    ? new Rectangle(at.X, at.Y - size.Height - 6 < 0 ? at.Y + 4 : at.Y - size.Height - 6, size.Width + 8, size.Height + 2)
                    : new Rectangle(at.X - size.Width / 2 - 12, at.Y - size.Height / 2 - 8, size.Width + 24, size.Height + 16);
                g.FillRectangle(back, box);
                g.DrawString(text, font, Brushes.White, box.X + (box.Width - size.Width) / 2f, box.Y + (box.Height - size.Height) / 2f);
            }
        }

        private static Bitmap Darken(Bitmap source)
        {
            var result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(result))
            using (var shade = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            {
                g.DrawImageUnscaled(source, 0, 0);
                g.FillRectangle(shade, 0, 0, source.Width, source.Height);
            }
            return result;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _dark.Dispose();
            base.Dispose(disposing);
        }
    }
}

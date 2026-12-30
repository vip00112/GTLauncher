using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using GTLauncher.Core.Capture;
using GTLauncher.Core.Layout;
using GTLauncher.Windows.Interop;
using GTLauncher.Windows.Shell;

namespace GTLauncher.Windows.Capture
{
    public sealed record RecordTexts(string Title, string Start, string Stop, string Close, string Starting, string Converting, string TooSmall);

    /// <summary>
    /// 녹화 영역을 둘러싼 테두리와 조작 막대. 가운데는 뚫려 있어 아래 프로그램을 그대로 조작할 수 있고, 테두리는 영역 밖에 있어 녹화되지 않는다.
    /// </summary>
    public sealed class RecordWindow : Form
    {
        private static readonly Color Back = Color.FromArgb(32, 32, 32), Idle = Color.FromArgb(0, 153, 255), Active = Color.FromArgb(230, 50, 50);

        private readonly Recorder _recorder;
        private readonly RecordTexts _texts;
        private readonly Button _toggle = new Button(), _close = new Button();
        private readonly Label _status = new Label();
        private readonly Timer _clock = new Timer { Interval = 250 };
        private readonly Stopwatch _elapsed = new Stopwatch();
        private int _dpi = 96, _fontDpi;
        private Font _font;

        public RecordWindow(Recorder recorder, RecordTexts texts, bool gif)
        {
            _recorder = recorder;
            _texts = texts;
            IsGif = gif;

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Text = texts.Title;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            DoubleBuffered = true;
            ResizeRedraw = true;

            foreach (var button in new[] { _toggle, _close })
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 0;
                button.ForeColor = Color.White;
                button.BackColor = Color.FromArgb(60, 60, 60);
                Controls.Add(button);
            }
            _close.Text = texts.Close;
            _status.ForeColor = Color.White;
            _status.BackColor = Back;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) BeginDrag(); };
            Controls.Add(_status);

            _toggle.Click += (s, e) => ToggleRequested?.Invoke();
            _close.Click += (s, e) => Close();
            _clock.Tick += (s, e) => UpdateStatus();
            recorder.StateChanged += OnStateChanged;
            UpdateTexts();
        }

        public bool IsGif { get; }

        public event Action ToggleRequested;

        /// <summary>녹화할 영역(실제 픽셀). 데스크톱을 벗어난 부분은 잘린다.</summary>
        public PixelRect? RecordArea
        {
            get
            {
                var hole = RectangleToScreen(Hole);
                return FFmpegCommands.ClipRegion(new PixelRect(hole.X, hole.Y, hole.Width, hole.Height), Monitors.Desktop());
            }
        }

        private int Border => Math.Max(3, 4 * _dpi / 96);
        private int BarHeight => 36 * _dpi / 96;
        private Rectangle Hole => new Rectangle(Border, Border, Math.Max(1, ClientSize.Width - Border * 2), Math.Max(1, ClientSize.Height - Border * 2 - BarHeight));

        public void ShowOn(MonitorDevice monitor)
        {
            _dpi = monitor.Dpi;
            int width = 640 * _dpi / 96 + Border * 2, height = 360 * _dpi / 96 + Border * 2 + BarHeight;
            var area = monitor.WorkArea;
            Bounds = new Rectangle(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
            Show();
            Arrange();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 변환 중에 닫으면 결과가 사라지므로 끝날 때까지 숨겨 두기만 한다.
            if (_recorder.State != RecorderState.Idle && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (_recorder.State == RecorderState.Recording) ToggleRequested?.Invoke();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _recorder.StateChanged -= OnStateChanged;
            _clock.Dispose();
            base.OnFormClosed(e);
            _font?.Dispose();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (IsHandleCreated) Arrange();
        }

        private void Arrange()
        {
            if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
            int pad = 4 * _dpi / 96, buttonHeight = BarHeight - pad * 2, y = ClientSize.Height - BarHeight + pad - Border / 2;
            if (_fontDpi != _dpi)
            {
                var old = _font;
                Font = _font = new Font(SystemFonts.MessageBoxFont.FontFamily, 13f * _dpi / 96, GraphicsUnit.Pixel);
                _fontDpi = _dpi;
                old?.Dispose();
            }

            int buttonWidth = 76 * _dpi / 96;
            _toggle.SetBounds(ClientSize.Width - Border - (buttonWidth + pad) * 2, y, buttonWidth, buttonHeight);
            _close.SetBounds(ClientSize.Width - Border - (buttonWidth + pad), y, buttonWidth, buttonHeight);
            _status.SetBounds(Border + pad, y, Math.Max(0, _toggle.Left - Border - pad * 2), buttonHeight);

            var region = new Region(ClientRectangle);
            region.Exclude(Hole);
            var previous = Region;
            Region = region;
            previous?.Dispose();
            UpdateStatus();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(_recorder.State == RecorderState.Recording ? Active : Idle);
            using (var back = new SolidBrush(Back)) e.Graphics.FillRectangle(back, Border, ClientSize.Height - BarHeight, ClientSize.Width - Border * 2, BarHeight - Border / 2);
        }

        private void OnStateChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke((Action) OnStateChanged);
                return;
            }
            if (_recorder.State == RecorderState.Recording)
            {
                _elapsed.Restart();
                _clock.Start();
            }
            else _clock.Stop();
            UpdateTexts();
            Invalidate();
        }

        private void UpdateTexts()
        {
            _toggle.Text = _recorder.State == RecorderState.Recording ? _texts.Stop : _texts.Start;
            _toggle.Enabled = _recorder.State == RecorderState.Idle || _recorder.State == RecorderState.Recording;
            _close.Enabled = _recorder.State == RecorderState.Idle;
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            if (_recorder.State == RecorderState.Starting) _status.Text = _texts.Starting;
            else if (_recorder.State == RecorderState.Converting) _status.Text = _texts.Converting;
            else if (_recorder.State == RecorderState.Recording) _status.Text = $"● {_elapsed.Elapsed:mm\\:ss}";
            else
            {
                var hole = Hole;
                bool tooSmall = hole.Width < FFmpegCommands.MinRecordSize || hole.Height < FFmpegCommands.MinRecordSize;
                _status.Text = tooSmall ? _texts.TooSmall : $"{hole.Width / 2 * 2} × {hole.Height / 2 * 2}";
            }
        }

        private void BeginDrag()
        {
            if (_recorder.State != RecorderState.Idle) return;
            _status.Capture = false;
            var message = Message.Create(Handle, 0xA1, (IntPtr) Native.HTCAPTION, IntPtr.Zero);
            WndProc(ref message);
        }

        protected override void WndProc(ref Message m)
        {
            const int wmDpiChanged = 0x02E0, wmGetMinMaxInfo = 0x0024;
            if (m.Msg == wmDpiChanged)
            {
                // 배율이 다른 모니터로 옮기면 막대만 다시 맞추고, 사용자가 정한 녹화 크기는 유지한다.
                var hole = Hole.Size;
                _dpi = m.WParam.ToInt32() & 0xFFFF;
                Size = new Size(hole.Width + Border * 2, hole.Height + Border * 2 + BarHeight);
                Arrange();
                return;
            }
            base.WndProc(ref m);

            if (m.Msg == wmGetMinMaxInfo)
            {
                // 기본값은 창 크기를 화면 크기로 제한해 화면 전체를 녹화 영역으로 잡을 수 없다.
                var desktop = Monitors.Desktop();
                System.Runtime.InteropServices.Marshal.WriteInt32(m.LParam, 24, 260 * _dpi / 96);
                System.Runtime.InteropServices.Marshal.WriteInt32(m.LParam, 28, BarHeight + Border * 2 + 16);
                System.Runtime.InteropServices.Marshal.WriteInt32(m.LParam, 32, desktop.Width + 200);
                System.Runtime.InteropServices.Marshal.WriteInt32(m.LParam, 36, desktop.Height + 200);
            }
            else if (m.Msg == Native.WM_NCHITTEST && m.Result == (IntPtr) Native.HTCLIENT && _recorder.State == RecorderState.Idle)
            {
                var p = PointToClient(new Point((short) (m.LParam.ToInt64() & 0xFFFF), (short) ((m.LParam.ToInt64() >> 16) & 0xFFFF)));
                m.Result = (IntPtr) HitTest(p);
            }
        }

        private int HitTest(Point p)
        {
            int grip = Border * 4;
            bool left = p.X < Border, right = p.X >= ClientSize.Width - Border, top = p.Y < Border, bottom = p.Y >= ClientSize.Height - Border;
            bool nearLeft = p.X < grip, nearRight = p.X >= ClientSize.Width - grip, nearTop = p.Y < grip, nearBottom = p.Y >= ClientSize.Height - grip;
            if ((top && nearLeft) || (left && nearTop)) return Native.HTTOPLEFT;
            if ((top && nearRight) || (right && nearTop)) return Native.HTTOPRIGHT;
            if ((bottom && nearLeft) || (left && nearBottom)) return Native.HTBOTTOMLEFT;
            if ((bottom && nearRight) || (right && nearBottom)) return Native.HTBOTTOMRIGHT;
            if (left) return Native.HTLEFT;
            if (right) return Native.HTRIGHT;
            if (top) return Native.HTTOP;
            return bottom ? Native.HTBOTTOM : Native.HTCAPTION;
        }
    }
}

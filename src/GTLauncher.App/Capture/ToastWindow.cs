using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GTLauncher.Core.Layout;
using GTLauncher.Windows.Shell;

namespace GTLauncher.UI.Capture
{
    /// <summary>화면 오른쪽 아래에 잠시 뜨는 알림. 지금 쓰는 프로그램의 초점을 빼앗지 않는다.</summary>
    public sealed class ToastWindow : Window
    {
        private static ToastWindow _current;
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private readonly TextBlock _message = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 300 };

        private ToastWindow(string message, BitmapSource thumbnail, (string Text, Action Run)[] actions, double seconds)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = Theme.DefaultFont;
            SetResourceReference(ForegroundProperty, "Text");
            FontSize = 13;
            Title = "GTLauncher";
            Left = Top = -32000;
            SetResourceReference(BackgroundProperty, "Panel");
            AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
            _message.Text = message;

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14) };
            if (thumbnail != null) row.Children.Add(new Image { Source = thumbnail, MaxWidth = 120, MaxHeight = 80, Margin = new Thickness(0, 0, 12, 0) });
            var column = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _message } };
            if (actions.Length > 0)
            {
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
                foreach (var action in actions)
                {
                    var button = new Button { Content = action.Text, Margin = new Thickness(0, 0, 6, 0) };
                    button.Click += (s, e) => { Close(); action.Run(); };
                    buttons.Children.Add(button);
                }
                column.Children.Add(buttons);
            }
            row.Children.Add(column);
            var border = new Border { BorderThickness = new Thickness(1), Child = row };
            border.SetResourceReference(Border.BorderBrushProperty, "Edge");
            Content = border;

            SourceInitialized += (s, e) =>
            {
                var handle = new WindowInteropHelper(this).Handle;
                WindowStyles.HideFromTaskSwitcher(handle, true);
                WindowStyles.ExcludeFromCapture(handle);
                var line = Theme.Brush("Line").Color;
                if (WindowStyles.SetRoundFrame(handle, line.R, line.G, line.B)) border.BorderThickness = new Thickness(0);
            };
            ContentRendered += (s, e) => Place();
            SizeChanged += (s, e) => Dispatcher.BeginInvoke((Action) Place);
            MouseEnter += (s, e) => _timer.Stop();
            MouseLeave += (s, e) => { if (seconds > 0) _timer.Start(); };
            MouseLeftButtonUp += (s, e) => Close();
            Closed += (s, e) => { _timer.Stop(); if (_current == this) _current = null; };
            if (seconds <= 0) return;
            _timer.Interval = TimeSpan.FromSeconds(seconds);
            _timer.Tick += (s, e) => Close();
            _timer.Start();
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            Dispatcher.BeginInvoke((Action) Place);
        }

        private void Place()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            var monitor = Monitors.Find(null);
            var size = WindowPlacement.GetRect(handle);
            int margin = 16 * monitor.Dpi / 96;
            var target = new PixelRect(monitor.WorkArea.Right - size.Width - margin, monitor.WorkArea.Bottom - size.Height - margin, size.Width, size.Height);
            if (target != size) WindowPlacement.Move(handle, target);
        }

        public static void ShowMessage(string message, params (string Text, Action Run)[] actions) => Open(message, null, 6, actions);

        public static void ShowFile(string message, string file, params (string Text, Action Run)[] actions) => Open(message, LoadThumbnail(file), 6, actions);

        /// <summary>초를 세는 알림. 닫을 때까지 남아 있다.</summary>
        public static ToastWindow ShowCountdown(string message) => Open(message, null, 0);

        /// <summary>떠 있는 알림을 닫고 화면에서 사라질 때까지 기다린다. 캡처하기 전에 부른다.</summary>
        public static async Task CloseCurrentAsync()
        {
            if (_current == null) return;
            _current.Close();
            await Task.Delay(150);
        }

        public void SetMessage(string message) => _message.Text = message;

        private static ToastWindow Open(string message, BitmapSource thumbnail, double seconds, params (string, Action)[] actions)
        {
            _current?.Close();
            _current = new ToastWindow(message, thumbnail, actions, seconds);
            _current.Show();
            return _current;
        }

        private static BitmapSource LoadThumbnail(string file)
        {
            if (!new[] { ".png", ".jpg", ".bmp", ".gif" }.Contains(Path.GetExtension(file).ToLowerInvariant())) return null;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 240;
                image.UriSource = new Uri(file);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception e) when (e is IOException || e is NotSupportedException || e is FileFormatException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}

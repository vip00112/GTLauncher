using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GTLauncher.Core;
using GTLauncher.Core.Settings;
using GTLauncher.UI.Dialogs;
using GTLauncher.UI.Editor;
using GTLauncher.UI.Launcher;

namespace GTLauncher.UI.Capture
{
    /// <summary>캡처한 그림에 펜과 형광펜으로 표시하는 창</summary>
    public partial class ImageEditorWindow : DialogWindow
    {
        private readonly AppHost _host;
        private readonly BitmapSource _source;
        private readonly Stack<Stroke> _redo = new Stack<Stroke>();
        private string _file;
        private Color _color;
        private double _zoom = 1;
        private int _savedStrokes;
        private bool _isReady;

        public ImageEditorWindow(AppHost host, string file)
        {
            _host = host;
            _file = file;
            InitializeComponent();

            _source = Load(file);
            Picture.Source = _source;
            Board.Width = _source.PixelWidth;
            Board.Height = _source.PixelHeight;
            RenderOptions.SetBitmapScalingMode(Picture, BitmapScalingMode.HighQuality);

            var settings = host.Settings.Capture;
            _color = (TileRenderer.ParseColor(settings.PenColor) as SolidColorBrush)?.Color ?? Colors.Red;
            SizeBox.Value = settings.PenSize;
            (settings.PenMode == PenMode.Pen ? PenButton : HighlighterButton).IsChecked = true;
            SizeBox.ValueChanged += UpdatePen;
            _isReady = true;
            UpdatePen();

            Ink.StrokeCollected += (s, e) =>
            {
                // Shift를 누른 채 그리면 시작점과 끝점을 잇는 직선이 된다.
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    var points = e.Stroke.StylusPoints;
                    var line = new Stroke(new StylusPointCollection(new[] { points.First(), points.Last() }), e.Stroke.DrawingAttributes);
                    Ink.Strokes.Remove(e.Stroke);
                    Ink.Strokes.Add(line);
                }
                _redo.Clear();
                UpdateState();
            };
            Loaded += (s, e) => FitToWindow();
            Closing += (s, e) =>
            {
                RememberPen();
                if (Ink.Strokes.Count == _savedStrokes) return;
                IsAsking = true;
                try
                {
                    int answer = MessageDialog.Show(this, Text.Get("SaveChanges"), Text.Get("Save"), Text.Get("DontSave"), Text.Get("Cancel"));
                    e.Cancel = answer == 2 || (answer == 0 && !SaveTo(_file));
                }
                finally
                {
                    IsAsking = false;
                }
            };
            UpdateState();
        }

        /// <summary>닫기 전에 저장할지 묻고 있는지</summary>
        public bool IsAsking { get; private set; }

        private static BitmapSource Load(string file)
        {
            // 편집하는 동안 파일을 잠그지 않는다.
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }

        private void FitToWindow()
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            // 100%는 그림의 1픽셀이 화면의 1픽셀이 되는 크기다.
            double fit = Math.Min(Scroller.ViewportWidth / _source.PixelWidth, Scroller.ViewportHeight / _source.PixelHeight);
            SetZoom(Math.Min(1 / dpi, fit));
        }

        private void SetZoom(double zoom)
        {
            _zoom = Math.Max(0.05, Math.Min(8, zoom));
            Board.LayoutTransform = new ScaleTransform(_zoom, _zoom);
            UpdateState();
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            SetZoom(_zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15));
            e.Handled = true;
        }

        private void OnToolChanged(object sender, RoutedEventArgs e) => UpdatePen();

        private void UpdatePen()
        {
            if (!_isReady) return;
            bool highlighter = HighlighterButton.IsChecked == true;
            double size = SizeBox.Value ?? 10;
            ColorSample.Fill = new SolidColorBrush(_color);
            Ink.DefaultDrawingAttributes = new DrawingAttributes
            {
                Color = _color, IsHighlighter = highlighter, IgnorePressure = true, FitToCurve = !highlighter,
                Width = highlighter ? size / 2 : size, Height = highlighter ? size * 2 : size,
                StylusTip = highlighter ? StylusTip.Rectangle : StylusTip.Ellipse
            };
        }

        private void OnColor(object sender, RoutedEventArgs e)
        {
            string picked = ColorDialogs.Pick(this, _color);
            if (picked == null) return;
            _color = (Color) ColorConverter.ConvertFromString(picked);
            UpdatePen();
        }

        private void RememberPen()
        {
            var old = _host.Settings.Capture;
            var changed = old with
            {
                PenMode = HighlighterButton.IsChecked == true ? PenMode.Highlighter : PenMode.Pen,
                PenColor = $"#{_color.R:X2}{_color.G:X2}{_color.B:X2}",
                PenSize = (int) (SizeBox.Value ?? old.PenSize)
            };
            if (changed != old) _host.RememberCapture(changed);
        }

        private void UpdateState()
        {
            UndoButton.IsEnabled = Ink.Strokes.Count > 0;
            RedoButton.IsEnabled = _redo.Count > 0;
            double percent = _zoom * (IsLoaded ? VisualTreeHelper.GetDpi(this).DpiScaleX : 1) * 100;
            StatusText.Text = Text.Get("EditorStatus", Path.GetFileName(_file), _source.PixelWidth, _source.PixelHeight, Math.Round(percent));
        }

        private void OnUndo(object sender, RoutedEventArgs e) => Undo();
        private void OnRedo(object sender, RoutedEventArgs e) => Redo();

        private void Undo()
        {
            if (Ink.Strokes.Count == 0) return;
            _redo.Push(Ink.Strokes[Ink.Strokes.Count - 1]);
            Ink.Strokes.RemoveAt(Ink.Strokes.Count - 1);
            // 저장한 뒤 되돌리면 파일과 달라진 것이므로 다시 저장할지 묻게 한다.
            if (Ink.Strokes.Count < _savedStrokes) _savedStrokes = -1;
            UpdateState();
        }

        private void Redo()
        {
            if (_redo.Count == 0) return;
            Ink.Strokes.Add(_redo.Pop());
            UpdateState();
        }

        private BitmapSource Render()
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(_source, new Rect(0, 0, _source.PixelWidth, _source.PixelHeight));
                foreach (var stroke in Ink.Strokes) stroke.Draw(dc);
            }
            var target = new RenderTargetBitmap(_source.PixelWidth, _source.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            target.Freeze();
            return target;
        }

        private bool SaveTo(string file)
        {
            try
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                BitmapEncoder encoder = extension == ".jpg" || extension == ".jpeg" ? new JpegBitmapEncoder { QualityLevel = 92 } : extension == ".bmp" ? new BmpBitmapEncoder() : (BitmapEncoder) new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(Render()));
                string temp = file + ".tmp";
                try
                {
                    using (var stream = File.Create(temp)) encoder.Save(stream);
                    // 덮어쓰다 디스크가 가득 차도 원래 그림이 남도록 다 쓴 파일과 바꾼다.
                    if (File.Exists(file)) File.Replace(temp, file, null, true);
                    else File.Move(temp, file);
                }
                finally
                {
                    File.Delete(temp);
                }

                _file = file;
                _savedStrokes = Ink.Strokes.Count;
                UpdateState();
                StatusText.Text = Text.Get("SavedTo", file);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Log.Error("Cannot save image", e);
                MessageDialog.Show(this, Text.Get("ImageSaveFailed", e.Message), Text.Get("Ok"));
                return false;
            }
        }

        private void OnSave(object sender, RoutedEventArgs e) => SaveTo(_file);

        private void OnSaveAs(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                FileName = Path.GetFileName(_file), InitialDirectory = Path.GetDirectoryName(_file),
                Filter = "PNG|*.png|JPG|*.jpg|BMP|*.bmp", FilterIndex = Math.Max(0, Array.IndexOf(new[] { ".png", ".jpg", ".bmp" }, Path.GetExtension(_file).ToLowerInvariant())) + 1
            };
            if (dialog.ShowDialog(this) == true) SaveTo(dialog.FileName);
        }

        private void OnCopy(object sender, RoutedEventArgs e) => Copy();

        private void Copy()
        {
            try
            {
                Clipboard.SetDataObject(new DataObject(DataFormats.Bitmap, Render()), true);
                StatusText.Text = Text.Get("Copied");
            }
            catch (ExternalException e)
            {
                Log.Error("Clipboard is in use", e);
                StatusText.Text = Text.Get("ClipboardBusy");
            }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.Z) Undo();
            else if (e.Key == Key.Y) Redo();
            else if (e.Key == Key.S) SaveTo(_file);
            else if (e.Key == Key.C) Copy();
            else if (e.Key == Key.D0) FitToWindow();
            else return;
            e.Handled = true;
        }
    }
}

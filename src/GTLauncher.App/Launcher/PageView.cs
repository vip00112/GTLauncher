using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GTLauncher.Core.Layout;

namespace GTLauncher.UI.Launcher
{
    /// <summary>한 페이지의 타일을 배치한다. 런처와 편집 화면이 함께 쓰므로 두 화면의 모습이 항상 같다.</summary>
    public sealed class PageView : Panel
    {
        private readonly PictureCache _pictures;

        public PageView(PictureCache pictures)
        {
            _pictures = pictures;
            ClipToBounds = true;
            KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Continue);
        }

        public Placement Placement { get; private set; }

        /// <summary>실제 픽셀을 DIP로 바꾸는 비율</summary>
        public double DipPerPixel { get; private set; } = 1;

        public double DipPerUnit => Placement.PixelsPerUnit * DipPerPixel;

        public IEnumerable<TileView> Tiles => InternalChildren.OfType<TileView>();

        public event Action<TileView> TileInvoked;
        public event Action<TileView> TileMenuRequested;

        public void SetPlacement(Placement placement, double dipPerPixel)
        {
            Placement = placement;
            DipPerPixel = dipPerPixel;
            foreach (var view in Tiles) view.Scale = DipPerUnit;
            InvalidateMeasure();
            InvalidateArrange();
        }

        public void SetTiles(IReadOnlyList<Tile> tiles, bool isEditing)
        {
            // 같은 타일의 화면 요소를 다시 써서 초점과 GIF 재생이 끊기지 않게 한다.
            var existing = Tiles.ToDictionary(v => v.Tile.Id);
            var views = new List<TileView>();
            foreach (var tile in tiles)
            {
                if (!existing.TryGetValue(tile.Id, out var view))
                {
                    view = new TileView();
                    view.Invoked += v => TileInvoked?.Invoke(v);
                    view.MenuRequested += v => TileMenuRequested?.Invoke(v);
                }
                view.Scale = DipPerUnit;
                view.Update(tile, _pictures.Get(tile.Image?.FileName), isEditing);
                views.Add(view);
            }

            if (!views.SequenceEqual(Tiles))
            {
                InternalChildren.Clear();
                foreach (var view in views) InternalChildren.Add(view);
            }
            InvalidateArrange();
        }

        public Rect GetTileRect(UnitRect bounds)
        {
            var r = Placement.TileRect(bounds);
            return new Rect(r.X * DipPerPixel, r.Y * DipPerPixel, r.Width * DipPerPixel, r.Height * DipPerPixel);
        }

        protected override Size MeasureOverride(Size available)
        {
            foreach (var view in Tiles) view.Measure(GetTileRect(view.Tile.Bounds).Size);
            return new Size(0, 0);
        }

        protected override Size ArrangeOverride(Size final)
        {
            foreach (var view in Tiles) view.Arrange(GetTileRect(view.Tile.Bounds));
            return final;
        }
    }

    /// <summary>타일 하나. 마우스, 키보드, 화면 낭독기로 실행할 수 있다.</summary>
    public sealed class TileView : FrameworkElement
    {
        private static readonly Brush EditBack = CreateFrozen(Color.FromArgb(40, 80, 130, 255));
        private TilePicture _picture;
        private DispatcherTimer _animation;
        private int _frame;
        private double _scale = 1;
        private bool _isEditing, _isPressed;

        public TileView()
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            FocusVisualStyle = null;
            IsVisibleChanged += (s, e) => UpdateAnimation();
            Loaded += (s, e) => { Theme.Changed += InvalidateVisual; UpdateAnimation(); };
            Unloaded += (s, e) => { Theme.Changed -= InvalidateVisual; UpdateAnimation(); };
        }

        public Tile Tile { get; private set; }

        public double Scale
        {
            get => _scale;
            set
            {
                if (_scale == value) return;
                _scale = value;
                InvalidateVisual();
            }
        }

        public event Action<TileView> Invoked;
        public event Action<TileView> MenuRequested;

        public void Update(Tile tile, TilePicture picture, bool isEditing)
        {
            bool changed = Tile != tile || _picture != picture || _isEditing != isEditing;
            if (!changed) return;

            Tile = tile;
            _picture = picture;
            _isEditing = isEditing;
            _frame = 0;
            // 장식용 타일은 키보드로 멈출 필요가 없다.
            Focusable = !isEditing && !(tile.Action is NoAction);
            IsHitTestVisible = !isEditing;
            ToolTip = string.IsNullOrWhiteSpace(tile.Label) && !isEditing && tile.DisplayName != "" ? tile.DisplayName : null;
            AutomationProperties.SetName(this, tile.DisplayName);
            UpdateAnimation();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var area = new Rect(RenderSize);
            // 투명한 부분도 누를 수 있게 한다.
            dc.DrawRectangle(_isEditing && _picture == null ? EditBack : Brushes.Transparent, null, area);
            var frame = _picture?.Frames[Math.Min(_frame, _picture.Frames.Count - 1)];
            TileRenderer.Draw(dc, Tile, frame, RenderSize, Scale, Theme.Brush("Text"));

            if (_isEditing || Tile.Action is NoAction) return;
            if (IsMouseOver) dc.DrawRectangle(Theme.Brush("Hover"), null, area);
            if (_isPressed) dc.DrawRectangle(Theme.Brush("Hover"), null, area);
            if (IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice && area.Width > 4 && area.Height > 4)
            {
                dc.DrawRectangle(null, new Pen(Theme.Brush("Focus"), 2), new Rect(1, 1, area.Width - 2, area.Height - 2));
            }
        }

        public void Invoke() => Invoked?.Invoke(this);

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            _isPressed = false;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            _isPressed = true;
            Focus();
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!_isPressed) return;
            _isPressed = false;
            InvalidateVisual();
            e.Handled = true;
            Invoke();
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            e.Handled = true;
            MenuRequested?.Invoke(this);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Enter || e.Key == Key.Space)
            {
                e.Handled = true;
                if (!e.IsRepeat) Invoke();
            }
            else if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                e.Handled = true;
                MenuRequested?.Invoke(this);
            }
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            InvalidateVisual();
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            InvalidateVisual();
        }

        // 보이지 않는 동안에는 GIF를 멈춰 CPU를 쓰지 않는다.
        private void UpdateAnimation()
        {
            bool play = _picture != null && _picture.IsAnimated && IsVisible && IsLoaded;
            if (!play)
            {
                _animation?.Stop();
                _animation = null;
                return;
            }
            if (_animation != null) return;

            _animation = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(_picture.Delays[_frame]) };
            _animation.Tick += (s, e) =>
            {
                if (_picture == null || !_picture.IsAnimated || Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
                _frame = (_frame + 1) % _picture.Frames.Count;
                ((DispatcherTimer) s).Interval = TimeSpan.FromMilliseconds(_picture.Delays[_frame]);
                InvalidateVisual();
            };
            _animation.Start();
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new TilePeer(this);

        private static Brush CreateFrozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private sealed class TilePeer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            public TilePeer(TileView owner) : base(owner) { }

            protected override AutomationControlType GetAutomationControlTypeCore() =>
                ((TileView) Owner).Tile.Action is NoAction ? AutomationControlType.Text : AutomationControlType.Button;

            protected override string GetClassNameCore() => "Tile";

            public override object GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);

            public void Invoke() => Owner.Dispatcher.BeginInvoke((Action) ((TileView) Owner).Invoke);
        }
    }
}

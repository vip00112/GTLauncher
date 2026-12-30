using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GTLauncher.Core.Launch;
using GTLauncher.Core.Layout;
using GTLauncher.UI.Dialogs;
using GTLauncher.UI.Editor;
using GTLauncher.Windows.Shell;
using Page = GTLauncher.Core.Layout.Page;

namespace GTLauncher.UI.Launcher
{
    /// <summary>항상 떠 있는 런처 창. 편집도 이 창 위에서 하므로 편집할 때 보이는 모습이 곧 실행 화면이다.</summary>
    public sealed class LauncherWindow : Window
    {
        private const string SearchGlyph = "\uE721", CloseGlyph = "\uE711";

        private readonly AppHost _host;
        private readonly PageView _page;
        private readonly EditOverlay _overlay;
        private readonly Grid _chrome = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        private readonly Grid _header = new Grid { Height = (CanvasSize.HeaderRows + CanvasSize.PaddingCells) * CanvasSize.Cell, VerticalAlignment = VerticalAlignment.Top };
        private readonly Border _frame = new Border { IsHitTestVisible = false };
        private readonly TextBlock _title = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 13, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(76, 0, 76, 0) };
        private readonly TextBlock _hint = new TextBlock { TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 40, 24, 10), FontSize = 12, IsHitTestVisible = false };
        private readonly Button _back, _search, _menu;
        private readonly TextBox _searchBox = new TextBox { MinHeight = 0, Height = 28, FontSize = 12, Padding = new Thickness(6, 0, 6, 0), Visibility = Visibility.Collapsed };
        private readonly ListBox _results = new ListBox { Margin = new Thickness(10, 40, 10, 10), Padding = new Thickness(3), Visibility = Visibility.Collapsed, FontSize = 12, Focusable = false };
        private readonly Stack<Guid> _history = new Stack<Guid>();
        private readonly DispatcherTimer _screenChanged = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private Guid _pageId;
        private EditorSession _session;
        private InspectorWindow _inspector;
        private IntPtr _handle;
        private int _screenRetries;

        public LauncherWindow(AppHost host)
        {
            _host = host;
            _pageId = host.Document.HomePageId;

            Title = "GTLauncher";
            WindowStyle = WindowStyle.None;
            // 작업 표시줄 단추로 최소화하고 되돌릴 수 있게 한다.
            ResizeMode = ResizeMode.CanMinimize;
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/GTLauncher;component/icon.ico"));
            ShowActivated = false;
            UseLayoutRounding = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = Theme.DefaultFont;
            AllowDrop = true;
            Focusable = true;
            FocusVisualStyle = null;
            // 타일에서는 한글을 조합하지 않는다. 이 설정은 상속되지 않으므로 초점을 받는 요소마다 끈다.
            PreviewGotKeyboardFocus += (s, e) =>
            {
                if (e.NewFocus is DependencyObject element && !(element is TextBox)) InputMethod.SetIsInputMethodEnabled(element, false);
            };
            SetResourceReference(BackgroundProperty, "Back");
            SetResourceReference(ForegroundProperty, "Text");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            // ClearType은 소수점 위치에 놓인 얇은 획에 색이 번져 보인다.
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);

            _page = new PageView(host.Pictures);
            _page.TileInvoked += v => { EndSearch(); Open(v.Tile); };
            _page.TileMenuRequested += ShowTileMenu;
            _overlay = new EditOverlay(host, _page) { Visibility = Visibility.Collapsed };

            _back = CreateHeaderButton("\uE72B", GoBack, HorizontalAlignment.Left, 6);
            _search = CreateHeaderButton(SearchGlyph, () => { if (IsSearching) EndSearch(); else BeginSearch(); }, HorizontalAlignment.Right, 38);
            _menu = CreateHeaderButton("\uE700", OpenMenu, HorizontalAlignment.Right, 6);
            foreach (UIElement e in new UIElement[] { _title, _searchBox, _back, _search, _menu }) _header.Children.Add(e);
            _hint.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            _chrome.Children.Add(_hint);
            _chrome.Children.Add(_header);
            _chrome.Children.Add(_results);
            Content = new Grid { Children = { _page, _overlay, _chrome, _frame } };
            _frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            Theme.Changed += UpdateFrame;

            _searchBox.TextChanged += (s, e) => UpdateResults();
            _searchBox.PreviewKeyDown += OnSearchKey;
            _results.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (!(ItemsControl.ContainerFromElement(_results, (DependencyObject) e.OriginalSource) is ListBoxItem item)) return;
                // 초점을 받지 않는 항목은 눌러도 저절로 선택되지 않는다.
                _results.SelectedItem = item;
                OpenResult();
            };

            // 목록의 빈 곳을 눌러도 검색이 닫히지 않게 한다.
            _results.MouseLeftButtonDown += (s, e) => e.Handled = true;

            // 모니터를 연결하거나 뺄 때는 변경 알림이 여러 번 오므로 마지막 알림을 기다린다.
            _screenChanged.Tick += (s, e) =>
            {
                FollowScreen();
                // 작업 표시줄이 늦게 자리를 잡는 경우를 위해 잠시 뒤에 다시 확인한다.
                if (++_screenRetries >= 6) _screenChanged.Stop();
            };
            Closing += (s, e) =>
            {
                // Alt+F4는 끝내지 않고 숨긴다. 완전히 끝내려면 메뉴의 종료를 쓴다.
                e.Cancel = true;
                if (CanConceal) Conceal();
            };
            StateChanged += (s, e) =>
            {
                if (!IsShown) EndSearch();
                // 최소화한 동안 바뀐 모니터와 레이아웃을 반영한다.
                else Dispatcher.BeginInvoke(DispatcherPriority.Render, (Action) FollowScreen);
            };
            UpdateTexts();
        }

        public bool IsEditing => _session != null;
        public bool IsShown => IsVisible && WindowState != WindowState.Minimized;
        /// <summary>대화 상자가 열린 동안 최소화하면 대화 상자까지 사라져 멈춘 것처럼 보인다.</summary>
        public bool CanConceal => !IsEditing && !ComponentDispatcher.IsThreadModal;

        /// <summary>저장하지 않은 편집 내용. 없으면 null</summary>
        public LayoutDocument EditedDocument => _session != null && _session.IsChanged ? _session.Document : null;

        private LayoutDocument Document => _session?.Document ?? _host.Document;

        private Page CurrentPage => _session?.Page ?? _host.Document.FindPage(_pageId) ?? _host.Document.Home;

        // ---------------------------------------------------------------- 창 배치

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_handle).AddHook(WndProc);
            UpdateFrame();
            ApplySettings();
        }

        private void UpdateFrame()
        {
            if (_handle == IntPtr.Zero) return;
            // Windows 11에서는 창 관리자가 둥근 모서리, 테두리, 그림자를 그린다. 그 전 버전에서는 테두리만 직접 그린다.
            var line = Theme.Brush("Line").Color;
            bool isDrawn = WindowStyles.SetRoundFrame(_handle, line.R, line.G, line.B);
            _frame.BorderThickness = new Thickness(isDrawn ? 0 : 1 / VisualTreeHelper.GetDpi(this).DpiScaleX);
        }

        private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int displayChange = 0x007E, settingChange = 0x001A, setWorkArea = 0x002F;
            if (message == displayChange || (message == settingChange && wParam.ToInt64() == setWorkArea)) OnScreenChanged();
            return IntPtr.Zero;
        }

        private void OnScreenChanged()
        {
            _screenRetries = 0;
            _screenChanged.Stop();
            _screenChanged.Start();
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            // WPF가 제안 크기를 적용한 다음에 정확한 크기로 바로잡는다.
            Dispatcher.BeginInvoke(DispatcherPriority.Render, (Action) FollowScreen);
            UpdateFrame();
        }

        private void FollowScreen()
        {
            var before = WindowPlacement.GetRect(_handle);
            UpdatePlacement();
            if (!IsEditing || WindowPlacement.GetRect(_handle) == before) return;
            // 편집 중에 런처가 다른 모니터로 옮겨지면 속성 창도 따라가게 한다.
            _overlay.CancelDrag();
            _inspector.Place(true);
        }

        public void ApplySettings()
        {
            Topmost = _host.Settings.Launcher.AlwaysOnTop;
            UpdateTexts();
            ShowDocument();
        }

        public void UpdatePlacement()
        {
            // 최소화한 창은 화면 밖의 작은 창이라 위치와 크기를 맞출 수 없다. 되돌아올 때 맞춘다.
            if (_handle == IntPtr.Zero || WindowState == WindowState.Minimized) return;
            var settings = _host.Settings.Launcher;
            var placement = LayoutEngine.Compute(Document.Canvas, Monitors.Find(settings.Monitor).Info, settings.Dock, settings.CellAdjust);
            if (WindowPlacement.GetRect(_handle) != placement.Window) WindowPlacement.Move(_handle, placement.Window);

            double dipPerPixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
            _page.SetPlacement(placement, dipPerPixel);
            _overlay.InvalidateVisual();

            // 머리글도 타일과 같은 비율로 커지게 한다.
            double scale = _page.DipPerUnit;
            _chrome.LayoutTransform = new ScaleTransform(scale, scale);
            _chrome.Width = Document.Canvas.WindowColumns * CanvasSize.Cell;
            _chrome.Height = Document.Canvas.WindowRows * CanvasSize.Cell;
        }

        /// <summary>실행 중인 것이 작업 표시줄에 계속 보이도록 창을 없애지 않고 최소화한다.</summary>
        public void Conceal() => WindowState = WindowState.Minimized;

        public void BringToFront()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            WindowPlacement.Activate(_handle);
        }

        // ---------------------------------------------------------------- 페이지

        public void ShowDocument()
        {
            var page = CurrentPage;
            _title.Text = page.ShowTitle || IsEditing ? page.Name : "";
            _back.Visibility = !IsEditing && page.Id != _host.Document.HomePageId ? Visibility.Visible : Visibility.Collapsed;
            _searchBox.Margin = new Thickness(_back.Visibility == Visibility.Visible ? 42 : 10, 0, 74, 0);
            // 편집할 때는 첫 줄 타일의 손잡이가 머리글에 걸쳐도 잡을 수 있게 한다.
            _chrome.IsHitTestVisible = !IsEditing;
            _search.Visibility = _menu.Visibility = IsEditing ? Visibility.Collapsed : Visibility.Visible;
            _hint.Visibility = page.Tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _hint.Text = Text.Get(IsEditing ? "EmptyPageEditing" : "EmptyPage");
            var before = WindowPlacement.GetRect(_handle);
            UpdatePlacement();
            if (WindowPlacement.GetRect(_handle) != before) _inspector?.AvoidLauncher();
            _page.SetTiles(page.Tiles, IsEditing);
        }

        private void UpdateTexts()
        {
            SetName(_back, "Back");
            SetName(_search, IsSearching ? "CloseSearch" : "Search");
            SetName(_menu, "Menu");
            AutomationProperties.SetName(_searchBox, Text.Get("Search"));
        }

        public Guid CurrentPageId => CurrentPage.Id;

        private void Open(Tile tile)
        {
            if (tile.Action is OpenPage link) GoTo(link.PageId);
            else _host.Launch(tile);
        }

        public void GoTo(Guid pageId)
        {
            if (IsEditing || _host.Document.FindPage(pageId) == null || pageId == _pageId) return;
            _history.Push(_pageId);
            Navigate(pageId);
        }

        private void Navigate(Guid pageId)
        {
            EndSearch();
            _pageId = pageId;
            ShowDocument();
        }

        private void GoBack()
        {
            if (_pageId == _host.Document.HomePageId) return;
            var target = _host.Document.HomePageId;
            while (_history.Count > 0)
            {
                var previous = _history.Pop();
                if (_host.Document.FindPage(previous) == null || previous == _pageId) continue;
                target = previous;
                break;
            }
            Navigate(target);
        }

        private void OpenMenu()
        {
            EndSearch();
            Menus.Open(_menu, _host.BuildMenu(), true);
        }

        private void ShowTileMenu(TileView view)
        {
            var tile = view.Tile;
            var entries = new List<MenuEntry>();
            if (tile.Action is OpenTarget open)
            {
                var plan = TargetResolver.Resolve(open);
                entries.Add(new MenuEntry(Text.Get("Open"), () => _host.Launch(tile)));
                if (!plan.IsUri)
                {
                    entries.Add(new MenuEntry(Text.Get("OpenAsAdmin"), () => _host.Launch(tile, true)));
                    if (IsFullPath(plan.FileName)) entries.Add(new MenuEntry(Text.Get("OpenLocation"), () => ShowInFolder(plan.FileName)));
                }
                entries.Add(null);
            }
            else if (tile.Action is OpenPage)
            {
                entries.Add(new MenuEntry(Text.Get("Open"), () => Open(tile)));
                entries.Add(null);
            }
            entries.Add(new MenuEntry(Text.Get("EditTile"), () => BeginEdit(tile.Id)));
            entries.Add(new MenuEntry(Text.Get("DeleteTile"), () => DeleteTile(tile)));
            Menus.Open(view, entries);
        }

        private static bool IsFullPath(string path)
        {
            try { return Path.IsPathRooted(path); }
            catch (ArgumentException) { return false; } // 경로에 쓸 수 없는 글자
        }

        private async void ShowInFolder(string path)
        {
            // 연결이 끊긴 네트워크 경로는 확인하는 데 오래 걸린다.
            if (await System.Threading.Tasks.Task.Run(() => File.Exists(path) || Directory.Exists(path))) ShellService.ShowInFolder(path);
            else MessageDialog.Show(this, Text.Get("LaunchNotFound", path), Text.Get("Ok"));
        }

        private void DeleteTile(Tile tile)
        {
            if (MessageDialog.Show(this, Text.Get("DeleteTileConfirm", tile.DisplayName), Text.Get("Delete"), Text.Get("Cancel")) != 0) return;
            _host.SaveLayout(_host.Document.RemoveTiles(CurrentPage.Id, new[] { tile.Id }));
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            if (e.Handled || IsEditing) return;
            e.Handled = true;
            Menus.Open(this, _host.BuildMenu());
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            if (IsEditing) return;
            if (e.ChangedButton == MouseButton.XButton1) GoBack();
            // 빈 곳을 누르면 검색을 닫는다.
            else if (e.ChangedButton == MouseButton.Left) EndSearch();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || IsEditing) return;
            var modifiers = Keyboard.Modifiers;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            e.Handled = true;
            if (key == Key.F && modifiers == ModifierKeys.Control) BeginSearch();
            else if ((key == Key.E && modifiers == ModifierKeys.Control) || key == Key.F2) BeginEdit(null);
            else if (key == Key.Back || key == Key.Escape || key == Key.BrowserBack || (key == Key.Left && modifiers == ModifierKeys.Alt)) GoBack();
            else if (key == Key.Apps) OpenMenu();
            else e.Handled = false;
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            // Tab으로 단추나 타일에 초점이 가면 Space나 Enter에 엉뚱한 것이 눌린다. 편집할 때는 Tab으로 타일을 고른다.
            if (e.Key == Key.Tab && !IsEditing) e.Handled = true;
            bool isLetter = e.Key >= Key.A && e.Key <= Key.Z;
            if (IsEditing || !isLetter || (Keyboard.Modifiers & ~ModifierKeys.Shift) != 0 || Keyboard.FocusedElement is TextBox) return;
            // 글자를 누르면 바로 검색한다. 한글처럼 조합하는 글자는 입력란으로 옮긴 뒤 같은 키를 다시 보내야 첫 글자도 조합된다.
            // 다시 보낸 키는 이미 눌러 둔 키보다 늦게 도착하므로, 조합이 필요 없으면 이 키가 그대로 입력란에 들어가게 둔다.
            BeginSearch();
            if (!IsComposing()) return;
            e.Handled = true;
            KeyInput.Send(KeyInterop.VirtualKeyFromKey(e.Key));
        }

        // 입력기의 상태는 입력기가 켜진 입력란에 초점이 있을 때만 알 수 있다.
        private static bool IsComposing() =>
            InputMethod.Current.ImeState == InputMethodState.On && (InputMethod.Current.ImeConversionMode & ImeConversionModeValues.Native) != 0;

        protected override void OnTextInput(TextCompositionEventArgs e)
        {
            base.OnTextInput(e);
            if (e.Handled || IsEditing || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
            // 숫자와 기호
            e.Handled = true;
            BeginSearch();
            _searchBox.Text = e.Text;
            _searchBox.CaretIndex = _searchBox.Text.Length;
        }

        // ---------------------------------------------------------------- 검색

        private bool IsSearching => _searchBox.Visibility == Visibility.Visible;

        private void BeginSearch()
        {
            if (IsEditing) return;
            _searchBox.Visibility = Visibility.Visible;
            _title.Visibility = Visibility.Collapsed;
            _search.Content = CloseGlyph;
            SetName(_search, "CloseSearch");
            _searchBox.Focus();
            _searchBox.SelectAll();
        }

        private void EndSearch()
        {
            if (!IsSearching) return;
            _searchBox.Text = "";
            _searchBox.Visibility = Visibility.Collapsed;
            _title.Visibility = Visibility.Visible;
            _search.Content = SearchGlyph;
            SetName(_search, "Search");
            // 초점을 가진 요소가 사라지면 키보드가 아무 데도 전달되지 않으므로 창이 받는다.
            if (IsActive) Focus();
        }

        protected override void OnDeactivated(EventArgs e)
        {
            base.OnDeactivated(e);
            EndSearch();
        }

        private void UpdateResults()
        {
            var hits = TileSearch.Find(_host.Document, _searchBox.Text);
            _results.Items.Clear();
            foreach (var hit in hits.Take(50))
            {
                var name = new TextBlock { Text = hit.Tile.DisplayName, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
                var page = new TextBlock { Text = hit.Page.Name, Opacity = 0.75, Margin = new Thickness(12, 0, 0, 0) };
                var item = new ListBoxItem { Tag = hit, Focusable = false };
                foreach (var block in new[] { name, page }) block.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = item });
                DockPanel.SetDock(page, Dock.Right);
                item.Content = new DockPanel { Children = { page, name } };
                AutomationProperties.SetName(item, $"{hit.Tile.DisplayName}, {hit.Page.Name}");
                _results.Items.Add(item);
            }
            if (hits.Count == 0) _results.Items.Add(new ListBoxItem { Content = Text.Get("NoResults"), IsEnabled = false, Focusable = false });
            else _results.SelectedIndex = 0;
            _results.Visibility = _searchBox.Text.Trim() == "" ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnSearchKey(object sender, KeyEventArgs e)
        {
            // 한글을 조합하는 중에는 Enter가 글자 확정에 쓰인다.
            var key = e.Key == Key.ImeProcessed ? Key.None : e.Key;
            if (key == Key.Escape) EndSearch();
            else if (key == Key.Enter) OpenResult();
            else if (key == Key.Down || key == Key.Up)
            {
                if (_results.Visibility == Visibility.Visible)
                {
                    _results.SelectedIndex = Math.Max(0, Math.Min(_results.Items.Count - 1, _results.SelectedIndex + (key == Key.Down ? 1 : -1)));
                    _results.ScrollIntoView(_results.SelectedItem);
                }
            }
            else return;
            e.Handled = true;
        }

        private void OpenResult()
        {
            if (!((_results.SelectedItem as ListBoxItem)?.Tag is SearchHit hit)) return;
            EndSearch();
            Open(hit.Tile);
        }

        // ---------------------------------------------------------------- 끌어다 놓기

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            e.Effects = ReadDrop(e.Data).Count > 0 ? DragDropEffects.Link & e.AllowedEffects : DragDropEffects.None;
            if (e.Effects == DragDropEffects.None && ReadDrop(e.Data).Count > 0) e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }

        protected override void OnDrop(DragEventArgs e)
        {
            base.OnDrop(e);
            var targets = ReadDrop(e.Data);
            if (targets.Count == 0) return;
            e.Handled = true;

            var at = e.GetPosition(_page);
            var (x, y) = _page.Placement.ToUnits(at.X / _page.DipPerPixel, at.Y / _page.DipPerPixel);
            // 파일을 끌어 온 프로그램이 기다리지 않도록 먼저 돌려준 뒤 처리한다.
            Dispatcher.BeginInvoke((Action) (() =>
            {
                var tiles = _host.CreateTiles(targets, CurrentPage, Document.Canvas, (int) x, (int) y);
                if (_session != null)
                {
                    _session.Apply(_session.Document.AddTiles(_session.PageId, tiles));
                    _session.Select(tiles.Select(t => t.Id));
                }
                else _host.SaveLayout(_host.Document.AddTiles(CurrentPage.Id, tiles));
            }));
        }

        private static IReadOnlyList<string> ReadDrop(IDataObject data)
        {
            if (data.GetDataPresent(DataFormats.FileDrop)) return data.GetData(DataFormats.FileDrop) as string[] ?? new string[0];
            string text = (data.GetDataPresent(DataFormats.UnicodeText) ? data.GetData(DataFormats.UnicodeText) as string : null)?.Trim();
            return text != null && text.IndexOf('\n') < 0 && (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                ? new[] { text } : new string[0];
        }

        // ---------------------------------------------------------------- 편집

        /// <param name="tileId">바로 선택할 타일. 없으면 null</param>
        public void BeginEdit(Guid? tileId)
        {
            // 검색으로 찾은 타일은 다른 페이지에 있을 수 있다.
            var page = tileId == null ? null : Document.Pages.FirstOrDefault(p => p.Tiles.Any(t => t.Id == tileId));
            if (page != null && _session != null) _session.ShowPage(page.Id);
            else if (page != null) _pageId = page.Id;
            if (_session == null)
            {
                EndSearch();
                _session = new EditorSession(_host.Document, CurrentPage.Id);
                _session.Changed += ShowDocument;
                _session.SaveRequested += SaveEdit;
                _overlay.Start(_session);
                _overlay.Visibility = Visibility.Visible;
                ShowDocument();
                _inspector = new InspectorWindow(_host, _session, SaveEdit, () => TryEndEdit()) { Owner = this };
                _inspector.PlaceBeside(_handle);
                _inspector.Show();
            }
            if (tileId != null) _session.Select(new[] { tileId.Value });
            BringToFront();
            _overlay.Focus();
        }

        private void SaveEdit()
        {
            var page = _session.PageId;
            if (_session.IsChanged && !_host.SaveLayout(_session.Document)) return;
            if (_host.Document.FindPage(page) != null) _pageId = page;
            CloseEditor();
        }

        /// <summary>편집을 끝낸다. 저장하지 않은 내용이 있으면 먼저 묻는다.</summary>
        /// <returns>편집 중이 아니거나 끝냈으면 true</returns>
        public bool TryEndEdit()
        {
            if (_session == null) return true;
            if (_session.IsChanged)
            {
                int answer = MessageDialog.Show(this, Text.Get("SaveChanges"), Text.Get("Save"), Text.Get("DontSave"), Text.Get("Cancel"));
                if (answer == 2) return false;
                if (answer == 0)
                {
                    SaveEdit();
                    return _session == null;
                }
            }
            CloseEditor();
            return true;
        }

        private void CloseEditor()
        {
            _session.Changed -= ShowDocument;
            _session = null;
            _overlay.Stop();
            _overlay.Visibility = Visibility.Collapsed;
            _inspector.CloseEditor();
            _inspector = null;
            _history.Clear();
            ShowDocument();
            if (!IsShown) return;
            BringToFront();
            Focus();
        }

        // 창은 활성화됐는데 초점을 받은 요소가 없으면 단축키가 동작하지 않는다.
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action) (() =>
            {
                if (IsActive && !(Keyboard.FocusedElement is UIElement focused && focused.IsVisible)) Focus();
            }));
        }

        private static Button CreateHeaderButton(string glyph, Action click, HorizontalAlignment side, double offset)
        {
            var button = new Button { Content = glyph, FontSize = 13, Width = 30, Height = 30, HorizontalAlignment = side, Focusable = false };
            button.Margin = side == HorizontalAlignment.Left ? new Thickness(offset, 0, 0, 0) : new Thickness(0, 0, offset, 0);
            button.SetResourceReference(StyleProperty, "IconButton");
            button.Click += (s, e) => click();
            return button;
        }

        private static void SetName(Button button, string key)
        {
            button.ToolTip = Text.Get(key);
            AutomationProperties.SetName(button, Text.Get(key));
        }
    }
}

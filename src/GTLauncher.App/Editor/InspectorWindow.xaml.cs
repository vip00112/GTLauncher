using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using GTLauncher.Core;
using GTLauncher.Core.Launch;
using GTLauncher.Core.Layout;
using GTLauncher.UI.Dialogs;
using GTLauncher.UI.Launcher;
using GTLauncher.Windows.Shell;
using Forms = System.Windows.Forms;
using Page = GTLauncher.Core.Layout.Page;

namespace GTLauncher.UI.Editor
{
    /// <summary>선택한 타일과 페이지의 속성 창. 바꾸는 즉시 런처에 보이고, 저장해야 확정된다.</summary>
    public partial class InspectorWindow : DialogWindow
    {
        private static IReadOnlyList<(string Display, string Name)> _fonts;
        private static readonly Dictionary<string, string> FontAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private readonly AppHost _host;
        private readonly EditorSession _session;
        private readonly Action _save, _cancel;
        private readonly Dictionary<Guid, OpenTarget> _lastOpen = new Dictionary<Guid, OpenTarget>();
        private bool _isLoading, _isClosing, _isChecking;
        private string _checkedTarget;
        private Guid? _checkedTile;
        private IntPtr _launcher;

        public InspectorWindow(AppHost host, EditorSession session, Action save, Action cancel)
        {
            _host = host;
            _session = session;
            _save = save;
            _cancel = cancel;
            InitializeComponent();

            if (_fonts == null) LoadFonts();
            _isLoading = true;
            foreach (var font in _fonts) FontBox.Items.Add(new ComboBoxItem { Content = font.Display, Tag = font.Name });
            _isLoading = false;

            LabelBox.TextChanged += (s, e) => Change(t => t with { Label = LabelBox.Text.Replace("\r\n", "\n") }, "label");
            TargetBox.TextChanged += (s, e) => ChangeOpen(o => o with { Target = TargetBox.Text }, "target");
            ArgumentsBox.TextChanged += (s, e) => ChangeOpen(o => o with { Arguments = ArgumentsBox.Text }, "arguments");
            FolderBox.TextChanged += (s, e) => ChangeOpen(o => o with { WorkingDirectory = FolderBox.Text }, "folder");
            TextPositionPicker.Changed += () => ChangeText(t => t with { Position = (TextPosition) TextPositionPicker.Index });
            FontSizeBox.ValueChanged += () => ChangeText(t => t with { Size = FontSizeBox.Value.Value }, "size");
            XBox.ValueChanged += () => ChangeBounds(b => b with { X = (int) XBox.Value.Value }, "x");
            YBox.ValueChanged += () => ChangeBounds(b => b with { Y = (int) YBox.Value.Value }, "y");
            WidthBox.ValueChanged += () => ChangeBounds(b => b with { Width = (int) WidthBox.Value.Value }, "width");
            HeightBox.ValueChanged += () => ChangeBounds(b => b with { Height = (int) HeightBox.Value.Value }, "height");
            ColumnsBox.ValueChanged += ChangeCanvas;
            RowsBox.ValueChanged += ChangeCanvas;

            session.Changed += Refresh;
            session.PropertiesRequested += FocusProperties;
            Closing += (s, e) =>
            {
                if (_isClosing) return;
                e.Cancel = true;
                Dispatcher.BeginInvoke(_cancel);
            };
            Refresh();
        }

        public void CloseEditor()
        {
            _isClosing = true;
            _session.Changed -= Refresh;
            _session.PropertiesRequested -= FocusProperties;
            Close();
        }

        public void PlaceBeside(IntPtr launcher)
        {
            _launcher = launcher;
            SourceInitialized += (s, e) => Place(true);
            ContentRendered += (s, e) => Place(true);
            // 내용에 따라 높이가 바뀌어도 화면 밖으로 나가지 않게 한다. 사용자가 옮긴 자리는 유지한다.
            SizeChanged += (s, e) => Dispatcher.BeginInvoke((Action) (() => Place(false)));
        }

        /// <summary>편집 중에 런처가 커지거나 옮겨져 속성 창에 가려지면 비켜 준다.</summary>
        public void AvoidLauncher()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            PixelRect a = WindowPlacement.GetRect(_launcher), b = WindowPlacement.GetRect(handle);
            if (a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom) Place(true);
        }

        /// <param name="beside">런처를 가리지 않는 자리로 옮긴다. false이면 지금 자리에서 화면 안으로만 들여놓는다.</param>
        public void Place(bool beside)
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero || _isClosing) return;

            var target = WindowPlacement.GetRect(_launcher);
            var size = WindowPlacement.GetRect(handle);
            var anchor = beside ? target : size;
            var monitor = Monitors.At(anchor.X + anchor.Width / 2, anchor.Y + anchor.Height / 2);
            var area = monitor.WorkArea;
            // 배율이 높은 작은 화면에서도 저장 단추가 가려지지 않게 한다. 넘치는 내용은 스크롤된다.
            MaxHeight = Math.Min(720, area.Height * 96.0 / monitor.Dpi);
            int height = Math.Min(size.Height, area.Height);

            int x = size.X, y = size.Y;
            const int gap = 12;
            if (beside)
            {
                if (target.Right + gap + size.Width <= area.Right) (x, y) = (target.Right + gap, target.Bottom - height);
                else if (target.X - gap - size.Width >= area.X) (x, y) = (target.X - gap - size.Width, target.Bottom - height);
                else (x, y) = (target.X + (target.Width - size.Width) / 2, target.Y - gap - height >= area.Y ? target.Y - gap - height : target.Bottom + gap);
            }
            x = Math.Max(area.X, Math.Min(x, area.Right - size.Width));
            y = Math.Max(area.Y, Math.Min(y, area.Bottom - height));
            if (x != size.X || y != size.Y) WindowPlacement.Move(handle, new PixelRect(x, y, size.Width, height));
        }

        private static void LoadFonts()
        {
            var language = XmlLanguage.GetLanguage(System.Globalization.CultureInfo.InstalledUICulture.IetfLanguageTag);
            var families = Fonts.SystemFontFamilies.ToList();
            _fonts = families
                .Select(f => (Display: f.FamilyNames.TryGetValue(language, out var name) ? name : f.Source, Name: f.Source))
                .Distinct().OrderBy(f => f.Display, StringComparer.CurrentCulture).ToList();
            foreach (var family in families)
            {
                foreach (var name in family.FamilyNames.Values) FontAliases[name] = family.Source;
            }
        }

        // 2.x에서 가져온 "맑은 고딕"처럼 다른 언어로 적힌 이름도 목록에서 찾는다.
        private ComboBoxItem FindFont(string name)
        {
            name = string.IsNullOrWhiteSpace(name) ? Theme.DefaultFontName : name;
            string source = FontAliases.TryGetValue(name, out var found) ? found : name;
            return FontBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => string.Equals((string) i.Tag, source, StringComparison.OrdinalIgnoreCase)) ?? AddMissingFont(name);
        }

        // ---------------------------------------------------------------- 표시

        private void Refresh()
        {
            _isLoading = true;
            var document = _session.Document;
            UndoButton.IsEnabled = _session.CanUndo;
            RedoButton.IsEnabled = _session.CanRedo;

            FillPages(PageBox, document.Pages, _session.PageId);
            ColumnsBox.Value = document.Canvas.Columns;
            RowsBox.Value = document.Canvas.Rows - CanvasSize.HeaderRows;
            var placement = LayoutEngine.Compute(document.Canvas, Monitors.Find(_host.Settings.Launcher.Monitor).Info, _host.Settings.Launcher.Dock, _host.Settings.Launcher.CellAdjust);
            SizeHint.Text = Text.Get(placement.IsShrunk ? "SizeShrunk" : "SizeCells");

            int outside = LayoutEdits.CountOutside(document);
            OutsidePanel.Visibility = outside > 0 ? Visibility.Visible : Visibility.Collapsed;
            OutsideText.Text = Text.Get("TilesOutside", outside);

            var tiles = _session.SelectedTiles;
            var tile = _session.Primary;
            // 타일을 다시 고르면 그 사이에 파일이 생겼을 수 있으므로 다시 확인한다.
            if (tile?.Id != _checkedTile) _checkedTarget = null;
            _checkedTile = tile?.Id;
            EmptyText.Visibility = tile == null ? Visibility.Visible : Visibility.Collapsed;
            Fields.Visibility = tile == null ? Visibility.Collapsed : Visibility.Visible;
            if (tile != null)
            {
                SelectionText.Text = tiles.Count > 1 ? Text.Get("TilesSelected", tiles.Count) : Text.Get("TileSelected");
                SingleFields.Visibility = tiles.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
                SetText(LabelBox, tile.Label);
                ShowAction(tile);

                ClearImageButton.IsEnabled = tiles.Any(t => t.Image != null);
                PlacementBox.IsEnabled = ClearImageButton.IsEnabled;
                PlacementBox.SelectedIndex = tile.Image == null ? -1 : (int) tile.Image.Placement;
                IconButton.IsEnabled = tiles.Any(t => t.Action is OpenTarget o && o.Target != "" && !TargetResolver.IsUri(TargetResolver.Expand(o.Target)));

                FontBox.SelectedItem = FindFont(tile.Text.FontFamily);
                FontSizeBox.Value = Same(tiles, t => t.Text.Size);
                BoldButton.IsChecked = tiles.All(t => t.Text.Bold);
                ItalicButton.IsChecked = tiles.All(t => t.Text.Italic);
                UnderlineButton.IsChecked = tiles.All(t => t.Text.Underline);
                StrikeButton.IsChecked = tiles.All(t => t.Text.Strikethrough);
                TextPositionPicker.Index = tiles.All(t => t.Text.Position == tile.Text.Position) ? (int) tile.Text.Position : -1;
                AutoColorButton.IsEnabled = tiles.Any(t => t.Text.Color != null);

                XBox.Value = Same(tiles, t => t.Bounds.X);
                YBox.Value = Same(tiles, t => t.Bounds.Y);
                WidthBox.Value = Same(tiles, t => t.Bounds.Width);
                HeightBox.Value = Same(tiles, t => t.Bounds.Height);
            }
            _isLoading = false;
        }

        private void ShowAction(Tile tile)
        {
            var open = tile.Action as OpenTarget;
            ActionBox.SelectedIndex = open != null ? 0 : tile.Action is OpenPage ? 1 : 2;
            OpenFields.Visibility = open != null ? Visibility.Visible : Visibility.Collapsed;
            LinkBox.Visibility = tile.Action is OpenPage ? Visibility.Visible : Visibility.Collapsed;
            if (open != null)
            {
                SetText(TargetBox, open.Target);
                SetText(ArgumentsBox, open.Arguments);
                SetText(FolderBox, open.WorkingDirectory);
                AdminBox.IsChecked = open.RunAsAdmin;
                if (open.Arguments != "" || open.WorkingDirectory != "" || open.RunAsAdmin) AdvancedFields.IsExpanded = true;
                CheckTarget(open);
            }
            if (tile.Action is OpenPage link) FillPages(LinkBox, _session.Document.Pages.Where(p => p.Id != _session.PageId), link.PageId);
        }

        // 연결이 끊긴 네트워크 드라이브는 확인하는 데 오래 걸리므로 화면을 멈추지 않고 한 번에 하나씩만 검사한다.
        private async void CheckTarget(OpenTarget open)
        {
            var plan = TargetResolver.Resolve(open);
            bool isFile = !plan.IsUri && plan.FileName.Length >= 3 && plan.FileName[1] == ':';
            string target = isFile ? plan.FileName : null;
            if (target == null) TargetWarning.Visibility = Visibility.Collapsed;
            if (target == _checkedTarget) return;
            _checkedTarget = target;
            // 확인하는 동안 앞의 결과가 남아 있지 않게 한다.
            TargetWarning.Visibility = Visibility.Collapsed;
            if (_isChecking) return;

            _isChecking = true;
            string checking;
            do
            {
                checking = _checkedTarget;
                bool isMissing = checking != null && await Task.Run(() => !File.Exists(checking) && !Directory.Exists(checking));
                if (checking == _checkedTarget) TargetWarning.Visibility = isMissing ? Visibility.Visible : Visibility.Collapsed;
            }
            while (checking != _checkedTarget);
            _isChecking = false;
        }

        private static void FillPages(ComboBox box, IEnumerable<Page> pages, Guid selected)
        {
            var list = pages.ToList();
            bool same = box.Items.Count == list.Count && box.Items.Cast<ComboBoxItem>().Zip(list, (i, p) => (Guid) i.Tag == p.Id && (string) i.Content == p.Name).All(x => x);
            if (!same)
            {
                box.Items.Clear();
                foreach (var page in list) box.Items.Add(new ComboBoxItem { Content = page.Name, Tag = page.Id });
            }
            box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (Guid) i.Tag == selected);
        }

        private ComboBoxItem AddMissingFont(string name)
        {
            var item = new ComboBoxItem { Content = Text.Get("MissingFont", name), Tag = name };
            FontBox.Items.Add(item);
            return item;
        }

        private static void SetText(TextBox box, string text)
        {
            // 입력하는 동안 다시 넣으면 커서가 처음으로 돌아가므로, 값이 다를 때만 넣는다.
            if (box.Text.Replace("\r\n", "\n") != text.Replace("\r\n", "\n")) box.Text = text;
        }

        private static double? Same(IReadOnlyList<Tile> tiles, Func<Tile, double> read) =>
            tiles.All(t => read(t) == read(tiles[0])) ? read(tiles[0]) : (double?) null;

        private void FocusProperties()
        {
            Activate();
            if (!SingleFields.IsVisible) return;
            LabelBox.Focus();
            LabelBox.SelectAll();
        }

        // ---------------------------------------------------------------- 변경

        private void Change(Func<Tile, Tile> change, string mergeKey = null)
        {
            if (!_isLoading) _session.ChangeSelected(change, mergeKey);
        }

        private void ChangeText(Func<TextStyle, TextStyle> change, string mergeKey = null) => Change(t => t with { Text = change(t.Text) }, mergeKey);

        private void ChangeBounds(Func<UnitRect, UnitRect> change, string mergeKey) => Change(t => t with { Bounds = change(t.Bounds) }, mergeKey);

        private void ChangeOpen(Func<OpenTarget, OpenTarget> change, string mergeKey = null) =>
            Change(t => t.Action is OpenTarget open ? t with { Action = change(open) } : t, mergeKey);

        private void ChangeCanvas()
        {
            if (_isLoading) return;
            var canvas = new CanvasSize((int) ColumnsBox.Value.Value, (int) RowsBox.Value.Value + CanvasSize.HeaderRows).Clamp();
            if (canvas != _session.Document.Canvas) _session.Apply(_session.Document with { Canvas = canvas }, "canvas");
        }

        private void OnActionKind(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            foreach (var tile in _session.SelectedTiles)
            {
                if (tile.Action is OpenTarget open) _lastOpen[tile.Id] = open;
            }
            switch (ActionBox.SelectedIndex)
            {
                case 0:
                    // 잠시 다른 동작을 골랐다가 돌아와도 입력해 둔 경로가 남아 있게 한다.
                    Change(t => t with { Action = _lastOpen.TryGetValue(t.Id, out var last) ? last : new OpenTarget("") });
                    break;
                case 1:
                    var target = _session.Document.Pages.FirstOrDefault(p => p.Id != _session.PageId);
                    if (target == null)
                    {
                        // 연결할 페이지가 없으면 바로 만들게 한다.
                        string name = InputDialog.Ask(this, Text.Get("NewPageName"));
                        if (name == null)
                        {
                            Refresh();
                            return;
                        }
                        var document = _session.Document.AddPage(name, out target);
                        _session.Apply(document.UpdateTiles(_session.PageId, _session.Selection.ToList(), t => t with { Action = new OpenPage(target.Id) }));
                        return;
                    }
                    Change(t => t with { Action = new OpenPage(target.Id) });
                    break;
                default:
                    Change(t => t with { Action = new NoAction() });
                    break;
            }
        }

        private void OnLinkSelected(object sender, SelectionChangedEventArgs e)
        {
            if (LinkBox.SelectedItem is ComboBoxItem item) Change(t => t with { Action = new OpenPage((Guid) item.Tag) });
        }

        private void OnAdmin(object sender, RoutedEventArgs e) => ChangeOpen(o => o with { RunAsAdmin = AdminBox.IsChecked == true });

        private void OnFont(object sender, SelectionChangedEventArgs e)
        {
            if (FontBox.SelectedItem is ComboBoxItem item) ChangeText(t => t with { FontFamily = (string) item.Tag });
        }

        private void OnStyle(object sender, RoutedEventArgs e)
        {
            bool on = ((System.Windows.Controls.Primitives.ToggleButton) sender).IsChecked == true;
            if (sender == BoldButton) ChangeText(t => t with { Bold = on });
            else if (sender == ItalicButton) ChangeText(t => t with { Italic = on });
            else if (sender == UnderlineButton) ChangeText(t => t with { Underline = on });
            else ChangeText(t => t with { Strikethrough = on });
        }

        private void OnColor(object sender, RoutedEventArgs e)
        {
            var current = (TileRenderer.ParseColor(_session.Primary?.Text.Color) as SolidColorBrush ?? Theme.Brush("Text")).Color;
            string color = ColorDialogs.Pick(this, current);
            if (color != null) ChangeText(t => t with { Color = color });
        }

        private void OnAutoColor(object sender, RoutedEventArgs e) => ChangeText(t => t with { Color = null });

        private void OnPlacement(object sender, SelectionChangedEventArgs e)
        {
            if (PlacementBox.SelectedIndex >= 0) Change(t => t.Image == null ? t : t with { Image = t.Image with { Placement = (ImagePlacement) PlacementBox.SelectedIndex } });
        }

        private void OnChooseImage(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Text.Get("ImageFiles") + "|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff;*.ico" };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                string name = TilePicture.Load(dialog.FileName) == null ? null : _host.Images.Add(File.ReadAllBytes(dialog.FileName));
                if (name == null) MessageDialog.Show(this, Text.Get("ImageInvalid"), Text.Get("Ok"));
                else SetImage(t => name, null);
            }
            catch (Exception x) when (x is IOException || x is UnauthorizedAccessException)
            {
                MessageDialog.Show(this, Text.Get("ImageFailed", x.Message), Text.Get("Ok"));
            }
        }

        private void OnUseIcon(object sender, RoutedEventArgs e)
        {
            var icons = _session.SelectedTiles.Where(t => t.Action is OpenTarget).ToDictionary(t => t.Id, t =>
            {
                var png = ShellService.GetIconPng(TargetResolver.Resolve((OpenTarget) t.Action).FileName);
                return png == null ? null : _host.Images.Add(png);
            });
            if (icons.Values.All(i => i == null)) MessageDialog.Show(this, Text.Get("IconFailed"), Text.Get("Ok"));
            else SetImage(t => icons.TryGetValue(t.Id, out var name) ? name : null, ImagePlacement.IconTop);
        }

        private void SetImage(Func<Tile, string> file, ImagePlacement? initial) => Change(t =>
        {
            string name = file(t);
            return name == null ? t : t with { Image = new TileImage(name, t.Image?.Placement ?? initial ?? (string.IsNullOrWhiteSpace(t.Label) ? ImagePlacement.Fill : ImagePlacement.IconTop)) };
        });

        private void OnRemoveImage(object sender, RoutedEventArgs e) => Change(t => t with { Image = null });

        private void OnBrowseFile(object sender, RoutedEventArgs e)
        {
            // 바로가기를 고르면 원본의 인수까지 가져오기 위해 바로가기 자체를 돌려받는다.
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Text.Get("AllFiles") + "|*.*", DereferenceLinks = false };
            if (dialog.ShowDialog(this) == true) SetTarget(dialog.FileName);
        }

        private void OnBrowseFolder(object sender, RoutedEventArgs e)
        {
            using (var dialog = new Forms.FolderBrowserDialog())
            {
                if (dialog.ShowDialog() == Forms.DialogResult.OK) SetTarget(dialog.SelectedPath);
            }
        }

        private void SetTarget(string path)
        {
            var tile = _session.Primary;
            if (tile == null) return;
            // 막 만든 타일이면 이름과 아이콘까지 채워 준다.
            bool isNew = tile.Label == "" || tile.Label == Text.Get("NewTile");
            string icon = tile.Image == null && ShellService.GetIconPng(path) is byte[] png ? _host.Images.Add(png) : null;
            Change(t => t with
            {
                Action = ShellService.CreateTarget(path),
                Label = isNew ? TargetResolver.SuggestLabel(path) : t.Label,
                Image = icon == null ? t.Image : new TileImage(icon, ImagePlacement.IconTop)
            });
        }

        // ---------------------------------------------------------------- 페이지와 도구 모음

        private void OnPageSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!_isLoading && PageBox.SelectedItem is ComboBoxItem item) _session.ShowPage((Guid) item.Tag);
        }

        private void OnPageMenu(object sender, RoutedEventArgs e)
        {
            var page = _session.Page;
            bool isHome = page.Id == _session.Document.HomePageId;
            Menus.Open(PageMenuButton, new[]
            {
                new MenuEntry(Text.Get("AddPage"), () =>
                {
                    string name = InputDialog.Ask(this, Text.Get("NewPageName"));
                    if (name == null) return;
                    _session.Apply(_session.Document.AddPage(name, out var added));
                    _session.ShowPage(added.Id);
                }),
                new MenuEntry(Text.Get("RenamePage"), () =>
                {
                    string name = InputDialog.Ask(this, Text.Get("RenamePageName"), page.Name);
                    if (name != null && name != page.Name) _session.Apply(_session.Document.ReplacePage(page with { Name = name }));
                }),
                new MenuEntry(Text.Get(page.ShowTitle ? "HidePageTitle" : "ShowPageTitle"), () => _session.Apply(_session.Document.ReplacePage(page with { ShowTitle = !page.ShowTitle }))),
                null,
                new MenuEntry(Text.Get("DeletePage"), isHome ? (Action) null : () =>
                {
                    int links = _session.Document.CountLinksTo(page.Id);
                    if (page.Tiles.Count + links > 0 && MessageDialog.Show(this, Text.Get("DeletePageConfirm", page.Name, page.Tiles.Count, links), Text.Get("Delete"), Text.Get("Cancel")) != 0) return;
                    _session.Apply(_session.Document.RemovePage(page.Id));
                })
            }, true);
        }

        private void OnAddTile(object sender, RoutedEventArgs e)
        {
            _session.AddTile(0, 0);
            FocusProperties();
        }

        private void OnBringInside(object sender, RoutedEventArgs e) => _session.Apply(LayoutEdits.BringInside(_session.Document));

        private void OnUndo(object sender, RoutedEventArgs e) => _session.Undo();
        private void OnRedo(object sender, RoutedEventArgs e) => _session.Redo();
        private void OnSave(object sender, RoutedEventArgs e) => _save();
        private void OnCancel(object sender, RoutedEventArgs e) => _cancel();

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            // 입력란의 자체 실행 취소 대신 편집 전체의 실행 취소를 쓴다.
            if (e.Key == Key.S) _save();
            else if (e.Key == Key.Z) _session.Undo();
            else if (e.Key == Key.Y) _session.Redo();
            else return;
            e.Handled = true;
        }
    }

    internal static class ColorDialogs
    {
        /// <summary>색을 고르게 하고 #RRGGBB로 돌려준다. 취소하면 null</summary>
        public static string Pick(Window owner, Color current)
        {
            using (var dialog = new Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B) })
            {
                var parent = new Forms.NativeWindow();
                parent.AssignHandle(new WindowInteropHelper(owner).Handle);
                try
                {
                    return dialog.ShowDialog(parent) == Forms.DialogResult.OK ? $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}" : null;
                }
                finally
                {
                    parent.ReleaseHandle();
                }
            }
        }
    }
}

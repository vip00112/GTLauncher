using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GTLauncher.Windows.Shell;

namespace GTLauncher.UI.Dialogs
{
    /// <summary>모든 보조 창의 공통 모양</summary>
    public class DialogWindow : Window
    {
        static DialogWindow() => EventManager.RegisterClassHandler(typeof(ComboBox), PreviewMouseWheelEvent, new MouseWheelEventHandler(OnComboBoxWheel));

        // 창을 스크롤하려다 목록의 값을 바꾸지 않게 한다.
        private static void OnComboBoxWheel(object sender, MouseWheelEventArgs e)
        {
            var box = (ComboBox) sender;
            if (box.IsDropDownOpen) return;
            e.Handled = true;
            (VisualTreeHelper.GetParent(box) as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = box });
        }

        public DialogWindow()
        {
            SetResourceReference(BackgroundProperty, "Back");
            SetResourceReference(ForegroundProperty, "Text");
            FontFamily = Theme.DefaultFont;
            FontSize = 13;
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Title = "GTLauncher";
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/GTLauncher;component/icon.ico"));
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            SourceInitialized += (s, e) => UpdateTitleBar();
            Theme.Changed += UpdateTitleBar;
            Closed += (s, e) => Theme.Changed -= UpdateTitleBar;
        }

        /// <summary>부모 창이 화면에 없으면 작업 표시줄에서 찾을 수 있게 따로 띄운다.</summary>
        public bool? ShowDialog(Window owner)
        {
            if (owner != null && owner.IsVisible && owner.WindowState != WindowState.Minimized) Owner = owner;
            else ShowInTaskbar = true;
            return ShowDialog();
        }

        private void UpdateTitleBar()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero) WindowStyles.SetDarkTitleBar(handle, Theme.Brush("Back").Color.R < 128);
        }

        protected static Button CreateButton(string text, bool isPrimary, Action click)
        {
            var button = new Button { Content = text, MinWidth = 88, Margin = new Thickness(8, 0, 0, 0) };
            if (isPrimary) button.SetResourceReference(StyleProperty, "PrimaryButton");
            button.Click += (s, e) => click();
            return button;
        }
    }

    /// <summary>안내와 선택 창. 마지막 단추가 취소이며, Esc나 닫기 단추도 같은 뜻이다.</summary>
    public sealed class MessageDialog : DialogWindow
    {
        private int _answer;

        private MessageDialog(string message, string[] buttons)
        {
            _answer = buttons.Length - 1;
            SizeToContent = SizeToContent.WidthAndHeight;
            MaxWidth = 560;
            AutomationProperties.SetName(this, message);

            var text = new TextBlock { Text = message, MaxWidth = 500, MinWidth = 260, LineHeight = 20 };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                var button = CreateButton(buttons[i], i == 0, () => { _answer = index; Close(); });
                button.IsDefault = i == 0;
                button.IsCancel = i == buttons.Length - 1;
                row.Children.Add(button);
            }
            Content = new StackPanel { Margin = new Thickness(20), Children = { new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = text }, row } };
            Loaded += (s, e) => { Activate(); ((UIElement) row.Children[0]).Focus(); };
        }

        /// <returns>누른 단추의 순서(0부터)</returns>
        public static int Show(Window owner, string message, params string[] buttons)
        {
            var dialog = new MessageDialog(message, buttons);
            dialog.ShowDialog(owner);
            return dialog._answer;
        }
    }

    /// <summary>한 줄 입력 창</summary>
    public sealed class InputDialog : DialogWindow
    {
        private readonly TextBox _box = new TextBox { MinWidth = 280, MaxLength = 60 };

        private InputDialog(string message, string value)
        {
            SizeToContent = SizeToContent.WidthAndHeight;
            _box.Text = value;
            AutomationProperties.SetName(_box, message);
            var ok = CreateButton(Text.Get("Ok"), true, () => DialogResult = true);
            ok.IsDefault = true;
            ok.IsEnabled = value.Trim() != "";
            _box.TextChanged += (s, e) => ok.IsEnabled = _box.Text.Trim() != "";
            var cancel = CreateButton(Text.Get("Cancel"), false, () => DialogResult = false);
            cancel.IsCancel = true;
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Children =
                {
                    new TextBlock { Text = message, Margin = new Thickness(0, 0, 0, 8) }, _box,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { ok, cancel } }
                }
            };
            Loaded += (s, e) => { _box.Focus(); _box.SelectAll(); };
        }

        public static string Ask(Window owner, string message, string value = "")
        {
            var dialog = new InputDialog(message, value) { Owner = owner };
            return dialog.ShowDialog() == true ? dialog._box.Text.Trim() : null;
        }
    }

    /// <summary>취소할 수 있는 진행 상황 창</summary>
    public sealed class ProgressDialog : DialogWindow
    {
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        private bool _isDone;

        private ProgressDialog(string message, Func<IProgress<double>, CancellationToken, Task> work, TaskCompletionSource<bool> completion)
        {
            SizeToContent = SizeToContent.WidthAndHeight;
            var bar = new ProgressBar { Width = 340, Maximum = 1, Margin = new Thickness(0, 12, 0, 16) };
            AutomationProperties.SetName(bar, message);
            var cancel = CreateButton(Text.Get("Cancel"), false, Close);
            cancel.IsCancel = true;
            cancel.HorizontalAlignment = HorizontalAlignment.Right;
            Content = new StackPanel { Margin = new Thickness(20), Children = { new TextBlock { Text = message }, bar, cancel } };

            Closing += (s, e) =>
            {
                if (_isDone) return;
                // 작업이 실제로 멈춘 다음에 닫는다.
                e.Cancel = true;
                cancel.IsEnabled = false;
                _cancel.Cancel();
            };
            Loaded += async (s, e) =>
            {
                try
                {
                    await work(new Progress<double>(v => bar.Value = v), _cancel.Token);
                    completion.TrySetResult(true);
                }
                catch (OperationCanceledException)
                {
                    completion.TrySetResult(false);
                }
                catch (Exception x)
                {
                    completion.TrySetException(x);
                }
                _isDone = true;
                Close();
            };
        }

        /// <returns>끝났으면 true, 사용자가 취소했으면 false. 오류는 예외로 전달한다.</returns>
        public static Task<bool> RunAsync(Window owner, string message, Func<IProgress<double>, CancellationToken, Task> work)
        {
            var completion = new TaskCompletionSource<bool>();
            new ProgressDialog(message, work, completion).ShowDialog(owner);
            return completion.Task;
        }
    }

    public static class Menus
    {
        /// <summary>메뉴 항목 목록을 마우스 위치(또는 지정한 요소 아래)에 연다.</summary>
        public static void Open(UIElement target, IReadOnlyList<MenuEntry> entries, bool below = false)
        {
            var menu = new ContextMenu { PlacementTarget = target, Placement = below ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            menu.FontFamily = Theme.DefaultFont;
            menu.FontSize = 13;
            Fill(menu.Items, entries);
            // 키보드로 열었으면 마우스 위치가 아니라 해당 요소 옆에 연다.
            if (InputManager.Current.MostRecentInputDevice is KeyboardDevice) menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private static void Fill(ItemCollection items, IEnumerable<MenuEntry> entries)
        {
            foreach (var entry in entries)
            {
                if (entry == null)
                {
                    items.Add(new Separator());
                    continue;
                }
                var item = new MenuItem { Header = entry.Text.Replace("_", "__"), InputGestureText = entry.Gesture ?? "", IsEnabled = entry.Run != null || entry.Children != null };
                if (entry.Children != null) Fill(item.Items, entry.Children);
                else item.Click += (s, e) => Application.Current.Dispatcher.BeginInvoke(entry.Run, System.Windows.Threading.DispatcherPriority.Background);
                items.Add(item);
            }
        }
    }
}

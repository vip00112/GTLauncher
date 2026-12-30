using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using GTLauncher.Core.Settings;
using GTLauncher.Windows.Shell;

namespace GTLauncher.UI.Controls
{
    /// <summary>숫자 입력란. 위/아래 화살표와 휠로도 바꿀 수 있다. 잘못된 값은 초점을 잃을 때 되돌린다.</summary>
    public sealed class NumberBox : TextBox
    {
        private double? _value;

        public NumberBox()
        {
            SetResourceReference(StyleProperty, typeof(TextBox));
            HorizontalContentAlignment = HorizontalAlignment.Right;
            TextChanged += (s, e) =>
            {
                if (!TryRead(out double value) || value == _value) return;
                _value = value;
                ValueChanged?.Invoke();
            };
        }

        public double Minimum { get; set; }
        public double Maximum { get; set; } = 100;
        public double Step { get; set; } = 1;

        /// <summary>null이면 빈 칸(여러 항목의 값이 서로 다름)</summary>
        public double? Value
        {
            get => _value;
            set
            {
                if (IsKeyboardFocused && value == _value) return;
                _value = value;
                Text = Format(value);
            }
        }

        /// <summary>사용자가 올바른 값을 입력했을 때</summary>
        public event Action ValueChanged;

        private bool TryRead(out double value) =>
            double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= Minimum && value <= Maximum && (Step % 1 != 0 || value % 1 == 0);

        private static string Format(double? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";

        private void Move(double by)
        {
            // 여러 타일의 값이 서로 다르면 기준이 없으므로 바꾸지 않는다.
            if (_value == null) return;
            double value = Math.Min(Maximum, Math.Max(Minimum, _value.Value + by));
            Text = Format(value);
            SelectAll();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key != Key.Up && e.Key != Key.Down) return;
            Move(e.Key == Key.Up ? Step : -Step);
            e.Handled = true;
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (IsKeyboardFocused)
            {
                Move(e.Delta > 0 ? Step : -Step);
                e.Handled = true;
            }
            base.OnMouseWheel(e);
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            Text = Format(_value);
        }
    }

    /// <summary>아홉 방향 중 하나를 고르는 3×3 단추. 글자 위치와 런처 위치에 쓴다.</summary>
    public sealed class PositionPicker : UniformGrid
    {
        private readonly RadioButton[] _cells;
        private bool _isSetting;

        public PositionPicker()
        {
            Rows = Columns = 3;
            HorizontalAlignment = HorizontalAlignment.Left;
            string group = Guid.NewGuid().ToString();
            var names = new[] { "TopLeft", "TopCenter", "TopRight", "MiddleLeft", "MiddleCenter", "MiddleRight", "BottomLeft", "BottomCenter", "BottomRight" };
            _cells = names.Select(name =>
            {
                var cell = new RadioButton { GroupName = group, ToolTip = UI.Text.Get(name) };
                cell.SetResourceReference(StyleProperty, "PositionCell");
                AutomationProperties.SetName(cell, UI.Text.Get(name));
                cell.Checked += (s, e) => { if (!_isSetting) Changed?.Invoke(); };
                Children.Add(cell);
                return cell;
            }).ToArray();
        }

        public event Action Changed;

        /// <summary>0(왼쪽 위)부터 8(오른쪽 아래). 선택이 없으면 -1</summary>
        public int Index
        {
            get => Array.FindIndex(_cells, c => c.IsChecked == true);
            set
            {
                _isSetting = true;
                for (int i = 0; i < _cells.Length; i++) _cells[i].IsChecked = i == value;
                _isSetting = false;
            }
        }
    }

    /// <summary>단축키 입력란. 누른 조합을 그대로 받아들이고, Backspace나 Delete로 지운다.</summary>
    public sealed class HotkeyBox : TextBox
    {
        private HotkeyGesture? _gesture;

        public HotkeyBox()
        {
            SetResourceReference(StyleProperty, typeof(TextBox));
            IsReadOnly = true;
            IsReadOnlyCaretVisible = false;
            InputMethod.SetIsInputMethodEnabled(this, false);
        }

        public HotkeyService Service { get; set; }

        public HotkeyGesture? Gesture
        {
            get => _gesture;
            set
            {
                _gesture = value;
                Text = value?.ToString() ?? UI.Text.Get("HotkeyNone");
            }
        }

        public event Action GestureChanged;

        /// <summary>쓸 수 없는 조합을 눌렀을 때</summary>
        public event Action Rejected;

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            // 이미 등록된 조합을 눌러도 기능이 실행되지 않고 입력으로 들어오게 한다.
            if (Service != null) Service.IsSuspended = true;
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            if (Service != null) Service.IsSuspended = false;
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var modifiers = Keyboard.Modifiers;
            if (key == Key.Tab && (modifiers & ~ModifierKeys.Shift) == 0) return;
            if (key == Key.Escape && modifiers == ModifierKeys.None) return;
            if (key == Key.F4 && modifiers == ModifierKeys.Alt) return;

            e.Handled = true;
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return;
            if ((key == Key.Back || key == Key.Delete) && modifiers == ModifierKeys.None)
            {
                Gesture = null;
                GestureChanged?.Invoke();
                return;
            }
            Accept(key, modifiers);
        }

        protected override void OnPreviewKeyUp(KeyEventArgs e)
        {
            base.OnPreviewKeyUp(e);
            // PrintScreen은 누를 때가 아니라 뗄 때만 전달된다.
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key != Key.Snapshot) return;
            e.Handled = true;
            Accept(key, Keyboard.Modifiers);
        }

        private void Accept(Key key, ModifierKeys modifiers)
        {
            // WPF와 Windows의 조합 키 값은 같다. (Alt=1, Ctrl=2, Shift=4, Win=8)
            var gesture = new HotkeyGesture((HotkeyModifiers) (int) modifiers, KeyInterop.VirtualKeyFromKey(key));
            if (!gesture.IsAllowed)
            {
                Rejected?.Invoke();
                return;
            }
            Gesture = gesture;
            GestureChanged?.Invoke();
        }
    }
}

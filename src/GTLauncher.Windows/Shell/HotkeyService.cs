using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using GTLauncher.Core.Settings;
using GTLauncher.Windows.Interop;

namespace GTLauncher.Windows.Shell
{
    /// <summary>전역 단축키 등록. 실패한 단축키를 호출한 쪽에 알려 준다.</summary>
    public sealed class HotkeyService : IDisposable
    {
        private readonly MessageWindow _window;
        private readonly Dictionary<AppCommand, HotkeyGesture> _registered = new Dictionary<AppCommand, HotkeyGesture>();
        private Dictionary<AppCommand, HotkeyGesture> _wanted = new Dictionary<AppCommand, HotkeyGesture>();
        private bool _isSuspended;

        public HotkeyService() => _window = new MessageWindow(id => Pressed?.Invoke((AppCommand) id));

        public event Action<AppCommand> Pressed;

        /// <summary>원하는 단축키 전체를 적용한다.</summary>
        /// <returns>다른 프로그램이 이미 쓰고 있어 등록하지 못한 항목</returns>
        public IReadOnlyList<AppCommand> Apply(IEnumerable<KeyValuePair<AppCommand, HotkeyGesture>> hotkeys)
        {
            _wanted = hotkeys.ToDictionary(h => h.Key, h => h.Value);
            return _isSuspended ? new AppCommand[0] : Register();
        }

        /// <summary>단축키 입력란에 새 조합을 누르는 동안 기존 단축키가 먼저 반응하지 않게 한다.</summary>
        public bool IsSuspended
        {
            get => _isSuspended;
            set
            {
                if (_isSuspended == value) return;
                _isSuspended = value;
                if (value) UnregisterAll();
                else Register();
            }
        }

        /// <summary>지금 등록할 수 있는 조합인지 확인한다. 이 프로그램이 쓰고 있는 조합은 사용 가능으로 본다.</summary>
        public bool IsAvailable(HotkeyGesture gesture)
        {
            if (_registered.ContainsValue(gesture)) return true;
            const int probe = 0x1000;
            if (!Native.RegisterHotKey(_window.Handle, probe, (int) gesture.Modifiers, gesture.VirtualKey)) return false;
            Native.UnregisterHotKey(_window.Handle, probe);
            return true;
        }

        private IReadOnlyList<AppCommand> Register()
        {
            foreach (var old in _registered.Where(r => !_wanted.TryGetValue(r.Key, out var g) || g != r.Value).Select(r => r.Key).ToList()) Unregister(old);

            var failed = new List<AppCommand>();
            foreach (var item in _wanted.Where(w => !_registered.ContainsKey(w.Key)))
            {
                if (Native.RegisterHotKey(_window.Handle, (int) item.Key, (int) item.Value.Modifiers | Native.MOD_NOREPEAT, item.Value.VirtualKey)) _registered[item.Key] = item.Value;
                else failed.Add(item.Key);
            }
            return failed;
        }

        private void UnregisterAll()
        {
            foreach (var command in _registered.Keys.ToList()) Unregister(command);
        }

        private void Unregister(AppCommand command)
        {
            Native.UnregisterHotKey(_window.Handle, (int) command);
            _registered.Remove(command);
        }

        public void Dispose()
        {
            UnregisterAll();
            _window.DestroyHandle();
        }

        private sealed class MessageWindow : NativeWindow
        {
            private readonly Action<int> _onHotkey;

            public MessageWindow(Action<int> onHotkey)
            {
                _onHotkey = onHotkey;
                CreateHandle(new CreateParams { Parent = Native.HWND_MESSAGE });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_HOTKEY) _onHotkey(m.WParam.ToInt32());
                base.WndProc(ref m);
            }
        }
    }
}

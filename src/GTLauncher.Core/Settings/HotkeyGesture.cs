using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GTLauncher.Core.Settings
{
    // 값은 RegisterHotKey의 MOD_* 상수와 같다.
    [Flags]
    public enum HotkeyModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

    /// <summary>단축키 조합. "Ctrl+Alt+1"처럼 저장하고 표시한다.</summary>
    public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
    {
        private static readonly Dictionary<string, int> KeysByName = CreateKeys();
        private static readonly Dictionary<int, string> NamesByKey = CreateNames();

        public bool IsKnownKey => NamesByKey.ContainsKey(VirtualKey);

        /// <summary>전역으로 등록해도 되는 조합인지. 글자 하나만으로는 다른 프로그램의 입력을 막으므로 허용하지 않는다.</summary>
        public bool IsAllowed
        {
            get
            {
                if (!IsKnownKey) return false;
                if (VirtualKey == 0x2C || (VirtualKey >= 0x70 && VirtualKey <= 0x87)) return true; // PrintScreen, F1~F24
                return (Modifiers & ~HotkeyModifiers.Shift) != 0;
            }
        }

        public override string ToString()
        {
            var parts = new List<string>();
            if (Modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
            parts.Add(NamesByKey.TryGetValue(VirtualKey, out var name) ? name : "0x" + VirtualKey.ToString("X2", CultureInfo.InvariantCulture));
            return string.Join("+", parts);
        }

        public static bool TryParse(string text, out HotkeyGesture gesture)
        {
            gesture = default;
            if (string.IsNullOrWhiteSpace(text)) return false;

            var modifiers = HotkeyModifiers.None;
            var parts = text.Split('+').Select(p => p.Trim()).ToArray();
            foreach (var part in parts.Take(parts.Length - 1))
            {
                if (!Enum.TryParse(part, true, out HotkeyModifiers m) || !Enum.IsDefined(typeof(HotkeyModifiers), m)) return false;
                modifiers |= m;
            }
            if (!KeysByName.TryGetValue(parts[parts.Length - 1], out int key)) return false;
            gesture = new HotkeyGesture(modifiers, key);
            return true;
        }

        /// <summary>2.x가 저장한 .NET Keys 이름("D1", "F5" 등)을 가상 키 코드로 바꾼다.</summary>
        public static bool TryParseLegacyKey(string name, out int virtualKey)
        {
            virtualKey = 0;
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1])) name = name.Substring(1);
            return KeysByName.TryGetValue(name, out virtualKey);
        }

        private static Dictionary<string, int> CreateKeys()
        {
            var keys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (char c = '0'; c <= '9'; c++) keys[c.ToString()] = c;
            for (char c = 'A'; c <= 'Z'; c++) keys[c.ToString()] = c;
            for (int i = 1; i <= 24; i++) keys["F" + i] = 0x6F + i;
            for (int i = 0; i <= 9; i++) keys["NumPad" + i] = 0x60 + i;
            keys["Tab"] = 0x09; keys["Enter"] = 0x0D; keys["Pause"] = 0x13; keys["Space"] = 0x20;
            keys["PageUp"] = 0x21; keys["PageDown"] = 0x22; keys["End"] = 0x23; keys["Home"] = 0x24;
            keys["Left"] = 0x25; keys["Up"] = 0x26; keys["Right"] = 0x27; keys["Down"] = 0x28;
            keys["PrintScreen"] = 0x2C; keys["Insert"] = 0x2D; keys["Delete"] = 0x2E;
            keys["Multiply"] = 0x6A; keys["Add"] = 0x6B; keys["Subtract"] = 0x6D; keys["Decimal"] = 0x6E; keys["Divide"] = 0x6F;
            keys[";"] = 0xBA; keys["="] = 0xBB; keys[","] = 0xBC; keys["-"] = 0xBD; keys["."] = 0xBE; keys["/"] = 0xBF;
            keys["`"] = 0xC0; keys["["] = 0xDB; keys["\\"] = 0xDC; keys["]"] = 0xDD; keys["'"] = 0xDE;
            return keys;
        }

        private static Dictionary<int, string> CreateNames() => CreateKeys().ToDictionary(p => p.Value, p => p.Key);
    }
}

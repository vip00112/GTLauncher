using System;
using System.Runtime.InteropServices;
using GTLauncher.Windows.Interop;

namespace GTLauncher.Windows.Shell
{
    public static class WindowStyles
    {
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);

        public static void SetDarkTitleBar(IntPtr window, bool dark)
        {
            const int useImmersiveDarkMode = 20;
            int value = dark ? 1 : 0;
            DwmSetWindowAttribute(window, useImmersiveDarkMode, ref value, sizeof(int));
        }

        /// <summary>제목줄이 없는 창에 둥근 모서리와 테두리, 그림자를 준다.</summary>
        /// <returns>Windows 11 이후라 적용됐으면 true</returns>
        public static bool SetRoundFrame(IntPtr window, byte red, byte green, byte blue)
        {
            const int cornerPreference = 33, borderColor = 34, round = 2;
            int corner = round, color = red | green << 8 | blue << 16;
            return DwmSetWindowAttribute(window, cornerPreference, ref corner, sizeof(int)) == 0 && DwmSetWindowAttribute(window, borderColor, ref color, sizeof(int)) == 0;
        }

        /// <summary>Alt+Tab 목록에 나오지 않게 한다. noActivate이면 눌러도 지금 쓰는 창의 초점을 빼앗지 않는다.</summary>
        public static void HideFromTaskSwitcher(IntPtr window, bool noActivate = false)
        {
            const int exStyle = -20;
            SetWindowLong(window, exStyle, GetWindowLong(window, exStyle) | Native.WS_EX_TOOLWINDOW | (noActivate ? Native.WS_EX_NOACTIVATE : 0));
        }

        /// <summary>캡처와 녹화에 찍히지 않게 한다. Windows 10 2004부터 동작하고, 그 전에는 아무 일도 하지 않는다.</summary>
        public static void ExcludeFromCapture(IntPtr window) => Native.SetWindowDisplayAffinity(window, Native.WDA_EXCLUDEFROMCAPTURE);
    }

    public static class KeyInput
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, int flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);

        /// <summary>키를 한 번 누른 것처럼 지금 초점이 있는 곳으로 보낸다.</summary>
        public static void Send(int virtualKey)
        {
            byte scan = (byte) MapVirtualKey((uint) virtualKey, 0);
            keybd_event((byte) virtualKey, scan, 0, UIntPtr.Zero);
            keybd_event((byte) virtualKey, scan, 2, UIntPtr.Zero);
        }
    }
}

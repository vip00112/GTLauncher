using System;
using System.Windows;
using System.Windows.Media;
using GTLauncher.Core.Settings;

namespace GTLauncher.UI
{
    /// <summary>색상표. 화면은 이름(Back, Text 등)으로만 색을 쓰므로 테마를 바꾸면 바로 반영된다.</summary>
    public static class Theme
    {
        // Windows 10 이후의 모든 PC에 들어 있어 어디서나 같은 모양으로 보인다. 영문은 앞의 글꼴, 한글은 뒤의 글꼴로 그려진다.
        private const string DefaultFontNames = "Segoe UI, Malgun Gothic";
        public static readonly FontFamily DefaultFont = CreateFont(null);

        public static event Action Changed;

        public static void Apply(AppTheme theme)
        {
            bool dark = theme == AppTheme.Dark;
            if (SystemParameters.HighContrast)
            {
                Set("Back", SystemColors.WindowColor);
                Set("Panel", SystemColors.WindowColor);
                Set("Raised", SystemColors.ControlColor);
                Set("Line", SystemColors.WindowTextColor);
                Set("Edge", SystemColors.WindowTextColor);
                Set("Text", SystemColors.WindowTextColor);
                Set("Dim", SystemColors.WindowTextColor);
                Set("Hover", WithAlpha(SystemColors.HighlightColor, 90));
                Set("Accent", SystemColors.HighlightColor);
                Set("AccentText", SystemColors.HighlightTextColor);
                Set("Focus", SystemColors.HighlightColor);
                Set("Error", SystemColors.WindowTextColor);
            }
            else
            {
                Set("Back", dark ? 0xFF121212 : 0xFFFAFAFA);
                Set("Panel", dark ? 0xFF1C1C1C : 0xFFFFFFFF);
                Set("Raised", dark ? 0xFF2D2D2D : 0xFFECECEC);
                Set("Line", dark ? 0xFF3A3A3A : 0xFFD6D6D6);
                Set("Edge", dark ? 0xFF7A7A7A : 0xFF858585);
                Set("Text", dark ? 0xFFFAFAFA : 0xFF121212);
                Set("Dim", dark ? 0xFFB4B4B4 : 0xFF5C5C5C);
                Set("Hover", dark ? 0x32FAFAFAu : 0x24121212u);
                Set("Accent", dark ? 0xFF1F6FD0 : 0xFF0B63C5);
                Set("AccentText", 0xFFFFFFFF);
                Set("Focus", dark ? 0xFF6CB2FF : 0xFF0B63C5);
                Set("Error", dark ? 0xFFFF8A80 : 0xFFB3261E);
            }
            Changed?.Invoke();
        }

        public static SolidColorBrush Brush(string name) => (SolidColorBrush) Application.Current.Resources[name];

        /// <summary>타일 글꼴. 그 글꼴이 없는 PC에서는 기본 글꼴로 표시한다.</summary>
        public static FontFamily CreateFont(string family) =>
            new FontFamily(string.IsNullOrWhiteSpace(family) ? DefaultFontNames : family.Replace(",", ",,") + ", " + DefaultFontNames);

        private static void Set(string name, uint argb) => Set(name, Color.FromArgb((byte) (argb >> 24), (byte) (argb >> 16), (byte) (argb >> 8), (byte) argb));

        private static void Set(string name, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Application.Current.Resources[name] = brush;
        }

        private static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
    }
}

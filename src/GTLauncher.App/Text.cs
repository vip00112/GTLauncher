using System;
using System.Globalization;
using System.Resources;
using System.Windows.Markup;

namespace GTLauncher.UI
{
    /// <summary>화면 문구. Strings.resx(영어)와 Strings.ko.resx(한국어)에서 읽는다.</summary>
    public static class Text
    {
        public static readonly ResourceManager Resources = new ResourceManager("GTLauncher.UI.Strings", typeof(Text).Assembly);
        private static CultureInfo _culture = CultureInfo.InstalledUICulture;

        public static void SetLanguage(string language)
        {
            string name = language ?? (CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "ko" ? "ko" : "en");
            _culture = CultureInfo.GetCultureInfo(name);
        }

        public static string Get(string key) => Resources.GetString(key, _culture) ?? key;

        public static string Get(string key, params object[] args) => string.Format(_culture, Get(key), args);
    }

    /// <summary>XAML에서 문구를 쓰기 위한 확장: {ui:Tr Key}</summary>
    public sealed class TrExtension : MarkupExtension
    {
        public TrExtension(string key) => Key = key;

        public string Key { get; set; }

        public override object ProvideValue(IServiceProvider serviceProvider) => Text.Get(Key);
    }
}

using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using GTLauncher.Core.Layout;
using GTLauncher.Windows.Shell;

namespace GTLauncher.UI.Dialogs
{
    public sealed class AboutWindow : DialogWindow
    {
        private const string ProjectUrl = "https://github.com/vip00112/GTLauncher";
        private const string PayPalUrl = "https://paypal.com/paypalme/DonateToGT";
        private const string BitcoinAddress = "33DW2z6crajNSX6zRCpScijHdEoaeh5Wap";

        public AboutWindow()
        {
            Title = Text.Get("MenuAbout");
            SizeToContent = SizeToContent.WidthAndHeight;
            var version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

            var address = new TextBox { Text = BitcoinAddress, IsReadOnly = true, Width = 300 };
            var copy = CreateButton(Text.Get("Copy"), false, null);
            copy.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetDataObject(BitcoinAddress, true);
                    copy.Content = Text.Get("Copied");
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    // 다른 프로그램이 클립보드를 쓰는 중이면 직접 복사할 수 있게 선택해 둔다.
                    address.Focus();
                    address.SelectAll();
                }
            };
            var close = CreateButton(Text.Get("Close"), true, Close);
            close.IsCancel = close.IsDefault = true;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.Margin = new Thickness(0, 20, 0, 0);

            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Children =
                {
                    new TextBlock { Text = "GTLauncher " + version, FontSize = 20, FontWeight = FontWeights.Bold },
                    CreateLink(ProjectUrl, ProjectUrl),
                    CreateHeading("Donate"),
                    CreateLink("PayPal", PayPalUrl),
                    new TextBlock { Text = "Bitcoin", Margin = new Thickness(0, 10, 0, 4) },
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { address, copy } },
                    CreateHeading("Licenses"),
                    new TextBlock { Text = Text.Get("LicenseNote"), MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left },
                    close
                }
            };
        }

        private static TextBlock CreateHeading(string key)
        {
            var block = new TextBlock { Text = Text.Get(key) };
            block.SetResourceReference(StyleProperty, "Heading");
            return block;
        }

        private static TextBlock CreateLink(string text, string url)
        {
            var link = new Hyperlink(new Run(text));
            link.SetResourceReference(TextElement.ForegroundProperty, "Focus");
            link.Click += async (s, e) => await StaTask.Run(() => ShellService.Launch(new OpenTarget(url)));
            return new TextBlock(link) { Margin = new Thickness(0, 4, 0, 0) };
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using GTLauncher.UI.Dialogs;

namespace GTLauncher.UI
{
    /// <summary>알림 영역 아이콘과 메뉴</summary>
    internal sealed class TrayIcon : IDisposable
    {
        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu = new ContextMenuStrip { ShowImageMargin = false };

        public TrayIcon(Func<IReadOnlyList<MenuEntry>> buildMenu, Action toggle)
        {
            using (var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/GTLauncher;component/icon.ico")).Stream)
            {
                _icon = new NotifyIcon { Icon = new Icon(stream, SystemInformation.SmallIconSize), Text = "GTLauncher", Visible = true, ContextMenuStrip = _menu };
            }
            _icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) toggle(); };
            _menu.Opening += (s, e) =>
            {
                // 표시 상태, 언어, 단축키가 바뀔 수 있으므로 열 때마다 새로 만든다.
                while (_menu.Items.Count > 0) _menu.Items[0].Dispose();
                Fill(_menu.Items, buildMenu());
                e.Cancel = false;
            };
        }

        private static void Fill(ToolStripItemCollection items, IEnumerable<MenuEntry> entries)
        {
            foreach (var entry in entries)
            {
                if (entry == null)
                {
                    items.Add(new ToolStripSeparator());
                    continue;
                }
                var item = new ToolStripMenuItem(entry.Text.Replace("&", "&&")) { ShortcutKeyDisplayString = entry.Gesture, Enabled = entry.Run != null || entry.Children != null };
                if (entry.Children != null)
                {
                    ((ToolStripDropDownMenu) item.DropDown).ShowImageMargin = false;
                    Fill(item.DropDownItems, entry.Children);
                }
                // 메뉴가 닫힌 뒤에 실행해야 메뉴가 화면 캡처에 찍히지 않는다.
                else item.Click += (s, e) => System.Windows.Application.Current.Dispatcher.BeginInvoke(entry.Run);
                items.Add(item);
            }
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
        }
    }
}

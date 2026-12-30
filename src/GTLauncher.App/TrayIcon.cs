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
        private readonly ContextMenuStrip _menu = new ContextMenuStrip { ShowImageMargin = false, Renderer = new ThemedRenderer() };

        public TrayIcon(Func<IReadOnlyList<MenuEntry>> buildMenu, Action show)
        {
            using (var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/GTLauncher;component/icon.ico")).Stream)
            {
                _icon = new NotifyIcon { Icon = new Icon(stream, SystemInformation.SmallIconSize), Text = "GTLauncher", Visible = true, ContextMenuStrip = _menu };
            }
            _icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) show(); };
            _menu.Opening += (s, e) =>
            {
                // 표시 상태, 언어, 단축키가 바뀔 수 있으므로 열 때마다 새로 만든다.
                while (_menu.Items.Count > 0) _menu.Items[0].Dispose();
                _menu.BackColor = ThemedRenderer.Get("Panel");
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
                    var children = (ToolStripDropDownMenu) item.DropDown;
                    children.ShowImageMargin = false;
                    children.Renderer = new ThemedRenderer();
                    children.BackColor = ThemedRenderer.Get("Panel");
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

        /// <summary>알림 영역 메뉴도 런처의 테마 색으로 그린다.</summary>
        private sealed class ThemedRenderer : ToolStripProfessionalRenderer
        {
            public ThemedRenderer() : base(new Colors()) => RoundedEdges = false;

            public static Color Get(string name)
            {
                var c = Theme.Brush(name).Color;
                return Color.FromArgb(c.R, c.G, c.B);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (e.Item.Enabled) e.TextColor = Get(e.Item.Selected ? "AccentText" : "Text");
                else e.TextColor = SystemInformation.HighContrast ? SystemColors.GrayText : Get("Edge");
                // 기본 구현은 사용할 수 없는 항목을 시스템 색으로 그려 어두운 배경에서 잘 보이지 않는다.
                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.TextColor, e.TextFormat);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = Get(e.Item.Selected ? "AccentText" : "Text");
                base.OnRenderArrow(e);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                using (var brush = new SolidBrush(Get(e.Item.Selected && e.Item.Enabled ? "Accent" : "Panel")))
                {
                    e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
                }
            }

            private sealed class Colors : ProfessionalColorTable
            {
                public override Color MenuBorder => Get("Line");
                public override Color ToolStripDropDownBackground => Get("Panel");
                public override Color SeparatorDark => Get("Line");
                public override Color SeparatorLight => Get("Panel");
            }
        }
    }
}

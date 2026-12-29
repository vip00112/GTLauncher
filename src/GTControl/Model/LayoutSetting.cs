using GTUtil;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GTControl
{
    public class LayoutSetting
    {
        private const string SaveFileName = "Setting.Layout.json";

        private static List<Page> _pages;
        private static List<PageItem> _pageItems;

        #region Properties
        /// <summary>
        /// 모든 Control의 테마
        /// </summary>
        public static Theme Theme { get; set; }

        /// <summary>
        /// 런처 위치
        /// </summary>
        public static DockMode DockMode { get; set; }

        /// <summary>
        /// 런처 넓이
        /// </summary>
        public static SizeMode SizeModeWidth { get; set; }

        /// <summary>
        /// 런처 높이
        /// </summary>
        public static SizeMode SizeModeHeight { get; set; }

        /// <summary>
        /// 동적 생성한 페이지
        /// </summary>
        public static List<Page> Pages
        {
            get { return _pages; }
            set
            {
                if (_pages != null)
                {
                    foreach (var page in _pages)
                    {
                        var items = page.PageItems;
                        items.ForEach(o => o.Dispose());
                        page.Dispose();
                    }
                }
                _pages = value;
            }
        }

        /// <summary>
        /// 동적 생성한 아이템
        /// </summary>
        public static List<PageItem> PageItems
        {
            get { return _pageItems; }
            set
            {
                if (_pageItems != null)
                {
                    _pageItems.ForEach(o => o.Dispose());
                }
                _pageItems = value;
            }
        }

        public static bool IsEditMode { get; set; }

        /// <summary>
        /// 레이아웃 파일이 있지만 읽지 못한 상태. 이때는 사용자가 레이아웃을 직접 저장하기 전까지 파일을 덮어쓰지 않는다.
        /// </summary>
        public static bool IsLoadFailed { get; private set; }

        // 해석하지 못한 페이지/아이템의 원본. 저장할 때 그대로 되돌려 쓴다.
        private static readonly List<Dictionary<string, object>> _unreadablePages = new List<Dictionary<string, object>>();
        private static readonly List<Dictionary<string, object>> _unreadableItems = new List<Dictionary<string, object>>();

        /// <summary>
        /// 해석하지 못해 화면에 표시하지 못한 페이지/아이템 수
        /// </summary>
        public static int UnreadableCount { get { return _unreadablePages.Count + _unreadableItems.Count; } }
        #endregion

        #region Public Method
        public static Color GetBackColorCommon(Theme theme)
        {
            switch (theme)
            {
                case Theme.Dark:
                    return Color.FromArgb(0x12, 0x12, 0x12);
                case Theme.Light:
                    return Color.FromArgb(0xfa, 0xfa, 0xfa);
                default:
                    return GetBackColorCommon(Theme.Dark);
            }
        }

        public static Color GetBackColorHover(Theme theme)
        {
            switch (theme)
            {
                case Theme.Dark:
                    return Color.FromArgb(0xfa, 0xfa, 0xfa);
                case Theme.Light:
                    return Color.FromArgb(0x12, 0x12, 0x12);
                default:
                    return GetBackColorHover(Theme.Dark);
            }
        }

        public static Color GetForeColorCommon(Theme theme)
        {
            switch (theme)
            {
                case Theme.Dark:
                    return Color.FromArgb(0xfa, 0xfa, 0xfa);
                case Theme.Light:
                    return Color.FromArgb(0x12, 0x12, 0x12);
                default:
                    return GetForeColorCommon(Theme.Dark);
            }
        }

        public static Color GetForeColorHover(Theme theme)
        {
            switch (theme)
            {
                case Theme.Dark:
                    return Color.FromArgb(0x12, 0x12, 0x12);
                case Theme.Light:
                    return Color.FromArgb(0xfa, 0xfa, 0xfa);
                default:
                    return GetForeColorHover(Theme.Dark);
            }
        }

        public static int GetWidth(SizeMode sizeMode)
        {
            switch (sizeMode)
            {
                case SizeMode.Small:
                    return 400;
                case SizeMode.Medium:
                    return 800;
                case SizeMode.Large:
                    return 1200;
                case SizeMode.XLarge:
                    return 1600;
                default:
                    return GetWidth(SizeMode.Medium);
            }
        }

        public static int GetHeight(SizeMode sizeMode)
        {
            switch (sizeMode)
            {
                case SizeMode.Small:
                    return 200;
                case SizeMode.Medium:
                    return 400;
                case SizeMode.Large:
                    return 600;
                case SizeMode.XLarge:
                    return 800;
                default:
                    return GetHeight(SizeMode.Medium);
            }
        }

        /// <param name="isLayoutEdited">사용자가 레이아웃 편집기에서 저장한 경우 true</param>
        /// <returns>저장에 실패하면 false</returns>
        public static bool Save(bool isLayoutEdited)
        {
            // 읽지 못한 파일을 빈 레이아웃으로 덮어쓰면 사용자의 바로가기가 모두 사라진다.
            if (IsLoadFailed && !isLayoutEdited) return true;

            try
            {
                var properties = new Dictionary<string, object>();
                properties.Add("Theme", Theme.ToString());
                properties.Add("DockMode", DockMode.ToString());
                properties.Add("SizeModeWidth", SizeModeWidth.ToString());
                properties.Add("SizeModeHeight", SizeModeHeight.ToString());

                var pageProperties = new List<Dictionary<string, object>>();
                foreach (var page in Pages)
                {
                    var props = new Dictionary<string, object>();
                    props.Add("PageName", page.PageName);
                    props.Add("Title", page.Title);
                    props.Add("VisibleTitle", page.VisibleTitle);
                    props.Add("VisibleBackButton", page.VisibleBackButton);
                    props.Add("CloseMode", page.CloseMode.ToString());
                    pageProperties.Add(props);
                }
                pageProperties.AddRange(_unreadablePages);
                properties.Add("PageProperties", pageProperties);

                var pageItemProperties = new List<Dictionary<string, object>>();
                foreach (var pageItem in PageItems)
                {
                    var props = new Dictionary<string, object>();
                    props.Add("PageName", pageItem.PageName);
                    props.Add("BackgroundImage", ImageUtil.ToBase64(pageItem.BackgroundImage) ?? pageItem.UnreadableImage);
                    props.Add("TextContent", pageItem.TextContent);
                    props.Add("TextAlign", pageItem.TextAlign.ToString());

                    props.Add("TextFont_Name", pageItem.TextFont.Name);
                    props.Add("TextFont_Size", pageItem.TextFont.Size);
                    props.Add("TextFont_Bold", pageItem.TextFont.Bold);
                    props.Add("TextFont_Italic", pageItem.TextFont.Italic);
                    props.Add("TextFont_Strikeout", pageItem.TextFont.Strikeout);
                    props.Add("TextFont_Underline", pageItem.TextFont.Underline);

                    props.Add("ClickMode", pageItem.ClickMode.ToString());
                    props.Add("StartWithAdministrator", pageItem.StartWithAdministrator);
                    props.Add("FilePath", pageItem.FilePath);
                    props.Add("Arguments", pageItem.Arguments);
                    props.Add("LinkPageName", pageItem.LinkPageName);
                    props.Add("X", pageItem.X);
                    props.Add("Y", pageItem.Y);
                    props.Add("Width", pageItem.Width);
                    props.Add("Height", pageItem.Height);
                    pageItemProperties.Add(props);
                }
                pageItemProperties.AddRange(_unreadableItems);
                properties.Add("PageItemProperties", pageItemProperties);

                string path = Path.Combine(Application.StartupPath, SaveFileName);
                if (!JsonUtil.SaveToFile(path, properties)) return false;

                IsLoadFailed = false;
                return true;
            }
            catch (Exception e)
            {
                Logger.Error(e);
                return false;
            }
            finally
            {
                SetDefault();
                InvalidateAllForms();
            }
        }

        public static void Load()
        {
            try
            {
                string path = Path.Combine(Application.StartupPath, SaveFileName);
                bool failed;
                var properties = JsonUtil.LoadFromFile(path, out failed);
                IsLoadFailed = failed;
                if (properties == null)
                {
                    DockMode = DockMode.BottomCenter;
                    return;
                }

                Theme = JsonUtil.GetValue<Theme>(properties, "Theme");
                DockMode = JsonUtil.GetValue<DockMode>(properties, "DockMode");
                SizeModeWidth = JsonUtil.GetValue<SizeMode>(properties, "SizeModeWidth");
                SizeModeHeight = JsonUtil.GetValue<SizeMode>(properties, "SizeModeHeight");

                LoadPages(properties);
                LoadPageItems(properties);
            }
            catch (Exception e)
            {
                Logger.Error(e);
                IsLoadFailed = true;
            }
            finally
            {
                SetDefault();
                InvalidateAllForms();
            }
        }

        public static void InvalidateAllForms()
        {
            foreach (Form form in Application.OpenForms)
            {
                Invalidate(form);
            }
        }

        public static void Invalidate(Control control)
        {
            Invalidate(control, false);
        }

        /// <summary>
        /// 컨트롤 트리에 테마를 재귀 적용한다.
        /// </summary>
        /// <param name="scaleControls">
        /// true일 때만 컨트롤 좌표/크기에 모니터 배율을 1회 적용한다.
        /// 테마 갱신 경로에서 반복 적용되면 컨트롤이 호출마다 계속 확대되므로,
        /// 레이아웃을 새로 구성하는 BuildLayout 경로에서만 true로 호출해야 한다.
        /// </param>
        public static void Invalidate(Control control, bool scaleControls)
        {
            if (control is Form)
            {
                var form = control as Form;
                bool isDarkMode = Theme == Theme.Dark;
                WinAPI.SetTitleBarTheme(form.Handle, isDarkMode);

                if (form.FormBorderStyle == FormBorderStyle.None)
                {
                    WinAPI.SetFormShadow(form.Handle);
                }
            }

            if (control is Button)
            {
                var btn = control as Button;
                btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(50, GetBackColorHover(Theme));
            }

            if (ToolStripManager.Renderer is ThemeToolStripRenderer == false)
            {
                ToolStripManager.Renderer = new ThemeToolStripRenderer();
            }

            if (scaleControls && control is Form == false && !IsEditMode)
            {
                var scale = WinAPI.GetMonitorScale();
                control.Left = (int)(control.Left * scale);
                control.Top = (int)(control.Top * scale);
                control.Width = (int)(control.Width * scale);
                control.Height = (int)(control.Height * scale);
            }

            var backColor = (control is Label) ? Color.Transparent : GetBackColorCommon(Theme);
            control.BackColor = backColor;
            control.ForeColor = GetForeColorCommon(Theme);
            control.Invalidate();

            foreach (Control child in control.Controls)
            {
                Invalidate(child, scaleControls);
            }
        }
        #endregion

        #region Private Method
        private static void LoadPages(Dictionary<string, object> properties)
        {
            _unreadablePages.Clear();
            if (!properties.ContainsKey("PageProperties")) return;

            var pageProperties = JsonUtil.FromJArray(properties["PageProperties"]);
            if (pageProperties == null || pageProperties.Count == 0) return;

            Pages = new List<Page>();
            foreach (var props in pageProperties)
            {
                try
                {
                    string pageName = JsonUtil.GetValue<string>(props, "PageName");
                    var page = new Page(pageName);
                    page.Title = JsonUtil.GetValue<string>(props, "Title");
                    page.VisibleTitle = JsonUtil.GetValue<bool>(props, "VisibleTitle");
                    page.VisibleBackButton = JsonUtil.GetValue<bool>(props, "VisibleBackButton");
                    page.CloseMode = JsonUtil.GetValue<PageCloseMode>(props, "CloseMode");

                    Pages.Add(page);
                }
                catch (Exception e)
                {
                    // 한 페이지의 오류가 나머지 페이지까지 버리지 않게 한다.
                    Logger.Error(e);
                    _unreadablePages.Add(props);
                }
            }
        }

        private static void LoadPageItems(Dictionary<string, object> properties)
        {
            _unreadableItems.Clear();
            if (!properties.ContainsKey("PageItemProperties")) return;

            var pageItemProperties = JsonUtil.FromJArray(properties["PageItemProperties"]);
            if (pageItemProperties == null || pageItemProperties.Count == 0) return;

            PageItems = new List<PageItem>();
            foreach (var props in pageItemProperties)
            {
                try
                {
                    PageItems.Add(CreatePageItem(props));
                }
                catch (Exception e)
                {
                    // 한 아이템의 오류가 뒤의 아이템까지 버리지 않게 한다.
                    Logger.Error(e);
                    _unreadableItems.Add(props);
                }
            }
        }

        private static PageItem CreatePageItem(Dictionary<string, object> props)
        {
            var item = new PageItem();
            item.PageName = JsonUtil.GetValue<string>(props, "PageName");
            LoadBackgroundImage(item, JsonUtil.GetValue<string>(props, "BackgroundImage"));
            item.TextContent = JsonUtil.GetValue<string>(props, "TextContent");
            item.TextAlign = JsonUtil.GetValue<ContentAlignment>(props, "TextAlign");

            string fontName = JsonUtil.GetValue<string>(props, "TextFont_Name");
            float size = (float) JsonUtil.GetValue<double>(props, "TextFont_Size");
            bool bold = JsonUtil.GetValue<bool>(props, "TextFont_Bold");
            bool italic = JsonUtil.GetValue<bool>(props, "TextFont_Italic");
            bool strikeout = JsonUtil.GetValue<bool>(props, "TextFont_Strikeout");
            bool underline = JsonUtil.GetValue<bool>(props, "TextFont_Underline");

            FontStyle style = FontStyle.Regular;
            if (bold) style = FontStyle.Bold;
            if (italic) style |= FontStyle.Italic;
            if (strikeout) style |= FontStyle.Strikeout;
            if (underline) style |= FontStyle.Underline;
            item.TextFont = CreateFont(fontName, size, style);

            item.ClickMode = JsonUtil.GetValue<ClickMode>(props, "ClickMode");
            item.StartWithAdministrator = JsonUtil.GetValue<bool>(props, "StartWithAdministrator");
            item.FilePath = JsonUtil.GetValue<string>(props, "FilePath");
            item.Arguments = JsonUtil.GetValue<string>(props, "Arguments");
            item.LinkPageName = JsonUtil.GetValue<string>(props, "LinkPageName");
            item.X = (int) JsonUtil.GetValue<long>(props, "X");
            item.Y = (int) JsonUtil.GetValue<long>(props, "Y");
            item.Width = (int) JsonUtil.GetValue<long>(props, "Width");
            item.Height = (int) JsonUtil.GetValue<long>(props, "Height");
            return item;
        }

        private static void LoadBackgroundImage(PageItem item, string base64)
        {
            try
            {
                item.BackgroundImage = ImageUtil.FromBase64(base64);
            }
            catch (Exception e)
            {
                // 이미지만 손상된 경우 바로가기는 살리고 원본 문자열을 보존한다.
                Logger.Error(e);
                item.UnreadableImage = base64;
            }
        }

        private static Font CreateFont(string fontName, float size, FontStyle style)
        {
            var defaultFont = System.Windows.Forms.Control.DefaultFont;
            if (size <= 0) size = defaultFont.Size;
            try
            {
                return new Font(string.IsNullOrWhiteSpace(fontName) ? defaultFont.Name : fontName, size, style);
            }
            catch (ArgumentException e)
            {
                // 해당 글꼴이 요청한 스타일을 지원하지 않는 경우
                Logger.Error(e);
                return new Font(defaultFont.FontFamily, size, style);
            }
        }

        private static void SetDefault()
        {
            if (Pages == null)
            {
                Pages = new List<Page>();
                Pages.Add(new Page("Main"));
            }
            if (PageItems == null)
            {
                PageItems = new List<PageItem>();
            }
        }
        #endregion
    }
}

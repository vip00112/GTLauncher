using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GTLauncher.Core.Layout;

namespace GTLauncher.UI.Launcher
{
    /// <summary>
    /// 타일 하나를 그린다. 모든 크기를 레이아웃 단위로 계산한 뒤 전체를 한 번에 확대하므로, 배율이 달라도 줄바꿈과 비율이 같다.
    /// </summary>
    public static class TileRenderer
    {
        private const double Padding = 2, IconPadding = 4;

        // Windows 언어에 따라 줄바꿈이나 한자 모양이 달라지지 않게 고정한다.
        private static readonly CultureInfo TextCulture = CultureInfo.GetCultureInfo("ko-KR");
        private static readonly Dictionary<string, FontFamily> FontCache = new Dictionary<string, FontFamily>();

        /// <param name="size">타일 크기(DIP)</param>
        /// <param name="scale">레이아웃 1단위의 DIP 수</param>
        public static void Draw(DrawingContext dc, Tile tile, BitmapSource image, Size size, double scale, Brush textBrush)
        {
            if (size.Width <= 0 || size.Height <= 0) return;

            double width = size.Width / scale, height = size.Height / scale;
            dc.PushClip(new RectangleGeometry(new Rect(size)));
            dc.PushTransform(new ScaleTransform(scale, scale));

            var textArea = new Rect(0, 0, width, height);
            bool hasText = !string.IsNullOrWhiteSpace(tile.Label);
            if (image != null)
            {
                var imageArea = PlaceImage(tile, hasText, ref textArea);
                if (tile.Image.Placement != ImagePlacement.Fill) imageArea = Fit(imageArea, image);
                if (imageArea.Width > 0 && imageArea.Height > 0) dc.DrawImage(image, imageArea);
            }
            if (hasText) DrawText(dc, tile, textArea, textBrush);

            dc.Pop();
            dc.Pop();
        }

        private static Rect PlaceImage(Tile tile, bool hasText, ref Rect textArea)
        {
            double width = textArea.Width, height = textArea.Height;
            var placement = tile.Image.Placement;
            if (placement == ImagePlacement.Fill) return textArea;
            if (placement == ImagePlacement.Fit || !hasText) return Inset(textArea, IconPadding);

            if (placement == ImagePlacement.IconTop)
            {
                // 글자가 길어도 아이콘이 절반은 차지하게 한다.
                double textHeight = Math.Min(height / 2, CreateText(tile, width, height, Brushes.Black).Height + Padding);
                textArea = new Rect(0, height - textHeight, width, textHeight);
                return Inset(new Rect(0, 0, width, height - textHeight), IconPadding);
            }
            double side = Math.Min(height, width * 0.45);
            textArea = new Rect(side, 0, width - side, height);
            return Inset(new Rect(0, 0, side, height), IconPadding);
        }

        private static void DrawText(DrawingContext dc, Tile tile, Rect area, Brush brush)
        {
            var custom = ParseColor(tile.Text.Color);
            var text = CreateText(tile, area.Width, area.Height, custom ?? brush);
            int row = (int) tile.Text.Position / 3;
            double y = row == 0 ? area.Y + Padding : row == 1 ? area.Y + (area.Height - text.Height) / 2 : area.Bottom - text.Height - Padding;
            dc.DrawText(text, new Point(area.X + Padding, Math.Max(area.Y, y)));
        }

        private static FormattedText CreateText(Tile tile, double width, double height, Brush brush)
        {
            var style = tile.Text;
            var typeface = new Typeface(GetFont(style.FontFamily), style.Italic ? FontStyles.Italic : FontStyles.Normal, style.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            // 마지막 값(pixelsPerDip)을 고정해야 모니터가 바뀌어도 같은 위치에서 줄이 바뀐다.
            var text = new FormattedText(tile.Label, TextCulture, FlowDirection.LeftToRight, typeface, style.Size, brush, null, TextFormattingMode.Ideal, 1.0)
            {
                LineHeight = style.Size * 1.25,
                MaxTextWidth = Math.Max(1, width - Padding * 2),
                Trimming = TextTrimming.CharacterEllipsis
            };
            text.MaxTextHeight = Math.Max(text.LineHeight + 0.01, height);
            int column = (int) style.Position % 3;
            text.TextAlignment = column == 0 ? TextAlignment.Left : column == 1 ? TextAlignment.Center : TextAlignment.Right;

            var decorations = new TextDecorationCollection();
            if (style.Underline) decorations.Add(TextDecorations.Underline);
            if (style.Strikethrough) decorations.Add(TextDecorations.Strikethrough);
            if (decorations.Count > 0) text.SetTextDecorations(decorations);
            return text;
        }

        public static Brush ParseColor(string color)
        {
            if (string.IsNullOrEmpty(color)) return null;
            try { return new SolidColorBrush((Color) ColorConverter.ConvertFromString(color)); }
            catch (FormatException) { return null; }
        }

        private static FontFamily GetFont(string name)
        {
            if (string.IsNullOrEmpty(name)) return Theme.DefaultFont;
            if (!FontCache.TryGetValue(name, out var font)) FontCache[name] = font = Theme.CreateFont(name);
            return font;
        }

        private static Rect Inset(Rect r, double by) => new Rect(r.X + by, r.Y + by, Math.Max(0, r.Width - by * 2), Math.Max(0, r.Height - by * 2));

        private static Rect Fit(Rect area, BitmapSource image)
        {
            double ratio = Math.Min(area.Width / image.PixelWidth, area.Height / image.PixelHeight);
            double w = image.PixelWidth * ratio, h = image.PixelHeight * ratio;
            return new Rect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }
    }
}

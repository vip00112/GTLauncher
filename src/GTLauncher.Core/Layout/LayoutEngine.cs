using System;

namespace GTLauncher.Core.Layout
{
    public enum DockPosition { TopLeft, TopCenter, TopRight, MiddleLeft, MiddleCenter, MiddleRight, BottomLeft, BottomCenter, BottomRight }

    /// <param name="WorkArea">작업 표시줄을 제외한 영역(실제 픽셀)</param>
    /// <param name="Dpi">모니터 DPI. 100%는 96이다.</param>
    public readonly record struct MonitorInfo(PixelRect WorkArea, int Dpi);

    /// <summary>
    /// 화면 배치 계산. 칸 하나의 픽셀 수(Cell)라는 정수 하나가 모든 크기를 결정한다.
    /// 따라서 어떤 모니터에서도 배치와 비율이 같고, 격자에 맞춘 타일은 항상 같은 크기로 그려진다.
    /// 런처, 편집 화면, 미리 보기가 모두 이 계산만 사용한다.
    /// </summary>
    public static class LayoutEngine
    {
        public const int MinCell = 4;
        public const int MinAdjust = -4, MaxAdjust = 12;
        private const int MarginUnits = 20;

        public static Placement Compute(CanvasSize canvas, MonitorInfo monitor, DockPosition dock, int cellAdjust = 0)
        {
            var area = monitor.WorkArea;
            int margin = monitor.Dpi * MarginUnits / 96;

            // 소수점을 버려 칸이 항상 정수 픽셀이 되게 한다. (125%에서는 12.5가 아니라 12픽셀)
            int nominal = Math.Max(MinCell, monitor.Dpi * CanvasSize.Cell / 96 + cellAdjust);
            int fitWidth = (area.Width - margin * 2) / canvas.WindowColumns;
            int fitHeight = (area.Height - margin * 2) / canvas.WindowRows;
            int cell = Math.Max(MinCell, Math.Min(nominal, Math.Min(fitWidth, fitHeight)));

            int width = canvas.WindowColumns * cell;
            int height = canvas.WindowRows * cell;

            int column = (int) dock % 3, row = (int) dock / 3;
            int x = column == 0 ? area.X + margin : column == 1 ? area.X + (area.Width - width) / 2 : area.Right - width - margin;
            int y = row == 0 ? area.Y + margin : row == 1 ? area.Y + (area.Height - height) / 2 : area.Bottom - height - margin;

            return new Placement(cell, new PixelRect(x, y, width, height), cell < nominal);
        }
    }

    /// <param name="Cell">10단위 칸 하나의 픽셀 수</param>
    /// <param name="Window">창의 화면 위치(실제 픽셀)</param>
    /// <param name="IsShrunk">화면이 작아 원래 배율보다 줄였는지 여부</param>
    public readonly record struct Placement(int Cell, PixelRect Window, bool IsShrunk)
    {
        /// <summary>레이아웃 1단위의 픽셀 수</summary>
        public double PixelsPerUnit => Cell / (double) CanvasSize.Cell;

        /// <summary>창 가장자리의 여백</summary>
        public int Inset => Cell * CanvasSize.PaddingCells;

        /// <summary>제목줄의 높이. 위쪽 여백을 포함한다.</summary>
        public int HeaderHeight => Cell * CanvasSize.HeaderRows + Inset;

        /// <summary>창 안에서 타일을 놓는 영역</summary>
        public PixelRect Body => PixelRect.FromEdges(Inset, HeaderHeight, Window.Width - Inset, Window.Height - Inset);

        /// <summary>
        /// 창 안에서의 타일 위치. 크기가 아니라 변의 위치를 반올림하므로 맞닿은 타일 사이에 틈이 생기지 않는다.
        /// </summary>
        public PixelRect TileRect(UnitRect r) =>
            PixelRect.FromEdges(Inset + Edge(r.X), HeaderHeight + Edge(r.Y), Inset + Edge(r.Right), HeaderHeight + Edge(r.Bottom));

        /// <summary>창 안의 픽셀 위치를 본문 기준 레이아웃 단위로 바꾼다.</summary>
        public (double X, double Y) ToUnits(double pixelX, double pixelY) =>
            ((pixelX - Inset) / PixelsPerUnit, (pixelY - HeaderHeight) / PixelsPerUnit);

        private int Edge(int units) => (int) Math.Floor(units * PixelsPerUnit + 0.5);
    }
}

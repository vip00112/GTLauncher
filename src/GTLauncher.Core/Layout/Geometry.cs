using System;

namespace GTLauncher.Core.Layout
{
    /// <summary>
    /// 레이아웃 단위의 사각형. 1단위는 100% 배율에서 1픽셀이다. 위치는 제목줄 아래 본문 기준이다.
    /// </summary>
    public readonly record struct UnitRect(int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;
        public int Bottom => Y + Height;

        public bool Intersects(UnitRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;

        public UnitRect Offset(int dx, int dy) => new UnitRect(X + dx, Y + dy, Width, Height);
    }

    /// <summary>화면의 실제 픽셀 사각형</summary>
    public readonly record struct PixelRect(int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;
        public int Bottom => Y + Height;

        public static PixelRect FromEdges(int left, int top, int right, int bottom) =>
            new PixelRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    /// <summary>
    /// 저장되는 페이지 크기(10단위 칸 수). 행에는 제목줄 3칸이 포함된다. 창은 여기에 사방 여백을 한 칸씩 더한 크기다.
    /// </summary>
    public readonly record struct CanvasSize(int Columns, int Rows)
    {
        public const int Cell = 10;
        public const int HeaderRows = 3;
        /// <summary>창 가장자리와 타일 영역 사이의 여백(칸). 타일의 좌표에는 포함되지 않는다.</summary>
        public const int PaddingCells = 1;
        public const int MinColumns = 20, MaxColumns = 320, MinRows = 10, MaxRows = 160;

        public int WindowColumns => Columns + PaddingCells * 2;
        public int WindowRows => Rows + PaddingCells * 2;
        public int BodyWidth => Columns * Cell;
        public int BodyHeight => (Rows - HeaderRows) * Cell;

        public CanvasSize Clamp() => new CanvasSize(
            Math.Min(MaxColumns, Math.Max(MinColumns, Columns)),
            Math.Min(MaxRows, Math.Max(MinRows, Rows)));
    }
}

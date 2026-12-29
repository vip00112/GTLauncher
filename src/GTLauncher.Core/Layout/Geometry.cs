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

    /// <summary>창 전체 크기를 10단위 칸 수로 나타낸다. 행에는 제목줄 3칸이 포함된다.</summary>
    public readonly record struct CanvasSize(int Columns, int Rows)
    {
        public const int Cell = 10;
        public const int HeaderRows = 3;
        public const int MinColumns = 20, MaxColumns = 320, MinRows = 10, MaxRows = 160;

        public int BodyWidth => Columns * Cell;
        public int BodyHeight => (Rows - HeaderRows) * Cell;

        public CanvasSize Clamp() => new CanvasSize(
            Math.Min(MaxColumns, Math.Max(MinColumns, Columns)),
            Math.Min(MaxRows, Math.Max(MinRows, Rows)));
    }
}

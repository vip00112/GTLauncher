using System;
using System.Collections.Generic;
using System.Linq;

namespace GTLauncher.Core.Layout
{
    /// <summary>
    /// 저장되는 레이아웃 전체. 불변 객체이므로 편집은 항상 새 문서를 만들고, 실행 취소는 이전 문서로 돌아가는 것이다.
    /// </summary>
    public sealed record LayoutDocument
    {
        public Guid HomePageId { get; init; }
        public CanvasSize Canvas { get; init; } = new CanvasSize(40, 20);
        public IReadOnlyList<Page> Pages { get; init; } = Array.Empty<Page>();

        /// <summary>해석하지 못한 페이지의 원본 JSON. 저장할 때 그대로 되돌려 쓴다.</summary>
        public IReadOnlyList<string> UnreadablePages { get; init; } = Array.Empty<string>();

        public Page Home => FindPage(HomePageId) ?? Pages[0];

        public Page FindPage(Guid id) => Pages.FirstOrDefault(p => p.Id == id);

        public static LayoutDocument CreateEmpty(string homeName)
        {
            var home = new Page { Id = Guid.NewGuid(), Name = homeName };
            return new LayoutDocument { HomePageId = home.Id, Pages = new[] { home } };
        }
    }

    public sealed record Page
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = "";
        public bool ShowTitle { get; init; } = true;

        /// <summary>뒤에서 앞 순서. 마지막 타일이 가장 위에 보인다.</summary>
        public IReadOnlyList<Tile> Tiles { get; init; } = Array.Empty<Tile>();

        /// <summary>해석하지 못한 타일의 원본 JSON. 저장할 때 그대로 되돌려 쓴다.</summary>
        public IReadOnlyList<string> UnreadableTiles { get; init; } = Array.Empty<string>();
    }

    public sealed record Tile
    {
        public Guid Id { get; init; }
        public UnitRect Bounds { get; init; }
        public string Label { get; init; } = "";
        public TextStyle Text { get; init; } = new TextStyle();
        public TileImage Image { get; init; }
        public TileAction Action { get; init; } = new NoAction();

        /// <summary>화면 낭독기와 검색에 쓰는 이름</summary>
        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Label)) return Label.Replace("\r", " ").Replace("\n", " ").Trim();
                return (Action as OpenTarget)?.Target ?? "";
            }
        }
    }

    public sealed record TextStyle
    {
        public const double DefaultSize = 12;

        /// <summary>null이면 프로그램에 포함된 기본 글꼴</summary>
        public string FontFamily { get; init; }

        /// <summary>레이아웃 단위의 글자 크기. 포인트가 아니라서 타일과 항상 같은 비율로 커진다.</summary>
        public double Size { get; init; } = DefaultSize;
        public bool Bold { get; init; }
        public bool Italic { get; init; }
        public bool Underline { get; init; }
        public bool Strikethrough { get; init; }
        public TextPosition Position { get; init; } = TextPosition.MiddleCenter;

        /// <summary>#RRGGBB. null이면 테마에 맞춰 자동으로 정한다.</summary>
        public string Color { get; init; }
    }

    // 2.x의 ContentAlignment 이름과 같게 유지한다.
    public enum TextPosition { TopLeft, TopCenter, TopRight, MiddleLeft, MiddleCenter, MiddleRight, BottomLeft, BottomCenter, BottomRight }

    public enum ImagePlacement
    {
        /// <summary>타일 전체에 늘려서 채움 (2.x 방식)</summary>
        Fill,
        /// <summary>비율을 유지하며 타일 안에 맞춤</summary>
        Fit,
        /// <summary>아이콘을 위에, 글자를 아래에</summary>
        IconTop,
        /// <summary>아이콘을 왼쪽에, 글자를 오른쪽에</summary>
        IconLeft
    }

    /// <summary>images 폴더에 저장된 그림의 파일 이름과 배치</summary>
    public sealed record TileImage(string FileName, ImagePlacement Placement);

    public abstract record TileAction;

    public sealed record NoAction : TileAction;

    public sealed record OpenPage(Guid PageId) : TileAction;

    public sealed record OpenTarget(string Target, string Arguments = "", string WorkingDirectory = "", bool RunAsAdmin = false) : TileAction;
}

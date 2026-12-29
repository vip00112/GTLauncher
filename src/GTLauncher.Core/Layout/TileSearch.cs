using System;
using System.Collections.Generic;
using System.Linq;

namespace GTLauncher.Core.Layout
{
    public sealed record SearchHit(Page Page, Tile Tile);

    /// <summary>모든 페이지에서 타일을 찾는다. "ㅋㅋㅇ"처럼 초성만 입력해도 찾는다.</summary>
    public static class TileSearch
    {
        private const string Initials = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";

        public static IReadOnlyList<SearchHit> Find(LayoutDocument doc, string query)
        {
            query = Normalize(query);
            if (query == "") return Array.Empty<SearchHit>();

            return doc.Pages
                .SelectMany(p => p.Tiles.Where(t => !(t.Action is NoAction)).Select(t => new SearchHit(p, t)))
                .Select(hit => (Hit: hit, Rank: Rank(hit.Tile, query)))
                .Where(x => x.Rank < int.MaxValue)
                .OrderBy(x => x.Rank).ThenBy(x => x.Hit.Tile.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .Select(x => x.Hit)
                .ToArray();
        }

        private static int Rank(Tile tile, string query)
        {
            string name = Normalize(tile.DisplayName);
            int index = name.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (index >= 0) return index == 0 ? 0 : 1;
            if (query.All(c => Initials.IndexOf(c) >= 0) && ToInitials(name).Contains(query)) return 2;
            string target = (tile.Action as OpenTarget)?.Target ?? "";
            string file = Normalize(target.Split('\\', '/').Last());
            return file.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ? 3 : int.MaxValue;
        }

        private static string ToInitials(string text) =>
            new string(text.Select(c => c >= '가' && c <= '힣' ? Initials[(c - '가') / 588] : c).ToArray());

        private static string Normalize(string text) => new string((text ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());
    }
}

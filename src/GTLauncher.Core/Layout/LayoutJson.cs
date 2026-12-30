using System;
using System.Collections.Generic;
using System.Linq;
using GTLauncher.Core.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GTLauncher.Core.Layout
{
    /// <summary>layout.json 읽기/쓰기. 타일을 하나씩 해석하므로 하나가 손상돼도 나머지는 살아남는다.</summary>
    public static class LayoutJson
    {
        public const int SchemaVersion = 1;

        public static string Write(LayoutDocument doc)
        {
            var pages = new JArray(doc.Pages.Select(WritePage));
            foreach (var raw in doc.UnreadablePages) pages.Add(Raw(raw));
            return new JObject
            {
                ["schemaVersion"] = SchemaVersion,
                ["homePageId"] = doc.HomePageId.ToString(),
                ["columns"] = doc.Canvas.Columns,
                ["rows"] = doc.Canvas.Rows,
                ["pages"] = pages
            }.ToString(Formatting.Indented);
        }

        public static ParseResult<LayoutDocument> Read(string json)
        {
            JObject root;
            try
            {
                root = JsonText.ParseObject(json);
            }
            catch (JsonException e)
            {
                return ParseResult<LayoutDocument>.Damaged(e.Message);
            }

            if (JsonText.ReadVersion(root) > SchemaVersion) return ParseResult<LayoutDocument>.Newer();
            if (!(root["pages"] is JArray pageArray)) return ParseResult<LayoutDocument>.Damaged("pages");

            var pages = new List<Page>();
            var unreadablePages = new List<string>();
            foreach (var token in pageArray)
            {
                try
                {
                    var page = ReadPage((JObject) token);
                    if (pages.Any(p => p.Id == page.Id)) throw new FormatException("Duplicate page id");
                    pages.Add(page);
                }
                catch (Exception e) when (IsDataError(e))
                {
                    unreadablePages.Add(token.ToString(Formatting.None));
                }
            }
            if (pages.Count == 0) return ParseResult<LayoutDocument>.Damaged("pages");

            Guid.TryParse((string) (root["homePageId"] as JValue), out var homeId);
            var doc = new LayoutDocument
            {
                HomePageId = pages.Any(p => p.Id == homeId) ? homeId : pages[0].Id,
                Canvas = new CanvasSize(ReadInt(root["columns"], 40), ReadInt(root["rows"], 20)).Clamp(),
                Pages = pages,
                UnreadablePages = unreadablePages
            };
            int unreadable = unreadablePages.Count + pages.Sum(p => p.UnreadableTiles.Count);
            return ParseResult<LayoutDocument>.Ok(doc, unreadable);
        }

        private static JObject WritePage(Page page)
        {
            var tiles = new JArray(page.Tiles.Select(WriteTile));
            foreach (var raw in page.UnreadableTiles) tiles.Add(Raw(raw));
            return new JObject { ["id"] = page.Id.ToString(), ["name"] = page.Name, ["showTitle"] = page.ShowTitle, ["tiles"] = tiles };
        }

        private static JObject WriteTile(Tile tile)
        {
            var text = tile.Text;
            var result = new JObject
            {
                ["id"] = tile.Id.ToString(),
                ["x"] = tile.Bounds.X, ["y"] = tile.Bounds.Y, ["width"] = tile.Bounds.Width, ["height"] = tile.Bounds.Height,
                ["label"] = tile.Label,
                ["text"] = new JObject
                {
                    ["font"] = text.FontFamily, ["size"] = text.Size,
                    ["bold"] = text.Bold, ["italic"] = text.Italic, ["underline"] = text.Underline, ["strikethrough"] = text.Strikethrough,
                    ["position"] = text.Position.ToString(), ["color"] = text.Color
                }
            };
            if (tile.Image != null) result["image"] = new JObject { ["file"] = tile.Image.FileName, ["placement"] = tile.Image.Placement.ToString() };
            switch (tile.Action)
            {
                case OpenTarget open:
                    result["action"] = new JObject
                    {
                        ["kind"] = "open", ["target"] = open.Target, ["arguments"] = open.Arguments,
                        ["workingDirectory"] = open.WorkingDirectory, ["runAsAdmin"] = open.RunAsAdmin
                    };
                    break;
                case OpenPage page:
                    result["action"] = new JObject { ["kind"] = "page", ["pageId"] = page.PageId.ToString() };
                    break;
                default:
                    result["action"] = new JObject { ["kind"] = "none" };
                    break;
            }
            return result;
        }

        private static Page ReadPage(JObject o)
        {
            var tiles = new List<Tile>();
            var unreadable = new List<string>();
            foreach (var token in (JArray) o["tiles"] ?? new JArray())
            {
                try
                {
                    var tile = ReadTile((JObject) token);
                    // 손으로 고친 파일에서 ID가 겹치면 함께 선택되는 문제가 생기므로 새로 부여한다.
                    if (tiles.Any(t => t.Id == tile.Id)) tile = tile with { Id = Guid.NewGuid() };
                    tiles.Add(tile);
                }
                catch (Exception e) when (IsDataError(e))
                {
                    unreadable.Add(token.ToString(Formatting.None));
                }
            }
            return new Page
            {
                Id = Guid.Parse((string) o["id"]),
                Name = (string) o["name"] ?? "",
                ShowTitle = (bool?) o["showTitle"] ?? true,
                Tiles = tiles,
                UnreadableTiles = unreadable
            };
        }

        private static Tile ReadTile(JObject o)
        {
            var bounds = new UnitRect((int) o["x"], (int) o["y"], (int) o["width"], (int) o["height"]);
            const int limit = 100000;
            if (bounds.Width < 1 || bounds.Height < 1 || bounds.Width > limit || bounds.Height > limit || Math.Abs((long) bounds.X) > limit || Math.Abs((long) bounds.Y) > limit)
            {
                throw new FormatException("Tile bounds");
            }

            var text = o["text"] as JObject ?? new JObject();
            var image = o["image"] as JObject;
            double size = (double?) text["size"] ?? TextStyle.DefaultSize;
            return new Tile
            {
                Id = Guid.Parse((string) o["id"]),
                Bounds = bounds,
                Label = (string) o["label"] ?? "",
                Text = new TextStyle
                {
                    FontFamily = (string) text["font"],
                    Size = size >= 1 && size <= 1000 ? size : TextStyle.DefaultSize,
                    Bold = (bool?) text["bold"] ?? false,
                    Italic = (bool?) text["italic"] ?? false,
                    Underline = (bool?) text["underline"] ?? false,
                    Strikethrough = (bool?) text["strikethrough"] ?? false,
                    Position = ReadEnum(text["position"], TextPosition.MiddleCenter),
                    Color = (string) text["color"]
                },
                Image = image == null ? null : new TileImage((string) image["file"] ?? throw new FormatException("image"), ReadEnum(image["placement"], ImagePlacement.Fill)),
                Action = ReadAction(o["action"] as JObject)
            };
        }

        private static TileAction ReadAction(JObject o)
        {
            switch ((string) o?["kind"])
            {
                case null:
                case "none":
                    return new NoAction();
                case "page":
                    return new OpenPage(Guid.Parse((string) o["pageId"]));
                case "open":
                    return new OpenTarget((string) o["target"] ?? "", (string) o["arguments"] ?? "", (string) o["workingDirectory"] ?? "", (bool?) o["runAsAdmin"] ?? false);
                default:
                    throw new FormatException("Unknown action");
            }
        }

        private static T ReadEnum<T>(JToken token, T fallback) where T : struct =>
            Enum.TryParse((string) token, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;

        private static int ReadInt(JToken token, int fallback) => token?.Type == JTokenType.Integer ? (int) token : fallback;

        private static JToken Raw(string json)
        {
            using (var reader = JsonText.CreateReader(json)) return JToken.ReadFrom(reader);
        }

        internal static bool IsDataError(Exception e) =>
            e is JsonException || e is FormatException || e is InvalidCastException || e is ArgumentException || e is OverflowException || e is NullReferenceException;
    }
}

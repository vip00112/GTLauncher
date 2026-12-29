using System;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GTLauncher.Core.Storage
{
    internal static class JsonText
    {
        // 날짜처럼 생긴 문자열을 멋대로 바꾸지 않게 한다.
        public static JsonTextReader CreateReader(string json) =>
            new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, Culture = CultureInfo.InvariantCulture };

        public static JObject ParseObject(string json)
        {
            using (var reader = CreateReader(json))
            {
                var result = JObject.Load(reader);
                // 뒤에 다른 내용이 이어지면 손상된 파일로 본다.
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.Comment) throw new JsonReaderException("Unexpected content after the document");
                }
                return result;
            }
        }

        public static int ReadVersion(JObject root) => root["schemaVersion"]?.Type == JTokenType.Integer ? (int) root["schemaVersion"] : 1;
    }

    public enum ParseState { Ok, Damaged, NewerSchema }

    public sealed class ParseResult<T> where T : class
    {
        public ParseState State { get; private set; }
        public T Value { get; private set; }

        /// <summary>해석하지 못했지만 원본을 보존한 항목 수</summary>
        public int UnreadableCount { get; private set; }
        public string Error { get; private set; }

        public static ParseResult<T> Ok(T value, int unreadableCount = 0) => new ParseResult<T> { Value = value, UnreadableCount = unreadableCount };
        public static ParseResult<T> Damaged(string error) => new ParseResult<T> { State = ParseState.Damaged, Error = error };
        public static ParseResult<T> Newer() => new ParseResult<T> { State = ParseState.NewerSchema };
    }
}

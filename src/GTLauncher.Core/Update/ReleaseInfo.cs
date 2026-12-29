using System;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GTLauncher.Core.Update
{
    /// <summary>GitHub 최신 릴리스에서 업데이트에 필요한 정보만 뽑는다.</summary>
    public sealed record ReleaseInfo(Version Version, string PackageName, string PackageUrl, long PackageSize, string Digest, string ChecksumsUrl)
    {
        public const string ChecksumsName = "SHA256SUMS.txt";

        public static ReleaseInfo Parse(string json)
        {
            try
            {
                var root = JObject.Parse(json);
                if (!Version.TryParse((string) root["tag_name"], out var version)) return null;

                var assets = (root["assets"] as JArray)?.OfType<JObject>().ToList();
                var package = assets?.FirstOrDefault(a => Regex.IsMatch((string) a["name"] ?? "", @"^GTLauncher.+\.zip$"));
                if (package == null) return null;

                string url = (string) package["browser_download_url"];
                string sums = (string) assets.FirstOrDefault(a => (string) a["name"] == ChecksumsName)?["browser_download_url"];
                if (!IsHttps(url) || (sums != null && !IsHttps(sums))) return null;

                // GitHub이 업로드된 파일에 대해 직접 계산해 주는 값. "sha256:<hex>"
                string digest = (string) package["digest"];
                digest = digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest.Substring(7).ToLowerInvariant() : null;
                return new ReleaseInfo(Normalize(version), (string) package["name"], url, (long?) package["size"] ?? 0, digest, sums);
            }
            catch (Exception e) when (e is JsonException || e is FormatException || e is InvalidCastException || e is ArgumentException || e is OverflowException)
            {
                Log.Error("Unexpected release data", e);
                return null;
            }
        }

        /// <summary>"3.0"과 "3.0.0.0"을 같은 버전으로 비교하기 위해 빈 자리를 0으로 채운다.</summary>
        public static Version Normalize(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

        /// <summary>SHA256SUMS.txt에서 파일의 해시를 찾는다.</summary>
        public static string FindChecksum(string text, string fileName)
        {
            foreach (var line in text.Split('\n'))
            {
                var match = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
                if (match.Success && match.Groups[2].Value.Trim() == fileName) return match.Groups[1].Value.ToLowerInvariant();
            }
            return null;
        }

        private static bool IsHttps(string url) => url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }
}

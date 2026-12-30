using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GTLauncher.Core.Layout;

namespace GTLauncher.Core.Launch
{
    public sealed record LaunchPlan(string FileName, string Arguments, string WorkingDirectory, bool RunAsAdmin, bool IsUri);

    /// <summary>타일의 대상 문자열을 실제로 실행할 값으로 바꾼다.</summary>
    public static class TargetResolver
    {
        private static readonly Regex Token = new Regex(@"\{([A-Za-z0-9]+)\}", RegexOptions.CultureInvariant);

        // 한 글자 스킴은 드라이브 문자와 구분할 수 없으므로 두 글자 이상만 주소로 본다.
        private static readonly Regex Scheme = new Regex(@"^[A-Za-z][A-Za-z0-9+.\-]+:", RegexOptions.CultureInvariant);

        public static LaunchPlan Resolve(OpenTarget open, Func<Environment.SpecialFolder, string> folderPath = null)
        {
            string target = Expand(open.Target, folderPath);
            if (IsUri(target)) return new LaunchPlan(target, "", "", false, true);

            string working = Expand(open.WorkingDirectory, folderPath);
            if (working == "")
            {
                try { working = Path.GetDirectoryName(target) ?? ""; }
                catch (ArgumentException) { working = ""; }
            }
            return new LaunchPlan(target, open.Arguments ?? "", working, open.RunAsAdmin, false);
        }

        public static bool IsUri(string target) => target.Contains("://") || Scheme.IsMatch(target);

        public static string Expand(string text, Func<Environment.SpecialFolder, string> folderPath = null)
        {
            // 탐색기의 "경로로 복사"가 붙이는 따옴표를 없앤다.
            text = (text ?? "").Trim();
            if (text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"') text = text.Substring(1, text.Length - 2).Trim();

            // "내 PC"는 실제 경로가 없는 폴더라 셸 주소로 연다.
            if (text.Equals("{MyComputer}", StringComparison.OrdinalIgnoreCase)) return "shell:MyComputerFolder";

            folderPath = folderPath ?? Environment.GetFolderPath;
            text = Token.Replace(text, m =>
            {
                if (!Enum.TryParse(m.Groups[1].Value, true, out Environment.SpecialFolder folder) || !Enum.IsDefined(typeof(Environment.SpecialFolder), folder)) return m.Value;
                string path = folderPath(folder);
                return string.IsNullOrEmpty(path) ? m.Value : path;
            });
            return Environment.ExpandEnvironmentVariables(text);
        }

        /// <summary>끌어다 놓은 파일이나 주소로 타일 이름을 만든다.</summary>
        public static string SuggestLabel(string target)
        {
            if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && !uri.IsFile && !string.IsNullOrEmpty(uri.Host))
            {
                return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host.Substring(4) : uri.Host;
            }
            string trimmed = target.TrimEnd('\\', '/');
            string name = trimmed.Split('\\', '/').Last();
            string extension = Path.GetExtension(name);
            bool isProgram = new[] { ".exe", ".lnk", ".url", ".bat", ".cmd", ".appref-ms" }.Contains(extension.ToLowerInvariant());
            return isProgram ? Path.GetFileNameWithoutExtension(name) : name;
        }
    }
}

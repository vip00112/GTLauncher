using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using GTLauncher.Core.Import;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Settings;
using GTLauncher.UI;
using Xunit;

namespace GTLauncher.Tests
{
    public class TextTests
    {
        private static Dictionary<string, string> Load(string culture) =>
            Text.Resources.GetResourceSet(CultureInfo.GetCultureInfo(culture), true, false).Cast<DictionaryEntry>().ToDictionary(e => (string) e.Key, e => (string) e.Value);

        private static string[] Placeholders(string text) => Regex.Matches(text, @"\{\d").Cast<Match>().Select(m => m.Value).Distinct().OrderBy(x => x).ToArray();

        private static string AppFolder([CallerFilePath] string path = null) => Path.Combine(Path.GetDirectoryName(path), @"..\GTLauncher.App");

        [Fact]
        public void Both_languages_have_the_same_texts()
        {
            Dictionary<string, string> en = Load(""), ko = Load("ko");
            Assert.Equal(en.Keys.OrderBy(k => k, StringComparer.Ordinal), ko.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.All(en, e => Assert.Equal(Placeholders(e.Value), Placeholders(ko[e.Key])));
            Assert.All(en.Concat(ko), e => Assert.False(string.IsNullOrWhiteSpace(e.Value), e.Key));
        }

        [Fact]
        public void Every_text_used_by_the_app_exists()
        {
            var keys = new HashSet<string>(Load("").Keys);
            var used = Directory.EnumerateFiles(AppFolder(), "*.*", SearchOption.AllDirectories)
                .Where(f => !Regex.IsMatch(f, @"\\(bin|obj)\\") && (f.EndsWith(".cs") || f.EndsWith(".xaml")) && Path.GetFileName(f) != "Text.cs")
                .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"Text\.Get\(""(\w+)""[,)]|\{ui:Tr (\w+)\}").Cast<Match>())
                .Select(m => m.Groups[1].Value + m.Groups[2].Value)
                .Concat(Enum.GetNames(typeof(AppCommand)).Select(n => "Command" + n))
                .Concat(Enum.GetNames(typeof(ImportIssueKind)).Select(n => "Import" + n))
                .Concat(Enum.GetNames(typeof(DockPosition)))
                .Distinct().ToList();
            Assert.True(used.Count > 200, $"{used.Count}");
            Assert.DoesNotContain(used, k => !keys.Contains(k));
        }
    }
}

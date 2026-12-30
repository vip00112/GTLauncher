using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace GTLauncher.Core.Update
{
    /// <summary>내려받은 업데이트 파일의 검증과 압축 해제. 설치 폴더는 건드리지 않는다.</summary>
    public static class UpdatePackage
    {
        public const string FileList = "files.txt";
        private const long MaxUnpackedSize = 1024L * 1024 * 1024;

        public static string ComputeSha256(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>알려진 해시가 하나 이상 있어야 하고, 있는 해시는 모두 일치해야 한다.</summary>
        public static bool IsTrusted(string path, params string[] expected)
        {
            var known = expected.Where(e => !string.IsNullOrEmpty(e)).ToList();
            if (known.Count == 0) return false;
            string actual = ComputeSha256(path);
            return known.All(e => string.Equals(e, actual, StringComparison.OrdinalIgnoreCase));
        }

        public static void Extract(string zipPath, string folder)
        {
            string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(root);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                if (zip.Entries.Sum(e => e.Length) > MaxUnpackedSize) throw new InvalidDataException("The package is too large");
                foreach (var entry in zip.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(root, entry.FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe path in the package: " + entry.FullName);
                    if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }
            if (!File.Exists(Path.Combine(root, "GTLauncher.exe"))) throw new InvalidDataException("GTLauncher.exe is missing in the package");
        }
    }
}

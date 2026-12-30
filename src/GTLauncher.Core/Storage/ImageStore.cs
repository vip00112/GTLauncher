using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace GTLauncher.Core.Storage
{
    /// <summary>타일 그림 보관함. 내용의 해시를 파일 이름으로 써서 같은 그림은 한 번만 저장한다.</summary>
    public sealed class ImageStore
    {
        private static readonly TimeSpan KeepUnused = TimeSpan.FromDays(30);
        private readonly string _folder;

        public ImageStore(string folder) => _folder = folder;

        /// <summary>그림을 저장하고 파일 이름을 돌려준다. 지원하지 않는 형식이면 null</summary>
        public string Add(byte[] data)
        {
            string extension = DetectExtension(data);
            if (extension == null) return null;

            string name = Hash(data) + extension;
            string path = Path.Combine(_folder, name);
            if (File.Exists(path) && new FileInfo(path).Length == data.Length) return name;

            Directory.CreateDirectory(_folder);
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, data);
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
            return name;
        }

        /// <summary>파일 이름을 전체 경로로 바꾼다. 보관함 밖을 가리키는 이름은 거부한다.</summary>
        public string GetPath(string fileName)
        {
            if (string.IsNullOrEmpty(fileName) || fileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || fileName.StartsWith(".")) return null;
            string path = Path.Combine(_folder, fileName);
            return File.Exists(path) ? path : null;
        }

        /// <summary>문서와 백업 어디에서도 쓰지 않는 오래된 그림을 지운다.</summary>
        public void RemoveUnused(IEnumerable<string> documentTexts)
        {
            if (!Directory.Exists(_folder)) return;
            var texts = documentTexts.ToList();
            foreach (var path in Directory.GetFiles(_folder))
            {
                try
                {
                    string name = Path.GetFileName(path);
                    if (texts.Any(t => t.Contains(name))) continue;
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < KeepUnused) continue;
                    File.Delete(path);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Log.Error("Cannot remove unused image", e);
                }
            }
        }

        public static string DetectExtension(byte[] d)
        {
            if (d == null || d.Length < 8) return null;
            if (d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') return ".png";
            if (d[0] == 'G' && d[1] == 'I' && d[2] == 'F' && d[3] == '8') return ".gif";
            if (d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return ".jpg";
            if (d[0] == 'B' && d[1] == 'M') return ".bmp";
            if ((d[0] == 'I' && d[1] == 'I' && d[2] == 42 && d[3] == 0) || (d[0] == 'M' && d[1] == 'M' && d[2] == 0 && d[3] == 42)) return ".tif";
            if (d[0] == 0 && d[1] == 0 && d[2] == 1 && d[3] == 0) return ".ico";
            return null;
        }

        private static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }
    }
}

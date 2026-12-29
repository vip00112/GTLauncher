using System;
using System.IO;

namespace GTLauncher.Core.Storage
{
    /// <summary>
    /// 데이터 폴더 결정. 폴더째 복사해 쓰는 지금 방식을 유지하려고 실행 파일 옆 Data 폴더를 먼저 쓰고,
    /// 쓸 수 없는 위치(Program Files 등)에 설치했으면 사용자 프로필을 쓴다.
    /// </summary>
    public sealed class DataFolder
    {
        private DataFolder(string path, bool isPortable)
        {
            Path = path;
            IsPortable = isPortable;
        }

        public string Path { get; }
        public bool IsPortable { get; }

        public string LayoutFile => System.IO.Path.Combine(Path, "layout.json");
        public string SettingsFile => System.IO.Path.Combine(Path, "settings.json");
        public string Images => System.IO.Path.Combine(Path, "images");
        public string Backups => System.IO.Path.Combine(Path, "backups");
        public string Logs => System.IO.Path.Combine(Path, "logs");

        /// <param name="profile">시험용 실행이면 이름을 붙여 실제 데이터와 분리한다. 보통은 빈 문자열</param>
        public static DataFolder Resolve(string exeFolder, string appData, string profile = "")
        {
            string suffix = string.IsNullOrEmpty(profile) ? "" : "-" + profile;
            string portable = System.IO.Path.Combine(exeFolder, "Data" + suffix);
            string user = System.IO.Path.Combine(appData, "GTLauncher" + suffix, InstallKey(exeFolder));

            if (Directory.Exists(portable) && CanWrite(portable)) return new DataFolder(portable, true);
            if (Directory.Exists(user)) return new DataFolder(user, false);
            return CanWrite(portable) ? new DataFolder(portable, true) : new DataFolder(user, false);
        }

        // 여러 폴더에 설치한 사본이 서로의 데이터를 열지 않도록 설치 위치별로 나눈다.
        private static string InstallKey(string exeFolder)
        {
            uint hash = 2166136261;
            foreach (char c in exeFolder.TrimEnd('\\', '/').ToUpperInvariant()) hash = unchecked((hash ^ c) * 16777619);
            return hash.ToString("x8");
        }

        private static bool CanWrite(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                string probe = System.IO.Path.Combine(folder, ".write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}

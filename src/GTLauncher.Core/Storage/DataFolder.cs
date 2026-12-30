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
        private DataFolder(string path, bool isPortable, string movedFrom = null, string unused = null)
        {
            Path = path;
            IsPortable = isPortable;
            MovedFrom = movedFrom;
            Unused = unused;
        }

        public string Path { get; }
        public bool IsPortable { get; }

        /// <summary>이번 실행에서 데이터를 복사해 온 원래 폴더. 없으면 null</summary>
        public string MovedFrom { get; }

        /// <summary>예전에 옮긴 뒤로 쓰지 않는 실행 파일 옆 폴더. 없으면 null</summary>
        public string Unused { get; }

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

            // 관리자 권한으로 실행할 때만 쓸 수 있는 폴더라면 실행할 때마다 위치가 바뀔 수 있으므로, 한 번 옮긴 뒤에는 계속 그곳을 쓴다.
            if (HasLayout(user))
            {
                return new DataFolder(user, false, null, HasLayout(portable) ? portable : null);
            }
            if (CanWrite(portable)) return new DataFolder(portable, true);
            if (!HasLayout(portable)) return new DataFolder(user, false);
            try
            {
                CopyData(portable, user);
                return new DataFolder(user, false, portable);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // 옮기지 못하면 읽기 전용으로라도 기존 레이아웃을 보여 준다. 저장할 때 실패를 알린다.
                Log.Error("Cannot copy the data folder", e);
                return new DataFolder(portable, true);
            }
        }

        private static bool HasLayout(string folder) => File.Exists(System.IO.Path.Combine(folder, "layout.json")) || File.Exists(System.IO.Path.Combine(folder, "layout.json.prev"));

        private static void CopyData(string from, string to)
        {
            // layout.json이 있으면 다 옮긴 것으로 보므로 마지막에 복사한다.
            var files = Directory.GetFiles(from, "*", SearchOption.AllDirectories);
            Array.Sort(files, (a, b) => CopyOrder(a).CompareTo(CopyOrder(b)));
            foreach (var file in files)
            {
                string target = System.IO.Path.Combine(to, file.Substring(from.Length + 1));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target));
                // 복사하다 전원이 꺼져도 잘린 파일이 제 이름으로 남지 않게 한다.
                string temp = target + ".tmp";
                File.Copy(file, temp, true);
                File.SetAttributes(temp, FileAttributes.Normal);
                using (var stream = new FileStream(temp, FileMode.Open, FileAccess.ReadWrite)) stream.Flush(true);
                File.Delete(target);
                File.Move(temp, target);
            }
        }

        // 이전 사본(.prev)만 있어도 옮긴 것으로 보므로 layout.json보다 나중에 복사한다.
        private static int CopyOrder(string file)
        {
            string name = System.IO.Path.GetFileName(file);
            return name.Equals("layout.json", StringComparison.OrdinalIgnoreCase) ? 1 : name.Equals("layout.json.prev", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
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
                // 백신이 방금 만든 파일을 잡고 있어 지우지 못해도 쓸 수는 있는 폴더다.
                try { File.Delete(probe); }
                catch (IOException) { }
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace GTLauncher.Updater
{
    /// <summary>
    /// 준비된 새 파일을 설치 폴더로 옮긴다. 기존 파일은 지우지 않고 백업 폴더로 옮겨, 실패하면 그대로 되돌린다.
    /// 되돌리는 데 필요한 정보는 모두 디스크에 있으므로, 도중에 전원이 꺼져도 다시 실행해 되돌릴 수 있다.
    /// 새 패키지에 없는 파일은 이전 패키지의 목록(files.txt)에 있던 것만 치우므로 사용자 파일은 건드리지 않는다.
    /// </summary>
    public sealed class FileSwap
    {
        public const string FileList = "files.txt";

        private readonly string _install, _staging, _backup;
        // 전에 없던 파일의 목록. 교체를 시작할 때 만들고 되돌린 뒤에 지운다.
        private readonly string _addedList;
        // 내용이 바뀌는 파일의 새 해시와 예전 해시. 멈춘 뒤에 사용자가 직접 다시 설치했는지 알아내는 데 쓴다.
        private readonly string _hashList;
        private const int HashLength = 64;
        private static readonly string NoHash = new string('-', HashLength);
        // 교체가 끝났다는 표시
        private readonly string _completeMark;
        private readonly int _retryMilliseconds;

        /// <param name="work">new(새 파일)와 old(옮겨 둔 기존 파일)가 있는 작업 폴더</param>
        public FileSwap(string install, string work, int retryMilliseconds = 10000)
        {
            _install = Path.GetFullPath(install);
            work = Path.GetFullPath(work);
            _staging = Path.Combine(work, "new");
            _backup = Path.Combine(work, "old");
            _addedList = Path.Combine(work, "added.txt");
            _hashList = Path.Combine(work, "hashes.txt");
            _completeMark = Path.Combine(work, "complete");
            _retryMilliseconds = retryMilliseconds;
        }

        /// <summary>교체하던 도중에 멈춘 상태인지</summary>
        public bool IsInterrupted => File.Exists(_addedList) && !File.Exists(_completeMark);

        /// <summary>실패하면 되돌린 뒤 원래 예외를 던진다. 되돌리지도 못했으면 RollbackException을 던진다.</summary>
        public void Apply()
        {
            var newFiles = Directory.GetFiles(_staging, "*", SearchOption.AllDirectories).Select(f => f.Substring(_staging.Length + 1)).ToList();
            var obsolete = ReadFileList().Except(newFiles, StringComparer.OrdinalIgnoreCase).ToList();
            // 교체 표시가 파일 내용보다 먼저 디스크에 남으면 전원이 꺼졌을 때 빈 파일이 남을 수 있다.
            foreach (var file in newFiles) Retry(() => FlushToDisk(Path.Combine(_staging, file)));
            WriteThrough(_hashList, newFiles
                .Select(f => (File: f, New: Hash(Path.Combine(_staging, f)), Old: Hash(Path.Combine(_install, f))))
                .Where(f => f.New != f.Old)
                .Select(f => f.New + f.Old + f.File));
            try
            {
                File.Delete(_completeMark);
                WriteThrough(_addedList, newFiles.Where(f => !File.Exists(Path.Combine(_install, f))));
                foreach (var file in newFiles)
                {
                    MoveToBackup(file);
                    MoveWithRetry(Path.Combine(_staging, file), Path.Combine(_install, file));
                }
                foreach (var file in obsolete) MoveToBackup(file);
                WriteThrough(_completeMark, new string[0]);
            }
            catch
            {
                Rollback();
                throw;
            }
        }

        /// <summary>
        /// 교체가 멈춘 뒤 사용자가 다른 파일로 덮어 설치했는지. 이때 되돌리면 새로 설치한 파일과 예전 파일이 섞인다.
        /// 멈춘 상태에서는 백업이 있거나 추가된 파일은 새 내용이고, 아직 바꾸지 않은 파일은 예전 내용이어야 한다.
        /// </summary>
        public bool IsReinstalled()
        {
            var added = new HashSet<string>(ReadLines(_addedList), StringComparer.OrdinalIgnoreCase);
            return ReadLines(_hashList).Where(l => l.Length > 2 * HashLength).Any(line =>
            {
                string file = line.Substring(2 * HashLength), hash = Hash(Path.Combine(_install, file));
                bool isSwapped = added.Contains(file) || File.Exists(Path.Combine(_backup, file));
                return hash != NoHash && hash != line.Substring(isSwapped ? 0 : HashLength, HashLength);
            });
        }

        /// <summary>되돌리지 않고 지금 설치된 파일을 그대로 쓴다.</summary>
        public void Discard() => File.Delete(_addedList);

        /// <summary>도중에 실패하거나 멈춰도 다시 부를 수 있다.</summary>
        public void Rollback()
        {
            var errors = new List<Exception>();
            void Try(Action action)
            {
                // 하나를 못 되돌려도 나머지는 계속 되돌린다.
                try { action(); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { errors.Add(e); }
            }

            if (!File.Exists(_addedList)) return;
            Try(() => File.Delete(_completeMark));
            Try(() =>
            {
                foreach (var file in ReadLines(_addedList))
                {
                    string path = Path.Combine(_install, file);
                    if (File.Exists(path)) Try(() => MoveWithRetry(path, Path.Combine(_staging, file)));
                }
            });
            if (Directory.Exists(_backup))
            {
                foreach (var path in Directory.GetFiles(_backup, "*", SearchOption.AllDirectories)) Try(() => MoveWithRetry(path, Path.Combine(_install, path.Substring(_backup.Length + 1))));
            }
            if (errors.Count == 0) Try(() => File.Delete(_addedList));
            if (errors.Count > 0) throw new RollbackException(errors);
        }

        private void MoveToBackup(string file)
        {
            string path = Path.Combine(_install, file);
            if (File.Exists(path)) MoveWithRetry(path, Path.Combine(_backup, file));
        }

        // 방금 종료한 프로그램이나 백신이 파일을 잠시 잡고 있을 수 있다.
        private void MoveWithRetry(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            Retry(() =>
            {
                if (File.Exists(to)) File.Delete(to);
                File.Move(from, to);
            });
        }

        private void Retry(Action action)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(_retryMilliseconds);
            while (true)
            {
                try
                {
                    action();
                    return;
                }
                catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(200);
                }
            }
        }

        private static string Hash(string path)
        {
            if (!File.Exists(path)) return NoHash;
            using (var sha = SHA256.Create())
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private static void FlushToDisk(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) stream.Flush(true);
        }

        // 전원이 꺼져 깨진 줄은 건너뛴다.
        private static IEnumerable<string> ReadLines(string path) =>
            File.Exists(path) ? File.ReadAllLines(path).Where(l => l != "" && l.IndexOfAny(Path.GetInvalidPathChars()) < 0) : Enumerable.Empty<string>();

        // 이름은 내용이 디스크에 다 기록된 다음에 바꾼다.
        private static void WriteThrough(string path, IEnumerable<string> lines)
        {
            string temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                foreach (var line in lines) writer.WriteLine(line);
                writer.Flush();
                stream.Flush(true);
            }
            File.Delete(path);
            File.Move(temp, path);
        }

        private IEnumerable<string> ReadFileList()
        {
            string path = Path.Combine(_install, FileList);
            if (!File.Exists(path)) return Enumerable.Empty<string>();
            return File.ReadAllLines(path)
                .Select(l => l.Trim().Replace('/', '\\'))
                .Where(l => l != "" && !Path.IsPathRooted(l) && !l.Split('\\').Contains(".."));
        }
    }

    public sealed class RollbackException : Exception
    {
        public RollbackException(IReadOnlyList<Exception> errors) : base(string.Join(Environment.NewLine, errors.Select(e => e.Message).Distinct())) { }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace GTLauncher.Updater
{
    /// <summary>
    /// 준비된 새 파일을 설치 폴더로 옮긴다. 기존 파일은 지우지 않고 백업 폴더로 옮겨, 실패하면 그대로 되돌린다.
    /// 새 패키지에 없는 파일은 이전 패키지의 목록(files.txt)에 있던 것만 치우므로 사용자 파일은 건드리지 않는다.
    /// </summary>
    public sealed class FileSwap
    {
        public const string FileList = "files.txt";

        private readonly string _install, _staging, _backup;
        private readonly int _retryMilliseconds;
        // 되돌리기 위한 기록. (옮긴 원래 위치, 옮겨 간 위치)
        private readonly Stack<KeyValuePair<string, string>> _moves = new Stack<KeyValuePair<string, string>>();

        public FileSwap(string install, string staging, string backup, int retryMilliseconds = 10000)
        {
            _install = Path.GetFullPath(install);
            _staging = Path.GetFullPath(staging);
            _backup = Path.GetFullPath(backup);
            _retryMilliseconds = retryMilliseconds;
        }

        public void Apply()
        {
            var newFiles = Directory.GetFiles(_staging, "*", SearchOption.AllDirectories).Select(f => f.Substring(_staging.Length + 1)).ToList();
            var obsolete = ReadFileList().Except(newFiles, StringComparer.OrdinalIgnoreCase).ToList();
            try
            {
                foreach (var file in newFiles)
                {
                    MoveToBackup(file);
                    Move(Path.Combine(_staging, file), Path.Combine(_install, file));
                }
                foreach (var file in obsolete) MoveToBackup(file);
            }
            catch
            {
                Rollback();
                throw;
            }
        }

        public void Rollback()
        {
            var errors = new List<Exception>();
            while (_moves.Count > 0)
            {
                var move = _moves.Pop();
                try
                {
                    MoveWithRetry(move.Value, move.Key);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // 하나를 못 되돌려도 나머지는 계속 되돌린다.
                    errors.Add(e);
                }
            }
            if (errors.Count > 0) throw new AggregateException(errors);
        }

        private void MoveToBackup(string file)
        {
            string path = Path.Combine(_install, file);
            if (File.Exists(path)) Move(path, Path.Combine(_backup, file));
        }

        private void Move(string from, string to)
        {
            MoveWithRetry(from, to);
            _moves.Push(new KeyValuePair<string, string>(from, to));
        }

        // 방금 종료한 프로그램이나 백신이 파일을 잠시 잡고 있을 수 있다.
        private void MoveWithRetry(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            var deadline = DateTime.UtcNow.AddMilliseconds(_retryMilliseconds);
            while (true)
            {
                try
                {
                    if (File.Exists(to)) File.Delete(to);
                    File.Move(from, to);
                    return;
                }
                catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(200);
                }
            }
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
}

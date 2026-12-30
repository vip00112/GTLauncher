using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace GTLauncher.Core.Storage
{
    public enum LoadState
    {
        Ok,
        /// <summary>파일이 없음</summary>
        Missing,
        /// <summary>내용이 손상됨</summary>
        Damaged,
        /// <summary>다른 프로그램이 잠갔거나 권한이 없음</summary>
        Unreadable,
        /// <summary>더 새로운 버전이 만든 파일</summary>
        NewerSchema
    }

    public sealed record LoadResult<T>(LoadState State, T Value, int UnreadableCount) where T : class;

    public enum SaveState { Saved, Unchanged, Blocked, Failed }

    /// <param name="OtherVersion">이 프로그램 밖에서(다른 PC의 동기화 등) 바뀐 파일을 따로 보관했으면 그 경로</param>
    public sealed record SaveResult(SaveState State, string Error = null, string OtherVersion = null)
    {
        public bool IsOk => State == SaveState.Saved || State == SaveState.Unchanged;
    }

    /// <summary>
    /// JSON 문서 하나의 저장소.
    /// 파일이 있는데 읽지 못했으면 사용자가 선택하기 전까지 저장을 거부한다. 이 규칙이 여기 있으므로 호출하는 쪽의 실수로 데이터를 덮어쓸 수 없다.
    /// </summary>
    public sealed class DocumentStore<T> where T : class
    {
        private const int KeepBackups = 20;
        private readonly string _backupFolder;
        private readonly Func<string, ParseResult<T>> _read;
        private readonly Func<T, string> _write;
        private string _savedText;
        private bool _hasSessionBackup;

        public DocumentStore(string path, string backupFolder, Func<string, ParseResult<T>> read, Func<T, string> write)
        {
            FilePath = path;
            _backupFolder = backupFolder;
            _read = read;
            _write = write;
        }

        public string FilePath { get; }

        /// <summary>읽지 못한 파일이 있어 저장이 막힌 상태</summary>
        public bool IsBlocked { get; private set; }

        private string PreviousPath => FilePath + ".prev";

        public LoadResult<T> Load()
        {
            IsBlocked = false;
            _savedText = null;

            string text;
            try
            {
                text = ReadWithRetry(FilePath);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Log.Error("Cannot read " + FilePath, e);
                IsBlocked = true;
                return new LoadResult<T>(LoadState.Unreadable, null, 0);
            }

            if (text == null)
            {
                // 저장 도중 전원이 꺼져 본 파일만 없는 경우를 빈 상태로 오인하지 않는다.
                bool hasPrevious = File.Exists(PreviousPath);
                IsBlocked = hasPrevious;
                return new LoadResult<T>(hasPrevious ? LoadState.Damaged : LoadState.Missing, null, 0);
            }

            var parsed = _read(text);
            if (parsed.State == ParseState.Ok)
            {
                _savedText = text;
                if (parsed.UnreadableCount > 0) Log.Error($"{parsed.UnreadableCount} unreadable entries kept in {FilePath}");
                return new LoadResult<T>(LoadState.Ok, parsed.Value, parsed.UnreadableCount);
            }

            Log.Error($"{parsed.State} {FilePath}: {parsed.Error}");
            IsBlocked = true;
            return new LoadResult<T>(parsed.State == ParseState.Damaged ? LoadState.Damaged : LoadState.NewerSchema, null, 0);
        }

        public SaveResult Save(T value)
        {
            if (IsBlocked) return new SaveResult(SaveState.Blocked);

            string temp = FilePath + ".tmp";
            try
            {
                string text = _write(value);
                if (text == _savedText && File.Exists(FilePath)) return new SaveResult(SaveState.Unchanged);
                if (_read(text).State != ParseState.Ok) throw new InvalidDataException("The document could not be read back");

                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string other = KeepOtherVersion(out bool isNewer);
                if (isNewer)
                {
                    // 다른 PC의 새 버전이 저장한 파일이다. 처음 열 때와 마찬가지로 덮어쓰지 않는다.
                    Log.Error("Written by a newer version: " + FilePath);
                    IsBlocked = true;
                    return new SaveResult(SaveState.Blocked);
                }
                BackupOncePerSession();

                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var bytes = new UTF8Encoding(false).GetBytes(text);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(FilePath)) File.Replace(temp, FilePath, PreviousPath, true);
                else File.Move(temp, FilePath);

                _savedText = text;
                return new SaveResult(SaveState.Saved, null, other);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException)
            {
                Log.Error("Cannot save " + FilePath, e);
                TryDelete(temp);
                return new SaveResult(SaveState.Failed, e.Message);
            }
        }

        /// <summary>가장 최근의 정상 백업을 찾는다. 없으면 null</summary>
        public (T Value, DateTime Time)? FindBackup()
        {
            var files = new List<string>();
            if (File.Exists(PreviousPath)) files.Add(PreviousPath);
            files.AddRange(BackupFiles());

            foreach (var file in files.OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    var parsed = _read(File.ReadAllText(file));
                    if (parsed.State == ParseState.Ok) return (parsed.Value, File.GetLastWriteTime(file));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Log.Error("Cannot read backup " + file, e);
                }
            }
            return null;
        }

        /// <summary>
        /// 사용자가 백업 복원이나 새로 시작을 선택했을 때 저장을 다시 허용한다. 읽지 못한 원본은 지우지 않고 따로 보관한다.
        /// </summary>
        public SaveResult ReplaceUnreadable(T value)
        {
            try
            {
                if (File.Exists(FilePath)) File.Copy(FilePath, $"{FilePath}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}", true);
                // 곧 저장하면 .prev가 손상된 파일로 바뀌므로, 가장 최근의 정상 사본을 먼저 백업한다.
                if (File.Exists(PreviousPath) && _read(File.ReadAllText(PreviousPath)).State == ParseState.Ok) CopyToBackup(PreviousPath, "recovered");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return new SaveResult(SaveState.Failed, e.Message);
            }
            IsBlocked = false;
            _savedText = null;
            var result = Save(value);
            if (!result.IsOk) IsBlocked = true;
            return result;
        }

        /// <summary>개수 제한과 상관없이 계속 보관하는 백업을 만든다.</summary>
        public void KeepPermanentBackup(string name)
        {
            try
            {
                Directory.CreateDirectory(_backupFolder);
                File.Copy(FilePath, Path.Combine(_backupFolder, $"{BaseName}-{name}.json"), true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Log.Error("Cannot create permanent backup", e);
            }
        }

        private string BaseName => Path.GetFileNameWithoutExtension(FilePath);

        private IEnumerable<string> BackupFiles() =>
            Directory.Exists(_backupFolder) ? Directory.GetFiles(_backupFolder, BaseName + "-*.json") : Enumerable.Empty<string>();

        // 저장할 때마다 백업하면 연속 편집 몇 번에 예전 백업이 모두 밀려나므로, 실행할 때마다 한 번만 만든다.
        private void BackupOncePerSession()
        {
            if (_hasSessionBackup || !File.Exists(FilePath)) return;
            Directory.CreateDirectory(_backupFolder);
            string prefix = BaseName + "-auto-";
            string target = Path.Combine(_backupFolder, $"{prefix}{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(FilePath, target, true);
            _hasSessionBackup = true;

            var old = Directory.GetFiles(_backupFolder, prefix + "*.json").OrderByDescending(f => f, StringComparer.Ordinal).Skip(KeepBackups);
            foreach (var file in old) TryDelete(file);
        }

        private string CopyToBackup(string file, string kind)
        {
            Directory.CreateDirectory(_backupFolder);
            string target = Path.Combine(_backupFolder, $"{BaseName}-{kind}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(file, target, true);
            return target;
        }

        private string KeepOtherVersion(out bool isNewer)
        {
            isNewer = false;
            if (_savedText == null) return null;
            string text = ReadWithRetry(FilePath);
            if (string.IsNullOrWhiteSpace(text) || text == _savedText) return null;
            isNewer = _read(text).State == ParseState.NewerSchema;
            return isNewer ? null : CopyToBackup(FilePath, "other");
        }

        private static string ReadWithRetry(string path)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return File.Exists(path) ? File.ReadAllText(path) : null;
                }
                catch (IOException) when (attempt < 5)
                {
                    // 백업/동기화 프로그램이 잠시 잠근 경우
                    Thread.Sleep(150);
                }
            }
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}

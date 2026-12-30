using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using GTLauncher.Core;
using GTLauncher.Core.Import;
using GTLauncher.Core.Launch;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Settings;
using GTLauncher.Core.Storage;
using GTLauncher.UI.Capture;
using GTLauncher.UI.Dialogs;
using GTLauncher.UI.Launcher;
using GTLauncher.Windows.Capture;
using GTLauncher.Windows.Shell;

namespace GTLauncher.UI
{
    public sealed record MenuEntry(string Text, Action Run = null, string Gesture = null, IReadOnlyList<MenuEntry> Children = null);

    /// <summary>프로그램의 중심. 데이터를 보관하고, 창과 기능을 연결한다.</summary>
    public sealed class AppHost : IDisposable
    {
        private readonly DataFolder _data = DataFolder.Resolve(App.ExeFolder, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), App.Profile);
        private readonly DocumentStore<LayoutDocument> _layoutStore;
        private readonly DocumentStore<AppSettings> _settingsStore;
        private readonly HashSet<Guid> _launching = new HashSet<Guid>();
        private HotkeyService _hotkeys;
        private TrayIcon _tray;
        private SettingsWindow _settingsWindow;
        private bool _isExiting, _isPreparingExit;

        public AppHost()
        {
            Log.Start(_data.Logs);
            if (_data.Unused != null) Log.Info($"Using {_data.Path}. The older folder {_data.Unused} is not used any more.");
            _layoutStore = new DocumentStore<LayoutDocument>(_data.LayoutFile, _data.Backups, LayoutJson.Read, LayoutJson.Write);
            _settingsStore = new DocumentStore<AppSettings>(_data.SettingsFile, _data.Backups, SettingsJson.Read, SettingsJson.Write);
            Images = new ImageStore(_data.Images);
            Pictures = new PictureCache(Images);
            FFmpeg = new FFmpegTool(Path.Combine(App.ExeFolder, "Tools"), Path.Combine(_data.Path, "tools"));
        }

        public LayoutDocument Document { get; private set; }
        public AppSettings Settings { get; private set; } = new AppSettings();
        public ImageStore Images { get; }
        public PictureCache Pictures { get; }
        public FFmpegTool FFmpeg { get; }
        public LauncherWindow Launcher { get; private set; }
        public CaptureController Capture { get; private set; }
        public UpdateController Updates { get; private set; }
        public bool IsStarted { get; private set; }
        public string DataPath => _data.Path;

        public bool Start()
        {
            IReadOnlyList<ImportIssue> importIssues = null;
            bool settingsProblem = LoadSettings();
            Text.SetLanguage(Settings.General.Language);
            Theme.Apply(Settings.General.Theme);
            if (!LoadLayout(out importIssues)) return false;
            Theme.Apply(Settings.General.Theme);

            _hotkeys = new HotkeyService();
            Capture = new CaptureController(this);
            Updates = new UpdateController(this);
            Launcher = new LauncherWindow(this);
            _tray = new TrayIcon(BuildMenu, ShowLauncher);
            _hotkeys.Pressed += OnHotkey;
            Launcher.ContentRendered += (s, e) => OnFirstRender(importIssues, settingsProblem);
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemColorsChanged;
            Launcher.Show();
            return true;
        }

        private bool LoadSettings()
        {
            var loaded = _settingsStore.Load();
            if (loaded.State == LoadState.Ok) Settings = loaded.Value;
            if (loaded.State != LoadState.Damaged) return loaded.State == LoadState.Unreadable || loaded.State == LoadState.NewerSchema;

            Settings = _settingsStore.FindBackup()?.Value ?? new AppSettings();
            _settingsStore.ReplaceUnreadable(Settings);
            return true;
        }

        /// <returns>사용자가 시작하지 않기로 했으면 false</returns>
        private bool LoadLayout(out IReadOnlyList<ImportIssue> importIssues)
        {
            importIssues = null;
            while (true)
            {
                var loaded = _layoutStore.Load();
                switch (loaded.State)
                {
                    case LoadState.Ok:
                        Document = loaded.Value;
                        return true;

                    case LoadState.Missing:
                        return ImportOrCreate(out importIssues);

                    case LoadState.NewerSchema:
                        MessageDialog.Show(null, Text.Get("LayoutNewer", _data.LayoutFile), Text.Get("Exit"));
                        return false;

                    case LoadState.Unreadable:
                        if (MessageDialog.Show(null, Text.Get("LayoutLocked", _data.LayoutFile), Text.Get("Retry"), Text.Get("Exit")) != 0) return false;
                        break;

                    default:
                        return RecoverLayout();
                }
            }
        }

        private bool RecoverLayout()
        {
            var backup = _layoutStore.FindBackup();
            var buttons = new List<string>();
            if (backup != null) buttons.Add(Text.Get("RestoreBackup"));
            buttons.Add(Text.Get("StartEmpty"));
            buttons.Add(Text.Get("Exit"));
            string message = backup == null ? Text.Get("LayoutDamaged", _data.LayoutFile) : Text.Get("LayoutDamagedBackup", _data.LayoutFile, backup.Value.Time.ToString("g"), backup.Value.Value.Pages.Sum(p => p.Tiles.Count));

            int answer = MessageDialog.Show(null, message, buttons.ToArray());
            if (answer == buttons.Count - 1) return false;
            Document = backup != null && answer == 0 ? backup.Value.Value : LayoutDocument.CreateEmpty(Text.Get("HomePage"));
            Report(_layoutStore.ReplaceUnreadable(Document));
            return true;
        }

        private bool ImportOrCreate(out IReadOnlyList<ImportIssue> issues)
        {
            issues = null;
            while (true)
            {
                try
                {
                    var legacy = LegacyFiles.Find(App.ExeFolder, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                    if (legacy == null)
                    {
                        Document = LayoutDocument.CreateEmpty(Text.Get("HomePage"));
                        return Report(_layoutStore.Save(Document)) | true;
                    }

                    Log.Info("Importing 2.x settings from " + legacy.Folder);
                    var result = LegacyImporter.Import(legacy, Images.Add, Text.Get("HomePage"), Text.Get("RecoveredPage"));
                    Document = result.Layout;
                    // 레이아웃 파일이 생기면 다시 가져오지 않으므로 설정을 먼저 저장한다.
                    if (!File.Exists(_data.SettingsFile) && !_settingsStore.IsBlocked)
                    {
                        Settings = result.Settings;
                        Report(_settingsStore.Save(Settings));
                    }
                    if (App.Profile == "") StartupEntry.Set(App.ExePath, result.RunOnStartup);
                    if (Report(_layoutStore.Save(Document))) _layoutStore.KeepPermanentBackup("imported-2x");
                    issues = result.Issues;
                    return true;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Log.Error("Import failed", e);
                    if (MessageDialog.Show(null, Text.Get("ImportFailed", e.Message), Text.Get("Retry"), Text.Get("Exit")) != 0) return false;
                }
            }
        }

        private void OnFirstRender(IReadOnlyList<ImportIssue> importIssues, bool settingsProblem)
        {
            if (IsStarted) return;
            IsStarted = true;
            UpdateController.MarkHealthy();

            var failed = _hotkeys.Apply(ActiveHotkeys());
            if (importIssues != null) MessageDialog.Show(Launcher, DescribeImport(importIssues), Text.Get("Ok"));
            if (_data.MovedFrom != null) MessageDialog.Show(Launcher, Text.Get("DataMoved", _data.MovedFrom, _data.Path), Text.Get("Ok"));
            if (settingsProblem) MessageDialog.Show(Launcher, Text.Get(_settingsStore.IsBlocked ? "SettingsLocked" : "SettingsDamaged", _data.SettingsFile), Text.Get("Ok"));
            if (failed.Count > 0) ToastWindow.ShowMessage(Text.Get("HotkeysInUse", string.Join(", ", failed.Select(c => $"{CommandName(c)} ({Settings.Hotkeys[c]})"))));

            Launcher.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action) (() =>
            {
                LegacyCleanup.Run(App.ExeFolder);
                RemoveUnusedImages();
                Updates.Start();
            }));
        }

        private string DescribeImport(IReadOnlyList<ImportIssue> issues)
        {
            var text = new StringBuilder(Text.Get("ImportDone", Document.Pages.Count, Document.Pages.Sum(p => p.Tiles.Count)));
            if (issues.Count == 0) return text.ToString();

            var lines = issues.Select(i => "• " + Text.Get("Import" + i.Kind, i.Detail)).ToList();
            text.AppendLine().AppendLine().AppendLine(Text.Get("ImportIssues"));
            foreach (var line in lines.Take(8)) text.AppendLine(line);
            if (lines.Count > 8) text.AppendLine(Text.Get("ImportMore", lines.Count - 8));
            try
            {
                string report = Path.Combine(_data.Path, "import-report.txt");
                File.WriteAllLines(report, lines);
                text.AppendLine().Append(Text.Get("ImportReport", report));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Log.Error("Cannot write import report", e);
            }
            return text.ToString();
        }

        private void RemoveUnusedImages()
        {
            try
            {
                var files = Directory.GetFiles(_data.Path, "layout.json*").Concat(Directory.Exists(_data.Backups) ? Directory.GetFiles(_data.Backups, "layout-*.json") : new string[0]);
                Images.RemoveUnused(files.Select(File.ReadAllText).ToList());
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // 하나라도 읽지 못하면 쓰는 그림을 지울 수 있으므로 정리하지 않는다.
                Log.Error("Image cleanup skipped", e);
            }
        }

        // ---------------------------------------------------------------- 저장

        public bool SaveLayout(LayoutDocument doc)
        {
            if (!Report(_layoutStore.Save(doc))) return false;
            Document = doc;
            Pictures.KeepOnly(new HashSet<string>(doc.Pages.SelectMany(p => p.Tiles).Where(t => t.Image != null).Select(t => t.Image.FileName)));
            Launcher?.ShowDocument();
            return true;
        }

        /// <summary>설정을 저장하고 바로 적용한다.</summary>
        /// <returns>저장했으면 true</returns>
        public bool ApplySettings(AppSettings settings, out IReadOnlyList<AppCommand> unavailableHotkeys)
        {
            unavailableHotkeys = new AppCommand[0];
            if (!Report(_settingsStore.Save(settings))) return false;

            Settings = settings;
            Text.SetLanguage(settings.General.Language);
            Theme.Apply(settings.General.Theme);
            unavailableHotkeys = _hotkeys.Apply(ActiveHotkeys());
            Launcher.ApplySettings();
            if (_settingsWindow != null) _settingsWindow.Topmost = Settings.Launcher.AlwaysOnTop;
            return true;
        }

        /// <summary>화면 동작 중 바뀐 작은 설정(펜 색 등)을 저장한다. 실패해도 사용자를 방해하지 않는다.</summary>
        public void RememberCapture(CaptureSettings capture)
        {
            Settings = Settings with { Capture = capture };
            _settingsStore.Save(Settings);
        }

        private bool Report(SaveResult result)
        {
            if (result.OtherVersion != null) MessageDialog.Show(Launcher, Text.Get("SavedOverOther", result.OtherVersion), Text.Get("Ok"));
            if (result.IsOk) return true;
            string reason = result.State == SaveState.Blocked ? Text.Get("SaveBlocked") : result.Error;
            MessageDialog.Show(Launcher, Text.Get("SaveFailed", _data.Path, reason), Text.Get("Ok"));
            return false;
        }

        public (LayoutDocument Document, DateTime Time)? FindLayoutBackup() => _layoutStore.FindBackup();

        // ---------------------------------------------------------------- 단축키와 메뉴

        // 녹화 시작/중지 단축키는 녹화 창이 열려 있을 때만 등록해, 평소에 다른 프로그램의 키를 가로채지 않는다.
        private IEnumerable<KeyValuePair<AppCommand, HotkeyGesture>> ActiveHotkeys() =>
            Settings.Hotkeys.Where(h => Capture.IsRecorderOpen || (h.Key != AppCommand.RecordStart && h.Key != AppCommand.RecordStop));

        public void RefreshHotkeys()
        {
            var failed = _hotkeys.Apply(ActiveHotkeys());
            foreach (var command in failed) Log.Info($"Hotkey not available: {command} {Settings.Hotkeys[command]}");
        }

        public HotkeyService Hotkeys => _hotkeys;

        public static string CommandName(AppCommand command) => Text.Get("Command" + command);

        private void OnHotkey(AppCommand command)
        {
            if (command == AppCommand.ToggleLauncher) ToggleLauncher();
            else Capture.Execute(command, false);
        }

        public IReadOnlyList<MenuEntry> BuildMenu()
        {
            string Gesture(AppCommand c) => Settings.Hotkeys.TryGetValue(c, out var g) ? g.ToString() : null;
            MenuEntry Command(AppCommand c) => new MenuEntry(CommandName(c), () => Capture.Execute(c, true), Gesture(c));

            return new[]
            {
                new MenuEntry(Text.Get(Launcher.IsShown ? "HideLauncher" : "ShowLauncher"), Launcher.IsShown && !Launcher.CanConceal ? (Action) null : ToggleVisible, Gesture(AppCommand.ToggleLauncher)),
                // 연결한 타일이 없는 페이지에도 갈 수 있게 한다.
                new MenuEntry(Text.Get("Pages"), Children: Document.Pages.Select(p => new MenuEntry(p.Name, Launcher.IsEditing || p.Id == Launcher.CurrentPageId ? null : (Action) (() => { ShowLauncher(); Launcher.GoTo(p.Id); }))).ToList()),
                new MenuEntry(Text.Get("EditLayout"), () => { ShowLauncher(); Launcher.BeginEdit(null); }, "Ctrl+E"),
                null,
                new MenuEntry(Text.Get("MenuCapture"), Children: new[]
                {
                    Command(AppCommand.CaptureFullScreen), Command(AppCommand.CaptureActiveWindow), Command(AppCommand.CaptureRegion), null,
                    new MenuEntry(Text.Get("OpenCaptureFolder"), () => Capture.OpenFolder(false))
                }),
                new MenuEntry(Text.Get("MenuRecord"), Children: new[]
                {
                    Command(AppCommand.RecordGif), Command(AppCommand.RecordVideo), null,
                    new MenuEntry(Text.Get("OpenRecordFolder"), () => Capture.OpenFolder(true))
                }),
                null,
                new MenuEntry(Text.Get("MenuSettings"), ShowSettings),
                new MenuEntry(Text.Get("MenuUpdate"), Updates.CheckNow),
                new MenuEntry(Text.Get("MenuAbout"), () => new AboutWindow().ShowDialog(OwnerOrNull)),
                null,
                new MenuEntry(Text.Get("Exit"), Exit)
            };
        }

        /// <summary>대화 상자의 부모 창. 런처가 숨겨져 있으면 부모 없이 띄운다.</summary>
        public Window OwnerOrNull => Launcher != null && Launcher.IsShown ? Launcher : null;

        public void ShowSettings()
        {
            if (_settingsWindow != null)
            {
                _settingsWindow.WindowState = WindowState.Normal;
                _settingsWindow.Activate();
                return;
            }
            // 런처를 부모로 두면 런처를 최소화할 때 함께 사라진다. 대신 항상 위에 있는 런처에 가려지지 않게 한다.
            _settingsWindow = new SettingsWindow(this) { Topmost = Settings.Launcher.AlwaysOnTop };
            _settingsWindow.Closed += (s, e) => _settingsWindow = null;
            _settingsWindow.Show();
        }

        // ---------------------------------------------------------------- 런처 표시와 실행

        public void ShowLauncher()
        {
            if (Launcher == null) return;
            Launcher.Show();
            Launcher.BringToFront();
        }

        private void ToggleVisible()
        {
            if (Launcher.IsShown) Launcher.Conceal();
            else ShowLauncher();
        }

        /// <summary>단축키 동작: 가려져 있으면 앞으로 가져오고, 이미 앞에 있으면 숨긴다.</summary>
        private void ToggleLauncher()
        {
            if (Launcher.IsShown && Launcher.IsForeground && Launcher.CanConceal) Launcher.Conceal();
            else
            {
                ShowLauncher();
                Launcher.BeginSearch();
            }
        }

        public async void Launch(Tile tile, bool forceAdmin = false)
        {
            // 두 번 누르거나 실행이 느릴 때 같은 프로그램이 여러 번 뜨지 않게 한다.
            if (!(tile.Action is OpenTarget open) || !_launching.Add(tile.Id)) return;
            try
            {
                if (forceAdmin) open = open with { RunAsAdmin = true };
                var result = await StaTask.Run(() => ShellService.Launch(open));
                if (result.State == LaunchState.Started)
                {
                    if (Settings.Launcher.HideAfterLaunch && Launcher.CanConceal) Launcher.Conceal();
                    await Task.Delay(400);
                }
                else if (result.State != LaunchState.Cancelled)
                {
                    Log.Error($"Launch failed: {result.Target} ({result.Error})");
                    string message = result.State == LaunchState.NotFound ? Text.Get("LaunchNotFound", result.Target) : Text.Get("LaunchFailed", result.Target, result.Error);
                    if (MessageDialog.Show(Launcher, message, Text.Get("EditTile"), Text.Get("Close")) == 0)
                    {
                        ShowLauncher();
                        Launcher.BeginEdit(tile.Id);
                    }
                }
            }
            finally
            {
                _launching.Remove(tile.Id);
            }
        }

        /// <summary>끌어다 놓은 파일이나 주소로 타일을 만든다.</summary>
        public IReadOnlyList<Tile> CreateTiles(IEnumerable<string> targets, Page page, CanvasSize canvas, int x, int y)
        {
            const int width = 80, height = 70;
            var result = new List<Tile>();
            foreach (var target in targets)
            {
                var open = TargetResolver.IsUri(target) ? new OpenTarget(target) : ShellService.CreateTarget(target);
                var icon = TargetResolver.IsUri(target) ? null : ShellService.GetIconPng(target);
                string image = icon == null ? null : Images.Add(icon);
                var tile = new Tile
                {
                    Id = Guid.NewGuid(),
                    Label = TargetResolver.SuggestLabel(target),
                    Bounds = LayoutEdits.FindFreeSpot(page, canvas, width, height, x - width / 2, y - height / 2),
                    Image = image == null ? null : new TileImage(image, ImagePlacement.IconTop),
                    Action = open
                };
                page = page with { Tiles = page.Tiles.Concat(new[] { tile }).ToArray() };
                result.Add(tile);
            }
            return result;
        }

        // ---------------------------------------------------------------- 종료

        public void Exit()
        {
            if (!_isExiting && PrepareExit()) ExitNow();
        }

        /// <summary>묻지 않고 끝낸다. PrepareExit로 확인한 다음에만 부른다.</summary>
        public void ExitNow()
        {
            _isExiting = true;
            Application.Current.Shutdown();
        }

        /// <summary>저장하지 않은 내용을 정리한다. 종료를 시작한 뒤에는 창이 닫히는 것을 막을 수 없어 먼저 묻는다.</summary>
        /// <returns>사용자가 취소했으면 false</returns>
        public bool PrepareExit()
        {
            // 저장할지 묻는 동안에도 알림 영역 메뉴는 열리므로 두 번 진행하지 않게 한다.
            if (_isPreparingExit) return false;
            _isPreparingExit = true;
            try { return EndWork(); }
            finally { _isPreparingExit = false; }
        }

        private bool EndWork()
        {
            if (!Launcher.TryEndEdit()) return false;
            // 여기서 취소하면 그림 편집 창이 그대로 남도록 먼저 묻는다.
            if (Capture.IsRecording && MessageDialog.Show(OwnerOrNull, Text.Get("ExitWhileRecording"), Text.Get("Exit"), Text.Get("Cancel")) != 0) return false;
            foreach (var editor in Application.Current.Windows.OfType<ImageEditorWindow>().ToList())
            {
                // 닫은 직후에는 IsLoaded가 아직 true라서 이벤트로 확인한다.
                bool isClosed = false;
                editor.Closed += (s, e) => isClosed = true;
                // 이미 저장할지 묻고 있는 창은 다시 닫을 수 없다. 그 질문에 먼저 답하게 한다.
                if (editor.IsAsking) return false;
                editor.Close();
                if (!isClosed) return false;
            }
            return true;
        }

        /// <summary>Windows가 종료될 때 편집하던 내용을 잃지 않게 저장한다. 이전 상태는 백업에 남는다.</summary>
        public void SaveEditOnShutdown()
        {
            var edited = Launcher?.EditedDocument;
            if (edited != null) _layoutStore.Save(edited);
        }

        // 고대비를 켜거나 끄면 바로 반영한다. 항상 떠 있는 창이라 다시 실행할 일이 거의 없다.
        private void OnSystemColorsChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (e.Category != Microsoft.Win32.UserPreferenceCategory.Accessibility && e.Category != Microsoft.Win32.UserPreferenceCategory.Color) return;
            Launcher.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action) (() => Theme.Apply(Settings.General.Theme)));
        }

        public void Dispose()
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemColorsChanged;
            Capture?.Dispose();
            _hotkeys?.Dispose();
            _tray?.Dispose();
        }
    }
}

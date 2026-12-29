using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using GTLauncher.Core.Layout;
using GTLauncher.Core.Settings;
using GTLauncher.UI.Controls;
using GTLauncher.Windows.Shell;
using DockPosition = GTLauncher.Core.Layout.DockPosition;
using Forms = System.Windows.Forms;

namespace GTLauncher.UI.Dialogs
{
    /// <summary>설정 창. 확인이나 적용을 누르기 전에는 아무것도 바뀌지 않는다.</summary>
    public partial class SettingsWindow : DialogWindow
    {
        private readonly AppHost _host;
        private readonly Dictionary<AppCommand, HotkeyBox> _hotkeys = new Dictionary<AppCommand, HotkeyBox>();
        private readonly Dictionary<AppCommand, TextBlock> _hotkeyNotes = new Dictionary<AppCommand, TextBlock>();

        public SettingsWindow(AppHost host)
        {
            _host = host;
            InitializeComponent();
            foreach (var format in CaptureSettings.Formats) FormatBox.Items.Add(new ComboBoxItem { Content = format.ToUpperInvariant(), Tag = format });
            CreateHotkeyRows();
            Load(host.Settings);
            LoadAudioDevices();
            CheckHotkeys();
            Closed += (s, e) => host.Hotkeys.IsSuspended = false;
        }

        private void Load(AppSettings s)
        {
            StartupBox.IsChecked = StartupEntry.IsEnabled(App.ExePath);
            StartupBox.IsEnabled = App.Profile == "";
            UpdateBox.IsChecked = s.General.AutoUpdate;
            ThemeBox.SelectedIndex = (int) s.General.Theme;
            LanguageBox.SelectedItem = LanguageBox.Items.Cast<ComboBoxItem>().First(i => (string) i.Tag == s.General.Language);
            DataPathText.Text = _host.DataPath;
            RestoreButton.IsEnabled = _host.FindLayoutBackup() != null;

            DockPicker.Index = (int) s.Launcher.Dock;
            MonitorBox.Items.Add(new ComboBoxItem { Content = Text.Get("MonitorPrimary") });
            foreach (var m in Monitors.All())
            {
                string name = m.Name.Replace(@"\\.\DISPLAY", "");
                MonitorBox.Items.Add(new ComboBoxItem { Content = Text.Get("MonitorItem", name, m.Bounds.Width, m.Bounds.Height, m.Dpi * 100 / 96), Tag = m.Name });
            }
            var monitor = MonitorBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string) i.Tag == s.Launcher.Monitor);
            if (monitor == null)
            {
                // 지금 연결되지 않은 모니터를 골라 둔 설정을 지우지 않는다.
                monitor = new ComboBoxItem { Content = Text.Get("MonitorMissing", s.Launcher.Monitor.Replace(@"\\.\DISPLAY", "")), Tag = s.Launcher.Monitor };
                MonitorBox.Items.Add(monitor);
            }
            MonitorBox.SelectedItem = monitor;
            AdjustBox.Value = s.Launcher.CellAdjust;
            TopmostBox.IsChecked = s.Launcher.AlwaysOnTop;
            HideBox.IsChecked = s.Launcher.HideAfterLaunch;

            FormatBox.SelectedItem = FormatBox.Items.Cast<ComboBoxItem>().First(i => (string) i.Tag == s.Capture.Format);
            DelayBox.Value = s.Capture.DelaySeconds;
            FullScreenBox.SelectedIndex = (int) s.Capture.FullScreen;
            ImageFolderBox.Text = s.Capture.ImageFolder ?? Capture.CaptureController.DefaultFolder;
            RecordFolderBox.Text = s.Capture.RecordFolder ?? Capture.CaptureController.DefaultFolder;
            GifFpsBox.Value = s.Capture.GifFps;
            VideoFpsBox.Value = s.Capture.VideoFps;
            foreach (var h in _hotkeys) h.Value.Gesture = s.Hotkeys.TryGetValue(h.Key, out var g) ? g : (HotkeyGesture?) null;
        }

        private async void LoadAudioDevices()
        {
            string selected = _host.Settings.Capture.AudioDevice;
            AudioBox.Items.Add(new ComboBoxItem { Content = Text.Get("AudioNone") });
            if (selected != null) AudioBox.Items.Add(new ComboBoxItem { Content = selected, Tag = selected });
            AudioBox.SelectedIndex = AudioBox.Items.Count - 1;
            AudioHint.Visibility = _host.FFmpeg.ExePath == null ? Visibility.Visible : Visibility.Collapsed;
            if (_host.FFmpeg.ExePath == null) return;

            foreach (var device in await _host.FFmpeg.ListAudioDevicesAsync())
            {
                if (device != selected) AudioBox.Items.Add(new ComboBoxItem { Content = device, Tag = device });
            }
        }

        private void CreateHotkeyRows()
        {
            foreach (AppCommand command in Enum.GetValues(typeof(AppCommand)))
            {
                var box = new HotkeyBox { Width = 190, Service = _host.Hotkeys };
                var note = new TextBlock { FontSize = 12, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
                note.SetResourceReference(TextBlock.ForegroundProperty, "Error");
                AutomationProperties.SetName(box, AppHost.CommandName(command));
                box.GestureChanged += CheckHotkeys;
                box.Rejected += () => ShowNote(command, Text.Get("HotkeyNotAllowed"));

                DockPanel.SetDock(box, Dock.Right);
                HotkeyRows.Children.Add(new DockPanel { Margin = new Thickness(0, 5, 0, 0), Children = { box, new TextBlock { Text = AppHost.CommandName(command), VerticalAlignment = VerticalAlignment.Center } } });
                HotkeyRows.Children.Add(note);
                _hotkeys[command] = box;
                _hotkeyNotes[command] = note;
            }
        }

        private void ShowNote(AppCommand command, string text)
        {
            _hotkeyNotes[command].Text = text ?? "";
            _hotkeyNotes[command].Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <returns>서로 겹치는 단축키가 없으면 true</returns>
        private bool FindDuplicates()
        {
            bool ok = true;
            foreach (var item in _hotkeys)
            {
                var same = _hotkeys.Where(o => o.Key != item.Key && o.Value.Gesture != null && o.Value.Gesture == item.Value.Gesture).Select(o => (AppCommand?) o.Key).FirstOrDefault();
                ShowNote(item.Key, same == null ? null : Text.Get("HotkeyDuplicate", AppHost.CommandName(same.Value)));
                ok &= same == null;
            }
            return ok;
        }

        private void CheckHotkeys()
        {
            FindDuplicates();
            foreach (var item in _hotkeys)
            {
                if (_hotkeyNotes[item.Key].Visibility == Visibility.Visible || !(item.Value.Gesture is HotkeyGesture gesture)) continue;
                if (!_host.Hotkeys.IsAvailable(gesture)) ShowNote(item.Key, Text.Get("HotkeyUsed"));
            }
        }

        private AppSettings Read()
        {
            var s = _host.Settings;
            return new AppSettings
            {
                General = new GeneralSettings
                {
                    AutoUpdate = UpdateBox.IsChecked == true,
                    Theme = (AppTheme) ThemeBox.SelectedIndex,
                    Language = (string) ((ComboBoxItem) LanguageBox.SelectedItem).Tag
                },
                Launcher = new LauncherSettings
                {
                    Dock = (DockPosition) DockPicker.Index,
                    Monitor = (string) ((ComboBoxItem) MonitorBox.SelectedItem).Tag,
                    CellAdjust = (int) (AdjustBox.Value ?? 0),
                    AlwaysOnTop = TopmostBox.IsChecked == true,
                    HideAfterLaunch = HideBox.IsChecked == true
                },
                Capture = s.Capture with
                {
                    Format = (string) ((ComboBoxItem) FormatBox.SelectedItem).Tag,
                    DelaySeconds = (int) (DelayBox.Value ?? 0),
                    FullScreen = (FullScreenMode) FullScreenBox.SelectedIndex,
                    ImageFolder = ReadFolder(ImageFolderBox),
                    RecordFolder = ReadFolder(RecordFolderBox),
                    GifFps = (int) (GifFpsBox.Value ?? s.Capture.GifFps),
                    VideoFps = (int) (VideoFpsBox.Value ?? s.Capture.VideoFps),
                    AudioDevice = (string) ((ComboBoxItem) AudioBox.SelectedItem)?.Tag
                },
                Hotkeys = _hotkeys.Where(h => h.Value.Gesture != null).ToDictionary(h => h.Key, h => h.Value.Gesture.Value)
            };
        }

        // 기본 폴더는 저장하지 않아야 프로그램 폴더를 옮겨도 따라간다.
        private static string ReadFolder(TextBox box)
        {
            string folder = box.Text.Trim();
            return folder == "" || string.Equals(folder, Capture.CaptureController.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? null : folder;
        }

        private bool Apply()
        {
            StatusText.Text = "";
            foreach (var box in new[] { ImageFolderBox, RecordFolderBox })
            {
                string folder = ReadFolder(box);
                if (folder == null || (folder.IndexOfAny(Path.GetInvalidPathChars()) < 0 && folder.IndexOfAny(new[] { '?', '*' }) < 0 && folder.LastIndexOf(':') <= 1 && Path.IsPathRooted(folder))) continue;
                StatusText.Text = Text.Get("FolderInvalid", AutomationProperties.GetName(box));
                return false;
            }
            if (!FindDuplicates())
            {
                StatusText.Text = Text.Get("HotkeyFixDuplicates");
                return false;
            }

            var before = _host.Settings.Hotkeys;
            _host.Hotkeys.IsSuspended = false;
            if (!_host.ApplySettings(Read(), out var unavailable)) return false;
            if (App.Profile == "" && StartupBox.IsChecked != StartupEntry.IsEnabled(App.ExePath) && !StartupEntry.Set(App.ExePath, StartupBox.IsChecked == true))
            {
                StatusText.Text = Text.Get("StartupFailed");
                return false;
            }
            foreach (var command in unavailable) ShowNote(command, Text.Get("HotkeyUsed"));
            // 이번에 새로 고른 단축키가 동작하지 않을 때만 창을 닫지 않고 알려 준다.
            bool isNew = unavailable.Any(c => !before.TryGetValue(c, out var old) || old != _host.Settings.Hotkeys[c]);
            if (isNew) StatusText.Text = Text.Get("HotkeysNotApplied");
            return !isNew;
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            if (Apply()) Close();
        }

        private void OnApply(object sender, RoutedEventArgs e) => Apply();
        private void OnCancel(object sender, RoutedEventArgs e) => Close();
        private void OnOpenData(object sender, RoutedEventArgs e) => ShellService.OpenFolder(_host.DataPath);
        private void OnBrowseImages(object sender, RoutedEventArgs e) => Browse(ImageFolderBox);
        private void OnBrowseRecords(object sender, RoutedEventArgs e) => Browse(RecordFolderBox);

        private static void Browse(TextBox box)
        {
            using (var dialog = new Forms.FolderBrowserDialog { SelectedPath = box.Text })
            {
                if (dialog.ShowDialog() == Forms.DialogResult.OK) box.Text = dialog.SelectedPath;
            }
        }

        private void OnRestore(object sender, RoutedEventArgs e)
        {
            var backup = _host.FindLayoutBackup();
            if (backup == null || _host.Launcher.IsEditing)
            {
                MessageDialog.Show(this, Text.Get(backup == null ? "NoBackup" : "FinishEditing"), Text.Get("Ok"));
                return;
            }
            var (document, time) = backup.Value;
            string message = Text.Get("RestoreConfirm", time.ToString("g"), document.Pages.Sum(p => p.Tiles.Count));
            if (MessageDialog.Show(this, message, Text.Get("RestoreLayout"), Text.Get("Cancel")) == 0) _host.SaveLayout(document);
        }
    }
}

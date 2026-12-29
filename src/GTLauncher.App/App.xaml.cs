using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using GTLauncher.Core;
using GTLauncher.UI.Dialogs;
using GTLauncher.Windows.Shell;

namespace GTLauncher.UI
{
    public partial class App : Application
    {
        private SingleInstance _instance;
        private AppHost _host;

        public static string ExePath { get; } = Assembly.GetExecutingAssembly().Location;
        public static string ExeFolder { get; } = Path.GetDirectoryName(ExePath);

        /// <summary>--profile=이름 으로 실행하면 데이터와 중복 실행 검사를 분리하고, 자동 실행 등록과 업데이트를 하지 않는다.</summary>
        public static string Profile { get; private set; } = "";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // 거의 움직이지 않는 작은 창이라 GPU를 쓸 이유가 없다. 항상 떠 있는 프로그램의 메모리를 크게 줄인다.
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            System.Windows.Forms.Application.EnableVisualStyles();
            const string option = "--profile=";
            string profile = e.Args.FirstOrDefault(a => a.StartsWith(option, StringComparison.OrdinalIgnoreCase))?.Substring(option.Length) ?? "";
            Profile = new string(profile.Where(char.IsLetterOrDigit).ToArray());

            if (Profile == "" && UpdateController.RecoverInterrupted())
            {
                Shutdown();
                return;
            }
            if (Profile == "" && CompatibilityFlag.Remove(ExePath))
            {
                // 일부러 끝내는 것이므로 업데이터가 실행 실패로 보고 되돌리지 않게 한다.
                UpdateController.MarkHealthy();
                CompatibilityFlag.Restart(ExePath, "");
                Shutdown();
                return;
            }

            Text.SetLanguage(null);
            Theme.Apply(Core.Settings.AppTheme.Dark);
            _instance = SingleInstance.TryStart(Profile, () => Dispatcher.BeginInvoke((Action) (() => _host?.ShowLauncher())), out bool noWindowShown);
            if (_instance == null)
            {
                UpdateController.MarkHealthy();
                if (noWindowShown) MessageDialog.Show(null, Text.Get("AlreadyRunning"), Text.Get("Ok"));
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (s, x) =>
            {
                x.Handled = true;
                OnUnexpectedError(x.Exception);
            };
            // 녹화 창처럼 WinForms로 만든 창의 오류도 같은 방식으로 처리한다.
            System.Windows.Forms.Application.ThreadException += (s, x) => OnUnexpectedError(x.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, x) => Log.Error("Fatal", x.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (s, x) => Log.Error("Task", x.Exception);

            _host = new AppHost();
            if (!_host.Start())
            {
                UpdateController.MarkHealthy();
                Shutdown();
            }
        }

        private void OnUnexpectedError(Exception e)
        {
            Log.Error("Unhandled", e);
            MessageDialog.Show(null, Text.Get("UnexpectedError", e.Message), Text.Get("Ok"));
            // 첫 화면도 띄우지 못했으면 보이지 않는 프로그램으로 남지 않게 끝낸다.
            if (_host == null || !_host.IsStarted) Shutdown(1);
        }

        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            base.OnSessionEnding(e);
            _host?.SaveEditOnShutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _host?.Dispose();
            _instance?.Dispose();
            base.OnExit(e);
        }
    }
}

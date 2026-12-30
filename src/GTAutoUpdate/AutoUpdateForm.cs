using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GTAutoUpdate
{
    public partial class AutoUpdateForm : Form
    {
        private string _url;
        private string _savePath;
        private WebClient _wc;

        #region Constructor
        public AutoUpdateForm(string url, string savePath)
        {
            InitializeComponent();

            _url = url;
            _savePath = savePath;

            string fileName = Path.GetFileName(savePath);
            label_title.Text = string.Format(label_title.Text, fileName);

            label_bytes.Tag = label_bytes.Text;
            string title = string.Format(label_bytes.Tag as string, 0, 0);
            label_bytes.Text = title;

            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
        }
        #endregion

        #region Control Event
        private async void AutoUpdateForm_Shown(object sender, EventArgs e)
        {
            if (_url == "RESTART")
            {
                // GTLauncher 종료 대기
                await Task.Delay(500);

                StartApplication();
                return;
            }

            WindowState = FormWindowState.Normal;
            ShowInTaskbar = true;
            StartDownload();
        }

        private void button_cancel_Click(object sender, EventArgs e)
        {
            if (_wc != null)
            {
                _wc.CancelAsync();
            }
            else
            {
                Application.Exit();
            }
        }
        #endregion

        #region Private Method
        private void StartDownload()
        {
            using (_wc = new WebClient())
            {
                _wc.DownloadFileCompleted += delegate (object sender, AsyncCompletedEventArgs e)
                {
                    _wc = null;
                    if (e.Cancelled)
                    {
                        try { File.Delete(_savePath); } catch { }
                        MessageBox.Show("Download cancelled.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        StartApplication();
                        return;
                    }
                    if (e.Error != null)
                    {
                        try { File.Delete(_savePath); } catch { }
                        MessageBox.Show("Download failed.\r\n" + e.Error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        StartApplication();
                        return;
                    }

                    try
                    {
                        AppendLog("Download completed.");

                        // 런처가 파일을 사용 중이면 일부만 교체되므로, 종료를 확인한 뒤 압축을 푼다.
                        AppendLog("Wait for GTLauncher to exit.");
                        if (!WaitForLauncherExit(15000))
                        {
                            MessageBox.Show("GTLauncher is still running.\r\nClose it and try the update again.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                            try { File.Delete(_savePath); } catch { }
                            Application.Exit();
                            return;
                        }

                        AppendLog("Start extract zip file.");
                        StartExtract();
                        AppendLog("Extract completed.");
                        Thread.Sleep(1000);

                        AppendLog("Start Application.");
                        StartApplication();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Update failed.\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        StartApplication();
                    }
                };
                _wc.DownloadProgressChanged += delegate (object sender, DownloadProgressChangedEventArgs e)
                {
                    string title = string.Format(label_bytes.Tag as string, e.BytesReceived, e.TotalBytesToReceive);
                    label_bytes.Text = title;
                    label_per.Text = string.Format("{0}%", e.ProgressPercentage);

                    progressBar.Value = e.ProgressPercentage;
                    if (e.ProgressPercentage > 0)
                    {
                        progressBar.Value = e.ProgressPercentage - 1;
                        progressBar.Value += 1;
                    }

                    AppendLog(string.Format("Downloaded {0}% ({1} of {2})", e.ProgressPercentage, e.BytesReceived, e.TotalBytesToReceive));
                };

                try
                {
                    if (_url.StartsWith("https://"))
                    {
                        ServicePointManager.Expect100Continue = true;
                        // TLS 1.2 이상만 사용하고 인증서 검증은 우회하지 않는다.
                        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    }
                    _wc.DownloadFileAsync(new Uri(_url), _savePath);
                    AppendLog("Start download file.");
                }
                catch (Exception e)
                {
                    MessageBox.Show(e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    StartApplication();
                }
            }
        }

        private void StartExtract()
        {
            if (!File.Exists(_savePath)) return;

            string dirPath = Path.GetDirectoryName(_savePath);
            // Zip Slip(경로 순회) 방어를 위한 대상 폴더 기준 경로
            string destRoot = Path.GetFullPath(dirPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar);
            using (ZipArchive archive = ZipFile.OpenRead(_savePath))
            {
                string rootFolder = FindCommonRootFolder(archive);

                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string relativePath = entry.FullName.StartsWith(rootFolder) ? entry.FullName.Substring(rootFolder.Length).TrimStart('/') : entry.FullName;
                    string targetPath = Path.Combine(dirPath, relativePath);
                    if (entry.Name == "")
                    {
                        if (IsUnsafePath(targetPath, destRoot))
                        {
                            AppendLog(string.Format("Skip unsafe entry '{0}'.", entry.FullName));
                            continue;
                        }
                        Directory.CreateDirectory(targetPath);
                        continue;
                    }

                    if (entry.Name == "GTAutoUpdate.exe")
                    {
                        targetPath += ".update.tmp";
                    }

                    // 압축 엔트리가 대상 폴더 밖을 가리키면 건너뛴다.
                    if (IsUnsafePath(targetPath, destRoot))
                    {
                        AppendLog(string.Format("Skip unsafe entry '{0}'.", entry.FullName));
                        continue;
                    }

                    // 상위 폴더 엔트리가 없어도 안전하게 추출되도록 보장
                    Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
                    entry.ExtractToFile(targetPath, true);
                    AppendLog(string.Format("Extract to '{0}'.", entry.Name));
                }
            }

            try { File.Delete(_savePath); } catch { }
        }

        private void StartApplication()
        {
            // 재시작 요청("RESTART" "None")에는 경로가 없으므로 업데이터가 있는 폴더를 사용한다.
            string dirPath = Path.GetDirectoryName(_savePath);
            if (string.IsNullOrEmpty(dirPath)) dirPath = Application.StartupPath;
            string filePath = Path.Combine(dirPath, "GTLauncher.exe");

            try
            {
                Process.Start(filePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            Application.Exit();
        }

        // 같은 폴더에서 실행 중인 런처가 종료될 때까지 기다린다.
        private bool WaitForLauncherExit(int timeout)
        {
            string launcherPath = Path.Combine(Path.GetDirectoryName(_savePath), "GTLauncher.exe");
            var watch = Stopwatch.StartNew();
            foreach (var proc in Process.GetProcessesByName("GTLauncher"))
            {
                using (proc)
                {
                    try
                    {
                        if (!string.Equals(proc.MainModule.FileName, launcherPath, StringComparison.OrdinalIgnoreCase)) continue;

                        int remain = Math.Max(0, timeout - (int) watch.ElapsedMilliseconds);
                        if (!proc.WaitForExit(remain)) return false;
                    }
                    catch (Exception)
                    {
                        // 확인하는 사이 종료되었거나 접근할 수 없는 프로세스는 건너뛴다.
                    }
                }
            }
            return true;
        }

        // 추출 대상 경로가 지정한 루트 폴더 밖(경로 순회)인지 검사한다.
        private bool IsUnsafePath(string targetPath, string destRoot)
        {
            string fullTarget = Path.GetFullPath(targetPath);
            return !fullTarget.StartsWith(destRoot, StringComparison.OrdinalIgnoreCase);
        }

        // 모든 항목이 하나의 폴더 안에 들어 있을 때만 그 폴더를 제거 대상으로 본다.
        // 루트에 파일이 있는데 폴더가 하나뿐인 경우(ko/)를 감싸는 폴더로 오인하면 안 된다.
        private string FindCommonRootFolder(ZipArchive archive)
        {
            if (archive.Entries.Any(e => !e.FullName.Contains("/") && !e.FullName.Contains("\\"))) return "";

            var rootFolders = archive.Entries
                .Where(e => e.FullName.Contains("/") || e.FullName.Contains("\\"))
                .Select(e => e.FullName.Split(new char[] { '/', '\\' })[0])
                .Distinct()
                .ToList();

            return rootFolders.Count == 1 ? rootFolders[0] + "/" : "";
        }

        private void AppendLog(string log)
        {
            Invoke((MethodInvoker) delegate ()
            {
                richTextBox_log.AppendText(log + "\r\n");
                richTextBox_log.SelectionStart = richTextBox_log.Text.Length;
                richTextBox_log.ScrollToCaret();
            });
        }
        #endregion
    }
}
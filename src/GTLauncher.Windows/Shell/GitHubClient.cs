using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using GTLauncher.Core;
using GTLauncher.Core.Update;

namespace GTLauncher.Windows.Shell
{
    public sealed class GitHubClient
    {
        private static readonly HttpClient Http = CreateClient();

        /// <summary>최신 릴리스 정보. 연결하지 못하면 HttpRequestException, 해석할 수 없으면 null</summary>
        public Task<string> GetLatestReleaseJsonAsync(string repository) => GetTextAsync($"https://api.github.com/repos/vip00112/{repository}/releases/latest", CancellationToken.None);

        public async Task<string> GetTextAsync(string url, CancellationToken cancel)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                try
                {
                    using (var response = await GetAsync(url, timeout.Token).ConfigureAwait(false))
                    using (timeout.Token.Register(response.Dispose))
                    {
                        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
                // 시간 초과를 사용자의 취소로 오인하지 않게 한다.
                catch (Exception e) when (timeout.IsCancellationRequested) { throw new HttpRequestException("The server did not respond in time", e); }
            }
        }

        public async Task DownloadAsync(string url, string path, IProgress<double> progress, CancellationToken cancel)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try
            {
                using (var response = await GetAsync(url, cancel).ConfigureAwait(false))
                using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    long total = response.Content.Headers.ContentLength ?? 0, done = 0;
                    var buffer = new byte[81920];
                    while (true)
                    {
                        // 연결만 유지된 채 데이터가 오지 않는 경우 영원히 기다리지 않게 한다.
                        int read;
                        using (var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                        using (stall.Token.Register(source.Dispose))
                        {
                            stall.CancelAfter(TimeSpan.FromSeconds(30));
                            try { read = await source.ReadAsync(buffer, 0, buffer.Length, stall.Token).ConfigureAwait(false); }
                            catch (Exception) when (stall.IsCancellationRequested && !cancel.IsCancellationRequested) { throw new IOException("The download stalled"); }
                            catch (Exception) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
                        }
                        if (read == 0) break;
                        await target.WriteAsync(buffer, 0, read, cancel).ConfigureAwait(false);
                        done += read;
                        if (total > 0) progress?.Report((double) done / total);
                    }
                    if (total > 0 && done != total) throw new IOException("The download is incomplete");
                }
            }
            catch
            {
                try { File.Delete(path); }
                catch (IOException e) { Log.Error("Cannot delete partial download", e); }
                throw;
            }
        }

        private static async Task<HttpResponseMessage> GetAsync(string url, CancellationToken cancel)
        {
            var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var status = response.StatusCode;
                response.Dispose();
                throw new HttpRequestException($"HTTP {(int) status}");
            }
            return response;
        }

        private static HttpClient CreateClient()
        {
            // 기존에 켜진 프로토콜(TLS 1.3 등)을 유지하면서 TLS 1.2를 보장한다. 인증서 검증은 우회하지 않는다.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("GTLauncher");
            client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
            return client;
        }
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;

namespace GTLauncher.UI
{
    /// <summary>
    /// 셸 기능을 별도 STA 스레드에서 실행한다. 응답이 느린 네트워크 경로를 열 때도 화면이 멈추지 않는다.
    /// </summary>
    internal static class StaTask
    {
        public static Task<T> Run<T>(Func<T> work)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try { completion.SetResult(work()); }
                catch (Exception e) { completion.SetException(e); }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return completion.Task;
        }
    }
}

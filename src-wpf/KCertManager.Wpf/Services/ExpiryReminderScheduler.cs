using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace KCertManager.Wpf.Services
{
    /// <summary>
    /// 앱이 꺼져 있어도 만료 임박/만료 인증서를 점검할 수 있도록
    /// Windows 작업 스케줄러(schtasks.exe)에 일일 알림 작업을 등록/해제합니다.
    /// </summary>
    public static class ExpiryReminderScheduler
    {
        public const string TaskName = "KCertManager_ExpiryReminder";
        public const string DefaultTime = "09:30";

        private static async Task<(bool TimedOut, int ExitCode, string StdOut, string StdErr)> RunSchtasksAsync(
            string[] args,
            int timeoutMs)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                return (false, -1, string.Empty, "작업 스케줄러 프로세스를 실행할 수 없습니다.");
            }

            // 두 스트림을 동시에 비동기로 비워 출력 버퍼 데드락을 방지합니다.
            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();

            using var cts = new CancellationTokenSource(timeoutMs);
            try
            {
                await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch { }
                return (true, -1, string.Empty, "작업 스케줄러 응답 시간이 초과되었습니다.");
            }

            try
            {
                await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch { }

            string stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
            string stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
            return (false, proc.ExitCode, stdout, stderr);
        }

        public static bool IsTaskRegistered()
        {
            try
            {
                return IsTaskRegisteredAsync().GetAwaiter().GetResult();
            }
            catch
            {
                return false;
            }
        }

        public static async Task<bool> IsTaskRegisteredAsync()
        {
            try
            {
                var (timedOut, exitCode, _, _) = await RunSchtasksAsync(
                    new[] { "/Query", "/TN", TaskName },
                    timeoutMs: 5000).ConfigureAwait(false);
                return !timedOut && exitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        public static (bool IsSuccess, string Message) RegisterDailyTask(string timeHHmm = DefaultTime)
        {
            try
            {
                return RegisterDailyTaskAsync(timeHHmm).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                return (false, $"작업 스케줄러 등록 중 오류: {ex.Message}");
            }
        }

        public static async Task<(bool IsSuccess, string Message)> RegisterDailyTaskAsync(string timeHHmm = DefaultTime)
        {
            try
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                {
                    return (false, "현재 실행 파일 경로를 확인할 수 없습니다.");
                }

                string command = $"\"{exePath}\" --check-expiry";
                var (timedOut, exitCode, stdout, stderr) = await RunSchtasksAsync(
                    new[] { "/Create", "/F", "/SC", "DAILY", "/ST", timeHHmm, "/TN", TaskName, "/TR", command },
                    timeoutMs: 7000).ConfigureAwait(false);

                if (timedOut)
                {
                    return (false, "작업 스케줄러 등록 실패: 응답 시간이 초과되었습니다.");
                }

                if (exitCode == 0)
                {
                    return (true, $"매일 {timeHHmm} 자동 만료 점검 알림이 등록되었습니다.");
                }

                string rawDetail = !string.IsNullOrWhiteSpace(stderr) ? stderr.Trim() : stdout.Trim();
                string detail = string.IsNullOrWhiteSpace(rawDetail) ? $"종료 코드 {exitCode}" : rawDetail;
                return (false, $"작업 스케줄러 등록 실패: {detail}");
            }
            catch (Exception ex)
            {
                return (false, $"작업 스케줄러 등록 중 오류: {ex.Message}");
            }
        }

        public static (bool IsSuccess, string Message) UnregisterTask()
        {
            try
            {
                return UnregisterTaskAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                return (false, $"작업 스케줄러 해제 중 오류: {ex.Message}");
            }
        }

        public static async Task<(bool IsSuccess, string Message)> UnregisterTaskAsync()
        {
            try
            {
                if (!await IsTaskRegisteredAsync().ConfigureAwait(false))
                {
                    return (true, "등록된 자동 만료 점검 알림이 없습니다.");
                }

                var (timedOut, exitCode, stdout, stderr) = await RunSchtasksAsync(
                    new[] { "/Delete", "/F", "/TN", TaskName },
                    timeoutMs: 7000).ConfigureAwait(false);

                if (timedOut)
                {
                    return (false, "작업 스케줄러 해제 실패: 응답 시간이 초과되었습니다.");
                }

                if (exitCode == 0)
                {
                    return (true, "자동 만료 점검 알림이 해제되었습니다.");
                }

                string rawDetail = !string.IsNullOrWhiteSpace(stderr) ? stderr.Trim() : stdout.Trim();
                string detail = string.IsNullOrWhiteSpace(rawDetail) ? $"종료 코드 {exitCode}" : rawDetail;
                return (false, $"작업 스케줄러 해제 실패: {detail}");
            }
            catch (Exception ex)
            {
                return (false, $"작업 스케줄러 해제 중 오류: {ex.Message}");
            }
        }
    }
}

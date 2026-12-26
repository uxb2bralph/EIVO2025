using CommonLib.Core.AutoUpdate;
using System.Diagnostics;

namespace ProcessorUnit.AutoUpdate
{
    /// <summary>
    /// 換版程式：由新版 ProcessorUnit.exe 自暫存目錄執行。
    /// 等待舊版結束 → 備份並覆蓋 → 啟動新版 → 確認新版正常；失敗則還原並重新啟動舊版。
    /// 新版本身無法執行時不會發出就緒信號，舊版因而不會結束。
    /// </summary>
    internal static class UpdateInstaller
    {
        public const string Command = "--install-update";
        /// <summary>換版程式啟動主程式時附加的參數。</summary>
        public const string StartedByInstaller = "--started-by-installer";
        public const string ExecutableName = "ProcessorUnit.exe";

        private static readonly TimeSpan _exitTimeout = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan _startTimeout = TimeSpan.FromSeconds(120);

        /// <summary>由執行中的舊版呼叫；回傳 true 表示換版程式已就緒，舊版應立即結束。</summary>
        public static bool Launch(string staging, string installPath, string sha256, TimeSpan timeout)
        {
            var signalName = $"ProcessorUnit.Update.{Guid.NewGuid():N}";
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, signalName);

            var info = new ProcessStartInfo(Path.Combine(staging, ExecutableName))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Environment.CurrentDirectory,
            };
            foreach (var arg in new[] { Command, installPath, Environment.ProcessId.ToString(), sha256, signalName })
            {
                info.ArgumentList.Add(arg);
            }

            using var installer = Process.Start(info)!;
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (ready.WaitOne(200))
                {
                    return true;
                }
                if (installer.HasExited)
                {
                    return false;
                }
            }

            installer.Kill();
            installer.WaitForExit();
            return false;
        }

        public static int Run(string[] args)
        {
            if (args.Length != 5)
            {
                return 2;
            }

            var installPath = args[1];
            var processId = int.Parse(args[2]);
            var sha256 = args[3];
            var workspace = new UpdateWorkspace(installPath);
            var version = UpdateWorkspace.CurrentVersion.ToString();

            // 發出就緒信號前先取得舊版程序，避免 PID 於結束後被重複使用
            using (var previous = Process.GetProcessById(processId))
            {
                _ = previous.SafeHandle;
                workspace.Log($"開始更新至 {version}，等待程序 {processId} 結束");
                using (var ready = EventWaitHandle.OpenExisting(args[4]))
                {
                    ready.Set();
                }

                if (!previous.WaitForExit(_exitTimeout))
                {
                    workspace.Log("舊版未結束，取消更新");
                    workspace.RecordFailure(sha256);
                    return 1;
                }
            }

            var executable = Path.Combine(installPath, ExecutableName);
            var swapper = new InstallSwapper(AppDomain.CurrentDomain.BaseDirectory, installPath, workspace.Backup);
            try
            {
                workspace.ClearRunning();
                swapper.Apply();
                StartAndVerify(executable, workspace, version);
                workspace.ClearFailure();
                workspace.Log($"已更新至 {version}");
                return 0;
            }
            catch (Exception ex)
            {
                workspace.Log($"更新至 {version} 失敗，還原舊版：{ex}");
                try
                {
                    workspace.RecordFailure(sha256);
                    swapper.Rollback();
                }
                catch (Exception rollbackError)
                {
                    workspace.Log($"還原未完成，請自 {workspace.Backup} 手動還原：{rollbackError}");
                }
                Start(executable).Dispose();
                workspace.Log("已重新啟動舊版");
                return 1;
            }
        }

        private static void StartAndVerify(string executable, UpdateWorkspace workspace, string version)
        {
            using var process = Start(executable);
            var deadline = DateTime.UtcNow + _startTimeout;
            while (!workspace.IsRunning(version))
            {
                if (process.WaitForExit(500))
                {
                    throw new InvalidOperationException($"新版啟動後即結束，結束代碼 {process.ExitCode}");
                }
                if (DateTime.UtcNow > deadline)
                {
                    process.Kill();
                    process.WaitForExit();
                    throw new TimeoutException("新版未在時限內完成啟動");
                }
            }
        }

        /// <summary>開啟新的主控台視窗：主程式以 Console.ReadKey 等候，須有自己的主控台。</summary>
        private static Process Start(string executable)
            => Process.Start(new ProcessStartInfo(executable, StartedByInstaller)
            {
                UseShellExecute = true,
                WorkingDirectory = Environment.CurrentDirectory,
            })!;
    }
}

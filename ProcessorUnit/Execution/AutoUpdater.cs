using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using CommonLib.Core.AutoUpdate;
using CommonLib.Core.Utility;
using ProcessorUnit.AutoUpdate;
using ProcessorUnit.Properties;

namespace ProcessorUnit.Execution
{
    /// <summary>
    /// 自 WebHome 檢查新版 ProcessorUnit 並自動換版。
    /// 須置於處理鏈最前端：處理鏈為循序執行，此時沒有任何處理中的工作，可以安全結束程序。
    /// </summary>
    public class AutoUpdater : ExecutorForeverBase
    {
        const String UpdateBatch = "AutoUpdate.bat";

        private static readonly TimeSpan _manifestTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan _installerReadyTimeout = TimeSpan.FromSeconds(30);

        private readonly String _installPath = AppDomain.CurrentDomain.BaseDirectory;
        private readonly bool _enabled;
        private DateTime _nextCheck = DateTime.MinValue;

        public AutoUpdater()
        {
            _enabled = CheckEnabled();
        }

        /// <summary>
        /// 程序啟動時立即檢查；有新版即換版並結束目前程序。
        /// 檢查失敗時不影響啟動，處理鏈第一次執行時會再檢查一次（例如首次啟動時 InstanceID 尚未註冊）。
        /// </summary>
        public void CheckOnStartup()
        {
            Logger.Info("啟動時檢查更新");
            RunPendingBatch();
            if (_enabled && !TryUpdate())
            {
                _nextCheck = DateTime.MinValue;
            }
        }

        protected override void DoSomething()
        {
            RunPendingBatch();
            if (_enabled && DateTime.Now >= _nextCheck)
            {
                TryUpdate();
            }

            base.DoSomething();
        }

        private void RunPendingBatch()
        {
            // 既有的手動換版方式：安裝目錄放入 AutoUpdate.bat 即執行並結束程序
            if (File.Exists(Path.Combine(_installPath, UpdateBatch)))
            {
                RunBatch(UpdateBatch, null);
                Program.Terminate();
            }
        }

        /// <summary>回傳 false 表示檢查或更新過程發生例外。</summary>
        private bool TryUpdate()
        {
            _nextCheck = DateTime.Now.AddMinutes(Math.Max(1, AppSettings.Default.AutoUpdateIntervalMinutes));
            try
            {
                CheckForUpdate();
                return true;
            }
            catch (Exception ex)
            {
                // 更新失敗不可影響發票處理
                Logger.Error($"自動更新失敗：{ex}");
                return false;
            }
        }

        private static bool CheckEnabled()
        {
            if (!AppSettings.Default.AutoUpdateEnabled)
            {
                Logger.Info("自動更新已停用(AutoUpdateEnabled)");
                return false;
            }
            if (Assembly.GetEntryAssembly() != typeof(AutoUpdater).Assembly)
            {
                Logger.Info("非由 ProcessorUnit.exe 執行，不啟用自動更新");
                return false;
            }
            if (!ProcessorUnitRelease.IsStamped(UpdateWorkspace.CurrentVersion))
            {
                Logger.Info($"版本 {UpdateWorkspace.CurrentVersion} 為開發建置，不啟用自動更新");
                return false;
            }
            Logger.Info($"目前版本 {UpdateWorkspace.CurrentVersion}，已啟用自動更新");
            return true;
        }

        private void CheckForUpdate()
        {
            var portal = new Uri($"{AppSettings.Default.EIVOPortal?.TrimEnd('/')}/");
            if (portal.Scheme != Uri.UriSchemeHttps && !portal.IsLoopback && !AppSettings.Default.AutoUpdateAllowHttp)
            {
                Logger.Warn($"{portal} 不是 HTTPS，略過更新檢查；內部網路可設定 AutoUpdateAllowHttp");
                return;
            }

            // 不跟隨轉址，避免 InstanceID 送往其他主機。憑證採系統驗證，不受 ServicePointManager 全部信任的設定影響
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromMinutes(10),
            };
            client.DefaultRequestHeaders.Add(ProcessorUnitRelease.TokenHeader, AppSettings.Default.InstanceID.ToString());

            var release = GetRelease(client, portal);
            if (release?.Sha256 == null || !release.IsNewerThan(UpdateWorkspace.CurrentVersion))
            {
                return;
            }

            var workspace = new UpdateWorkspace(_installPath);
            if (workspace.GetFailureCount(release.Sha256) >= UpdateWorkspace.MaxAttempts)
            {
                Logger.Warn($"版本 {release.Version} 已更新失敗 {UpdateWorkspace.MaxAttempts} 次，不再嘗試；詳見 {workspace.LogFile}");
                return;
            }
            if (IsSharedInstallation())
            {
                Logger.Warn("同一安裝目錄有其他 ProcessorUnit 執行中，無法換版");
                return;
            }

            Logger.Info($"發現新版 {release.Version}，開始下載");
            var staging = workspace.CreateStaging();
            Download(client, portal, release, staging);

            if (UpdateInstaller.Launch(staging, _installPath, release.Sha256, _installerReadyTimeout))
            {
                Logger.Info($"換版程式已就緒，結束目前版本 {UpdateWorkspace.CurrentVersion}");
                Thread.Sleep(1000);     // Logger 為非同步寫入
                Program.Terminate();
            }

            workspace.RecordFailure(release.Sha256);
            Logger.Error($"新版 {release.Version} 無法執行，繼續使用目前版本");
        }

        private static ProcessorUnitRelease? GetRelease(HttpClient client, Uri portal)
        {
            // WebHome 無回應時不可長時間阻擋啟動與發票處理
            using var timeout = new CancellationTokenSource(_manifestTimeout);
            using var response = client.GetAsync(new Uri(portal, "ProcessorUnitRelease/Manifest"), timeout.Token).GetAwaiter().GetResult();
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;    // 尚未發佈任何版本
            }
            response.EnsureSuccessStatusCode();
            return ProcessorUnitRelease.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        }

        private static void Download(HttpClient client, Uri portal, ProcessorUnitRelease release, String staging)
        {
            var package = $"{staging}.zip";
            var url = new Uri(portal, $"ProcessorUnitRelease/Download?version={Uri.EscapeDataString(release.Version!)}");
            using (var response = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
            {
                response.EnsureSuccessStatusCode();
                using var file = File.Create(package);
                response.Content.CopyToAsync(file).GetAwaiter().GetResult();
            }

            if (!release.Matches(package))
            {
                throw new InvalidDataException($"{release.FileName} 與發佈資訊的大小或 SHA-256 不符");
            }
            ZipFile.ExtractToDirectory(package, staging);

            // 套件內版本與發佈資訊不一致時，換版後仍會判定有新版而不斷重複更新
            var version = AssemblyName.GetAssemblyName(Path.Combine(staging, "ProcessorUnit.dll")).Version;
            if (version != Version.Parse(release.Version!))
            {
                throw new InvalidDataException($"套件內版本 {version} 與發佈版本 {release.Version} 不符");
            }
        }

        private static bool IsSharedInstallation()
        {
            foreach (var process in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
            {
                using (process)
                {
                    try
                    {
                        if (process.Id != Environment.ProcessId
                            && String.Equals(process.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
                    {
                        // 其他帳號的程序無法查詢，或程序剛結束；若真有鎖定，換版程式會還原
                    }
                }
            }
            return false;
        }

        public static Process? RunBatch(String batchFileName, String? args)
        {
            Logger.Info($"{batchFileName} {args}");
            ProcessStartInfo info = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, batchFileName), args ?? "")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            return Process.Start(info);
        }
    }
}

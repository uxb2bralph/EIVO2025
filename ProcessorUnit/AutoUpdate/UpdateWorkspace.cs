using System.Text.Json;

namespace ProcessorUnit.AutoUpdate
{
    /// <summary>
    /// 安裝目錄下的 _update 工作目錄：下載暫存、備份與換版狀態。
    /// 換版程式也會使用，不可參考 Logger 或 AppSettings（會在暫存目錄產生設定檔）。
    /// </summary>
    internal class UpdateWorkspace
    {
        /// <summary>同一套件換版失敗達此次數後不再嘗試，直到發佈新的套件。</summary>
        public const int MaxAttempts = 3;

        public UpdateWorkspace(string installPath)
        {
            Root = Path.Combine(Path.GetFullPath(installPath), "_update");
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }
        public string Backup => Path.Combine(Root, "backup");
        public string LogFile => Path.Combine(Root, "update.log");
        private string StagingRoot => Path.Combine(Root, "staging");
        private string RunningFile => Path.Combine(Root, "running.txt");
        private string FailureFile => Path.Combine(Root, "failure.json");

        public static Version CurrentVersion => typeof(UpdateWorkspace).Assembly.GetName().Version!;

        /// <summary>清除前次暫存並建立新的暫存目錄。</summary>
        public string CreateStaging()
        {
            CleanStaging();
            return Directory.CreateDirectory(Path.Combine(StagingRoot, Guid.NewGuid().ToString("N"))).FullName;
        }

        public void CleanStaging()
        {
            if (Directory.Exists(StagingRoot))
            {
                Directory.Delete(StagingRoot, true);
            }
        }

        /// <summary>啟動完成後記錄執行中的版本，供換版程式判斷新版是否正常。</summary>
        public static void MarkRunning()
        {
            // 由 EIVOConsole 載入時不參與換版
            if (System.Reflection.Assembly.GetEntryAssembly() == typeof(UpdateWorkspace).Assembly)
            {
                var workspace = new UpdateWorkspace(AppDomain.CurrentDomain.BaseDirectory);
                File.WriteAllText(workspace.RunningFile, CurrentVersion.ToString());
            }
        }

        public void ClearRunning() => File.Delete(RunningFile);

        public bool IsRunning(string version)
        {
            try
            {
                return File.Exists(RunningFile) && File.ReadAllText(RunningFile) == version;
            }
            catch (IOException)
            {
                return false;   // 新版正在寫入
            }
        }

        public int GetFailureCount(string sha256)
        {
            var failure = LoadFailure();
            return failure != null && string.Equals(failure.Sha256, sha256, StringComparison.OrdinalIgnoreCase)
                ? failure.Count : 0;
        }

        public void RecordFailure(string sha256)
            => File.WriteAllText(FailureFile,
                JsonSerializer.Serialize(new Failure(sha256, GetFailureCount(sha256) + 1)));

        public void ClearFailure() => File.Delete(FailureFile);

        public void Log(string message)
            => File.AppendAllText(LogFile, $"{DateTime.Now:yyyy/MM/dd HH:mm:ss} {message}{Environment.NewLine}");

        private Failure? LoadFailure()
        {
            try
            {
                return File.Exists(FailureFile)
                    ? JsonSerializer.Deserialize<Failure>(File.ReadAllText(FailureFile)) : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private record Failure(string Sha256, int Count);
    }
}

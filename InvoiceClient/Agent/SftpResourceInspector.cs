using System;
using System.Linq;

using CommonLib.Core.Utility;
using CommonLib.Utility;
using InvoiceClient.Properties;

namespace InvoiceClient.Agent
{
    /// <summary>
    /// 定期自多組 SFTP 來源下載資料夾檔案（含子資料夾）到本地路徑。
    /// 來源設定於 <see cref="AppSettings.SftpResources"/>；週期沿用 <see cref="AppSettings.AutoInvServiceInterval"/>（分鐘）。
    /// </summary>
    public class SftpResourceInspector : InvoiceServerInspector
    {
        public override void StartUp()
        {
            if (AppSettings.Default.SftpResources?.Any() != true)
            {
                Logger.Warn("SftpResourceInspector 未設定 SftpResources，不啟動。");
                return;
            }

            InvokeService(DownloadResources);
        }

        private void DownloadResources()
        {
            var resources = AppSettings.Default.SftpResources;
            if (resources == null)
            {
                return;
            }

            foreach (var item in resources)
            {
                if (item == null || item.Disabled)
                {
                    continue;
                }

                // 各來源獨立處理，單一來源失敗不影響其他來源；記錄時不可帶出密碼。
                var source = $"{item.User}@{item.Host}:{item.RemotePath} => {item.LocalPath}";
                try
                {
                    if (String.IsNullOrWhiteSpace(item.Host) || String.IsNullOrWhiteSpace(item.User) || String.IsNullOrWhiteSpace(item.LocalPath))
                    {
                        Logger.Warn($"SFTP 來源設定不完整(Host/User/LocalPath 必填)，略過：{source}");
                        continue;
                    }

                    NetTool.SftpPathDownloadAsync(item.Host, item.User, item.Password, item.RemotePath, item.LocalPath, item.KeyAuth)
                        .GetAwaiter().GetResult();

                    Logger.Info($"SFTP 下載完成：{source}");
                }
                catch (Exception ex)
                {
                    Logger.Error($"SFTP 下載失敗：{source}\r\n{ex}");
                }
            }
        }

        public override Type? UIConfigType
        {
            get { return null; }
        }
    }
}

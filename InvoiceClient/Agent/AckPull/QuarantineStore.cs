using CommonLib.Core.Utility;
using CommonLib.Utility;
using System;
using System.IO;
using System.Text;

namespace InvoiceClient.Agent.AckPull
{
    /// <summary>
    /// 隔離內容有問題的項目（空白、格式錯誤等）。
    /// 與 <see cref="AckPullReceiver{TRequest, TResponse, TItem}"/> 搭配：落地時發現資料本身有問題，
    /// 先把原始內容存到這裡再正常返回，讓該筆照常確認、佇列繼續前進，原始內容也留下來供人工追查。
    /// </summary>
    public static class QuarantineStore
    {
        public const String FolderName = "_Failed";

        /// <summary>
        /// 把原始內容存到 <c>{baseDir}/_Failed/{category}/{fileStem}-{時間}.txt</c>，並記錄 Warn。
        /// </summary>
        /// <returns>存放的完整路徑。</returns>
        public static String Save(String baseDir, String category, String fileStem, String? content, String reason)
        {
            String folder = Path.Combine(baseDir, FolderName, category).CheckStoredPath();
            String file = Path.Combine(folder, $"{fileStem.EscapeFileNameCharacter('_')}-{DateTime.Now:yyyyMMddHHmmssfff}.txt");
            File.WriteAllText(file, content ?? "", new UTF8Encoding(false));
            Logger.Warn($"quarantined:{category},{fileStem},{reason},saved to {file}");
            return file;
        }
    }
}

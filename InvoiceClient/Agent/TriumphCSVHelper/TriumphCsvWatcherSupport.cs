using System.Runtime.CompilerServices;
using System.Xml;

using CommonLib.Core.Utility;
using CommonLib.Utility;
using ModelCore.Helper.Custom;
using ModelCore.Schema.TXN;

namespace InvoiceClient.Agent.TriumphCSVHelper
{
    /// <summary>
    /// Triumph CSV（規格 v7）各 Watcher 共用的解析結果處理。
    /// </summary>
    internal static class TriumphCsvWatcherSupport
    {
        /// <summary>
        /// 解析結果轉成上傳用 XML。整檔被拒時丟出例外（原檔移至失敗資料夾）；
        /// 格式錯誤的 M 列寫入 log，只上傳格式正確的資料。
        /// 解析結果記在 <paramref name="parsedTable"/>，供上傳後對照回覆（Watcher 可能平行處理多個檔案）。
        /// </summary>
        public static XmlDocument PrepareDocument<TRoot, TItem>(
            TriumphCsvParseResult<TRoot, TItem> parsed,
            string csvFile,
            string docName,
            ConditionalWeakTable<XmlDocument, TriumphCsvParseResult<TRoot, TItem>> parsedTable)
            where TRoot : class
            where TItem : class
        {
            if (parsed.IsFileRejected)
            {
                throw new InvalidDataException(
                    $"{docName}檔({Path.GetFileName(csvFile)})格式錯誤，整檔拒收：\r\n{string.Join("\r\n", parsed.FileErrors)}");
            }

            var invalid = parsed.Records.Where(r => !r.IsValid).ToList();
            if (invalid.Count > 0)
            {
                Logger.Warn($"{docName}檔({Path.GetFileName(csvFile)})有{invalid.Count}筆格式錯誤，不上傳：\r\n{DescribeErrors(invalid)}");
            }

            XmlDocument doc = parsed.Root!.ConvertToXml();
            Logger.Debug($"{csvFile}\r\n{doc.OuterXml}");
            parsedTable.AddOrUpdate(doc, parsed);
            return doc;
        }

        /// <summary>沒有任何格式正確的資料時，不呼叫伺服器，直接回傳失敗結果。</summary>
        public static Root NothingToUpload<TRoot, TItem>(TriumphCsvParseResult<TRoot, TItem> parsed, string docName)
            where TRoot : class
            where TItem : class
        {
            return new Root
            {
                Result = new RootResult
                {
                    value = 0,
                    message = $"{docName}檔沒有格式正確的資料，未上傳：\r\n{DescribeErrors(parsed.Records)}",
                },
            };
        }

        /// <summary>
        /// 有格式錯誤的 M 列但伺服器回覆全部成功時，將結果改為失敗，讓原檔移至失敗資料夾供人工處理。
        /// 已成功的資料重送時由伺服器以 SAP 單據號碼防止重複（E0022）。
        /// </summary>
        public static void MarkFormatErrors<TRoot, TItem>(TriumphCsvParseResult<TRoot, TItem> parsed, Root result, string docName)
            where TRoot : class
            where TItem : class
        {
            var invalid = parsed.Records.Where(r => !r.IsValid).ToList();
            if (invalid.Count == 0)
            {
                return;
            }

            result.Result ??= new RootResult();
            if (result.Result.value == 1)
            {
                result.Result.value = 0;
                result.Result.message = $"{docName}檔有{invalid.Count}筆格式錯誤未上傳：\r\n{DescribeErrors(invalid)}";
            }
        }

        public static string DescribeErrors<TItem>(IEnumerable<TriumphCsvRecord<TItem>> records)
            where TItem : class
        {
            return string.Join("\r\n", records
                .Where(r => !r.IsValid)
                .Select(r => $"[{r.Index + 1}] SAP單據號碼:{r.DataId}=>{string.Join("；", r.Errors)}"));
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommonLib.Core.Utility;
using ModelCore.DataEntity;
using ModelCore.DTOs.Portable;
using ModelCore.Portable;

namespace WebHome.Infrastructure.BackgroundTasks
{
    /// <summary>
    /// 「匯入資料 / 發票資料、折讓資料 / 立即傳送」背景作業：以 <see cref="IPortableDataService"/>
    /// 匯入可攜式資料檔，匯入結果寫成 CSV 作為 ProcessRequest 的回應檔，前端以 CheckResource 輪詢後下載。
    /// 檔案驗證失敗（格式、資料種類、筆數、雜湊）時不寫入任何資料，錯誤訊息記入 ExceptionLog 回報前端。
    /// </summary>
    public static class PortableImportJob
    {
        /// <param name="kind"><see cref="PortableKind.Invoice"/> 或 <see cref="PortableKind.Allowance"/>。</param>
        public static async Task RunAsync(IPortableDataServiceFactory factory, string kind, int taskID, string uploadedFile, string resultFile, CancellationToken token)
        {
            try
            {
                Exception? exception = null;
                try
                {
                    // 匯入用獨立的 context：匯入過程會清空 ChangeTracker，不與 ProcessRequest 回寫共用
                    using (ModelSource importDb = new ModelSource())
                    {
                        var service = factory.Create(importDb);
                        var result = kind switch
                        {
                            PortableKind.Invoice => await PortableFile.ImportInvoicesFromFileAsync(service, uploadedFile, ct: token),
                            PortableKind.Allowance => await PortableFile.ImportAllowancesFromFileAsync(service, uploadedFile, ct: token),
                            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "不支援的資料種類。"),
                        };

                        string tmpPath = Path.Combine(Logger.LogDailyPath, $"{Guid.NewGuid()}.tmp");
                        await PortableFile.WriteResultCsvAsync(result, tmpPath, token);
                        File.Move(tmpPath, resultFile);

                        Logger.Info($"匯入{kind}資料 {uploadedFile}：成功 {result.ImportedCount}，略過 {result.SkippedCount}，失敗 {result.FailedCount}");
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex);
                    exception = ex;
                }

                using ModelSource db = new ModelSource();
                ProcessRequest? taskItem = db.GetTable<ProcessRequest>()
                                .Where(t => t.TaskID == taskID).FirstOrDefault();
                if (taskItem != null)
                {
                    if (exception != null)
                    {
                        var logItem = new ExceptionLog
                        {
                            DataContent = exception is PortableFormatException ? exception.Message : $"匯入失敗：{exception.Message}",
                            LogTime = DateTime.Now,
                        };
                        db.GetTable<ExceptionLog>().Add(logItem);
                        db.SubmitChanges();
                        taskItem.LogID = logItem.LogID;
                    }
                    taskItem.ProcessComplete = DateTime.Now;
                    db.SubmitChanges();
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
            }
        }
    }
}

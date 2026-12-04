using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommonLib.Core.Utility;
using CommonLib.Utility;
using ModelCore.DataEntity;
using ModelCore.DTOs.Portable;
using ModelCore.Helper;
using ModelCore.Models.ViewModel;
using ModelCore.Portable;
using WebHome.Helper;

namespace WebHome.Infrastructure.BackgroundTasks
{
    /// <summary>
    /// 「匯出發票資料」「匯出折讓資料」背景作業：重建查詢 → 匯出可攜格式（NDJSON + gzip）→ 回寫 ProcessRequest。
    /// 比照 ERP下載 / Excel下載：自建 ModelSource、以 uid/roleIndex 重載使用者做角色範圍，
    /// 先寫暫存檔再改名，CheckResource 以結果檔存在判定完成。
    /// </summary>
    public static class PortableExportJob
    {
        /// <summary>發票：查詢條件同發票查詢頁（FilterInvoiceByRole + InquireInvoice）；有勾選（InvoiceID）時只匯出勾選項目。</summary>
        public static Task RunInvoiceAsync(IPortableDataServiceFactory factory, int taskID, string resultFile,
            InquireInvoiceViewModel viewModel, int? uid, int? roleIndex, CancellationToken token)
            => RunAsync(taskID, resultFile, token, async (db, output) =>
            {
                var profile = db.ReloadProfile(uid, roleIndex)
                    ?? throw new InvalidOperationException("無法載入使用者資料。");

                bool effective = false;
                var items = db.FilterInvoiceByRole(profile, db.GetTable<InvoiceItem>())
                              .InquireInvoice(viewModel, db, ref effective);
                if (viewModel.ChkItem?.Count > 0)
                {
                    List<int> selected = viewModel.ChkItem;
                    items = items.Where(i => selected.Contains(i.InvoiceID));
                }

                // 查詢由 db 建立，須以同一個 context 執行；匯出為 AsNoTracking 投影，不影響後續 ProcessRequest 回寫
                var service = factory.Create(db);
                await PortableDataService.WriteAsync(output, PortableKind.Invoice,
                    service.ExportInvoicesStreamAsync(items, null, token), Environment.MachineName, token);
            });

        /// <summary>
        /// 折讓：查詢條件同折讓查詢頁（CreateAllowanceInquiry，含 Status 對應 Cancelled 與 ReadyToMIG，
        /// 與 AllowanceProcess/CreateXlsx2021 相同）；有勾選（AllowanceID）時只匯出勾選項目。
        /// </summary>
        public static Task RunAllowanceAsync(IPortableDataServiceFactory factory, int taskID, string resultFile,
            InquireInvoiceViewModel viewModel, int? uid, int? roleIndex, CancellationToken token)
            => RunAsync(taskID, resultFile, token, async (_, output) =>
            {
                using ModelSource<InvoiceAllowance> db = new ModelSource<InvoiceAllowance>();
                var profile = db.ReloadProfile(uid, roleIndex)
                    ?? throw new InvalidOperationException("無法載入使用者資料。");

                viewModel.Status = viewModel.Status.GetEfficientString();
                switch (viewModel.Status)
                {
                    case "Normal":
                        viewModel.Cancelled = false;
                        break;
                    case "Voided":
                        viewModel.Cancelled = true;
                        break;
                }

                db.Inquiry = viewModel.CreateAllowanceInquiry(profile);
                db.BuildQuery();
                IQueryable<InvoiceAllowance> items = db.Items;

                if (viewModel.Status == "ReadyToMIG")
                {
                    var d0401Ready = db.GetTable<DataProcessQueue>()
                        .Where(s => s.StepID == (int)ModelCore.Locale.Naming.InvoiceStepDefinition.待批次傳送);
                    items = items.Where(a => d0401Ready.Any(d => d.DocID == a.AllowanceID));
                }
                if (viewModel.ChkItem?.Count > 0)
                {
                    List<int> selected = viewModel.ChkItem;
                    items = items.Where(a => selected.Contains(a.AllowanceID));
                }

                var service = factory.Create(db);
                await PortableDataService.WriteAsync(output, PortableKind.Allowance,
                    service.ExportAllowancesStreamAsync(items, null, token), Environment.MachineName, token);
            });

        private static async Task RunAsync(int taskID, string resultFile, CancellationToken token,
            Func<ModelSource, Stream, Task> export)
        {
            try
            {
                using ModelSource db = new ModelSource();
                Exception? exception = null;
                string tmpPath = Path.Combine(Logger.LogDailyPath, $"{Guid.NewGuid()}.tmp");

                try
                {
                    await using (var file = File.Create(tmpPath))
                    await using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
                    {
                        await export(db, gzip);
                    }
                    File.Move(tmpPath, resultFile);
                }
                catch (Exception ex)
                {
                    Logger.Error(ex);
                    exception = ex;
                    try { File.Delete(tmpPath); } catch { /* 暫存檔刪除失敗不影響結果 */ }
                }

                ProcessRequest? taskItem = db.GetTable<ProcessRequest>()
                                .Where(t => t.TaskID == taskID).FirstOrDefault();
                if (taskItem != null)
                {
                    if (exception != null)
                    {
                        var logItem = new ExceptionLog
                        {
                            DataContent = exception.Message,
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

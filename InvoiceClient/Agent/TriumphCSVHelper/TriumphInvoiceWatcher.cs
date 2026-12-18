using System.Runtime.CompilerServices;
using System.Xml;

using CommonLib.Core.Utility;
using InvoiceClient.Helper;
using ModelCore.Helper.Custom;
using ModelCore.Schema.EIVO;
using ModelCore.Schema.TXN;

namespace InvoiceClient.Agent.TriumphCSVHelper
{
    /// <summary>
    /// Triumph 開立發票 CSV（規格 v7 第 4.1 節）。發票號碼由加值中心自動配號，
    /// 因此不設 <see cref="InvoiceWatcher.PreferredProcessType"/>，走 UploadInvoiceAutoTrackNoV2。
    /// </summary>
    public class TriumphInvoiceWatcher : PreInvoiceWatcherV2
    {
        private const string DocName = "開立發票";

        private readonly ConditionalWeakTable<XmlDocument, TriumphCsvParseResult<InvoiceRoot, InvoiceRootInvoice>> _parsed = new();

        public TriumphInvoiceWatcher(string fullPath) : base(fullPath)
        {
        }

        protected override XmlDocument prepareInvoiceDocument(string invoiceFile)
        {
            var parsed = TriumphInvoiceCsvParser.ParseFile(invoiceFile);
            return TriumphCsvWatcherSupport.PrepareDocument(parsed, invoiceFile, DocName, _parsed);
        }

        protected override Root processUpload(eInvoiceServiceClient invSvc, XmlDocument docInv)
        {
            if (!_parsed.TryGetValue(docInv, out var parsed))
            {
                return base.processUpload(invSvc, docInv);
            }

            Root result = parsed.ValidItems.Any()
                ? base.processUpload(invSvc, docInv)
                : TriumphCsvWatcherSupport.NothingToUpload(parsed, DocName);

            MergeFormatErrors(parsed, result);
            TriumphCsvWatcherSupport.MarkFormatErrors(parsed, result, DocName);
            return result;
        }

        /// <summary>
        /// 規格 v7：一個 M 列對應一筆回覆，順序與請求檔一致。
        /// 伺服器只回覆有上傳的資料，這裡以 SAP 單據號碼（DataNumber）對回，並補上格式錯誤筆的失敗回覆。
        /// </summary>
        private static void MergeFormatErrors(TriumphCsvParseResult<InvoiceRoot, InvoiceRootInvoice> parsed, Root result)
        {
            if (parsed.Records.All(r => r.IsValid))
            {
                return;
            }

            var serverItems = result.Automation ?? Array.Empty<AutomationItem>();
            var byDataNumber = new Dictionary<string, AutomationItem>(StringComparer.Ordinal);
            foreach (var item in serverItems)
            {
                string? dataNumber = item.Invoice?.DataNumber;
                if (dataNumber != null)
                {
                    byDataNumber.TryAdd(dataNumber, item);
                }
            }

            var merged = new List<AutomationItem>();
            foreach (var record in parsed.Records)
            {
                if (!record.IsValid)
                {
                    merged.Add(new AutomationItem
                    {
                        Status = 0,
                        Description = string.Join("；", record.Errors),
                        Invoice = new AutomationItemInvoice
                        {
                            SellerId = parsed.HeaderId,
                            DataNumber = record.DataId,
                        },
                    });
                }
                else if (record.DataId != null && byDataNumber.Remove(record.DataId, out var item))
                {
                    merged.Add(item);
                }
            }

            // 伺服器回覆中對不到 SAP 單據號碼的項目附在最後，不丟棄
            var used = new HashSet<AutomationItem>(merged, ReferenceEqualityComparer.Instance);
            merged.AddRange(serverItems.Where(i => !used.Contains(i)));

            result.Automation = merged.ToArray();
        }

        protected override bool processError(IEnumerable<RootResponseInvoiceNo> rootInvoiceNo, XmlDocument docInv, string fileName)
        {
            if (rootInvoiceNo != null && rootInvoiceNo.Any())
            {
                var message = rootInvoiceNo.Select(i => $"SAP單據號碼:{i.Value}=>{i.Description}");
                Logger.Warn($"在上傳{DocName}檔({fileName})時,傳送失敗!!原因如下:\r\n{string.Join("\r\n", message)}");
            }
            return true;
        }
    }
}

using System.Runtime.CompilerServices;
using System.Xml;

using CommonLib.Core.Utility;
using CommonLib.Utility;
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

        /// <summary><see cref="TriumphPreparedInvoiceWatcher"/> 的 Request Path；設定後回覆 XML 會另存一份至此，供後續列印。</summary>
        public string? PreparedInvoicePath { get; set; }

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

            FillIndicator(parsed, result);
            MergeFormatErrors(parsed, result);
            TriumphCsvWatcherSupport.MarkFormatErrors(parsed, result, DocName);
            return result;
        }

        /// <summary>將請求檔第23欄 INDICATOR 以 SAP 單據號碼（同一檔案內不重複）對回伺服器的回覆項目。</summary>
        private static void FillIndicator(TriumphCsvParseResult<InvoiceRoot, InvoiceRootInvoice> parsed, Root result)
        {
            var indicators = parsed.Records
                .Where(r => r.IsValid && r.DataId != null)
                .ToDictionary(r => r.DataId!, r => r.Indicator, StringComparer.Ordinal);

            foreach (var item in result.Automation ?? [])
            {
                if (item.Invoice?.DataNumber != null && indicators.TryGetValue(item.Invoice.DataNumber, out var indicator))
                {
                    item.Invoice.Indicator = indicator;
                }
            }
        }

        protected override void storeResponse(Root result, string fileName)
        {
            // 先存列印用副本：即使回覆資料夾寫入失敗，已開立的發票仍可列印
            if (PreparedInvoicePath != null && result.Automation != null)
            {
                try
                {
                    // 檔名加時間，避免同名請求檔重送時蓋掉尚未列印的回覆；寫完才搬入，避免讀到未寫完的檔案
                    string copyName = $"{Path.GetFileNameWithoutExtension(fileName)}_{DateTime.Now:yyyyMMddHHmmssfff}.xml";
                    string tempFile = Path.Combine(_inProgressPath, $"{Guid.NewGuid():N}.tmp");
                    new Automation { Item = result.Automation }.ConvertToXml().SaveDocumentWithEncoding(tempFile);
                    File.Move(tempFile, Path.Combine(PreparedInvoicePath, copyName));
                }
                catch (Exception ex)
                {
                    Logger.Error($"回覆 XML 無法存入列印資料夾({fileName})，該檔發票不會列印\r\n{ex}");
                }
            }

            base.storeResponse(result, fileName);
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
                            Indicator = record.Indicator,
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

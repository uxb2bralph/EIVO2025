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
    /// Triumph 作廢折讓 CSV（規格 v7 第 4.4 節）。
    /// </summary>
    public class TriumphAllowanceCancellationWatcher : AllowanceCancellationWatcherV2
    {
        private const string DocName = "作廢折讓";

        private readonly ConditionalWeakTable<XmlDocument, TriumphCsvParseResult<CancelAllowanceRoot, CancelAllowanceRootCancelAllowance>> _parsed = new();

        public TriumphAllowanceCancellationWatcher(string fullPath) : base(fullPath)
        {
        }

        protected override XmlDocument prepareInvoiceDocument(string invoiceFile)
        {
            var parsed = TriumphAllowanceCancellationCsvParser.ParseFile(invoiceFile);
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

            TriumphCsvWatcherSupport.MarkFormatErrors(parsed, result, DocName);
            return result;
        }

        protected override bool processError(IEnumerable<RootResponseInvoiceNo> rootInvoiceNo, XmlDocument docInv, string fileName)
        {
            if (rootInvoiceNo != null && rootInvoiceNo.Any())
            {
                var message = rootInvoiceNo.Select(i => $"作廢折讓號碼:{i.Value}=>{i.Description}");
                Logger.Warn($"在上傳{DocName}檔({fileName})時,傳送失敗!!原因如下:\r\n{string.Join("\r\n", message)}");
            }
            return true;
        }
    }
}

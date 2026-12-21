using System.Text.RegularExpressions;
using ModelCore.Schema.EIVO;

#nullable enable annotations

namespace ModelCore.Helper.Custom
{
    /// <summary>
    /// Triumph 作廢發票 CSV（規格 v7 第 4.2 節，依 BTB209W 格式擴充）轉 <see cref="CancelInvoiceRoot"/>。
    /// 第 10 欄 INDICATOR、第 11 欄 Data_ID（當次 SAP 作廢（沖銷）單號）寫入擴充欄位
    /// <see cref="CancelInvoiceRootCancelInvoice.Indicator"/>、<see cref="CancelInvoiceRootCancelInvoice.OrderNo"/>，
    /// 最後存入 InvoiceCancellation.Indicator／OrderNo。
    /// 第 11 欄 Data_ID 不寫入 <see cref="CancelInvoiceRootCancelInvoice.CancelDataNumber"/>，因為該欄在共用流程中是「原發票單據號碼」，用來反查原發票。
    /// <para>
    /// 第 1 欄可填原發票號碼，或原發票的 Data_ID（開立發票 CSV 第 1 欄，存於 InvoicePurchaseOrder.OrderNo）：
    /// 符合發票號碼格式（2 碼英文字軌 + 8 碼數字）者寫入 <see cref="CancelInvoiceRootCancelInvoice.CancelInvoiceNumber"/>，
    /// 其餘寫入 <see cref="CancelInvoiceRootCancelInvoice.CancelDataNumber"/>，由共用檢核依開立人統編反查原發票。
    /// </para>
    /// </summary>
    public class TriumphInvoiceCancellationCsvParser : TriumphCsvParserBase<CancelInvoiceRoot, CancelInvoiceRootCancelInvoice>
    {
        // M 列欄位（0 起算 = 規格欄序 - 1）
        private const int M_CancelInvoiceNumber = 1, M_InvoiceDate = 2, M_BuyerId = 3, M_BuyerName = 4, M_BuyerAddress = 5,
            M_CancelDateTime = 6, M_CancelReason = 7, M_ReturnTaxDocumentNumber = 8;

        // INDICATOR 與 Data_ID 的欄號：規格 v7 為第 10、11 欄；SAP 原提案 INDICATOR 為第 13 欄，待 SYSTEX 確認（B1）
        private const int M_Indicator = 9, M_DataId = 10;

        // 與共用作廢檢核（zhTW.CancelInvoiceRootValidator）的發票號碼格式一致
        private static readonly Regex InvoiceNumberPattern = new Regex("^[a-zA-Z]{2}[0-9]{8}$", RegexOptions.Compiled);

        protected override string ExpectedOperationType => "CAN";

        protected override CancelInvoiceRootCancelInvoice? BuildMaster(TriumphCsvRow row, TriumphCsvRecord<CancelInvoiceRootCancelInvoice> record)
        {
            // 第 1 欄：原發票號碼（10 碼）或原發票 Data_ID（同開立發票 CSV Data_ID，最長 20 碼）
            string? cancelKey = row.Text(M_CancelInvoiceNumber, "作廢發票號碼／原發票Data_ID", 20, required: true);
            string? invoiceNumber = null, originalDataId = null;
            if (cancelKey != null)
            {
                if (InvoiceNumberPattern.IsMatch(cancelKey))
                {
                    invoiceNumber = cancelKey;
                }
                else
                {
                    originalDataId = cancelKey;
                }
            }
            string? invoiceDate = FormatDate(row.Date(M_InvoiceDate, "發票日期", true, DateFormat));
            string? buyerId = row.Text(M_BuyerId, "買方統一編號", 10, required: true);
            Keep(record, "BuyerName", row.Text(M_BuyerName, "買方公司名稱", 60));
            Keep(record, "BuyerAddress", row.Text(M_BuyerAddress, "買方公司地址", 100));
            var (cancelDate, cancelTime) = ReadDateTime(row, M_CancelDateTime, "發票作廢日期時間");
            string? cancelReason = row.Text(M_CancelReason, "發票作廢原因", 20, required: true);
            string? returnTaxDocumentNumber = row.Text(M_ReturnTaxDocumentNumber, "專案作廢核准文號", 60);
            string? indicator = ReadIndicator(row, M_Indicator, record);
            string? dataId = ReadDataId(row, M_DataId, record);

            if (record.Errors.Count > 0)
            {
                return null;
            }

            return new CancelInvoiceRootCancelInvoice
            {
                // 兩者擇一：發票號碼優先；否則以原發票 Data_ID 反查
                CancelInvoiceNumber = invoiceNumber,
                CancelDataNumber = originalDataId,
                InvoiceDate = invoiceDate,
                BuyerId = buyerId,
                SellerId = Result.HeaderId,
                CancelDate = cancelDate,
                CancelTime = cancelTime,
                CancelReason = cancelReason,
                ReturnTaxDocumentNumber = returnTaxDocumentNumber,
                Remark = string.Empty,
                // 存入 InvoiceCancellation.Indicator／OrderNo
                Indicator = indicator,
                OrderNo = dataId,
                LineNo = record.Index,
                LineNoSpecified = true,
            };
        }

        protected override CancelInvoiceRoot BuildRoot(CancelInvoiceRootCancelInvoice[] items)
        {
            return new CancelInvoiceRoot { CancelInvoice = items };
        }

        public static TriumphCsvParseResult<CancelInvoiceRoot, CancelInvoiceRootCancelInvoice> ParseFile(string fileName)
        {
            return new TriumphInvoiceCancellationCsvParser().Parse(fileName);
        }
    }
}

using ModelCore.Schema.EIVO;

#nullable enable annotations

namespace ModelCore.Helper.Custom
{
    /// <summary>
    /// Triumph 作廢發票 CSV（規格 v7 第 4.2 節，依 BTB209W 格式擴充）轉 <see cref="CancelInvoiceRoot"/>。
    /// 第 10 欄 INDICATOR、第 11 欄 Data_ID（當次 SAP 作廢（沖銷）單號）寫入擴充欄位
    /// <see cref="CancelInvoiceRootCancelInvoice.Indicator"/>、<see cref="CancelInvoiceRootCancelInvoice.OrderNo"/>，
    /// 最後存入 InvoiceCancellation.Indicator／OrderNo。
    /// Data_ID 不寫入 <see cref="CancelInvoiceRootCancelInvoice.CancelDataNumber"/>，因為該欄在共用流程中是「原發票單據號碼」，用來反查原發票。
    /// </summary>
    public class TriumphInvoiceCancellationCsvParser : TriumphCsvParserBase<CancelInvoiceRoot, CancelInvoiceRootCancelInvoice>
    {
        // M 列欄位（0 起算 = 規格欄序 - 1）
        private const int M_CancelInvoiceNumber = 1, M_InvoiceDate = 2, M_BuyerId = 3, M_BuyerName = 4, M_BuyerAddress = 5,
            M_CancelDateTime = 6, M_CancelReason = 7, M_ReturnTaxDocumentNumber = 8;

        // INDICATOR 與 Data_ID 的欄號：規格 v7 為第 10、11 欄；SAP 原提案 INDICATOR 為第 13 欄，待 SYSTEX 確認（B1）
        private const int M_Indicator = 9, M_DataId = 10;

        protected override string ExpectedOperationType => "CAN";

        protected override CancelInvoiceRootCancelInvoice? BuildMaster(TriumphCsvRow row, TriumphCsvRecord<CancelInvoiceRootCancelInvoice> record)
        {
            string? invoiceNumber = row.Text(M_CancelInvoiceNumber, "作廢發票號碼", 10, required: true);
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
                CancelInvoiceNumber = invoiceNumber,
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

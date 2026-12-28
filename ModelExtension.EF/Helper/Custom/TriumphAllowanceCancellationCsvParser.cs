using ModelCore.Schema.EIVO;

#nullable enable annotations

namespace ModelCore.Helper.Custom
{
    /// <summary>
    /// Triumph 作廢折讓 CSV（規格 v7 第 4.4 節，依 BTB211W 格式擴充）轉 <see cref="CancelAllowanceRoot"/>。
    /// 本格式的 H 列第 2 欄為買方統一編號；賣方統一編號在 M 列第 4 欄。
    /// 第 9 欄 INDICATOR、第 10 欄 Data_ID（當次 SAP 作廢折讓單號）寫入擴充欄位
    /// <see cref="CancelAllowanceRootCancelAllowance.Indicator"/>、<see cref="CancelAllowanceRootCancelAllowance.OrderNo"/>，
    /// 最後存入 InvoiceAllowanceCancellation.Indicator／OrderNo。
    /// </summary>
    public class TriumphAllowanceCancellationCsvParser : TriumphCsvParserBase<CancelAllowanceRoot, CancelAllowanceRootCancelAllowance>
    {
        // M 列欄位（0 起算 = 規格欄序 - 1）
        private const int M_CancelAllowanceNumber = 1, M_AllowanceDate = 2, M_SellerId = 3, M_SellerName = 4, M_SellerAddress = 5,
            M_CancelDateTime = 6, M_CancelReason = 7, M_Indicator = 8, M_DataId = 9;

        protected override string ExpectedOperationType => "CAN_ALW";

        protected override string HeaderIdName => "買方統一編號";

        protected override CancelAllowanceRootCancelAllowance? BuildMaster(TriumphCsvRow row, TriumphCsvRecord<CancelAllowanceRootCancelAllowance> record)
        {
            string? allowanceNumber = row.Text(M_CancelAllowanceNumber, "作廢折讓證明單號碼", 16, required: true);
            string? allowanceDate = FormatDate(row.Date(M_AllowanceDate, "折讓證明單日期", true, DateFormat));
            string? sellerId = row.Text(M_SellerId, "賣方統一編號", 8, required: true);
            Keep(record, "SellerName", row.Text(M_SellerName, "賣方公司名稱", 60, required: true));
            Keep(record, "SellerAddress", row.Text(M_SellerAddress, "賣方公司地址", 100, required: true));
            var (cancelDate, cancelTime) = ReadDateTime(row, M_CancelDateTime, "折讓證明單作廢日期時間");
            string? cancelReason = row.Text(M_CancelReason, "折讓證明單作廢原因", 20, required: true);
            string? indicator = ReadIndicator(row, M_Indicator, record);
            string? dataId = ReadDataId(row, M_DataId, record);

            if (record.Errors.Count > 0)
            {
                return null;
            }

            return new CancelAllowanceRootCancelAllowance
            {
                CancelAllowanceNumber = allowanceNumber,
                AllowanceDate = allowanceDate,
                SellerId = sellerId,
                BuyerId = Result.HeaderId,
                CancelDate = cancelDate,
                CancelTime = cancelTime,
                CancelReason = cancelReason,
                Remark = string.Empty,
                // 存入 InvoiceAllowanceCancellation.Indicator／OrderNo
                Indicator = indicator,
                OrderNo = dataId,
                LineNo = record.Index,
                LineNoSpecified = true,
            };
        }

        protected override CancelAllowanceRoot BuildRoot(CancelAllowanceRootCancelAllowance[] items)
        {
            return new CancelAllowanceRoot { CancelAllowance = items };
        }

        public static TriumphCsvParseResult<CancelAllowanceRoot, CancelAllowanceRootCancelAllowance> ParseFile(string fileName)
        {
            return new TriumphAllowanceCancellationCsvParser().Parse(fileName);
        }
    }
}

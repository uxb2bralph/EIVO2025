#nullable disable

namespace ModelCore.Schema.EIVO
{
    /// <summary>
    /// 客製化擴充欄位（不在 xsd 產生的 B2CAllowanceCancellation.cs 內，避免重新產生時遺失）。
    /// 未填時為 null，XmlSerializer 不輸出該元素，其他客戶的 XML 不受影響。
    /// </summary>
    public partial class CancelAllowanceRootCancelAllowance
    {
        /// <summary>
        /// 分流註記（Triumph 作廢折讓 CSV 第9欄 INDICATOR），存入 InvoiceAllowanceCancellation.Indicator。
        /// </summary>
        public string Indicator;

        /// <summary>
        /// 當次作廢折讓單據號碼（Triumph 作廢折讓 CSV 第10欄 Data_ID，SAP 作廢折讓單號），存入 InvoiceAllowanceCancellation.OrderNo。
        /// </summary>
        public string OrderNo;
    }
}

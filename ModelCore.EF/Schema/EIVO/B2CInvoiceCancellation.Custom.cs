#nullable disable

namespace ModelCore.Schema.EIVO
{
    /// <summary>
    /// 客製化擴充欄位（不在 xsd 產生的 B2CInvoiceCancellation.cs 內，避免重新產生時遺失）。
    /// 未填時為 null，XmlSerializer 不輸出該元素，其他客戶的 XML 不受影響。
    /// </summary>
    public partial class CancelInvoiceRootCancelInvoice
    {
        /// <summary>
        /// 分流註記（Triumph 作廢發票 CSV 第10欄 INDICATOR），存入 InvoiceCancellation.Indicator。
        /// </summary>
        public string Indicator;

        /// <summary>
        /// 當次作廢單據號碼（Triumph 作廢發票 CSV 第11欄 Data_ID，SAP 作廢（沖銷）單號），存入 InvoiceCancellation.OrderNo。
        /// 與 <see cref="CancelDataNumber"/> 不同：後者是用來反查原發票的「原發票單據號碼」。
        /// </summary>
        public string OrderNo;
    }
}

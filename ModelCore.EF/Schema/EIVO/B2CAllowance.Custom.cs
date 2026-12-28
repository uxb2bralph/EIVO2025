#nullable disable

namespace ModelCore.Schema.EIVO
{
    /// <summary>
    /// 客製化擴充欄位（不在 xsd 產生的 B2CAllowance.cs 內，避免重新產生時遺失）。
    /// 未填時為 null，XmlSerializer 不輸出該元素，其他客戶的 XML 不受影響。
    /// </summary>
    public partial class AllowanceRootAllowance
    {
        /// <summary>
        /// 分流註記（Triumph 折讓 CSV M 列第14欄 INDICATOR），存入 InvoiceAllowance.Indicator。
        /// </summary>
        public string Indicator;

        /// <summary>
        /// 當次折讓單據號碼（Triumph 折讓 CSV M 列第15欄 Data_ID，SAP 貸項單號），存入 InvoiceAllowance.OrderNo。
        /// 與 <see cref="DataNumber"/> 不同：後者是用來反查原發票的「原發票單據號碼」。
        /// </summary>
        public string OrderNo;
    }
}

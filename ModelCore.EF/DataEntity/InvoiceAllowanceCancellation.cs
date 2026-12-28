using System;
using System.Collections.Generic;

namespace ModelCore.DataEntity;

/// <summary>
/// 作廢折讓主檔
/// </summary>
public partial class InvoiceAllowanceCancellation
{
    public int AllowanceID { get; set; }

    /// <summary>
    /// 作廢日期
    /// </summary>
    public DateTime? CancelDate { get; set; }

    /// <summary>
    /// 作廢折讓備註
    /// 作廢折讓時必填，填寫作廢原因
    /// </summary>
    public string? Remark { get; set; }

    public string? CancelReason { get; set; }

    /// <summary>
    /// 分流註記（Triumph 作廢折讓 CSV 第9欄 INDICATOR）
    /// </summary>
    public string? Indicator { get; set; }

    /// <summary>
    /// 作廢折讓單據號碼（Triumph 作廢折讓 CSV 第10欄 Data_ID，當次 SAP 作廢折讓單號）
    /// </summary>
    public string? OrderNo { get; set; }

    public virtual InvoiceAllowance Allowance { get; set; } = null!;
}

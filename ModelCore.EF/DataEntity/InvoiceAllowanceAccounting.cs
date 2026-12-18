using System;
using System.Collections.Generic;

namespace ModelCore.DataEntity;

public partial class InvoiceAllowanceAccounting
{
    /// <summary>
    /// Primary Key
    /// </summary>
    public int InvoiceID { get; set; }

    public int ItemID { get; set; }

    public int? Status { get; set; }

    public virtual InvoiceItem Invoice { get; set; } = null!;

    public virtual InvoiceAllowanceItem Item { get; set; } = null!;
}

namespace ModelCore.DTOs.Portable
{
    /// <summary>
    /// 折讓證明（InvoiceAllowance）可攜式資料模型，用於跨 AP / DB 實例轉移。
    /// 轉移範圍：主檔、Seller、Buyer、Extension、折讓品項，以及已作廢時的 InvoiceAllowanceCancellation。
    /// 原發票（InvoiceID）以 <see cref="Invoice"/> 參照，匯入端依發票號碼解析；找不到時保留空值。
    /// </summary>
    public class AllowancePortableDto
    {
        /// <summary>來源端 AllowanceID，僅供追蹤與分批，匯入時不使用。</summary>
        public int SourceAllowanceID { get; set; }

        public string? AllowanceNumber { get; set; }
        public byte? AllowanceType { get; set; }
        public DateTime? AllowanceDate { get; set; }
        public decimal? TotalAmount { get; set; }
        public decimal? TaxAmount { get; set; }
        /// <summary>賣方統編（字串欄位，非 FK）。</summary>
        public string? SellerId { get; set; }
        /// <summary>買方統編（字串欄位，非 FK）。</summary>
        public string? BuyerId { get; set; }
        public DateTime? IssueDate { get; set; }

        /// <summary>原發票參照（InvoiceAllowance.InvoiceID）。</summary>
        public PortableInvoiceRef? Invoice { get; set; }
        public PortableCurrencyRef? Currency { get; set; }

        public PortableDocumentDto Document { get; set; } = new();
        public PortablePartyDto? AllowanceSeller { get; set; }
        public PortablePartyDto? AllowanceBuyer { get; set; }
        public string? ExtraRemark { get; set; }
        /// <summary>已作廢時才有值。</summary>
        public AllowanceCancellationPortableDto? Cancellation { get; set; }
        public List<AllowanceItemPortableDto> Items { get; set; } = [];
    }

    /// <summary>
    /// 發票參照：以字軌 + 號碼 + 發票日期辨識（同號碼每兩年循環，需以日期區分期別）。
    /// </summary>
    public class PortableInvoiceRef
    {
        public string? TrackCode { get; set; }
        public string? No { get; set; }
        public DateTime? InvoiceDate { get; set; }
        public string? SellerReceiptNo { get; set; }
    }

    public class AllowanceCancellationPortableDto
    {
        public DateTime? CancelDate { get; set; }
        public string? CancelReason { get; set; }
        public string? Remark { get; set; }
    }

    public class AllowanceItemPortableDto
    {
        public short? No { get; set; }
        public string? InvoiceNo { get; set; }
        public DateTime? InvoiceDate { get; set; }
        public decimal? Piece { get; set; }
        public decimal? Piece2 { get; set; }
        public string? PieceUnit { get; set; }
        public string? PieceUnit2 { get; set; }
        public decimal? Amount { get; set; }
        public decimal? Amount2 { get; set; }
        public decimal? Tax { get; set; }
        public decimal? UnitCost { get; set; }
        public decimal? UnitCost2 { get; set; }
        public string? ItemNo { get; set; }
        public short? OriginalSequenceNo { get; set; }
        public string? OriginalDescription { get; set; }
        public byte? TaxType { get; set; }
        public string? Remark { get; set; }

        /// <summary>
        /// 原發票品項（ProductItemID）參照：以該品項所屬發票 + 品項序號（InvoiceProductItem.No）辨識。
        /// 匯入端找不到對應發票品項時保留空值。
        /// </summary>
        public PortableInvoiceRef? ProductItemInvoice { get; set; }
        public short? ProductItemNo { get; set; }
    }
}

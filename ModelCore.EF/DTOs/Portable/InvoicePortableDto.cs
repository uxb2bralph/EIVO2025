namespace ModelCore.DTOs.Portable
{
    /// <summary>
    /// 電子發票（InvoiceItem）可攜式資料模型，用於跨 AP / DB 實例轉移。
    /// 所有自動編號主鍵（InvoiceID、SellerID、TrackID、CurrencyID…）皆以業務識別值取代，
    /// 匯入端重新產生主鍵並解析參照。
    /// 轉移範圍：主檔、Seller、Buyer、AmountType、商品明細、Carrier、Donation、Extension、
    /// PurchaseOrder，以及已作廢時的 InvoiceCancellation。
    /// </summary>
    public class InvoicePortableDto
    {
        /// <summary>來源端 InvoiceID，僅供追蹤與分批，匯入時不使用。</summary>
        public int SourceInvoiceID { get; set; }

        public string? TrackCode { get; set; }
        public string? No { get; set; }
        public DateTime? InvoiceDate { get; set; }
        public string? CheckNo { get; set; }
        public string? Remark { get; set; }
        public byte? BuyerRemark { get; set; }
        public byte? CustomsClearanceMark { get; set; }
        public string? TaxCenter { get; set; }
        public DateTime? PermitDate { get; set; }
        public string? PermitWord { get; set; }
        public string? PermitNumber { get; set; }
        public string? Category { get; set; }
        public string? RelateNumber { get; set; }
        public byte? InvoiceType { get; set; }
        public string? GroupMark { get; set; }
        public string? DonateMark { get; set; }
        public string? RandomNo { get; set; }
        public byte? BondedAreaConfirm { get; set; }
        public string? PrintMark { get; set; }
        public int? ProcessType { get; set; }
        public bool? Revoked { get; set; }

        /// <summary>開立人（InvoiceItem.SellerID）。</summary>
        public PortableOrganizationRef? Seller { get; set; }
        /// <summary>受贈單位（InvoiceItem.DonationID）。</summary>
        public PortableOrganizationRef? Donation { get; set; }
        /// <summary>字軌（InvoiceItem.TrackID）。</summary>
        public PortableTrackRef? Track { get; set; }

        public PortableDocumentDto Document { get; set; } = new();
        public PortablePartyDto? InvoiceSeller { get; set; }
        public PortablePartyDto? InvoiceBuyer { get; set; }
        public InvoiceAmountPortableDto? Amount { get; set; }
        public InvoiceCarrierPortableDto? Carrier { get; set; }
        public InvoiceDonationPortableDto? InvoiceDonation { get; set; }
        public InvoiceExtensionPortableDto? Extension { get; set; }
        public InvoicePurchaseOrderPortableDto? PurchaseOrder { get; set; }
        /// <summary>已作廢時才有值。</summary>
        public InvoiceCancellationPortableDto? Cancellation { get; set; }
        public List<InvoiceProductPortableDto> Products { get; set; } = [];
    }

    /// <summary>字軌參照：以 TrackCode + Year + PeriodNo 辨識（對應唯一索引 IX_InvoiceTrackCode）。</summary>
    public class PortableTrackRef
    {
        public string TrackCode { get; set; } = "";
        public short Year { get; set; }
        public short PeriodNo { get; set; }
        public byte? InvoiceType { get; set; }
    }

    public class InvoiceAmountPortableDto
    {
        public byte? TaxType { get; set; }
        public decimal? SalesAmount { get; set; }
        public decimal? TaxAmount { get; set; }
        public decimal? TaxRate { get; set; }
        public decimal? TotalAmount { get; set; }
        public string? TotalAmountInChinese { get; set; }
        public decimal? DiscountAmount { get; set; }
        public decimal? Adjustment { get; set; }
        public decimal? OriginalCurrencyAmount { get; set; }
        public decimal? ExchangeRate { get; set; }
        public decimal? FreeTaxSalesAmount { get; set; }
        public decimal? ZeroTaxSalesAmount { get; set; }
        public byte? BondedAreaConfirm { get; set; }
        public string? ZeroTaxRateReason { get; set; }
        public PortableCurrencyRef? Currency { get; set; }
    }

    public class InvoiceCarrierPortableDto
    {
        public string CarrierType { get; set; } = "";
        public string? CarrierNo { get; set; }
        public string? CarrierNo2 { get; set; }
    }

    public class InvoiceDonationPortableDto
    {
        public string AgencyCode { get; set; } = "";
    }

    public class InvoiceExtensionPortableDto
    {
        public string? ExtraRemark { get; set; }
        public string? ProjectNo { get; set; }
        public string? PurchaseNo { get; set; }
        public byte? StampDutyFlag { get; set; }
    }

    public class InvoicePurchaseOrderPortableDto
    {
        public string? OrderNo { get; set; }
        public DateTime? PurchaseDate { get; set; }
        public PortableOrganizationRef? Seller { get; set; }
    }

    public class InvoiceCancellationPortableDto
    {
        public string? CancellationNo { get; set; }
        public DateTime? CancelDate { get; set; }
        public string? CancelReason { get; set; }
        public string? ReturnTaxDocumentNo { get; set; }
        public string? Remark { get; set; }
    }

    /// <summary>
    /// 發票商品（經 InvoiceDetails 關聯）。ProductID 不跨發票共用，故視為發票的子資料。
    /// </summary>
    public class InvoiceProductPortableDto
    {
        public string? Brief { get; set; }
        public List<InvoiceProductItemPortableDto> Items { get; set; } = [];
    }

    public class InvoiceProductItemPortableDto
    {
        public short? No { get; set; }
        public string? Spec { get; set; }
        public decimal? Piece { get; set; }
        public decimal? Piece2 { get; set; }
        public string? PieceUnit { get; set; }
        public string? PieceUnit2 { get; set; }
        public decimal? Weight { get; set; }
        public string? WeightUnit { get; set; }
        public decimal? UnitFreight { get; set; }
        public decimal? UnitCost { get; set; }
        public decimal? UnitCost2 { get; set; }
        public decimal? FreightAmount { get; set; }
        public decimal? CostAmount { get; set; }
        public decimal? CostAmount2 { get; set; }
        public decimal? OriginalPrice { get; set; }
        public string? Remark { get; set; }
        public string? RelateNumber { get; set; }
        public byte? TaxType { get; set; }
        public string? ItemNo { get; set; }
    }
}

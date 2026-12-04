namespace ModelCore.DTOs.Portable
{
    /// <summary>
    /// 可攜式資料檔（NDJSON）的表頭列。
    /// 檔案格式：第 1 行為表頭，其後每行一筆資料，最後一行為表尾（<see cref="PortableFooter"/>）。
    /// </summary>
    public class PortableHeader
    {
        public const string FormatName = "eivo-portable";
        public const int CurrentSchemaVersion = 1;

        /// <summary>固定為 "header"，供讀取端辨識。</summary>
        public string Type { get; set; } = "header";
        public string Format { get; set; } = FormatName;
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        /// <summary>資料種類，見 <see cref="PortableKind"/>。</summary>
        public string Kind { get; set; } = "";
        public DateTime ExportedAt { get; set; } = DateTime.Now;
        /// <summary>來源實例描述（例：伺服器/資料庫名稱），僅供追蹤。</summary>
        public string? Source { get; set; }
    }

    /// <summary>
    /// 可攜式資料檔的表尾列，用於驗證檔案完整性。
    /// </summary>
    public class PortableFooter
    {
        /// <summary>固定為 "footer"，供讀取端辨識。</summary>
        public string Type { get; set; } = "footer";
        public int Count { get; set; }
        /// <summary>所有資料列（UTF-8、不含換行）依序串接後的 SHA-256（十六進位小寫）。</summary>
        public string? Sha256 { get; set; }
    }

    public static class PortableKind
    {
        public const string Invoice = "Invoice";
        public const string Allowance = "Allowance";
    }

    /// <summary>
    /// 文件主檔（CDS_Document）可攜欄位。
    /// 流程狀態（CurrentStep、佇列、Log）不轉移，匯入端一律標為已完成、不上傳。
    /// </summary>
    public class PortableDocumentDto
    {
        public int? DocType { get; set; }
        public DateTime DocDate { get; set; }
        public int? ProcessType { get; set; }
        /// <summary>文件擁有者統編（DocumentOwner.OwnerID → Organization.ReceiptNo）。</summary>
        public string? OwnerReceiptNo { get; set; }
        public string? OwnerClientID { get; set; }
    }

    /// <summary>
    /// 營業人參照：跨實例以統編辨識，名稱/地址供匯入端自動建立 Organization 用。
    /// </summary>
    public class PortableOrganizationRef
    {
        public string ReceiptNo { get; set; } = "";
        public string? CompanyName { get; set; }
        public string? Addr { get; set; }
        public string? Phone { get; set; }
        public string? ContactEmail { get; set; }
    }

    /// <summary>
    /// 交易對象（InvoiceSeller / InvoiceBuyer / InvoiceAllowanceSeller / InvoiceAllowanceBuyer 共用欄位）。
    /// 原 SellerID/BuyerID 以 <see cref="Organization"/> 統編參照取代。
    /// </summary>
    public class PortablePartyDto
    {
        public string? ReceiptNo { get; set; }
        public string? Name { get; set; }
        public string? CustomerName { get; set; }
        public string? PostCode { get; set; }
        public string? Address { get; set; }
        public string? CustomerID { get; set; }
        public string? ContactName { get; set; }
        public string? Phone { get; set; }
        public string? EMail { get; set; }
        public string? Fax { get; set; }
        public string? PersonInCharge { get; set; }
        public string? RoleRemark { get; set; }
        /// <summary>僅 InvoiceBuyer 使用。</summary>
        public string? CustomerNumber { get; set; }
        /// <summary>僅 InvoiceBuyer 使用。</summary>
        public int? BuyerMark { get; set; }
        /// <summary>原關聯的營業人（BuyerID/SellerID）；為 null 表示原資料未關聯 Organization。</summary>
        public PortableOrganizationRef? Organization { get; set; }
    }

    /// <summary>
    /// 幣別參照：跨實例以 AbbrevName 辨識。
    /// </summary>
    public class PortableCurrencyRef
    {
        public int CurrencyID { get; set; }
        public string? AbbrevName { get; set; }
        public string? CurrencyName { get; set; }
        public string? FormatPattern { get; set; }
        public short? Decimals { get; set; }
    }
}

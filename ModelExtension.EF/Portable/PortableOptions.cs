using ModelCore.Locale;

namespace ModelCore.Portable
{
    public class PortableExportOptions
    {
        /// <summary>keyset 分批筆數（依 InvoiceID / AllowanceID 遞增），避免一次載入過多資料。</summary>
        public int BatchSize { get; set; } = 1000;
    }

    /// <summary>
    /// 目的端已有相同文件時的處理方式。
    /// （不提供覆寫：覆寫需刪除既有文件及其衍生文件、折讓、Log，風險高，需另行評估。）
    /// </summary>
    public enum PortableConflictPolicy
    {
        /// <summary>略過並記錄於結果，可重複執行同一檔案。</summary>
        Skip = 0,
        /// <summary>視為錯誤並記錄於結果。</summary>
        Fail = 1,
    }

    public class PortableImportOptions
    {
        /// <summary>每批筆數；每批一個交易。批次失敗時改逐筆重試以隔離錯誤資料。</summary>
        public int BatchSize { get; set; } = 200;

        public PortableConflictPolicy ConflictPolicy { get; set; } = PortableConflictPolicy.Skip;

        /// <summary>
        /// 匯入文件的 CDS_Document.CurrentStep。
        /// 預設 null：不在任何待處理步驟中（已完成）。匯入一律不寫入 DataProcessQueue，不會上傳財政部。
        /// </summary>
        public int? CompletedStep { get; set; } = null;

        /// <summary>
        /// 自動建立的 Organization 所設定的 OrganizationStatus.CurrentLevel。
        /// 預設「註記停用」，避免自動建立的營業人以正式會員身分出現在系統中；請管理者事後審核。
        /// </summary>
        public int AutoCreatedOrganizationLevel { get; set; } = (int)Naming.MemberStatusDefinition.Mark_To_Delete;
    }

    public enum PortableImportStatus
    {
        Imported = 0,
        Skipped = 1,
        Failed = 2,
    }

    public class PortableImportEntry
    {
        /// <summary>來源端 ID（SourceInvoiceID / SourceAllowanceID）。</summary>
        public int SourceID { get; set; }
        /// <summary>業務識別（發票：字軌+號碼；折讓：折讓單號）。</summary>
        public string? Key { get; set; }
        public PortableImportStatus Status { get; set; }
        /// <summary>匯入後目的端的 DocID。</summary>
        public int? TargetID { get; set; }
        public string? Message { get; set; }
    }

    public class PortableImportResult
    {
        public List<PortableImportEntry> Entries { get; } = [];
        /// <summary>匯入過程中自動建立的營業人統編，供管理者審核。</summary>
        public List<string> CreatedOrganizations { get; } = [];
        public List<string> CreatedTrackCodes { get; } = [];
        public List<string> CreatedCurrencies { get; } = [];

        public int ImportedCount => Entries.Count(e => e.Status == PortableImportStatus.Imported);
        public int SkippedCount => Entries.Count(e => e.Status == PortableImportStatus.Skipped);
        public int FailedCount => Entries.Count(e => e.Status == PortableImportStatus.Failed);
    }

    public class PortableFormatException(string message) : Exception(message);
}

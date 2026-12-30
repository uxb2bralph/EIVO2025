using CommonLib.Core.Utility;
using CommonLib.Utility.Properties;
using ModelCore.Locale;
using ModelCore.Models.ViewModel;
using ModelCore.Schema.TXN;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace InvoiceClient.Properties
{
    public partial class AppSettings : AppSettingsBase
    {
        static AppSettings()
        {
            _default = Initialize<AppSettings>(typeof(AppSettings).Namespace);
        }

        public AppSettings() : base()
        {

        }

        static AppSettings _default;
        public static AppSettings Default
        {
            get
            {
                return _default;
            }
        }

        public static void Reload()
        {
            Reload<AppSettings>(ref _default, typeof(AppSettings).Namespace);
        }

        public bool WatchSubDirectories { get; set; } = true;
        public ServiceInfo? @ServiceInfo { get; set; }
        public bool InstalledService { get; set; } = false;
        public bool UseMainForm { get; set; } = true;
        public String InvoiceViewUrlPattern { get; set; } = "http://localhost:5000/DataView/ShowInvoice?PrintCuttingLine=True&PaperStyle=A4&UseCustomView=True&ProcessType=C0401&DocID={0}";
        public String AllowanceViewUrlPattern { get; set; } = "http://localhost:5000/DataView/GetCustomerAllowancePDF?DocID={0}";
        public String[] InvoiceTxnPath { get; set; } = ["C:\\UXB2B_EIVO"];
        public string? ActivationKey { get; set; }
        public string AppCulture { get; set; } = "en-US";
        public string AppTitle { get; set; } = "Electronic Invoice Transmission Service-Store Client";
        public int AutoInvServiceInterval { get; set; } = 30;
        public bool AutoRetry { get; set; } = false;
        public int AutoWelfareInterval { get; set; } = 30;
        public string B2BCounterpartBusinessFolder { get; set; } = "B2B相對營業人";
        public string B2BUploadAllowanceCancellationFolder { get; set; } = "B2BCancelAllowance";
        public string B2BUploadAllowanceFolder { get; set; } = "B2BAllowance";
        public string B2BUploadBuyerInvoiceFolder { get; set; } = "BuyerInvoice";
        public string B2BUploadInvoiceCancellationFolder { get; set; } = "B2BCancelInvoice";
        public string B2BUploadInvoiceFolder { get; set; } = "B2BSellerInvoice";
        public string B2BUploadReceiptCancellationFolder { get; set; } = "CancelReceipt";
        public string B2BUploadReceiptFolder { get; set; } = "Receipt";
        public bool ClearTxnPath { get; set; } = false;
        public string? ClientID { get; set; }
        public string ConvertDataToAllowance { get; set; } = "http://localhost:5000/DataView/ConvertDataToAllowance";
        public string CsvEncoding { get; set; } = "Big5";
        public string DisplayName { get; set; } = "電子發票用戶端傳輸服務(EIVO03)";
        public string DownloadAllowanceCancellationFolder { get; set; } = "傳送大平台資料\\作廢折讓";
        public string DownloadAllowanceFolder { get; set; } = "傳送大平台資料\\折讓";
        public string DownloadDataFolder { get; set; } = "傳送大平台資料";
        public bool DownloadDataInAbsolutePath { get; set; } = false;
        public string DownloadInvoiceCancellationFolder { get; set; } = "傳送大平台資料\\作廢發票";
        public string DownloadInvoiceFolder { get; set; } = "傳送大平台資料\\發票";
        public string DownloadInvoiceMailTracking { get; set; } = "InvoiceMailTracking";
        public string DownloadInvoiceMapping { get; set; } = "InvoiceMap";
        public string DownloadInvoiceReturnedMail { get; set; } = "ReturnedMail";
        public string DownloadSaleInvoiceFolder { get; set; } = "InvoicePDF";
        public string DownloadWinningFolder { get; set; } = "BonusInvoice";
        public bool EnableB2BAutoReceiving { get; set; } = false;
        public bool EnableFailedUploadAlert { get; set; } = false;
        public int FileWatcherProcessCount { get; set; } = 0;
        public string InvoicePDFZipPrefix { get; set; } = "taiwan_uxb2b_scanned_gui_pdf_";
        public bool IsAutoInvService { get; set; } = true;
        public bool IsAutoWelfare { get; set; } = false;
        public string MainTabs { get; set; } = "InvoiceClient.MainContent.SystemConfigTab, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null;";
        public int MaxFileCountInPDFZip { get; set; } = 1024;
        public int MaxWaitingTurns { get; set; } = 1;
        public string OutputEncoding { get; set; } = "utf-8";
        public bool OutputEncodingWithoutBOM { get; set; } = false;
        public int PackerCycleDelayInSeconds { get; set; } = 20;
        public string PDFGeneratorOutput { get; set; } = "E:\\UXB2B_EIVO_GOOGLE\\ZipInvoice";
        public int PGPWaitingForExitInMilliSeconds { get; set; } = 30000;
        public int ProcessArrayCount { get; set; } = 0;
        public int ProcessArrayIndex { get; set; } = 0;
        public int ProcessCount { get; set; } = 0;
        public bool ResponseUpload { get; set; } = true;
        public bool RetryCancellationWhenInvoiceNotFound { get; set; } = false;
        public bool RetryOnConnectException { get; set; } = false;
        public string RootCA { get; set; } = "UXB2B Certificate Center.cer";
        public string? SellerReceiptNo { get; set; }
        public string[]? ServerInspector { get; set; } = 
            [
                "InvoiceClient.Agent.VacantInvoiceNoInspector, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
                "InvoiceClient.Agent.ExcelResponseInspector, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
                "InvoiceClient.Agent.InvoiceMappingInspector, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
                "InvoiceClient.Agent.B2BInvoiceInspector, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
                "InvoiceClient.Agent.InvoiceMailTrackingInspector, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
                "InvoiceClient.Agent.InvoicePDFInspector, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
                "InvoiceClient.Agent.AllowancePDFGenerator, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
                "InvoiceClient.Agent.InvoiceServerInspector, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
            ];
        public string ServiceName { get; set; } = "EIVO03ClientService(Product)";
        public string? SignerCspName { get; set; }
        public string? SignerKeyPassword { get; set; }
        public string SignerSubjectName { get; set; } = "UXSigner";
        public string TrackCodeFolder { get; set; } = "InvoiceTrackCode";
        public string[]? TransferManager { get; set; } =
            [
                "InvoiceClient.TransferManagement.POSInvoiceTransferManager, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",	/* POS機整合 */
                "InvoiceClient.TransferManagement.MIGInvoiceTransferManagerV2, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",	/* MIG格式 */
                "InvoiceClient.TransferManagement.CsvInvoiceTransferManagerV2, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",	/* CSV格式 */
                "InvoiceClient.TransferManagement.InvoiceTransferManagerForAgent, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",	/* XML格式 */
                "InvoiceClient.TransferManagement.InvoiceBusinessTransferManager, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",	/* B2B相對營業人CSV格式 */
                "InvoiceClient.TransferManagement.BranchTrackTransferManager, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",	/* 營業人配號區段 */
                "InvoiceClient.TransferManagement.B2BInvoiceTransferManager, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",	/* B2B XML格式 */
                "InvoiceClient.TransferManagement.XlsxInvoiceTransferManager, InvoiceClient, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",	/* EXCEL格式 */
            ];
        public string UploadAllowanceCancellationFolder { get; set; } = "CancelAllowance";
        public string UploadAllowanceFolder { get; set; } = "Allowance";
        public string UploadAttachment { get; set; } = "http://localhost:5000/Published/UploadAttachmentForGoogle.ashx";
        public string UploadAttachmentFolder { get; set; } = "Attachment";
        public string UploadBranchTrackFolder { get; set; } = "InvoiceNoAssignment";
        public string UploadCsvAllowanceCancellationFolder { get; set; } = "CancelAllowance_csv";
        public string UploadCsvAllowanceFolder { get; set; } = "Allowance_csv";
        public string UploadCsvBuyerFolder { get; set; } = "B2B相對營業人_csv";
        public string UploadCsvInvoiceCancellationFolder { get; set; } = "CancelInvoice_csv";
        public string UploadCsvInvoiceFolder { get; set; } = "Invoice_csv";
        public string UploadCustomerCsvInvoiceFolder { get; set; } = "InvoiceFull_csv";
        public string UploadInvoiceCancellationFolder { get; set; } = "CancelInvoice";
        public string UploadInvoiceEnterprise { get; set; } = "Enterprise";
        public string UploadInvoiceFolder { get; set; } = "Invoice";
        public string UploadPreInvoiceFolder { get; set; } = "PreInvoice";
        public string UploadSellerInvoiceFolder { get; set; } = "SellerInvoice";
        public string VacantInvoiceNoFolder { get; set; } = "VacantInvoiceNo";
        public int WaitingSeconds { get; set; } = 300;
        public int WatcherProcessDelayInSeconds { get; set; } = 5;
        public string WelfareInfoFolder { get; set; } = "SWA";
        public int WS_TimeoutInMilliSeconds { get; set; } = 300000;
        /// <summary>
        /// 是否信任所有伺服器 SSL 憑證(不驗證憑證鏈、名稱、有效期)。
        /// 僅在伺服端使用內部 CA／自簽憑證或測試環境時才開啟；正式環境請維持 false。
        /// </summary>
        public bool TrustAllServerCertificates { get; set; } = false;
        public string ZipInvoice { get; set; } = "ZipInvoice";
        public string InvoiceClient_WS_Invoice_eInvoiceServiceClient { get; set; } = "http://localhost:5000/api/InvoiceService";
        public LocalSettings? TurnkeyCSVSettings { get; set; }
        public LocalSettings? TurnkeyExchangeCSVSettings { get; set; }
        /// <summary>Triumph CSV（介面規格 v7）各類資料夾名稱與發票列印設定，供 TriumphCSVTransferManager 使用。</summary>
        public TriumphLocalSettings? TriumphCSVSettings { get; set; }
        public AllowancePDFGeneratorSettings? AllowancePDFGeneratorSettings { get; set; }
        /// <summary>
        /// SftpResourceInspector 的 SFTP 下載來源，可設定多組。
        /// </summary>
        public SftpResourceSettings[]? SftpResources { get; set; }
    }

    public class SftpResourceSettings
    {
        /// <summary>主機，可帶連接埠，如 sftp.example.com:2222；未指定時為 22。</summary>
        public string Host { get; set; } = null!;
        public string User { get; set; } = null!;
        /// <summary>KeyAuth == false：登入密碼；KeyAuth == true：私鑰檔路徑，空白則使用 %USERPROFILE%\.ssh\id_ed25519|id_ecdsa|id_rsa。</summary>
        public string? Password { get; set; }
        /// <summary>遠端目錄；空白為登入帳號的預設目錄。</summary>
        public string? RemotePath { get; set; }
        /// <summary>本地目的目錄。</summary>
        public string LocalPath { get; set; } = null!;
        public bool KeyAuth { get; set; } = false;
        /// <summary>暫停此來源而不需刪除設定。</summary>
        public bool Disabled { get; set; } = false;
    }

    public class AllowancePDFGeneratorSettings
    {
        public String AllowancePDFStore { get; set; } = Path.Combine(Logger.LogPath, "AllowancePDF");
        public String BucklePrefix { get; set; } = "taiwan_uxb2b_scanned_sac_pdf_";
    }

    public class LocalSettings
    {
        public string? Invoice { get; set; }
        public string? InvoiceExchange { get; set; }
        public string? InvoiceCancellation { get; set; }
        public string? Allowance { get; set; }
        public string? AllowanceCancellation { get; set; }
    }

    public class TriumphLocalSettings : LocalSettings
    {
        /// <summary>發票列印資料夾名稱：開立發票的回覆 XML 存入此處，列印 html 產生於同名的 (Response) 資料夾。</summary>
        public string PreparedInvoice { get; set; } = "PreparedInvoice";
        /// <summary>發票列印資料夾（含列印 html）的檔案等待秒數，不受全域 WaitingSeconds 影響；0 表示不等待。</summary>
        public int PreparedInvoiceWaitingSeconds { get; set; } = 5;
        /// <summary>需列印的 INDICATOR（分流註記）值，如 ["OT"]；空白表示都不列印。</summary>
        public string[] EnablePrintIndicator { get; set; } = [];
        /// <summary>伺服端 /DataView/ReviewInvoice 完整網址；空白則依 InvoiceClient_WS_Invoice_eInvoiceServiceClient 推得同一站台。</summary>
        public string? ReviewInvoiceUrl { get; set; }
        /// <summary>
        /// 呼叫 /DataView/ReviewInvoice 時附帶的列印樣式參數，只傳送 RenderStyleViewModel 本身宣告且有值的欄位
        /// （PaperStyle、PrintCuttingLine、UseCustomView、IsPDF…），繼承的查詢欄位（KeyID、DocID…）不會傳送。
        /// PaperStyle 須賣方已啟用「POS列印」才有效，否則伺服端一律改用 CBE 樣式。
        /// IsPDF 為 true 時 html 不含 window.print()；自動列印必須如此，否則會與 POSPrintWatcher 的列印衝突而印不出來。
        /// </summary>
        public RenderStyleViewModel? RenderStyle { get; set; } = new() { PaperStyle = "POS", IsPDF = true };
    }
}

using CommonLib.Core.Utility;
using CommonLib.Utility;
using CommonLib.Utility.Properties;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ModelExtension.Properties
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
        public static AppSettings Default => _default;

        public static void Reload()
        {
            Reload<AppSettings>(ref _default, typeof(AppSettings).Namespace);
        }

        public String LineToken { get; set; } = "Hp41egh8G3O4rDKXL3TxwrB4gWtuGh87ZNfYTxdr1Ls";
        public String LineNotify { get; set; } = "https://notify-api.line.me/api/notify";
        public string BuyerOrderPrefix { get; set; } = "30";
        public string CsvUploadEncoding { get; set; } = "Big5";
        public string DefaultUILanguage { get; set; } = "zh-TW";
        public string DefaultUserCarrierType { get; set; } = "3J0001";
        public int EIVO_Service { get; set; } = 1;
        public bool EnableGovPlatform { get; set; } = true;
        public bool EnableEIVOPlatform { get; set; } = true;
        public bool EnableJobScheduler { get; set; } = true;
        public string ExceptionNotificationUrl { get; set; } = "~/Notification/DataUploadExceptionList";
        public string GenerateMemberCodeUrl { get; set; } = "~/Published/GenerateMemberCode.ashx";
        public string MailServer { get; set; } = "localhost";
        public int MaxResponseCountPerBatch { get; set; } = 1024;
        public string ReplyTo { get; set; } = "it_test@uxb2b.com";
        public string ServiceMailBox { get; set; } = "e-invoicevasc@uxb2b.com";
        public bool ShowAuthorizationNoInMail { get; set; } = true;
        public string SystemAdmin { get; set; } = "ifsadmin";
        public string TaskCenterUrl { get; set; } = "https://egui.uxifs.com/TaskCenter";
        public string ThermalPOS { get; set; } = "0 0 162 792";
        public string WebMaster { get; set; } = "系統管理員 <invoice_test@uxb2b.com>";
        public int UserTimeoutInMinutes = 20160;
        public int SessionTimeoutInMinutes = 180;
        public int ResourceMaxWidth = 300;
        public String StoreRoot { get; set; } = "WebStore";
        public String AttachmentTempStore { get; set; } = "TempAttachment";
        public String A0101Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\A0101\\SRC";
        public String A0102Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\A0102\\SRC";
        public String A0301Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\A0301\\SRC";
        public String A0302Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\A0302\\SRC";
        public String B0101Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\B0101\\SRC";
        public String B0102Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\B0102\\SRC";
        public String B0201Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\B0201\\SRC";
        public String B0202Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\B0202\\SRC";
        public String A0201Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\A0201\\SRC";
        public String A0202Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BEXCHANGE\\A0202\\SRC";
        public String A1401Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BSTORAGE\\A1401\\SRC";
        public String B1401Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2BSTORAGE\\B1401\\SRC";
        public String F0401Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2SSTORAGE\\F0401\\SRC";
        public String F0501Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2SSTORAGE\\F0501\\SRC";
        public String G0401Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2SSTORAGE\\G0401\\SRC";
        public String G0501Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2SSTORAGE\\G0501\\SRC";
        public String E0401Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2CSTORAGE\\E0401\\SRC";
        public String E0402Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2CSTORAGE\\E0402\\SRC";
        public String F0701Outbound { get; set; } = "C:\\EINVTurnkey\\UpCast\\B2SSTORAGE\\F0701\\SRC";
        public string UploadedFilePath { get; set; } = "TempForPDF";
        public int CommonParallelProcessCount { get; set; } = 16;
        public int TaskDelayInMilliseconds { get; set; } = 5000;
        public double SessionTimeout { get; set; } = 20;
        public String EINVTurnkeyRoot { get; set; } = "C:\\EINVTurnkey";
        public int UserPasswordValidDays { get; set; } = 180;
        /// <summary>登入失敗與寄信頻率的計次時間窗（分鐘）；以下各上限設為 0 表示不限制。</summary>
        public int LoginFailureWindowInMinutes { get; set; } = 15;
        /// <summary>同一帳號、同一來源 IP 的登入失敗上限。</summary>
        public int LoginFailureLimitPerAccountAndIP { get; set; } = 5;
        /// <summary>同一帳號不分來源的登入失敗上限；設得較寬，避免他人故意鎖住帳號。</summary>
        public int LoginFailureLimitPerAccount { get; set; } = 20;
        /// <summary>同一來源 IP 不分帳號的登入失敗上限。</summary>
        public int LoginFailureLimitPerIP { get; set; } = 50;
        /// <summary>同一帳號同一種帳號信件（重設密碼、啟用、兩步驟驗證）的寄送上限。</summary>
        public int AccountMailLimitPerAccount { get; set; } = 3;
        /// <summary>同一來源 IP 匿名要求帳號信件的上限。</summary>
        public int AccountMailLimitPerIP { get; set; } = 10;
        /// <summary>帳號啟用與重設密碼連結的有效時數。</summary>
        public int ResetLinkValidHours { get; set; } = 24;
        public string EV8D_ID { get; set; } = "";
        public string EV8D_PASSWORD { get; set; } = "";
        public String EV8D_SMS { get; set; } = "http://api.every8d.com/API21/SOAP/SMS.asmx";
        public double MinimumCreditAlert { get; set; } = 100;
        public String HostUrl { get; set; } = "http://localhost:5000";
        public decimal DefaultTaxRate { get; set; } = 0.05M;
        public String NotifyIssuedInvoiceUrl { get; set; } = "https://egui.uxifs.com/eivo2025/Notification/IssueC0401";
        public String NotifyWinningInvoiceUrl { get; set; } = "https://egui.uxifs.com/eivo2025/Notification/IssueWinningInvoice";
        public String NotifyLowerInvoiceNoStockUrl { get; set; } = "https://egui.uxifs.com/eivo2025/Notification/NotifyLowerInvoiceNoStock";
        public String NotifyIssuedAllowanceUrl { get; set; } = "https://egui.uxifs.com/eivo2025/Notification/IssueAllowance";
        public String NotifyIssuedInvoiceCancellationUrl { get; set; } = "https://egui.uxifs.com/eivo2025/Notification/IssueC0501";
        public String NotifyIssuedAllowanceCancellationUrl { get; set; } = "https://egui.uxifs.com/eivo2025/Notification/IssueAllowanceCancellation";
        public String NotifyIssuedA0401Url { get; set; } = "https://egui.uxifs.com/eivo2025/Notification/IssueA0401";
        public String NotifyToReceiveA0401Url { get; set; } = "https://egui.uxifs.com/eivo2025/Notification/NotifyToReceiveA0401";
        public String NotifyCommissionedToReceiveA0401Url { get; set; } = "https://egui.uxifs.com/eivo2025/Notification/CommissionedToReceiveA0401";
        public String ReviewInvoice { get; set; } = "https://egui.uxifs.com/eivo2025/DataView/ReviewInvoice";
        public String InvoicePdfUrl { get; set; } = "https://egui.uxifs.com/eivo2025/DataView/ReviewInvoiceAsPDF";
        public String ReviewAllowance { get; set; } = "https://egui.uxifs.com/eivo2025/DataView/ReviewAllowance";
        public String AllowancePdfUrl { get; set; } = "https://egui.uxifs.com/eivo2025/DataView/ReviewAllowanceAsPDF";
        public String ShowInvoiceUrl { get; set; } = "https://egui.uxifs.com/eivo2025/DataView/ShowInvoice";
        public String ShowAllowanceUrl { get; set; } = "https://egui.uxifs.com/eivo2025/DataView/ShowAllowance";
        public String MailQueuePath { get; set; } = Path.Combine(Logger.LogPath, "MailQueue").CheckStoredPath();
        public String MailReadyPath { get; set; } = Path.Combine(Logger.LogPath, "MailReady").CheckStoredPath();
        public int ProcessRequestExecutionInSeconds { get; set; } = 5 * 60;
    }
}
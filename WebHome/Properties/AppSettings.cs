using CommonLib.Core.Utility;
using CommonLib.Utility.Properties;
using CommonLib.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace WebHome.Properties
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

        public String ApplicationPath { get; set; } = "";
        public double SessionTimeoutInMinutes { get; set; } = 20;
        public double LoginExpireMinutes { get; set; } = 1440 * 7;
        public String LoginUrl { get; set; } = "/Account/Login";
        public String LogoutUrl { get; set; } = "/Account/Logout";
        public bool UseGoogleAuthenticator { get; set; } = false;
        public int EIVO_Service { get; set; } = 1;
        public string DefaultUILanguage { get; set; } = "zh-TW";
        public string ThermalPOS { get; set; } = "0 0 162 792";

        public MonthlyBilling Billing { get; set; } = new MonthlyBilling { };
        public String InvoiceCarrierProviderID { get; set; } = "70762419";
        public String GovCarrierVerrificationUrl { get; set; } = "https://wwwtest.einvoice.nat.gov.tw/APCONSUMER/BTC101I/";
        public String GovCarrierLocalVerrificationUrl { get; set; } = "https://wwwtest.einvoice.nat.gov.tw/APCONSUMER/BTC103I/";
        public String GovApiKeyBase64 { get; set; } = "99Xzi1nA0nn7TdTBYsylZg==";
        public decimal Zoom { get; set; } = 100;
        public InvoiceNumberApplySetting InvoiceNumberApplySetting = new InvoiceNumberApplySetting();
        public IEnumerable<InvoiceNumberApplyWordSetting> InvoiceNumberApplyWordSetting { get; set; }
        public string ExceptionNotificationUrl { get; internal set; } = "~/Notification/DataUploadExceptionList";
        public string[] AllowCORS { get; set; } = { "http://localhost:5000", "http://localhost:5050", "https://egui.uxifs.com", "https://eguitest.uxifs.com" };
        /// <summary>
        /// 反向代理 IP；設定後只接受這些來源轉送的 X-Forwarded-For，空白則只信任本機。位於其他主機的代理之後時必須設定。
        /// </summary>
        public string[] KnownProxies { get; set; } = [];
        /// <summary>
        /// 記錄資料異動前後值（dbo.EntityChangeLog）的實體類別名稱；清空即停用。
        /// </summary>
        public string[] AuditEntityTypes { get; set; } =
        [
            // 帳號與權限
            "UserProfile", "UserProfileStatus", "UserProfileExtension", "UserRole", "UserAuth",
            // 營業人
            "Organization", "OrganizationStatus", "OrganizationExtension", "OrganizationCategory",
            "OrganizationSettings", "OrganizationCustomSetting", "OrganizationBranch", "OrganizationToken",
            "MasterOrganization", "BusinessRelationship", "InvoiceIssuerAgent", "EnterpriseGroupMember",
            "CustomSmtpHost", "POSDevice",
            // 字軌與配號
            "InvoiceTrackCode", "InvoiceTrackCodeAssignment", "InvoiceNoInterval", "InvoiceNoMainAssignment",
            "InvoicePeriodExchangeRate",
        ];
        /// <summary>單次存檔異動超過此筆數時，每個資料表 / 動作只記一筆摘要。</summary>
        public int AuditEntityBatchLimit { get; set; } = 200;
        /// <summary>ProcessorUnit 自動更新套件的發佈目錄；相對路徑以站台根目錄為準。</summary>
        public string ProcessorUnitReleasePath { get; set; } = "App_Data/ProcessorUnit";
    }

    public class InvoiceNumberApplySetting
    {
        public InvoiceNumberApplySetting()
        {
            ApplyFileBaseFolder = Path.Combine(Logger.LogPath, "InvoiceNumberApply").CheckStoredPath();
        }

        public string ApplyFileBaseFolder { get; private set; }
        public string WordTemplateFolder { get; set; } = Path.Combine(AppSettings.AppRoot, "resource", "InvoiceNumberApply");
        public string GetWordTemplateFilePath(string wordFileName)
        {
            return Path.Combine(AppSettings.AppRoot, WordTemplateFolder, wordFileName);
        }

        public string ApplyFileBackupFolder { get; set; } = Path.Combine(Logger.LogPath, "history").CheckStoredPath();
        public string ApplyFileNameFormat { get; set; } = "{0}.json";
        public string GetApplyFileName(string businessId) { return string.Format(ApplyFileNameFormat, businessId); }
        public string GetApplyFilePath(string businessId) { return Path.Combine(ApplyFileBaseFolder, GetApplyFileName(businessId)); }

        public string ZipFileNameFormat { get; set; } = "{0}.zip";
        public string GetZipFileName(string businessId) { return string.Format(ZipFileNameFormat, businessId); }
        public string GetZipFilePath(string businessId) { return Path.Combine(ApplyFileBaseFolder, GetZipFileName(businessId)); }
        public string? ApplyFileNameFormatReg { get; set; }
        public bool NotifyEnable { get; set; }
        public IEnumerable<InvoiceNumberApplySysSupplier>? SysSupplier { get; set; }
        public IEnumerable<InvoiceNumberApplyPaperTestSet>? PaperTestSet { get; set; }
    }

    public class InvoiceNumberApplyWordSetting
    {
        public string ID { get; set; }
        public string OutputName { get; set; }
        public string TemplateFileName { get; set; }

        public override string ToString()
        {
            return
                "ID=" + ID +
                "OutputName=" + OutputName +
                "TemplateFileName=" + TemplateFileName;
        }
    }

    public class InvoiceNumberApplyPaperTestSet
    {
        public string ID { get; set; }
        public string TestBusinessName { get; set; }
        public string SubmitBusinessName { get; set; }
        public string ReportNo { get; set; }
        public string PaperName { get; set; }
        public string PaperNo { get; set; }

        public string ReportDate { get; set; }
        public override string ToString()
        {
            return
                "ID=" + ID +
                "TestBusinessName=" + TestBusinessName +
                "SubmitBusinessName=" + SubmitBusinessName +
                "ReportNo=" + ReportNo +
                "PaperName=" + PaperName +
                 "PaperNo=" + PaperNo +
                 "ReportDate=" + ReportDate;
        }
    }

    public class InvoiceNumberApplySysSupplier
    {
        public string ID { get; set; }
        public string BusinessID { get; set; }
        public string No { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }

        public override string ToString()
        {
            return
                "ID=" + ID +
                "BusinessID=" + BusinessID +
                "No=" + No +
                "Name=" + Name +
                "Version=" + Version;
        }
    }

    public class MonthlyBilling
    {
        public int BillingDay { get; set; } = 5;
    }


}
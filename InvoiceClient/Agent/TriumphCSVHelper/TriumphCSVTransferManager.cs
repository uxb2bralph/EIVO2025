using System.Text;

using InvoiceClient.Helper;
using InvoiceClient.Properties;
using InvoiceClient.TransferManagement;

namespace InvoiceClient.Agent.TriumphCSVHelper
{
    /// <summary>
    /// Triumph CSV（介面規格 v7）傳輸管理，客製化版的 <see cref="TurnkeyCSVHelper.TurnkeyCSVTransferManager"/>。
    /// 規格只有開立、作廢、折讓、作廢折讓四種，沒有交換發票（A0101）。
    /// 在 App.settings.json 的 TransferManager 清單加入
    /// "InvoiceClient.Agent.TriumphCSVHelper.TriumphCSVTransferManager, InvoiceClient" 即可啟用；
    /// 不要和 TurnkeyCSVTransferManager 共用同一組資料夾名稱。
    /// </summary>
    public class TriumphCSVTransferManager : ITransferManager
    {
        protected InvoiceWatcher? _InvoiceWatcher;
        protected InvoiceWatcher? _CancellationWatcher;
        protected InvoiceWatcher? _AllowanceWatcher;
        protected InvoiceWatcher? _AllowanceCancellationWatcher;
        protected InvoiceWatcher? _PreparedInvoiceWatcher;
        protected TriumphLocalSettings _Settings;

        public ITabWorkItem? WorkItem { get; set; }

        public TriumphCSVTransferManager()
        {
            var settings = AppSettings.Default.TriumphCSVSettings;
            if (settings == null)
            {
                // 資料夾名稱依規格 v7 第 4 章
                AppSettings.Default.TriumphCSVSettings = settings = new TriumphLocalSettings()
                {
                    Invoice = "Invoice_csv",
                    InvoiceCancellation = "CancelInvoice_csv",
                    Allowance = "Allowance_csv",
                    AllowanceCancellation = "CancelAllowance_csv"
                };
                AppSettings.Default.Save();
            }
            _Settings = settings;
        }

        public virtual void EnableAll(String fullPath)
        {
            // 先建立列印資料夾，TriumphInvoiceWatcher 才能存入回覆 XML
            string preparedInvoicePath = Path.Combine(fullPath, _Settings.PreparedInvoice);
            _PreparedInvoiceWatcher = new TriumphPreparedInvoiceWatcher(preparedInvoicePath)
            {
                WaitingSeconds = _Settings.PreparedInvoiceWaitingSeconds,
            };
            _PreparedInvoiceWatcher.StartUp();

            _InvoiceWatcher = new TriumphInvoiceWatcher(Path.Combine(fullPath, _Settings.Invoice!))
            {
                PreparedInvoicePath = preparedInvoicePath,
            };
            _InvoiceWatcher.StartUp();

            _CancellationWatcher = new TriumphInvoiceCancellationWatcher(Path.Combine(fullPath, _Settings.InvoiceCancellation!));
            _CancellationWatcher.StartUp();

            _AllowanceWatcher = new TriumphAllowanceWatcher(Path.Combine(fullPath, _Settings.Allowance!));
            _AllowanceWatcher.StartUp();

            _AllowanceCancellationWatcher = new TriumphAllowanceCancellationWatcher(Path.Combine(fullPath, _Settings.AllowanceCancellation!));
            _AllowanceCancellationWatcher.StartUp();
        }

        public void PauseAll()
        {
            _InvoiceWatcher?.Dispose();
            _CancellationWatcher?.Dispose();
            _AllowanceWatcher?.Dispose();
            _AllowanceCancellationWatcher?.Dispose();
            _PreparedInvoiceWatcher?.Dispose();
        }

        public String ReportError()
        {
            StringBuilder sb = new StringBuilder();

            if (_InvoiceWatcher != null)
                sb.Append(_InvoiceWatcher.ReportError());

            if (_CancellationWatcher != null)
                sb.Append(_CancellationWatcher.ReportError());

            if (_AllowanceWatcher != null)
                sb.Append(_AllowanceWatcher.ReportError());

            if (_AllowanceCancellationWatcher != null)
                sb.Append(_AllowanceCancellationWatcher.ReportError());

            if (_PreparedInvoiceWatcher != null)
                sb.Append(_PreparedInvoiceWatcher.ReportError());

            return sb.ToString();
        }

        public void SetRetry()
        {
            _InvoiceWatcher?.Retry();
            _CancellationWatcher?.Retry();
            _AllowanceWatcher?.Retry();
            _AllowanceCancellationWatcher?.Retry();
            _PreparedInvoiceWatcher?.Retry();
        }

        public Type UIConfigType
        {
            get { return typeof(InvoiceClient.MainContent.MIGInvoiceConfig); }
        }
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelCore.InvoiceManagement.InvoiceProcess;

namespace WebHome.Infrastructure.BackgroundTasks
{
    /// <summary>
    /// 背景定期觸發 ModelExtension 的郵件佇列派工（InvoiceHandler.MailDispatcher）。
    ///
    /// 背景：InvoiceProcessController 等處「重送開立/作廢/中獎通知」時，只把 *.json 寫入
    /// App_Data 設定的 MailQueuePath（logs\MailQueue）就回傳 success，實際寄送由 MailDispatcher
    /// 把檔案搬到 MailReady、POST 到 Notification 端點（由檢視表邏輯送 SMTP）完成。
    /// 但 MailDispatcher 原本只有 EIVOConsole（獨立背景程式）會呼叫 Notify() 啟動；
    /// WebHome 單獨執行時沒有人啟動派工，佇列檔案會一直累積、永遠不會送出，
    /// 畫面卻仍顯示「Email通知已重送!!」。
    ///
    /// 本服務在 WebHome 內自行啟動並看門式地週期呼叫 InvoiceHandler.SendMailNotification()：
    /// MailDispatcher 本身設定 MilliSecondsWait（預設 5000ms），第一次 Notify() 後會自我續排；
    /// 這裡再定期補呼叫，避免自我續排鏈因故中斷。QueuedProcessHandler 具 reentrant 保護
    /// （busyCount/MaxWaitingCount），重複呼叫是安全的；若 EIVOConsole 同時運行，
    /// 檔案以 File.Move 原子性地從 MailQueue 搬走，不會重複寄送。
    /// </summary>
    public class MailQueueDispatcherService : BackgroundService
    {
        // 啟動後先等host完成初始化（AppSettings/DB 等）再開始派工。
        private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(5);

        // MailDispatcher 自我續排週期（TaskDelayInMilliseconds，預設 5000ms）之外的看門週期。
        private static readonly TimeSpan WatchdogInterval = TimeSpan.FromSeconds(30);

        private readonly ILogger<MailQueueDispatcherService> _logger;

        public MailQueueDispatcherService(ILogger<MailQueueDispatcherService> logger)
        {
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("MailQueueDispatcherService started: will kick InvoiceHandler.SendMailNotification() periodically.");

            try
            {
                await Task.Delay(StartupDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    InvoiceHandler.SendMailNotification();
                }
                catch (Exception ex)
                {
                    // 派工啟動失敗不讓 host 倒掉；下一輪看門再試。
                    _logger.LogError(ex, "Kick InvoiceHandler.SendMailNotification() failed.");
                }

                try
                {
                    await Task.Delay(WatchdogInterval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            _logger.LogInformation("MailQueueDispatcherService stopping.");
        }
    }
}
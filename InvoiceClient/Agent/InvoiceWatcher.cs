using CommonLib.Core.Utility;
using CommonLib.Helper;
using CommonLib.Utility;
using InvoiceClient.Helper;
using InvoiceClient.Properties;
using InvoiceClient.TransferManagement;
using ModelCore.Locale;
using ModelCore.Schema.EIVO;
using ModelCore.Schema.TXN;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.ServiceModel;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;


namespace InvoiceClient.Agent
{
    public class InvoiceWatcher : IDisposable
    {
        protected String _failedTxnPath;
        protected String _inProgressPath;
        protected String _ResponsedPath;
        protected String _requestPath;
        protected bool _retryConnection;
        protected Naming.ChannelIDType _channelID = Naming.ChannelIDType.ForGoogleOnLine;

        public Naming.InvoiceProcessType? PreferredProcessType { get; set; }
        public String TxnPath { get; set; }

        /// <summary>檔案放入後需等待的秒數；未指定時採用全域設定 WaitingSeconds。</summary>
        public int? WaitingSeconds { get; set; }

        /// <summary>允許處理的副檔名（含「.」，不分大小寫，如 [".csv"]）；未指定時不限制。不允許的檔案留在原處不處理。</summary>
        public String[]? AllowedExtensions { get; set; }

        public ITransferManager TransferManager { get; set; }

        public static readonly HttpClient TheHttpClient = new HttpClient(Helper.HttpClientHelper.CreateHandler())
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        protected static List<String> __FailedTxnPath;
        static CookieContainer __CookieContainer;

        static InvoiceWatcher()
        {
            __CookieContainer = new CookieContainer();
            __CookieContainer.Add(new Uri(Settings.Default.InvoiceClient_WS_Invoice_eInvoiceServiceClient), new Cookie("cLang", Settings.Default.AppCulture));

            if (!Settings.Default.AutoRetry && Settings.Default.EnableFailedUploadAlert)
            {
                __FailedTxnPath = new List<string>();
                Task.Delay(10000).ContinueWith(ts1 =>
                {
                    __SendFailedTxnAlert();
                });

                ((Action)(() =>
                {
                    __SendFailedTxnAlert();
                })).RunForever(30 * 60 * 1000, true);
            }
        }

        private QueuedProcessHandler _handler;

        public InvoiceWatcher(String fullPath)
        {
            Logger.Info($"watching path:{fullPath}");
            fullPath.CheckStoredPath();
            _requestPath = fullPath;

            _retryConnection = Settings.Default.RetryOnConnectException;
            prepareStorePath(fullPath);

            _handler = new QueuedProcessHandler(FileLogger.Logger)
            {
                Process = () =>
                {
                    if (_dependentWatcher != null)
                        _dependentWatcher.InvokeProcess();
                    else
                        doProcess();

                    if (Settings.Default.AutoRetry)
                    {
                        Retry();
                    }
                },
                MilliSecondsWait = 10000,
                MaxWaitingCount = 2,
            };

        }

        private static void __SendFailedTxnAlert()
        {
            if (__FailedTxnPath?.Count > 0)
            {
                try
                {
                    var items = __FailedTxnPath.Select(f => new KeyValuePair<String, int>(f, Directory.GetFiles(f).Length))
                        .Where(v => v.Value > 0).ToArray();
                    if (items.Length > 0)
                    {
                        eInvoiceServiceClient invSvc = InvoiceWatcher.CreateInvoiceService();
                        Root token = invSvc.CreateMessageToken(String.Join("\r\n", items.Select(r => r.Key + " => " + r.Value + "筆")));
                        invSvc.AlertFailedTransaction(token.ConvertToXml().Sign());
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex);
                }
            }
        }


        protected virtual void prepareStorePath(String fullPath)
        {
            _failedTxnPath = fullPath + "(Failure)";
            _failedTxnPath.CheckStoredPath();

            if (__FailedTxnPath != null)
            {
                __FailedTxnPath.Add(_failedTxnPath);
            }


            _inProgressPath = Path.Combine(fullPath + "(Processing)", $"{Process.GetCurrentProcess().Id}");
            _inProgressPath.CheckStoredPath();

            if (Settings.Default.ResponseUpload)
            {
                _ResponsedPath = fullPath + "(Response)";
                _ResponsedPath.CheckStoredPath();
            }
        }

        public String ResponsePath
        {
            get
            {
                return _ResponsedPath;
            }
            set
            {
                _ResponsedPath = value.GetEfficientString();
                if (_ResponsedPath != null)
                    _ResponsedPath.CheckStoredPath();
            }
        }


        protected InvoiceWatcher _dependentWatcher;
        protected List<InvoiceWatcher> _reponseTo;

        public void InitializeDependency(InvoiceWatcher dependentWatcher)
        {
            _dependentWatcher = dependentWatcher;
            dependentWatcher.addResponse(this);
        }

        private void addResponse(InvoiceWatcher response)
        {
            if (_reponseTo == null)
                _reponseTo = new List<InvoiceWatcher>();
            if (!_reponseTo.Contains(response))
            {
                _reponseTo.Add(response);
            }
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<String, bool> _ignoredFiles = new();

        /// <summary>
        /// 須在列出檔案時就排除：doProcess 會重複掃描到沒有檔案為止，
        /// 若等到 processFile 才略過而檔案仍留在原處，將無限空轉。
        /// </summary>
        private bool isAllowedFile(String fullPath)
        {
            if (AllowedExtensions == null || AllowedExtensions.Length == 0
                || AllowedExtensions.Contains(Path.GetExtension(fullPath), StringComparer.OrdinalIgnoreCase))
            {
                return true;
            }

            // 檔案會一直留在資料夾，每個檔案只記錄一次
            if (_ignoredFiles.TryAdd(fullPath, true))
            {
                Logger.Warn($"file extension not allowed: {fullPath}");
            }
            return false;
        }

        private void doProcess()
        {
            try
            {
                //Thread.Sleep(Settings.Default.WatcherProcessDelayInSeconds * 1000);
                String[] files;
                bool done = false;
                var delayThreshold = DateTime.Now.AddSeconds(-(WaitingSeconds ?? Settings.Default.WaitingSeconds));
                do
                {
                    files = Directory.GetFiles(/*_watcher.Path*/_requestPath).Where(f => File.GetLastAccessTime(f) <= delayThreshold)
                        .Where(isAllowedFile)
                        .ToArray();
                    if (files != null && files.Count() > 0)
                    {
                        done = true;

                        processBatchFiles(files);

                        //if (Settings.Default.FileWatcherProcessCount > 1)
                        //{
                        //    int start = 0;
                        //    while (start < files.Length)
                        //    {
                        //        int end = Math.Min(start + Settings.Default.FileWatcherProcessCount, files.Length);
                        //        Parallel.For(start, end, (idx) =>
                        //          {
                        //              Logger.Info($"Upload Invoide[{idx}]:{files[idx]}");
                        //              processFile(files[idx]);
                        //          });
                        //        start = end;
                        //    }
                        //}
                        //else
                        //{
                        //    foreach (String fullPath in files)
                        //    {
                        //        processFile(fullPath);
                        //    }
                        //}
                    }
                } while (files != null && files.Count() > 0);

                if (AppSettings.Default.WatchSubDirectories)
                {
                    bool hasFile;
                    IEnumerable<String> items;
                    do
                    {
                        hasFile = false;
                        items = Directory.EnumerateFiles(/*_watcher.Path*/_requestPath, "*.*", SearchOption.AllDirectories);
                        foreach (String fullPath in items)
                        {
                            if(File.GetLastAccessTime(fullPath) > delayThreshold)
                                continue;

                            if (!isAllowedFile(fullPath))
                                continue;

                            hasFile = true;
                            done = true;
                            processFile(fullPath);
                        }
                    } while (hasFile);
                }

                if (done)
                {
                    processComplete();
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
            }

            if (_reponseTo != null)
            {
                foreach (var response in _reponseTo)
                {
                    response.doProcess();
                }
            }
        }

        protected virtual void processBatchFiles(string[] files)
        {
            if (Settings.Default.FileWatcherProcessCount > 0)
            {
                //IEnumerable<String> workingList;
                //var mode = DateTime.Now.Ticks % Settings.Default.FileWatcherProcessCount + 1;
                //workingList = files
                //    .OrderBy(f => Path.GetFileName(f).Sum(c => (int)c) % mode)
                //    .Take(Settings.Default.FileWatcherProcessCount);

                int start = 0;
                while (start < files.Length)
                {
                    int end = Math.Min(start + Settings.Default.FileWatcherProcessCount, files.Length);
                    Parallel.For(start, end, (idx) =>
                    {
                        Logger.Info($"process file[{idx}]:{files[idx]}");
                        processFile(files[idx]);
                    });
                    start = end;
                }

                //Parallel.ForEach(workingList, fullPath =>
                //{
                //    Logger.Info($"process file:{fullPath}");
                //    processFile(fullPath);
                //});

            }
            else
            {
                foreach (String fullPath in files)
                {
                    processFile(fullPath);
                }
            }
        }

        public void InvokeProcess()
        {
            _handler.Notify();
        }

        protected virtual void processComplete()
        {
            eInvoiceServiceClient invSvc = InvoiceWatcher.CreateInvoiceService();

            try
            {
                Root token = this.CreateMessageToken("資料已傳送完成－通知相對營業人");
                invSvc.NotifyCounterpartBusiness(token.ConvertToXml().Sign());
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
            }

        }

        protected virtual void processFile(String invFile)
        {
            if (!File.Exists(invFile))
                return;

            String fileName = Path.GetFileName(invFile);
            String fullPath = Path.Combine(_inProgressPath, fileName);
            try
            {
                File.Move(invFile, fullPath);
            }
            catch (Exception ex)
            {
                Logger.Error($"while processing move {invFile} => {fullPath}\r\n{ex}");
                return;
            }

            eInvoiceServiceClient invSvc = CreateInvoiceService();
            Root result = new Root();
            try
            {
                XmlDocument docInv = prepareInvoiceDocument(fullPath);

                docInv.Sign();
                result = processUpload(invSvc, docInv);

                if (result.Result.value != 1)
                {
                    if (result.Response != null && result.Response.InvoiceNo != null && result.Response.InvoiceNo.Length > 0)
                    {
                        if (processError(result.Response.InvoiceNo, docInv, fileName))
                        {
                            storeFile(fullPath, Path.Combine(Logger.LogDailyPath, fileName));
                        }
                        else
                        {
                            storeFile(fullPath, Path.Combine(_failedTxnPath, fileName));
                        }
                    }
                    else
                    {
                        processError(result.Result.message, docInv, fileName);
                        storeFile(fullPath, Path.Combine(_failedTxnPath, fileName));
                    }
                }
                else
                {
                    storeFile(fullPath, Path.Combine(Logger.LogDailyPath, fileName));
                }
            }
            catch (System.Net.WebException ex)
            {
                if (_retryConnection)
                {
                    storeFile(fullPath, Path.Combine(_requestPath, fileName));
                }
                else
                {
                    Logger.Error(ex);
                    storeFile(fullPath, Path.Combine(_failedTxnPath, fileName));
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                storeFile(fullPath, Path.Combine(_failedTxnPath, fileName));
            }
            finally
            {
                storeResponse(result, fileName);
            }

        }

        /// <summary>儲存回覆 XML 至 <see cref="ResponsePath"/>。</summary>
        protected virtual void storeResponse(Root result, String fileName)
        {
            if (Settings.Default.ResponseUpload && result.Automation != null)
            {
                Automation auto = new Automation { Item = result.Automation };
                auto.ConvertToXml()
                    .SaveDocumentWithEncoding(
                        Path.Combine(_ResponsedPath, 
                            fileName.EndsWith(".xml", StringComparison.InvariantCultureIgnoreCase) 
                                ? fileName : $"{fileName}.xml"));
            }
        }

        protected virtual XmlDocument prepareInvoiceDocument(String invoiceFile)
        {
            XmlDocument docInv = new XmlDocument();
            int retryCount = 0;

            void loadInvoiceDocument()
            {
                try
                {
                    docInv.Load(invoiceFile);
                    retryCount = 100;
                }
                catch (Exception ex)
                {
                    if (retryCount < 10)
                    {
                        Logger.Warn($"fail to load xml: {invoiceFile}");
                        Logger.Warn(ex);
                        retryCount++;
                        Thread.Sleep(1000);
                    }
                    else
                    {
                        throw ex;
                    }
                }
            }

            do
            {
                loadInvoiceDocument();
            }
            while (retryCount < 10);

            ///去除"N/A"資料
            ///
            var nodes = docInv.SelectNodes("//*[text()='N/A']");
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes.Item(i);
                node.RemoveChild(node.SelectSingleNode("text()"));
            }
            ///
            return docInv;
        }

        protected virtual void processError(string message, XmlDocument? docInv, string fileName)
        {
            Logger.Warn(String.Format("在上傳發票檔({0})時,傳送失敗!!原因如下:\r\n{1}", fileName, message));
            if (docInv?.DocumentElement?["SourceLog"]?.InnerText != null && docInv?.DocumentElement?["LogFault"]?.InnerText != null)
            {
                LogFault(docInv.DocumentElement["SourceLog"]!.InnerText!, docInv.DocumentElement["LogFault"]!.InnerText!, fileName);
            }
        }

        protected virtual void LogFault(string fault, string failedPath, String fileName)
        {
            var items = fault.Split(';')
                .Select(i => i.GetEfficientString())
                .Where(i => i != null).ToArray();

            List<String> failedItems = new List<string>();
            foreach (var item in items)
            {
                String failedItem = Path.Combine(failedPath, Path.GetFileName(item));
                if (File.Exists(item))
                {
                    storeFile(item, failedItem);
                }
                failedItems.Add(failedItem);
            }

            MainForm.Alert($"檔案：\r\n{String.Join("\r\n", failedItems)}", "資料處理發生錯誤", transferManager: this.TransferManager);
        }

        public static eInvoiceServiceClient CreateInvoiceService()
        {
            //var binding = new BasicHttpBinding(BasicHttpSecurityMode.None);
            //binding.OpenTimeout = binding.SendTimeout = binding.CloseTimeout = TimeSpan.FromMilliseconds(Settings.Default.WS_TimeoutInMilliSeconds);
            //binding.AllowCookies = true;
            eInvoiceServiceClient invSvc = new eInvoiceServiceClient();
            //eInvoiceServiceClientClient invSvc = new eInvoiceServiceClientClient();
            return invSvc;
        }

        protected virtual Root processUpload(eInvoiceServiceClient invSvc, XmlDocument docInv)
        {
            var result = invSvc.UploadInvoice(docInv).ConvertTo<Root>();
            return result;
        }

        private String? _backupPath;
        /// <summary>
        /// 處理完成檔案之備份位置，預設為 Logger.LogDailyPath（每日 log 目錄）。
        /// 可設定為本機目錄，或以下列格式透過 scp 傳送至備份主機：
        /// <code>scp [-P port] id[:pass]@hostname:target_path</code>
        /// 省略 pass 表示使用金鑰（key authentication）登入，
        /// 金鑰取自執行帳號之 %USERPROFILE%\.ssh\id_ed25519 / id_ecdsa / id_rsa。
        /// </summary>
        public String BackupPath
        {
            get => _backupPath ?? Logger.LogDailyPath;
            set => _backupPath = value.GetEfficientString();
        }

        private static readonly System.Text.RegularExpressions.Regex __ScpPattern = new System.Text.RegularExpressions.Regex(
            @"^scp\s+(?:-P\s*(?<port>\d+)\s+)?(?<user>[^\s:@]+)(?::(?<pass>.*))?@(?<host>[^\s:@]+):(?<path>.*)$",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// 將處理完成之檔案移至 <see cref="BackupPath"/>（本機目錄或 scp 遠端主機）。
        /// scp 傳送失敗時，改存於 Logger.LogDailyPath，避免遺失檔案。
        /// </summary>
        /// <param name="srcName">待備份之檔案完整路徑</param>
        /// <param name="fileName">備份檔名，預設同來源檔名</param>
        protected void storeBackup(String srcName, String? fileName = null)
        {
            fileName ??= Path.GetFileName(srcName);
            var backupPath = BackupPath;
            var match = __ScpPattern.Match(backupPath);

            if (!match.Success)
            {
                backupPath.CheckStoredPath();
                storeFile(srcName, Path.Combine(backupPath, fileName));
                return;
            }

            try
            {
                var host = match.Groups["host"].Value;
                var user = match.Groups["user"].Value;
                var port = match.Groups["port"].Success ? int.Parse(match.Groups["port"].Value) : 22;
                var targetPath = match.Groups["path"].Value;
                // target_path 視為遠端目錄；空白則上傳至登入帳號之家目錄。
                var remoteFile = String.IsNullOrEmpty(targetPath)
                    ? fileName
                    : $"{targetPath.TrimEnd('/')}/{fileName}";

                Renci.SshNet.AuthenticationMethod authentication;
                if (match.Groups["pass"].Success)
                {
                    authentication = new Renci.SshNet.PasswordAuthenticationMethod(user, match.Groups["pass"].Value);
                }
                else
                {
                    var sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
                    var keyFiles = new[] { "id_ed25519", "id_ecdsa", "id_rsa" }
                        .Select(k => Path.Combine(sshDir, k))
                        .Where(File.Exists)
                        .Select(k => (Renci.SshNet.IPrivateKeySource)new Renci.SshNet.PrivateKeyFile(k))
                        .ToArray();
                    if (keyFiles.Length == 0)
                    {
                        throw new FileNotFoundException($"scp 金鑰登入找不到私鑰檔：{sshDir}\\id_ed25519|id_ecdsa|id_rsa");
                    }
                    authentication = new Renci.SshNet.PrivateKeyAuthenticationMethod(user, keyFiles);
                }

                var connection = new Renci.SshNet.ConnectionInfo(host, port, user, authentication);
                using (var client = new Renci.SshNet.ScpClient(connection))
                {
                    client.Connect();
                    using (var stream = File.OpenRead(srcName))
                    {
                        client.Upload(stream, remoteFile);
                    }
                    client.Disconnect();
                }

                File.Delete(srcName);
            }
            catch (Exception ex)
            {
                // 錯誤訊息不可帶出 BackupPath 原文（可能含密碼）。
                Logger.Error($"scp backup failed: {srcName} => {match.Groups["user"].Value}@{match.Groups["host"].Value}:{match.Groups["path"].Value}\r\n{ex}");
                storeFile(srcName, Path.Combine(Logger.LogDailyPath, fileName));
            }
        }

        protected void storeFile(String srcName, String destName)
        {
            try
            {
                if (File.Exists(destName))
                {
                    File.Delete(destName);
                }
                File.Move(srcName, destName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
            }
        }

        protected virtual bool processError(IEnumerable<RootResponseInvoiceNo> rootInvoiceNo, XmlDocument docInv, string fileName)
        {
            if (rootInvoiceNo != null && rootInvoiceNo.Count() > 0)
            {
                IEnumerable<String> message = rootInvoiceNo.Select(i => String.Format("發票號碼:{0}=>{1}", i.Value, i.Description));
                Logger.Warn(String.Format("在上傳發票檔({0})時,傳送失敗!!原因如下:\r\n{1}", fileName, String.Join("\r\n", message.ToArray())));

                InvoiceRoot invoice = docInv.TrimAll().ConvertTo<InvoiceRoot>();
                InvoiceRoot stored = docInv.TrimAll().ConvertTo<InvoiceRoot>();
                stored.Invoice = rootInvoiceNo.Where(i => i.ItemIndexSpecified).Select(i => invoice.Invoice[i.ItemIndex]).ToArray();

                stored.ConvertToXml().SaveDocumentWithEncoding(Path.Combine(_failedTxnPath, Path.GetFileName(fileName)));
            }

            return true;
        }

        public String ContentName { get; set; } = "發票資料";
        public virtual String ReportError()
        {
            int count = Directory.GetFiles(_failedTxnPath).Length;
            return count > 0 ? String.Format("{0}筆{1}作業失敗!!\r\n", count, ContentName) : null;
        }

        #region IDisposable Members

        public void Dispose()
        {

        }

        #endregion

        public void Retry()
        {
            foreach (String fileName in Directory.GetFiles(_failedTxnPath))
            {
                File.Move(fileName, Path.Combine(/*_watcher.Path*/_requestPath, Path.GetFileName(fileName)));
            }
        }

        public void StartUp()
        {
            //foreach (String filePath in Directory.GetFiles(/*_watcher.Path*/_requestPath))
            //{
            //    processFile(filePath);
            //}
            InvokeProcess();
        }
    }
}

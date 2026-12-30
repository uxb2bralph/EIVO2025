using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

using CommonLib.Core.Utility;
using CommonLib.Utility;
using InvoiceClient.Helper;
using InvoiceClient.Properties;
using ModelCore.Models.ViewModel;
using ModelCore.Schema.TXN;
using Newtonsoft.Json;

namespace InvoiceClient.Agent.TriumphCSVHelper
{
    /// <summary>
    /// Triumph 發票列印：讀取 <see cref="TriumphInvoiceWatcher"/> 存入的開立發票回覆 XML（規格 v7 第 4.5 節），
    /// 將開立成功且 Indicator 列於 <see cref="TriumphLocalSettings.EnablePrintIndicator"/> 的發票，
    /// 逐筆向伺服端 /DataView/ReviewInvoice 取得列印 html，以「發票號碼.html」存入 <see cref="InvoiceWatcher.ResponsePath"/>。
    /// 取得失敗的發票會另存成只含失敗筆的回覆 XML 放入失敗資料夾，重試時不會重印已完成的發票。
    /// </summary>
    public class TriumphPreparedInvoiceWatcher : InvoiceWatcher
    {
        private static readonly Regex __InvoiceNumber = new(@"^[A-Z]{2}[0-9]{8}$", RegexOptions.Compiled);

        /// <summary>
        /// 可由設定傳送的列印樣式欄位。只取 RenderStyleViewModel 本身宣告的欄位：
        /// 繼承的 KeyID、DocID 在伺服端優先於發票號碼，若一併送出會讓每張發票都取得同一份內容。
        /// </summary>
        private static readonly PropertyInfo[] __RenderStyleProperties = typeof(RenderStyleViewModel)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(p => !p.IsDefined(typeof(JsonIgnoreAttribute)))
            .ToArray();

        public TriumphPreparedInvoiceWatcher(string fullPath) : base(fullPath)
        {
            ContentName = "發票列印";
            // ResponseUpload 關閉時基底不會建立回覆資料夾，但列印 html 一定要有地方存放
            ResponsePath ??= fullPath + "(Response)";
        }

        protected override void processFile(string invFile)
        {
            if (!File.Exists(invFile))
                return;

            string fileName = Path.GetFileName(invFile);
            string fullPath = Path.Combine(_inProgressPath, fileName);
            try
            {
                File.Move(invFile, fullPath);
            }
            catch (Exception ex)
            {
                Logger.Error($"while processing move {invFile} => {fullPath}\r\n{ex}");
                return;
            }

            try
            {
                var failed = PrepareInvoices(fullPath, out bool connectionFailed);
                if (failed.Count > 0)
                {
                    string retryPath = connectionFailed && _retryConnection ? _requestPath : _failedTxnPath;
                    new Automation { Item = failed.ToArray() }
                        .ConvertToXml()
                        .SaveDocumentWithEncoding(Path.Combine(retryPath, fileName));
                }
                storeFile(fullPath, Path.Combine(Logger.LogDailyPath, fileName));
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                storeFile(fullPath, Path.Combine(_failedTxnPath, fileName));
            }
        }

        /// <summary>只下載列印資料，沒有上傳，不需通知相對營業人。</summary>
        protected override void processComplete()
        {
        }

        private List<AutomationItem> PrepareInvoices(string replyFile, out bool connectionFailed)
        {
            connectionFailed = false;

            XmlDocument doc = new XmlDocument();
            doc.Load(replyFile);

            string[] printIndicators = AppSettings.Default.TriumphCSVSettings?.EnablePrintIndicator ?? [];
            var items = (doc.ConvertTo<Automation>().Item ?? [])
                .Where(i => i.Status == 1 && i.Invoice != null && printIndicators.Contains(i.Invoice.Indicator))
                .ToList();

            var failed = new List<AutomationItem>();
            foreach (var item in items)
            {
                if (connectionFailed)
                {
                    // 伺服端連不上時不再逐筆等候逾時，其餘留待重試
                    failed.Add(item);
                    continue;
                }

                try
                {
                    SavePrintHtml(item.Invoice);
                }
                catch (Exception ex)
                {
                    connectionFailed = ex is HttpRequestException { StatusCode: null } or OperationCanceledException;
                    Logger.Error($"取得發票列印資料失敗({Path.GetFileName(replyFile)})，發票號碼:{item.Invoice.InvoiceNumber}\r\n{ex}");
                    failed.Add(item);
                }
            }
            return failed;
        }

        private void SavePrintHtml(AutomationItemInvoice invoice)
        {
            string invoiceNumber = invoice.InvoiceNumber ?? "";
            if (!__InvoiceNumber.IsMatch(invoiceNumber))
            {
                throw new InvalidDataException($"回覆 XML 的發票號碼不正確：{invoiceNumber}");
            }

            byte[] html = DownloadPrintHtml(invoice);

            // 先寫入處理中資料夾再搬移，避免列印程式讀到未寫完的檔案
            string fileName = $"{invoiceNumber}.html";
            string tempFile = Path.Combine(_inProgressPath, $"{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(tempFile, html);
            File.Move(tempFile, Path.Combine(_ResponsedPath, fileName), true);
        }

        private static byte[] DownloadPrintHtml(AutomationItemInvoice invoice)
        {
            // 發票號碼跨年度可能重複，ReviewInvoice 需要賣方統編與發票日期才能查到發票
            var form = new Dictionary<string, string>
            {
                ["InvoiceNo"] = invoice.InvoiceNumber,
                ["ReceiptNo"] = invoice.SellerId ?? "",
                ["InvoiceDate"] = invoice.InvoiceDate ?? "",
            };
            AppendRenderStyle(form, AppSettings.Default.TriumphCSVSettings?.RenderStyle);

            using var content = new FormUrlEncodedContent(form);
            using var request = new HttpRequestMessage(HttpMethod.Post, ReviewInvoiceUrl) { Content = content };
            using var timeout = new CancellationTokenSource(Settings.Default.WS_TimeoutInMilliSeconds);
            using var response = TheHttpClient.Send(request, timeout.Token);
            response.EnsureSuccessStatusCode();

            using var buffer = new MemoryStream();
            using (var stream = response.Content.ReadAsStream(timeout.Token))
            {
                stream.CopyTo(buffer);
            }
            byte[] html = buffer.ToArray();

            // 查無發票或參數錯誤時，伺服端仍回 200（提示訊息或 JSON），不可當成發票存檔
            string text = Encoding.UTF8.GetString(html);
            if (!text.Contains("<html", StringComparison.OrdinalIgnoreCase)
                || !text.Contains(invoice.InvoiceNumber.Substring(2), StringComparison.Ordinal))
            {
                throw new InvalidDataException($"伺服端回覆的內容不是這張發票：{(text.Length > 500 ? text.Substring(0, 500) : text)}");
            }
            return html;
        }

        private static void AppendRenderStyle(Dictionary<string, string> form, RenderStyleViewModel? renderStyle)
        {
            if (renderStyle == null)
                return;

            foreach (var property in __RenderStyleProperties)
            {
                string? value = Convert.ToString(property.GetValue(renderStyle), CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(value))
                {
                    form[property.Name] = value;
                }
            }
        }

        /// <summary>未設定時，依發票服務網址 …/api/InvoiceService 推得同一站台的 …/DataView/ReviewInvoice。</summary>
        internal static Uri ReviewInvoiceUrl
        {
            get
            {
                string? url = AppSettings.Default.TriumphCSVSettings?.ReviewInvoiceUrl.GetEfficientString();
                return url != null
                    ? new Uri(url)
                    : new Uri(new Uri(Settings.Default.InvoiceClient_WS_Invoice_eInvoiceServiceClient.TrimEnd('/')), "../DataView/ReviewInvoice");
            }
        }
    }
}

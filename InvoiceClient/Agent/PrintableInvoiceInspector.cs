using CommonLib.Core.Utility;
using CommonLib.Utility;
using InvoiceClient.Agent.POSHelper;
using InvoiceClient.Properties;
using ModelCore.Helper;
using ModelCore.Models.ViewModel;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace InvoiceClient.Agent
{
    /// <summary>
    /// 待列印發票下載器：
    /// <list type="number">
    /// <item>呼叫 <c>/POSDevice/GetPrintableInvoiceKey</c>（Seed + Authorization 驗證）取得待列印（PDF待傳輸）發票的加密鍵值；</item>
    /// <item>逐筆以鍵值呼叫 <c>/DataView/PrintSingleInvoice</c> 取得列印樣式 html；</item>
    /// <item>存成 <c>{POSReady.Settings.PrintInvoice}/{鍵值雜湊}.htm</c>，交由 <see cref="POSPrintWatcher"/> 列印。</item>
    /// </list>
    /// 確認方式同 <see cref="AckPull.AckPullReceiver{TRequest, TResponse, TItem}"/>：下一次請求以 <c>LastReceivedKey</c>
    /// 帶回上一批已落地的鍵值，伺服器移除其待列印佇列後再回傳下一批；回傳空集合即結束。
    /// 鍵值為伺服端加鹽加密、每次回傳皆不同，因此只能帶回「剛收到的那一批」做確認。
    /// </summary>
    public class PrintableInvoiceInspector : POSReady
    {
        /// <summary>
        /// 單次執行最多拉取的批數。伺服器每次回傳全部待列印項目，正常情況第二輪（帶回確認）即為空集合；
        /// 若伺服器未依確認移除佇列（例如尚未部署支援 LastReceivedKey 的版本），以此上限避免無限重複下載。
        /// </summary>
        private const int MaxRounds = 5;

        public PrintableInvoiceInspector()
        {
            Logger.Info($"Activate Inspector:{this.GetType().FullName}");
        }

        public override void StartUp()
        {
            InvokeService(ReceivePrintableInvoiceAsync);
        }

        private async Task ReceivePrintableInvoiceAsync()
        {
            String? receiptNo = InvoiceClient.Properties.Settings.Default.SellerReceiptNo;
            String? activationKey = InvoiceClient.Properties.Settings.Default.ActivationKey;
            if (String.IsNullOrEmpty(receiptNo) || String.IsNullOrEmpty(activationKey))
            {
                Logger.Warn($"{nameof(PrintableInvoiceInspector)}:SellerReceiptNo or ActivationKey not configured.");
                return;
            }

            String keyUrl = $"{POSReady.Settings.ServiceHost}{POSReady.Settings.PrintableInvoiceKeyUrl}";
            String printUrl = $"{POSReady.Settings.ServiceHost}{POSReady.Settings.PrintSingleInvoiceUrl}";
            String storePath = POSReady.Settings.PrintInvoice.CheckStoredPath();
            // 與列印資料夾同層（同磁碟）的暫存區：POSPrintWatcher 會處理列印資料夾內任何檔案，
            // 先在此寫完再搬入，避免讀到寫一半的檔案。
            String stagingPath = $"{Path.TrimEndingDirectorySeparator(Path.GetFullPath(storePath))}.staging".CheckStoredPath();

            String[]? ackKeys = null;
            for (int round = 0; ; round++)
            {
                if (round >= MaxRounds)
                {
                    Logger.Warn($"PrintableInvoice queue not advancing after {MaxRounds} rounds, check server acknowledgement support.");
                    break;
                }

                String[]? keyItems;
                try
                {
                    var seed = $"{DateTime.Now.Ticks % 100000000:00000000}";
                    String authorization;
                    using (SHA256 hash = SHA256.Create())
                    {
                        authorization = activationKey.ComputeAuthorization(receiptNo, hash, seed);
                    }

                    var request = new
                    {
                        SellerID = receiptNo,
                        Seed = seed,
                        Authorization = authorization,
                        LastReceivedKey = ackKeys,
                    };
                    Logger.Debug($"PrintableInvoice:{keyUrl},ack:{ackKeys?.Length ?? 0}");

                    var response = await InvoiceWatcher.TheHttpClient.PostAsJsonAsync(keyUrl, request);
                    if (!response.IsSuccessStatusCode)
                    {
                        Logger.Warn($"PrintableInvoice failed:HTTP {(int)response.StatusCode} {response.StatusCode},{keyUrl}");
                        break;
                    }

                    var result = JsonConvert.DeserializeObject<QueryViewModel>(await response.Content.ReadAsStringAsync());
                    if (result?.Message != null)
                    {
                        Logger.Warn($"PrintableInvoice rejected:{result.Message}");
                        break;
                    }
                    keyItems = result?.KeyItems;
                }
                catch (Exception ex)
                {
                    Logger.Warn($"PrintableInvoice error:{keyUrl}");
                    Logger.Error(ex);
                    break;
                }

                if (keyItems == null || keyItems.Length == 0)
                {
                    break;
                }

                // 逐筆下載；單筆失敗即整批不確認、結束本次執行（留待下一輪重取），避免漏印。
                List<String> received = new List<String>();
                try
                {
                    foreach (var keyID in keyItems)
                    {
                        await StorePrintableInvoiceAsync(printUrl, stagingPath, storePath, keyID);
                        received.Add(keyID);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"PrintableInvoice store error, batch not acknowledged.");
                    Logger.Error(ex);
                    break;
                }

                // 下一次請求帶回本批確認；伺服器移除後回傳空集合即結束（最後一批也因此得到確認）。
                ackKeys = received.ToArray();
            }
        }

        private static async Task StorePrintableInvoiceAsync(String printUrl, String stagingPath, String storePath, String keyID)
        {
            using var content = new FormUrlEncodedContent(new Dictionary<String, String>
            {
                ["KeyID"] = keyID,
                ["PaperStyle"] = POSReady.Settings.PrintableInvoicePaperStyle,
            });

            var response = await InvoiceWatcher.TheHttpClient.PostAsync(printUrl, content);
            response.EnsureSuccessStatusCode();

            String html = await response.Content.ReadAsStringAsync();
            if (String.IsNullOrWhiteSpace(html))
            {
                throw new InvalidDataException($"Empty print content:{keyID}");
            }

            // 鍵值為 Base64（大小寫有別、含 / +），不適合直接當 Windows 檔名，改用其雜湊。
            String fileName = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyID)), 0, 16);
            String tmpFile = Path.Combine(stagingPath, $"{fileName}.htm");
            String htmFile = Path.Combine(storePath, $"{fileName}.htm");

            await File.WriteAllTextAsync(tmpFile, html, new UTF8Encoding(false));
            File.Move(tmpFile, htmFile, true);
        }

        public override Type? UIConfigType
        {
            get { return null; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Policy;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Xml;
using CommonLib.Core.Utility;
using CommonLib.Utility;
using InvoiceClient.Helper;
using InvoiceClient.Properties;
using InvoiceClient.TransferManagement;
using ModelCore.Models.ViewModel;
using ModelCore.Schema.TXN;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TaskCenter.Core.DTOs;

namespace InvoiceClient.Agent
{

    public class ProcessTaskResponseInspector : InvoiceServerInspector
    {
        public ProcessTaskResponseInspector()
        {

        }

        public override void StartUp()
        {
            InvokeService(ReceiveAllAsync);
        }

        private async Task ReceiveAllAsync()
        {
            // 兩者互相獨立：任一失敗都不應阻止另一個執行
            try
            {
                await ReceiveProcessResponseAsync();
            }
            catch (Exception ex)
            {
                Logger.Warn("ReceiveProcessResponseAsync failed.");
                Logger.Error(ex);
            }

            try
            {
                await ReceiveProcessExceptionAsync();
            }
            catch (Exception ex)
            {
                Logger.Warn("ReceiveProcessExceptionAsync failed.");
                Logger.Error(ex);
            }
        }

        private async Task ReceiveProcessResponseAsync()
        {
            //System.Diagnostics.Debugger.Launch();
            String apiUrl = $"{ServerInspector.ServiceInfo.TaskCenterUrl}/InvoiceData/NotifyRequestCompletion";
            var viewModel = new InvoiceRequestViewModel
            {
                KeyID = ServerInspector.ServiceInfo.AgentToken,
                Sender = ServerInspector.ServiceInfo.AgentUID,
            };

            var response = await InvoiceWatcher.TheHttpClient.PostAsJsonAsync(apiUrl, viewModel);

            if (response.IsSuccessStatusCode)
            {
                String result = await response.Content.ReadAsStringAsync();
                try
                {
                    NotifyRequestCompletionResultDto? jsonResult = JsonConvert.DeserializeObject<NotifyRequestCompletionResultDto>(result);

                    if (jsonResult?.result == true)
                    {
                        var items = jsonResult.data ?? [];
                        foreach (var item in items)
                        {
                            // 逐筆隔離：單筆失敗不影響同批其他項目，失敗者下一輪再取
                            try
                            {
                                viewModel.TaskID = item.TaskID;
                                await RetrieveResponseAsync(viewModel, item.ChannelName ?? string.Empty, item.ChannelResponse ?? string.Empty, item.ResponseName ?? string.Empty, item.TxnPath ?? string.Empty);
                            }
                            catch (Exception ex)
                            {
                                Logger.Warn($"retrieve process response failed:TaskID={item.TaskID},Channel={item.ChannelName},Response={item.ResponseName}");
                                Logger.Error(ex);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"receive response error:{apiUrl}");
                    Logger.Error(ex);
                }
            }
            else
            {
                Logger.Warn($"Error: {(int)response.StatusCode} {response.StatusCode},{apiUrl}");
            }
        }

        private async Task ReceiveProcessExceptionAsync()
        {
            //System.Diagnostics.Debugger.Launch();
            String apiUrl = $"{ServerInspector.ServiceInfo.TaskCenterUrl}/InvoiceData/NotifyRequestException";
            var viewModel = new InvoiceRequestViewModel
            {
                KeyID = ServerInspector.ServiceInfo.AgentToken,
                Sender = ServerInspector.ServiceInfo.AgentUID,
            };

            var response = await InvoiceWatcher.TheHttpClient.PostAsJsonAsync(apiUrl, viewModel);

            if (response.IsSuccessStatusCode)
            {
                String result = await response.Content.ReadAsStringAsync();
                Logger.Info($"ReceiveProcessExceptionAsync response: {result}");
                try
                {
                    NotifyRequestExceptionResultDto? jsonResult = JsonConvert.DeserializeObject<NotifyRequestExceptionResultDto>(result);

                    if (jsonResult?.result == true)
                    {
                        var items = jsonResult.data ?? [];
                        foreach (var item in items)
                        {
                            // 逐筆隔離：回寫失敗時不送 CommitProcessException，
                            // 讓伺服器保留該筆，下一輪重取，避免原始資料遺失
                            try
                            {
                                viewModel.TaskID = item.TaskID;
                                if (item.OriginalData != null && item.RequestName != null)
                                {
                                    String filePath = Path.Combine(Settings.Default.InvoiceTxnPath[0], $"{item.ChannelName}(Failure)").CheckStoredPath();
                                    filePath = Path.Combine(filePath, item.RequestName.Substring(item.RequestName.IndexOf('_') + 1));
                                    await System.IO.File.WriteAllBytesAsync(filePath, Convert.FromBase64String(item.OriginalData));
                                    await System.IO.File.WriteAllTextAsync($"{filePath}.err", item.ExceptionMessage);
                                }
                                await CommitProcessExceptionAsync(viewModel);
                            }
                            catch (Exception ex)
                            {
                                Logger.Warn($"handle process exception failed:TaskID={item.TaskID},Channel={item.ChannelName},Request={item.RequestName}");
                                Logger.Error(ex);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"receive response error:{apiUrl}");
                    Logger.Error(ex);
                }
            }
            else
            {
                Logger.Warn($"Error: {(int)response.StatusCode} {response.StatusCode},{apiUrl}");
            }
        }

        /// <summary>
        /// 兩階段取回處理結果：
        /// 1. DownloadProcessResponse 取回應檔（伺服器不刪除通知）並寫入本機；
        /// 2. 寫檔成功後才呼叫 CommitProcessResponse?ackOnly=true 刪除通知。
        /// 任一段失敗都不確認，下一輪重新下載；檔名固定，重下載僅覆寫同一檔案。
        /// 伺服器尚未部署新端點（回 404）時，退回舊版單段流程。
        /// </summary>
        private async Task RetrieveResponseAsync(InvoiceRequestViewModel viewModel, String channelName, String channelResponse, String responseName, String txnPath)
        {
            String downloadUrl = $"{ServerInspector.ServiceInfo.TaskCenterUrl}/InvoiceData/DownloadProcessResponse";

            var response = await InvoiceWatcher.TheHttpClient.PostAsJsonAsync(downloadUrl, viewModel);

            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                Logger.Warn($"DownloadProcessResponse not available, fallback to legacy commit:TaskID={viewModel.TaskID}");
                await RetrieveResponseLegacyAsync(viewModel, channelResponse, responseName, txnPath);
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                Logger.Warn($"Error: {(int)response.StatusCode} {response.StatusCode},{downloadUrl},TaskID={viewModel.TaskID}");
                return;
            }

            if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
            {
                // 伺服器已無此通知或回應檔不存在：直接確認，避免每輪重複通知（與舊版行為一致）
                Logger.Warn($"no process response file on server:TaskID={viewModel.TaskID},Response={responseName}");
            }
            else if (response.Content.Headers.ContentType?.MediaType == "application/octet-stream")
            {
                var fileBytes = await response.Content.ReadAsByteArrayAsync();
                // 寫檔失敗會拋出，由呼叫端逐筆記錄，且不進行確認
                System.IO.File.WriteAllBytes(GetResponseFilePath(channelResponse, responseName, txnPath), fileBytes);
            }
            else
            {
                // 例如 token 逾期時伺服器回 200 + JSON 錯誤訊息：不可確認
                Logger.Warn($"unexpected DownloadProcessResponse content:TaskID={viewModel.TaskID},{await response.Content.ReadAsStringAsync()}");
                return;
            }

            String commitUrl = $"{ServerInspector.ServiceInfo.TaskCenterUrl}/InvoiceData/CommitProcessResponse?ackOnly=true";
            var ack = await InvoiceWatcher.TheHttpClient.PostAsJsonAsync(commitUrl, viewModel);
            if (!ack.IsSuccessStatusCode)
            {
                // 檔案已落地；未確認者下一輪會重新下載並覆寫同一檔案
                Logger.Warn($"Error: {(int)ack.StatusCode} {ack.StatusCode},{commitUrl},TaskID={viewModel.TaskID}");
            }
        }

        /// <summary>
        /// 舊版單段流程（伺服器先刪除通知再回檔案），僅供尚未更新的伺服器使用。
        /// 此流程在寫檔失敗時回應檔將無法再取回。
        /// </summary>
        private async Task RetrieveResponseLegacyAsync(InvoiceRequestViewModel viewModel, String channelResponse, String responseName, String txnPath)
        {
            String apiUrl = $"{ServerInspector.ServiceInfo.TaskCenterUrl}/InvoiceData/CommitProcessResponse";

            var response = await InvoiceWatcher.TheHttpClient.PostAsJsonAsync(apiUrl, viewModel);

            if (response.IsSuccessStatusCode)
            {
                // The response may be a file or empty, depending on server logic
                var contentType = response.Content.Headers.ContentType?.MediaType;
                if (contentType == "application/octet-stream")
                {
                    var fileBytes = await response.Content.ReadAsByteArrayAsync();
                    System.IO.File.WriteAllBytes(GetResponseFilePath(channelResponse, responseName, txnPath), fileBytes);
                }
            }
            else
            {
                Logger.Warn($"Error: {(int)response.StatusCode} {response.StatusCode},{apiUrl},TaskID={viewModel.TaskID}");
            }
        }

        private static String GetResponseFilePath(String channelResponse, String responseName, String txnPath)
        {
            // 呼叫端以 string.Empty 代替 null 傳入，故需以 IsNullOrEmpty 判斷才會退回預設路徑
            String filePath = Path.Combine(String.IsNullOrEmpty(txnPath) ? Settings.Default.InvoiceTxnPath[0] : txnPath, channelResponse)
                .CheckStoredPath();
            return Path.Combine(filePath, responseName.Substring(responseName.IndexOf('_') + 1));
        }

        private async Task CommitProcessExceptionAsync(InvoiceRequestViewModel viewModel)
        {
            String apiUrl = $"{ServerInspector.ServiceInfo.TaskCenterUrl}/InvoiceData/CommitProcessException";

            var response = await InvoiceWatcher.TheHttpClient.PostAsJsonAsync(apiUrl, viewModel);

            if (response.IsSuccessStatusCode)
            {

            }
            else
            {
                Logger.Warn($"Error: {response.StatusCode}");
            }

        }

        public override Type? UIConfigType
        {
            get { return null; }
        }

    }
}

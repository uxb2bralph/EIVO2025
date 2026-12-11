using CommonLib.Core.Utility;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;

namespace InvoiceClient.Agent.AckPull
{
    /// <summary>
    /// 「拉取 → 逐筆落地 → 下一次請求帶回確認」的通用接收迴圈。
    /// <para>
    /// 協定：每次請求帶上「上一批已成功落地」的鍵值（<c>ackKeys</c>），
    /// 伺服器先刪除這些佇列項目，再回傳下一批；回傳空集合即結束。
    /// 這是「至少一次」語意：未確認的項目會在下一輪重送，所以 <c>store</c> 必須是冪等的
    /// （例如以固定檔名覆寫）。
    /// </para>
    /// <para>處理規則：</para>
    /// <list type="bullet">
    /// <item>HTTP 非 2xx 或連線、解析錯誤：結束本次執行，不重試（避免 401/500 時狂打伺服器），留待下一輪排程。</item>
    /// <item><c>store</c> 拋出例外：視為本機環境問題（磁碟、權限等），整批不確認，結束本次執行。
    /// 內容本身有問題的項目應由 <c>store</c> 自行隔離（見 <see cref="QuarantineStore"/>）後正常返回，
    /// 否則一筆壞資料會讓整批永遠無法確認，卡住佇列。</item>
    /// <item>本批沒有任何可確認的鍵值，或伺服器回的仍是剛確認過的同一批（刪除未生效）：結束，避免原地打轉。</item>
    /// </list>
    /// </summary>
    /// <typeparam name="TRequest">請求內容型別。</typeparam>
    /// <typeparam name="TResponse">回應內容型別（以 Newtonsoft.Json 解析）。</typeparam>
    /// <typeparam name="TItem">回應中的單筆項目型別。</typeparam>
    public sealed class AckPullReceiver<TRequest, TResponse, TItem>
    {
        private readonly String _name;
        private readonly String _apiUrl;
        private readonly Func<int[]?, TRequest> _buildRequest;
        private readonly Func<TResponse, IReadOnlyCollection<TItem>?> _itemsOf;
        private readonly Func<TItem, int?> _keyOf;
        private readonly Action<TItem> _store;

        /// <param name="name">記錄 log 用的名稱，例如 <c>MIG F0401</c>。</param>
        /// <param name="apiUrl">拉取端點。</param>
        /// <param name="buildRequest">依待確認的鍵值（首次為 null）建立請求。</param>
        /// <param name="itemsOf">從回應取出本批項目。</param>
        /// <param name="keyOf">取出項目的確認鍵值；null 表示此項目無法確認。</param>
        /// <param name="store">落地單筆項目；須冪等。</param>
        public AckPullReceiver(
            String name,
            String apiUrl,
            Func<int[]?, TRequest> buildRequest,
            Func<TResponse, IReadOnlyCollection<TItem>?> itemsOf,
            Func<TItem, int?> keyOf,
            Action<TItem> store)
        {
            _name = name;
            _apiUrl = apiUrl;
            _buildRequest = buildRequest;
            _itemsOf = itemsOf;
            _keyOf = keyOf;
            _store = store;
        }

        /// <summary>執行到佇列取完或遇到錯誤為止。</summary>
        /// <returns>本次成功落地的項目數。</returns>
        public async Task<int> RunAsync()
        {
            int stored = 0;
            int[]? ackKeys = null;

            while (true)
            {
                IReadOnlyCollection<TItem>? items;
                try
                {
                    var request = _buildRequest(ackKeys);
                    Logger.Debug($"AckPull {_name}:{_apiUrl}");
                    Logger.Debug(JsonConvert.SerializeObject(request));

                    var response = await InvoiceWatcher.TheHttpClient.PostAsJsonAsync(_apiUrl, request);
                    if (!response.IsSuccessStatusCode)
                    {
                        Logger.Warn($"AckPull {_name} failed:HTTP {(int)response.StatusCode} {response.StatusCode},{_apiUrl}");
                        break;
                    }

                    var result = JsonConvert.DeserializeObject<TResponse>(await response.Content.ReadAsStringAsync());
                    items = result == null ? null : _itemsOf(result);
                }
                catch (Exception ex)
                {
                    Logger.Warn($"AckPull {_name} error:{_apiUrl}");
                    Logger.Error(ex);
                    break;
                }

                if (items == null || items.Count == 0)
                {
                    break;
                }

                List<int> received = new List<int>();
                try
                {
                    foreach (var item in items)
                    {
                        _store(item);
                        stored++;
                        var key = _keyOf(item);
                        if (key.HasValue)
                        {
                            received.Add(key.Value);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"AckPull {_name} store error, batch not acknowledged.");
                    Logger.Error(ex);
                    break;
                }

                if (received.Count == 0
                    || (ackKeys != null && received.All(k => ackKeys.Contains(k))))
                {
                    Logger.Warn($"AckPull {_name} queue not advancing:{String.Join(",", received)}");
                    break;
                }

                ackKeys = received.ToArray();
            }

            return stored;
        }
    }
}

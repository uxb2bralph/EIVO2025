using ModelExtension.Properties;
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ModelCore.Security
{
    /// <summary>登入失敗次數與匿名寄信頻率限制；門檻設定於 ModelExtension 的 AppSettings。</summary>
    public static class LoginThrottle
    {
        public const string BlockedMessage = "登入失敗次數過多，請稍後再試!!";
        public const string MailBlockedMessage = "寄送次數過多，請稍後再試!!";

        /// <summary>密碼驗證。</summary>
        public const string PasswordScope = "pwd";
        /// <summary>兩步驟驗證碼。</summary>
        public const string PinScope = "pin";

        private static readonly AttemptLimiter Limiter = new(TimeProvider.System);

        private static TimeSpan Window => TimeSpan.FromMinutes(AppSettings.Default.LoginFailureWindowInMinutes);

        /// <summary>
        /// 未達失敗上限時執行 <paramref name="verify"/>；回傳 null 視為驗證失敗並計次。
        /// 先計次再驗證，同時送出大量請求也無法超過上限；已達上限時不執行驗證，避免耗用 CPU。
        /// </summary>
        /// <returns>false 表示已達上限而未驗證。帳號是否存在不影響結果。</returns>
        public static bool TryVerify<T>(string scope, string? account, IPAddress? clientIP, Func<T?> verify, out T? result)
            where T : class
        {
            var settings = AppSettings.Default;
            string accountKey = $"{scope}|a|{NormalizeAccount(account)}";
            string ip = ClientKey(clientIP);
            string accountIPKey = $"{accountKey}|{ip}";
            string ipKey = $"{scope}|i|{ip}";

            result = null;
            if (!Limiter.TryAcquire(Window,
                (accountIPKey, settings.LoginFailureLimitPerAccountAndIP),
                (accountKey, settings.LoginFailureLimitPerAccount),
                (ipKey, settings.LoginFailureLimitPerIP)))
            {
                return false;
            }

            bool failed = false;
            try
            {
                result = verify();
                failed = result == null;
            }
            finally
            {
                // 成功或系統錯誤都不算失敗；帳號與 IP 的總數只退回本次，
                // 避免攻擊者以自己的帳號登入來清除計數
                if (!failed)
                {
                    Limiter.Release(accountKey);
                    Limiter.Release(ipKey);
                    if (result != null)
                    {
                        Limiter.Reset(accountIPKey);
                    }
                    else
                    {
                        Limiter.Release(accountIPKey);
                    }
                }
            }
            return true;
        }

        /// <summary>同一帳號同一種信件的寄送頻率。</summary>
        public static bool TryAcquireMail(string kind, int uid)
            => Limiter.TryAcquire(Window, ($"mail|{kind}|{uid}", AppSettings.Default.AccountMailLimitPerAccount));

        /// <summary>同一來源匿名要求寄信的頻率。</summary>
        public static bool TryAcquireMail(IPAddress? clientIP)
            => Limiter.TryAcquire(Window, ($"mail|i|{ClientKey(clientIP)}", AppSettings.Default.AccountMailLimitPerIP));

        /// <summary>資料庫比對帳號時不分大小寫與全半形，計次鍵值須一致，否則可換寫法繞過。</summary>
        private static string NormalizeAccount(string? account)
        {
            var value = account?.Trim() ?? "";
            if (value.Length > 64)
            {
                value = value[..64];
            }

            try
            {
                value = value.Normalize(NormalizationForm.FormKC);
            }
            catch (ArgumentException)
            {
                // 含無效的 Unicode 字元，保留原值
            }
            return value.Trim().ToUpperInvariant();
        }

        /// <summary>IPv6 用戶可任意更換後 64 位元，故以 /64 網段計次。</summary>
        private static string ClientKey(IPAddress? address)
        {
            if (address == null)
            {
                return "unknown";
            }

            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            return address.AddressFamily == AddressFamily.InterNetworkV6
                ? Convert.ToHexString(address.GetAddressBytes(), 0, 8)
                : address.ToString();
        }
    }
}

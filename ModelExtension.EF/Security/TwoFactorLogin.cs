using Google.Authenticator;
using System.Net;
using System.Text;

namespace ModelCore.Security
{
    /// <summary>兩步驟驗證碼檢查；各登入入口共用。</summary>
    public static class TwoFactorLogin
    {
        public const string CodeRequiredMessage = "請輸入兩步驟驗證碼!!";
        public const string InvalidCodeMessage = "兩步驟驗證碼錯誤!!";

        /// <summary>
        /// 檢查驗證碼並計入失敗次數。尚未設定金鑰的帳號一律不通過，不可略過驗證。
        /// </summary>
        /// <returns>通過時為 null，否則為錯誤訊息。</returns>
        public static string? Verify(string pid, string? twoFactorKey, string? code, IPAddress? clientIP)
        {
            code = code?.Replace(" ", "");
            if (string.IsNullOrEmpty(code))
            {
                return CodeRequiredMessage;
            }

            if (!LoginThrottle.TryVerify(LoginThrottle.PinScope, pid, clientIP,
                () => !string.IsNullOrEmpty(twoFactorKey)
                    && new TwoFactorAuthenticator().ValidateTwoFactorPIN(Encoding.Default.GetBytes(twoFactorKey), code) ? pid : null,
                out var verified))
            {
                return LoginThrottle.BlockedMessage;
            }

            return verified == null ? InvalidCodeMessage : null;
        }
    }
}

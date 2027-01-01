using ModelCore.DataEntity;
using ModelCore.Helper;
using ModelCore.Locale;
using System.Security.Cryptography;
using System.Text;

namespace ModelCore.Security
{
    /// <summary>
    /// 登入憑證（Cookie、token）所附的安全戳記。由目前的密碼雜湊計算，不需另存欄位；
    /// 密碼變更後舊戳記即不符，停用的帳號一律不符。
    /// </summary>
    public static class CredentialStamp
    {
        /// <param name="purpose">憑證種類及一併簽章的內容（例如到期時間），避免不同憑證互相挪用。</param>
        public static string Create(UserProfile item, string purpose)
            => Convert.ToHexString(HMACSHA256.HashData(AppResource.Instance.CurrentTripleDES.Key,
                Encoding.UTF8.GetBytes($"CredentialStamp|{purpose}|{item.UID}|{item.Password2}|{item.Password}")));

        public static bool IsValid(UserProfile? item, string? stamp, string purpose)
            => item != null && stamp != null
                && item.LevelID != (int)Naming.MemberStatusDefinition.Mark_To_Delete
                && CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(Create(item, purpose)), Encoding.UTF8.GetBytes(stamp));
    }
}

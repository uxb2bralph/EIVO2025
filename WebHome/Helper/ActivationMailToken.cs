using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ModelCore.Helper;

namespace WebHome.Helper
{
    /// <summary>
    /// 系統以 HTTP 呼叫自身的帳號通知信端點時所附的短效簽章，使外部無法直接觸發寄信。
    /// 簽章綁定帳號與信件種類，金鑰與 KeyID 加密共用系統金鑰檔。
    /// </summary>
    public static class ActivationMailToken
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

        public static string Create(int uid, bool resetPass) => Create(uid, resetPass, DateTimeOffset.UtcNow + Lifetime);

        public static string Create(int uid, bool resetPass, DateTimeOffset expires)
        {
            var seconds = expires.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            return $"{seconds}.{Convert.ToHexString(Sign(uid, resetPass, seconds))}";
        }

        public static bool IsValid(string? token, int uid, bool resetPass)
        {
            var parts = token?.Split('.');
            if (parts?.Length != 2
                || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var expires)
                || expires < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            {
                return false;
            }

            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(Convert.ToHexString(Sign(uid, resetPass, parts[0]))),
                Encoding.UTF8.GetBytes(parts[1]));
        }

        private static byte[] Sign(int uid, bool resetPass, string expires)
            => HMACSHA256.HashData(AppResource.Instance.CurrentTripleDES.Key,
                Encoding.UTF8.GetBytes($"ActivationMail|{uid}|{resetPass}|{expires}"));
    }
}

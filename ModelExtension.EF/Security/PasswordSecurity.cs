using CommonLib.Utility;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using ModelCore.DataEntity;
using System;
using System.Security.Cryptography;
using System.Text;

namespace ModelCore.Security
{
    /// <summary>
    /// 使用者密碼雜湊。UserProfile.Password2 的格式：
    /// <list type="bullet">
    /// <item><c>P1$</c>：PBKDF2-HMAC-SHA512(密碼)，每筆隨機鹽；鹽與迭代次數內含於雜湊字串。</item>
    /// <item><c>M1$</c>：PBKDF2(舊 MD5)，由批次遷移產生，登入成功後升級為 P1$。</item>
    /// <item>無前綴：舊版無鹽 MD5（Base64 或十六進位），只供驗證，登入成功後升級為 P1$。</item>
    /// </list>
    /// </summary>
    public static class PasswordSecurity
    {
        private const string CurrentPrefix = "P1$";
        private const string WrappedPrefix = "M1$";

        /// <summary>調高後，既有雜湊會在使用者下次登入時自動重算。</summary>
        public const int IterationCount = 210_000;

        private static readonly PasswordHasher<object> Hasher = new(Options.Create(
            new PasswordHasherOptions { IterationCount = IterationCount }));
        private static readonly object HasherUser = new();

        private static readonly Lazy<string> DummyHash = new(() => Hash(Guid.NewGuid().ToString()));

        public static string Hash(string password)
        {
            ArgumentException.ThrowIfNullOrEmpty(password);
            return CurrentPrefix + Hasher.HashPassword(HasherUser, password);
        }

        /// <summary>設定新密碼，並清除可逆的舊 Password 欄位，避免舊密碼仍可登入。</summary>
        public static void SetPassword(this UserProfile item, string password)
        {
            item.Password2 = Hash(password);
            item.Password = null;
        }

        /// <summary>
        /// 驗證帳號密碼；Password2 有值時一律以其為準，舊 Password 只在 Password2 空白時採用。
        /// </summary>
        /// <param name="needsUpgrade">驗證成功，但儲存格式應升級為目前的雜湊。</param>
        public static bool VerifyPassword(this UserProfile item, string password, out bool needsUpgrade)
        {
            if (!String.IsNullOrEmpty(item.Password2))
            {
                return Verify(item.Password2, password, out needsUpgrade);
            }

            needsUpgrade = false;
            var legacy = DecipherLegacyPassword(item.Password);
            if (legacy == null || String.IsNullOrEmpty(password) || !FixedEquals(legacy, password))
            {
                return false;
            }

            needsUpgrade = true;
            return true;
        }

        public static bool Verify(string? stored, string password, out bool needsUpgrade)
        {
            needsUpgrade = false;
            if (String.IsNullOrEmpty(stored) || String.IsNullOrEmpty(password))
            {
                return false;
            }

            if (stored.StartsWith(CurrentPrefix, StringComparison.Ordinal))
            {
                var result = VerifyHash(stored[CurrentPrefix.Length..], password);
                needsUpgrade = result == PasswordVerificationResult.SuccessRehashNeeded;
                return result != PasswordVerificationResult.Failed;
            }

            var md5 = Convert.ToBase64String(MD5.HashData(Encoding.Default.GetBytes(password)));
            bool verified = stored.StartsWith(WrappedPrefix, StringComparison.Ordinal)
                ? VerifyHash(stored[WrappedPrefix.Length..], md5) != PasswordVerificationResult.Failed
                : NormalizeLegacyMd5(stored) is string legacy && FixedEquals(legacy, md5);

            needsUpgrade = verified;
            return verified;
        }

        /// <summary>帳號不存在時執行等量運算，避免由回應時間推測帳號是否存在。</summary>
        public static void VerifyDummy(string password) => Verify(DummyHash.Value, password, out _);

        /// <summary>是否已為加鹽雜湊（含批次遷移格式）。</summary>
        public static bool IsSalted(string? stored)
            => stored != null
                && (stored.StartsWith(CurrentPrefix, StringComparison.Ordinal)
                    || stored.StartsWith(WrappedPrefix, StringComparison.Ordinal));

        /// <summary>將舊 MD5 再以加鹽 PBKDF2 包覆，不需知道原密碼；格式無法辨識時回傳 null。</summary>
        public static string? WrapLegacyMd5(string stored)
            => NormalizeLegacyMd5(stored) is string md5
                ? WrappedPrefix + Hasher.HashPassword(HasherUser, md5)
                : null;

        /// <summary>解出舊版可逆欄位 Password；無值或無法解開時回傳 null。</summary>
        public static string? DecipherLegacyPassword(string? stored)
        {
            if (String.IsNullOrEmpty(stored))
            {
                return null;
            }

            var password = new CipherDecipherSrv(10).decipher(stored);
            return String.IsNullOrEmpty(password) ? null : password;
        }

        /// <summary>統一為 Base64 MD5；舊資料有 Base64（24 字元）與十六進位（32 字元）兩種。</summary>
        private static string? NormalizeLegacyMd5(string stored)
        {
            try
            {
                var bytes = stored.Length switch
                {
                    24 => Convert.FromBase64String(stored),
                    32 => Convert.FromHexString(stored),
                    _ => null,
                };
                return bytes?.Length == MD5.HashSizeInBytes ? Convert.ToBase64String(bytes) : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private static PasswordVerificationResult VerifyHash(string hash, string value)
        {
            try
            {
                return Hasher.VerifyHashedPassword(HasherUser, hash, value);
            }
            catch (FormatException)
            {
                return PasswordVerificationResult.Failed;
            }
        }

        private static bool FixedEquals(string a, string b)
            => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    }
}

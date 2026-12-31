using ModelExtension.Properties;
using System;
using System.Buffers.Binary;

namespace ModelCore.Security
{
    /// <summary>
    /// 帳號啟用與重設密碼連結的識別碼。採 UUIDv7，建立時間即含於識別碼內，不需另加資料庫欄位；
    /// 識別碼須與資料庫相符才有效，故時間無法偽造。
    /// </summary>
    public static class ResetLink
    {
        public static Guid Create() => Create(DateTimeOffset.UtcNow);

        public static Guid Create(DateTimeOffset timestamp) => Guid.CreateVersion7(timestamp);

        /// <summary>是否已逾期；改版前發出的識別碼不含時間，一律視為逾期。</summary>
        public static bool IsExpired(Guid resetID)
        {
            if (resetID.Version != 7)
            {
                return true;
            }

            // 前 48 位元為 Unix 毫秒
            long created = BinaryPrimitives.ReadInt64BigEndian(resetID.ToByteArray(bigEndian: true)) >>> 16;
            return DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(created)
                > TimeSpan.FromHours(AppSettings.Default.ResetLinkValidHours);
        }
    }
}

using Microsoft.EntityFrameworkCore;
using ModelCore.DataEntity;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ModelCore.Security
{
    /// <summary>
    /// 將未登入帳號的舊密碼批次轉為加鹽雜湊，並清除可逆的 Password 欄位；可重複執行。
    /// </summary>
    public static class LegacyPasswordMigrator
    {
        public sealed class Result
        {
            public int Converted { get; internal set; }
            public int ClearedOnly { get; internal set; }
            /// <summary>處理期間密碼已被使用者變更而略過，重跑即可。</summary>
            public int Conflicts { get; internal set; }
            /// <summary>兩欄密碼不同：遷移後以 Password2 為準，舊 Password 的密碼不再能登入。</summary>
            public List<int> MismatchedUids { get; } = new();
            /// <summary>格式無法辨識而未處理，需重設密碼。</summary>
            public List<int> UnresolvedUids { get; } = new();
        }

        /// <param name="apply">false 只統計，不寫入。</param>
        public static Result Run(ApplicationDbContext db, bool apply, int batchSize = 200)
        {
            var result = new Result();
            int lastUid = int.MinValue;

            while (true)
            {
                var rows = db.UserProfile.AsNoTracking()
                    .Where(u => u.UID > lastUid)
                    .Where(u => (u.Password != null && u.Password != "")
                        || (u.Password2 != null && u.Password2 != ""
                            && !u.Password2.StartsWith("P1$") && !u.Password2.StartsWith("M1$")))
                    .OrderBy(u => u.UID)
                    .Select(u => new { u.UID, u.Password, u.Password2 })
                    .Take(batchSize)
                    .ToList();
                if (rows.Count == 0)
                {
                    return result;
                }
                lastUid = rows[^1].UID;

                // PBKDF2 刻意耗用 CPU；只用一半核心，避免影響同機服務
                var converted = rows.AsParallel().AsOrdered()
                    .WithDegreeOfParallelism(Math.Max(1, Environment.ProcessorCount / 2))
                    .Select(r => (Row: r, Hash: Convert(r.Password, r.Password2)))
                    .ToList();

                foreach (var (row, hash) in converted)
                {
                    if (hash == null)
                    {
                        result.UnresolvedUids.Add(row.UID);
                        continue;
                    }

                    var legacy = PasswordSecurity.DecipherLegacyPassword(row.Password);
                    if (legacy != null && !String.IsNullOrEmpty(row.Password2)
                        && !PasswordSecurity.Verify(row.Password2, legacy, out _))
                    {
                        result.MismatchedUids.Add(row.UID);
                    }

                    if (apply && !db.ReplacePassword(row.UID, row.Password, row.Password2, hash))
                    {
                        result.Conflicts++;
                    }
                    else if (hash == row.Password2)
                    {
                        result.ClearedOnly++;
                    }
                    else
                    {
                        result.Converted++;
                    }
                }
            }
        }

        /// <summary>
        /// 只在密碼欄位仍為讀取時的值才改寫，避免覆蓋使用者同時變更的新密碼。
        /// </summary>
        public static bool ReplacePassword(this ApplicationDbContext db, int uid,
            string? oldPassword, string? oldPassword2, string newPassword2)
            => db.UserProfile
                .Where(u => u.UID == uid && u.Password == oldPassword && u.Password2 == oldPassword2)
                .ExecuteUpdate(s => s
                    .SetProperty(u => u.Password2, newPassword2)
                    .SetProperty(u => u.Password, (string?)null)) == 1;

        private static string? Convert(string? password, string? password2)
        {
            if (PasswordSecurity.IsSalted(password2))
            {
                return password2;
            }

            if (!String.IsNullOrEmpty(password2))
            {
                return PasswordSecurity.WrapLegacyMd5(password2);
            }

            var legacy = PasswordSecurity.DecipherLegacyPassword(password);
            return legacy == null ? null : PasswordSecurity.Hash(legacy);
        }
    }
}

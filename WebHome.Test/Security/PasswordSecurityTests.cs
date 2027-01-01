using System.Security.Cryptography;
using System.Text;
using CommonLib.Core.DataWork;
using CommonLib.Utility;
using Microsoft.EntityFrameworkCore;
using ModelCore.DataEntity;
using ModelCore.Locale;
using ModelCore.Security;
using ModelCore.Security.MembershipManagement;
using WebHome.Test.Infrastructure;

namespace WebHome.Test.Security
{
    /// <summary>密碼雜湊、舊格式相容與登入時自動升級。</summary>
    public class PasswordSecurityTests : IDisposable
    {
        private const string Password = "Passw0rd密碼";
        private readonly TestApplicationDbContext _db = new($"Password_{Guid.NewGuid():N}");

        public void Dispose() => _db.Dispose();

        private static byte[] Md5 => MD5.HashData(Encoding.UTF8.GetBytes(Password));
        private static string Cipher(string value) => new CipherDecipherSrv(10).cipher(value);

        [Fact]
        public void Hash_IsSalted_FitsColumn_AndVerifies()
        {
            var a = PasswordSecurity.Hash(Password);
            var b = PasswordSecurity.Hash(Password);

            Assert.NotEqual(a, b);
            Assert.StartsWith("P1$", a);
            Assert.InRange(a.Length, 1, _db.Model.FindEntityType(typeof(UserProfile))!
                .FindProperty(nameof(UserProfile.Password2))!.GetMaxLength()!.Value);
            Assert.True(PasswordSecurity.Verify(a, Password, out var needsUpgrade));
            Assert.False(needsUpgrade);
            Assert.False(PasswordSecurity.Verify(a, Password + "x", out _));
        }

        public static TheoryData<string> LegacyFormats => new()
        {
            Convert.ToBase64String(Md5),
            Convert.ToHexString(Md5),
            Convert.ToHexString(Md5).ToLowerInvariant(),
            PasswordSecurity.WrapLegacyMd5(Convert.ToBase64String(Md5))!,
            PasswordSecurity.WrapLegacyMd5(Convert.ToHexString(Md5))!,
        };

        [Theory]
        [MemberData(nameof(LegacyFormats), DisableDiscoveryEnumeration = true)]
        public void LegacyFormats_Verify_AndRequireUpgrade(string stored)
        {
            Assert.True(PasswordSecurity.Verify(stored, Password, out var needsUpgrade));
            Assert.True(needsUpgrade);
            Assert.False(PasswordSecurity.Verify(stored, "wrong", out needsUpgrade));
            Assert.False(needsUpgrade);
        }

        [Fact]
        public void LegacyBase64_IsCaseSensitive()
            => Assert.False(PasswordSecurity.Verify(Convert.ToBase64String(Md5).ToLowerInvariant(), Password, out _));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("P1$")]
        [InlineData("P1$not base64!")]
        [InlineData("M1$not base64!")]
        [InlineData("unknown")]
        [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!")]
        public void InvalidStoredValue_IsRejected(string? stored)
            => Assert.False(PasswordSecurity.Verify(stored, Password, out _));

        [Fact]
        public void Login_UpgradesLegacyMd5_AndDropsReversiblePassword()
        {
            var manager = CreateManager(Cipher(Password), Convert.ToBase64String(Md5));

            var profile = UserProfileFactory.CreateInstance(manager, "user", Password);

            AssertUpgraded(profile!.Entity);
            Assert.False(_db.ChangeTracker.HasChanges());
        }

        [Fact]
        public void Login_WithOnlyReversiblePassword_IsUpgraded()
            => AssertUpgraded(UserProfileFactory.CreateInstance(CreateManager(Cipher(Password), null), "user", Password)!.Entity);

        [Fact]
        public void Login_WithCurrentHash_DropsReversiblePasswordOnly()
        {
            var hash = PasswordSecurity.Hash(Password);
            var profile = UserProfileFactory.CreateInstance(CreateManager(Cipher("old"), hash), "user", Password);

            Assert.Equal(hash, profile!.Entity.Password2);
            Assert.Null(profile.Entity.Password);
        }

        /// <summary>改密碼後，殘留在可逆欄位的舊密碼不得再登入。</summary>
        [Fact]
        public void OldReversiblePassword_IsIgnored_WhenPassword2Exists()
        {
            var manager = CreateManager(Cipher("old"), Convert.ToBase64String(Md5));

            Assert.Null(UserProfileFactory.CreateInstance(manager, "user", "old"));
            Assert.Equal(0, manager.ReplaceCount);
        }

        [Theory]
        [InlineData("user", "wrong")]
        [InlineData("user", "")]
        [InlineData("user", null)]
        [InlineData("missing", Password)]
        public void InvalidLogin_IsRejected_WithoutWriting(string pid, string? password)
        {
            var manager = CreateManager(null, Convert.ToBase64String(Md5));

            Assert.Null(UserProfileFactory.CreateInstance(manager, pid, password!));
            Assert.Equal(0, manager.ReplaceCount);
        }

        /// <summary>舊格式密碼錯誤時也須執行等量的雜湊運算（僅 MD5 時不到 1 毫秒）。</summary>
        [Fact]
        public void WrongPassword_OnLegacyFormat_TakesComparableTime()
        {
            var manager = CreateManager(null, Convert.ToBase64String(System.Security.Cryptography.MD5.HashData("other"u8.ToArray())));
            UserProfileFactory.CreateInstance(manager, "user", "wrong");

            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.Null(UserProfileFactory.CreateInstance(manager, "user", "wrong"));
            Assert.True(watch.ElapsedMilliseconds > 15, $"{watch.ElapsedMilliseconds} ms");
        }

        /// <summary>GetUserProfileByPID 也用於記住我 Cookie 與已登入使用者的載入。</summary>
        [Theory]
        [InlineData(null, true)]
        [InlineData((int)Naming.MemberStatusDefinition.Checked, true)]
        [InlineData((int)Naming.MemberStatusDefinition.Mark_To_Delete, false)]
        public void DisabledAccount_CannotLogin(int? levelId, bool allowed)
        {
            var manager = CreateManager(null, PasswordSecurity.Hash(Password));
            _db.UserProfile.Single().LevelID = levelId;
            _db.SaveChanges();

            Assert.Equal(allowed, UserProfileFactory.CreateInstance(manager, "user", Password) != null);
            Assert.Equal(allowed, manager.GetUserProfileByPID("user") != null);
        }

        [Fact]
        public void UpgradeFailure_DoesNotBlockLogin_OrLeavePendingChanges()
        {
            var md5 = Convert.ToBase64String(Md5);
            var manager = CreateManager(null, md5);
            manager.FailReplace = true;

            var profile = UserProfileFactory.CreateInstance(manager, "user", Password);

            Assert.Equal(md5, profile!.Entity.Password2);
            Assert.False(_db.ChangeTracker.HasChanges());
        }

        [Fact]
        public void SetPassword_ClearsReversiblePassword()
        {
            var item = new UserProfile { Password = Cipher("old") };
            item.SetPassword(Password);

            Assert.Null(item.Password);
            Assert.True(item.VerifyPassword(Password, out var needsUpgrade));
            Assert.False(needsUpgrade);
        }

        private static void AssertUpgraded(UserProfile item)
        {
            Assert.StartsWith("P1$", item.Password2);
            Assert.Null(item.Password);
            Assert.True(PasswordSecurity.Verify(item.Password2, Password, out _));
        }

        private TestUserProfileManager CreateManager(string? password, string? password2)
        {
            _db.UserProfile.Add(new UserProfile { UID = 1, PID = "user", Password = password, Password2 = password2 });
            _db.SaveChanges();
            _db.ChangeTracker.Clear();
            return new TestUserProfileManager(new GenericDbContext<ApplicationDbContext>(_db));
        }

        private sealed class TestUserProfileManager(GenericDbContext<ApplicationDbContext> models) : UserProfileManager(models)
        {
            public int ReplaceCount { get; private set; }
            public bool FailReplace { get; set; }

            protected override bool ReplacePassword(UserProfile item, string newPassword2)
            {
                ReplaceCount++;
                return FailReplace ? throw new InvalidOperationException("測試") : true;
            }
        }
    }
}
